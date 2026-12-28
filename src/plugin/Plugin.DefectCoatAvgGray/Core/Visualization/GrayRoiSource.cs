using System;

namespace Plugin.DefectCoatAvgGray.Core.Visualization
{
    /// <summary>
    /// 图像像素坐标下的 ROI 或屏蔽矩形，四坐标与 Rectangle1 参数含义一致。
    /// 纯数据结构，不依赖 HALCON/WPF，便于算法自检直接使用。
    /// </summary>
    public struct RoiRect
    {
        public double Row1;
        public double Col1;
        public double Row2;
        public double Col2;

        public RoiRect(double row1, double col1, double row2, double col2)
        {
            Row1 = row1;
            Col1 = col1;
            Row2 = row2;
            Col2 = col2;
        }
    }

    /// <summary>
    /// 已裁剪检测 ROI 的原始灰度缓冲，行优先排列。
    /// 8 位图走 GrayBytes（1 字节/像素，避免扩成 float 占 4 倍内存）；非 8 位图走 Gray（float）。
    /// 两者至少有一个且长度不小于 Width*Height；坐标 Row0/Col0 为该 ROI 在整图中的左上角像素。
    /// </summary>
    public sealed class GrayRoiSource
    {
        public int Row0 { get; set; }
        public int Col0 { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public float[] Gray { get; set; }
        public byte[] GrayBytes { get; set; }
    }
}
