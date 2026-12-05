using System;
using System.Diagnostics;
using System.Threading;

namespace Frame_MetalRun
{
    /// <summary>
    /// 三条结果通道的发布器：单线程串行提交，视觉侧完全不等待它。
    /// 正常运行：失败累计到上限只暂停该通道，队首保留，由告警窗重试。
    /// 排空模式：结束膜卷时不再暂停/告警；PLC 不可用就快速丢弃，保证队列能归零。
    ///
    /// 该类型放在独立模块里，日志与告警通过委托注入，因此可以脱离主界面测试。
    /// </summary>
    public sealed class PlcResultPublisher : IDisposable
    {
        public const int MaxAttempts = 3;

        private const int RetryIntervalMs = 300;
        private const int StopJoinMs = 5000;

        private readonly PlcResultChannel[] _channels;
        private readonly Func<PlcResultChannel, PlcResultItem, bool> _write;
        private readonly Action<string, string, string> _raiseAlert;
        private readonly Action<string> _log;
        private readonly long[] _retryAfter;

        // 重试时刻必须用单调时钟：Environment.TickCount 49.7 天回绕会让 now < retryAfter 判断失效。
        // 抽成 Func 便于 harness 注入假时钟，Frame_MetalRun 仍不依赖 Frame_Core。
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Func<long> _nowMs;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly ManualResetEvent _exit = new ManualResetEvent(false);
        private readonly object _startStopSync = new object();

        private Thread _thread;
        private int _cursor;
        private volatile bool _drainMode;
        private volatile bool _plcUnavailable;

        public PlcResultPublisher(
            PlcResultChannel[] channels,
            Func<PlcResultChannel, PlcResultItem, bool> write,
            Action<string, string, string> raiseAlert = null,
            Action<string> log = null,
            Func<long> nowMs = null)
        {
            if (channels == null) throw new ArgumentNullException("channels");
            if (write == null) throw new ArgumentNullException("write");

            _channels = channels;
            _write = write;
            _raiseAlert = raiseAlert;
            _log = log;
            _retryAfter = new long[_channels.Length];
            _nowMs = nowMs ?? delegate { return _clock.ElapsedMilliseconds; };
        }

        /// <summary>发布线程是否仍存活。停止超时后用于阻止下一次启动再开第二条线程。</summary>
        public bool IsAlive
        {
            get
            {
                lock (_startStopSync)
                {
                    return _thread != null && _thread.IsAlive;
                }
            }
        }

        public bool Start()
        {
            lock (_startStopSync)
            {
                if (_thread != null) return _thread.IsAlive;

                _exit.Reset();
                _thread = new Thread(Loop) { IsBackground = true, Name = "五金PLC结果发布" };
                _thread.Start();
                return true;
            }
        }

        /// <summary>停止并等待线程退出。返回 false 表示线程仍在跑，调用方不能清场后继续使用 PLC。</summary>
        public bool Stop()
        {
            Thread thread;
            lock (_startStopSync)
            {
                thread = _thread;
                if (thread == null) return true;

                _exit.Set();
                _wake.Set();
            }

            bool joined = thread.Join(StopJoinMs);
            if (!joined)
            {
                Log("[五金PLC发布] 线程 " + StopJoinMs + "ms 内未退出，禁止重新启动发布器");
                return false;
            }

            lock (_startStopSync)
            {
                if (ReferenceEquals(_thread, thread)) _thread = null;
            }

            try { _wake.Close(); } catch { }
            try { _exit.Close(); } catch { }
            return true;
        }

        /// <summary>
        /// 进入结束排空模式：先解除正常运行时留下的通道暂停，
        /// 之后写失败不再保留队首/弹窗，直接丢弃并快速排空。
        /// </summary>
        public void EnterDrainMode()
        {
            _drainMode = true;
            _plcUnavailable = false;

            for (int i = 0; i < _channels.Length; i++)
            {
                _retryAfter[i] = 0;
                _channels[i].Resume();
            }
        }

        public void Notify()
        {
            try { _wake.Set(); } catch (ObjectDisposedException) { }
        }

        private void Loop()
        {
            while (!_exit.WaitOne(0))
            {
                try { Pump(); }
                catch (Exception ex) { Log("五金结果发布异常：" + ex); }

                _wake.WaitOne(20);
            }
        }

        private void Pump()
        {
            long now = _nowMs();

            for (int i = 0; i < _channels.Length; i++)
            {
                int index = (_cursor + i) % _channels.Length;
                PlcResultChannel channel = _channels[index];

                if (channel.IsPaused)
                {
                    if (!_drainMode) continue;
                    channel.Resume();
                }
                if (now < _retryAfter[index]) continue;

                PlcResultItem item;
                if (!channel.TryPeek(out item)) continue;

                // PLC 已判定不可用：不再逐条等写超时，直接把队列丢掉，保证结束能收敛。
                if (_drainMode && _plcUnavailable)
                {
                    channel.Complete(item);
                    continue;
                }

                if (_write(channel, item))
                {
                    channel.Complete(item);
                    _retryAfter[index] = 0;
                    continue;
                }

                if (_drainMode)
                {
                    _plcUnavailable = true;
                    _retryAfter[index] = 0;
                    int remaining = channel.Count;
                    channel.Complete(item);
                    Log(string.Format(
                        "[五金PLC发布] 结束排空中 {0} 写入失败，丢弃剩余 {1} 条结果（帧 {2}）",
                        channel.Name, remaining, item.FrameId));
                    continue;
                }

                int attempts = channel.RecordFailure();
                if (attempts >= MaxAttempts)
                {
                    channel.Pause();
                    _retryAfter[index] = 0;
                    RaiseAlert(
                        "PLC发布暂停_" + channel.Name,
                        "PLC 结果发送失败",
                        string.Format("{0} 帧 {1} 连续 {2} 次失败，已暂停本通道。队列积压 {3} 条。确认通讯恢复后点【重试】。",
                            channel.Name, item.FrameId, attempts, channel.Count));
                }
                else
                {
                    _retryAfter[index] = now + RetryIntervalMs;
                }
            }

            _cursor++;
        }

        public void Dispose()
        {
            Stop();
        }

        private void RaiseAlert(string key, string title, string message)
        {
            Action<string, string, string> handler = _raiseAlert;
            if (handler == null) return;
            try { handler(key, title, message); } catch { }
        }

        private void Log(string message)
        {
            Action<string> handler = _log;
            if (handler == null) return;
            try { handler(message); } catch { }
        }
    }
}
