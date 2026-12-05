using Frame_Core;
using Frame_Core.业务类;
using Frame_MetalRun;
using LogTool;
using System;
using System.Collections.Generic;
using System.Threading;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 发布器与 PLC 的接线。放在 partial 里，复用既有的 Plc / PlcWriteLock / Addr，
    /// 不另造一套写通道——否则又会出现第二个能写 PLC 的地方。
    /// </summary>
    public partial class Server_五金模切
    {
        private PlcResultPublisher _resultPublisher;

        private bool TryWriteResult(PlcResultChannel channel, PlcResultItem item)
        {
            var point = ReferenceEquals(channel, UpResultChannel) ? Addr?.UpLineScanResult
                      : ReferenceEquals(channel, DownResultChannel) ? Addr?.DownLineScanResult
                      : Addr?.SizeResult;
            if (point == null) return false;

            // 用局部快照：Plc 可能在判断与使用之间被重连置空
            var plc = Plc;
            if (plc == null || !plc.InitState) return false;

            // 与心跳共用同一把锁：单次写已被限到 300ms，不会跨过 1s 的心跳周期，
            // 因此不需要把心跳也搬进这里
            lock (PlcWriteLock)
            {
                point.Value = (short)item.Value;
                return plc.TryWriteWithoutAlarm(point, plc.CommunicationLog);
            }
        }

        private readonly object _publisherSync = new object();

        // 队列溢出告警按通道只提示一次，直到成功入队/换卷/结束排空。
        // 只靠 五金模切告警 的 pending 去重不够：用户关掉窗口后会再次弹，队列满时就会刷屏。
        private readonly object _overflowAlertSync = new object();
        private readonly HashSet<string> _overflowAlerted = new HashSet<string>();

        public bool StartResultPublisher()
        {
            lock (_publisherSync)
            {
                if (_resultPublisher != null)
                {
                    // 旧实例还在（停止超时或未停止）：绝不能再起第二条发布线程
                    return _resultPublisher.IsAlive ? true : false;
                }

                _resultPublisher = new PlcResultPublisher(
                    AllResultChannels,
                    TryWriteResult,
                    (key, title, message) => 五金模切告警.Raise(key, title, message,
                        Frame_Core.业务类.AlertPriority.Error, BuildRetryAction(key)),
                    message => AppLog.Error(message));
                return _resultPublisher.Start();
            }
        }

        /// <summary>
        /// 仿真链路恢复：把因 3 次写失败而暂停的结果通道拉回，通知发布器重新发送，
        /// 并撤掉暂停告警。发布器本身不重建，队列原样保留。
        /// </summary>
        public void ResumeResultPublisherAfterPlcLinkRestored()
        {
            foreach (PlcResultChannel channel in AllResultChannels)
            {
                channel.Resume();
                五金模切告警.Dismiss("PLC发布暂停_" + channel.Name);
                Frame_Core.业务类.AlertCenter.Dismiss("PLC发布暂停_" + channel.Name);
            }

            ClearOverflowAlertSuppression();
            _resultPublisher?.Notify();
        }

        /// <summary>停止发布器。返回 false 表示线程仍未退出；此时保留实例，禁止重新启动。</summary>
        public bool StopResultPublisher()
        {
            lock (_publisherSync)
            {
                PlcResultPublisher publisher = _resultPublisher;
                if (publisher == null) return true;

                if (!publisher.Stop()) return false;

                _resultPublisher = null;
                return true;
            }
        }

        /// <summary>结束排空：发布器切到失败即丢弃模式，并撤掉正常运行留下的通道暂停告警。</summary>
        public void EnterResultPublisherDrainMode()
        {
            lock (_publisherSync)
            {
                _resultPublisher?.EnterDrainMode();
            }

            foreach (PlcResultChannel channel in AllResultChannels)
            {
                五金模切告警.Dismiss("PLC发布暂停_" + channel.Name);
            }
        }

        /// <summary>
        /// 唯一结算入口：先向帧结算守卫认领终态，认领成功才允许入队。
        ///
        /// 所有结论（正常 OK/NG、异常补 NG、放弃补 NG）都必须经过这里，
        /// 这样「一帧恰好一条结论」由结构保证，而不是靠每个调用点自觉判重。
        /// 返回 false 表示本帧已结算、已停机或帧号不属于当前代际。
        /// </summary>
        public bool SettleAndEnqueue(int frameId,
            Frame_Core.业务参数类.五金模切帧序号.FrameStation station,
            bool isNG,
            Frame_Core.业务参数类.SettlementSource source,
            string reason)
        {
            return SettleAndEnqueue(frameId, station,
                isNG ? Frame_Core.业务参数类.FrameSettlementState.Ng
                     : Frame_Core.业务参数类.FrameSettlementState.Ok,
                source, reason);
        }

        /// <summary>
        /// 三态结算入口。这是唯一允许把 PlcResult.Review 写入结果队列的地方：
        /// 帧号分配阶段不再写 3，结果点位只在判定完成后写一次。
        /// </summary>
        public bool SettleAndEnqueue(int frameId,
            Frame_Core.业务参数类.五金模切帧序号.FrameStation station,
            Frame_Core.业务参数类.FrameSettlementState verdict,
            Frame_Core.业务参数类.SettlementSource source,
            string reason)
        {
            if (frameId <= 0) return false;

            // 停机后不再入队：停机已把点位写回 0，再发一条会把 0 覆盖成结果
            if (!Project.Instance.Is_Run) return false;
            if (!Frame_Core.业务参数类.五金模切帧序号.IsLive(frameId, station)) return false;

            if (!Frame_Core.业务参数类.FrameSettlement.TryClaim(frameId, station, verdict, source, reason))
            {
                AppLog.Warn(
                    $"[五金帧结算] 帧 {frameId} {station} 已有结论，忽略本次 {source}：{reason}");
                return false;
            }

            // 判定结果已经出现：视觉耗时到此为止。后面的结果入队/PLC 发送不计入。
            // verdict 随样本保存，图表据此逐点着色（OK/NG/待检）。
            Frame_Core.业务参数类.五金模切帧计时.End(frameId, station, verdict);

            PlcResultChannel channel =
                station == Frame_Core.业务参数类.五金模切帧序号.FrameStation.上线扫 ? UpResultChannel :
                station == Frame_Core.业务参数类.五金模切帧序号.FrameStation.下线扫 ? DownResultChannel :
                SizeResultChannel;

            if (!EnqueueResult(channel, frameId, ToPlcResult(verdict)))
            {
                // 队列满时回滚认领，否则守卫认为已结算、PLC 永远停在等待
                Frame_Core.业务参数类.FrameSettlement.Reopen(frameId, station);
                return false;
            }

            // 视觉完成率口径：入队成功后计数，避免 Reopen 重试造成重复统计。
            Frame_Core.业务参数类.五金模切帧速率.NoteCompleted(station);

            // 尺寸工位是最后一道、产品必经：每片结论都在这里结算一次，
            // 生产总片数 = OK + NG + 待检，补 NG 的异常/超时/清扫/排空路径也自动计入。
            if (station == Frame_Core.业务参数类.五金模切帧序号.FrameStation.尺寸)
            {
                DieCutJudge.DataStatisticalCount(Data.Station3_StatisticalData, verdict);
            }

            return true;
        }

        /// <summary>结算三态映射到 PLC 结果值。Open 不是结论，不允许发布。</summary>
        private static PlcResult ToPlcResult(Frame_Core.业务参数类.FrameSettlementState verdict)
        {
            switch (verdict)
            {
                case Frame_Core.业务参数类.FrameSettlementState.Ng: return PlcResult.Ng;
                case Frame_Core.业务参数类.FrameSettlementState.Review: return PlcResult.Review;
                case Frame_Core.业务参数类.FrameSettlementState.Ok: return PlcResult.Ok;
                default:
                    AppLog.Error($"[五金帧结算] 非法结论 {verdict}，按 NG 回传，避免 PLC 停在等待。");
                    return PlcResult.Ng;
            }
        }

        /// <summary>结论入队后唤醒发布器。入队失败说明队列满了，必须告警而不是静默丢弃。</summary>
        public bool EnqueueResult(PlcResultChannel channel, int frameId, PlcResult value)
        {
            if (!channel.Enqueue(frameId, value))
            {
                bool first;
                lock (_overflowAlertSync) { first = _overflowAlerted.Add(channel.Name); }

                // 同一通道的溢出只提示一次，避免队列满时每帧都弹窗、挡住主界面操作。
                if (first)
                {
                    五金模切告警.Raise(
                        "PLC结果队列溢出_" + channel.Name,
                        "结果队列溢出",
                        $"{channel.Name} 帧 {frameId} 未能入队：队列已满（{channel.Count}/{channel.Capacity}）。" +
                        "发布速度跟不上视觉产出，请检查通讯。");
                }
                return false;
            }

            // 恢复入队后撤掉该通道的溢出告警，下一次溢出可以重新提示。
            bool hadAlert;
            lock (_overflowAlertSync) { hadAlert = _overflowAlerted.Remove(channel.Name); }
            if (hadAlert)
            {
                string key = "PLC结果队列溢出_" + channel.Name;
                五金模切告警.Dismiss(key);
                Frame_Core.业务类.AlertCenter.Dismiss(key);
            }

            _resultPublisher?.Notify();
            return true;
        }

        /// <summary>换卷/结束排空/重新连接时清掉溢出告警抑制与窗口，避免旧卷告警带入下一卷。</summary>
        private void ClearOverflowAlertSuppression()
        {
            lock (_overflowAlertSync) { _overflowAlerted.Clear(); }

            foreach (PlcResultChannel channel in AllResultChannels)
            {
                string key = "PLC结果队列溢出_" + channel.Name;
                五金模切告警.Dismiss(key);
                Frame_Core.业务类.AlertCenter.Dismiss(key);
            }
        }
    }
}