using Frame_Core;
using Frame_Core.业务参数类;
using HalconDotNet;
using LogTool;
using System;
using System.Collections.Generic;

namespace Frame_Core.业务类
{
    /// <summary>
    /// 五金模切的设备业务对象：5 路相机、7 条流程。<br/>
    ///
    /// 流程内容（模块装配、运行处理）在 五金模切ProDevice.流程内容.cs，是从激光模切复制过来的独立一份：<br/>
    /// 两边互不影响，改一边不会动另一边。
    ///
    /// 7 条流程 = 2 裁图 + 2 极片EA + 3 尺寸。没有不取图的流程：<br/>
    /// 冲模由 PLC 自己完成，视觉侧不参与，因此每条流程都由相机出图驱动。
    /// </summary>
    partial class 五金模切ProDevice : DieCutFlowAlgorithmBase, IFrameFailureObservable
    {
        /// <summary>每帧失败策略：由 Server 订阅 FaultDetected，触发故障暂停。</summary>
        public FrameFailurePolicy FailurePolicy { get; private set; }

        public FailureSignalReporter FailureReporter
        {
            get { return _failureReporter; }
        }
        /// <summary>
        /// 配方。流程内容统一按基类取用：相机角色/槽位已经由设备画像决定，
        /// 流程代码不该知道自己跑在激光还是五金上。
        /// </summary>
        private CraftParam_DieCutBase m_craft => Project.Instance.craftBase as CraftParam_DieCutBase;

        /// <summary>配方保存后立即同步 V角插件启用位，不依赖下一帧兜底。</summary>
        public override void ApplyRecipeChange()
        {
            SyncV角插件启用();
        }

        /// <summary>模块失败/流程异常的去重上报：每 key 每卷只入队/告警一次。</summary>
        private readonly FailureSignalReporter _failureReporter = new FailureSignalReporter();

        /// <summary>算法无结果的日志限流：激光不使用本类，五金尺寸/裁图共用。</summary>
        private static readonly KeyedRateLimiter 算法失败日志限流 =
            new KeyedRateLimiter(MonotonicClock.NowMs, 256);

        /// <summary>裁图 NG 原因的日志限流：窗口红字仍每帧显示，文件日志 10 秒一条。</summary>
        private static readonly KeyedRateLimiter 裁图Ng日志限流 =
            new KeyedRateLimiter(MonotonicClock.NowMs, 256);

        /// <summary>流程内捕获异常的日志限流：堆栈首条立即写，之后同 key 10 秒一条。</summary>
        private static readonly KeyedRateLimiter 流程异常日志限流 =
            new KeyedRateLimiter(MonotonicClock.NowMs, 256);

        /// <summary>模块执行失败的统一出口：每 key 每卷只入队停机报警一次、告警一次。</summary>
        private void ReportModuleFailure(StopAlarmMessage alarm)
        {
            // 并行分支在 ThreadPool 上执行，ThreadStatic 作用域不可见，MarkFailure 会自动 no-op；
            // 主流程线程（EA 必需模块失败）才真正计入熔断。
            FrameOutcomeScope.MarkFailure(FrameFailureKind.RequiredModule,
                alarm == null ? "模块失败" : alarm.describe);

            _failureReporter.ReportModuleFailure(alarm, alarm == null ? "模块失败" : alarm.name,
                alarm == null ? "" : alarm.describe);
        }

        /// <summary>算法无结果的统一日志出口。计数不因限流丢失，放行行带累计次数。</summary>
        private static void LogAlgorithmFailure(string message)
        {
            long total;
            // 运行消息里可能带本帧数值；key 只取到 "---" 前的流程/模块，避免每帧生成新 key。
            string key = message ?? "";
            int split = key.IndexOf("---", StringComparison.Ordinal);
            if (split > 0) key = key.Substring(0, split);

            if (算法失败日志限流.ShouldLog(key, 10000, out total))
            {
                AppLog.Debug(message + $"（累计 {total} 次）");
            }
        }

        /// <summary>裁图 NG 原因的日志出口：窗口红字由调用方照常显示，这里只收敛文件/日志页。</summary>
        private static void LogCropNgReason(int camID, string reason)
        {
            LogCropNgReason(camID, reason, reason);
        }

        /// <summary>
        /// 原因文本带每帧变化的数值时用固定 key：否则限流器会被动态 key 冲垮，
        /// 每次调用都当成新 key 立即放行，等于没限流。
        /// </summary>
        private static void LogCropNgReason(int camID, string key, string reason)
        {
            long total;
            string fullKey = camID + "|" + (key ?? "");
            if (裁图Ng日志限流.ShouldLog(fullKey, 10000, out total))
            {
                AppLog.Debug($"裁图NG（相机 {camID}）：{reason}（累计 {total} 次）");
            }
        }

        /// <summary>流程内捕获异常的日志出口：首条带堆栈，之后同 key 只写一行累计；告警每卷一次。</summary>
        private void LogFlowException(int processId, string context, Exception ex)
        {
            long total;
            string key = processId + "|" + (context ?? "");
            if (流程异常日志限流.ShouldLog(key, 10000, out total))
            {
                AppLog.Error($"{context} 流程{processId}（累计 {total} 次）", ex);
            }

            _failureReporter.ReportFlowException(key, context ?? "流程异常",
                ex == null ? "" : ex.Message);
        }

        /// <summary>ProcessID → 流程种类。仿真单步按“裁图→EA→尺寸”分组时用，不靠流程顺序猜。</summary>
        private readonly Dictionary<int, ProcessKind> ProcessKinds = new Dictionary<int, ProcessKind>();

        public override bool TryGetProcessKind(int processId, out ProcessKind kind)
        {
            return ProcessKinds.TryGetValue(processId, out kind);
        }

        public 五金模切ProDevice()
            : this(DeviceProfileRegistry.Resolve(MaterialCrafEnum.五金模切))
        {
        }

        /// <summary>
        /// 相机槽位全部来自设备画像。下标必须连续，与 M_CamParam.l_CameraDevs 的顺序一一对应。
        /// 相机出图回调由 Project.Init 在 INIPro/INIProduct 之后统一绑定（BindCamImageSource），
        /// 这里不再重复绑定：重复绑没有副作用，但会让人误以为"注释掉这行就断开了相机链路"。
        /// </summary>
        public 五金模切ProDevice(IDeviceProfile profile)
        {
            if (profile == null) throw new ArgumentNullException("profile");

            FailurePolicy = new FrameFailurePolicy();
            m_nCamCount = profile.CameraCount;
            m_nProcessCount = profile.ProcessCount;
            for (int i = 0; i < m_nCamCount; i++)
            {
                CamSlotDef slot = profile.CamSlots[i];
                m_DicCamOperaParam[i] = slot.NewParam();
            }

            // 与激光模切同一个 Halcon 全局设置：关闭 region 自动裁剪，
            // 否则超出图像范围的 region/ROI 会被 Halcon 静默截断，测量结果与激光不一致。
            HOperatorSet.SetSystem("clip_region", "false");

            INIPro();
        }

        /// <summary>
        /// 复位 + 换配方。Server 的 Reset() 会调这里，必须清掉每路相机参数里挂的图像队列/缓存，
        /// 否则上一卷的图（含 EA 缓存）会留在队列里被下一卷取走。
        /// </summary>
        public override bool INIProduct()
        {
            try
            {
                foreach (var item in m_DicCamOperaParam)
                {
                    item.Value?.Dispose();
                }

                // 复位等于"重新数片"：上下线两个独立工位各自归零，重新从 1 开始。
                业务参数类.五金模切帧序号.Reset();

                // 配方加载/换卷后按开关落一次插件启用位。
                SyncV角插件启用();
                return true;
            }
            catch (Exception ee)
            {
                AppLog.Error("五金模切初始化系统数据报错：\n" + ee);
                return false;
            }
        }

        public override void BuildProcessServiceList()
        {
            IDeviceProfile profile = DeviceProfileRegistry.Resolve(Project.Instance.systemInfo.CraftType);

            // 流程清单可能因换配方重建：先清空 source 表，再逐条登记。
            FailurePolicy.BeginRegistration();

            foreach (ProcessSpec spec in profile.BuildProcessList())
            {
                int id = Project.Instance.CreateProcess();
                ProcessServices service = Project.Instance.GetProcessServiceById(id);
                service.process.processInfo.CameraID = spec.CameraIndex;
                service.process.processInfo.ProcessName = spec.ProcessName;
                ProcessKinds[service.process.processInfo.ProcessID] = spec.Kind;

                DelegateINIProcess onInit;
                DelegateRUNProcess onRun;
                ResolveProcessHandlers(spec.Kind, out onInit, out onRun);
                if (onInit != null) service.m_eventINIProcess += onInit;
                if (onRun != null) service.m_eventRUNProcess += onRun;

                service.InitProcess();
                service.OutcomeSink = FailurePolicy;
                FailurePolicy.RegisterSource(service);
                service.OpeningThread();
            }

            // 模块参数按实例文件重建后，重注入位置跟随来源（[XmlIgnore] 字段不会被 XML 带回）
            RefreshFollowSources();
        }

        /// <summary>
        /// 流程种类 → 本机型的装配与运行实现。
        /// 取图流程靠 process.processInfo.CameraID 定位相机，不按下标猜——同一种流程会出现在多路相机上。
        /// </summary>
        private void ResolveProcessHandlers(ProcessKind kind, out DelegateINIProcess onInit, out DelegateRUNProcess onRun)
        {
            onInit = null;
            onRun = null;

            switch (kind)
            {
                // 线扫主/从：裁拼大图 + 产出极片 EA
                case ProcessKind.相机裁图:
                    onInit = InitCropProcess;
                    onRun = RunCropProcess;
                    return;

                // 极片 EA：吃裁图流程产出的 EA 图
                case ProcessKind.极片EA:
                    onInit = InitEaProcess;
                    onRun = RunEaProcess;
                    return;

                // 尺寸 1~3
                case ProcessKind.极片尺寸检测:
                    onInit = InitSizeProcess;
                    onRun = RunSizeProcess;
                    return;
                case ProcessKind.极片尺寸带极耳检测:
                    onInit = InitSizeTabProcess;
                    onRun = RunSizeTabProcess;
                    return;

                default:
                    throw new NotSupportedException("五金模切未实现该流程种类：" + kind);
            }
        }
    }
}