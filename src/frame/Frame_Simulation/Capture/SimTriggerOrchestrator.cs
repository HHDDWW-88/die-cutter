using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace Frame_Simulation.Capture
{
    /// <summary>
    /// 仿真触发编排：一个产品节拍产生 t0，各工位在 t0 + 偏移 时刻各取一张。
    ///
    /// 为什么不能让每台相机各自按固定间隔取图：那样三台尺寸相机永远同时出图、
    /// 上下线也永远同时出图，"帧号错位""等不齐"这类问题在仿真里根本复现不出来。
    /// 真实产线上物料是顺序经过各工位的，仿真必须保留这个时间差。
    ///
    /// 偏移在每一拍上用独立 Timer 兑现，而不是单线程 sleep 依次发放：
    /// 2500ms 的偏移可能跨过下一个 2000ms 的 t0，串行发放会越拖越晚。
    /// </summary>
    public sealed class SimTriggerOrchestrator : IDisposable
    {
        /// <summary>槽在"产品流"里的角色。</summary>
        public enum SlotRole
        {
            /// <summary>不参与产品流（激光只有一台相机）。</summary>
            None = 0,
            /// <summary>上线扫：每放行一次就发出一个产品令牌。</summary>
            ProduceProduct = 1,
            /// <summary>尺寸工位：每开一次组窗口就领走一个产品令牌。</summary>
            ConsumeProduct = 2
        }

        private sealed class Slot
        {
            public int OffsetMs;
            public SlotRole Role;
            /// <summary>是否已经起跑（已有在途定时）。没起跑的槽由 tick 补排，起跑后由 OnDue 自续。</summary>
            public bool Armed;
            public AutoResetEvent Signal = new AutoResetEvent(false);
            public Timer Due;
        }

        // 产品令牌：上线放行时入队，尺寸开窗时出队。
        //
        // 为什么用队列而不是算"落后几片"：落后量 = 输送延时 / 节拍，是延时的投影。
        // 延时一改、产能一改，片数就该跟着变；写死 2 片只在当前配方下成立。
        // 队列深度由放行节奏自动长成，代码里不出现任何片数常量。
        private readonly Queue<int> _products = new Queue<int>();
        private int _productSeq;

        // 输送中的产品：(帧号, 到达尺寸工位的时刻)。
        //
        // 尺寸工位不能用"固定节拍 + 相位偏移"来模拟：所有工位同节拍运行，
        // 相位差被折叠在一个节拍内，队列深度恒为 0~1，加大延时也不会更落后
        // （实测 5000 与 10000 的 take/enqueue 差值都是 1）。
        // 物理上是"产线输送中同时存在若干片"，所以按产品逐片定时送达。
        private struct Delivery
        {
            public int FrameId;
            public long DueAtMs;
        }

        private readonly Queue<Delivery> _pending = new Queue<Delivery>();
        private Timer _deliveryTimer;
        private int _sizeDelayMs;
        private int _consumerSlots;

        private readonly List<Slot> _slots = new List<Slot>();
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private readonly object _sync = new object();

        /// <summary>在途产品/令牌上限。上限是护栏，不是背压：尺寸停摆时丢新令牌并告警，避免无界增长。</summary>
        public const int ProductQueueCapacity = 10000;
        private int _droppedProducts;
        private long _lastDropLogAtMs;
        private volatile bool _disposed;

        /// <summary>异常出口。由 SimulationRuntime 注入记录器；不注入时只静默兜底，仍不终止线程。</summary>
        public Action<string> OnFault { get; set; }

        public int DroppedProducts
        {
            get { return System.Threading.Volatile.Read(ref _droppedProducts); }
        }

        private Thread _tickThread;
        private int _intervalMs = 2000;

        // 仿真暂停：冻结槽定时器与在途送达，恢复时顺延到期时刻，不清产品令牌。
        private volatile bool _paused;
        private long _pauseStartedAtMs;

        // 单步期间抑制自动送达：下线仍会发 DownFrameAssigned，但不能再往 _pending 塞产品。
        public volatile bool ManualStep;

        // 唤醒 tick 线程立即重排（Resume 时用），避免最多一个节拍的恢复延迟。
        private readonly AutoResetEvent _tickWake = new AutoResetEvent(false);

        // 共同纪元：所有槽的到期时刻都落在同一条网格 epoch + k*interval + offset 上。
        // 没有纪元时，槽的参考点是"TickLoop 发现它的那一刻"，跨 tick 边界注册的两路
        // 会天然差整数拍——偏移配对了，实际时序还是错的，而且只在启动时序变化时复现。
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _epochMs;

        /// <summary>注册一个工位，返回它的下标。offset 是相对 t0 的毫秒偏移。</summary>
        public int Register(int offsetMs, SlotRole role = SlotRole.None)
        {
            lock (_sync)
            {
                Slot slot = new Slot { OffsetMs = Math.Max(0, offsetMs), Role = role };
                slot.Due = new Timer(OnDue, slot, Timeout.Infinite, Timeout.Infinite);
                _slots.Add(slot);

                // 尺寸工位的触发不排周期定时器，改由产品逐片送达驱动；
                // 这里只记下它的延时（= 上线到尺寸的输送时间）与路数。
                if (role == SlotRole.ConsumeProduct)
                {
                    _sizeDelayMs = Math.Max(_sizeDelayMs, slot.OffsetMs);
                    _consumerSlots++;
                }

                return _slots.Count - 1;
            }
        }

        /// <summary>
        /// 尺寸工位取一个产品令牌。返回 0 表示队列空（尺寸比上线先到）。
        /// 只在"开新组窗口"时调用：三路共用同一个号，令牌也只能出队一次。
        /// </summary>
        public int TakeSizeFrameId()
        {
            lock (_sync)
            {
                return _products.Count == 0 ? 0 : _products.Dequeue();
            }
        }

        /// <summary>在途产品数（= 输送延时 / 节拍）。仅用于界面与提示，不参与判定。</summary>
        public int ProductsInFlight
        {
            get { lock (_sync) { return _products.Count; } }
        }

        /// <summary>停机/换卷后清空在途产品，与帧号重置同一时刻。</summary>
        public void ClearProducts()
        {
            lock (_sync)
            {
                _products.Clear();
                _productSeq = 0;
                _pending.Clear();
                if (_deliveryTimer != null)
                {
                    try { _deliveryTimer.Change(Timeout.Infinite, Timeout.Infinite); }
                    catch (ObjectDisposedException) { }
                }
            }
        }

        /// <summary>在途产品数（在产品令牌队列 + 尚未送达的 _pending）。结束快照用。</summary>
        public int PendingDeliveryCount
        {
            get { lock (_sync) { return _products.Count + _pending.Count; } }
        }

        /// <summary>暂停仿真触发：冻结周期槽与在途送达。不清任何队列。</summary>
        public void Suspend()
        {
            lock (_sync)
            {
                if (_paused) return;
                _paused = true;
                _pauseStartedAtMs = _clock.ElapsedMilliseconds;

                foreach (Slot slot in _slots)
                {
                    try { slot.Due.Change(Timeout.Infinite, Timeout.Infinite); }
                    catch (ObjectDisposedException) { }
                    slot.Armed = false;
                }

                if (_deliveryTimer != null)
                {
                    try { _deliveryTimer.Change(Timeout.Infinite, Timeout.Infinite); }
                    catch (ObjectDisposedException) { }
                }
            }
        }

        /// <summary>恢复仿真触发：顺延在途到期时刻、重置纪元网格、唤醒 tick 重排。</summary>
        public void Resume()
        {
            lock (_sync)
            {
                if (!_paused) return;
                _paused = false;

                long pausedMs = _clock.ElapsedMilliseconds - _pauseStartedAtMs;
                if (pausedMs > 0 && _pending.Count > 0)
                {
                    // 在途产品被“暂停输送”：整体顺延，恢复后不会瞬间爆发
                    Delivery[] items = _pending.ToArray();
                    _pending.Clear();
                    foreach (Delivery item in items)
                    {
                        Delivery shifted = item;
                        shifted.DueAtMs += pausedMs;
                        _pending.Enqueue(shifted);
                    }
                }

                _epochMs = _clock.ElapsedMilliseconds;
                foreach (Slot slot in _slots) slot.Armed = false;
            }

            _tickWake.Set();
            ArmDelivery();
        }

        /// <summary>
        /// 下线接受一帧后调用：登记"这片产品还在输送中"，到期再送到尺寸工位。
        /// 送达时刻 = 现在 + 尺寸延时，所以延时越大，尺寸拿到这一帧就越晚。
        /// </summary>
        public void EnqueueDownProduct(int frameId)
        {
            if (ManualStep) return;   // 单步自己注入尺寸帧号，不能再排一份自动送达

            lock (_sync)
            {
                if (_disposed) return;

                // 上限只防定时器停摆/异常时的无界增长；正常深度 ≈ 尺寸延时 / 节拍
                if (_pending.Count >= ProductQueueCapacity)
                {
                    DropProduct("下线令牌积压已达上限，丢弃新令牌");
                    return;
                }

                // 送达时刻从"下线接受"起算，不引用上线触发队列。
                // 上下线独立后下线每帧都被接受，令牌与下线号一一对应；
                // 尺寸拿到的是更早下线的那一片，输送延时由 DueAt 表达。
                _pending.Enqueue(new Delivery
                {
                    FrameId = frameId,
                    DueAtMs = _clock.ElapsedMilliseconds + _sizeDelayMs
                });
            }

            ArmDelivery();
        }

        /// <summary>
        /// 把定时器对准"最早那一片的送达时刻"。用一次性 Timer，不用轮询也不 sleep：
        /// 到期即唤醒，精度是毫秒级的系统定时器，不受节拍限制。
        /// </summary>
        private void ArmDelivery()
        {
            lock (_sync)
            {
                if (_disposed || _paused) return;
                if (_pending.Count == 0 || _stop.WaitOne(0)) return;

                long due = _pending.Peek().DueAtMs;
                long wait = due - _clock.ElapsedMilliseconds;
                if (wait < 0) wait = 0;

                try
                {
                    if (_deliveryTimer == null)
                        _deliveryTimer = new Timer(OnDelivery, null, wait, Timeout.Infinite);
                    else
                        _deliveryTimer.Change(wait, Timeout.Infinite);
                }
                catch (ObjectDisposedException) { }
            }
        }

        private void OnDelivery(object state)
        {
            if (_disposed) return;

            try
            {
                // 出队、入队、发信号必须在同一临界区，并在锁内复检 _paused：
                // 否则 Suspend 恰好落在两次加锁之间时，令牌已送出而尺寸不会消费，暂停冻结失效。
                lock (_sync)
                {
                    if (_disposed || _paused || _pending.Count == 0 || _stop.WaitOne(0)) return;

                    Delivery delivery = _pending.Dequeue();
                    if (_products.Count >= ProductQueueCapacity)
                    {
                        DropProduct("尺寸工位令牌积压已达上限，丢弃新令牌");
                    }
                    else
                    {
                        _products.Enqueue(delivery.FrameId);

                        // 送达即唤醒尺寸三路：AutoResetEvent 一次只放一路，所以要逐个 Set。
                        foreach (Slot slot in _slots)
                        {
                            if (slot.Role != SlotRole.ConsumeProduct) continue;
                            try { slot.Signal.Set(); } catch (ObjectDisposedException) { }
                        }
                    }
                }
            }
            catch (ObjectDisposedException) { }
            catch (Exception ex) { Fault("在途产品送达异常：" + ex); }

            ArmDelivery();
        }

        /// <summary>丢令牌必须可观测：否则内存问题只是被换成了静默丢数。调用方需持有 _sync。</summary>
        private void DropProduct(string reason)
        {
            System.Threading.Interlocked.Increment(ref _droppedProducts);

            long now = _clock.ElapsedMilliseconds;
            if (now - _lastDropLogAtMs < 5000) return;
            _lastDropLogAtMs = now;
            Fault(reason + "（累计 " + DroppedProducts + " 片）");
        }

        private void Fault(string message)
        {
            Action<string> handler = OnFault;
            if (handler == null) return;
            try { handler(message); } catch { }
        }

        public int SlotCount
        {
            get { lock (_sync) { return _slots.Count; } }
        }

        public void Start(int intervalMs)
        {
            lock (_sync)
            {
                _intervalMs = Math.Max(10, intervalMs);
                if (_tickThread != null && _tickThread.IsAlive) return;
                _stop.Reset();
                _tickWake.Reset();
                _paused = false;
                _epochMs = _clock.ElapsedMilliseconds;

                // 重启时所有槽重新起跑：上次线程可能停在 OnDue 的提前返回处，Armed 仍为 true，
                // 不复位的话 tick 会一直认为它们"已在途"，重启后不再有任何触发
                foreach (Slot slot in _slots) slot.Armed = false;

                _tickThread = new Thread(TickLoop) { IsBackground = true, Name = "SimTrigger编排" };
                _tickThread.Start();
            }
        }

        /// <summary>
        /// 产能变更后必须同步节拍。不调用的话，界面上的产能改了、编排器还在用旧间隔，
        /// 两处数值会长期不一致，而且只有仿真时序受影响，很难联想到产能设置。
        /// </summary>
        public void SetInterval(int intervalMs)
        {
            lock (_sync)
            {
                int next = Math.Max(10, intervalMs);
                if (next == _intervalMs) return;

                // 节拍一变，旧的到期时刻就落在旧网格上：全部撤回让 TickLoop 按新网格重排。
                // 只改 _intervalMs 不撤回的话，各槽会继续按旧相位自续，偏移看着对、间隔却不是新的。
                _intervalMs = next;
                _epochMs = _clock.ElapsedMilliseconds;
                foreach (Slot slot in _slots)
                {
                    try { slot.Due.Change(Timeout.Infinite, Timeout.Infinite); }
                    catch (ObjectDisposedException) { }
                    slot.Armed = false;
                }
            }

            // 立即唤醒 tick 重排，避免容量变更后等一个旧节拍才生效
            try { _tickWake.Set(); } catch (ObjectDisposedException) { }
        }

        /// <summary>
        /// 把"该槽本次触发时刻"对齐到共同网格：epoch + k*interval + offset。
        ///
        /// offset 可以大于 interval（尺寸 5000ms / 节拍 2000ms）：稳态相位 = offset % interval，
        /// 看起来"只差 1 秒"，但那正是落后 2.5 片的物理事实，不要试图压成整拍。
        /// </summary>
        private long AlignToGrid(long nowMs, int offsetMs)
        {
            return ComputeDue(_epochMs, _intervalMs, offsetMs, nowMs);
        }

        /// <summary>
        /// 纯相位网格函数（供单测）：返回不早于 nowMs 的最近一拍。
        /// offset 可以大于 interval，必须先减去 offset 再向上取整，
        /// 否则 k 会按节拍数多算，跳到更晚的拍（offset=10000/interval=2000 时跳过 12000）。
        /// </summary>
        internal static long ComputeDue(long epochMs, int intervalMs, int offsetMs, long nowMs)
        {
            if (intervalMs < 10) intervalMs = 10;

            long elapsed = nowMs - epochMs;
            if (elapsed < 0) elapsed = 0;

            long delta = elapsed - offsetMs;
            long k = delta <= 0 ? 0 : (delta + intervalMs - 1) / intervalMs;
            long due = epochMs + offsetMs + k * intervalMs;
            if (due < nowMs) due += intervalMs;
            return due;
        }

        public void Stop()
        {
            _stop.Set();

            Thread thread;
            lock (_sync) { thread = _tickThread; _tickThread = null; }

            if (thread != null && thread.IsAlive) thread.Join(2000);
        }

        /// <summary>
        /// 阻塞到本轮该这个工位触发。返回 false 表示收到停止信号，调用方应退出循环。
        /// 下标无效（未编排）时直接放行，让相机退回自己的固定节拍。
        /// </summary>
        public bool WaitTurn(int index, WaitHandle stop)
        {
            Slot slot;
            lock (_sync)
            {
                if (index < 0 || index >= _slots.Count) return true;
                slot = _slots[index];
            }

            try
            {
                int which = WaitHandle.WaitAny(new WaitHandle[] { slot.Signal, stop }, Timeout.Infinite);
                return which == 0;
            }
            catch (ObjectDisposedException)
            {
                // 停止/释放期间事件已关闭：按收到停止信号处理
                return false;
            }
        }

        private void TickLoop()
        {
            while (!_stop.WaitOne(0))
            {
                lock (_sync)
                {
                    if (_paused) { }
                    else
                    {
                    // 只给"尚未起跑"的槽按偏移排一次；已起跑的槽由 OnDue 自续下一拍。
                    // 不能锁死在首拍：相机槽可能在本线程启动之后才注册（实测首拍 slots=0，四路全哑）。
                    // 也不能每拍无条件 Change：那会把大于节拍的偏移（尺寸 2500ms）永远推迟。
                    foreach (Slot slot in _slots)
                    {
                        if (slot.Armed) continue;

                        // 尺寸工位不排周期定时器：它的触发由"产品送达"驱动，
                        // 排了反而会按节拍空转，产生没有产品的空帧。
                        if (slot.Role == SlotRole.ConsumeProduct) continue;
                        try
                        {
                            long now = _clock.ElapsedMilliseconds;
                            long due = AlignToGrid(now, slot.OffsetMs);
                            slot.Due.Change(due - now, Timeout.Infinite);
                            slot.Armed = true;
                        }
                        catch (ObjectDisposedException) { }
                    }
                    }
                }

                int which = WaitHandle.WaitAny(new WaitHandle[] { _stop, _tickWake }, _intervalMs);
                if (which == 0) break;
            }
        }

        private void OnDue(object state)
        {
            if (_disposed) return;

            try
            {
                Slot slot = state as Slot;
                if (slot == null || _disposed || _stop.WaitOne(0)) return;

                lock (_sync)
                {
                    if (_disposed || _paused) return;

                    // 令牌由下线帧号分配处发出（LineScan.NextDown → DownFrameAssigned），
                    // 这里只放行图像，不凭空造号。
                    try { slot.Signal.Set(); }
                    catch (ObjectDisposedException) { }

                    // 自排下一拍：按共同网格取“严格下一拍”，不用相对 interval 累加，
                    // 否则回调延迟会逐拍累积，72h 可漂几分钟。
                    long now = _clock.ElapsedMilliseconds;
                    long due = AlignToGrid(now, slot.OffsetMs);
                    if (due <= now) due += _intervalMs;

                    try
                    {
                        slot.Due.Change(due - now, Timeout.Infinite);
                        slot.Armed = true;
                    }
                    catch (ObjectDisposedException) { slot.Armed = false; }
                }
            }
            catch (ObjectDisposedException) { }
            catch (Exception ex)
            {
                // 定时器回调在线程池上执行，未处理异常会终止进程
                Fault("触发定时器异常：" + ex);
            }
        }

        public void Dispose()
        {
            // 先置标志：已排队/在途的 Timer 回调看到它就直接返回，不再访问即将关闭的事件
            _disposed = true;
            Stop();

            lock (_sync)
            {
                foreach (Slot slot in _slots)
                {
                    try { slot.Due.Dispose(); } catch { }
                    try { slot.Signal.Close(); } catch { }
                }
                _slots.Clear();

                if (_deliveryTimer != null)
                {
                    try { _deliveryTimer.Dispose(); } catch { }
                    _deliveryTimer = null;
                }
            }

            try { _stop.Close(); } catch { }
            try { _tickWake.Close(); } catch { }
        }
    }
}