using LogTool;
using System;

namespace Frame_Core.业务参数类
{
    /// <summary>
    /// PLC 心跳健康状态（激光/五金共用）：只认“心跳写成功”的时间，连续 3 秒没有成功即判断链。
    /// 仿真断链与真机断网都表现为心跳写失败/跳过，因此共用同一套判定。
    /// </summary>
    public static class PLC心跳状态
    {
        public const int 心跳周期毫秒 = 1000;
        public const int 断链判定毫秒 = 3000;

        private static long _最近成功毫秒;
        private static int _连续失败;

        /// <summary>心跳写入结果上报：成功清失败计数，失败累计。</summary>
        public static void Report(bool success)
        {
            if (success)
            {
                System.Threading.Interlocked.Exchange(ref _最近成功毫秒, MonotonicClock.NowMs());
                System.Threading.Interlocked.Exchange(ref _连续失败, 0);
            }
            else
            {
                System.Threading.Interlocked.Increment(ref _连续失败);
            }
        }

        /// <summary>是否已判为断链：从未成功过时，连续失败 3 次后生效；成功过则按 3 秒超时。</summary>
        public static bool IsTimedOut
        {
            get
            {
                long last = System.Threading.Interlocked.Read(ref _最近成功毫秒);
                if (last <= 0)
                    return System.Threading.Volatile.Read(ref _连续失败) >= 3;
                return MonotonicClock.NowMs() - last > 断链判定毫秒;
            }
        }

        /// <summary>最近一次心跳写成功时刻（毫秒时间戳）；0 表示尚未成功过。</summary>
        public static long LastSuccessMs
        {
            get { return System.Threading.Interlocked.Read(ref _最近成功毫秒); }
        }

        public static void Reset()
        {
            System.Threading.Interlocked.Exchange(ref _最近成功毫秒, 0);
            System.Threading.Interlocked.Exchange(ref _连续失败, 0);
        }
    }

    /// <summary>
    /// PLC 心跳节拍器：按周期翻转 0/1 并写入，写入结果统一上报 <see cref="PLC心跳状态"/>。
    /// 与运行/停机无关，断线时照常按时上报失败、不补发；两种机型共用，避免各自维护一套节拍。
    /// </summary>
    public sealed class PLC心跳驱动
    {
        private readonly Func<int> _periodMs;
        private readonly Func<bool, bool> _send;
        private readonly Action _onDue;
        private long _nextDueMs;
        private bool _value;

        public PLC心跳驱动(Func<int> periodMs, Func<bool, bool> send, Action onDue = null)
        {
            if (periodMs == null) throw new ArgumentNullException(nameof(periodMs));
            if (send == null) throw new ArgumentNullException(nameof(send));
            _periodMs = periodMs;
            _send = send;
            _onDue = onDue;
        }

        /// <summary>通讯线程周期调用；到期返回 true，调用方据此推进按拍检查（如告警评估）。</summary>
        public bool Tick(long nowMs)
        {
            if (nowMs < _nextDueMs) return false;

            int period = _periodMs();
            if (period <= 0) period = 1000;
            _value = !_value;
            // 单调时钟：NTP 回拨不会让心跳停摆或补发一串；从当前时刻重新排下一拍
            _nextDueMs = nowMs + period;

            try { _onDue?.Invoke(); }
            catch (Exception ex) { Log4netRecord.ErrorLog.Debug("PLC 心跳脉冲触发异常", ex); }

            bool ok = false;
            try { ok = _send(_value); }
            catch (Exception ex) { Log4netRecord.ErrorLog.Debug("PLC 心跳写入异常", ex); }

            PLC心跳状态.Report(ok);
            return true;
        }
    }
}
