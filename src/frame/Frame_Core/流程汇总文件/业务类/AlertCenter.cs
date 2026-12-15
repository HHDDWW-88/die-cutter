using LogTool;
using System;
using System.Collections.Generic;

namespace Frame_Core.业务类
{
    /// <summary>
    /// 告警优先级。数值越小越优先，界面据此排序并把最高优先级置于最前。
    /// </summary>
    public enum AlertPriority
    {
        Critical = 0,
        Error = 1,
        Warning = 2,
        Info = 3,
    }

    /// <summary>
    /// 一条未解除的告警。Key 由调用方保证稳定且数量有限：
    /// 用“故障类别 + 相机/通道/工位/检测项”等身份，禁止把帧号拼进来，否则告警本身会随帧增长。
    /// </summary>
    public sealed class AlertRequest
    {
        public string Key { get; private set; }
        public string Title { get; private set; }
        public string Message { get; private set; }
        public AlertPriority Priority { get; private set; }
        public AlertRepeatPolicy Policy { get; private set; }
        public Action Retry { get; private set; }
        public long Sequence { get; private set; }
        public DateTime CreatedAt { get; private set; }
        public long Occurrences { get; internal set; }
        public DateTime LastOccurredAt { get; internal set; }
        public bool Acknowledged { get; internal set; }

        internal AlertRequest(string key, string title, string message,
            AlertPriority priority, AlertRepeatPolicy policy, Action retry, long sequence, long occurrences)
        {
            Key = key;
            Title = title;
            Message = message;
            Priority = priority;
            Policy = policy;
            Retry = retry;
            Sequence = sequence;
            CreatedAt = DateTime.Now;
            Occurrences = occurrences;
            LastOccurredAt = DateTime.Now;
        }

        /// <summary>同 key 再次告警时只允许升级优先级，不覆盖原有正文，避免持续故障刷屏。</summary>
        internal void Escalate(AlertPriority priority, Action retry, long occurrences)
        {
            if ((int)priority < (int)Priority) Priority = priority;
            if (retry != null) Retry = retry;
            Occurrences = occurrences;
            LastOccurredAt = DateTime.Now;
            Acknowledged = false;
        }

        /// <summary>新的提醒周期开始（关窗后再次事件/节流窗口到期）：刷新正文与策略。</summary>
        internal void UpdateOnNotify(string title, string message, AlertPriority priority,
            AlertRepeatPolicy policy, Action retry, long occurrences)
        {
            Title = title;
            Message = message;
            Priority = priority;
            Policy = policy;
            Retry = retry;
            Occurrences = occurrences;
            LastOccurredAt = DateTime.Now;
            Acknowledged = false;
        }

        internal void TouchOccurrences(long occurrences)
        {
            Occurrences = occurrences;
            LastOccurredAt = DateTime.Now;
        }
    }

    /// <summary>
    /// 统一告警中心。只产生事件、保存未解除告警，不依赖任何界面类型，
    /// 因此相机回调、视觉线程、通讯线程都可以直接调用。
    ///
    /// 策略语义见 <see cref="AlertPolicyCore"/>：
    /// - Raise = Repeatable（兼容旧调用）
    /// - RaiseOnce = 同一故障周期只提醒一次，Dismiss/ResetRun 后重新武装
    /// - RaiseThrottled = 同 key 时间窗内只提醒一次
    /// 用户关窗只调用 Acknowledge；故障解除调用 Dismiss；换卷/清场调用 ResetRun。
    /// </summary>
    public static class AlertCenter
    {
        private static readonly object _sync = new object();
        private static readonly Dictionary<string, AlertRequest> _pending =
            new Dictionary<string, AlertRequest>(StringComparer.Ordinal);
        private static long _sequence;

        /// <summary>策略核；测试可替换为可控时钟实例，生产默认用单调时钟。</summary>
        internal static AlertPolicyCore PolicyCore =
            new AlertPolicyCore(Frame_Core.业务参数类.MonotonicClock.NowMs);

        /// <summary>参数为（告警，是否同 key 的优先级升级）。可能在任意线程触发，订阅者自行切回 UI 线程。</summary>
        public static event Action<AlertRequest, bool> Raised;

        /// <summary>指定 key 被撤销（通道恢复、故障解除），界面应关闭对应窗口。</summary>
        public static event Action<string> Dismissed;

        /// <summary>全部撤销（结束膜卷/换卷/清场），界面应关闭所有告警窗。</summary>
        public static event Action DismissedAll;

        /// <summary>兼容旧调用：每次事件可提醒，窗口未关时同/低优先级合并。</summary>
        public static void Raise(string key, string title, string message,
            AlertPriority priority = AlertPriority.Warning, Action retry = null)
        {
            Publish(key, title, message, priority, retry, AlertRepeatPolicy.Repeatable, 0);
        }

        /// <summary>同一故障周期/卷内只提醒一次；故障解除或换卷 Reset 后才重新武装。</summary>
        public static void RaiseOnce(string key, string title, string message,
            AlertPriority priority = AlertPriority.Warning, Action retry = null)
        {
            Publish(key, title, message, priority, retry, AlertRepeatPolicy.Once, 0);
        }

        /// <summary>同一 key 时间窗内只提醒一次，窗口内累计次数，窗口外再次提醒。</summary>
        public static void RaiseThrottled(string key, string title, string message, int throttleMs,
            AlertPriority priority = AlertPriority.Warning, Action retry = null)
        {
            Publish(key, title, message, priority, retry, AlertRepeatPolicy.Throttled, throttleMs);
        }

        private static void Publish(string key, string title, string message,
            AlertPriority priority, Action retry, AlertRepeatPolicy policy, int throttleMs)
        {
            if (string.IsNullOrEmpty(key))
                key = (title ?? "") + "|" + (message ?? "");

            AlertDecision decision = PolicyCore.Decide(key, policy, throttleMs, priority);
            AlertRequest request;
            bool shouldNotify;
            bool isUpdate = decision.IsUpdate;

            lock (_sync)
            {
                AlertRequest existing;
                if (_pending.TryGetValue(key, out existing))
                {
                    if (!decision.Notify)
                    {
                        existing.TouchOccurrences(decision.Occurrences);
                        return;
                    }

                    request = existing;
                    if (isUpdate)
                        existing.Escalate(priority, retry, decision.Occurrences);
                    else
                        existing.UpdateOnNotify(title, message, priority, policy, retry, decision.Occurrences);
                    shouldNotify = true;
                }
                else
                {
                    if (!decision.Notify) return;
                    request = new AlertRequest(key, title, message, priority, policy, retry,
                        ++_sequence, decision.Occurrences);
                    _pending[key] = request;
                    shouldNotify = true;
                }
            }

            if (!shouldNotify) return;

            // 日志无条件写：它是现场追查的唯一依据，不因界面是否在而省略。
            // 日志/界面 sink 自身异常不能反向打断相机回调或视觉线程。
            try
            {
                if ((int)request.Priority <= (int)AlertPriority.Error)
                    AppLog.Error(string.Format("[{0}] {1}", request.Title, request.Message));
                else
                    AppLog.Warn(string.Format("[{0}] {1}", request.Title, request.Message));
            }
            catch { }

            Action<AlertRequest, bool> handler = Raised;
            if (handler == null) return;

            try { handler(request, isUpdate); }
            catch (Exception ex) { AppLog.Error("告警投递失败：" + ex); }
        }

        /// <summary>用户关闭告警窗：标记确认，不解除故障；Once/Throttled 不会下一帧重新弹。</summary>
        public static void Acknowledge(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            PolicyCore.Acknowledge(key);
            lock (_sync)
            {
                AlertRequest request;
                if (_pending.TryGetValue(key, out request)) request.Acknowledged = true;
            }
        }

        /// <summary>撤销指定告警（故障解除、通道恢复）。清掉抑制状态，下一次故障可重新提醒。</summary>
        public static void Dismiss(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            PolicyCore.Reset(key);

            bool removed;
            lock (_sync) { removed = _pending.Remove(key); }
            if (!removed) return;

            Action<string> handler = Dismissed;
            if (handler == null) return;
            try { handler(key); }
            catch (Exception ex) { AppLog.Error("告警撤销投递失败：" + ex); }
        }

        /// <summary>撤销全部告警并重置策略状态。结束膜卷/换卷/清场时调用。</summary>
        public static void ResetRun()
        {
            PolicyCore.ResetAll();
            bool hadAny;
            lock (_sync)
            {
                hadAny = _pending.Count > 0;
                _pending.Clear();
            }
            if (!hadAny) return;

            Action handler = DismissedAll;
            if (handler == null) return;
            try { handler(); }
            catch (Exception ex) { AppLog.Error("告警批量撤销失败：" + ex); }
        }

        /// <summary>兼容旧入口，等价于 ResetRun。</summary>
        public static void DismissAll()
        {
            ResetRun();
        }

        /// <summary>当前未确认/未解除告警，按优先级升序、同优先级按投递先后排列。界面 Attach 时用它补显示。</summary>
        public static List<AlertRequest> Snapshot()
        {
            List<AlertRequest> list;
            lock (_sync)
            {
                list = new List<AlertRequest>();
                foreach (AlertRequest request in _pending.Values)
                {
                    if (!request.Acknowledged) list.Add(request);
                }
            }

            list.Sort(delegate (AlertRequest a, AlertRequest b)
            {
                int byPriority = ((int)a.Priority).CompareTo((int)b.Priority);
                return byPriority != 0 ? byPriority : a.Sequence.CompareTo(b.Sequence);
            });
            return list;
        }
    }
}
