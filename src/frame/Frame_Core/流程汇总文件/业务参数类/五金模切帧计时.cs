using System;
using System.Collections.Generic;

namespace Frame_Core.业务参数类
{
    /// <summary>一个工位最近若干帧的视觉耗时快照。数组按完成顺序排列。</summary>
    public sealed class FrameTimingSnapshot
    {
        public int Generation;
        public long Version;
        public int Count;
        public int[] FrameIds;
        public double[] ElapsedMs;
        public FrameSettlementState[] Verdicts;

        /// <summary>视觉线程取图到结算的耗时；与 ElapsedMs 同窗口。</summary>
        public double[] ProcessElapsedMs;
        public double ProcessLastMs;
        public double ProcessAvgMs;
        public double ProcessMinMs;
        public double ProcessMaxMs;
        /// <summary>累计统计时长：首帧完成起点到最近一帧完成为止（毫秒）。</summary>
        public double DurationMs;
        public double LastMs;
        public double AvgMs;
        public double MinMs;
        public double MaxMs;
    }

    /// <summary>
    /// 五金三工位的耗时：端到端 = 帧号分配（入队）→ 结论认领；处理 = 视觉线程取图 → 结论认领。
    ///
    /// 处理耗时不含 alreadyDealGrabImage 的排队等待，端到端减处理就是排队时间。
    /// 两者都不包含结果入队与 PLC 发送。真机 Enabled=false，所有入口首行返回，零分配。
    ///
    /// 键必须带工位：上下线独立计数后同号是常态，只按帧号会把两路混成一个样本。
    /// </summary>
    public static class 五金模切帧计时
    {
        /// <summary>每个工位保留的样本数，与主界面曲线图的 100 点窗口一致。</summary>
        public const int WindowCapacity = 100;

        private sealed class StationBuffer
        {
            /// <summary>本代际已 Begin 过的帧号：尺寸三路重复 Register、迟到路都靠它去重。</summary>
            public readonly HashSet<int> Begun = new HashSet<int>();

            /// <summary>已开始、尚未认领结论的帧。</summary>
            public readonly Dictionary<int, long> Open = new Dictionary<int, long>();

            /// <summary>视觉线程已取图、尚未认领结论的帧；尺寸三路同号只记第一路。</summary>
            public readonly Dictionary<int, long> OpenProcess = new Dictionary<int, long>();

            public readonly int[] FrameIds = new int[WindowCapacity];
            public readonly double[] ElapsedMs = new double[WindowCapacity];
            public readonly double[] ProcessElapsedMs = new double[WindowCapacity];
            public readonly FrameSettlementState[] Verdicts = new FrameSettlementState[WindowCapacity];
            public int Head;
            public int RingCount;
            public int TotalCount;
            public long Version;
            /// <summary>首个完成帧的起点时刻；0 表示尚未有完成帧。</summary>
            public long FirstCompletedStartMs;
            /// <summary>最近一个完成帧的结束时刻；用于累计吞吐。</summary>
            public long LastEndMs;

            public void Push(int frameId, double elapsedMs, double processElapsedMs, FrameSettlementState verdict)
            {
                FrameIds[Head] = frameId;
                ElapsedMs[Head] = elapsedMs;
                ProcessElapsedMs[Head] = processElapsedMs;
                Verdicts[Head] = verdict;
                Head = (Head + 1) % WindowCapacity;
                if (RingCount < WindowCapacity) RingCount++;
                TotalCount++;
                Version++;
            }

            public void Clear()
            {
                Begun.Clear();
                Open.Clear();
                OpenProcess.Clear();
                Array.Clear(FrameIds, 0, FrameIds.Length);
                Array.Clear(ElapsedMs, 0, ElapsedMs.Length);
                Array.Clear(ProcessElapsedMs, 0, ProcessElapsedMs.Length);
                Array.Clear(Verdicts, 0, Verdicts.Length);
                Head = 0;
                RingCount = 0;
                TotalCount = 0;
                FirstCompletedStartMs = 0;
                LastEndMs = 0;
                Version++;
            }
        }

        private static readonly object _sync = new object();
        private static readonly StationBuffer[] _buffers =
        {
            new StationBuffer(), // 上线扫
            new StationBuffer(), // 下线扫
            new StationBuffer(), // 尺寸
        };

        private static volatile bool _enabled;
        private static volatile bool _suspended;
        private static int _generation = -1;

        /// <summary>仅五金仿真置 true；真机保持 false。开关切换时清空旧数据。</summary>
        public static bool Enabled
        {
            get { return _enabled; }
            set
            {
                if (_enabled == value) return;

                lock (_sync)
                {
                    _enabled = value;
                    _generation = -1;
                    _suspended = false;
                    ClearCore();
                }
            }
        }

        /// <summary>
        /// 帧号分配成功后调用。generation 必须与 Register 捕获的代际一致；
        /// 只接受当前代际，旧代际的迟到帧直接忽略，不能反过来清掉新代际的样本。
        /// </summary>
        public static void Begin(int frameId, 五金模切帧序号.FrameStation station, int generation)
        {
            if (!_enabled || frameId <= 0) return;

            lock (_sync)
            {
                // 快路径读到的 Enabled 可能在等锁期间被关闭：锁内再确认一次。
                if (!_enabled) return;

                if (_generation < 0)
                {
                    // 首次启用/换代后第一帧：以它带入的代际为准。
                    _generation = generation;
                    ClearCore();
                }
                else if (generation != _generation)
                {
                    // 迟到帧（Register 捕获的是旧代际）或异常代际：不采样，也不清当前数据。
                    return;
                }

                // 暂停期间开始/结束的帧不采样：暂停时长不是视觉耗时。
                if (_suspended) return;

                StationBuffer buffer = BufferOf(station);
                if (!buffer.Begun.Add(frameId)) return;

                buffer.Open[frameId] = MonotonicClock.NowMs();
            }
        }

        /// <summary>
        /// 视觉线程从 alreadyDealGrabImage 取到帧后调用，作为“处理耗时”的起点。
        /// 端到端起点仍是 Begin（入队），两者差值就是排队等待。
        /// 尺寸三路同号只记第一路：组处理从最早到齐的一路开始。
        /// </summary>
        public static void ProcessBegin(int frameId, 五金模切帧序号.FrameStation station)
        {
            if (!_enabled || frameId <= 0) return;

            lock (_sync)
            {
                if (!_enabled || _suspended) return;

                StationBuffer buffer = BufferOf(station);
                // 只对仍在途的帧登记：已结算或换代清掉的旧帧不参与。
                if (!buffer.Open.ContainsKey(frameId)) return;
                if (buffer.OpenProcess.ContainsKey(frameId)) return;
                buffer.OpenProcess[frameId] = MonotonicClock.NowMs();
            }
        }

        /// <summary>
        /// 结论认领成功后调用。verdict 用于折线图逐点着色（OK/NG/待检）；
        /// 取不到起点（未 Begin、跨暂停、旧代际）直接忽略；同帧重复 End 不会产生第二条样本。
        /// </summary>
        public static void End(int frameId, 五金模切帧序号.FrameStation station, FrameSettlementState verdict)
        {
            if (!_enabled || frameId <= 0 || _suspended) return;

            lock (_sync)
            {
                if (!_enabled) return;

                StationBuffer buffer = BufferOf(station);

                long startMs;
                if (!buffer.Open.TryGetValue(frameId, out startMs)) return;
                buffer.Open.Remove(frameId);

                long endMs = MonotonicClock.NowMs();
                long elapsed = endMs - startMs;
                if (elapsed < 0) elapsed = 0;

                long processStartMs;
                double processElapsed = elapsed;
                if (buffer.OpenProcess.TryGetValue(frameId, out processStartMs))
                {
                    long value = endMs - processStartMs;
                    if (value < 0) value = 0;
                    processElapsed = value;
                    buffer.OpenProcess.Remove(frameId);
                }

                // 累计吞吐的统计时长：从首个完成帧的起点到最近一帧完成。
                if (buffer.FirstCompletedStartMs == 0) buffer.FirstCompletedStartMs = startMs;
                buffer.LastEndMs = endMs;
                buffer.Push(frameId, elapsed, processElapsed, verdict);
            }
        }

        /// <summary>暂停视觉流程：丢弃在途起点，恢复后不会把暂停时长算进耗时。</summary>
        public static void Suspend()
        {
            if (!_enabled) return;

            lock (_sync)
            {
                _suspended = true;
                foreach (StationBuffer buffer in _buffers)
                {
                    buffer.Open.Clear();
                    buffer.OpenProcess.Clear();
                }
            }
        }

        public static void Resume()
        {
            if (!_enabled) return;

            lock (_sync) { _suspended = false; }
        }

        /// <summary>停机/换卷/复位：记录新代际并清空样本与在途起点，UI 下一拍清图。</summary>
        public static void NewGeneration(int generation)
        {
            if (!_enabled) return;

            lock (_sync)
            {
                // 明确写入新代际：Bump 之后旧代际的迟到 Begin 会被直接忽略。
                _generation = generation;
                _suspended = false;
                ClearCore();
            }
        }

        /// <summary>返回固定顺序：上线扫 / 下线扫 / 尺寸。UI 只按索引取，不认识枚举。</summary>
        public static FrameTimingSnapshot[] GetSnapshot()
        {
            lock (_sync)
            {
                return new[]
                {
                    SnapshotOf(_buffers[0]),
                    SnapshotOf(_buffers[1]),
                    SnapshotOf(_buffers[2]),
                };
            }
        }

        private static StationBuffer BufferOf(五金模切帧序号.FrameStation station)
        {
            int index = (int)station;
            if (index < 0 || index >= _buffers.Length) index = 0;
            return _buffers[index];
        }

        private static void ClearCore()
        {
            foreach (StationBuffer buffer in _buffers) buffer.Clear();
        }

        private static FrameTimingSnapshot SnapshotOf(StationBuffer buffer)
        {
            int count = buffer.RingCount;
            int[] frameIds = new int[count];
            double[] elapsed = new double[count];
            double[] processElapsed = new double[count];
            FrameSettlementState[] verdicts = new FrameSettlementState[count];

            int start = (buffer.Head - count + WindowCapacity) % WindowCapacity;
            double sum = 0;
            double min = double.MaxValue;
            double max = 0;
            double processSum = 0;
            double processMin = double.MaxValue;
            double processMax = 0;
            for (int i = 0; i < count; i++)
            {
                int index = (start + i) % WindowCapacity;
                frameIds[i] = buffer.FrameIds[index];
                elapsed[i] = buffer.ElapsedMs[index];
                processElapsed[i] = buffer.ProcessElapsedMs[index];
                verdicts[i] = buffer.Verdicts[index];
                sum += elapsed[i];
                if (elapsed[i] < min) min = elapsed[i];
                if (elapsed[i] > max) max = elapsed[i];
                processSum += processElapsed[i];
                if (processElapsed[i] < processMin) processMin = processElapsed[i];
                if (processElapsed[i] > processMax) processMax = processElapsed[i];
            }

            return new FrameTimingSnapshot
            {
                Generation = _generation,
                Version = buffer.Version,
                Count = buffer.TotalCount,
                FrameIds = frameIds,
                ElapsedMs = elapsed,
                ProcessElapsedMs = processElapsed,
                Verdicts = verdicts,
                DurationMs = buffer.LastEndMs > buffer.FirstCompletedStartMs
                    ? buffer.LastEndMs - buffer.FirstCompletedStartMs
                    : 0,
                LastMs = count == 0 ? 0 : elapsed[count - 1],
                AvgMs = count == 0 ? 0 : sum / count,
                MinMs = count == 0 ? 0 : min,
                MaxMs = count == 0 ? 0 : max,
                ProcessLastMs = count == 0 ? 0 : processElapsed[count - 1],
                ProcessAvgMs = count == 0 ? 0 : processSum / count,
                ProcessMinMs = count == 0 ? 0 : processMin,
                ProcessMaxMs = count == 0 ? 0 : processMax,
            };
        }
    }
}
