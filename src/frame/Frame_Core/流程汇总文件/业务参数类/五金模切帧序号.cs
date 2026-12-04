using LogTool;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Frame_Core.业务参数类
{
    /// <summary>单调毫秒时钟。用 Stopwatch 而不是 DateTime：50ms 阈值下 DateTime 的 15.6ms 取整会把 60ms 判成 46ms。</summary>
    internal static class MonotonicClock
    {
        private static readonly long Frequency = Stopwatch.Frequency;

        public static long NowMs()
        {
            return Stopwatch.GetTimestamp() * 1000L / Frequency;
        }
    }

    /// <summary>
    /// 尺寸工位帧号：按"组的相机集合"分配，不按到达时间切窗。
    ///
    /// 三路相机各自触发，每路每片只取一个号。迟到的相机并入最早一个还缺它的组，
    /// 于是它归回本应所属的那一片，不会占掉下一片的名额；三路齐了即封组。
    ///
    /// 已知边界：本序号器只靠"相机名 + 到达顺序"归组，拿不到片身份。
    /// 若某一路整片丢帧（漏触发/无效图），该路下一片的帧会被当成迟到帧回填旧组，
    /// 两片被拼成一组且帧号相同，下游无法发现。根治必须让帧携带片身份
    /// （采集时间戳/触发序号/下线令牌）；在此之前可用 MaxJoinIdleMilliseconds
    /// 做静默保护，超过设定时间按缺路封组。
    /// </summary>
    public sealed class SizeFrameSequencer
    {
        public const int CamerasPerGroup = 3;

        /// <summary>一个组：同帧号 + 已入组的相机。按创建顺序排队，迟到的一路从旧到新找。</summary>
        private sealed class FrameGroup
        {
            public int FrameId;
            public long OpenedAt;
            /// <summary>最近一次有相机入组的时刻。静默保护据此判断"这一帧是不是下一片的"。</summary>
            public long LastMemberAtMs;
            public readonly HashSet<string> Cameras = new HashSet<string>();
        }

        private readonly object _sync = new object();
        private readonly List<FrameGroup> _groups = new List<FrameGroup>();
        private int _seq;

        /// <summary>仿真单步的一次性帧号。下一次新建组时优先使用并清空。</summary>
        private int _manualFrameId;

        /// <summary>组的最大存活时间。超过仍不齐则封组，下一路另开新组。</summary>
        public int WindowMilliseconds { get; set; } = 1500;

        /// <summary>
        /// 组的最大静默时间(ms)。组内最后一张图过去这么久仍无新成员时，
        /// 到达的帧更可能是下一片的，不能回填旧组（否则两片会被拼成一组且帧号相同）。
        /// 0 = 关闭（默认，保持原有"回填最早缺它的组"行为）。
        /// 开启时按现场"相机间正常最大偏差 &lt; 该值 &lt; 片距"调参。
        /// </summary>
        public int MaxJoinIdleMilliseconds { get; set; }

        /// <summary>最近分配的帧号（0 表示还没分配过）。界面展示用。</summary>
        public int CurrentFrameId { get { lock (_sync) { return _seq; } } }

        /// <summary>当前未封组数。界面/诊断用。</summary>
        public int OpenGroupCount { get { lock (_sync) { return _groups.Count; } } }

        /// <summary>最近封组时缺了几路（0 表示齐）。用于提示缺帧。</summary>
        public int LastWindowMissing { get; private set; }

        /// <summary>
        /// 帧号来源。默认 null = 本序号器自增（真机走这条）。
        ///
        /// 仿真注入"产品令牌"取号器：号来自下线接受时发出的令牌，
        /// 因此尺寸帧号落后于下线号；上下线是两个独立工位，与上线号无关。
        /// 落后几片 = 输送延时 / 节拍，由队列深度自然决定，这里不计算也不硬编码。
        /// </summary>
        public Func<int> NextFrameIdProvider { get; set; }

        /// <summary>
        /// 某一路相机取号。cameraKey 是相机的稳定身份（用相机名）：
        /// 同一路在同一组里只能占一个位置；迟到的一路回填旧组，组满 3 路即封组。
        /// 开启 MaxJoinIdleMilliseconds 后，静默过久的旧组不再回填，按缺路封组。
        /// </summary>
        public int Acquire(string cameraKey)
        {
            lock (_sync)
            {
                long now = MonotonicClock.NowMs();
                Expire(now);

                // 从旧到新找第一个还缺这一路的组：迟到的路属于更早那一片。
                // 若按到达时间开窗，下一片的帧会抢走本组第 3 个名额，组永远凑不齐。
                for (int i = 0; i < _groups.Count; )
                {
                    FrameGroup group = _groups[i];
                    if (group.Cameras.Contains(cameraKey)) { i++; continue; }

                    // 静默保护：组里最后一张图过去太久，这一帧更可能属于下一片。
                    // 旧组按缺路封掉（结算由尺寸工位超时路径按 NG），继续往新组找。
                    if (MaxJoinIdleMilliseconds > 0 &&
                        now - group.LastMemberAtMs > MaxJoinIdleMilliseconds)
                    {
                        LastWindowMissing = Math.Max(0, CamerasPerGroup - group.Cameras.Count);
                        _groups.RemoveAt(i);
                        continue;
                    }

                    group.Cameras.Add(cameraKey);
                    group.LastMemberAtMs = now;
                    if (group.Cameras.Count >= CamerasPerGroup)
                    {
                        _groups.RemoveAt(i);
                        LastWindowMissing = 0;
                    }
                    return group.FrameId;
                }

                int next;
                if (_manualFrameId > 0)
                {
                    // 仿真单步：下线刚接受的帧号，三路必须同号；用完即弃
                    next = _manualFrameId;
                    _manualFrameId = 0;
                }
                else
                {
                    next = NextFrameIdProvider != null ? NextFrameIdProvider() : _seq + 1;
                }

                // 没有可用产品号（队列空）：不开组，返回 0 让上层丢弃这一帧。
                if (next <= 0) return 0;

                _seq = next;
                FrameGroup created = new FrameGroup { FrameId = next, OpenedAt = now, LastMemberAtMs = now };
                created.Cameras.Add(cameraKey);
                _groups.Add(created);
                return next;
            }
        }

        /// <summary>
        /// 预算丢帧：这一路本片没图，撤掉它本应并入的组，
        /// 避免下一片的帧回填进来把两片拼成一组。
        /// </summary>
        public void AbortWindow(string cameraKey)
        {
            lock (_sync)
            {
                for (int i = 0; i < _groups.Count; i++)
                {
                    if (_groups[i].Cameras.Contains(cameraKey)) continue;
                    LastWindowMissing = Math.Max(0, CamerasPerGroup - _groups[i].Cameras.Count);
                    _groups.RemoveAt(i);
                    return;
                }
            }
        }

        /// <summary>仿真单步：强制下一组使用指定帧号，并丢弃当前未封的组。</summary>
        public void PushManualFrameId(int frameId)
        {
            lock (_sync)
            {
                _manualFrameId = frameId;
                _groups.Clear();
            }
        }

        public void Reset()
        {
            lock (_sync)
            {
                _seq = 0;
                _groups.Clear();
                _manualFrameId = 0;
                LastWindowMissing = 0;
            }
        }

        /// <summary>封掉超过窗口仍不齐的组；只影响取号，结算仍由尺寸工位超时路径负责。</summary>
        private void Expire(long now)
        {
            for (int i = 0; i < _groups.Count; )
            {
                FrameGroup group = _groups[i];
                if (now - group.OpenedAt < WindowMilliseconds) { i++; continue; }

                LastWindowMissing = Math.Max(0, CamerasPerGroup - group.Cameras.Count);
                _groups.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// 每相机一个的触发去抖门。
    ///
    /// 必须作用在"图像入队"这一步，不能只作用在触发事件上：
    /// 否则图照样进队列，帧号与实际图数量会再次分叉。
    /// 被丢掉的重复触发不占号、不提示——它是正常抖动，不是故障。
    /// </summary>
    public sealed class FrameTriggerGate
    {
        private readonly object _sync = new object();
        private readonly int _minIntervalMs;
        private long _lastAcceptedAt;

        public FrameTriggerGate(int minIntervalMs = 50)
        {
            _minIntervalMs = minIntervalMs;
        }

        public bool Accept()
        {
            lock (_sync)
            {
                long now = MonotonicClock.NowMs();
                if (_lastAcceptedAt != 0 && now - _lastAcceptedAt < _minIntervalMs) return false;
                _lastAcceptedAt = now;
                return true;
            }
        }

        public void Reset()
        {
            lock (_sync) { _lastAcceptedAt = 0; }
        }
    }

    /// <summary>
    /// 五金模切的帧号入口。同一工位内的所有相机共享一个实例——
    /// 这正是"同工位帧号必须一致"的落点，不能让每台相机各拿一份。
    /// </summary>
    public static class 五金模切帧序号
    {
        public static readonly LineScanFrameSequencer LineScan = new LineScanFrameSequencer();
        public static readonly SizeFrameSequencer Size = new SizeFrameSequencer();

        private static readonly object _genSync = new object();
        // 键必须带工位：上下线独立计数后同号是常态，只按帧号会把两路混成一个存活集合。
        private static readonly System.Collections.Generic.HashSet<long> _liveFrames =
            new System.Collections.Generic.HashSet<long>();
        private static int _generation;

        /// <summary>存活帧键：工位 + 帧号。上下线同号时互不影响。</summary>
        private static long LiveKey(int frameId, FrameStation station)
        {
            return ((long)station << 32) | (uint)frameId;
        }

        // 在途产品：上线取号 +1，尺寸首次取到该帧号 -1。只用于结束确认提示。
        private static readonly object _inFlightSync = new object();
        private static readonly System.Collections.Generic.HashSet<int> _sizeProductsCounted =
            new System.Collections.Generic.HashSet<int>();
        private static int _inFlightProducts;

        /// <summary>
        /// 上线已取号、尺寸尚未取号的产品数。仿真模式不使用该计数。
        /// 上下线独立后与下线号没有对应关系，只是结束确认用的近似值。
        /// </summary>
        public static int InFlightProducts
        {
            get { return Math.Max(0, System.Threading.Volatile.Read(ref _inFlightProducts)); }
        }

        /// <summary>上线扫取号成功：一个产品已进入检测链路。</summary>
        public static void ProductEnteredLineScan()
        {
            System.Threading.Interlocked.Increment(ref _inFlightProducts);
        }

        /// <summary>
        /// 尺寸工位首次为该帧号取号：产品已到达尺寸工位。
        /// 同一帧号三路重复调用会去重，只扣一次。
        /// </summary>
        public static void ProductReachedSize(int frameId)
        {
            if (frameId <= 0) return;

            lock (_inFlightSync)
            {
                if (!_sizeProductsCounted.Add(frameId)) return;
            }

            while (true)
            {
                int current = System.Threading.Volatile.Read(ref _inFlightProducts);
                if (current <= 0) return;

                if (System.Threading.Interlocked.CompareExchange(
                        ref _inFlightProducts, current - 1, current) == current)
                {
                    return;
                }
            }
        }

        /// <summary>当前代际。停机 / 换卷 / 复位各 +1。</summary>
        public static int Generation { get { lock (_genSync) { return _generation; } } }

        /// <summary>帧属于哪个工位。待检投递需要知道该发给哪条结果队列。</summary>
        public enum FrameStation
        {
            上线扫 = 0,
            下线扫 = 1,
            尺寸 = 2,
        }

        /// <summary>
        /// 帧被接受并拿到帧号。业务层据此投递"待检"，
        /// 保证 Pending 一定早于同一帧的结论入队。
        /// </summary>
        public static event Action<int, FrameStation> FrameAssigned;

        /// <summary>登记一帧属于当前代际。序号器分配帧号后立即调用。</summary>
        public static void Register(int frameId, FrameStation station)
        {
            int generation;

            // 存活登记与结算登记必须在同一把代际锁内完成：
            // 否则停机/换卷的代际切换插在两步之间，会出现“结算已登记、存活集已被清空”
            // 的迟到帧，SettleAndEnqueue 会因 IsLive=false 永远不结算。
            lock (_genSync)
            {
                generation = _generation;
                _liveFrames.Add(LiveKey(frameId, station));
                FrameSettlement.Begin(frameId, station);
            }

            // 代际号随帧一起捕获：计时入口据此丢弃旧卷的迟到帧。
            五金模切帧计时.Begin(frameId, station, generation);

            Action<int, FrameStation> handler = FrameAssigned;
            if (handler == null) return;
            try { handler(frameId, station); }
            catch (Exception ex) { AppLog.Error("帧分配通知失败：" + ex); }
        }

        /// <summary>
        /// 该帧是否属于当前代际。旧代际的帧一律作废——
        /// 这是为了防止"停机瞬间已出队、随后才判完"的迟到结果
        /// 把停机时写下的 0 覆盖成 OK/NG。
        /// </summary>
        public static bool IsLive(int frameId, FrameStation station)
        {
            lock (_genSync) { return _liveFrames.Contains(LiveKey(frameId, station)); }
        }

        /// <summary>
        /// 一帧被放弃（流程抛异常、无产出）。业务层据此补一条 NG，保证 PLC 每片必有一拍。
        ///
        /// 为什么不在核心层直接结算：核心层不认识结果队列，也拿不到 PLC 点位。
        /// 它只负责说"这一帧没了、原因是这个"，补什么值由业务层决定。
        /// </summary>
        public static event Action<int, FrameStation, string> FrameAbandoned;

        public static void Abandon(int frameId, FrameStation station, string reason)
        {
            if (frameId <= 0) return;

            AppLog.Error($"[五金帧放弃] 帧{frameId} {station}：{reason}");

            Action<int, FrameStation, string> handler = FrameAbandoned;
            if (handler == null) return;

            try { handler(frameId, station, reason); }
            catch (Exception ex) { AppLog.Error("帧放弃通知失败：" + ex); }
        }

        /// <summary>
        /// 已废弃：上下线片差 = 相机间距 / 皮带速度，不是常数，不能当固定偏移用。
        ///
        /// 两处必须都调：启动流程前（StartRun）与仿真建相机前（触发偏移要按它算）。
        /// 只在 StartRun 读的话，仿真首次建相机拿到的还是旧值，首轮时序就不对。
        /// </summary>
        public static int LoadDownOffsetFromCraft()
        {
            // 已废弃：上下线片差 = 相机间距 / 皮带速度，是不定值，不能当固定偏移用。
            // 保留空实现只为兼容既有调用方（配方变量「下线片距」不再生效）。
            return 0;
        }

        /// <summary>
        /// 换卷 / 复位时通知外部清空"在途产品"。仿真用它丢弃输送中的产品：
        /// 否则复位后尺寸侧仍会把换卷前的那几片当成新片依次送进来。
        /// </summary>
        public static Action OnProductsCleared;

        /// <summary>换卷 / 复位：序号归零、下线首帧放行、旧代际的帧全部作废。</summary>
        public static void Reset()
        {
            LineScan.Reset();
            Size.Reset();
            BumpGeneration();

            lock (_inFlightSync)
            {
                _sizeProductsCounted.Clear();
                System.Threading.Interlocked.Exchange(ref _inFlightProducts, 0);
            }

            Action handler = OnProductsCleared;
            if (handler != null) handler();
        }

        /// <summary>
        /// 停机只作废旧帧，不动序号：现场停一次再启动要接着原来的片序跑，
        /// 不能从 1 重新数，否则下线会和上线永久错位。
        /// </summary>
        public static void Stop()
        {
            BumpGeneration();
        }

        private static void BumpGeneration()
        {
            // 存活集与结算守卫在同一把代际锁内换代：Register 也按同一顺序加锁，
            // 不会出现“一边已换代、另一边还把帧登记进旧代际”的窗口。
            lock (_genSync)
            {
                _generation++;
                _liveFrames.Clear();
                FrameSettlement.NewGeneration();
                五金模切帧计时.NewGeneration(_generation);
            }
        }
    }

    /// <summary>
    /// 五金帧准入闸门。Accepting 在清场期间关闭，防止已通过 GetStates 检查的回调
    /// 在清场后把旧图塞回队列；运行期间始终限制每相机积压，超限丢帧，
    /// 避免视觉跟不上（高产能/调试器变慢）时帧无限堆积。激光不读这个类，行为不变。
    /// </summary>
    public static class 五金模切帧门控
    {
        public static volatile bool Accepting;
        public static volatile bool Paused;

        private static int _dropCount;
        private static int _activeCallbacks;

        private static readonly object _dropAlertSync = new object();
        private static readonly HashSet<string> _dropAlerted = new HashSet<string>();

        public static int DropCount { get { return System.Threading.Volatile.Read(ref _dropCount); } }

        /// <summary>正在执行的相机取图回调数。关闭触发后必须等它归零，才不会再往队列塞图。</summary>
        public static int ActiveCallbackCount
        {
            get { return System.Threading.Volatile.Read(ref _activeCallbacks); }
        }

        /// <summary>关闭帧入口：清场/停止期间拒绝新帧，不计数、不告警。</summary>
        public static void CloseIntake()
        {
            Accepting = false;
            Paused = false;
        }

        /// <summary>
        /// 打开帧入口；paused=true 时仿真侧继续产图、由积压上限丢帧，保持原有暂停语义。
        /// </summary>
        public static void OpenIntake(bool paused)
        {
            Accepting = true;
            Paused = paused;
        }

        /// <summary>相机回调进入业务侧。与 ExitCallback 必须成对。</summary>
        public static void EnterCallback()
        {
            System.Threading.Interlocked.Increment(ref _activeCallbacks);
        }

        public static void ExitCallback()
        {
            System.Threading.Interlocked.Decrement(ref _activeCallbacks);
        }

        /// <summary>
        /// 记录一次因预算拒绝的丢帧；同一相机本轮只弹一次“缓冲已满”，
        /// 缓冲回落到半量或换卷时由 ResetDropAlert 复位。
        /// </summary>
        public static void NoteDropped(string cameraName, string reason)
        {
            System.Threading.Interlocked.Increment(ref _dropCount);

            bool first;
            lock (_dropAlertSync) { first = _dropAlerted.Add(cameraName ?? ""); }
            if (!first) return;

            Frame_Core.业务类.五金模切告警.Raise(
                "帧缓冲已满_" + cameraName,
                "帧缓冲已满",
                string.Format("{0} 已达帧缓冲上限，后续新帧将被丢弃（{1}）。请降低产能或停止触发。",
                    cameraName, reason));
        }

        public static void ResetDropAlert(string cameraName)
        {
            lock (_dropAlertSync) { _dropAlerted.Remove(cameraName ?? ""); }
        }

        public static void ResetDropAlerts()
        {
            lock (_dropAlertSync) { _dropAlerted.Clear(); }
        }

        /// <summary>开始/继续/结束时调用：清暂停标志、丢弃计数与告警去重。</summary>
        public static void ResetForRun()
        {
            Paused = false;
            System.Threading.Interlocked.Exchange(ref _dropCount, 0);
            ResetDropAlerts();
            五金模切帧速率.Reset();
        }

        /// <summary>暂停状态只影响速率告警抑制与提示，不影响预算；保留本轮丢弃计数供结束快照读取。</summary>
        public static void SetPaused(bool paused)
        {
            Paused = paused;
        }

        public static void ResetDropCount()
        {
            System.Threading.Interlocked.Exchange(ref _dropCount, 0);
            ResetDropAlerts();
        }
    }
}