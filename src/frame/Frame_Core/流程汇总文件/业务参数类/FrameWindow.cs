using System;
using System.Collections.Generic;

namespace Frame_Core.业务参数类
{
    /// <summary>
    /// 按帧号增长的登记表的有界容器：插入顺序淘汰，容量满后移除最旧条目。
    ///
    /// 用于“当前代际登记过哪些帧”这类状态：正常处理延迟远小于容量窗口；
    /// 超出窗口的极晚结果按未登记处理，不再无限保留。
    ///
    /// 容器本身不加锁，调用方必须用既有 _sync/_genSync/SizeSyncLock 保护，
    /// 避免锁中锁与锁顺序反转。
    /// </summary>
    internal sealed class FrameWindow<TKey, TValue>
    {
        /// <summary>
        /// 默认窗口 8192 帧：1000 片/分约 8.2 分钟，100 片/分约 82 分钟，
        /// 远大于尺寸组 TTL（10 秒，约 167 帧）和正常处理延迟。
        /// 这是“迟到结论可被识别的窗口”，不是允许无限迟到。
        /// </summary>
        public const int DefaultCapacity = 8192;

        private sealed class Entry
        {
            public TKey Key;
            public TValue Value;
        }

        private readonly Dictionary<TKey, LinkedListNode<Entry>> _index;
        private readonly LinkedList<Entry> _order = new LinkedList<Entry>();
        private readonly int _capacity;

        public FrameWindow(int capacity = DefaultCapacity)
        {
            _capacity = capacity <= 0 ? DefaultCapacity : capacity;
            _index = new Dictionary<TKey, LinkedListNode<Entry>>();
        }

        public int Count
        {
            get { return _index.Count; }
        }

        public int Capacity
        {
            get { return _capacity; }
        }

        /// <summary>被淘汰条目的回调。回调里的异常只吞掉，不能破坏容器状态。</summary>
        public Action<TKey, TValue> OnEvicted { get; set; }

        public bool TryGetValue(TKey key, out TValue value)
        {
            LinkedListNode<Entry> node;
            if (_index.TryGetValue(key, out node))
            {
                value = node.Value.Value;
                return true;
            }

            value = default(TValue);
            return false;
        }

        public bool ContainsKey(TKey key)
        {
            return _index.ContainsKey(key);
        }

        /// <summary>键已存在返回 false，且不改变插入顺序。新增后超出容量时淘汰最旧条目。</summary>
        public bool TryAdd(TKey key, TValue value)
        {
            if (_index.ContainsKey(key)) return false;

            Entry entry = new Entry { Key = key, Value = value };
            LinkedListNode<Entry> node = _order.AddLast(entry);
            _index[key] = node;

            Trim();
            return true;
        }

        /// <summary>O(1) 移除；键不存在返回 false。</summary>
        public bool Remove(TKey key)
        {
            LinkedListNode<Entry> node;
            if (!_index.TryGetValue(key, out node)) return false;

            _index.Remove(key);
            _order.Remove(node);
            return true;
        }

        public void Clear()
        {
            _index.Clear();
            _order.Clear();
        }

        /// <summary>按插入顺序返回值快照，供 OpenCount/诊断使用。容量有界，分配可控。</summary>
        public TValue[] ValuesSnapshot()
        {
            TValue[] values = new TValue[_order.Count];
            int i = 0;
            foreach (Entry entry in _order) values[i++] = entry.Value;
            return values;
        }

        private void Trim()
        {
            while (_index.Count > _capacity && _order.First != null)
            {
                Entry oldest = _order.First.Value;
                _order.RemoveFirst();
                _index.Remove(oldest.Key);

                Action<TKey, TValue> handler = OnEvicted;
                if (handler == null) continue;
                try { handler(oldest.Key, oldest.Value); }
                catch { /* 淘汰回调是旁路，不能破坏容器 */ }
            }
        }
    }
}
