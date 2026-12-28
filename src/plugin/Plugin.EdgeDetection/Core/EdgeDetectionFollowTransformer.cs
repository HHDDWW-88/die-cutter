using FrameCommunity.公共类;
using Plugin.EdgeDetection.Models;
using System;

namespace Plugin.EdgeDetection.Core
{
    public sealed class EdgeDetectionFollowTransformer
    {
        private readonly EdgeDetectionParams parameters;

        public EdgeDetectionFollowTransformer(EdgeDetectionParams parameters)
        {
            this.parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
        }

        public void TransformPoint(double row, double col, out double outRow, out double outCol)
        {
            if (!parameters.EnablePositionFollow)
            {
                outRow = row;
                outCol = col;
                return;
            }

            double angle = (parameters.CurrentAngle - parameters.BaseAngle) * Math.PI / 180.0;
            double dr = row - parameters.BaseRow;
            double dc = col - parameters.BaseCol;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            outRow = parameters.CurrentRow + dr * cos - dc * sin;
            outCol = parameters.CurrentCol + dr * sin + dc * cos;
        }


        public RoiParam TransformRoi(RoiParam roi)
        {
            if (roi.Shape == RoiShapeType.Rectangle1)
            {
                return TransformRect(roi);
            }

            TransformPoint(roi.CenterRow, roi.CenterCol, out double centerRow, out double centerCol);
            RoiParam result = roi.Clone();
            result.CenterRow = centerRow;
            result.CenterCol = centerCol;
            if (parameters.EnablePositionFollow && roi.Shape == RoiShapeType.Rectangle2)
            {
                result.Angle = roi.Angle + (parameters.CurrentAngle - parameters.BaseAngle) * Math.PI / 180.0;
            }
            return result;
        }
        /// <summary>
        /// 局部检测 ROI 的实际检测矩形：先做位置跟随变换，再叠加四向偏移并规范上下/左右顺序，
        /// 与引擎 BuildDomain 使用同一套几何计算，供界面叠加层复用。
        /// </summary>
        public RoiParam TransformLocalRect(RoiParam raw)
        {
            RoiParam roi = TransformRect(raw);
            double row1 = roi.Row1 + raw.TopOffsetRow;
            double row2 = roi.Row2 + raw.BottomOffsetRow;
            double col1 = roi.Col1 + raw.LeftOffsetCol;
            double col2 = roi.Col2 + raw.RightOffsetCol;
            roi.Row1 = Math.Min(row1, row2);
            roi.Row2 = Math.Max(row1, row2);
            roi.Col1 = Math.Min(col1, col2);
            roi.Col2 = Math.Max(col1, col2);
            return roi;
        }

        public RoiParam TransformRect(RoiParam roi)
        {
            TransformPoint(roi.Row1, roi.Col1, out double r1, out double c1);
            TransformPoint(roi.Row1, roi.Col2, out double r2, out double c2);
            TransformPoint(roi.Row2, roi.Col1, out double r3, out double c3);
            TransformPoint(roi.Row2, roi.Col2, out double r4, out double c4);
            return new RoiParam
            {
                Enabled = roi.Enabled,
                Index = roi.Index,
                Name = roi.Name,
                Shape = roi.Shape,
                Row1 = Math.Min(Math.Min(r1, r2), Math.Min(r3, r4)),
                Row2 = Math.Max(Math.Max(r1, r2), Math.Max(r3, r4)),
                Col1 = Math.Min(Math.Min(c1, c2), Math.Min(c3, c4)),
                Col2 = Math.Max(Math.Max(c1, c2), Math.Max(c3, c4))
            };
        }
    }
}


