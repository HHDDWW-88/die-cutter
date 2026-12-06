using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using DevMgmt;
using DevMgmt.Cameras.Models;
using Frame_Core;
using Frame_MetalRun;
using Frame_Simulation;
using Frame_Simulation.Config;

namespace Mef_VisionFrame.Simulation
{
    /// <summary>
    /// 宿主侧的仿真启动器。它的唯一职责是"把核心层的相机抽象与仿真实现接起来"：
    /// 核心层只暴露两个静态委托（SimInitialize / SimImageDirResolver），
    /// 具体用哪个仿真实现由这里决定，因此 Frame_Core 不认识 Frame_Simulation。
    /// </summary>
    public static class SimBootstrap
    {
        public static SimulationRuntime Runtime { get; private set; }

        /// <summary>
        /// 仿真启动被阻断。宿主据此决定是否中止主界面构建——
        /// 不要用 INIProject 的返回值判断，它过去一直被忽略。
        /// </summary>
        public static bool Blocked { get; private set; }

        public static bool IsSimulation
        {
            get
            {
                try { return Project.Instance.systemInfo.RunMode == RunModeEnum.Simulation; }
                catch { return false; }
            }
        }

        /// <summary>在 Program.Main 里挂上，INIProject 会在连接相机之前调用。</summary>
        public static void Attach()
        {
            CameraDevExtensions.SimInitialize = Initialize;
            CameraDevExtensions.SimImageDirResolver = ResolveImageDir;
        }

        /// <summary>最近一次阻断原因。供启动阶段的配置窗口显示标题，不再靠弹窗转述。</summary>
        public static string LastBlockReason { get; private set; }

        /// <summary>
        /// 启动时未满足、但不该阻断的仿真条件（典型：图片目录没配/目录里没图）。
        /// 由主界面顶部提示条展示，用户自己进相机设置改完即可，不需要重启。
        /// </summary>
        public static IReadOnlyList<string> StartupWarnings { get; private set; } = new string[0];

        /// <summary>
        /// 相机设置保存后重新指向图片目录：不重建相机、不重启进程，下一次取图就用新目录。
        /// 仿真的"改完立刻能跑"就靠这一句。
        /// </summary>
        public static void ReloadImageDirs()
        {
            if (!IsSimulation || Runtime == null) return;

            Runtime.ReloadImageSets(ResolveSpec, EnumerateDevices());
            RefreshImageProbes();
        }

        /// <summary>最近一次仿真体检输入（含图片尺寸探测）。开始前校验只读这份缓存。</summary>
        public static SimCheckInput LastCheckInput { get; private set; }

        /// <summary>重新扫描图片目录头信息，不启动服务端、不重建相机。</summary>
        public static void RefreshImageProbes()
        {
            try
            {
                SimulationConfig cfg = Runtime != null ? Runtime.Config : SimulationConfig.Load();
                LastCheckInput = BuildCheckInput(cfg);
            }
            catch
            {
                // 提示条/开始校验不能因为探测异常影响主流程
            }
        }

        /// <summary>
        /// 体检里没有阻断项时，把 Warning 项收集成可展示的文本；有阻断项则由 Block 负责。
        /// </summary>
        private static void CaptureWarnings(SimCheckResult check)
        {
            StartupWarnings = check.Entries
                .Where(e => e.Level == SimCheckLevel.Warning)
                .Select(e => e.Item + "：" + e.Message)
                .ToList();
        }

        private static void AppendStartupWarning(string warning)
        {
            if (string.IsNullOrEmpty(warning)) return;

            var list = StartupWarnings == null
                ? new List<string>()
                : new List<string>(StartupWarnings);
            list.Add(warning);
            StartupWarnings = list;
        }

        /// <summary>
        /// 旧配置迁移：历史默认给下线扫 500ms 触发偏移，用来保证“上线先取号”。
        /// 上下线改为独立工位后这个先后关系不再存在；只把恰好等于历史默认 500 的值归零，
        /// 自定义偏移保留，允许现场有意测试不同触发相位。不写回配置文件，每次启动提示一次。
        /// </summary>
        private static string NormalizeLegacyLineScanOffset(SimulationConfig cfg)
        {
            if (cfg == null || cfg.TriggerOffsetMs == null) return null;

            MaterialCrafEnum craft;
            try { craft = Project.Instance.systemInfo.CraftType; }
            catch { return null; }
            if (craft != MaterialCrafEnum.五金模切) return null;

            int offset;
            if (!cfg.TriggerOffsetMs.TryGetValue("下线扫", out offset) || offset != 500) return null;

            cfg.TriggerOffsetMs["下线扫"] = 0;
            return "旧仿真配置的下线扫触发偏移 500ms 已取消：上下线改为独立工位，按 0ms 同拍触发。";
        }

        private static void ReportConfigMigration(string warning)
        {
            AppendStartupWarning(warning);
            if (string.IsNullOrEmpty(warning) || Runtime == null || Runtime.Recorder == null) return;

            Runtime.Recorder.Plc(Frame_Simulation.Log.SimRecordKind.Info, "[配置]", warning);
        }

        /// <summary>
        /// 阻断的唯一出口：只记录原因并置标志，不弹任何框。
        /// 启动链路只允许一个 UI 出口，否则会出现"体检弹一次、启动失败再弹一次"的引用式提示。
        /// </summary>
        public static void Block(string title, string detail)
        {
            LastBlockReason = string.IsNullOrEmpty(detail) ? title : title + "：" + detail;
            Blocked = true;
        }

        /// <summary>
        /// 只重跑体检，不启动任何服务端：用户改完配置后用它复查，避免重复起 PLC 服务端。
        /// </summary>
        public static bool Recheck()
        {
            SimulationConfig cfg = SimulationConfig.Load();
            string legacyWarning = NormalizeLegacyLineScanOffset(cfg);
            SimCheckResult check = StartupChecker.Check(cfg, BuildCheckInput(cfg));

            if (check.HasBlocking)
            {
                LastBlockReason = check.Report();
                Blocked = true;
                return false;
            }

            // 通过（或只有警告）：警告进主界面提示条，不阻断启动。
            CaptureWarnings(check);
            ReportConfigMigration(legacyWarning);
            Blocked = false;
            LastBlockReason = null;
            return true;
        }

        /// <summary>
        /// 返回 false 表示体检有阻断项，INIProject 必须中止——否则后面会去连真机或直接崩。
        /// </summary>
        public static bool Initialize()
        {
            // 无论本次是仿真还是自动，先复位仿真专属静态状态：
            // 同一进程重新初始化时，上一轮留下的断链位/采样开关不能带进新模式。
            PLCCommunicationBase.SimulationLinkDown = false;
            Frame_Core.业务参数类.五金模切帧计时.Enabled = false;

            if (!IsSimulation)
            {
                // 同一进程重新初始化时，把仿真关闭的过程 CSV 开关恢复，避免带进生产模式
                FileOperationCSV.WriteEnabled = true;
                return true;
            }

            try
            {
                SimulationConfig cfg = SimulationConfig.Load();
                string legacyWarning = NormalizeLegacyLineScanOffset(cfg);

                // 过程数据写盘总开关：仿真默认关闭，避免单卷 72h 写满磁盘。
                // 必须在任何 Server/流程写出第一行 CSV 之前设置。
                FileOperationCSV.WriteEnabled = cfg.WriteProcessCsv;

                SimCheckInput input = BuildCheckInput(cfg);

                SimCheckResult check;
                Runtime = SimulationRuntime.Create(cfg, input, out check);

                if (check.HasBlocking)
                {
                    LastBlockReason = check.Report();
                    Blocked = true;
                    return false;
                }

                // 图片目录缺失之类只提示不阻断：启动照常，用户在主界面里改完即生效。
                CaptureWarnings(check);
                ReportConfigMigration(legacyWarning);

                // 符号表来自当前机型自己的点位表：仿真层不认识机型，
                // 新增机型只要实现 IPLCAddressTable 并让它的 PLC 服务转出即可。
                Runtime.PlcTagProvider = () =>
                {
                    PLCCommunicationBase plc = Project.Instance.当前PLC;
                    return plc == null ? new string[0] : plc.GetRegisterSymbols();
                };

                // PLC 服务端必须在客户端 Connect 之前启动，这里已经是最后的安全时机。
                // 协议形态由当前 PLC 通道声明，宿主不再判断机型。
                bool useCip = Project.Instance.PlcUseCip;
                if (!Runtime.StartPlcServer(useCip))
                {
                    Block("PLC 仿真服务端启动失败",
                        "无法监听端口 " + cfg.PlcServerPort + "，请关闭占用该端口的程序。");
                    return false;
                }

                // 符号型机型必须有符号表：空表意味着每次写入都会失败，累计 3 次后客户端
                // 自行断链并报警。新机型忘记实现 IPLCAddressTable 时在这里就阻断。
                if (useCip)
                {
                    Frame_Simulation.Plc.SimPlcServerCip cip =
                        Runtime.PlcServer as Frame_Simulation.Plc.SimPlcServerCip;
                    if (cip == null || cip.RegisteredTags.Count == 0)
                    {
                        Block("缺少 PLC 符号表",
                            "当前机型的点位表未实现 IPLCAddressTable 或符号表为空，PLC 写入会全部失败。");
                        return false;
                    }
                }

                // 把 PLC 客户端指向本地服务端：Init_Dev 稍后才会 Connect，
                // 这里覆写地址与端口是最省事且不影响真机配置的办法。
                PointPlcClientToLocal(cfg.PlcServerPort);

                // 仿真触发源 = 流程是否在运行；未点运行不产图，与真机"无触发不开采"一致。
                // 五金暂停时 Orchestrator 已冻结；TriggerPaused 再挡一次残留信号。
                // 激光保持原来的“运行即产图”，不增加门控。
                bool metal = Project.Instance.systemInfo.CraftType == MaterialCrafEnum.五金模切;
                Runtime.TriggerWhen = metal
                    ? (Func<bool>)(() => Project.Instance.Is_Run
                        && !Runtime.TriggerPaused
                        && !Runtime.OperatorTriggerStopped
                        && Frame_Core.业务参数类.五金模切帧门控.Accepting)
                    : (() => Project.Instance.Is_Run && !Runtime.OperatorTriggerStopped);

                // 五金：把三路工位的帧序号、发送队列与视觉耗时做成只读快照给界面。
                // 激光不注入，界面显示"未接入"并保持原布局，与改造前行为一致。
                if (Project.Instance.systemInfo.CraftType == MaterialCrafEnum.五金模切)
                {
                    Runtime.StationStateProvider = Build五金StationStates;
                    Frame_Core.业务参数类.五金模切帧计时.Enabled = true;
                    Runtime.TimingProvider = Build五金TimingStates;
                    Runtime.PlcLinkSwitcher = Switch五金PlcLink;
                    Runtime.HeartbeatPulseProvider =
                        () => Frame_Core.业务参数类.PLC心跳状态.LastSuccessMs;
                }
                else
                {
                    // 真机/激光不采样：所有计时入口首行返回。
                    Frame_Core.业务参数类.五金模切帧计时.Enabled = false;
                }

                CameraDevExtensions.SimCameraFactory = Runtime.BuildCameraFactory(ResolveSpec);

                // 控制卡：仿真提供自己的实现，替掉画像里的 0640 板卡。
                // 时机必须在 Init_Dev 之前——控制卡是 Server 构造的前置条件，
                // 换完画像后"卡是否可用"就不再取决于这台机器有没有插板卡。
                IDeviceProfile realProfile = DeviceProfileRegistry.Resolve(Project.Instance.systemInfo.CraftType);
                DeviceProfileRegistry.Override(new SimDeviceProfile(realProfile, new SimControlCard(Runtime.Recorder)));

                // 五金：尺寸帧号改从"产品令牌"取（上线放行时发出）。
                // 于是"尺寸落后于线扫"由输送延时自然产生，落后几片 = 队列深度，不计算片数。
                // 激光不注入，Size.NextFrameIdProvider 保持 null，行为不变。
                if (Project.Instance.systemInfo.CraftType == MaterialCrafEnum.五金模切)
                {
                    Frame_Core.业务参数类.五金模切帧序号.Size.NextFrameIdProvider =
                        () => Runtime.Orchestrator.TakeSizeFrameId();

                    // 令牌只沿"下线 → 尺寸"传递。上下线是两个独立工位，
                    // 不再用上线号给下线设上限，尺寸号自然也不会越过下线。
                    Frame_Core.业务参数类.LineScanFrameSequencer.DownFrameAssigned =
                        id => Runtime.Orchestrator.EnqueueDownProduct(id);

                    // 换卷/复位时丢掉在途产品，避免换卷前的那几片被当成新片送进尺寸。
                    Frame_Core.业务参数类.五金模切帧序号.OnProductsCleared =
                        () => Runtime.Orchestrator.ClearProducts();
                }

                Runtime.Start();
                return true;
            }
            catch (Exception ex)
            {
                Block("仿真初始化异常", ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 五金仿真界面的三列状态：帧号来自序号器，队列状态来自三条结果通道。
        /// 只读快照，不做任何处置——界面不能成为第二个能改运行时状态的地方。
        /// </summary>
        private static IReadOnlyList<Frame_Simulation.SimStationState> Build五金StationStates()
        {
            var lineScan = Frame_Core.业务参数类.五金模切帧序号.LineScan;
            var size = Frame_Core.业务参数类.五金模切帧序号.Size;

            string upCameras, downCameras, sizeCameras;
            ResolveStationCameras(out upCameras, out downCameras, out sizeCameras);

            // 上下线扫各自帧队列的当前排队数（alreadyDealGrabImage）。
            // 尺寸工位没有帧队列，传 -1，界面显示“—”。
            int upQueue = GetFrameQueueDepth(CamRole.模切主相机);
            int downQueue = GetFrameQueueDepth(CamRole.模切从相机);

            BaseProParam upParam = GetCameraParam(CamRole.模切主相机);
            BaseProParam downParam = GetCameraParam(CamRole.模切从相机);
            int sizeBudgetMb = Frame_Core.业务参数类.五金模切内存预算读取.GetSizeGroupMegabytes();
            int sizeDropped = 0;
            try
            {
                foreach (var pair in Project.Instance.baseProDevice.m_DicCamOperaParam)
                {
                    var sizeParam = pair.Value as Frame_Core.业务参数类.五金模切SizeParam;
                    if (sizeParam != null) sizeDropped += sizeParam.DroppedFrames;
                }
            }
            catch { }

            // 状态文字写成谓语完整的短句：界面只负责加"相机/帧号/帧队列/状态"标签，不再让人猜字段含义。
            return new[]
            {
                MakeState("上线扫", upCameras, lineScan.UpFrameId, upQueue,
                    "每帧 +1", FormatBuffer(upParam), upParam == null ? 0 : upParam.DroppedFrames,
                    Server_五金模切.UpResultChannel),

                MakeState("下线扫", downCameras, lineScan.DownFrameId, downQueue,
                    "独立计数", FormatBuffer(downParam), downParam == null ? 0 : downParam.DroppedFrames,
                    Server_五金模切.DownResultChannel),

                MakeState("尺寸工位", sizeCameras, size.CurrentFrameId, -1,
                    "未封组 " + size.OpenGroupCount + " 个，最近封组缺 " + size.LastWindowMissing + " 路"
                        + "，丢令牌 " + (Runtime == null || Runtime.Orchestrator == null ? 0 : Runtime.Orchestrator.DroppedProducts),
                    sizeBudgetMb > 0 ? string.Format("组预算 {0}MB，丢帧 {1}", sizeBudgetMb, sizeDropped) : "预算未配置",
                    sizeDropped, Server_五金模切.SizeResultChannel),
            };
        }

        private static string FormatBuffer(BaseProParam param)
        {
            if (param == null) return "—";
            int pending = param.QueueGrabImage.Count + param.alreadyDealGrabImage.Count;
            int limit = param.MaxPendingFrames;
            return limit > 0 ? string.Format("缓冲 {0}/{1} 帧", pending, limit) : "预算未配置";
        }

        private static BaseProParam GetCameraParam(CamRole role)
        {
            try
            {
                var device = Project.Instance.baseProDevice;
                if (device == null) return null;
                int camIndex;
                if (!device.TryGetCamIndex(role, 0, out camIndex)) return null;
                BaseProParam param;
                return device.m_DicCamOperaParam.TryGetValue(camIndex, out param) ? param : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// 读某条线扫相机帧队列的当前排队数。帧队列 = 相机回调验收后等待视觉流程处理的
        /// alreadyDealGrabImage；不含相机原始队列 QueueGrabImage。
        /// </summary>
        private static int GetFrameQueueDepth(CamRole role)
        {
            try
            {
                var device = Project.Instance.baseProDevice;
                if (device == null) return -1;

                int camIndex;
                if (!device.TryGetCamIndex(role, 0, out camIndex)) return -1;

                BaseProParam param;
                if (!device.m_DicCamOperaParam.TryGetValue(camIndex, out param) || param == null)
                    return -1;

                return param.alreadyDealGrabImage.Count;
            }
            catch
            {
                return -1;
            }
        }


        /// <summary>
        /// 仿真 PLC 链路开关。connected=false：置断链位，心跳/结果写全部失败；
        /// connected=true：恢复写，并让因连续失败暂停的结果通道重新发布。
        ///
        /// 断链位是 PLC 客户端层的仿真开关，不改服务端监听：服务端照常存在，
        /// 但客户端不再发报文，所以心跳点停止、发布器 3 次失败后暂停、队列只增不减。
        /// </summary>
        private static bool Switch五金PlcLink(bool connected)
        {
            PLCCommunicationBase.SimulationLinkDown = !connected;

            if (connected)
            {
                Server_五金模切 server = ProjectFactory.F_Server == null
                    ? null
                    : ProjectFactory.F_Server.WorkServerBase as Server_五金模切;
                server?.ResumeResultPublisherAfterPlcLinkRestored();
            }

            return true;
        }

        /// <summary>
        /// 三工位视觉耗时快照：固定顺序 上线扫 / 下线扫 / 尺寸。
        /// 计时键在 Frame_Core 里带工位，这里只做名称映射，仿真层不认识枚举。
        /// </summary>
        private static IReadOnlyList<Frame_Simulation.SimStationTimingState> Build五金TimingStates()
        {
            Frame_Core.业务参数类.FrameTimingSnapshot[] snapshots =
                Frame_Core.业务参数类.五金模切帧计时.GetSnapshot();

            // 三工位都展示“单站能力”：口径是 1000/纯视觉流程平均耗时，
            // 线扫=裁图+EA 工作，尺寸=Halcon 流程；不含排队、等齐、线程交接。
            return new[]
            {
                ToSimTiming("上线扫", snapshots[0]),
                ToSimTiming("下线扫", snapshots[1]),
                ToSimTiming("尺寸工位", snapshots[2]),
            };
        }

        private static Frame_Simulation.SimStationTimingState ToSimTiming(
            string name, Frame_Core.业务参数类.FrameTimingSnapshot snapshot)
        {
            return new Frame_Simulation.SimStationTimingState
            {
                Name = name,
                Version = snapshot.Version,
                Count = snapshot.Count,
                FrameIds = snapshot.FrameIds,
                ElapsedMs = snapshot.ElapsedMs,
                ProcessElapsedMs = snapshot.ProcessElapsedMs,
                Verdicts = ToSimVerdicts(snapshot.Verdicts),
                ThroughputPerSecond = snapshot.ThroughputPerSecond,
                LastMs = snapshot.LastMs,
                AvgMs = snapshot.AvgMs,
                MinMs = snapshot.MinMs,
                MaxMs = snapshot.MaxMs,
                ProcessLastMs = snapshot.ProcessLastMs,
                ProcessAvgMs = snapshot.ProcessAvgMs,
                ProcessMinMs = snapshot.ProcessMinMs,
                ProcessMaxMs = snapshot.ProcessMaxMs,
                VisionElapsedMs = snapshot.VisionElapsedMs,
                VisionLastMs = snapshot.VisionLastMs,
                VisionAvgMs = snapshot.VisionAvgMs,
                VisionMinMs = snapshot.VisionMinMs,
                VisionMaxMs = snapshot.VisionMaxMs,
            };
        }

        private static Frame_Simulation.SimTimingVerdict[] ToSimVerdicts(
            Frame_Core.业务参数类.FrameSettlementState[] verdicts)
        {
            if (verdicts == null) return new Frame_Simulation.SimTimingVerdict[0];

            var result = new Frame_Simulation.SimTimingVerdict[verdicts.Length];
            for (int i = 0; i < verdicts.Length; i++)
            {
                if (verdicts[i] == Frame_Core.业务参数类.FrameSettlementState.Ng)
                    result[i] = Frame_Simulation.SimTimingVerdict.Ng;
                else if (verdicts[i] == Frame_Core.业务参数类.FrameSettlementState.Review)
                    result[i] = Frame_Simulation.SimTimingVerdict.Review;
                else
                    result[i] = Frame_Simulation.SimTimingVerdict.Ok;
            }
            return result;
        }

        /// <summary>
        /// 三列各配哪些相机：按相机在仿真配置里的角色划分，
        /// 不按相机创建顺序取索引（顺序是 下线→上线→尺寸），也不按名字猜。
        /// 上线 = 发令相机，尺寸 = 领令相机，下线 = 其余相机（既不发放也不领取产品令牌）。
        /// </summary>
        private static void ResolveStationCameras(out string up, out string down, out string size)
        {
            SimulationConfig cfg = Runtime == null ? null : Runtime.Config;
            List<string> all = CameraNames();

            List<string> producers = InBoth(all, cfg == null ? null : cfg.ProductProducerCameras);
            List<string> consumers = InBoth(all, cfg == null ? null : cfg.ProductConsumerCameras);

            // 右列变窄后相机名用紧凑分隔，避免每个工位列内再换行。
            up = string.Join("/", producers);
            size = string.Join("/", consumers);
            down = string.Join("/", all.Where(n => !producers.Contains(n) && !consumers.Contains(n)));
        }

        /// <summary>实际相机与配置名单的交集，顺序以实际相机为准。</summary>
        private static List<string> InBoth(List<string> all, List<string> wanted)
        {
            if (wanted == null || wanted.Count == 0) return new List<string>();
            return all.Where(n => wanted.Contains(n)).ToList();
        }

        private static List<string> CameraNames()
        {
            return EnumerateDevices()
                .Select(d => d.CameraParameter == null ? null : d.CameraParameter.CameraName)
                .Where(n => !string.IsNullOrEmpty(n))
                .ToList();
        }

        private static Frame_Simulation.SimStationState MakeState(
            string name, string cameras, int frameId, int frameQueueDepth,
            string stage, string bufferText, int droppedFrames, PlcResultChannel channel)
        {
            PlcResultItem head;
            bool hasHead = channel.TryPeek(out head);

            return new Frame_Simulation.SimStationState
            {
                Name = name,
                Cameras = cameras,
                FrameId = frameId,
                FrameQueueDepth = frameQueueDepth,
                Stage = stage,
                BufferText = bufferText,
                DroppedFrames = droppedFrames,
                QueueDepth = channel.Count,
                QueueCapacity = channel.Capacity,
                QueueState = channel.IsPaused ? "发布暂停" : (hasHead ? "发送中" : "空闲"),
                QueueHeadFrameId = hasHead ? head.FrameId : 0,
                QueueHeadAttempts = hasHead ? head.Attempts : 0,
                LastSentFrameId = channel.LastCompletedFrameId,
            };
        }

        /// <summary>仿真下 PLC 客户端连本地回环，端口与刚刚启动的服务端保持一致。</summary>
        private static void PointPlcClientToLocal(int port)
        {
            if (Project.Instance.systemInfo.CraftType == MaterialCrafEnum.五金模切)
            {
                if (Project.Instance.M_PLCDevParam_五金 == null) return;
                Project.Instance.M_PLCDevParam_五金.IsConnect = true;
                Project.Instance.M_PLCDevParam_五金.PLC_IP = "127.0.0.1";
                Project.Instance.M_PLCDevParam_五金.DevPort = port;
                return;
            }

            if (Project.Instance.M_PLCDevParam == null) return;
            Project.Instance.M_PLCDevParam.IsConnect = true;
            Project.Instance.M_PLCDevParam.PLC_IP = "127.0.0.1";
            Project.Instance.M_PLCDevParam.DevPort = port;
        }

        private static SimCheckInput BuildCheckInput(SimulationConfig cfg)
        {
            SimCheckInput input = new SimCheckInput
            {
                PlcPort = cfg.PlcServerPort,
                DataRoot = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, cfg.DataRootName),
                LightConfigured = true,      // 光源不参与仿真，配置存在与否只影响提示
                MotionCardConfigured = true  // 由 SimDeviceProfile + SimControlCard 兑现，不是假定
            };

            // 线扫两路常指向同一目录：同一目录只探测一次，避免重复读大图头。
            Dictionary<string, SimImageProbeResult> probeCache =
                new Dictionary<string, SimImageProbeResult>(StringComparer.OrdinalIgnoreCase);

            foreach (CameraDev dev in EnumerateDevices())
            {
                string dir = ResolveImageDir(dev.CameraParameter);
                string name = dev.CameraParameter == null ? null : dev.CameraParameter.CameraName;

                SimImageProbeResult probe;
                if (!probeCache.TryGetValue(dir, out probe))
                {
                    probe = SimImageSizeProbe.ProbeDirectory(dir);
                    probeCache[dir] = probe;
                }

                int expectedW = dev.CameraParameter == null ? 0 : dev.CameraParameter.ImageWidth;
                int expectedH = dev.CameraParameter == null ? 0 : dev.CameraParameter.ImageHeight;
                bool mismatchAllowed = cfg != null && cfg.AllowCameraResolutionMismatch;

                SimImageSize overrideSize;
                if (cfg != null && cfg.ImageSizeOverrides != null &&
                    !string.IsNullOrEmpty(name) && cfg.ImageSizeOverrides.TryGetValue(name, out overrideSize) &&
                    overrideSize != null && overrideSize.Width > 0 && overrideSize.Height > 0)
                {
                    // 显式声明仿真图的实际尺寸：按声明值比较，不再对真机分辨率报错。
                    expectedW = overrideSize.Width;
                    expectedH = overrideSize.Height;
                    mismatchAllowed = true;
                }

                input.Cameras.Add(new SimCameraCheckItem
                {
                    Name = name,
                    ImageDir = dir,
                    ImageCount = CountImages(dir),
                    ExpectedWidth = expectedW,
                    ExpectedHeight = expectedH,
                    ActualWidth = probe == null ? 0 : probe.SampleWidth,
                    ActualHeight = probe == null ? 0 : probe.SampleHeight,
                    ProbeAvailable = probe == null || probe.Available,
                    ProbeError = probe == null ? null : probe.Error,
                    DistinctSizeCount = probe == null ? 0 : probe.DistinctSizeCount,
                    ResolutionMismatchAllowed = mismatchAllowed
                });
            }

            LastCheckInput = input;
            return input;
        }

        private static IEnumerable<CameraDev> EnumerateDevices()
        {
            try
            {
                if (Project.Instance.M_CamParam == null || Project.Instance.M_CamParam.l_CameraDevs == null)
                    return Enumerable.Empty<CameraDev>();

                return Project.Instance.M_CamParam.l_CameraDevs.Cast<CameraDev>().ToList();
            }
            catch
            {
                return Enumerable.Empty<CameraDev>();
            }
        }

        private static SimCameraSpec ResolveSpec(CameraDev dev)
        {
            if (dev == null || dev.CameraParameter == null) return null;

            string name = dev.CameraParameter.CameraName;
            int offsetMs = ResolveTriggerOffset(name);

            // 偏移必须留在记录里：帧号会因校验推迟，光看帧号无法判断"图像到底晚没晚"。
            var recorder = Runtime == null ? null : Runtime.Recorder;
            if (recorder != null)
                recorder.Cam(Frame_Simulation.Log.SimRecordKind.Info, "编排",
                    string.Format("触发偏移 {0}(#{1}) → {2}ms", name, dev.CameraParameter.ID, offsetMs));

            return new SimCameraSpec
            {
                Name = name,
                ImageDir = ResolveImageDir(dev.CameraParameter),
                OffsetMs = offsetMs,
                Role = ResolveRole(name)
            };
        }

        /// <summary>
        /// 相机在产品流里的角色。由配置名单决定，不再从名字里猜偏移之外的含义：
        /// 上线发放产品令牌，尺寸领取令牌，其余不参与。
        /// </summary>
        private static Frame_Simulation.Capture.SimTriggerOrchestrator.SlotRole ResolveRole(string cameraName)
        {
            SimulationConfig cfg = Runtime == null ? null : Runtime.Config;
            if (cfg == null || string.IsNullOrEmpty(cameraName)) return Frame_Simulation.Capture.SimTriggerOrchestrator.SlotRole.None;

            if (cfg.ProductProducerCameras != null && cfg.ProductProducerCameras.Contains(cameraName))
                return Frame_Simulation.Capture.SimTriggerOrchestrator.SlotRole.ProduceProduct;

            if (cfg.ProductConsumerCameras != null && cfg.ProductConsumerCameras.Contains(cameraName))
                return Frame_Simulation.Capture.SimTriggerOrchestrator.SlotRole.ConsumeProduct;

            return Frame_Simulation.Capture.SimTriggerOrchestrator.SlotRole.None;
        }

        /// <summary>
        /// 触发偏移按相机名从仿真配置取（SimulationConfig.TriggerOffsetMs）。
        ///
        /// 语义是固定物理距离：offset = 相机间距 / 线速，常量毫秒。
        /// 落后片数 = offset / 节拍，随产能变化——产线加速，同一段距离被更少的产品时间覆盖。
        ///
        /// 三条曾经的错法，一并记录，别再走回去：
        ///   1. 按相机名 contains("上线"/"下线"/"尺寸") 猜：现场名字确实叫「上线扫/左上」，
        ///      但猜法对改名和新增工位都没防御，改为精确查配置表；
        ///   2. 按相机 ID 索引表：实测 ID 是 1/2/8/9/10，顺序不等于工位，
        ///      结果上线扫拿到 5000、尺寸三路拿到 0，所有工位同刻出图；
        ///   3. 用「下线片距 × 节拍」当延时：那是逻辑编号，产能一变偏移就漂。
        /// </summary>
        public static int ResolveTriggerOffset(string cameraName)
        {
            Dictionary<string, int> table = Runtime == null ? null : Runtime.Config.TriggerOffsetMs;

            int offset;
            if (table != null && !string.IsNullOrEmpty(cameraName) && table.TryGetValue(cameraName, out offset))
                return Math.Max(0, offset);

            var recorder = Runtime == null ? null : Runtime.Recorder;
            if (recorder != null)
                recorder.Cam(Frame_Simulation.Log.SimRecordKind.Warning, "编排",
                    string.Format("相机「{0}」未配置触发偏移，按 0 处理", cameraName));

            return 0;
        }

        /// <summary>
        /// 图片目录三级回退：相机配置的 EmulationPath → 程序目录/ZImageResource/相机名 → 程序目录/ZImageResource。
        /// 前两级都存在时优先配置值，避免"配置了却没生效"的困惑。
        /// </summary>
        public static string ResolveImageDir(CameraParameterBase param)
        {
            if (param == null) return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ZImageResource");

            if (!string.IsNullOrWhiteSpace(param.EmulationPath) && Directory.Exists(param.EmulationPath))
                return param.EmulationPath;

            string byName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ZImageResource", param.CameraName ?? "");
            if (Directory.Exists(byName)) return byName;

            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ZImageResource");
        }

        private static int CountImages(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return 0;

            return Directory.GetFiles(dir).Count(p =>
                p.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) ||
                p.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase));
        }
    }
}