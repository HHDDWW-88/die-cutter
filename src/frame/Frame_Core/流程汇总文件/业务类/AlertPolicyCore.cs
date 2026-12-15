using System;
using System.Collections.Generic;

namespace Frame_Core.业务类
{
    /// <summary>
    /// 告警提醒策略：
    /// Repeatable 每次事件都可提醒（同 key 窗口未关时仍只保留一个窗）；
    /// Once 同一故障周期只提醒一次，Reset 后重新武装；
    /// Throttled 同 key 在窗口内只提醒一次，窗口外可再次提醒。
    /// </summary>
    public enum AlertRepeatPolicy
    {
        Repeatable = 0,
        Once = 1,
        Throttled = 2,
    }

    public sealed class AlertDecision
    {
        public bool Notify;
        public bool IsUpdate;
        public long Occurrences;
        public bool Acknowledged;
    }

    /// <summary>自动告警节流档位：集中定义，避免窗口魔法数字散落调用点。</summary>
    public static class AlertThrottle
    {
        /// <summary>设备高频故障（相机抓图/光源等）30 秒一次。</summary>
        public const int DeviceFaultMs = 30 * 1000;
        /// <summary>运行数据/流程异常类 60 秒一次。</summary>
        public const int DataFaultMs = 60 * 1000;
        /// <summary>周期提醒（点检待办等）10 分钟一次。</summary>
        public const int PeriodicReminderMs = 10 * 60 * 1000;
        /// <summary>磁盘积压/超限提醒 30 分钟一次。</summary>
        public const int DiskReminderMs = 30 * 60 * 1000;
    }

    /// <summary>
    /// 统一告警策略核：只负责“这个 key 现在该不该弹、累计多少次”，
    /// 不依赖界面、Project、日志，供 AlertCenter 与 TJBJInfo 共用。
    /// key 必须是稳定的故障身份，不能拼帧号/变化数值；容量有上限防止长跑无限增长。
    /// </summary>
    public sealed class AlertPolicyCore
    {
        private sealed class Entry
        {
            public AlertRepeatPolicy Policy;
            public AlertPriority Priority;
            public long LastNotifiedMs;
            public long LastSeenMs;
            public long Occurrences;
            public bool EverNotified;
            public bool Acknowledged;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Func<long> _nowMs;
        private readonly int _capacity;

        public AlertPolicyCore(Func<long> nowMs = null, int capacity = 1024)
        {
            _nowMs = nowMs ?? Frame_Core.业务参数类.MonotonicClock.NowMs;
            _capacity = capacity < 1 ? 1 : capacity;
        }

        /// <summary>
        /// 投递一次事件并返回是否允许通知。调用方仅在 Notify=true 时重新展示/投递；
        /// 被抑制的事件仍累计 Occurrences 并刷新时间，便于窗口正文显示累计次数。
        /// </summary>
        public AlertDecision Decide(string key, AlertRepeatPolicy policy, int throttleMs, AlertPriority priority)
        {
            if (key == null) key = "";
            if (throttleMs < 0) throttleMs = 0;
            long now = _nowMs();

            lock (_sync)
            {
                Entry entry;
                if (!_entries.TryGetValue(key, out entry))
                {
                    if (_entries.Count >= _capacity) EvictOldestLocked();
                    entry = new Entry();
                    _entries[key] = entry;
                }

                bool everNotified = entry.EverNotified;
                bool priorityUpgrade = everNotified && (int)priority < (int)entry.Priority;

                entry.Occurrences++;
                entry.LastSeenMs = now;
                entry.Policy = policy;

                bool canNotify;
                if (!everNotified)
                {
                    canNotify = true;
                }
                else if (priorityUpgrade)
                {
                    canNotify = true;
                }
                else if (policy == AlertRepeatPolicy.Once)
                {
                    canNotify = false;
                }
                else if (policy == AlertRepeatPolicy.Throttled)
                {
                    // 窗口内一律抑制；窗口到期再次提醒（即使之前关过窗）。
                    canNotify = now - entry.LastNotifiedMs >= throttleMs;
                }
                else
                {
                    // Repeatable：窗口仍打开时同/低优先级合并；用户关窗确认后下一次事件可重新弹。
                    canNotify = entry.Acknowledged;
                }

                if (!canNotify)
                {
                    return new AlertDecision
                    {
                        Notify = false,
                        IsUpdate = false,
                        Occurrences = entry.Occurrences,
                        Acknowledged = entry.Acknowledged,
                    };
                }

                bool isUpdate = priorityUpgrade;
                entry.Priority = priority;
                entry.EverNotified = true;
                entry.Acknowledged = false;
                entry.LastNotifiedMs = now;
                return new AlertDecision
                {
                    Notify = true,
                    IsUpdate = isUpdate,
                    Occurrences = entry.Occurrences,
                    Acknowledged = false,
                };
            }
        }

        /// <summary>用户关窗确认：只隐藏并抑制 Once/Throttled，不解除故障记录。</summary>
        public void Acknowledge(string key)
        {
            if (key == null) key = "";
            lock (_sync)
            {
                Entry entry;
                if (_entries.TryGetValue(key, out entry)) entry.Acknowledged = true;
            }
        }

        /// <summary>故障解除：清掉记录与冷却窗口，下一次事件可重新通知。</summary>
        public void Reset(string key)
        {
            if (key == null) key = "";
            lock (_sync) { _entries.Remove(key); }
        }

        public void ResetAll()
        {
            lock (_sync) { _entries.Clear(); }
        }

        /// <summary>最近一次记录的累计次数；不存在返回 0。供汇总/诊断使用。</summary>
        public long TotalCount(string key)
        {
            if (key == null) key = "";
            lock (_sync)
            {
                Entry entry;
                return _entries.TryGetValue(key, out entry) ? entry.Occurrences : 0;
            }
        }

        private void EvictOldestLocked()
        {
            string oldestKey = null;
            long oldest = long.MaxValue;
            foreach (KeyValuePair<string, Entry> pair in _entries)
            {
                if (pair.Value.LastSeenMs < oldest)
                {
                    oldest = pair.Value.LastSeenMs;
                    oldestKey = pair.Key;
                }
            }
            if (oldestKey != null) _entries.Remove(oldestKey);
        }
    }
}
