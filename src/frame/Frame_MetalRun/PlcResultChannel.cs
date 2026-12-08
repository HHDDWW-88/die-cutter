using System;
using System.Collections.Generic;

namespace Frame_MetalRun
{
    /// <summary>
    /// 一帧结果从 Register 到结果入队的耗时快照。
    /// 发布侧再补发布等待与 PLC 写；Measured=false 时分段不可信，只做兜底预算。
    /// </summary>
    public sealed class PlcResultTiming
    {
        public bool Measured;
        public long TriggerAtMs;
        public long VerdictAtMs;
        public long QueueWaitMs;
        public long VisionMs;
        public long SettleMs;
        public long EnqueuedAtMs;
    }

    /// <summary>一条待发布的结论。Attempts 由发布器在发送前置 1，仅用于仿真显示。</summary>
    public sealed class PlcResultItem
    {
        public int FrameId;
        public PlcResult Value;
        public int Attempts;
        public DateTime CreatedAt;

        /// <summary>帧分段耗时；测试/旧路径可能为 null，表示未测量。</summary>
        public PlcResultTiming Timing;
    }

    /// <summary>
    /// 单通道结果队列：视觉流程入队，发布器取队首。
    /// 只取队首、成功才移除；满了拒绝新入队，不丢最老的一条。
    /// </summary>
    public sealed class PlcResultChannel
    {
        private readonly object _sync = new object();
        private readonly LinkedList<PlcResultItem> _items = new LinkedList<PlcResultItem>();

        public PlcResultChannel(string name, int capacity = 64)
        {
            Name = name;
            Capacity = capacity <= 0 ? 64 : capacity;
        }

        public string Name { get; private set; }
        public int Capacity { get; private set; }

        /// <summary>PLC 发布通道暂停标记；发布器已不主动暂停，保留给仿真状态显示。</summary>
        public bool IsPaused { get; private set; }

        public int RejectedCount { get; private set; }

        public int Count
        {
            get { lock (_sync) { return _items.Count; } }
        }

        public int LastCompletedFrameId { get; private set; }

        public bool Enqueue(int frameId, PlcResult value, PlcResultTiming timing = null)
        {
            lock (_sync)
            {
                if (_items.Count >= Capacity)
                {
                    RejectedCount++;
                    return false;
                }

                _items.AddLast(new PlcResultItem
                {
                    FrameId = frameId,
                    Value = value,
                    CreatedAt = DateTime.Now,
                    Timing = timing,
                });
                return true;
            }
        }

        public bool TryPeek(out PlcResultItem item)
        {
            lock (_sync)
            {
                item = _items.Count > 0 ? _items.First.Value : null;
                return item != null;
            }
        }

        public void Complete()
        {
            lock (_sync)
            {
                if (_items.Count == 0) return;
                LastCompletedFrameId = _items.First.Value.FrameId;
                _items.RemoveFirst();
            }
        }

        /// <summary>
        /// 只移除指定的队首项。发布器先 Peek 再写；若期间通道被其它线程清空并换了新队首，
        /// 无参 Complete 会把新项误删，这里用引用相等挡住。
        /// </summary>
        public bool Complete(PlcResultItem expected)
        {
            lock (_sync)
            {
                if (expected == null || _items.Count == 0) return false;
                if (!ReferenceEquals(_items.First.Value, expected)) return false;

                LastCompletedFrameId = expected.FrameId;
                _items.RemoveFirst();
                return true;
            }
        }

        public void Pause()
        {
            lock (_sync) { IsPaused = true; }
        }

        public void Resume()
        {
            lock (_sync)
            {
                IsPaused = false;
                if (_items.Count > 0) _items.First.Value.Attempts = 0;
            }
        }

        public void Clear()
        {
            lock (_sync)
            {
                _items.Clear();
                IsPaused = false;
                RejectedCount = 0;
            }
        }

        public PlcResultItem[] Snapshot()
        {
            lock (_sync)
            {
                var buffer = new PlcResultItem[_items.Count];
                _items.CopyTo(buffer, 0);
                return buffer;
            }
        }
    }
}
