namespace Frame_Core
{
    /// <summary>本帧最高优先级的失败类别。产品本身 NG 不进入这里。</summary>
    public enum FrameFailureKind
    {
        None = 0,
        /// <summary>必需模块执行失败（涂布/边缘破损/AT漏金属/并行检测分支）。</summary>
        RequiredModule = 1,
        /// <summary>配置无效（矩阵缺失/无效等）。</summary>
        ConfigInvalid = 2,
        /// <summary>流程内捕获的异常。</summary>
        FlowException = 3,
    }

    /// <summary>
    /// 一次 ExecuteProcess 的结果。NoWork = 没取到图；Success = 处理了一帧且无应熔断失败；
    /// Failure = 处理了一帧且至少一个高置信失败。产品 NG/无料不算 Failure。
    /// </summary>
    public struct FrameOutcome
    {
        public bool Worked;
        public FrameFailureKind Failure;
        public string Reason;
        public bool IsStep;

        public bool IsFailure
        {
            get { return Failure != FrameFailureKind.None; }
        }

        public bool IsNoWork
        {
            get { return !Worked && Failure == FrameFailureKind.None; }
        }
    }

    /// <summary>
    /// 每帧结果的来源抽象。失败策略只依赖它，不依赖 ProcessServices 的完整装配；
    /// 测试 harness 可以用假来源验证计数与熔断规则。
    /// </summary>
    public interface IFrameOutcomeSource
    {
        int ProcessId { get; }
        string ProcessName { get; }
    }
}
