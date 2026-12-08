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

        /// <summary>纯视觉流程耗时：线扫=裁图+EA 工作，尺寸=Halcon 流程；0 表示该帧没有视觉样本。</summary>
        public double[] VisionElapsedMs;
        public double VisionLastMs;
        public double VisionAvgMs;
        public double VisionMinMs;
        public double VisionMaxMs;

        /// <summary>实际吞吐（片/秒）：最近 ThroughputWindowMs 的滚动窗口完成率。</summary>
        public double ThroughputPerSecond;
        public double LastMs;
        public double AvgMs;
        public double MinMs;
        public double MaxMs;
    }

    /// <summary>一帧的分段耗时：Register → 视觉 → 结算。结果发布侧再补入队、发布等待与 PLC 写。</summary>
    public struct FrameTimingResult
    {
        /// <summary>是否取到起点；false 时其余字段无意义。</summary>
        public bool Measured;

        /// <summary>Register 起点（单调毫秒）。</summary>
        public long StartMs;

        /// <summary>结论认领时刻（单调毫秒）。</summary>
        public long VerdictMs;

        /// <summary>Register → 视觉线程取图（图像队列等待）。</summary>
        public long QueueWaitMs;

        /// <summary>纯视觉耗时（裁图 + EA / Halcon）。</summary>
        public long VisionMs;

        /// <summary>视觉结束 → 结论认领（判定/结算）。</summary>
        public long SettleMs;
    }

    /// <summary>
    /// 五金三工位的耗时：端到端 = 帧号分配（入队）→ 结论认领；处理 = 视觉线程取图 → 结论认领。
    ///
    /// 处理耗时不含 alreadyDealGrabImage 的排队等待，端到端减处理就是排队时间。
    /// 两者都不包含结果入队与 PLC 发送；结果发布只用 TryGetStartMs 取 Register 起点判端到端。
    /// 真机与仿真都在 StartRun 时启用。
    ///
    /// 键必须带工位：上下线独立计数后同号是常态，只按帧号会把两路混成一个样本。
    /// </summary>
    public static class 五金模切帧计时
    {
        /// <summary>每个工位保留的样本数，与主界面曲线图的 100 点窗口一致。</summary>
        public const int WindowCapacity = 100;

        /// <summary>实际吞吐的滚动窗口（毫秒）。暂停/停触发的空洞在窗口滑过后自然排除，不会永久压低数值。</summary>
        public const int ThroughputWindowMs = 10000;

        /// <summary>完成时刻环形缓冲容量：按仿真产能上限 1000 片/分（约 16.7 片/秒）覆盖一个窗口。</summary>
        private const int ThroughputRingCapacity = 256;

        private sealed class StationBuffer
        {
            /// <summary>本代际已 Begin 过的帧号：尺寸三路重复 Register、迟到路都靠它去重。</summary>
            public readonly FrameWindow<int, bool> Begun = new FrameWindow<int, bool>();

            /// <summary>已开始、尚未认领结论的帧。</summary>
            public readonly FrameWindow<int, long> Open = new FrameWindow<int, long>();

            /// <summary>视觉线程已取图、尚未认领结论的帧；尺寸三路同号只记第一路。</summary>
            public readonly FrameWindow<int, long> OpenProcess = new FrameWindow<int, long>();

            /// <summary>纯视觉阶段起点：线扫=裁图开始，尺寸=Halcon 流程开始。</summary>
            public readonly FrameWindow<int, long> VisionOpen = new FrameWindow<int, long>();

            /// <summary>该帧纯视觉耗时累加：线扫=裁图+EA，尺寸=Halcon 流程。</summary>
            public readonly FrameWindow<int, long> VisionTotal = new FrameWindow<int, long>();

            /// <summary>EA 流程起点：线扫 EA 线程取到图后开始，到进入 Server 判定前结束。</summary>
            public readonly FrameWindow<int, long> EaOpen = new FrameWindow<int, long>();

            /// <summary>窗口淘汰计数：持续增长说明迟到窗口不够或存在漏 End 的帧。</summary>
            public int EvictedOpenCount;

            public StationBuffer()
            {
                Open.OnEvicted = delegate(int key, long value) { EvictedOpenCount++; };
                OpenProcess.OnEvicted = delegate(int key, long value) { EvictedOpenCount++; };
            }

            public readonly int[] FrameIds = new int[WindowCapacity];
            public readonly double[] ElapsedMs = new double[WindowCapacity];
            public readonly double[] ProcessElapsedMs = new double[WindowCapacity];
            public readonly double[] VisionElapsedMs = new double[WindowCapacity];
            public readonly FrameSettlementState[] Verdicts = new FrameSettlementState[WindowCapacity];
            public int Head;
            public int RingCount;
            public int TotalCount;
            public long Version;
            /// <summary>首个完成帧的起点时刻；0 表示尚未有完成帧。吞吐窗口据此确定启动阶段的统计时长。</summary>
            public long FirstCompletedStartMs;
            /// <summary>完成帧的完成时刻（环形，容量覆盖一个吞吐窗口）。</summary>
            public readonly long[] CompletedAtMs = new long[ThroughputRingCapacity];
            public int CompletionHead;
            public int CompletionCount;

            /// <summary>登记一帧的完成时刻；与 Push 同一次 End 调用，天然成对。</summary>
            public void PushCompletion(long endMs)
            {
                CompletedAtMs[CompletionHead] = endMs;
                CompletionHead = (CompletionHead + 1) % ThroughputRingCapacity;
                if (CompletionCount < ThroughputRingCapacity) CompletionCount++;
            }

            public void Push(int frameId, double elapsedMs, double processElapsedMs,
                double visionElapsedMs, FrameSettlementState verdict)
            {
                FrameIds[Head] = frameId;
                ElapsedMs[Head] = elapsedMs;
                ProcessElapsedMs[Head] = processElapsedMs;
                VisionElapsedMs[Head] = visionElapsedMs;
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
                VisionOpen.Clear();
                VisionTotal.Clear();
                EaOpen.Clear();
                Array.Clear(FrameIds, 0, FrameIds.Length);
                Array.Clear(ElapsedMs, 0, ElapsedMs.Length);
                Array.Clear(ProcessElapsedMs, 0, ProcessElapsedMs.Length);
                Array.Clear(VisionElapsedMs, 0, VisionElapsedMs.Length);
                Array.Clear(Verdicts, 0, Verdicts.Length);
                Array.Clear(CompletedAtMs, 0, CompletedAtMs.Length);
                Head = 0;
                RingCount = 0;
                TotalCount = 0;
                FirstCompletedStartMs = 0;
                CompletionHead = 0;
                CompletionCount = 0;
                EvictedOpenCount = 0;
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

        /// <summary>五金真机与仿真都在 StartRun 时置 true。开关切换时清空旧数据。</summary>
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
                if (!buffer.Begun.TryAdd(frameId, true)) return;

                buffer.Open.TryAdd(frameId, MonotonicClock.NowMs());
            }
        }

        /// <summary>
        /// 取一帧的起点时刻（Register 时记录），供 PLC 结果发布按端到端预算判定。
        /// 与 End 共用 Open 窗口；必须在 End 之前调用，End 之后返回 false。
        /// </summary>
        public static bool TryGetStartMs(int frameId, 五金模切帧序号.FrameStation station, out long startMs)
        {
            startMs = 0;
            if (!_enabled || frameId <= 0 || _suspended) return false;

            lock (_sync)
            {
                if (!_enabled) return false;
                return BufferOf(station).Open.TryGetValue(frameId, out startMs);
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
                buffer.OpenProcess.TryAdd(frameId, MonotonicClock.NowMs());
            }
        }

        /// <summary>纯视觉阶段起点：线扫=裁图流程开始，尺寸=Halcon 流程开始。</summary>
        public static void VisionBegin(int frameId, 五金模切帧序号.FrameStation station)
        {
            if (!_enabled || frameId <= 0) return;

            lock (_sync)
            {
                if (!_enabled || _suspended) return;
                StationBuffer buffer = BufferOf(station);
                if (!buffer.Open.ContainsKey(frameId)) return;
                buffer.VisionOpen.TryAdd(frameId, MonotonicClock.NowMs());
            }
        }

        /// <summary>纯视觉阶段结束：结束本次起点并累加耗时（线扫裁图、尺寸 Halcon 各一次）。</summary>
        public static void VisionEnd(int frameId, 五金模切帧序号.FrameStation station)
        {
            if (!_enabled || frameId <= 0) return;

            lock (_sync)
            {
                if (!_enabled || _suspended) return;
                StationBuffer buffer = BufferOf(station);
                long startMs;
                if (!buffer.VisionOpen.TryGetValue(frameId, out startMs)) return;
                buffer.VisionOpen.Remove(frameId);
                AddVision(buffer, frameId, Math.Max(0, MonotonicClock.NowMs() - startMs));
            }
        }

        /// <summary>EA 视觉阶段开始：EA 线程取到图后调用。</summary>
        public static void EaBegin(int frameId, 五金模切帧序号.FrameStation station)
        {
            if (!_enabled || frameId <= 0) return;

            lock (_sync)
            {
                if (!_enabled || _suspended) return;
                StationBuffer buffer = BufferOf(station);
                if (!buffer.Open.ContainsKey(frameId)) return;
                buffer.EaOpen.TryAdd(frameId, MonotonicClock.NowMs());
            }
        }

        /// <summary>EA 视觉阶段结束：进入 Server 判定前调用，累加 EA 工作耗时。</summary>
        public static void EaEnd(int frameId, 五金模切帧序号.FrameStation station)
        {
            if (!_enabled || frameId <= 0) return;

            lock (_sync)
            {
                if (!_enabled || _suspended) return;
                StationBuffer buffer = BufferOf(station);
                long startMs;
                if (!buffer.EaOpen.TryGetValue(frameId, out startMs)) return;
                buffer.EaOpen.Remove(frameId);
                AddVision(buffer, frameId, Math.Max(0, MonotonicClock.NowMs() - startMs));
            }
        }

        private static void AddVision(StationBuffer buffer, int frameId, long elapsedMs)
        {
            long total;
            if (buffer.VisionTotal.TryGetValue(frameId, out total))
            {
                buffer.VisionTotal.Remove(frameId);
                buffer.VisionTotal.TryAdd(frameId, total + elapsedMs);
            }
            else
            {
                buffer.VisionTotal.TryAdd(frameId, elapsedMs);
            }
        }

        /// <summary>
        /// 结论认领成功后调用。verdict 用于折线图逐点着色（OK/NG/待检）；
        /// 取不到起点（未 Begin、跨暂停、旧代际）直接忽略；同帧重复 End 不会产生第二条样本。
        /// 返回本帧的分段耗时，供结果发布日志定位瓶颈。
        /// </summary>
        public static FrameTimingResult End(int frameId, 五金模切帧序号.FrameStation station, FrameSettlementState verdict)
        {
            if (!_enabled || frameId <= 0 || _suspended) return default(FrameTimingResult);

            lock (_sync)
            {
                if (!_enabled) return default(FrameTimingResult);

                StationBuffer buffer = BufferOf(station);

                long startMs;
                if (!buffer.Open.TryGetValue(frameId, out startMs)) return default(FrameTimingResult);
                buffer.Open.Remove(frameId);

                long endMs = MonotonicClock.NowMs();
                long elapsed = endMs - startMs;
                if (elapsed < 0) elapsed = 0;

                long processStartMs;
                double processElapsed = elapsed;
                bool hasProcessStart = buffer.OpenProcess.TryGetValue(frameId, out processStartMs);
                if (hasProcessStart)
                {
                    long value = endMs - processStartMs;
                    if (value < 0) value = 0;
                    processElapsed = value;
                    buffer.OpenProcess.Remove(frameId);
                }

                // 纯视觉耗时：正常路径由裁图/EA/尺寸各段累加；异常路径用起点兜底。
                long visionElapsed = 0;
                long visionTotal;
                if (buffer.VisionTotal.TryGetValue(frameId, out visionTotal))
                {
                    buffer.VisionTotal.Remove(frameId);
                    visionElapsed += Math.Max(0, visionTotal);
                }
                long visionStart;
                if (buffer.VisionOpen.TryGetValue(frameId, out visionStart))
                {
                    buffer.VisionOpen.Remove(frameId);
                    visionElapsed += Math.Max(0, endMs - visionStart);
                }
                long eaStart;
                if (buffer.EaOpen.TryGetValue(frameId, out eaStart))
                {
                    buffer.EaOpen.Remove(frameId);
                    visionElapsed += Math.Max(0, endMs - eaStart);
                }

                // 吞吐窗口的起点基准：首个完成帧的起点。
                if (buffer.FirstCompletedStartMs == 0) buffer.FirstCompletedStartMs = startMs;
                buffer.PushCompletion(endMs);
                buffer.Push(frameId, elapsed, processElapsed, visionElapsed, verdict);

                long processMs = (long)processElapsed;
                return new FrameTimingResult
                {
                    Measured = true,
                    StartMs = startMs,
                    VerdictMs = endMs,
                    QueueWaitMs = Math.Max(0, elapsed - processMs),
                    VisionMs = visionElapsed,
                    SettleMs = Math.Max(0, processMs - visionElapsed),
                };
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
                    buffer.VisionOpen.Clear();
                    buffer.VisionTotal.Clear();
                    buffer.EaOpen.Clear();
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
            double[] visionElapsed = new double[count];
            FrameSettlementState[] verdicts = new FrameSettlementState[count];

            int start = (buffer.Head - count + WindowCapacity) % WindowCapacity;
            double sum = 0;
            double min = double.MaxValue;
            double max = 0;
            double processSum = 0;
            double processMin = double.MaxValue;
            double processMax = 0;
            double visionSum = 0;
            double visionMin = double.MaxValue;
            double visionMax = 0;
            double visionLast = 0;
            int visionCount = 0;
            for (int i = 0; i < count; i++)
            {
                int index = (start + i) % WindowCapacity;
                frameIds[i] = buffer.FrameIds[index];
                elapsed[i] = buffer.ElapsedMs[index];
                processElapsed[i] = buffer.ProcessElapsedMs[index];
                visionElapsed[i] = buffer.VisionElapsedMs[index];
                verdicts[i] = buffer.Verdicts[index];
                sum += elapsed[i];
                if (elapsed[i] < min) min = elapsed[i];
                if (elapsed[i] > max) max = elapsed[i];
                processSum += processElapsed[i];
                if (processElapsed[i] < processMin) processMin = processElapsed[i];
                if (processElapsed[i] > processMax) processMax = processElapsed[i];
                if (visionElapsed[i] > 0)
                {
                    visionSum += visionElapsed[i];
                    visionCount++;
                    if (visionElapsed[i] < visionMin) visionMin = visionElapsed[i];
                    if (visionElapsed[i] > visionMax) visionMax = visionElapsed[i];
                    visionLast = visionElapsed[i];
                }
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
                ThroughputPerSecond = WindowThroughput(buffer, MonotonicClock.NowMs()),
                LastMs = count == 0 ? 0 : elapsed[count - 1],
                AvgMs = count == 0 ? 0 : sum / count,
                MinMs = count == 0 ? 0 : min,
                MaxMs = count == 0 ? 0 : max,
                ProcessLastMs = count == 0 ? 0 : processElapsed[count - 1],
                ProcessAvgMs = count == 0 ? 0 : processSum / count,
                ProcessMinMs = count == 0 ? 0 : processMin,
                ProcessMaxMs = count == 0 ? 0 : processMax,
                VisionElapsedMs = visionElapsed,
                VisionLastMs = visionLast,
                VisionAvgMs = visionCount == 0 ? 0 : visionSum / visionCount,
                VisionMinMs = visionCount == 0 ? 0 : visionMin,
                VisionMaxMs = visionCount == 0 ? 0 : visionMax,
            };
        }

        /// <summary>
        /// 最近 ThroughputWindowMs 内的完成帧率（片/秒）。
        ///
        /// 窗口起点取 max(now - 窗口, 首个完成帧起点)：启动阶段按已统计时长折算，避免开局偏低；
        /// 稳态时就是窗口内完成帧数 / 窗口时长。暂停、停触发、故障造成的空洞没有完成帧，
        /// 窗口滑过后自然排除，恢复后最多一个窗口即回到真实节拍——不能用"首帧到末帧"的累计跨度，
        /// 否则一次暂停会永久压低数值。
        /// </summary>
        private static double WindowThroughput(StationBuffer buffer, long nowMs)
        {
            if (buffer.CompletionCount == 0 || buffer.FirstCompletedStartMs == 0) return 0;

            long windowStart = nowMs - ThroughputWindowMs;
            if (windowStart < buffer.FirstCompletedStartMs) windowStart = buffer.FirstCompletedStartMs;

            long spanMs = nowMs - windowStart;
            if (spanMs <= 0) return 0;

            // 完成时刻按时间递增，从最新往回数；遇到窗口外的更早样本即可停止。
            int count = 0;
            for (int i = 0; i < buffer.CompletionCount; i++)
            {
                int index = (buffer.CompletionHead - 1 - i + ThroughputRingCapacity) % ThroughputRingCapacity;
                if (buffer.CompletedAtMs[index] < windowStart) break;
                count++;
            }

            return count * 1000.0 / spanMs;
        }
    }
}
