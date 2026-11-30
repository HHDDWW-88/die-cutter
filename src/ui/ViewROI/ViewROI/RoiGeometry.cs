using System;

namespace ViewROI
{
    /// <summary>统一 ROI 形状。与现有各插件的形状枚举通过适配器映射。</summary>
    public enum RoiShapeKind
    {
        Rectangle1 = 0,
        Rectangle2 = 1,
        Circle = 2,
        Line = 3,
        CircularArc = 4
    }

    /// <summary>
    /// 统一 ROI 几何数据。只做数据承载，不参与序列化，不依赖业务参数模型。
    /// Rectangle2 的 Length1/Length2 为半长，与 ViewROI 内部语义一致。
    /// </summary>
    public sealed class RoiGeometry
    {
        public RoiShapeKind Shape = RoiShapeKind.Rectangle1;

        public double Row1;
        public double Col1;
        public double Row2;
        public double Col2;

        public double CenterRow;
        public double CenterCol;
        public double AngleDeg;

        public double Length1 = 50;
        public double Length2 = 20;
        public double Radius = 30;
        public int PointCount;

        public double StartAngleDeg;
        public double ExtentAngleDeg;

        public double TopOffsetRow;
        public double BottomOffsetRow;
        public double LeftOffsetCol;
        public double RightOffsetCol;
    }
}
