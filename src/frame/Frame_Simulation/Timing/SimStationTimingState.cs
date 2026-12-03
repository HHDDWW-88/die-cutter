namespace Frame_Simulation
{
    /// <summary>耗时点的判定状态，用于折线图逐点着色。</summary>
    public enum SimTimingVerdict
    {
        Ok = 0,
        Ng = 1,
        Review = 2,
    }

    /// <summary>
    /// 仿真界面显示的一路工位耗时快照。
    /// 由宿主把 Frame_Core 的计时结果映射成这个 DTO；仿真层不认识工位枚举。
    /// </summary>
    public sealed class SimStationTimingState
    {
        /// <summary>列标题，例如“上线扫”。</summary>
        public string Name;

        /// <summary>样本版本：不变则界面不需要重绘。</summary>
        public long Version;

        /// <summary>本次代际完成的帧数。</summary>
        public int Count;

        /// <summary>
        /// 是否显示"单站能力"。只有串行处理的工位（尺寸）才有意义；
        /// 线扫耗时包含流水线排队，1000/平均不再是工位能力。
        /// </summary>
        public bool ShowProcessingCapacity;

        /// <summary>最近若干帧的帧号，按完成顺序。</summary>
        public int[] FrameIds = new int[0];

        /// <summary>与 FrameIds 一一对应的端到端耗时（毫秒）。</summary>
        public double[] ElapsedMs = new double[0];

        /// <summary>与 FrameIds 一一对应的视觉处理耗时（毫秒，从视觉线程取图到结算）。</summary>
        public double[] ProcessElapsedMs = new double[0];

        /// <summary>与 FrameIds 一一对应的判定状态。</summary>
        public SimTimingVerdict[] Verdicts = new SimTimingVerdict[0];

        /// <summary>累计统计时长（毫秒）：首帧完成起点到最近一帧完成。</summary>
        public double DurationMs;

        public double LastMs;
        public double AvgMs;
        public double MinMs;
        public double MaxMs;

        public double ProcessLastMs;
        public double ProcessAvgMs;
        public double ProcessMinMs;
        public double ProcessMaxMs;
    }
}
