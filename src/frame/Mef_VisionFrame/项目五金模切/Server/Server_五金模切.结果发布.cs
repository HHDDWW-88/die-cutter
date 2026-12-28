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

        private PlcWriteOutcome TryWriteResult(PlcResultChannel channel, PlcResultItem item)
        {
            var point = ReferenceEquals(channel, UpResultChannel) ? Addr?.UpLineScanResult
                      : ReferenceEquals(channel, DownResultChannel) ? Addr?.DownLineScanResult
                      : Addr?.SizeResult;
            if (point == null)
            {
                long nowMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                RecordResultFailed(channel, item, "结果点位未配置", nowMs, nowMs, false);
                return PlcWriteOutcome.Failed;
            }

            // 用局部快照：Plc 可能在判断与使用之间被重连置空
            var plc = Plc;
            if (plc == null || !plc.InitState)
            {
                long nowMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                RecordResultFailed(channel, item, "PLC 未连接", nowMs, nowMs, false);
                return PlcWriteOutcome.Failed;
            }

            // 心跳已判定断链：结果写直接丢弃，不再逐条等 HSL 的连接超时；心跳恢复后自动续发。
            if (Frame_Core.业务参数类.PLC心跳状态.IsTimedOut)
            {
                long nowMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                RecordResultFailed(channel, item, "心跳判定断链", nowMs, nowMs, false);
                return PlcWriteOutcome.Failed;
            }

            // 与心跳共用同一把锁：预算计算、改设备超时、单次写都在锁内完成。
            lock (PlcWriteLock)
            {
                int timeoutMs = ReadEndToEndTimeoutMs();
                PlcResultTiming timing = item.Timing;
                bool measured = timing != null && timing.Measured && timing.TriggerAtMs > 0;
                long writeStartMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                long elapsedMs = measured ? Math.Max(0, writeStartMs - timing.TriggerAtMs) : 0;

                // 已过 PLC 截止时间的结果不再发送：发送也只会变成下一片的错位数据。
                if (measured && elapsedMs >= timeoutMs)
                {
                    RecordResultExpired(channel, item, writeStartMs, timeoutMs);
                    return PlcWriteOutcome.Expired;
                }

                int budgetMs = measured ? (int)Math.Max(1, timeoutMs - elapsedMs) : timeoutMs;
                point.Value = (short)item.Value;
                if (!plc.TryWriteOnce(point, budgetMs, plc.CommunicationLog))
                {
                    long writeEndMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                    RecordResultFailed(channel, item, "单次写失败", writeStartMs, writeEndMs, true);
                    return PlcWriteOutcome.Failed;
                }

                long sentEndMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
                RecordResultSent(channel, item, measured, writeStartMs, sentEndMs, timeoutMs);
                return PlcWriteOutcome.Sent;
            }
        }

        private long _plcResultSent;
        private long _plcResultFailed;
        private long _plcResultExpired;
        private long _plcResultOverBudget;
        private long _plcResultUntimed;
        private int _plcResultConsecutiveFailures;

        /// <summary>结果发送计数：供日志/诊断读取，不接告警、不停机。</summary>
        public long PlcResultSentCount { get { return Interlocked.Read(ref _plcResultSent); } }
        public long PlcResultFailedCount { get { return Interlocked.Read(ref _plcResultFailed); } }
        public long PlcResultExpiredCount { get { return Interlocked.Read(ref _plcResultExpired); } }
        public long PlcResultOverBudgetCount { get { return Interlocked.Read(ref _plcResultOverBudget); } }
        public long PlcResultUntimedCount { get { return Interlocked.Read(ref _plcResultUntimed); } }

        /// <summary>端到端超时取五金参数；旧配置缺字段或值非法时按默认 250ms。</summary>
        private static int ReadEndToEndTimeoutMs()
        {
            PLCDevParam_五金 p = Project.Instance.M_PLCDevParam_五金;
            int value = p == null ? 0 : p.EndToEndTimeoutMs;
            return value > 0 ? value : 250;
        }

        private void RecordResultSent(PlcResultChannel channel, PlcResultItem item,
            bool measured, long writeStartMs, long writeEndMs, int timeoutMs)
        {
            Interlocked.Increment(ref _plcResultSent);

            if (Interlocked.Exchange(ref _plcResultConsecutiveFailures, 0) > 0)
            {
                AppLog.Info($"[五金PLC结果] {channel.Name} 帧 {item.FrameId} 发送恢复");
            }

            if (!measured)
            {
                long untimed = Interlocked.Increment(ref _plcResultUntimed);
                if (untimed == 1 || untimed % 20 == 0)
                {
                    AppLog.Warn($"[五金PLC结果] {channel.Name} 帧 {item.FrameId} 无触发时戳，按上限 {timeoutMs}ms 单次发送（累计 {untimed} 条）");
                }
                return;
            }

            if (writeEndMs - item.Timing.TriggerAtMs > timeoutMs)
            {
                long over = Interlocked.Increment(ref _plcResultOverBudget);
                if (over == 1 || over % 20 == 0)
                {
                    AppLog.Warn($"[五金PLC结果] {channel.Name} 帧 {item.FrameId} {FormatResultStages(item, writeStartMs, writeEndMs, true, timeoutMs)}（累计 {over} 条）");
                }
            }
        }

        private void RecordResultFailed(PlcResultChannel channel, PlcResultItem item,
            string reason, long decisionMs, long writeEndMs, bool wrote)
        {
            Interlocked.Increment(ref _plcResultFailed);
            int consecutive = Interlocked.Increment(ref _plcResultConsecutiveFailures);
            if (consecutive == 1 || consecutive % 20 == 0)
            {
                AppLog.Error($"[五金PLC结果] {channel.Name} 帧 {item.FrameId} {FormatResultStages(item, decisionMs, writeEndMs, wrote, 0)}，发送失败（{reason}），连续 {consecutive} 次，已丢弃");
            }
        }

        private void RecordResultExpired(PlcResultChannel channel, PlcResultItem item,
            long decisionMs, int timeoutMs)
        {
            long expired = Interlocked.Increment(ref _plcResultExpired);
            if (expired == 1 || expired % 20 == 0)
            {
                AppLog.Warn($"[五金PLC结果] {channel.Name} 帧 {item.FrameId} {FormatResultStages(item, decisionMs, decisionMs, false, timeoutMs)}，丢弃不发（累计 {expired} 条）");
            }
        }

        /// <summary>把六段耗时拼成一行：端到端 = 排队 + 视觉 + 结算 + 入队 + 发布等待 + PLC 写。</summary>
        private static string FormatResultStages(PlcResultItem item,
            long decisionMs, long writeEndMs, bool wrote, int limitMs)
        {
            PlcResultTiming timing = item.Timing;
            if (timing == null || !timing.Measured || timing.TriggerAtMs <= 0)
            {
                return "端到端未测量（计时未启用/无起点）";
            }

            long totalMs = Math.Max(0, (wrote ? writeEndMs : decisionMs) - timing.TriggerAtMs);
            string enqueueText = timing.VerdictAtMs > 0 && timing.EnqueuedAtMs > 0
                ? Math.Max(0, timing.EnqueuedAtMs - timing.VerdictAtMs) + "ms"
                : "未测量";
            string publishText = timing.EnqueuedAtMs > 0
                ? Math.Max(0, decisionMs - timing.EnqueuedAtMs) + "ms"
                : "未测量";
            string writeText = wrote ? Math.Max(0, writeEndMs - decisionMs) + "ms" : "未写";
            string limitText = limitMs > 0 ? " > " + limitMs + "ms" : "";

            return $"端到端 {totalMs}ms{limitText}：排队 {timing.QueueWaitMs}ms | 视觉 {timing.VisionMs}ms | 结算 {timing.SettleMs}ms | 入队 {enqueueText} | 发布等待 {publishText} | PLC写 {writeText}";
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
                    message => AppLog.Error(message));
                return _resultPublisher.Start();
            }
        }

        /// <summary>
        /// 仿真链路恢复：撤掉暂停告警并唤醒发布器继续发送。
        /// 发布器本身不重建，队列原样保留；失败的结果已按单次策略丢弃。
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

            // 判定结果已经出现：视觉耗时到此为止；返回值同时用于结果发布的端到端分段日志。
            // verdict 随样本保存，图表据此逐点着色（OK/NG/待检）。
            Frame_Core.业务参数类.FrameTimingResult frameTiming =
                Frame_Core.业务参数类.五金模切帧计时.End(frameId, station, verdict);

            PlcResultChannel channel =
                station == Frame_Core.业务参数类.五金模切帧序号.FrameStation.上线扫 ? UpResultChannel :
                station == Frame_Core.业务参数类.五金模切帧序号.FrameStation.下线扫 ? DownResultChannel :
                SizeResultChannel;

            if (!EnqueueResult(channel, frameId, ToPlcResult(verdict), frameTiming))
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
        public bool EnqueueResult(PlcResultChannel channel, int frameId, PlcResult value,
            Frame_Core.业务参数类.FrameTimingResult frameTiming = default(Frame_Core.业务参数类.FrameTimingResult))
        {
            long enqueuedAtMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
            var timing = new PlcResultTiming
            {
                Measured = frameTiming.Measured,
                // 取不到 Register 起点（计时暂停/旧代际/队列满重试）：用入队时刻兜底，只影响本帧预算精度。
                TriggerAtMs = frameTiming.Measured ? frameTiming.StartMs : enqueuedAtMs,
                VerdictAtMs = frameTiming.Measured ? frameTiming.VerdictMs : 0,
                QueueWaitMs = frameTiming.QueueWaitMs,
                VisionMs = frameTiming.VisionMs,
                SettleMs = frameTiming.SettleMs,
                EnqueuedAtMs = enqueuedAtMs,
            };

            if (!channel.Enqueue(frameId, value, timing))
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