using Frame_Core.业务参数类;
using Frame_Core.pluginParams;

namespace Frame_Core.业务类
{
    /// <summary>棋盘格坐标转换的前置状态。</summary>
    public enum BoardCalibrationStatus
    {
        /// <summary>模块或参数缺失：保持像素域，不算失败。</summary>
        Missing = 0,
        /// <summary>模块被禁用：显式跳过转换，避免拿到上次残留的输出。</summary>
        Disabled = 1,
        /// <summary>矩阵缺失或非有限值：属于配置无效，应触发快速失败。</summary>
        Invalid = 2,
        /// <summary>矩阵有效，可做转换。</summary>
        Valid = 3,
    }

    public struct BoardCalibrationCheck
    {
        public BoardCalibrationStatus Status;
        public string Reason;
        public bool CanConvert;
    }

    /// <summary>
    /// 尺寸流程进入逐坐标转换前的唯一检查点。
    ///
    /// 不在每个坐标上调用插件：矩阵无效时每帧几十次 ExecuteObj 会产生大量无效日志与
    /// 插件调用。这里每帧只判一次，失败后由调用方 ForceNg 并跳过整段转换。
    /// </summary>
    public static class BoardCalibrationGuard
    {
        public static BoardCalibrationCheck Check(IPlugin plugin, ParamsCACRunCalibration param)
        {
            if (plugin == null || param == null)
            {
                return new BoardCalibrationCheck
                {
                    Status = BoardCalibrationStatus.Missing,
                    Reason = "标定模块缺失或参数为空，坐标保持像素值",
                    CanConvert = false,
                };
            }

            if (!param.m_bIsEnable)
            {
                return new BoardCalibrationCheck
                {
                    Status = BoardCalibrationStatus.Disabled,
                    Reason = "标定模块已禁用，坐标保持像素值",
                    CanConvert = false,
                };
            }

            string reason;
            MatrixIntegrity integrity = CalibrationMatrixValidator.Check(
                param.m_lPixelToBoardMatrix, param.m_lBoardToPixelMatrix, out reason);

            if (integrity == MatrixIntegrity.Valid)
            {
                return new BoardCalibrationCheck
                {
                    Status = BoardCalibrationStatus.Valid,
                    Reason = reason,
                    CanConvert = true,
                };
            }

            return new BoardCalibrationCheck
            {
                Status = BoardCalibrationStatus.Invalid,
                Reason = reason,
                CanConvert = false,
            };
        }
    }
}
