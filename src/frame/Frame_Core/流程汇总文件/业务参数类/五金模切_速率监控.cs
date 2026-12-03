using System;
using System.Collections.Generic;

namespace Frame_Core.业务参数类
{
    /// <summary>速率比监控的一条输出：某工位需要弹/清告警。</summary>
    public struct 五金模切速率告警
    {
        public 五金模切帧序号.FrameStation 工位;
        public bool 弹窗;
        public double 触发率;
        public double 处理率;
        public double 比值;
    }

    /// <summary>
    /// 五金三工位的“触发帧率 ÷ 视觉完成帧率”纯逻辑监控。
    /// 不用缓冲占比判据：稳定高速时缓冲可以长期停在高位，只要比率≈1就不该报警。
    /// 尺寸工位三路每片各触发一次，触发数除以 3 折算成产品节拍。
    /// </summary>
    public static class 五金模切帧速率
    {
        public const int 窗口毫秒 = 30000;
        public const int 评估毫秒 = 5000;
        public const int 预热毫秒 = 30000;
        public const double 触发阈值 = 1.05;
        public const double 回落阈值 = 0.95;
        public const int 连续次数 = 2;
        public const int 最小触发样本 = 5;
        public const int 尺寸分母 = 3;

        private const int 桶数 = 31;
        private const int 工位数 = 3;

        private sealed class 工位统计
        {
            public readonly long[] 触发 = new long[桶数];
            public readonly long[] 完成 = new long[桶数];
            public readonly long[] 秒 = new long[桶数];
            public int 高计数;
            public int 低计数;
            public bool 已告警;
        }

        private static readonly object _sync = new object();
        private static readonly 工位统计[] _stats = { new 工位统计(), new 工位统计(), new 工位统计() };
        private static long _活动起点毫秒;
        private static long _上次评估毫秒;
        private static bool _已启动;
        private static bool _抑制;

        /// <summary>开始膜卷/换卷/停机时调用：清窗口、告警状态并重新预热。</summary>
        public static void Reset()
        {
            lock (_sync) ResetCore(MonotonicClock.NowMs());
        }

        public static void NoteTrigger(五金模切帧序号.FrameStation station, long nowMs)
        {
            lock (_sync)
            {
                EnsureStarted(nowMs);
                Add(station, true, nowMs);
            }
        }

        public static void NoteTrigger(五金模切帧序号.FrameStation station)
        {
            NoteTrigger(station, MonotonicClock.NowMs());
        }

        public static void NoteCompleted(五金模切帧序号.FrameStation station, long nowMs)
        {
            lock (_sync)
            {
                EnsureStarted(nowMs);
                Add(station, false, nowMs);
            }
        }

        public static void NoteCompleted(五金模切帧序号.FrameStation station)
        {
            NoteCompleted(station, MonotonicClock.NowMs());
        }

        /// <summary>暂停/心跳断链时抑制速率比告警；恢复时重新预热。</summary>
        public static void SetSuppressed(bool suppressed)
        {
            lock (_sync)
            {
                long now = MonotonicClock.NowMs();
                if (_抑制 == suppressed) return;
                _抑制 = suppressed;
                if (suppressed)
                {
                    for (int i = 0; i < 工位数; i++)
                    {
                        _stats[i].已告警 = false;
                        _stats[i].高计数 = 0;
                        _stats[i].低计数 = 0;
                    }
                }
                else
                {
                    // 恢复后重新预热，避免把暂停期间的空窗算成“处理慢”。
                    ClearWindows();
                    _活动起点毫秒 = now;
                    _上次评估毫秒 = now;
                }
            }
        }

        /// <summary>最近 windowMs 内所有工位的触发总数；供“暂停/断链仍在触发”提示使用。</summary>
        public static int RecentTriggerCount(int windowMs, long nowMs)
        {
            lock (_sync)
            {
                long nowSec = nowMs / 1000;
                long minSec = nowSec - (windowMs + 999) / 1000;
                long sum = 0;
                for (int s = 0; s < 工位数; s++)
                {
                    long[] trig = _stats[s].触发;
                    long[] secs = _stats[s].秒;
                    for (int i = 0; i < 桶数; i++)
                        if (secs[i] >= minSec && secs[i] <= nowSec) sum += trig[i];
                }
                return sum > int.MaxValue ? int.MaxValue : (int)sum;
            }
        }

        public static int RecentTriggerCount(int windowMs)
        {
            return RecentTriggerCount(windowMs, MonotonicClock.NowMs());
        }

        /// <summary>
        /// 按 5 秒节流评估一次；返回需要弹/清告警的工位。暂停/抑制期间返回空。
        /// </summary>
        public static List<五金模切速率告警> Evaluate(long nowMs)
        {
            List<五金模切速率告警> actions = new List<五金模切速率告警>();
            lock (_sync)
            {
                if (!_已启动 || _抑制) return actions;
                if (nowMs - _活动起点毫秒 < 预热毫秒) return actions;
                if (nowMs - _上次评估毫秒 < 评估毫秒) return actions;
                _上次评估毫秒 = nowMs;

                for (int s = 0; s < 工位数; s++)
                {
                    工位统计 stat = _stats[s];
                    long triggers = Sum(stat.触发, stat.秒, nowMs);
                    long completions = Sum(stat.完成, stat.秒, nowMs);
                    if (triggers < 最小触发样本) continue;

                    double divisor = (五金模切帧序号.FrameStation)s == 五金模切帧序号.FrameStation.尺寸
                        ? 尺寸分母 : 1.0;
                    double triggerRate = triggers / divisor / (窗口毫秒 / 1000.0);
                    double processRate = completions / (窗口毫秒 / 1000.0);
                    double ratio = processRate <= 0
                        ? (triggerRate > 0 ? double.MaxValue : 0)
                        : triggerRate / processRate;

                    if (ratio > 触发阈值)
                    {
                        stat.高计数++;
                        stat.低计数 = 0;
                        if (stat.高计数 >= 连续次数 && !stat.已告警)
                        {
                            stat.已告警 = true;
                            actions.Add(new 五金模切速率告警
                            {
                                工位 = (五金模切帧序号.FrameStation)s,
                                弹窗 = true,
                                触发率 = triggerRate,
                                处理率 = processRate,
                                比值 = ratio,
                            });
                        }
                    }
                    else if (ratio < 回落阈值)
                    {
                        stat.低计数++;
                        stat.高计数 = 0;
                        if (stat.低计数 >= 连续次数 && stat.已告警)
                        {
                            stat.已告警 = false;
                            actions.Add(new 五金模切速率告警
                            {
                                工位 = (五金模切帧序号.FrameStation)s,
                                弹窗 = false,
                                触发率 = triggerRate,
                                处理率 = processRate,
                                比值 = ratio,
                            });
                        }
                    }
                    else
                    {
                        stat.高计数 = 0;
                        stat.低计数 = 0;
                    }
                }
            }
            return actions;
        }

        public static List<五金模切速率告警> Evaluate()
        {
            return Evaluate(MonotonicClock.NowMs());
        }

        private static void EnsureStarted(long nowMs)
        {
            if (_已启动) return;
            ResetCore(nowMs);
        }

        private static void ResetCore(long nowMs)
        {
            ClearWindows();
            for (int i = 0; i < 工位数; i++)
            {
                _stats[i].高计数 = 0;
                _stats[i].低计数 = 0;
                _stats[i].已告警 = false;
            }
            _活动起点毫秒 = nowMs;
            _上次评估毫秒 = nowMs;
            _已启动 = true;
            _抑制 = false;
        }

        private static void ClearWindows()
        {
            for (int s = 0; s < 工位数; s++)
            {
                Array.Clear(_stats[s].触发, 0, 桶数);
                Array.Clear(_stats[s].完成, 0, 桶数);
                Array.Clear(_stats[s].秒, 0, 桶数);
            }
        }

        private static void Add(五金模切帧序号.FrameStation station, bool trigger, long nowMs)
        {
            int s = (int)station;
            if (s < 0 || s >= 工位数) return;

            工位统计 stat = _stats[s];
            long sec = nowMs / 1000;
            int bucket = (int)(sec % 桶数);
            if (stat.秒[bucket] != sec)
            {
                stat.秒[bucket] = sec;
                stat.触发[bucket] = 0;
                stat.完成[bucket] = 0;
            }

            if (trigger) stat.触发[bucket]++;
            else stat.完成[bucket]++;
        }

        private static long Sum(long[] values, long[] secs, long nowMs)
        {
            long nowSec = nowMs / 1000;
            long minSec = nowSec - (窗口毫秒 / 1000);
            long sum = 0;
            for (int i = 0; i < 桶数; i++)
                if (secs[i] >= minSec && secs[i] <= nowSec) sum += values[i];
            return sum;
        }
    }
}
