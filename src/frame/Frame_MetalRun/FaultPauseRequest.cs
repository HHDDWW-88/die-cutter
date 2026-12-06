namespace Frame_MetalRun
{
    /// <summary>
    /// 流程线程发来的故障暂停请求。Frame_MetalRun 不引用 Frame_Core，
    /// 因此类别/原因都用基础类型传递。
    /// </summary>
    public sealed class FaultPauseRequest
    {
        public string Kind;
        public int ProcessId;
        public string ProcessName;
        public string Reason;
        public bool IsStep;
    }
}
