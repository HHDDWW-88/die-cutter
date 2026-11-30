using System;
using ViewROI;

namespace RoiGeometryHarness
{
    /// <summary>
    /// RoiGeometry 与 ViewROI 对象互转的确定性冒烟测试。
    /// 覆盖 Rectangle1、Rectangle2、Circle、Line、CircularArc 五种形状。
    /// </summary>
    internal static class Program
    {
        private const double Tolerance = 1e-6;
        private static int failures;

        private static int Main()
        {
            CheckRectangle1();
            CheckRectangle2();
            CheckCircle();
            CheckLine();
            CheckCircularArc();

            Console.WriteLine(failures == 0 ? "ALL PASS" : "FAILURES: " + failures);
            return failures == 0 ? 0 : 1;
        }

        private static void CheckRectangle1()
        {
            RoiGeometry input = new RoiGeometry
            {
                Shape = RoiShapeKind.Rectangle1,
                Row1 = 10,
                Col1 = 20,
                Row2 = 110,
                Col2 = 220
            };
            RoiGeometry output = RoundTrip(input);
            Check("Rectangle1",
                output != null
                && Near(output.Row1, 10) && Near(output.Col1, 20)
                && Near(output.Row2, 110) && Near(output.Col2, 220));
        }

        private static void CheckRectangle2()
        {
            RoiGeometry input = new RoiGeometry
            {
                Shape = RoiShapeKind.Rectangle2,
                CenterRow = 100,
                CenterCol = 200,
                AngleDeg = 30,
                Length1 = 40,
                Length2 = 10
            };
            RoiGeometry output = RoundTrip(input);
            Check("Rectangle2",
                output != null
                && Near(output.CenterRow, 100) && Near(output.CenterCol, 200)
                && Near(output.AngleDeg, 30) && Near(output.Length1, 40) && Near(output.Length2, 10));
        }

        private static void CheckCircle()
        {
            RoiGeometry input = new RoiGeometry
            {
                Shape = RoiShapeKind.Circle,
                CenterRow = 100,
                CenterCol = 200,
                Radius = 35
            };
            RoiGeometry output = RoundTrip(input);
            Check("Circle",
                output != null
                && Near(output.CenterRow, 100) && Near(output.CenterCol, 200) && Near(output.Radius, 35));
        }

        private static void CheckLine()
        {
            RoiGeometry input = new RoiGeometry
            {
                Shape = RoiShapeKind.Line,
                Row1 = 10,
                Col1 = 20,
                Row2 = 110,
                Col2 = 220
            };
            RoiGeometry output = RoundTrip(input);
            Check("Line",
                output != null
                && Near(output.Row1, 10) && Near(output.Col1, 20)
                && Near(output.Row2, 110) && Near(output.Col2, 220));
        }

        private static void CheckCircularArc()
        {
            RoiGeometry input = new RoiGeometry
            {
                Shape = RoiShapeKind.CircularArc,
                CenterRow = 100,
                CenterCol = 200,
                Radius = 50,
                StartAngleDeg = 30,
                ExtentAngleDeg = 120
            };
            RoiGeometry output = RoundTrip(input);
            Check("CircularArc",
                output != null
                && Near(output.CenterRow, 100) && Near(output.CenterCol, 200)
                && Near(output.Radius, 50)
                && Near(output.StartAngleDeg, 30) && Near(output.ExtentAngleDeg, 120));
        }

        private static RoiGeometry RoundTrip(RoiGeometry input)
        {
            ROI roi = RoiBinding.CreateRoi(input);
            return RoiBinding.ReadRoi(roi);
        }

        private static bool Near(double actual, double expected)
        {
            return Math.Abs(actual - expected) <= Tolerance;
        }

        private static void Check(string name, bool ok)
        {
            Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
            if (!ok) failures++;
        }
    }
}
