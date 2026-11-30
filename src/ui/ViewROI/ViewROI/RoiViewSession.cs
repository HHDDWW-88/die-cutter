using HalconDotNet;
using System;
using System.Globalization;
using System.Windows.Forms;

namespace ViewROI
{
    /// <summary>
    /// ROI 视图会话：统一封装 HWindowControl、HWndCtrl、ROIController 的创建、显示、重绘与释放。
    /// 插件只保留自己的 ROI 角色与叠加层逻辑，不再各自复制窗口接线代码。
    /// </summary>
    public sealed class RoiViewSession : IDisposable
    {
        private readonly HWindowControl window;
        private readonly HWndCtrl viewCtrl;
        private readonly ROIController roiController;
        private HObject image;
        private HImage displayImage;
        private readonly HWndCtrl.ReDrawDelegate redrawHandler;
        private readonly IconicDelegate roiChangedHandler;
        private bool disposed;

        public event Action<int> RoiChanged;
        public event Action Redraw;

        public RoiViewSession(HWindowControl windowControl, bool enableRoi)
        {
            window = windowControl ?? throw new ArgumentNullException(nameof(windowControl));
            roiController = new ROIController();
            viewCtrl = new HWndCtrl(window);
            // 把 ROIController 交给 HWndCtrl 管理，ViewROI 内部负责拖动、缩放、ROI 激活。
            viewCtrl.useROIController(roiController);
            viewCtrl.setDispLevel(HWndCtrl.MODE_INCLUDE_ROI);
            viewCtrl.setViewState(HWndCtrl.MODE_VIEW_MOVE);
            viewCtrl.bl_RoiOperateFlag = enableRoi;
            roiController.setDrawColor("yellow", "red", "gray");
            redrawHandler = OnViewRoiRedraw;
            roiChangedHandler = OnViewRoiChanged;
            viewCtrl.ReDrawEvent += redrawHandler;
            viewCtrl.ho_Image?.Dispose();
            viewCtrl.ho_Image_Changed?.Dispose();
            viewCtrl.ho_Image = null;
            viewCtrl.ho_Image_Changed = null;
            roiController.NotifyRCObserver += roiChangedHandler;
        }

        public HWindow HalconWindow { get { return window.HalconWindow; } }
        public HWindowControl WindowControl { get { return window; } }
        public HWndCtrl ViewCtrl { get { return viewCtrl; } }
        public ROIController RoiController { get { return roiController; } }

        public void SetRoiOperate(bool enabled)
        {
            if (disposed) return;
            viewCtrl.bl_RoiOperateFlag = enabled;
            Repaint();
        }

        /// <summary>
        /// 显示图像。必须把 HObject 转成 HImage 再 addIconicVar，ViewROI 才能正确计算宽高与自适应范围。
        /// </summary>
        public void ShowImage(HObject hoImage, bool fit)
        {
            if (disposed) return;
            image = hoImage;

            if (fit)
            {
                ResetAndFitImage();
                return;
            }

            RefreshDisplayImage();
            if (displayImage == null || !displayImage.IsInitialized()) return;

            viewCtrl.addIconicVar(displayImage);
            viewCtrl.repaint();
        }

        public void FitImage()
        {
            if (disposed) return;
            if (image != null && image.IsInitialized())
            {
                ResetAndFitImage();
                return;
            }

            ForceWindowSizeRefresh();
            viewCtrl.resetAll();
            viewCtrl.repaint();
        }

        public void ClearRoi()
        {
            if (disposed) return;
            roiController.reset();
            viewCtrl.repaint();
        }

        public void Repaint()
        {
            if (disposed) return;
            viewCtrl.repaint();
        }

        public bool TryGetActiveBounds(out double row1, out double col1, out double row2, out double col2)
        {
            row1 = col1 = row2 = col2 = 0;
            ROI roi = roiController.getActiveROI();
            if (roi == null && roiController.ROIList.Count > 0) roi = roiController.ROIList[0] as ROI;
            if (roi == null) return false;

            HTuple data = roi.getModelData();
            if (data == null || data.Length < 4) return false;
            row1 = data[0].D;
            col1 = data[1].D;
            row2 = data[2].D;
            col2 = data[3].D;
            return true;
        }

        /// <summary>读取当前鼠标位置的图像坐标与灰度值，用于状态栏显示。</summary>
        public string GetMouseText(HMouseEventArgs e)
        {
            if (image == null || !image.IsInitialized()) return "Row:-  Col:-  Gray:-";
            try
            {
                int row = (int)Math.Round(e.Y);
                int col = (int)Math.Round(e.X);
                HOperatorSet.GetImageSize(image, out HTuple width, out HTuple height);
                if (row < 0 || col < 0 || row >= height.I || col >= width.I) return "Row:-  Col:-  Gray:-";

                HObject readImage = image;
                HObject channel = null;
                try
                {
                    HOperatorSet.CountChannels(image, out HTuple channels);
                    if (channels.I > 1)
                    {
                        HOperatorSet.AccessChannel(image, out channel, 1);
                        readImage = channel;
                    }

                    HOperatorSet.GetGrayval(readImage, row, col, out HTuple gray);
                    return string.Format(CultureInfo.InvariantCulture, "Row:{0}  Col:{1}  Gray:{2}", row, col, gray.ToString());
                }
                finally
                {
                    channel?.Dispose();
                }
            }
            catch
            {
                return "Row:-  Col:-  Gray:-";
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;

            try
            {
                if (redrawHandler != null) viewCtrl.ReDrawEvent -= redrawHandler;
                if (roiChangedHandler != null) roiController.NotifyRCObserver -= roiChangedHandler;
            }
            catch { }

            try { roiController.reset(); } catch { }
            try
            {
                viewCtrl.ho_Image = null;
                viewCtrl.ho_Image_Changed = null;
            }
            catch { }

            displayImage?.Dispose();
            displayImage = null;
            image = null;
            RoiChanged = null;
            Redraw = null;
        }

        private void ResetAndFitImage()
        {
            ForceWindowSizeRefresh();
            RefreshDisplayImage();
            if (displayImage == null || !displayImage.IsInitialized()) return;

            viewCtrl.resetAll();
            viewCtrl.resetflag = true;
            viewCtrl.addIconicVar(displayImage);
            viewCtrl.repaint();
        }

        private void RefreshDisplayImage()
        {
            displayImage?.Dispose();
            displayImage = null;
            if (image == null || !image.IsInitialized()) return;

            HObject displaySource = image;
            HObject grayImage = null;

            try
            {
                HOperatorSet.CountChannels(image, out HTuple channels);
                if (channels.I > 1)
                {
                    HOperatorSet.Rgb1ToGray(image, out grayImage);
                    displaySource = grayImage;
                }

                HOperatorSet.GetImagePointer1(displaySource, out HTuple pointer, out HTuple type, out HTuple width, out HTuple height);
                displayImage = new HImage();
                displayImage.GenImage1(type, width, height, pointer);
            }
            finally
            {
                grayImage?.Dispose();
            }
        }

        private void ForceWindowSizeRefresh()
        {
            window.Parent?.Refresh();
            window.Refresh();
            Application.DoEvents();
        }

        private void OnViewRoiRedraw()
        {
            Redraw?.Invoke();
        }

        private void OnViewRoiChanged(int value)
        {
            RoiChanged?.Invoke(value);
        }
    }
}
