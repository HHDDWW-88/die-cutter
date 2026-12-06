using System;
using System.Threading;

namespace Frame_Core
{
    /// <summary>
    /// 单槽“最新帧优先”显示队列。
    ///
    /// 生产者只保留最新一帧；UI 忙时合并重绘请求，不堆积闭包。
    /// 已绘制的上一帧要等到下一帧绘制成功后才释放，保证 ShowWindowInfo/HWndCtrl
    /// 的借用引用在缩放/鼠标取灰度期间仍然有效。
    ///
    /// 线程约束：
    /// - Post 可从任意线程调用；
    /// - paint/schedule 必须在 UI 线程执行；
    /// - Clear/Dispose 必须在 UI 线程调用（此时不会与 Pump 并发）。
    /// </summary>
    public sealed class LatestWinsSlot<T> : IDisposable where T : class, IDisposable
    {
        private readonly object _sync = new object();
        private readonly Func<Action, bool> _scheduleOnUi;
        private readonly Func<T, bool> _paintOnUi;
        private readonly Action<T> _dispose;
        private readonly Action _clearUi;
        private readonly Action<Exception> _onError;

        private T _pending;
        private T _lastPainted;
        private int _scheduled;
        private long _generation;
        private bool _clearRequested;
        private bool _disposed;

        private long _posted;
        private long _dropped;
        private long _paintErrors;

        public LatestWinsSlot(Func<Action, bool> scheduleOnUi, Func<T, bool> paintOnUi,
                              Action<T> dispose, Action clearUi = null, Action<Exception> onError = null)
        {
            if (scheduleOnUi == null) throw new ArgumentNullException("scheduleOnUi");
            if (paintOnUi == null) throw new ArgumentNullException("paintOnUi");
            if (dispose == null) throw new ArgumentNullException("dispose");

            _scheduleOnUi = scheduleOnUi;
            _paintOnUi = paintOnUi;
            _dispose = dispose;
            _clearUi = clearUi;
            _onError = onError;
        }

        public int RetainedCount
        {
            get { lock (_sync) { return (_pending == null ? 0 : 1) + (_lastPainted == null ? 0 : 1); } }
        }

        public long Posted { get { return Interlocked.Read(ref _posted); } }
        public long Dropped { get { return Interlocked.Read(ref _dropped); } }
        public long PaintErrors { get { return Interlocked.Read(ref _paintErrors); } }

        /// <summary>投递最新一帧。返回 false 表示槽已释放，调用方仍负责释放 item。</summary>
        public bool Post(T item)
        {
            if (item == null) return false;

            T replaced;
            bool needSchedule;
            bool disposed;
            lock (_sync)
            {
                disposed = _disposed;
                replaced = _pending;
                if (!disposed)
                {
                    _pending = item;
                    needSchedule = _scheduled == 0;
                    if (needSchedule) _scheduled = 1;
                }
                else
                {
                    needSchedule = false;
                }
            }

            Interlocked.Increment(ref _posted);

            if (disposed)
            {
                DisposeItem(item);
                return false;
            }

            if (replaced != null)
            {
                Interlocked.Increment(ref _dropped);
                DisposeItem(replaced);
            }

            if (needSchedule) SchedulePump();
            return true;
        }

        /// <summary>
        /// 任意线程调用：请求在 UI 线程释放等待帧与已绘制帧。
        /// 没有可释放内容且没有在途绘制时不产生调度，显示线程可以每 tick 安全调用。
        /// </summary>
        public void RequestClear()
        {
            bool needSchedule;
            lock (_sync)
            {
                if (_disposed) return;
                if (_pending == null && _lastPainted == null && _scheduled == 0) return;

                _generation++;
                _clearRequested = true;
                needSchedule = _scheduled == 0;
                if (needSchedule) _scheduled = 1;
            }

            if (needSchedule) SchedulePump();
        }

        /// <summary>UI 线程调用：释放等待帧与已绘制帧，并让在途绘制结果作废。</summary>
        public void Clear()
        {
            T pending;
            T last;
            lock (_sync)
            {
                _generation++;
                _clearRequested = true;
                pending = _pending;
                _pending = null;
                last = _lastPainted;
                _lastPainted = null;
            }

            // 先断开控件对最后绘制帧的借用引用，再释放 HObject。
            if (_clearUi != null)
            {
                try { _clearUi(); }
                catch (Exception ex) { Report(ex); }
            }

            DisposeItem(pending);
            DisposeItem(last);
        }

        public void Dispose()
        {
            lock (_sync) { _disposed = true; }
            Clear();
        }

        private void SchedulePump()
        {
            bool ok;
            try
            {
                ok = _scheduleOnUi(Pump);
            }
            catch (Exception ex)
            {
                Report(ex);
                ok = false;
            }

            if (ok) return;

            // UI 句柄未就绪/已销毁：槽无法再绘制，释放等待帧，避免内存驻留。
            T item;
            lock (_sync)
            {
                item = _pending;
                _pending = null;
                _scheduled = 0;
            }
            DisposeItem(item);
        }

        private void Pump()
        {
            try
            {
                while (true)
                {
                    T next;
                    bool clear;
                    long generation = 0;

                    lock (_sync)
                    {
                        if (_disposed)
                        {
                            next = _pending;
                            _pending = null;
                            _scheduled = 0;
                            clear = false;
                        }
                        else
                        {
                            clear = _clearRequested;
                            _clearRequested = false;
                            next = _pending;
                            _pending = null;
                            generation = _generation;

                            if (next == null && !clear)
                            {
                                _scheduled = 0;
                                return;
                            }
                        }
                    }

                    if (_disposed)
                    {
                        DisposeItem(next);
                        return;
                    }

                    if (clear)
                    {
                        // 清空请求：在 UI 线程断开控件引用并释放已绘制帧。
                        // 若同批又有新帧到达，继续走下面的绘制，避免多闪一帧空白。
                        T last;
                        lock (_sync)
                        {
                            last = _lastPainted;
                            _lastPainted = null;
                        }

                        if (_clearUi != null)
                        {
                            try { _clearUi(); }
                            catch (Exception ex) { Report(ex); }
                        }
                        DisposeItem(last);
                    }

                    bool painted = false;
                    if (next != null)
                    {
                        try
                        {
                            painted = _paintOnUi(next);
                        }
                        catch (Exception ex)
                        {
                            Report(ex);
                        }
                    }

                    bool stale;
                    lock (_sync)
                    {
                        stale = _disposed || _clearRequested || generation != _generation;
                    }

                    if (painted && !stale)
                    {
                        T old;
                        lock (_sync)
                        {
                            old = _lastPainted;
                            _lastPainted = next;
                        }
                        DisposeItem(old);
                    }
                    else
                    {
                        DisposeItem(next);
                    }
                }
            }
            catch (Exception ex)
            {
                Report(ex);
                lock (_sync) { _scheduled = 0; }
            }
        }

        private void DisposeItem(T item)
        {
            if (item == null) return;
            try { _dispose(item); }
            catch (Exception ex) { Report(ex); }
        }

        private void Report(Exception ex)
        {
            Interlocked.Increment(ref _paintErrors);
            Action<Exception> handler = _onError;
            if (handler == null) return;
            try { handler(ex); } catch { }
        }
    }
}
