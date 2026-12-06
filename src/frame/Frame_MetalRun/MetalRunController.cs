using System;
using System.Threading.Tasks;

namespace Frame_MetalRun
{
    /// <summary>
    /// 五金运行控制器：五态迁移与动作编排。
    ///
    /// 这里不碰图像队列、PLC、流程线程；所有副作用通过 IMetalRunHost 完成。
    /// 结束膜卷分两阶段：先关触发并确认在途，再交给 StopDrainSession 后台排空，
    /// 排空完成才 StopAndClear。这样暂停/停止/清场的边界是结构性的，而不是靠调用顺序自觉。
    /// </summary>
    public sealed class MetalRunController
    {
        private readonly object _sync = new object();
        private readonly IMetalRunHost _host;

        private MetalRunState _state = MetalRunState.Idle;
        private bool _stepBusy;

        /// <summary>暂停原因。State 仍为 Paused；Fault 表示帧入口已关闭、等待人工继续。</summary>
        private MetalRunPauseCause _pauseCause = MetalRunPauseCause.None;
        private string _faultReason;

        /// <summary>故障请求合并位：同一时刻最多挂一个 Task，避免多流程同时触发重复暂停。</summary>
        private int _faultRequestPending;
        private bool _faultPauseActive;

        /// <summary>结束请求已关触发、等待在途确认。Paused + endPending 只允许取消结束。</summary>
        private bool _endPending;

        /// <summary>帧入口已关闭；Resume/Cancel 需要重新打开。</summary>
        private bool _triggerClosed;

        /// <summary>结束前的状态：Running 取消后回 Running，Paused 取消后保持 Paused。</summary>
        private MetalRunState _preEndState = MetalRunState.Idle;

        /// <summary>后台排空的取消位；volatile 供轮询线程读取。</summary>
        private volatile bool _abortStop;

        private Task _stopTask;
        private string _lastStopError;
        private MetalRunPending _lastStopPending = new MetalRunPending();

        public MetalRunController(IMetalRunHost host)
        {
            if (host == null) throw new ArgumentNullException("host");
            _host = host;
        }

        /// <summary>状态变化后触发。界面只订阅这一个事件刷新工具栏/状态栏。</summary>
        public event Action StateChanged;

        /// <summary>后台排空结束。result=Completed 表示已回到 Idle；Failed 时 error 给出原因。</summary>
        public event Action<EndRollResult, string> EndRollFinished;

        /// <summary>故障暂停处理完成（request、success、error），可能在后台任务线程触发。</summary>
        public event Action<FaultPauseRequest, bool, string> FaultPauseHandled;

        public bool IsFaultPaused
        {
            get { lock (_sync) { return _state == MetalRunState.Paused && _pauseCause == MetalRunPauseCause.Fault; } }
        }

        public MetalRunPauseCause PauseCause
        {
            get { lock (_sync) { return _pauseCause; } }
        }

        public string FaultReason
        {
            get { lock (_sync) { return _faultReason; } }
        }

        public MetalRunState State
        {
            get { lock (_sync) { return _state; } }
        }

        public bool IsSimulation
        {
            get { return _host.IsSimulation; }
        }

        public bool StepBusy
        {
            get { lock (_sync) { return _stepBusy; } }
        }

        public bool IsEndPending
        {
            get { lock (_sync) { return _endPending; } }
        }

        public string LastStopError
        {
            get { lock (_sync) { return _lastStopError; } }
        }

        /// <summary>最后一次排空结束时的剩余项快照；用于诊断与界面提示。</summary>
        public MetalRunPending LastStopPending
        {
            get { lock (_sync) { return _lastStopPending; } }
        }

        /// <summary>开始膜卷：校验配方/膜卷 → 清场 → 启动发布器与全部流程。</summary>
        public bool StartFilmRoll(string filmRollName, out string error)
        {
            lock (_sync)
            {
                error = null;
                if (_state != MetalRunState.Idle)
                {
                    error = _state == MetalRunState.Faulted
                        ? "当前为故障态，请重启软件。"
                        : "当前已开始膜卷，请先结束当前膜卷。";
                    return false;
                }
                if (_stepBusy)
                {
                    error = "单步执行中，请稍后再试。";
                    return false;
                }

                string reason;
                if (!_host.ValidateRecipe(out reason))
                {
                    error = string.IsNullOrEmpty(reason) ? "配方校验失败。" : reason;
                    return false;
                }
                if (!_host.ValidateFilmRoll(filmRollName, out reason))
                {
                    error = string.IsNullOrEmpty(reason) ? "膜卷号校验失败。" : reason;
                    return false;
                }

                try
                {
                    if (!_host.PrepareFilmRoll(filmRollName, out reason))
                    {
                        error = string.IsNullOrEmpty(reason) ? "建立膜卷生产路径失败。" : reason;
                        RollbackLocked();
                        return false;
                    }
                    if (!_host.ClearBeforeStart(out reason))
                    {
                        error = string.IsNullOrEmpty(reason) ? "开始前清场失败。" : reason;
                        RollbackLocked();
                        return false;
                    }
                    if (!_host.StartProduction(out reason))
                    {
                        error = string.IsNullOrEmpty(reason) ? "启动视觉流程失败。" : reason;
                        RollbackLocked();
                        return false;
                    }

                    _state = MetalRunState.Running;
                    ClearPauseStateLocked();
                    _triggerClosed = false;
                    _endPending = false;
                    _preEndState = MetalRunState.Running;
                    _lastStopError = null;
                }
                catch (Exception ex)
                {
                    error = "开始膜卷异常：" + ex.Message;
                    RollbackLocked();
                    return false;
                }
            }

            RaiseStateChanged();
            return true;
        }

        /// <summary>
        /// 流程线程调用：请求故障暂停。只做合并位 + 投递后台任务，不碰 _sync，不阻塞。
        /// 返回 false 表示已有请求在处理或参数非法。
        /// </summary>
        public bool RequestFaultPause(FaultPauseRequest request)
        {
            if (request == null || string.IsNullOrEmpty(request.Reason)) return false;
            if (System.Threading.Interlocked.CompareExchange(ref _faultRequestPending, 1, 0) != 0)
            {
                return false;
            }

            Task.Run(() => HandleFaultPause(request));
            return true;
        }

        /// <summary>唯一执行故障暂停的地方：后台任务线程，持 _sync 与 UI 动作互斥。</summary>
        private void HandleFaultPause(FaultPauseRequest request)
        {
            bool success = false;
            bool handled = false;
            string error = null;

            try
            {
                lock (_sync)
                {
                    // 已有故障暂停 / 状态不允许 / 单步或结束确认中：丢弃，不重复迁移。
                    if (_faultPauseActive) return;
                    if (_state != MetalRunState.Running && _state != MetalRunState.Paused) return;
                    if (_endPending || _stepBusy) return;

                    handled = true;
                    if (_host.PauseProductionForFault(request.Reason, out error))
                    {
                        _state = MetalRunState.Paused;
                        _pauseCause = MetalRunPauseCause.Fault;
                        _faultReason = request.Reason;
                        _faultPauseActive = true;
                        _triggerClosed = true;
                        success = true;
                    }
                    else
                    {
                        _state = MetalRunState.Faulted;
                        _pauseCause = MetalRunPauseCause.None;
                        _faultReason = error;
                        _faultPauseActive = false;
                        _triggerClosed = true;
                    }
                }
            }
            catch (Exception ex)
            {
                error = "故障暂停任务异常：" + ex.Message;
                handled = true;
                lock (_sync)
                {
                    _state = MetalRunState.Faulted;
                    _pauseCause = MetalRunPauseCause.None;
                    _faultReason = error;
                    _faultPauseActive = false;
                    _triggerClosed = true;
                }
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _faultRequestPending, 0);
                if (handled)
                {
                    RaiseStateChanged();
                    Action<FaultPauseRequest, bool, string> handler = FaultPauseHandled;
                    if (handler != null)
                    {
                        try { handler(request, success, error); } catch { }
                    }
                }
            }
        }

        /// <summary>暂停：运行中才允许。只挂流程，不清队列、不写 PLC。</summary>
        public bool Pause(out string error)
        {
            lock (_sync)
            {
                error = null;
                if (_state != MetalRunState.Running)
                {
                    error = _state == MetalRunState.Paused ? "当前已经是暂停状态。" :
                            _state == MetalRunState.Stopping ? "正在停止，无法暂停。" :
                            _state == MetalRunState.Faulted ? "当前为故障态，请重启软件。" :
                            "未开始膜卷，无法暂停。";
                    return false;
                }
                if (_stepBusy)
                {
                    error = "单步执行中，请稍后再试。";
                    return false;
                }

                string reason;
                try
                {
                    if (!_host.PauseProduction(out reason))
                    {
                        error = string.IsNullOrEmpty(reason) ? "暂停失败。" : reason;
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    error = "暂停异常：" + ex.Message;
                    return false;
                }

                _state = MetalRunState.Paused;
                _pauseCause = MetalRunPauseCause.Operator;
                _faultReason = null;
                _faultPauseActive = false;
            }

            RaiseStateChanged();
            return true;
        }

        /// <summary>继续：已暂停才允许。若触发曾被结束流程关闭，先重新打开。</summary>
        public bool Resume(out string error)
        {
            lock (_sync)
            {
                error = null;
                if (_state != MetalRunState.Paused)
                {
                    error = _state == MetalRunState.Running ? "当前已经是运行状态。" :
                            _state == MetalRunState.Stopping ? "正在停止，无法继续。" :
                            _state == MetalRunState.Faulted ? "当前为故障态，请重启软件。" :
                            "未开始膜卷，无法继续。";
                    return false;
                }
                if (_stepBusy)
                {
                    error = "单步执行中，请稍后再试。";
                    return false;
                }
                if (_endPending)
                {
                    error = "结束膜卷正在确认在途产品，请先取消结束。";
                    return false;
                }

                string reason;
                bool reopened = false;
                try
                {
                    if (_triggerClosed)
                    {
                        if (!_host.OpenFrameTrigger(false, out reason))
                        {
                            error = string.IsNullOrEmpty(reason) ? "重新打开帧触发失败。" : reason;
                            return false;
                        }
                        reopened = true;
                    }

                    if (!_host.ResumeProduction(out reason))
                    {
                        if (reopened) _host.CloseFrameTrigger(out reason);
                        error = string.IsNullOrEmpty(reason) ? "继续失败。" : reason;
                        return false;
                    }
                }
                catch (Exception ex)
                {
                    if (reopened) _host.CloseFrameTrigger(out reason);
                    error = "继续异常：" + ex.Message;
                    return false;
                }

                _triggerClosed = false;
                _state = MetalRunState.Running;
                _pauseCause = MetalRunPauseCause.None;
                _faultReason = null;
                _faultPauseActive = false;
                _host.ResetFailureState();
            }

            RaiseStateChanged();
            return true;
        }

        /// <summary>
        /// 结束膜卷第一阶段：暂停快照、关闭触发、读取在途产品。
        /// 有在途且未确认时返回 NeedsConfirm，状态保持 Paused、触发保持关闭；
        /// 确认或无在途则进入 Stopping，后台排空完成后通过 EndRollFinished 通知。
        /// </summary>
        public EndRollResult EndFilmRoll(bool confirmIgnoreInFlight, out MetalRunPending pending, out string error)
        {
            pending = new MetalRunPending();
            error = null;
            bool notify = false;

            try
            {
                lock (_sync)
                {
                    if (_state == MetalRunState.Idle)
                    {
                        error = "未开始膜卷，无需结束。";
                        return EndRollResult.Failed;
                    }
                    if (_state == MetalRunState.Stopping)
                    {
                        error = "正在停止，请等待完成或点击【全部中断】。";
                        return EndRollResult.Failed;
                    }
                    if (_state == MetalRunState.Faulted)
                    {
                        error = "当前为故障态，请重启软件。";
                        return EndRollResult.Failed;
                    }
                    if (_stepBusy)
                    {
                        error = "单步执行中，请稍后再试。";
                        return EndRollResult.Failed;
                    }

                    if (!_endPending)
                    {
                        _preEndState = _state;

                        // 只在 Running 时自动暂停；本来就是 Paused 的保持原状态。
                        if (_state == MetalRunState.Running)
                        {
                            string pauseReason;
                            try
                            {
                                if (!_host.PauseProduction(out pauseReason))
                                {
                                    error = string.IsNullOrEmpty(pauseReason) ? "结束前暂停失败。" : pauseReason;
                                    return EndRollResult.Failed;
                                }
                            }
                            catch (Exception ex)
                            {
                                error = "结束前暂停异常：" + ex.Message;
                                return EndRollResult.Failed;
                            }

                            _state = MetalRunState.Paused;
                            notify = true;
                        }

                        string closeReason;
                        if (!_host.CloseFrameTrigger(out closeReason))
                        {
                            error = string.IsNullOrEmpty(closeReason) ? "关闭帧触发失败。" : closeReason;
                            return EndRollResult.Failed;
                        }
                        _triggerClosed = true;
                        _endPending = true;
                    }

                    MetalRunPending snapshot;
                    try
                    {
                        snapshot = _host.InspectPending() ?? new MetalRunPending();
                    }
                    catch (Exception ex)
                    {
                        error = "读取未处理项异常：" + ex.Message;
                        return EndRollResult.Failed;
                    }

                    pending = snapshot;

                    if (snapshot.InFlightProductCount > 0 && !confirmIgnoreInFlight)
                    {
                        return EndRollResult.NeedsConfirm;
                    }

                    if (confirmIgnoreInFlight && _host.IsSimulation)
                    {
                        string clearReason;
                        if (!_host.ClearSimInFlight(out clearReason))
                        {
                            error = string.IsNullOrEmpty(clearReason) ? "丢弃仿真在途令牌失败。" : clearReason;
                            return EndRollResult.Failed;
                        }
                    }

                    StartStoppingLocked(ref notify);
                    return EndRollResult.Stopping;
                }
            }
            finally
            {
                if (notify) RaiseStateChanged();
            }
        }

        /// <summary>
        /// 取消结束：恢复结束前状态。结束前是 Running 则重新打开触发并恢复流程；
        /// 结束前本来就是 Paused 则只打开触发，保持挂起，避免无人确认时自动开产。
        /// </summary>
        public bool CancelEndRoll(out string error)
        {
            lock (_sync)
            {
                error = null;
                if (_state != MetalRunState.Paused || !_endPending)
                {
                    error = "当前没有待取消的结束请求。";
                    return false;
                }

                bool wasPaused = _preEndState == MetalRunState.Paused;
                bool wasFaultPaused = wasPaused && _pauseCause == MetalRunPauseCause.Fault;
                string reason;
                try
                {
                    // 故障暂停取消结束：保持帧入口关闭、流程挂起，等操作员修完故障再点继续。
                    if (!wasFaultPaused)
                    {
                        if (!_host.OpenFrameTrigger(wasPaused, out reason))
                        {
                            error = string.IsNullOrEmpty(reason) ? "重新打开帧触发失败。" : reason;
                            return false;
                        }

                        if (!wasPaused && !_host.ResumeProduction(out reason))
                        {
                            _host.CloseFrameTrigger(out reason);
                            error = string.IsNullOrEmpty(reason) ? "恢复流程失败。" : reason;
                            return false;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _host.CloseFrameTrigger(out reason);
                    error = "取消结束异常：" + ex.Message;
                    return false;
                }

                _triggerClosed = wasFaultPaused;
                _endPending = false;
                _state = wasPaused ? MetalRunState.Paused : MetalRunState.Running;
            }

            RaiseStateChanged();
            return true;
        }

        /// <summary>停止中再次点击结束：直接清空剩余队列，不再排空。</summary>
        public bool AbortStopping(out string error)
        {
            lock (_sync)
            {
                error = null;
                if (_state != MetalRunState.Stopping)
                {
                    error = "当前不在停止中。";
                    return false;
                }

                _abortStop = true;
            }
            return true;
        }

        /// <summary>
        /// 换卷：暂停态下结束当前卷数据代际并切到新卷，完成后仍为 Paused。
        /// 失败语义完全由宿主的 SwitchRollResult 决定，控制器不做阶段推断。
        /// </summary>
        public SwitchRollResult SwitchFilmRoll(string filmRollName, bool confirmDiscard,
                                               out MetalRunPending pending, out string error)
        {
            pending = new MetalRunPending();
            error = null;

            SwitchRollResult result;
            lock (_sync)
            {
                if (_state != MetalRunState.Paused)
                {
                    error = _state == MetalRunState.Running ? "请先暂停后再换卷。" :
                            _state == MetalRunState.Stopping ? "正在停止，无法换卷。" :
                            _state == MetalRunState.Faulted ? "当前为故障态，请重启软件。" :
                            "请先开始膜卷。";
                    return SwitchRollResult.Failed;
                }
                if (_pauseCause == MetalRunPauseCause.Fault)
                {
                    error = "当前为故障暂停，请先继续或结束膜卷。";
                    return SwitchRollResult.Failed;
                }
                if (_endPending)
                {
                    error = "结束膜卷正在确认在途产品，请先取消结束。";
                    return SwitchRollResult.Failed;
                }
                if (_stepBusy)
                {
                    error = "单步执行中，请稍后再试。";
                    return SwitchRollResult.Failed;
                }

                string reason;
                try
                {
                    if (!_host.ValidateFilmRoll(filmRollName, out reason))
                    {
                        error = string.IsNullOrEmpty(reason) ? "膜卷号校验失败。" : reason;
                        return SwitchRollResult.Failed;
                    }
                    if (!_host.WaitAllIdle(_host.GetProcessQuiesceTimeoutMs()))
                    {
                        error = "流程仍在处理当前帧，请稍后重试。";
                        return SwitchRollResult.Failed;
                    }

                    MetalRunPending snapshot = _host.InspectPending();
                    pending = snapshot ?? new MetalRunPending();
                    if (pending.Total > 0 && !confirmDiscard)
                    {
                        return SwitchRollResult.NeedsConfirm;
                    }

                    result = _host.SwitchFilmRoll(filmRollName, out reason);
                    if (!string.IsNullOrEmpty(reason)) error = reason;
                }
                catch (Exception ex)
                {
                    error = "换卷异常：" + ex.Message;
                    return SwitchRollResult.Failed;
                }

                if (result == SwitchRollResult.DegradedToIdle)
                {
                    _state = MetalRunState.Idle;
                    ClearPauseStateLocked();
                    _triggerClosed = false;
                    _endPending = false;
                }
                else if (result == SwitchRollResult.DegradeFailed)
                {
                    _state = MetalRunState.Faulted;
                    ClearPauseStateLocked();
                    _triggerClosed = true;
                    _endPending = false;
                }
            }

            RaiseStateChanged();
            return result;
        }

        /// <summary>仿真在途产品数；自动模式返回 0。界面在单步前用它决定是否弹确认。</summary>
        public int GetSimInFlightCount()
        {
            if (!_host.IsSimulation) return 0;
            try { return _host.GetSimInFlightCount(); }
            catch { return 0; }
        }

        /// <summary>在途产品数；结束确认弹窗使用。</summary>
        public int GetInFlightProductCount()
        {
            try { return _host.GetInFlightProductCount(); }
            catch { return 0; }
        }

        /// <summary>仿真单步。仅仿真 + 已暂停；执行期间 StepBusy 阻止其它状态迁移。</summary>
        public bool Step(bool forward, bool discardInFlight, out string error)
        {
            error = null;

            lock (_sync)
            {
                if (!_host.IsSimulation)
                {
                    error = "仅仿真模式支持单步。";
                    return false;
                }
                if (_state != MetalRunState.Paused || _endPending)
                {
                    error = _endPending ? "结束膜卷正在确认在途产品，请先取消结束。" : "请先暂停后再单步。";
                    return false;
                }
                if (_pauseCause == MetalRunPauseCause.Fault)
                {
                    error = "当前为故障暂停，请先继续或结束膜卷。";
                    return false;
                }
                if (_stepBusy)
                {
                    error = "单步执行中，请稍后再试。";
                    return false;
                }
                _stepBusy = true;
            }

            RaiseStateChanged();
            bool ok;
            string reason;
            try
            {
                ok = _host.StepSimulation(forward, discardInFlight, out reason);
                if (!ok) error = string.IsNullOrEmpty(reason) ? "单步执行失败。" : reason;
            }
            catch (Exception ex)
            {
                ok = false;
                error = "单步异常：" + ex.Message;
            }
            finally
            {
                lock (_sync) { _stepBusy = false; }
                RaiseStateChanged();
            }

            return ok;
        }

        /// <summary>界面按钮矩阵。</summary>
        public MetalRunButtons GetButtons()
        {
            lock (_sync)
            {
                bool stopping = _state == MetalRunState.Stopping;
                bool faulted = _state == MetalRunState.Faulted;
                bool started = _state != MetalRunState.Idle;
                bool paused = _state == MetalRunState.Paused;
                bool normalPaused = paused && !_endPending;
                bool faultPaused = paused && _pauseCause == MetalRunPauseCause.Fault;

                return new MetalRunButtons
                {
                    CanStartRoll = _state == MetalRunState.Idle && !_stepBusy,
                    CanEndRoll = stopping || (started && !faulted && !_stepBusy),
                    CanTogglePause = (normalPaused || _state == MetalRunState.Running) &&
                                     !_stepBusy && !faulted && !_endPending,
                    PauseText = _state == MetalRunState.Running ? "暂停" : "继续",
                    EndRollText = faulted ? "需重启" :
                                  stopping ? "全部中断" :
                                  _endPending ? "取消结束" : "结束膜卷",
                    Faulted = faulted,
                    CanStepPrev = _host.IsSimulation && normalPaused && !faultPaused && !_stepBusy,
                    CanStepNext = _host.IsSimulation && normalPaused && !faultPaused && !_stepBusy,
                    StepBusy = _stepBusy,
                    CanEditRollName = (_state == MetalRunState.Idle || normalPaused) &&
                                      !_stepBusy && !faulted,
                    CanSwitchRoll = normalPaused && !faultPaused && !_stepBusy,
                };
            }
        }

        /// <summary>锁内调用：启动后台排空。调用前已关闭触发、状态为 Paused。</summary>
        private void StartStoppingLocked(ref bool notify)
        {
            _state = MetalRunState.Stopping;
            ClearPauseStateLocked();
            _endPending = false;
            _triggerClosed = true;
            _abortStop = false;
            _lastStopError = null;
            notify = true;

            StopDrainSession session = new StopDrainSession(_host, () => _abortStop, null);
            _stopTask = Task.Run(() => RunStopDrain(session));
        }

        /// <summary>后台排空线程。异常与失败都收敛到 Faulted/Idle，不把任务异常抛到线程池。</summary>
        private void RunStopDrain(StopDrainSession session)
        {
            StopDrainResult result;
            MetalRunPending last;
            string error;
            try
            {
                result = session.Run(out last, out error);
            }
            catch (Exception ex)
            {
                result = StopDrainResult.StopFailed;
                last = new MetalRunPending();
                error = "结束排空异常：" + ex.Message;
            }

            EndRollResult final;
            string reportedError;
            lock (_sync)
            {
                _stopTask = null;
                _abortStop = false;
                _endPending = false;
                _lastStopPending = last ?? new MetalRunPending();

                if (result == StopDrainResult.StopFailed)
                {
                    _state = MetalRunState.Faulted;
                    ClearPauseStateLocked();
                    _triggerClosed = true;
                    final = EndRollResult.Failed;
                }
                else if (result == StopDrainResult.DegradedToIdle)
                {
                    _state = MetalRunState.Idle;
                    ClearPauseStateLocked();
                    _triggerClosed = false;
                    final = EndRollResult.Failed;
                }
                else
                {
                    _state = MetalRunState.Idle;
                    ClearPauseStateLocked();
                    _triggerClosed = false;
                    final = result == StopDrainResult.TimedOut
                        ? EndRollResult.Failed
                        : EndRollResult.Completed;
                }

                // 用户主动“全部中断”是预期成功，不把会话提示当成错误弹窗
                reportedError = final == EndRollResult.Failed ? error : null;
                _lastStopError = reportedError;
            }

            RaiseStateChanged();

            Action<EndRollResult, string> handler = EndRollFinished;
            if (handler == null) return;
            try { handler(final, reportedError); }
            catch { }
        }

        /// <summary>锁内调用：失败回滚到 Idle。宿主回滚自身不再抛异常。</summary>
        private void RollbackLocked()
        {
            try { _host.RollbackStart(); }
            catch { }
            _state = MetalRunState.Idle;
            ClearPauseStateLocked();
            _triggerClosed = false;
            _endPending = false;
            _abortStop = false;
        }

        private void ClearPauseStateLocked()
        {
            _pauseCause = MetalRunPauseCause.None;
            _faultReason = null;
            _faultPauseActive = false;
        }

        private void RaiseStateChanged()
        {
            Action handler = StateChanged;
            if (handler == null) return;
            try { handler(); }
            catch { }
        }
    }
}
