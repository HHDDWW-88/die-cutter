namespace Frame_Core
{
    /// <summary>
    /// 设备侧失败策略的只读入口。宿主（Server）通过它订阅 FaultDetected 与执行 Reset，
    /// 不需要知道具体机型。
    /// </summary>
    public interface IFrameFailureObservable
    {
        FrameFailurePolicy FailurePolicy { get; }
        FailureSignalReporter FailureReporter { get; }
    }
}
