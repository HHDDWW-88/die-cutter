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
    /// 一条未关闭的告警。Key 由调用方保证稳定且数量有限：
    /// 用“故障类别 + 相机/通道名”，禁止把帧号拼进来，否则告警本身会随帧增长。
    /// </summary>
    public sealed class AlertRequest
    {
        public string Key { get; private set; }
        public string Title { get; private set; }
        public string Message { get; private set; }
        public AlertPriority Priority { get; private set; }
        public Action Retry { get; private set; }
        public long Sequence { get; private set; }
        public DateTime CreatedAt { get; private set; }

        internal AlertRequest(string key, string title, string message,
            AlertPriority priority, Action retry, long sequence)
        {
            Key = key;
            Title = title;
            Message = message;
            Priority = priority;
            Retry = retry;
            Sequence = sequence;
            CreatedAt = DateTime.Now;
        }

        /// <summary>同 key 再次告警时只允许升级优先级，不覆盖原有正文，避免持续故障刷屏。</summary>
        internal void Escalate(AlertPriority priority, Action retry)
        {
            if ((int)priority < (int)Priority) Priority = priority;
            if (retry != null) Retry = retry;
        }
    }

    /// <summary>
    /// 统一告警中心。只产生事件、保存未关闭告警，不依赖任何界面类型，
    /// 因此相机回调、视觉线程、通讯线程都可以直接调用。
    ///
    /// 界面层用 <see cref="Raised"/> 建非模态窗；没有订阅者时告警仍在 pending 与日志里，
    /// 不会因为主窗体还没建好而丢掉启动阶段的错误。
    /// </summary>
    public static class AlertCenter
    {
        private static readonly object _sync = new object();
        private static readonly Dictionary<string, AlertRequest> _pending =
            new Dictionary<string, AlertRequest>(StringComparer.Ordinal);
        private static long _sequence;

        /// <summary>参数为（告警，是否同 key 的优先级升级）。可能在任意线程触发，订阅者自行切回 UI 线程。</summary>
        public static event Action<AlertRequest, bool> Raised;

        /// <summary>指定 key 被撤销（通道恢复、换卷等），界面应关闭对应窗口。</summary>
        public static event Action<string> Dismissed;

        /// <summary>全部撤销（结束膜卷/换卷），界面应关闭所有告警窗。</summary>
        public static event Action DismissedAll;

        /// <summary>
        /// 投递告警。同一 key 在 Dismiss 之前只提示一次；再次投递只有优先级更高时才更新并重新置前。
        /// </summary>
        public static void Raise(string key, string title, string message,
            AlertPriority priority = AlertPriority.Warning, Action retry = null)
        {
            if (string.IsNullOrEmpty(key))
                key = (title ?? "") + "|" + (message ?? "");

            AlertRequest request;
            bool isUpdate = false;
            bool shouldNotify = true;

            lock (_sync)
            {
                AlertRequest existing;
                if (_pending.TryGetValue(key, out existing))
                {
                    if ((int)priority < (int)existing.Priority)
                    {
                        existing.Escalate(priority, retry);
                        request = existing;
                        isUpdate = true;
                    }
                    else
                    {
                        // 同级/更低优先级：保持原窗口与正文，避免持续故障把界面刷满
                        request = existing;
                        shouldNotify = false;
                    }
                }
                else
                {
                    request = new AlertRequest(key, title, message, priority, retry, ++_sequence);
                    _pending[key] = request;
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

        /// <summary>撤销指定告警（通道恢复、告警解除）。没有该 key 时只当无操作。</summary>
        public static void Dismiss(string key)
        {
            if (string.IsNullOrEmpty(key)) return;

            bool removed;
            lock (_sync) { removed = _pending.Remove(key); }
            if (!removed) return;

            Action<string> handler = Dismissed;
            if (handler == null) return;
            try { handler(key); }
            catch (Exception ex) { AppLog.Error("告警撤销投递失败：" + ex); }
        }

        /// <summary>撤销全部告警。结束膜卷/换卷时调用，避免上一卷的告警挡住下一次操作。</summary>
        public static void DismissAll()
        {
            int count;
            lock (_sync)
            {
                count = _pending.Count;
                _pending.Clear();
            }
            if (count == 0) return;

            Action handler = DismissedAll;
            if (handler == null) return;
            try { handler(); }
            catch (Exception ex) { AppLog.Error("告警批量撤销失败：" + ex); }
        }

        /// <summary>当前未关闭告警，按优先级升序、同优先级按投递先后排列。界面 Attach 时用它补显示。</summary>
        public static List<AlertRequest> Snapshot()
        {
            List<AlertRequest> list;
            lock (_sync) { list = new List<AlertRequest>(_pending.Values); }

            list.Sort(delegate (AlertRequest a, AlertRequest b)
            {
                int byPriority = ((int)a.Priority).CompareTo((int)b.Priority);
                return byPriority != 0 ? byPriority : a.Sequence.CompareTo(b.Sequence);
            });
            return list;
        }
    }
}
