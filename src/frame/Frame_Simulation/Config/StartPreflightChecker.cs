using System.Collections.Generic;

namespace Frame_Simulation.Config
{
    /// <summary>矩阵完整性（由宿主用 Frame_Core 的 CalibrationMatrixValidator 预判后传入）。</summary>
    public enum MatrixCheckIntegrity
    {
        Valid = 0,
        Missing = 1,
        Invalid = 2,
    }

    /// <summary>一个“棋盘格标定”模块的只读快照。</summary>
    public sealed class CalibrationMatrixCheckItem
    {
        public int ProcessId;
        public string ProcessName;
        public string ModuleName;
        public bool Enabled;
        public MatrixCheckIntegrity Integrity;
        public string Reason;
    }

    public sealed class StartPreflightInput
    {
        public List<CalibrationMatrixCheckItem> Matrices;
        public List<SimCameraCheckItem> Cameras;
        /// <summary>true=开始生产前（阻断）；false=启动提示（降为警告）。</summary>
        public bool ForStart;
    }

    /// <summary>
    /// 开始生产前的纯逻辑校验：矩阵完整性 + 仿真图片规则。
    /// 不引用 Frame_Core/DevMgmt，宿主负责把参数快照映射进来。
    /// </summary>
    public static class StartPreflightChecker
    {
        public static SimCheckResult Check(StartPreflightInput input)
        {
            SimCheckResult result = new SimCheckResult();
            if (input == null) return result;

            if (input.Matrices != null)
            {
                foreach (CalibrationMatrixCheckItem item in input.Matrices)
                {
                    if (item == null || !item.Enabled) continue;
                    if (item.Integrity == MatrixCheckIntegrity.Valid) continue;

                    string module = string.IsNullOrEmpty(item.ModuleName) ? "棋盘格标定" : item.ModuleName;
                    string process = string.IsNullOrEmpty(item.ProcessName)
                        ? ("流程 " + item.ProcessId)
                        : item.ProcessName;

                    result.Add(input.ForStart ? SimCheckLevel.Blocking : SimCheckLevel.Warning,
                        process + " / " + module,
                        (string.IsNullOrEmpty(item.Reason) ? "矩阵缺失或无效" : item.Reason) +
                        "；请在插件界面生成矩阵并保存参数。");
                }
            }

            if (input.Cameras != null)
            {
                SimCheckInput cameras = new SimCheckInput { Cameras = input.Cameras };
                SimImageRules.CheckCameras(cameras, result, input.ForStart);
            }

            return result;
        }
    }
}
