using ControlBoard.服务类;
using Frame_Core;
using Frame_Core.业务类;
using Frame_MetalRun;
using Frame_Core.流程汇总文件.产品类;
using FrameCommunity;
using FrameCommunity.Data;
using HalconDotNet;
using LogTool;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 五金模切的业务服务：线程管理、运行控制、报警与状态栏。
    ///
    /// 工艺算法（裁图 / 极片 EA / 尺寸测量）还没有，因此 DataSave / DataProcess / Communication
    /// 这些线程先不启动——启动一条什么都不做的循环线程只会白烧 CPU。等对应工艺补齐时，
    /// 在 InitThread 里加一行 Start 即可，方法体已经留在下面。
    /// </summary>
    public partial class Server_五金模切 : ServerBase
    {
        public Model_五金模切 Data;

        /// <summary>合片消费停止标志。清场/未开始膜卷时为 true，避免后台线程与 A/B 队列清理并发。</summary>
        private volatile bool _mergeConsumersStopped = true;
        private readonly object _mergeLock = new object();
        private readonly object _dataSaveLock = new object();

        public override event Action RefreshToolView;
        public override event Action InitView;
        public override event Action RefreshView;

        public Server_五金模切(Model_五金模切 modelBase)
            : base(modelBase)
        {
            Data = modelBase;

            // 信号通道先建好再起通讯线程：通讯线程一启动就会推进心跳与多次NG
            InitSignalChannels();
            InitHeartbeat();
            InitPlcResultCallbacks();
            InitThread();

            // 运行状态机最后建：它引用本对象作为宿主，此时线程/通道已就绪
            RunControl = new MetalRunController(this);
            RunControl.StateChanged += delegate { RefreshToolView?.Invoke(); };
            RunControl.EndRollFinished += OnEndRollFinished;
            RunControl.FaultPauseHandled -= OnFaultPauseHandled;
            RunControl.FaultPauseHandled += OnFaultPauseHandled;
            SubscribeFrameFailurePolicy();
        }

        /// <summary>
        /// 订阅设备侧失败策略。设备可能因换配方重建，因此构造与开始生产时都幂等订阅。
        /// </summary>
        private void SubscribeFrameFailurePolicy()
        {
            IFrameFailureObservable dev = Project.Instance == null
                ? null
                : Project.Instance.baseProDevice as IFrameFailureObservable;
            if (dev == null || dev.FailurePolicy == null) return;

            dev.FailurePolicy.FaultDetected -= OnFrameFaultDetected;
            dev.FailurePolicy.FaultDetected += OnFrameFaultDetected;
        }

        /// <summary>流程线程回调：只投递请求，不在流程线程做任何阻塞动作。</summary>
        private void OnFrameFaultDetected(FrameFaultSignal signal)
        {
            if (signal == null) return;

            RunControl.RequestFaultPause(new FaultPauseRequest
            {
                Kind = signal.Kind.ToString(),
                ProcessId = signal.ProcessId,
                ProcessName = signal.ProcessName,
                Reason = signal.Reason,
                IsStep = signal.IsStep,
            });
        }

        /// <summary>故障暂停处理完成：成功则展示可恢复告警；失败则提示重启。</summary>
        private void OnFaultPauseHandled(FaultPauseRequest request, bool success, string error)
        {
            if (success)
            {
                Frame_Core.业务类.AlertCenter.Raise(
                    五金模切告警.故障暂停,
                    "故障暂停",
                    (request == null ? "" : request.Reason) +
                    "\r\n已关闭帧入口并暂停视觉；排除故障后点【继续】。",
                    Frame_Core.业务类.AlertPriority.Critical);
            }
            else
            {
                Frame_Core.业务类.AlertCenter.Raise(
                    "故障暂停失败",
                    "故障暂停失败",
                    (string.IsNullOrEmpty(error) ? "暂停动作失败。" : error) +
                    "\r\n生产状态不确定，请重启软件。",
                    Frame_Core.业务类.AlertPriority.Critical);
            }
        }

        /// <summary>后台排空最终失败/降级时给出可见提示；成功不打扰操作员。</summary>
        private void OnEndRollFinished(EndRollResult result, string error)
        {
            if (string.IsNullOrEmpty(error)) return;

            MessageNotify.AddErrorLog("结束膜卷：" + error);

            // 后台排空线程不能弹模态框：统一走非模态告警，由 Form_告警 在 UI 线程呈现
            Frame_Core.业务类.AlertCenter.Raise(
                "结束膜卷失败", "结束膜卷", error,
                Frame_Core.业务类.AlertPriority.Error);
        }

        /// <summary>
        /// 目前只有"图像显示"这一条线程需要跑：界面每 5ms 取一次显示/保存队列。
        /// 报警与光源线程沿用基类，保证工具条上的光源开关可用。
        /// </summary>
        public override void InitThread()
        {
            base.InitThread();

            // 必须由 Server 启动：基类只启动了报警与光源，UC 里订阅的 PerformWork 不会自己跑
            thd_ImageShowAndSave.Start(5, "thd_ImageShowAndSave");

            // 心跳与结果脉冲：5ms 推进一次状态机，与激光模切同节拍
            thd_Communication.Start(5, "ThdCommunication");
            thd_Communication.PerformWork -= Communication;
            thd_Communication.PerformWork += Communication;

            // 合片：70ms 一次，A/B 两面按到达顺序配对后进结果队列
            thd_DataProcess.Start(70, "thd_DataProcess");
            thd_DataProcess.PerformWork -= DataProcess;
            thd_DataProcess.PerformWork += DataProcess;

            // 统计落盘：500ms 一次，与激光模切同节拍（数据量小，不必跟判定同频）
            thd_DataSave.Start(500, "thd_DataSave");
            thd_DataSave.PerformWork -= DataSave;
            thd_DataSave.PerformWork += DataSave;

        }

        #region 运行控制

        /// <summary>五金唯一的运行状态源。工具栏、状态栏、宿主都只读它。</summary>
        public MetalRunController RunControl { get; private set; }

        /// <summary>低层启动：启动发布器与全部流程线程。仅由运行宿主调用。</summary>
        public override bool StartRun()
        {
            try
            {
                if (IsIdleSwitchInProgress)
                {
                    AppLog.Warn("正在切换运行配置，拒绝启动流程。");
                    return false;
                }

                // 序列器封组窗口与合并槽等待必须同源：两套超时不一致会让迟到帧在两边错号。
                Frame_Core.业务参数类.五金模切帧序号.Size.WindowMilliseconds = ReadSizeWaitMs();
                Frame_Core.业务参数类.五金模切帧序号.Size.MaxJoinIdleMilliseconds = ReadSizeMaxJoinIdleMs();

                int frontSide = Data.Craft?.Get_GlobalVariableItem("FrontSideCount")?.Value.ToInt() ?? 0;
                int backSide = Data.Craft?.Get_GlobalVariableItem("BackSideCount")?.Value.ToInt() ?? 0;
                if (frontSide == 0 && backSide == 0)
                {
                    MessageNotify.AddErrorLog("五金模切：正面/背面片数均为 0，缺陷工位只能靠 A/B 到达顺序合片，配不上时良率不会增长");
                }

                if (!StartResultPublisher())
                {
                    MessageNotify.AddErrorLog("五金模切：PLC 结果发布线程启动失败，生产未开始。");
                    return false;
                }

                // 结果发布要按 Register 起点判端到端超时：真机也启用计时（每帧只多一次窗口写入）。
                Frame_Core.业务参数类.五金模切帧计时.Enabled = true;

                foreach (ProcessServices item in Project.Instance.m_ProcessList)
                {
                    Project.Instance.StartRun(item.process.processInfo.ProcessID);
                }
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("五金启动流程失败", ex);
                return false;
            }
        }

        /// <summary>
        /// 低层硬停：停流程 → 停发布器 → 三路写 0 → INIProduct（唯一一次代际 +1、清帧/EA、序号归零）
        /// → 清结果队列/尺寸组。仅由结束膜卷/回滚调用；暂停绝不能走这里。
        /// </summary>
        public override bool StopRun()
        {
            return StopProductionOnly(out _) && ResetProductionAfterStop(out _);
        }

        /// <summary>阶段一：只负责停住流程线程与发布器；失败说明生产可能仍在运行。</summary>
        private bool StopProductionOnly(out string reason)
        {
            reason = null;
            try
            {
                foreach (ProcessServices item in Project.Instance.m_ProcessList)
                {
                    Project.Instance.StopRun(item.process.processInfo.ProcessID);
                }

                if (!StopResultPublisher())
                {
                    reason = "PLC 结果发布线程未在超时内退出，清场已中止。";
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                reason = "停止流程/发布器异常：" + ex.Message;
                AppLog.Error("五金停止流程失败", ex);
                return false;
            }
        }

        /// <summary>阶段二：生产已停后的复位与清场；失败不回退到可继续状态。</summary>
        private bool ResetProductionAfterStop(out string reason)
        {
            reason = null;
            try
            {
                ResetAllResults();

                if (!Project.Instance.baseProDevice.INIProduct())
                {
                    reason = "生产已停止，但 INIProduct 复位失败，请重启软件。";
                    AppLog.Error("五金停止流程时 INIProduct 失败");
                    return false;
                }

                foreach (PlcResultChannel channel in AllResultChannels) channel.Clear();
                ClearSizeGroups();
                return true;
            }
            catch (Exception ex)
            {
                reason = "停止后清场异常：" + ex.Message;
                AppLog.Error("五金停止后清场失败", ex);
                return false;
            }
        }

        public override void Reset()
        {
            // 五金总开关是开始/结束膜卷；软复位按钮已隐藏，这里不再改运行状态。
            AppLog.Info("五金模切不再支持 CCD 软件复位，请使用【结束膜卷】/【开始膜卷】。");
        }

        /// <summary>
        /// 五金空闲守卫：必须是控制器 Idle（Paused 不是空闲），且帧/结果/在途缓存全部清空。
        /// </summary>
        public override bool TryCheckIdleForSwitch(out string reason)
        {
            MetalRunController run = RunControl;
            if (run == null)
            {
                reason = "运行控制器尚未就绪。";
                return false;
            }

            if (run.State != MetalRunState.Idle)
            {
                switch (run.State)
                {
                    case MetalRunState.Running:
                        reason = "当前正在运行，请先结束膜卷并回到空闲状态后再切换。";
                        break;
                    case MetalRunState.Paused:
                        reason = "当前处于暂停状态，请先结束膜卷并回到空闲状态后再切换。";
                        break;
                    case MetalRunState.Stopping:
                        reason = "正在停止排空，请等待排空结束后再切换。";
                        break;
                    case MetalRunState.Faulted:
                        reason = "当前为故障态，请重启软件后再切换。";
                        break;
                    default:
                        reason = "当前不是空闲状态，无法切换模式。";
                        break;
                }
                return false;
            }

            if (run.StepBusy || run.IsEndPending)
            {
                reason = "当前仍有单步或结束确认在途，无法切换模式。";
                return false;
            }

            if (!TryCheckCommonIdleForSwitch(out reason)) return false;

            MetalRunPending pending;
            try
            {
                pending = InspectPending() ?? new MetalRunPending();
            }
            catch (Exception ex)
            {
                reason = "读取待处理缓存失败：" + ex.Message;
                return false;
            }

            if (pending.FrameQueueCount > 0 || pending.CallbackInFlight > 0)
            {
                reason = "仍有图片缓存未处理：" + pending.FrameDetail;
                return false;
            }

            if (pending.DrainRemaining > 0 || pending.InFlightProductCount > 0)
            {
                reason = "仍有结果或在途产品未处理：" + pending.ToDisplayText();
                return false;
            }

            reason = null;
            return true;
        }

        #endregion

        #region 膜卷

        /// <summary>兼容旧调用：界面新代码直接走 RunControl.StartFilmRoll。</summary>
        public override bool StartFilmRoll(string filmRollName)
        {
            if (IsIdleSwitchInProgress)
            {
                MessageBox.Show("正在切换运行配置，请稍候。");
                return false;
            }
            if (RunControl == null)
            {
                MessageBox.Show("运行控制器未初始化");
                return false;
            }

            string error;
            bool ok = RunControl.StartFilmRoll(filmRollName, out error);
            if (!ok) MessageBox.Show(error ?? "开始膜卷失败");
            return ok;
        }

        /// <summary>兼容旧调用：界面新代码直接走 RunControl.EndFilmRoll。</summary>
        public override bool StopFilmRoll()
        {
            if (RunControl == null) return false;

            MetalRunPending pending;
            string error;
            EndRollResult result = RunControl.EndFilmRoll(false, out pending, out error);

            if (result == EndRollResult.NeedsConfirm)
            {
                string message = "当前有 " + pending.InFlightProductCount + " 片在途产品。" +
                                 "\n\n是：忽略在途产品并停止；\n否：取消结束，继续运行。";
                if (MessageBox.Show(message, "结束膜卷", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                {
                    RunControl.CancelEndRoll(out error);
                    return false;
                }

                result = RunControl.EndFilmRoll(true, out pending, out error);
            }

            if (result == EndRollResult.Failed)
            {
                MessageBox.Show(error ?? "结束膜卷失败");
                return false;
            }

            // Stopping 表示已接受请求，最终结果由 EndRollFinished 通知
            return result == EndRollResult.Completed || result == EndRollResult.Stopping;
        }

        #endregion

        #region 相机图像处理

        // 5 路相机各一个回调入口。方法名固定，是为了让 Descriptor 用方法组 += / -=，
        // 闭包 lambda 每次都会生成新的委托实例，-= 摘不掉上一次绑定的那个。

        /// <summary>模切主相机：裁图流程产出的原图 + 大图，大图进"大图"窗口。</summary>
        public void DieCutMainCamProcess(ProductBase productBase)
        {
            ProcessDieCutImage(CamRole.模切主相机, 0, productBase);
        }

        public void DieCutSubCamProcess(ProductBase productBase)
        {
            ProcessDieCutImage(CamRole.模切从相机, 0, productBase);
        }

        /// <summary>极片 EA：裁图流程切出的 EA 图，进"EA图"窗口。</summary>
        public void DieCutMainCamEaProcess(ProductBase productBase)
        {
            SafeProcessEaImage(CamRole.模切主相机, 0, productBase);
        }

        public void DieCutSubCamEaProcess(ProductBase productBase)
        {
            SafeProcessEaImage(CamRole.模切从相机, 0, productBase);
        }

        /// <summary>
        /// 外观判定的统一结算出口。
        ///
        /// 这里不是"记录异常"，而是"异常也必须给出结论"：
        /// 少一条结论 = PLC 少一拍，外部表现就是机构停在等结果，比判错更严重。
        /// 所以异常一律结算为 NG。
        /// </summary>
        private void SafeProcessEaImage(CamRole role, int occurrence, ProductBase productBase)
        {
            DieCutEAProduct ea = productBase as DieCutEAProduct;
            int frameId = ResolveEaFrameId(ea);
            bool isUp = role == CamRole.模切主相机;

            // EA 视觉阶段到此结束：插件已跑完，进入 Server 判定/结算
            Frame_Core.业务参数类.五金模切帧计时.EaEnd(frameId, StationOf(isUp));

            try
            {
                ProcessEaImage(role, occurrence, productBase);
            }
            catch (Exception ex)
            {
                AppLog.Error($"五金外观判定异常，按 NG 结算：{ex}");

                // 认领成功才补：判定异常多发生在入队之后的落盘/界面环节，
                // 重复入队会让 PLC 把两片的结论错位。判重由结算守卫负责，不再扫队列
                if (frameId > 0 &&
                    SettleAndEnqueue(frameId, StationOf(isUp), true,
                        Frame_Core.业务参数类.SettlementSource.ServerJudge,
                        "EA 判定异常：" + ex.Message))
                {
                    // 异常帧按 NG 结算成功：重置该线连续待检，避免恢复后接上故障前的计数
                    ClearDefectReviewFrameCountsOnNg(ResolveCamIndex(role, occurrence));
                    Frame_Core.业务类.五金模切告警.RaiseOnce(
                        Frame_Core.业务类.五金模切告警.帧结算异常,
                        "帧结算异常",
                        $"帧 {frameId} 判定抛出异常，已按 NG 结算并回传。{ex.Message}");
                }
            }
        }

        /// <summary>EA 产品的帧号：优先取流程显式写入的 FrameId，缺失时退回显示窗口。</summary>
        private static int ResolveEaFrameId(DieCutEAProduct product)
        {
            if (product == null) return 0;
            if (product.FrameId > 0) return product.FrameId;
            return (int)(product.showHalconGroup?.FirstOrDefault()?.m_nImageFrameID ?? 0);
        }

        /// <summary>外观相机的上线 / 下线工位映射。当前流程清单 0/1 就是上线/下线。</summary>
        private static Frame_Core.业务参数类.五金模切帧序号.FrameStation StationOf(bool isUp)
        {
            return isUp
                ? Frame_Core.业务参数类.五金模切帧序号.FrameStation.上线扫
                : Frame_Core.业务参数类.五金模切帧序号.FrameStation.下线扫;
        }

        // 尺寸三路的回调在 Server_五金模切.尺寸工位.cs：它们要等齐三路再判，
        // 不属于"收到一张显示一张"的投递逻辑。

        /// <summary>
        /// 裁图流程产出两张图：showHalconGroup[0] 原图、showHalconGroup[1] 大图。
        /// 界面只显示大图；原图当前没有存档通道（五金不需要激光那套原图留档），直接释放。
        /// </summary>
        private void ProcessDieCutImage(CamRole role, int occurrence, ProductBase productBase)
        {
            DieCutImageProduct product = productBase as DieCutImageProduct;
            if (product?.showHalconGroup == null || product.showHalconGroup.Count < 2)
            {
                // 没有可投递的两张图：产品不会再被使用，连同图像一起释放
                product?.Dispose();
                return;
            }

            int camIndex = ResolveCamIndex(role, occurrence);
            if (camIndex < 0)
            {
                product.Dispose();
                return;
            }

            HOperatorSet.CountSeconds(out product.detectionTime.Data_StartTime);

            // 原图：拼图输入，界面不显示但必须留档。入队后由显示线程保存并释放，
            // 不能在这里同步 Dispose——裁剪流程的 imageInfos 用的正是这张图。
            DeliverImage(camIndex, product.showHalconGroup[0], "原图", Data.Cams[camIndex].RawSave);

            HOperatorSet.CountSeconds(out product.detectionTime.Data_EndTime);
            WriteDetectionTime(camIndex, 0, product.showHalconGroup[1], product.detectionTime);

            DeliverImage(camIndex, product.showHalconGroup[1], "大图", Data.Cams[camIndex].MainShow, 图像流.大图);
        }

        /// <summary>EA 图：一张。判定的 NG 标记由调用方先写在 window 上，这里不再覆盖。</summary>
        private void ProcessEaImage(CamRole role, int occurrence, ProductBase productBase)
        {
            DieCutEAProduct product = productBase as DieCutEAProduct;
            if (product == null)
            {
                AppLog.Error("外观工位收到非 EA 产品，无法结算，请检查流程回调绑定");
                return;
            }

            bool isUp = role == CamRole.模切主相机;
            int frameId = ResolveEaFrameId(product);
            int camIndex = ResolveCamIndex(role, occurrence);

            ShowHalconWindow window = product?.showHalconGroup?.FirstOrDefault();
            if (window == null)
            {
                // 没有可判定产物也要给结论：少一条结论等于 PLC 少一拍，机构会停在等结果。
                // 本路径把这一帧结成了 NG，按决策还要重置该线连续待检。
                if (SettleAndEnqueue(frameId, StationOf(isUp), true,
                        Frame_Core.业务参数类.SettlementSource.ServerJudge,
                        "EA 产品缺少显示窗口"))
                {
                    ClearDefectReviewFrameCountsOnNg(camIndex);
                }
                product.Dispose();
                return;
            }

            if (camIndex < 0)
            {
                if (SettleAndEnqueue(frameId, StationOf(isUp), true,
                        Frame_Core.业务参数类.SettlementSource.ServerJudge,
                        "EA 相机下标解析失败"))
                {
                    ClearDefectReviewFrameCountsOnNg(camIndex);
                }
                product.Dispose();
                return;
            }

            try
            {
                // ForceNgReason 以前只写不读；这里统一显示在 EA 窗口，抓边失败/模块失败都可见。
                if (product.ForceNg && !string.IsNullOrWhiteSpace(product.ForceNgReason))
                {
                    window.m_messageShowInfos.Add(new MessageShowInfo()
                    {
                        m_strMessage = product.ForceNgReason,
                        m_stuGetColor = HalconColor.red,
                    });
                }

                HOperatorSet.CountSeconds(out product.detectionTime.Data_StartTime);

                DefectFrameResult result = JudgeAppearanceDefects(camIndex, product, window);

                // 流程层的检测模块故障会置 ForceNg：这一片检不完整，必须算 NG，
                // 不能因为 ngDefectResults 为空就回传 OK。
                // 待检只在没有 NG 时成立：NG > 待检 > OK。
                bool isNG = result.IsNG || product.ForceNg;
                bool isReview = !isNG && result.IsReview;
                Frame_Core.业务参数类.FrameSettlementState verdict =
                    Frame_Core.业务参数类.FrameSettlementRules.FromFlags(isNG, isReview);

                window.m_bIsNG = isNG;
                window.m_bIsReview = isReview;

                // 本片外观结论直接回传 PLC：上线/下线各写各的，不需要等合片、也不需要 PLC 请求。
                // 宁可先给结论再落盘，机构在等这个值。
                // 认领失败说明这帧已由别的路径结案，发送日志也不能再记一行
                bool accepted = EnqueueAppearanceResult(isUp, frameId, verdict);
                if (accepted)
                {
                    WriteAppearanceSendLog(isUp, verdict, frameId);

                    // 待检计数只在整片待检且认领成功后执行：NG 片不计数，避免虚增脉冲。
                    // 计数/报警失败不能影响已入队的本片结论，孤立在 try 里。
                    if (isReview)
                    {
                        try
                        {
                            ApplyDefectReviewFrame(camIndex, result.ReviewHits);
                            product.productDataResult.reviewDefectNames = DistinctReviewNames(result.ReviewHits);
                        }
                        catch (Exception reviewEx)
                        {
                            AppLog.Error($"五金模切外观待检计数异常，相机：{Service_Camera.GetCam_Name(camIndex)}\r\n{reviewEx}");
                        }
                    }
                    else
                    {
                        ClearDefectReviewFrameCounts(camIndex);
                    }
                }

                // 明细落盘：这一帧检出的每个缺陷一行；帧级回传结论插到帧号后一列（index 2）。
                List<List<RowData>> defectRows = product.productDataResult.DefectData;
                ResultType defectVerdictType = verdict == Frame_Core.业务参数类.FrameSettlementState.Ng ? ResultType.NG
                    : verdict == Frame_Core.业务参数类.FrameSettlementState.Review ? ResultType.Warn : ResultType.OK;
                string defectVerdictText = VerdictToText(verdict);
                foreach (List<RowData> row in defectRows)
                {
                    row.Insert(2, new RowData { dataStr = defectVerdictText, resultType = defectVerdictType });
                }
                // 无缺陷帧的占位行只承载帧级回传结论：不进 DefectData、不进缺陷明细面板。
                // 只有认领成功的帧才写占位，避免重复/迟到帧写出与实际结算结论冲突的 OK 行。
                List<List<RowData>> csvRows = defectRows;
                if (accepted && defectRows.Count == 0)
                {
                    csvRows = new List<List<RowData>>
                    {
                        BuildDefectPlaceholderRow(frameId, window.m_nProductID, defectVerdictText, isNG, defectVerdictType)
                    };
                }

                string detailPath = role == CamRole.模切主相机 ? Data.Station1_ALineCamPath_Defect : Data.Station1_BLineCamPath_Defect;
                FileOperationCSV.WriteData_CSV(detailPath, Data.Station1_DefectTitle.ToArray(), csvRows, Service_Camera.GetCam_Name(camIndex));

                // 右侧"EA 缺陷明细"面板只显示真实缺陷行，界面线程取走显示
                QueuePackage<List<RowData>> detailQueue = role == CamRole.模切主相机 ? Data.UpCamDefectShowQueue : Data.DownCamDefectShowQueue;
                foreach (List<RowData> row in defectRows)
                {
                    detailQueue.Enqueue(row, 200);
                }

                // 结果入 A/B 队列，由合片线程按到达顺序配对；统计在合片后按“一片”计，不在这里算
                product.productDataResult.RecipeSnapshot = product.RecipeSnapshot;
                product.productDataResult.m_nImageFrameID = frameId;
                product.productDataResult.m_nProductID = window.m_nProductID;
                product.productDataResult.IsNG = isNG;
                product.productDataResult.IsReview = isReview;
                product.productDataResult.IsSevereDefect = result.IsSevere;
                // 片级统计只取这一项，见 计缺陷片分布
                product.productDataResult.highestPriorityNgDefect = result.HighestPriority;

                if (role == CamRole.模切主相机)
                {
                    Data.ALine_DieCutEAProduct.Enqueue(product.productDataResult, 100);
                }
                else
                {
                    Data.BLine_DieCutEAProduct.Enqueue(product.productDataResult, 100);
                }

                HOperatorSet.CountSeconds(out product.detectionTime.Data_EndTime);
                WriteDetectionTime(camIndex, 1, window, product.detectionTime);
            }
            finally
            {
                // 图必须交付或释放：判定/落盘异常时跳过这里，EA 图会逐帧泄漏
                DeliverImage(camIndex, window, "EA图", Data.Cams[camIndex].EaShow, 图像流.EA图, product.productDataResult?.highestPriorityNgDefect?.T_Name, product.productDataResult?.reviewDefectNames?.FirstOrDefault());
            }
        }

        /// <summary>相机下标按角色解析，不写死 0..4——画像换顺序时这里不用改。</summary>
        private static int ResolveCamIndex(CamRole role, int occurrence)
        {
            int camIndex;
            if (!Project.Instance.baseProDevice.TryGetCamIndex(role, occurrence, out camIndex)) return -1;
            return camIndex;
        }

        /// <summary>
        /// 检测耗时落盘。列与激光模切完全一致（时间/帧号/EA/图像处理/数据处理/总耗时），
        /// 其中图像时间由流程自己记，数据处理时间由调用方在入口/出口各打一次点。
        /// 流：0 = 大图/原图，1 = EA 图。
        /// </summary>
        private void WriteDetectionTime(int camIndex, int flow, ShowHalconWindow window, DetectionTime detectionTime)
        {
            if (Data.DetectionTimePath == null || camIndex < 0 || camIndex >= Data.DetectionTimePath.Length) return;
            if (window == null) return;

            string path = Data.DetectionTimePath[camIndex][flow];
            if (string.IsNullOrEmpty(path)) return;

            double imageTime = ((detectionTime.Image_EndTime - detectionTime.Image_StartTime) * 1000).D;
            double dataTime = ((detectionTime.Data_EndTime - detectionTime.Data_StartTime) * 1000).D;
            double sumTime = ((detectionTime.Data_EndTime - detectionTime.Image_StartTime) * 1000).D;

            List<RowData> row = new List<RowData>
            {
                new RowData { dataStr = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff") },
                new RowData { dataStr = window.m_nImageFrameID.ToString() },
                new RowData { dataStr = window.m_nProductID.ToString() },
                new RowData { dataStr = imageTime.ToString("0.00") },
                new RowData { dataStr = dataTime.ToString("0.00") },
                new RowData { dataStr = sumTime.ToString("0.00") },
            };

            FileOperationCSV.WriteData_CSV(path, Data.DetectionTimeTitle.ToArray(), row.ToArray(), Service_Camera.GetCam_Name(camIndex));
        }

        /// <summary>图像流：决定取哪一套保存/显示参数。</summary>
        private enum 图像流
        {
            原图,
            大图,
            EA图,
        }

        /// <summary>
        /// 给一张图补上相机名、帧号、存图路径，然后塞进显示队列。
        /// 显示线程取走后按 ShowQueue → SaveQueue → 截图 的顺序处理（见 CamStreamUnit.Handle）。
        ///
        /// 保存/显示参数必须按"哪个流"取，不能一律用原图的：
        /// 线扫相机在配置里关掉了"显示原图"（IsShow=false），但大图/EA 图是开的。
        /// 统一取原图参数会让大图和 EA 图被判定为"只存不显"，界面永远是黑的。
        /// </summary>
        private void DeliverImage(int camIndex, ShowHalconWindow window, string subDir, ImageQueueData showQueue, 图像流 flow = 图像流.原图, string defectName = null, string reviewName = null)
        {
            if (window == null) return;
            if (camIndex < 0 || camIndex >= Data.Cams.Length)
            {
                // 没有可投递的队列：窗口没人接管，必须在这里释放
                MessageNotify.AddErrorLog($"【{subDir}】相机下标非法({camIndex})，帧号{window.m_nImageFrameID} 的图像已释放");
                window.Dispose();
                return;
            }

            // 图像必须还是有效对象：被别的队列释放掉的图入队只会得到一块黑屏，
            // 而且显示失败是被 RepaintCam 内层 catch 吞掉的，界面上看不到任何线索。
            if (window.m_hImage == null || !window.m_hImage.IsInitialized())
            {
                MessageNotify.AddErrorLog($"【{Service_Camera.GetCam_Name(camIndex)}】-【{subDir}】图像已失效，跳过显示，帧号{window.m_nImageFrameID}");
                window.Dispose();
                return;
            }

            string camName = Service_Camera.GetCam_Name(camIndex);
            // 保存配置缺失时用默认值兜底：这里直接解引用，配置少一路就会抛在回调里，图既不显示也不保存
            ImageSaveParamConfig saveParam = Project.Instance.M_NewImageSaveParamer.ImageSaveConfigItems.GetSaveParam(camIndex)
                                             ?? new ImageSaveParamConfig();

            ImageSaveFormat imageFormat;
            bool isShow;
            ImageSaveSelect saveMode;
            ImageSaveFormat screenshotFormat;
            bool screenshotHighDef;
            ImageSaveSelect screenshotSaveMode;
            switch (flow)
            {
                case 图像流.大图:
                    imageFormat = saveParam.BigImageSaveParamer.ImageFormat;
                    isShow = saveParam.BigImageSaveParamer.IsShow;
                    saveMode = saveParam.BigImageSaveParamer.SaveMode;
                    break;
                case 图像流.EA图:
                    imageFormat = saveParam.EAImageSaveParamer.ImageFormat;
                    isShow = saveParam.EAImageSaveParamer.IsShow;
                    saveMode = saveParam.EAImageSaveParamer.SaveMode;
                    break;
                default:
                    imageFormat = saveParam.SourceImageSaveParamer.ImageFormat;
                    isShow = saveParam.SourceImageSaveParamer.IsShow;
                    saveMode = saveParam.SourceImageSaveParamer.SaveMode;
                    break;
            }
            // 截图参数按图分流：原图→渲染图行，大图→大图截图行，EA图→产品渲染图行
            switch (flow)
            {
                case 图像流.大图:
                    screenshotFormat = saveParam.BigScreenshotSaveParamer.ImageFormat;
                    screenshotHighDef = saveParam.BigScreenshotSaveParamer.IsHighDefinitionCapture;
                    screenshotSaveMode = saveParam.BigScreenshotSaveParamer.SaveMode;
                    break;
                case 图像流.EA图:
                    screenshotFormat = saveParam.EAScreenshotSaveParamer.ImageFormat;
                    screenshotHighDef = saveParam.EAScreenshotSaveParamer.IsHighDefinitionCapture;
                    screenshotSaveMode = saveParam.EAScreenshotSaveParamer.SaveMode;
                    break;
                default:
                    screenshotFormat = saveParam.ScreenshotSaveParamer.ImageFormat;
                    screenshotHighDef = saveParam.ScreenshotSaveParamer.IsHighDefinitionCapture;
                    screenshotSaveMode = saveParam.ScreenshotSaveParamer.SaveMode;
                    break;
            }

            window.m_strCamName = camName;
            window.WindowName = camName;
            window.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"帧号：{window.m_nImageFrameID}" });

            DateTime now = DateTime.Now;
            string fileName;

            // 待检图单独目录，且始终保存：复检需要原图，不能受“只存 NG/只存 OK”的模式限制。
            // NG 与待检同时为真时按 NG 处理，避免同一片落两个目录。
            bool isReview = window.m_bIsReview && !window.m_bIsNG;
            bool newLayout = ImageStorageLayout.IsNewLayout(Project.Instance.paramPathSet.ProductMojuanPath);

            // 原图/大图在线扫判定产生前就要落盘，无法可靠归 OK/NG，统一进“中间图”；
            // EA 图和尺寸图在判定之后投递，按待检/N/OK 归档。
            bool isRollerCam = false;
            CamRole role;
            if (Project.Instance.baseProDevice != null &&
                Project.Instance.baseProDevice.TryGetCamRole(camIndex, out role))
            {
                isRollerCam = role == CamRole.模切主相机 || role == CamRole.模切从相机;
            }

            bool isIntermediate = newLayout && !isReview && !window.m_bIsNG &&
                                  flow != 图像流.EA图 && isRollerCam;

            // 抽样只控制 OK/中间图；NG、待检始终保存，缺陷小图不抽样。
            ImageSamplingConfig sampling = saveParam.SamplingParamer;
            bool samplingActive = sampling.Enabled &&
                                  sampling.Mode != ImageSamplingMode.关闭 &&
                                  (!isIntermediate || sampling.SampleIntermediate);
            bool sampledByRule = false;
            if (samplingActive && !isReview && !window.m_bIsNG)
            {
                sampledByRule = Project.Instance.ImageSampler.ShouldSave(
                    camIndex, window.m_nImageFrameID, isIntermediate, sampling, now);
            }

            bool sampledForName = samplingActive && sampledByRule;
            bool imageSampleAllow = !samplingActive || sampledByRule;
            bool screenshotSampleAllow = !sampling.SampleScreenshot || !samplingActive
                ? true
                : sampledByRule;

            string imageDir;
            string screenshotDir;
            string screenshotFileName;

            if (newLayout)
            {
                ImageVerdict verdict = isReview
                    ? ImageVerdict.待检
                    : window.m_bIsNG
                        ? ImageVerdict.NG
                        : isIntermediate ? ImageVerdict.中间图 : ImageVerdict.OK;

                ImageStream stream = flow == 图像流.大图
                    ? ImageStream.大图
                    : flow == 图像流.EA图 ? ImageStream.EA图 : ImageStream.原图;

                imageDir = ImageStorageLayout.GetImageDirectory(
                    Project.Instance.paramPathSet.ProductMojuanPath, camIndex, verdict,
                    ImageStorageLayout.GetCategoryFolderName(stream));
                screenshotDir = ImageStorageLayout.GetImageDirectory(
                    Project.Instance.paramPathSet.ProductMojuanPath, camIndex, verdict,
                    ImageStorageLayout.ScreenshotCategoryFolderName);

                fileName = ImageStorageLayout.BuildImageFileName(
                    window.m_nImageFrameID, window.m_nProductID, stream, verdict, sampledForName, now);
                screenshotFileName = ImageStorageLayout.BuildScreenshotFileName(
                    window.m_nImageFrameID, window.m_nProductID, stream, verdict, sampledForName, now, defectName, reviewName);

                // GuardPathLength 按带扩展名的完整路径估算；Halcon 落盘时会自动补扩展名
                fileName = Path.GetFileNameWithoutExtension(
                    ImageStorageLayout.GuardPathLength(imageDir, fileName + ".jpeg"));
                screenshotFileName = Path.GetFileNameWithoutExtension(
                    ImageStorageLayout.GuardPathLength(screenshotDir, screenshotFileName + ".jpeg"));
            }
            else
            {
                // 旧布局逐字符保持原样，升级时正在生产的卷继续按旧目录写
                fileName = window.m_nImageFrameID.ToString().PadLeft(5, '0') + "_" + window.m_nProductID + "_" + now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
                imageDir = isReview
                    ? Path.Combine(Project.Instance.paramPathSet.ProductMojuanPath, camName, subDir, "待检")
                    : Path.Combine(Project.Instance.paramPathSet.ProductMojuanPath, camName, subDir);
                screenshotDir = isReview
                    ? Path.Combine(Project.Instance.paramPathSet.ProductMojuanPath, camName, subDir + "截图", "待检")
                    : Path.Combine(Project.Instance.paramPathSet.ProductMojuanPath, camName, subDir + "截图");
                screenshotFileName = fileName;
            }

            window.m_imageSavePathInfo.Path = imageDir;
            window.m_imageSavePathInfo.FileName = fileName;
            window.m_imageSavePathInfo.FileFormat = imageFormat;
            window.m_imageSavePathInfo.IsShow = isShow;
            window.m_imageSavePathInfo.IsSave = isReview ||
                (SaveImageTool.GetIsSave(saveMode, window.m_bIsNG) &&
                 (window.m_bIsNG || imageSampleAllow));

            window.m_imageSavePathInfo.ScreenshotPath = screenshotDir;
            window.m_imageSavePathInfo.ScreenshotFileName = screenshotFileName;
            window.m_imageSavePathInfo.ScreenshotFileFormat = screenshotFormat;
            window.m_imageSavePathInfo.IsHighDefinitionCapture = screenshotHighDef;
            window.m_imageSavePathInfo.IsScreenshot = isReview ||
                (SaveImageTool.GetIsSave(screenshotSaveMode, window.m_bIsNG) &&
                 (window.m_bIsNG || screenshotSampleAllow));

            showQueue.DataQueue.Enqueue(window);
        }

        #endregion

        #region 仿真

        // 旧仿真取图（SimLoadImage / SimGrabByCam / SimRunOnce）已废弃。
        // 仿真改由 Frame_Simulation 的 SimCamera 从相机队列送图，与真机同一条路径。





        #endregion

        #region 待补齐的工艺部分

        /// <summary>
        /// 工位统计落盘。判定线程已经把快照入队，这里只负责出队写 CSV，
        /// 所以写盘再慢也不会阻塞判定。
        /// </summary>
        public override void DataSave()
        {
            ExecuteMethodClass.ExecuteMethod(() =>
            {
                lock (_dataSaveLock)
                {
                    if (!Project.Instance.Is_MojuanStart) return;

                    List<QualityData> snapshot;
                    if (Data.DefectStation_BindingDatasSave.TryDequeue(out snapshot))
                    {
                        List<string[]> rows = snapshot.ToDataList();
                        rows.Insert(0, Data.Station1_Title_Statistics.ToArray());
                        FileOperationCSV.WriteData_CSV(Data.Station1_StatisticsPath, rows, "缺陷检测工位数据统计");
                    }

                    if (Data.SizeStation_BindingDatasSave.TryDequeue(out snapshot))
                    {
                        List<string[]> rows = snapshot.ToDataList();
                        rows.Insert(0, Data.Station3_Title_Statistics.ToArray());
                        FileOperationCSV.WriteData_CSV(Data.Station3_StatisticsPath, rows, "极片尺寸工位数据统计");
                    }
                }
            });
        }

        /// <summary>停合片消费并清空 A/B 队列。清场与开始前都要先停消费者，避免并发 Dequeue。</summary>
        private void StopMergeConsumersAndClear()
        {
            _mergeConsumersStopped = true;
            lock (_mergeLock)
            {
                ProductDataResult ignored;
                while (Data.ALine_DieCutEAProduct.TryDequeue(out ignored)) { }
                while (Data.BLine_DieCutEAProduct.TryDequeue(out ignored)) { }
            }
        }

        /// <summary>结束排空时 A/B 已无法再配对：停合片消费并清空，随结束丢弃。</summary>
        public void ClearMergeQueueForStop()
        {
            int left = Data.ALine_DieCutEAProduct.Count + Data.BLine_DieCutEAProduct.Count;
            if (left > 0)
            {
                AppLog.Info("结束膜卷排空：合片队列仍有 " + left + " 片无法配对，随清场丢弃");
            }
            StopMergeConsumersAndClear();
        }

        /// <summary>
        /// 合片：外观工位 A/B 两面按到达顺序配成一片。
        /// 片差 = 背面片数 - 正面片数（配方），配对成功后进结果队列等 PLC 取走。
        /// </summary>
        public override void DataProcess()
        {
            ExecuteMethodClass.ExecuteMethod(() =>
            {
                if (_mergeConsumersStopped) return;

                lock (_mergeLock)
                {
                    if (_mergeConsumersStopped) return;

                    // 一个节拍里最多合 5 片，与激光模切一致；剩下的留到下个节拍
                    for (int i = 0; i < 5; i++)
                    {
                        if (!MergeOnce()) break;
                    }
                }
            });
        }

        /// <summary>返回 true 表示这一轮合了一片，可以继续下一轮。</summary>
        private bool MergeOnce()
        {
            if (Data.Craft == null) return false;
            if (Data.ALine_DieCutEAProduct.Count == 0) return false;
            if (Data.BLine_DieCutEAProduct.Count == 0) return false;

            // 按到达顺序配对，不看帧号。
            // 上下线是独立工位，各自计数，帧号互不相关；两者之间的在途片数由触发相位决定。
            // 按帧号相等配对会把不同片配成一对，且无法察觉。
            // 调用方持有 _mergeLock，Count→Dequeue 之间不会被清场线程插队。
            ProductDataResult aLine = Data.ALine_DieCutEAProduct.Dequeue();
            ProductDataResult bLine = Data.BLine_DieCutEAProduct.Dequeue();
            // 在途片按进入时的旧快照收尾：A/B 两面取最旧版本
            CraftParam_五金模切 craft = ResolveCraft(RecipeSnapshot.PickOldest(aLine?.RecipeSnapshot, bLine?.RecipeSnapshot));
            // 合片三态：任一面 NG 即 NG；否则任一面待检即待检；两面都 OK 才是 OK
            Frame_Core.业务参数类.FrameSettlementState verdict =
                Frame_Core.业务参数类.FrameSettlementRules.Combine(aLine.Verdict, bLine.Verdict);

            // 统计键沿用上线帧号，与上线结果点位口径一致
            long frameId = aLine.m_nImageFrameID;
            MessageNotify.AddCommLog(
                $"缺陷工位——合片完成，上线帧号{frameId}，下线帧号{bLine.m_nImageFrameID}");

            // 统计按“一片”计：总数是总片数，OK 排除待检，良率分母排除待检
            DieCutJudge.DataStatistical(Data.Station1_StatisticalData, frameId, verdict);

            // 分布同样按“一片”计：取 A/B 两面中优先级最高的那一个 NG 项，
            // 不逐缺陷累加——否则一片上有 3 个缺陷就记 3 次，占比会超过 100%。
            CountDefectDistribution(aLine, bLine);

            // 累计待检只在合片结论为待检（A/B 都无 NG）时累计；同名在两面只算一次。
            if (verdict == Frame_Core.业务参数类.FrameSettlementState.Review)
            {
                List<string> reviewNames = new List<string>();
                if (aLine?.reviewDefectNames != null) reviewNames.AddRange(aLine.reviewDefectNames);
                if (bLine?.reviewDefectNames != null) reviewNames.AddRange(bLine.reviewDefectNames);
                CountCumulativeReviewForDefect(reviewNames, "外观工位", craft);
            }

            // 累计 NG 按"片"计：A/B 两面同一类缺陷只算一次
            List<string> ngDefectNames = new List<string>();
            CollectNgDefectNames(aLine?.defectSummaries, ngDefectNames);
            CollectNgDefectNames(bLine?.defectSummaries, ngDefectNames);
            CountCumulativeNgForDefect(_station1DefectCumulativeNgCounts, ngDefectNames, true, "外观工位", craft);

            Data.DefectStation_BindingDatasSave.Enqueue(
                Data.Snapshot(Data.DefectCounts, Data.Station1_StatisticalData, false), 1);

            return true;
        }

        public override void ClearCutData(bool isSendPLC)
        {
            // 五金没有裁切工位；这里清的是缺陷/尺寸两个工位的结果与队列
            Data.Reset_DefectStation();
            ClearConsecutiveCounts();
            ClearCumulativeNgCounts();
            ResetAllResults();
            ClearSizeGroups();
        }

        public override void AlarmReset()
        {
            TJBJInfo.AlarmResetAll();
            Frame_Core.业务类.AlertCenter.ResetRun();
        }

        public override void SendStopAlarm(int index)
        {
        }

        public override void SendStopAlarm(string msg)
        {
        }

        public override void SendAlarm(int index)
        {
        }

        public override void SendAlarm(string msg)
        {
        }

        /// <summary>
        /// 底部状态栏（相机、光源、PLC、内存、CPU、磁盘）。
        /// 五金走 PLC，不装控制卡，因此没有控制卡条目；
        /// PLC 显示的是五金自己的 CIP 实例，不是激光那台 D 寄存器 PLC。
        /// </summary>
        public override List<StatusLabelItem> GetStatusBarInfo()
        {
            return ExecuteMethodClass.ExecuteMethod(() =>
            {
                List<StatusLabelItem> statusLabelItems = new List<StatusLabelItem>();

                Project.Instance.userManage.MonitorLogonOutTime();

                // 用户类型/用户ID 不再占状态栏位置：登录态由用户徽标（Form_Main.RefreshUserBadge）呈现，
                // 状态栏只保留设备连接与资源占用，横向空间不够时也不会挤掉设备状态。
                foreach (var item in Project.Instance.M_CamParam.l_CameraDevs)
                {
                    statusLabelItems.Add(new StatusLabelItem() { Text = item.CameraParameter.CameraName, Status = item.ConnStatus ? StatusLevel.Normal : StatusLevel.Alarm });
                }

                foreach (var item in Project.Instance.M_LightControllerParam.l_LightControllerDevs)
                {
                    statusLabelItems.Add(new StatusLabelItem() { Text = item.LightControllerParameter.LightControllerName, Status = item.ConnStatus ? StatusLevel.Normal : StatusLevel.Alarm });
                }

                // 五金自己的 PLC。取错实例（取到激光那台）会导致状态永远是红的或永远绿，现场极难发现。
                statusLabelItems.Add(new StatusLabelItem()
                {
                    Text = "PLC",
                    Status = Project.Instance.server_五金模切PLC?.InitState == true ? StatusLevel.Normal : StatusLevel.Alarm
                });

                MyMetrics.GetPrivateWorkingSetMB();
                MyMetrics.GetCpuPercentLikeTaskManager();
                statusLabelItems.Add(new StatusLabelItem() { Text = $"当前运行内存：{MyMetrics.fWorkingSetMBValue.ToString("00000.00")} MB", Status = StatusLevel.Normal });
                statusLabelItems.Add(new StatusLabelItem() { Text = $"当前CPU：{MyMetrics.fCpuValue.ToString("0000.00")}%", Status = StatusLevel.Normal });

                StateManage.CheckDriveFreeSpace();
                statusLabelItems.Add(new StatusLabelItem() { Text = $"磁盘剩余：{StateManage.DiskSpace}", Status = StateManage.DiskInterval });

                int index = 0;
                foreach (var item in statusLabelItems)
                {
                    item.Key = index++.ToString();
                }
                return statusLabelItems;
            }) ?? new List<StatusLabelItem>();
        }

        #endregion
    }
}
