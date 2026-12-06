namespace Frame_MetalRun
{
    /// <summary>暂停原因。State 仍为 Paused；UI/调度靠它区分人工暂停与故障暂停。</summary>
    public enum MetalRunPauseCause
    {
        None = 0,
        Operator = 1,
        /// <summary>故障暂停：视觉挂起且帧入口已关闭，可人工继续或结束膜卷。</summary>
        Fault = 2,
    }
}
