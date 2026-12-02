using HalconDotNet;
using System;
using System.Reflection;

namespace ViewROI
{
    /// <summary>把 RoiGeometry 与 ViewROI 的 ROI 对象互转，集中处理各 ROI 的字段差异。</summary>
    public static class RoiBinding
    {
        private const BindingFlags FieldFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InvokeFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        public static ROI CreateRoi(RoiGeometry geometry)
        {
            if (geometry == null) return null;

            switch (geometry.Shape)
            {
                case RoiShapeKind.Rectangle1:
                    return CreateRectangle1(geometry);
                case RoiShapeKind.Rectangle2:
                    return CreateRectangle2(geometry);
                case RoiShapeKind.Circle:
                    return CreateCircle(geometry);
                case RoiShapeKind.Line:
                    return CreateLine(geometry);
                case RoiShapeKind.CircularArc:
                    return CreateCircularArc(geometry);
                default:
                    return null;
            }
        }

        public static RoiGeometry ReadRoi(ROI roi)
        {
            if (roi == null) return null;

            HTuple data = roi.getModelData();
            if (data == null) return null;

            if (roi is ROIRectangle1)
            {
                if (data.Length < 4) return null;
                return new RoiGeometry
                {
                    Shape = RoiShapeKind.Rectangle1,
                    Row1 = data[0].D,
                    Col1 = data[1].D,
                    Row2 = data[2].D,
                    Col2 = data[3].D
                };
            }

            if (roi is ROIRectangle2)
            {
                if (data.Length < 5) return null;
                return new RoiGeometry
                {
                    Shape = RoiShapeKind.Rectangle2,
                    CenterRow = data[0].D,
                    CenterCol = data[1].D,
                    AngleDeg = RadToDeg(data[2].D),
                    Length1 = data[3].D,
                    Length2 = data[4].D,
                    PointCount = ((ROIRectangle2)roi).PointNum
                };
            }

            if (roi is ROICircle)
            {
                if (data.Length < 3) return null;
                return new RoiGeometry
                {
                    Shape = RoiShapeKind.Circle,
                    CenterRow = data[0].D,
                    CenterCol = data[1].D,
                    Radius = data[2].D
                };
            }

            if (roi is ROILine)
            {
                if (data.Length < 4) return null;
                return new RoiGeometry
                {
                    Shape = RoiShapeKind.Line,
                    Row1 = data[0].D,
                    Col1 = data[1].D,
                    Row2 = data[2].D,
                    Col2 = data[3].D
                };
            }

            if (roi is ROICircularArc)
            {
                if (data.Length < 5) return null;
                return new RoiGeometry
                {
                    Shape = RoiShapeKind.CircularArc,
                    CenterRow = data[0].D,
                    CenterCol = data[1].D,
                    Radius = data[2].D,
                    StartAngleDeg = RadToDeg(data[3].D),
                    ExtentAngleDeg = RadToDeg(data[4].D)
                };
            }

            return null;
        }

        /// <summary>把几何数据写回已有 ROI 对象，保持对象身份不变。</summary>
        public static void ApplyRoi(ROI roi, RoiGeometry g)
        {
            if (roi == null || g == null) return;

            if (roi is ROIRectangle1 && g.Shape == RoiShapeKind.Rectangle1)
            {
                SetField(roi, "row1", Math.Min(g.Row1, g.Row2));
                SetField(roi, "col1", Math.Min(g.Col1, g.Col2));
                SetField(roi, "row2", Math.Max(g.Row1, g.Row2));
                SetField(roi, "col2", Math.Max(g.Col1, g.Col2));
                SetField(roi, "midR", (g.Row1 + g.Row2) / 2.0);
                SetField(roi, "midC", (g.Col1 + g.Col2) / 2.0);
                return;
            }

            if (roi is ROIRectangle2 && g.Shape == RoiShapeKind.Rectangle2)
            {
                ROIRectangle2 r2 = (ROIRectangle2)roi;
                r2.midR = g.CenterRow;
                r2.midC = g.CenterCol;
                r2.phi = DegToRad(g.AngleDeg);
                r2.length1 = g.Length1;
                r2.length2 = g.Length2;
                if (g.PointCount > 0) r2.PointNum = g.PointCount;
                r2.updateHandlePos();
                return;
            }

            if (roi is ROICircle && g.Shape == RoiShapeKind.Circle)
            {
                SetField(roi, "midR", g.CenterRow);
                SetField(roi, "midC", g.CenterCol);
                SetField(roi, "radius", g.Radius);
                SetField(roi, "row1", g.CenterRow);
                SetField(roi, "col1", g.CenterCol + g.Radius);
                return;
            }

            if (roi is ROILine && g.Shape == RoiShapeKind.Line)
            {
                ((ROILine)roi).SetEndpoints(g.Row1, g.Col1, g.Row2, g.Col2);
                return;
            }

            if (roi is ROICircularArc && g.Shape == RoiShapeKind.CircularArc)
            {
                SetField(roi, "midR", g.CenterRow);
                SetField(roi, "midC", g.CenterCol);
                SetField(roi, "radius", g.Radius);
                SetField(roi, "sizeR", g.CenterRow);
                SetField(roi, "sizeC", g.CenterCol - g.Radius);
                SetField(roi, "startPhi", DegToRad(g.StartAngleDeg));
                SetField(roi, "extentPhi", DegToRad(g.ExtentAngleDeg));
                Invoke(roi, "determineArcHandles");
                Invoke(roi, "updateArrowHandle");
            }
        }

        private static ROI CreateRectangle1(RoiGeometry g)
        {
            ROIRectangle1 roi = new ROIRectangle1();
            roi.createROI((g.Col1 + g.Col2) / 2.0, (g.Row1 + g.Row2) / 2.0);
            ApplyRoi(roi, g);
            return roi;
        }

        private static ROI CreateRectangle2(RoiGeometry g)
        {
            ROIRectangle2 roi = new ROIRectangle2();
            roi.createROI(g.CenterCol, g.CenterRow);
            ApplyRoi(roi, g);
            return roi;
        }

        private static ROI CreateCircle(RoiGeometry g)
        {
            ROICircle roi = new ROICircle();
            roi.createROI(g.CenterCol, g.CenterRow);
            ApplyRoi(roi, g);
            return roi;
        }

        private static ROI CreateLine(RoiGeometry g)
        {
            ROILine roi = new ROILine();
            roi.createROI((g.Col1 + g.Col2) / 2.0, (g.Row1 + g.Row2) / 2.0);
            ApplyRoi(roi, g);
            return roi;
        }

        private static ROI CreateCircularArc(RoiGeometry g)
        {
            ROICircularArc roi = new ROICircularArc();
            roi.createROI(g.CenterCol, g.CenterRow);
            ApplyRoi(roi, g);
            return roi;
        }

        private static void SetField(object target, string name, double value)
        {
            FieldInfo field = target.GetType().GetField(name, FieldFlags);
            if (field != null) field.SetValue(target, value);
        }

        private static void Invoke(object target, string name)
        {
            MethodInfo method = target.GetType().GetMethod(name, InvokeFlags, null, Type.EmptyTypes, null);
            if (method != null) method.Invoke(target, null);
        }

        private static double DegToRad(double degrees)
        {
            return degrees * Math.PI / 180.0;
        }

        private static double RadToDeg(double radians)
        {
            return radians * 180.0 / Math.PI;
        }
    }
}
