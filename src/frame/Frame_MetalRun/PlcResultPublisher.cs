using System;
using System.Threading;

namespace Frame_MetalRun
{
    /// <summary>
    /// 三条结果通道的发布器：单线程串行提交，视觉侧完全不等待它。
    /// 每条结果只发一次：成功即出队；失败或已过端到端截止时间就丢弃并继续，
    /// 不再重试、不再暂停通道。排空模式：结束膜卷时 PLC 不可用就快速丢弃，保证队列能归零。
    ///
    /// 该类型放在独立模块里，日志通过委托注入，因此可以脱离主界面测试。
    /// </summary>
    public sealed class PlcResultPublisher : IDisposable
    {
        private const int StopJoinMs = 5000;

        private readonly PlcResultChannel[] _channels;
        private readonly Func<PlcResultChannel, PlcResultItem, PlcWriteOutcome> _write;
        private readonly Action<string> _log;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly ManualResetEvent _exit = new ManualResetEvent(false);
        private readonly object _startStopSync = new object();

        private Thread _thread;
        private int _cursor;
        private volatile bool _drainMode;
        private volatile bool _plcUnavailable;

        public PlcResultPublisher(
            PlcResultChannel[] channels,
            Func<PlcResultChannel, PlcResultItem, PlcWriteOutcome> write,
            Action<string> log = null)
        {
            if (channels == null) throw new ArgumentNullException("channels");
            if (write == null) throw new ArgumentNullException("write");

            _channels = channels;
            _write = write;
            _log = log;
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
        /// 进入结束排空模式：解除通道暂停标记，之后写失败不再保留队首，直接丢弃并快速排空。
        /// </summary>
        public void EnterDrainMode()
        {
            _drainMode = true;
            _plcUnavailable = false;

            for (int i = 0; i < _channels.Length; i++)
            {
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
            for (int i = 0; i < _channels.Length; i++)
            {
                int index = (_cursor + i) % _channels.Length;
                PlcResultChannel channel = _channels[index];

                PlcResultItem item;
                if (!channel.TryPeek(out item)) continue;

                // PLC 已判定不可用：不再逐条等写超时，直接把队列丢掉，保证结束能收敛。
                if (_drainMode && _plcUnavailable)
                {
                    channel.Complete(item);
                    continue;
                }

                item.Attempts = 1;
                PlcWriteOutcome outcome = _write(channel, item);

                if (outcome == PlcWriteOutcome.Sent)
                {
                    channel.Complete(item);
                    continue;
                }

                // 失败或已过截止时间：结果已无发送价值，丢弃并继续下一条。
                int remaining = channel.Count;
                channel.Complete(item);

                if (_drainMode && outcome == PlcWriteOutcome.Failed)
                {
                    _plcUnavailable = true;
                    Log(string.Format(
                        "[五金PLC发布] 结束排空中 {0} 写入失败，丢弃剩余 {1} 条结果（帧 {2}）",
                        channel.Name, remaining, item.FrameId));
                }
            }

            _cursor++;
        }

        public void Dispose()
        {
            Stop();
        }

        private void Log(string message)
        {
            Action<string> handler = _log;
            if (handler == null) return;
            try { handler(message); } catch { }
        }
    }
}
