using System;
using System.Collections.Generic;

namespace Frame_Core.业务参数类
{
    /// <summary>标定矩阵完整性结果。</summary>
    public enum MatrixIntegrity
    {
        Valid = 0,
        Missing = 1,
        Invalid = 2,
    }

    /// <summary>
    /// 棋盘格像素↔物理矩阵的纯逻辑校验。
    ///
    /// 与插件 CACRunCalibrationEngine.HasMatrixData 同口径：两个方向各 6 个有限值。
    /// 宿主与开始前校验都用这里，禁止依赖 m_bHasValidMatrix（序列化输出字段，可能过期）。
    /// </summary>
    public static class CalibrationMatrixValidator
    {
        public const int RequiredCount = 6;

        public static MatrixIntegrity Check(IList<double> pixelToBoard, IList<double> boardToPixel, out string reason)
        {
            if (!IsComplete(pixelToBoard))
            {
                reason = $"像素→棋盘矩阵不完整（需要 {RequiredCount} 个值，实际 {CountOf(pixelToBoard)} 个）";
                return MatrixIntegrity.Missing;
            }
            if (!IsComplete(boardToPixel))
            {
                reason = $"棋盘→像素矩阵不完整（需要 {RequiredCount} 个值，实际 {CountOf(boardToPixel)} 个）";
                return MatrixIntegrity.Missing;
            }
            if (!IsFinite(pixelToBoard))
            {
                reason = "像素→棋盘矩阵包含 NaN/Infinity";
                return MatrixIntegrity.Invalid;
            }
            if (!IsFinite(boardToPixel))
            {
                reason = "棋盘→像素矩阵包含 NaN/Infinity";
                return MatrixIntegrity.Invalid;
            }

            reason = "矩阵有效";
            return MatrixIntegrity.Valid;
        }

        public static bool IsComplete(IList<double> matrix)
        {
            return matrix != null && matrix.Count == RequiredCount;
        }

        public static bool IsFinite(IList<double> matrix)
        {
            if (matrix == null) return false;
            for (int i = 0; i < matrix.Count; i++)
            {
                double value = matrix[i];
                if (double.IsNaN(value) || double.IsInfinity(value)) return false;
            }
            return true;
        }

        private static int CountOf(IList<double> matrix)
        {
            return matrix == null ? 0 : matrix.Count;
        }
    }
}
