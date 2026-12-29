namespace FrameCommunity
{
    /// <summary>
    /// 跨工程共享的仿真运行期临时标志。
    /// 这些是"本次运行"内由仿真监控界面实时切换的开关，不写配置、重启复位。
    /// 放在 FrameCommunity 是因为存图闸门所在的 Frame_Core 与仿真界面所在的
    /// Frame_Simulation 都引用它，避免上层工程反向依赖。
    /// </summary>
    public static class SimRuntimeFlags
    {
        /// <summary>
        /// 仿真模式下是否允许图片落盘。默认 false：仿真只验证流程，生产图不落盘，
        /// 防止长时间仿真撑爆磁盘。在仿真监控界面手动打开后，本次运行内仿真图片方可保存。
        /// 生产模式下此标志不参与判断（闸门只在仿真分支读取）。
        /// </summary>
        public static volatile bool AllowSaveInSimulation;
    }
}
