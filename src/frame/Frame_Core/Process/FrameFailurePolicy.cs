using System;
using System.Collections.Generic;

namespace Frame_Core
{
    public interface IFrameOutcomeSink
    {
        void OnFrameOutcome(IFrameOutcomeSource source, FrameOutcome outcome);
    }

    /// <summary>达到阈值时发出的一次故障信号。IsStep 为 true 时不发信号。</summary>
    public sealed class FrameFaultSignal
    {
        public FrameFailureKind Kind;
        public int ProcessId;
        public string ProcessName;
        public string Reason;
        public int Consecutive;
        public bool IsStep;
    }

    public sealed class FrameFailurePolicyOptions
    {
        /// <summary>配置无效连续帧数。真机空矩阵约 3 帧（240 片/分约 0.75s）触发。</summary>
        public int ConfigInvalidThreshold = 3;
        public int RequiredModuleThreshold = 3;
        public int FlowExceptionThreshold = 3;
        /// <summary>失败类别交替时的兜底：连续总失败达到该值也触发。</summary>
        public int AnyKindSafetyThreshold = 6;
    }

    /// <summary>
    /// 每帧结果的连续失败策略。NoWork 不改变计数（解决空轮询清零）；
    /// Success 只清该流程的连续计数；Failure 按类别累计，达到阈值后每个流程每轮只报一次。
    /// 策略只负责“判定/发信号”，暂停动作由控制器执行。
    /// </summary>
    public sealed class FrameFailurePolicy : IFrameOutcomeSink
    {
        private sealed class SourceState
        {
            public int Total;
            public int ConfigInvalid;
            public int RequiredModule;
            public int FlowException;
            public bool Latched;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<IFrameOutcomeSource, SourceState> _states =
            new Dictionary<IFrameOutcomeSource, SourceState>();
        private readonly FrameFailurePolicyOptions _options;

        public FrameFailurePolicy(FrameFailurePolicyOptions options = null)
        {
            _options = options ?? new FrameFailurePolicyOptions();
        }

        /// <summary>在流程线程触发；订阅者必须快速、非阻塞，异常不能反向打断流程。</summary>
        public event Action<FrameFaultSignal> FaultDetected;

        /// <summary>重建流程清单前清空 source 表；RegisterSource 随后逐个登记。</summary>
        public void BeginRegistration()
        {
            lock (_sync) { _states.Clear(); }
        }

        public void RegisterSource(IFrameOutcomeSource service)
        {
            if (service == null) return;
            lock (_sync)
            {
                if (!_states.ContainsKey(service)) _states[service] = new SourceState();
            }
        }

        /// <summary>开始/继续/换卷/清场：清空计数与 latch，重新武装。</summary>
        public void Reset()
        {
            lock (_sync) { _states.Clear(); }
        }

        public void OnFrameOutcome(IFrameOutcomeSource source, FrameOutcome outcome)
        {
            if (source == null || outcome.IsNoWork) return;

            FrameFaultSignal signal = null;
            lock (_sync)
            {
                SourceState state;
                if (!_states.TryGetValue(source, out state))
                {
                    state = new SourceState();
                    _states[source] = state;
                }

                if (!outcome.IsFailure)
                {
                    state.Total = 0;
                    state.ConfigInvalid = 0;
                    state.RequiredModule = 0;
                    state.FlowException = 0;
                    return;
                }

                state.Total++;
                IncrementKind(state, outcome.Failure);

                // 单步只计数，不触发整线暂停：线已人工暂停，失败由 StepOnce 返回值和告警体现。
                if (outcome.IsStep || state.Latched) return;

                int threshold = ThresholdOf(outcome.Failure);
                int kindCount = KindCountOf(state, outcome.Failure);
                bool trigger = kindCount >= threshold || state.Total >= _options.AnyKindSafetyThreshold;
                if (!trigger) return;

                state.Latched = true;
                signal = new FrameFaultSignal
                {
                    Kind = outcome.Failure,
                    ProcessId = source.ProcessId,
                    ProcessName = source.ProcessName,
                    Reason = string.IsNullOrEmpty(outcome.Reason)
                        ? outcome.Failure.ToString()
                        : outcome.Reason,
                    Consecutive = Math.Max(kindCount, state.Total),
                    IsStep = outcome.IsStep,
                };
            }

            // 锁外触发，订阅者异常不能影响本帧流程。
            Action<FrameFaultSignal> handler = FaultDetected;
            if (handler != null && signal != null)
            {
                try { handler(signal); } catch { }
            }
        }

        private void IncrementKind(SourceState state, FrameFailureKind kind)
        {
            switch (kind)
            {
                case FrameFailureKind.ConfigInvalid:
                    state.ConfigInvalid++;
                    state.RequiredModule = 0;
                    state.FlowException = 0;
                    break;
                case FrameFailureKind.RequiredModule:
                    state.RequiredModule++;
                    state.ConfigInvalid = 0;
                    state.FlowException = 0;
                    break;
                case FrameFailureKind.FlowException:
                    state.FlowException++;
                    state.ConfigInvalid = 0;
                    state.RequiredModule = 0;
                    break;
            }
        }

        private int KindCountOf(SourceState state, FrameFailureKind kind)
        {
            switch (kind)
            {
                case FrameFailureKind.ConfigInvalid: return state.ConfigInvalid;
                case FrameFailureKind.RequiredModule: return state.RequiredModule;
                case FrameFailureKind.FlowException: return state.FlowException;
                default: return 0;
            }
        }

        private int ThresholdOf(FrameFailureKind kind)
        {
            switch (kind)
            {
                case FrameFailureKind.ConfigInvalid: return _options.ConfigInvalidThreshold;
                case FrameFailureKind.RequiredModule: return _options.RequiredModuleThreshold;
                case FrameFailureKind.FlowException: return _options.FlowExceptionThreshold;
                default: return int.MaxValue;
            }
        }
    }
}
