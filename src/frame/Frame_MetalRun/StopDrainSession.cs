using System;
using System.Diagnostics;
using System.Threading;

namespace Frame_MetalRun
{
    /// <summary>结束排空的最终结果。StoppingStarted 由控制器直接返回，不在这里。</summary>
    public enum StopDrainResult
    {
        Completed = 0,
        Aborted = 1,
        TimedOut = 2,
        StopFailed = 3,
        DegradedToIdle = 4,
    }

    /// <summary>
    /// 结束膜卷的排空会话：关闭触发后，让视觉流程处理完已验收帧，
    /// 再让 PLC 发布器在排空模式下清空结果队列，最后才 StopAndClear。
    ///
    /// 关键点：ProcessServices.WaitIdle 在流程连续运行时永远等不到空闲，
    /// 必须先 Suspend 再 Wait，且静默后要复检；不能直接对运行中的流程等空闲。
    /// </summary>
    public sealed class StopDrainSession
    {
        private const int PollIntervalMs = 100;
        private const int StableSamples = 2;

        private readonly IMetalRunHost _host;
        private readonly Func<bool> _aborted;
        private readonly Action<string> _log;

        public StopDrainSession(IMetalRunHost host, Func<bool> aborted, Action<string> log)
        {
            if (host == null) throw new ArgumentNullException("host");
            _host = host;
            _aborted = aborted;
            _log = log;
        }

        /// <summary>执行排空与清场。返回最终结果；last 为停止前的最后快照。</summary>
        public StopDrainResult Run(out MetalRunPending last, out string error)
        {
            last = new MetalRunPending();
            error = null;

            string reason;
            if (!_host.BeginStopDrain(out reason))
            {
                error = string.IsNullOrEmpty(reason) ? "进入停止排空失败。" : reason;
                return StopDrainResult.StopFailed;
            }

            Stopwatch watch = Stopwatch.StartNew();
            int drainTimeout = Math.Max(1000, _host.GetStopDrainTimeoutMs());
            int quiesceTimeout = Math.Max(1000, _host.GetProcessQuiesceTimeoutMs());

            bool needResume = true;
            bool aborted = false;
            bool timedOut = false;
            int clean = 0;
            long mergeGraceDeadline = 0;

            while (true)
            {
                if (_aborted != null && _aborted())
                {
                    aborted = true;
                    break;
                }
                if (watch.ElapsedMilliseconds >= drainTimeout)
                {
                    timedOut = true;
                    break;
                }

                if (needResume)
                {
                    if (!_host.ResumeFlowThreadsForDrain(out reason))
                    {
                        Log("排空恢复流程失败：" + reason);
                    }
                    needResume = false;
                }

                MetalRunPending snapshot = _host.InspectPending();
                long now = watch.ElapsedMilliseconds;

                // A/B 已无法再配对：给合片线程一个短暂窗口后清掉，不能等到总超时。
                if (snapshot.DrainCoreRemaining == 0 && snapshot.MergeQueueCount > 0)
                {
                    if (mergeGraceDeadline == 0)
                        mergeGraceDeadline = now + 500;
                    else if (now >= mergeGraceDeadline)
                    {
                        _host.ClearMergeQueueForStop();
                        mergeGraceDeadline = 0;
                    }
                }
                else
                {
                    mergeGraceDeadline = 0;
                }

                if (snapshot.DrainRemaining > 0)
                {
                    // 只剩尺寸组：进程静默后这些组都没有等待者了，按 NG 结案再继续排空。
                    if (snapshot.AcceptedFrameCount == 0 && snapshot.EaQueueCount == 0 &&
                        snapshot.PlcResultCount == 0 && snapshot.MergeQueueCount == 0 &&
                        snapshot.SizeGroupCount > 0)
                    {
                        if (_host.QuiesceForStop(quiesceTimeout, out reason))
                        {
                            _host.SettleOrphanSizeGroups();
                            _host.DiscardUnacceptedFrames();
                        }
                        else
                        {
                            needResume = true;
                        }
                    }

                    last = snapshot;
                    Thread.Sleep(PollIntervalMs);
                    continue;
                }

                // 队列看起来已空：先清未验收原始帧，再静默流程并复检。
                _host.DiscardUnacceptedFrames();
                if (!_host.QuiesceForStop(quiesceTimeout, out reason))
                {
                    Log("排空静默超时：" + reason);
                    needResume = true;
                    Thread.Sleep(PollIntervalMs);
                    continue;
                }

                _host.DiscardUnacceptedFrames();
                snapshot = _host.InspectPending();
                last = snapshot;

                bool cleanNow = snapshot.DrainRemaining == 0
                                && snapshot.RawFrameCount == 0
                                && snapshot.CallbackInFlight == 0;
                if (cleanNow)
                {
                    clean++;
                    if (clean >= StableSamples) break;
                    // 保持挂起再采一次，确认没有迟到回调或迟到结论。
                    Thread.Sleep(PollIntervalMs);
                    continue;
                }

                clean = 0;
                needResume = true;
                Thread.Sleep(PollIntervalMs);
            }

            if (clean < StableSamples)
            {
                last = _host.InspectPending();
                if (aborted)
                    error = "已请求全部中断，剩余队列随清场丢弃。";
                else
                    error = "排空超时，剩余队列随清场丢弃。";
            }

            StopClearResult stop = StopClearResult.StopFailed;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                stop = _host.StopAndClear(out reason);
                if (stop != StopClearResult.StopFailed) break;
                Log("结束清场失败，准备重试：" + reason);
                Thread.Sleep(500 * (attempt + 1));
            }

            if (stop == StopClearResult.StopFailed)
            {
                error = string.IsNullOrEmpty(reason) ? "停止流程/清场失败。" : reason;
                return StopDrainResult.StopFailed;
            }

            if (stop == StopClearResult.DegradedToIdle)
            {
                error = string.IsNullOrEmpty(reason)
                    ? "生产已停止，但清场复位失败，请重启软件。"
                    : reason;
                return StopDrainResult.DegradedToIdle;
            }

            if (aborted) return StopDrainResult.Aborted;
            if (timedOut) return StopDrainResult.TimedOut;
            return StopDrainResult.Completed;
        }

        private void Log(string message)
        {
            if (_log == null || string.IsNullOrEmpty(message)) return;
            try { _log(message); } catch { }
        }
    }
}
