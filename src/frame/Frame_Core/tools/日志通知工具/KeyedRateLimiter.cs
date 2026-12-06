using System;
using System.Collections.Generic;
using System.Text;

namespace Frame_Core
{
    /// <summary>
    /// 按 key 限流的日志计数器。
    ///
    /// 计数与限流分离：每次调用都递增累计值，限流只决定“这一条要不要写日志”。
    /// key 数量有上限，超出时淘汰最久未放行的 key，避免长期运行无限增长。
    /// </summary>
    public sealed class KeyedRateLimiter
    {
        private sealed class Entry
        {
            public long LastAllowedMs;
            /// <summary>最近一次调用时间：容量淘汰按它判断“最久未使用”。</summary>
            public long LastSeenMs;
            public long Count;
            public bool EverAllowed;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Func<long> _nowMs;
        private readonly int _capacity;
        private long _evictedKeys;

        public KeyedRateLimiter(Func<long> nowMs, int capacity = 256)
        {
            _nowMs = nowMs ?? (() => DateTime.UtcNow.Ticks / TimeSpan.TicksPerMillisecond);
            _capacity = capacity < 1 ? 1 : capacity;
        }

        public long EvictedKeys
        {
            get { lock (_sync) { return _evictedKeys; } }
        }

        /// <summary>
        /// 记录一次调用并判断是否允许写日志。
        /// 首次立即放行；之后同一 key 每 intervalMs 放行一条。
        /// </summary>
        public bool ShouldLog(string key, int intervalMs, out long totalCount)
        {
            if (key == null) key = "";
            if (intervalMs < 0) intervalMs = 0;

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

                entry.Count++;
                entry.LastSeenMs = now;
                totalCount = entry.Count;

                if (!entry.EverAllowed || intervalMs == 0 || now - entry.LastAllowedMs >= intervalMs)
                {
                    entry.EverAllowed = true;
                    entry.LastAllowedMs = now;
                    return true;
                }

                return false;
            }
        }

        public long TotalCount(string key)
        {
            if (key == null) key = "";
            lock (_sync)
            {
                Entry entry;
                return _entries.TryGetValue(key, out entry) ? entry.Count : 0;
            }
        }

        public void Reset(string key)
        {
            if (key == null) key = "";
            lock (_sync) { _entries.Remove(key); }
        }

        public void ResetAll()
        {
            lock (_sync) { _entries.Clear(); }
        }

        /// <summary>每个 key 的累计次数。结束膜卷/恢复时写一条汇总，避免限流造成信息丢失。</summary>
        public string Summary()
        {
            lock (_sync)
            {
                if (_entries.Count == 0) return "";

                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, Entry> pair in _entries)
                {
                    sb.Append(pair.Key).Append(" = ").Append(pair.Value.Count).Append(" 次；");
                }
                if (_evictedKeys > 0) sb.Append("已淘汰 key ").Append(_evictedKeys).Append(" 个");
                return sb.ToString();
            }
        }

        private void EvictOldestLocked()
        {
            string oldestKey = null;
            long oldest = long.MaxValue;
            foreach (KeyValuePair<string, Entry> pair in _entries)
            {
                // 按“最近一次调用”淘汰：被频繁抑制的热 key 不能因为久未放行而被误删
                if (pair.Value.LastSeenMs < oldest)
                {
                    oldest = pair.Value.LastSeenMs;
                    oldestKey = pair.Key;
                }
            }

            if (oldestKey != null)
            {
                _entries.Remove(oldestKey);
                _evictedKeys++;
            }
        }
    }
}
