using HalconDotNet;
using System;
using System.Windows.Forms;
using ViewROI;

namespace Plugin.CACRunCalibration.Services
{
    /// <summary>
    /// CACRunCalibration 的 ROI 显示适配器：薄封装 RoiViewSession，保留原有公开 API。
    /// </summary>
    public sealed class HalconViewRoiAdapter : IDisposable
    {
        private readonly RoiViewSession session;

        public HalconViewRoiAdapter(HWindowControl windowControl, bool enableRoi)
        {
            // A 类插件沿用旧版 != null 语义：有待建 ROI 时点击创建，否则选择/拖动。
            session = new RoiViewSession(windowControl, enableRoi);
        }

        public event Action<int> RoiChanged
        {
            add { session.RoiChanged += value; }
            remove { session.RoiChanged -= value; }
        }

        public event Action Redraw
        {
            add { session.Redraw += value; }
            remove { session.Redraw -= value; }
        }

        public HWindow HalconWindow { get { return session.HalconWindow; } }
        public HWndCtrl ViewCtrl { get { return session.ViewCtrl; } }
        public ROIController RoiController { get { return session.RoiController; } }

        public void SetRoiOperate(bool enabled)
        {
            session.SetRoiOperate(enabled);
        }

        public void ShowImage(HObject hoImage, bool fit)
        {
            session.ShowImage(hoImage, fit);
        }

        public void FitImage()
        {
            session.FitImage();
        }

        public void ClearRoi()
        {
            session.ClearRoi();
        }

        public void Repaint()
        {
            session.Repaint();
        }

        public string GetMouseText(HMouseEventArgs e)
        {
            return session.GetMouseText(e);
        }

        /// <summary>创建或刷新一个矩形 ROI。</summary>
        public void EnsureRectangleRoi(double row1, double col1, double row2, double col2)
        {
            session.RoiController.reset();
            RoiGeometry geometry = new RoiGeometry
            {
                Shape = RoiShapeKind.Rectangle1,
                Row1 = Math.Min(row1, row2),
                Col1 = Math.Min(col1, col2),
                Row2 = Math.Max(row1, row2),
                Col2 = Math.Max(col1, col2)
            };
            ROI roi = RoiBinding.CreateRoi(geometry);
            session.RoiController.ROIList.Add(roi);
            session.RoiController.activeROIidx = 0;
            session.Repaint();
        }

        /// <summary>读取当前激活矩形 ROI 的 Row1/Col1/Row2/Col2。</summary>
        public bool TryGetRectangleRoi(out double row1, out double col1, out double row2, out double col2)
        {
            row1 = col1 = row2 = col2 = 0;

            ROI roi = session.RoiController.getActiveROI();
            if (roi == null && session.RoiController.ROIList.Count > 0)
                roi = session.RoiController.ROIList[0] as ROI;
            if (roi == null) return false;

            RoiGeometry geometry = RoiBinding.ReadRoi(roi);
            if (geometry == null || geometry.Shape != RoiShapeKind.Rectangle1) return false;

            row1 = geometry.Row1;
            col1 = geometry.Col1;
            row2 = geometry.Row2;
            col2 = geometry.Col2;
            return true;
        }

        public void Dispose()
        {
            session.Dispose();
        }

    }
}
