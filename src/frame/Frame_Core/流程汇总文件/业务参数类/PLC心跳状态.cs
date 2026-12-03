using System;

namespace Frame_Core.业务参数类
{
    /// <summary>
    /// 五金 PLC 心跳健康状态：只认“心跳写成功”的时间，连续 3 个 1 秒周期没有成功即判断链。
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
}
