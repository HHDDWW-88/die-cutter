using Frame_Core;
using Frame_MetalRun;
using System;

namespace Mef_VisionFrame
{
    // PlcResult 已迁到 Frame_MetalRun（0 停止 / 1 OK / 2 NG / 3 待检）。
    /// <summary>
    /// 五金模切的 PLC 信号层：把"结论"翻译成"值 + 时机"，是唯一知道 1 是 OK 的地方。
    ///
    /// 与激光模切的关系：零。激光走控制卡脉冲 + PLC 请求中断，五金走 CIP 符号地址，
    /// 结果一片一写、不需要请求。两边的点位表、日志、状态机都不共用。
    ///
    /// 三条独立的时间线：
    ///   结果（0/1/2/3）  ：判定完写 1/2/3，停机/复位/换卷写 0；帧号分配阶段不写结果；
    ///   多次NG（0/1）    ：满阈值写 1，2 秒后写 0，三路各自独立；
    ///   心跳（0/1）      ：通讯连上就每 1 秒翻转，与运行/停机无关。
    /// </summary>
    public partial class Server_五金模切
    {
        private static Server_五金模切PLC Plc
        {
            get { return Project.Instance.server_五金模切PLC; }
        }

        private static PLCAddress_五金模切 Addr
        {
            get
            {
                Server_五金模切PLC plc = Plc;
                return plc == null ? null : plc.Address;
            }
        }

        /// <summary>多次NG 的置位/复位值。与结果值的 1 同名不同义，单独给常量避免误读。</summary>
        private const short PulseHigh = 1;
        private const short PulseLow = 0;

        /// <summary>心跳翻转周期，点位表规定 1 秒。</summary>
        private const int HeartbeatPeriodMs = 1000;

        /// <summary>多次NG 的脉宽，点位表规定 2 秒后置 0。</summary>
        private const int NgPulseMs = 2000;

        /// <summary>
        /// PLC 读写不是线程安全的：上线/下线各在自己的相机线程写，心跳在通讯线程写。
        /// 所有写入口都过这把锁，避免两条线程半包交错把值写坏。
        /// </summary>
        private static readonly object PlcWriteLock = new object();

        /// <summary>
        /// 结果值的写入口。只做枚举到 short 的翻译，实际写入统一走 <see cref="WriteRaw"/>，
        /// 避免两份一模一样的锁与 InitState 判断各自演化。
        /// </summary>
        private static void WriteResult(CommunicationData<short> point, PlcResult value)
        {
            WriteRaw(point, (short)value);
        }

        /// <summary>
        /// 所有点位的唯一写入口：0/1 通道（心跳、多次NG）也用这里，不借结果枚举。
        /// </summary>
        private static bool WriteRaw(CommunicationData<short> point, short value)
        {
            if (point == null) return false;

            Server_五金模切PLC plc = Plc;
            if (plc == null || !plc.InitState) return false;

            lock (PlcWriteLock)
            {
                point.Value = value;
                return plc.Write(point, true, plc.CommunicationLog);
            }
        }

        #region 结果：判定完入队 OK/NG/待检

        #region 结果：入队，不直写

        /// <summary>
        /// 上线/下线本片外观结论入队。发布时机由发布器决定，视觉侧不再等 PLC。
        ///
        /// 两道闸门都必须保留：
        /// 1. 停机后不再入队——停机已把点位写回 0，再发一条会把 0 覆盖成 OK/NG；
        /// 2. 代际校验——停机/换卷瞬间已出队、随后才判完的帧属于旧代际，必须丢弃。
        ///
        /// 待检也在判定完成后随结算入队；帧号分配阶段不投递任何结果。
        /// </summary>
        public bool EnqueueAppearanceResult(bool isUp, int frameId,
            Frame_Core.业务参数类.FrameSettlementState verdict)
        {
            string reason =
                verdict == Frame_Core.业务参数类.FrameSettlementState.Ng ? "外观判定 NG" :
                verdict == Frame_Core.业务参数类.FrameSettlementState.Review ? "外观判定 待检" :
                "外观判定 OK";

            return SettleAndEnqueue(frameId,
                isUp ? Frame_Core.业务参数类.五金模切帧序号.FrameStation.上线扫
                     : Frame_Core.业务参数类.五金模切帧序号.FrameStation.下线扫,
                verdict,
                Frame_Core.业务参数类.SettlementSource.Appearance,
                reason);
        }

        /// <summary>三路尺寸合成后的本片结论入队。与外观同理，只允许第一路（顺序结算线程）调用。</summary>
        public bool EnqueueSizeResult(int frameId, Frame_Core.业务参数类.FrameSettlementState verdict)
        {
            // 三态与外观同构：接口表 Size 点位支持 3=待检，不能在这里收窄成两态。
            string reason =
                verdict == Frame_Core.业务参数类.FrameSettlementState.Ng ? "尺寸工位 NG" :
                verdict == Frame_Core.业务参数类.FrameSettlementState.Review ? "尺寸工位 待检" :
                "尺寸工位 OK";

            return SettleAndEnqueue(frameId,
                Frame_Core.业务参数类.五金模切帧序号.FrameStation.尺寸,
                verdict,
                Frame_Core.业务参数类.SettlementSource.Group,
                reason);
        }

        #endregion

        /// <summary>
        /// 停机/复位/换卷：三路结果回 0，多次NG 清回 0。
        /// 心跳不在其中——它只跟 PLC 通讯状态有关，停机也照常翻转，
        /// 否则 PLC 无法区分"机器停了"和"通讯断了"。
        /// </summary>
        public void ResetAllResults()
        {
            WriteResult(Addr?.UpLineScanResult, PlcResult.Stopped);
            WriteResult(Addr?.DownLineScanResult, PlcResult.Stopped);
            WriteResult(Addr?.SizeResult, PlcResult.Stopped);

            _upNgChannel?.Clear();
            _downNgChannel?.Clear();
            _sizeNgChannel?.Clear();
        }

        #endregion

        #region 多次NG：置 1，2 秒后置 0

        /// <summary>一个多次NG 信号 = 点位 + 到期时间。三个信号共用同一份逻辑，只是点位不同。</summary>
        private sealed class PulseChannel
        {
            private readonly CommunicationData<short> point;
            private long expireAtMs;

            public PulseChannel(CommunicationData<short> point)
            {
                this.point = point;
            }

            public void Trigger()
            {
                if (point == null) return;
                WriteRaw(point, PulseHigh);
                // 脉宽用单调时钟：NTP 跳变不能让 2 秒脉冲变成几分钟或瞬间归零
                expireAtMs = Frame_Core.业务参数类.MonotonicClock.NowMs() + NgPulseMs;
            }

            public void Tick(long nowMs)
            {
                if (point == null || expireAtMs <= 0) return;
                if (nowMs < expireAtMs) return;

                WriteRaw(point, PulseLow);
                expireAtMs = 0;
            }

            public void Clear()
            {
                expireAtMs = 0;
                if (point != null) WriteRaw(point, PulseLow);
            }
        }

        private PulseChannel _upNgChannel;
        private PulseChannel _downNgChannel;
        private PulseChannel _sizeNgChannel;

        /// <summary>把三个信号绑到当前机型点位表。PLC 未创建时点位为 null，通道内部全部走空判断。</summary>
        private void InitSignalChannels()
        {
            PLCAddress_五金模切 addr = Addr;

            _upNgChannel = new PulseChannel(addr == null ? null : addr.UpLineScanNgOverTimes);
            _downNgChannel = new PulseChannel(addr == null ? null : addr.DownLineScanNgOverTimes);
            _sizeNgChannel = new PulseChannel(addr == null ? null : addr.SizeNgOverTimes);
        }

        /// <summary>上线扫满阈值：上线自己的那一路，不受下线影响。</summary>
        public void TriggerUpNg()
        {
            _upNgChannel?.Trigger();
        }

        /// <summary>下线扫满阈值。</summary>
        public void TriggerDownNg()
        {
            _downNgChannel?.Trigger();
        }

        /// <summary>尺寸满阈值。</summary>
        public void TriggerSizeNg()
        {
            _sizeNgChannel?.Trigger();
        }

        /// <summary>
        /// 连续NG 归属哪一路：外观分上线/下线两个独立点位（按相机分），
        /// 尺寸三路共用一个点位。
        /// </summary>
        private void TriggerNgSignal(bool isAppearanceStation, int camIndex)
        {
            if (!isAppearanceStation)
            {
                TriggerSizeNg();
                return;
            }

            int upCamIndex;
            bool isUp = Project.Instance.baseProDevice.TryGetCamIndex(CamRole.模切主相机, 0, out upCamIndex)
                          && upCamIndex == camIndex;

            if (isUp) TriggerUpNg();
            else TriggerDownNg();
        }

        #endregion

        #region 心跳

        private Frame_Core.业务参数类.PLC心跳驱动 _heartbeat;
        private bool _rateSuppressed;
        private bool _triggerHintActive;

        /// <summary>建心跳驱动：周期固定 1 秒，与运行/停机无关，写入结果统一上报 PLC心跳状态。</summary>
        private void InitHeartbeat()
        {
            _heartbeat = new Frame_Core.业务参数类.PLC心跳驱动(
                () => HeartbeatPeriodMs,
                value => WriteRaw(Addr?.Heartbeat, value ? (short)1 : (short)0));
        }

        private void HeartbeatTick(long nowMs)
        {
            // 心跳只表达 PLC 通讯是活的，与运行/停机无关：连上就一直翻转，断线就停。
            if (_heartbeat == null || !_heartbeat.Tick(nowMs)) return;

            TickFrameBufferAlerts();
        }

        /// <summary>速率比告警、暂停/心跳断链提示。1 秒一次，内部按 5 秒评估。</summary>
        private void TickFrameBufferAlerts()
        {
            bool paused = Frame_Core.业务参数类.五金模切帧门控.Paused;
            bool heartbeatBad = Frame_Core.业务参数类.PLC心跳状态.IsTimedOut;
            bool hasTriggers = Frame_Core.业务参数类.五金模切帧速率.RecentTriggerCount(5000) > 0;
            bool suppress = paused || heartbeatBad || !hasTriggers;

            if (suppress != _rateSuppressed)
            {
                _rateSuppressed = suppress;
                Frame_Core.业务参数类.五金模切帧速率.SetSuppressed(suppress);
                if (suppress) CloseRateAlerts();
            }

            if (!suppress)
            {
                foreach (var action in Frame_Core.业务参数类.五金模切帧速率.Evaluate())
                {
                    string station = RateStationName(action.工位);
                    string key = "视觉处理速度不足_" + station;
                    if (action.弹窗)
                    {
                        Frame_Core.业务类.五金模切告警.Raise(key, "视觉处理速度不足",
                            string.Format("{0} 触发 {1:0.00} 帧/秒，视觉完成 {2:0.00} 帧/秒（比值 {3:0.00}），触发持续快于视觉，缓冲会溢出；请降低产能或停止触发。",
                                station, action.触发率, action.处理率, action.比值));
                    }
                    else
                    {
                        Frame_Core.业务类.五金模切告警.Dismiss(key);
                        Frame_Core.业务类.AlertCenter.Dismiss(key);
                    }
                }
            }

            bool needHint = (paused || heartbeatBad) && hasTriggers;
            if (needHint && !_triggerHintActive)
            {
                _triggerHintActive = true;
                Frame_Core.业务类.五金模切告警.Raise("触发未停", "帧触发未停止",
                    "当前已暂停或 PLC 断开，但最近 5 秒仍有帧触发到达，缓冲会持续增长；请从外部停止 PLC 触发。");
            }
            else if (!needHint && _triggerHintActive)
            {
                _triggerHintActive = false;
                Frame_Core.业务类.五金模切告警.Dismiss("触发未停");
                Frame_Core.业务类.AlertCenter.Dismiss("触发未停");
            }
        }

        private static void CloseRateAlerts()
        {
            Frame_Core.业务参数类.五金模切帧序号.FrameStation[] stations =
            {
                Frame_Core.业务参数类.五金模切帧序号.FrameStation.上线扫,
                Frame_Core.业务参数类.五金模切帧序号.FrameStation.下线扫,
                Frame_Core.业务参数类.五金模切帧序号.FrameStation.尺寸,
            };
            foreach (var station in stations)
            {
                string key = "视觉处理速度不足_" + RateStationName(station);
                Frame_Core.业务类.五金模切告警.Dismiss(key);
                Frame_Core.业务类.AlertCenter.Dismiss(key);
            }
        }

        private static string RateStationName(Frame_Core.业务参数类.五金模切帧序号.FrameStation station)
        {
            switch (station)
            {
                case Frame_Core.业务参数类.五金模切帧序号.FrameStation.上线扫: return "上线扫";
                case Frame_Core.业务参数类.五金模切帧序号.FrameStation.下线扫: return "下线扫";
                case Frame_Core.业务参数类.五金模切帧序号.FrameStation.尺寸: return "尺寸工位";
                default: return station.ToString();
            }
        }

        #endregion

        #region 连接复位

        /// <summary>上一次看到的 PLC 连接状态。null = 还没看过，首次连上也要复位一次。</summary>
        private bool? _lastPlcConnected;

        /// <summary>
        /// PLC 从"未连接"变成"已连接"的瞬间，把三路结果清回停止态。
        ///
        /// 为什么需要这层：停机写 0 依赖 InitState，断线那一刻写不进去；软件重启后
        /// PLC 里还留着上一片的 1/2/3。连上瞬间补一次 0，让"软件起来"与"点位归零"是同一时刻。
        /// 心跳不在这里清——它只要连上就自己开始翻转。
        /// </summary>
        private void ResetOnConnectEdge()
        {
            Server_五金模切PLC plc = Plc;
            bool connected = plc != null && plc.InitState;

            bool wasConnected = _lastPlcConnected ?? false;
            _lastPlcConnected = connected;

            if (connected && !wasConnected) ResetAllResults();
        }

        #endregion

        /// <summary>通讯线程入口：所有定时推进都在这里，5ms 一次。</summary>
        public override void Communication()
        {
            ExecuteMethodClass.ExecuteMethod(() =>
            {
                long nowMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                ResetOnConnectEdge();
                // 自动重连看门狗：断开且勾选重连时，按参数延时排期重连；手动断开/仿真断链不接管。
                Plc?.CheckAutoReconnect();
                HeartbeatTick(nowMs);
                _upNgChannel?.Tick(nowMs);
                _downNgChannel?.Tick(nowMs);
                _sizeNgChannel?.Tick(nowMs);
            });
        }

        /// <summary>
        /// 配方切换回调。五金没有脉宽需要下发（多次NG 的 2 秒、心跳的 1 秒都是点位表规定的固定值），
        /// 这里只重建通道，保证换机型/换点位后绑的是新表。
        /// </summary>
        public override void Udpate()
        {
            ExecuteMethodClass.ExecuteMethod(() =>
            {
                InitSignalChannels();
            });
        }

        /// <summary>配方保存后即时同步派生运行参数；运行态与在途队列保持不动。</summary>
        public override void ApplyRecipeChange()
        {
            CraftParam_五金模切 craft = Data.Craft;
            if (craft == null) return;

            Frame_Core.业务参数类.五金模切帧序号.Size.WindowMilliseconds = ReadSizeWaitMs(craft);
            Frame_Core.业务参数类.五金模切帧序号.Size.MaxJoinIdleMilliseconds = ReadSizeMaxJoinIdleMs(craft);
            Udpate();
        }
    }
}