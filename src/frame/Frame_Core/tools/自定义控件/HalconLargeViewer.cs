using System;
using System.Drawing;
using System.Windows.Forms;
using HalconDotNet;
using ViewROI2;

namespace Frame_Core
{
    /// <summary>
    /// 查看大图的唯一覆盖层：无边框黑底盖住宿主窗体客户区，图片按 80% 等比居中，点图片外任意区域关闭。
    /// 点击时先克隆源图，克隆图归本类所有，关闭/换图/宿主关闭时释放；源图仍归调用方与流水线释放。
    /// 窗体与 HWindowControl 只建一次：反复新建 Halcon 窗口会在多次点击后黑屏。
    /// </summary>
    public static class HalconLargeViewer
    {
        private static Form overlayForm;
        private static HWindowControl overlayWindow;
        private static HWndCtrl overlayCtrl;
        private static HObject overlayImage;

        // 大图内双击恢复适应：手工判定两次左键按下（间隔与位移用系统双击阈值）
        private static bool hasLastDown;
        private static int lastDownTick;
        private static Point lastDownPoint;

        private static int overlayImageWidth;
        private static int overlayImageHeight;

        // 缩小后图片缩在控件内：拖过（平移）不算点击，未拖动的左键抬起落在图外就关闭
        private static bool mouseDrag;
        private static Point mouseDownPoint;

        /// <summary>将 source 克隆后弹出大图；无图或克隆失败时不弹（不抛异常）。只在 UI 线程调用。</summary>
        public static void Show(Form owner, HObject source)
        {
            HObject image = CloneSource(source);
            if (image == null) return;

            int imgWidth;
            int imgHeight;
            try
            {
                HOperatorSet.GetImageSize(image, out HTuple imageWidth, out HTuple imageHeight);
                imgWidth = imageWidth.I;
                imgHeight = imageHeight.I;
            }
            catch (Exception)
            {
                // 非图像对象等异常：按无图处理，并释放已克隆图
                image.Dispose();
                return;
            }
            if (imgWidth <= 0 || imgHeight <= 0)
            {
                image.Dispose();
                return;
            }
            overlayImageWidth = imgWidth;
            overlayImageHeight = imgHeight;

            EnsureOverlay();

            Rectangle area = owner != null && !owner.IsDisposed
                ? owner.RectangleToScreen(owner.ClientRectangle)
                : Screen.PrimaryScreen.Bounds;
            overlayForm.Bounds = area;

            double scale = Math.Min(area.Width * 0.8 / imgWidth, area.Height * 0.8 / imgHeight);
            int dispWidth = Math.Max(1, (int)(imgWidth * scale));
            int dispHeight = Math.Max(1, (int)(imgHeight * scale));
            overlayWindow.Bounds = new Rectangle(
                (area.Width - dispWidth) / 2,
                (area.Height - dispHeight) / 2,
                dispWidth,
                dispHeight);

            // 先断开 HWndCtrl 对旧图的引用，再释放旧克隆图
            ClearViewerImage();

            HObject oldImage = overlayImage;
            overlayImage = image;
            oldImage?.Dispose();

            if (!overlayForm.Visible)
            {
                if (owner != null && !owner.IsDisposed) overlayForm.Show(owner);
                else overlayForm.Show();
            }
            else
            {
                overlayForm.BringToFront();
            }

            // 延迟到窗体消息处理后再画：首次 Show 时 HWindowControl 的 Halcon 窗口刚建好。
            overlayWindow.BeginInvoke((MethodInvoker)(() =>
            {
                if (overlayForm == null || overlayForm.IsDisposed || overlayCtrl == null) return;
                if (overlayImage == null || !overlayImage.IsInitialized()) return;
                try
                {
                    overlayCtrl.addIconicVar(overlayImage);
                    overlayCtrl.resetAll();
                    overlayCtrl.repaint();
                    hasLastDown = false;
                }
                catch
                {
                    // 窗体/窗口已销毁时忽略
                }
            }));
        }

        /// <summary>关闭大图并释放克隆图；只在 UI 线程调用。</summary>
        public static void Close()
        {
            ClearViewerImage();
            ReleaseImage();
            hasLastDown = false;
            mouseDrag = false;
            if (overlayForm != null && !overlayForm.IsDisposed) overlayForm.Hide();
        }

        /// <summary>控件释放时收尾：只关闭本控件所在宿主窗体打开的大图，避免误关其它窗体的预览。</summary>
        public static void CloseForOwner(Form owner)
        {
            if (overlayForm == null || overlayForm.IsDisposed) return;
            if (owner == null || !ReferenceEquals(overlayForm.Owner, owner)) return;
            Close();
        }

        private static HObject CloneSource(HObject source)
        {
            if (source == null || !source.IsInitialized()) return null;
            try
            {
                return source.CopyObj(1, -1);
            }
            catch (Exception ex)
            {
                // 源图已被流水线释放或克隆失败：记录后按无图处理，不向 UI 事件抛出
                LogTool.Log4netRecord.ErrorLog.Error("HalconLargeViewer", ex);
                return null;
            }
        }

        private static void EnsureOverlay()
        {
            if (overlayForm != null && !overlayForm.IsDisposed) return;

            overlayWindow = new HWindowControl { BackColor = Color.Black };
            // 与主画面同款 HWndCtrl：滚轮以光标为心缩放、左键拖动平移（MOVE 态只开平移，滚轮始终生效）
            overlayCtrl = new HWndCtrl(overlayWindow);
            overlayCtrl.setViewState(HWndCtrl.MODE_VIEW_MOVE);
            overlayWindow.MouseDown += OnOverlayMouseDown;
            overlayWindow.MouseMove += OnOverlayMouseMove;
            overlayWindow.MouseUp += OnOverlayMouseUp;

            overlayForm = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                ShowInTaskbar = false,
                BackColor = Color.Black,
            };
            overlayForm.Controls.Add(overlayWindow);
            overlayForm.MouseClick += delegate { Close(); };
            // 宿主关闭时 owned Form 会一并关闭：释放克隆并清空引用，下次 Show 时重建
            overlayForm.FormClosed += delegate
            {
                ClearViewerImage();
                ReleaseImage();
                hasLastDown = false;
                overlayForm = null;
                overlayWindow = null;
                overlayCtrl = null;
            };
        }

        /// <summary>大图内双击左键恢复适应（与主画面“适应”同一做法：resetAll + repaint）。</summary>
        private static void OnOverlayMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            mouseDownPoint = e.Location;
            mouseDrag = false;

            int now = Environment.TickCount;
            bool isDoubleClick = hasLastDown
                && unchecked(now - lastDownTick) <= SystemInformation.DoubleClickTime
                && Math.Abs(e.X - lastDownPoint.X) <= SystemInformation.DoubleClickSize.Width
                && Math.Abs(e.Y - lastDownPoint.Y) <= SystemInformation.DoubleClickSize.Height;

            if (isDoubleClick)
            {
                hasLastDown = false;
                ResetFit();
                return;
            }

            lastDownTick = now;
            lastDownPoint = e.Location;
            hasLastDown = true;
        }

        private static void OnOverlayMouseMove(object sender, MouseEventArgs e)
        {
            if (mouseDrag || (e.Button & MouseButtons.Left) == 0) return;
            if (Math.Abs(e.X - mouseDownPoint.X) > 4 || Math.Abs(e.Y - mouseDownPoint.Y) > 4)
            {
                mouseDrag = true;
            }
        }

        private static void OnOverlayMouseUp(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            bool dragged = mouseDrag;
            mouseDrag = false;
            if (dragged) return;
            // 快速拖动时 MouseMove 可能没排上（松开后 Button 已为 None）：起止位移超阈值同样按拖动处理
            if (Math.Abs(e.X - mouseDownPoint.X) > 4 || Math.Abs(e.Y - mouseDownPoint.Y) > 4) return;

            // 缩小后图片缩在控件中间：点控件内的图外空白（与点表单黑边一致）也关闭
            if (IsOutsideDisplayedImage(e.X, e.Y)) Close();
        }

        /// <summary>用 Halcon 窗口坐标换算判断点击是否落在当前显示图像之外。</summary>
        private static bool IsOutsideDisplayedImage(int x, int y)
        {
            if (overlayWindow == null || overlayImageWidth <= 0 || overlayImageHeight <= 0) return false;
            try
            {
                double imgRow;
                double imgCol;
                overlayWindow.HalconWindow.ConvertCoordinatesWindowToImage(y, x, out imgRow, out imgCol);

                Rectangle part = overlayWindow.ImagePart;
                Size client = overlayWindow.ClientSize;
                // 容差按窗口像素换算成图像像素（与拖动阈值 4px 对齐），另加 1 图像像素取整余量
                double tolCol = 4.0 * Math.Max(1, part.Width) / Math.Max(1, client.Width) + 1.0;
                double tolRow = 4.0 * Math.Max(1, part.Height) / Math.Max(1, client.Height) + 1.0;

                return imgRow < -tolRow || imgRow >= overlayImageHeight + tolRow
                    || imgCol < -tolCol || imgCol >= overlayImageWidth + tolCol;
            }
            catch
            {
                return false;
            }
        }

        private static void ResetFit()
        {
            if (overlayCtrl == null) return;
            try
            {
                // 双击第二下按下时 HWndCtrl 已进入拖动态并记了旧视图下的图像坐标，先丢弃，避免复位后随抖动再平移
                overlayCtrl.mousePressed = false;
                overlayCtrl.resetAll();
                overlayCtrl.repaint();
            }
            catch
            {
                // 窗口已销毁时忽略
            }
        }

        /// <summary>断开 HWndCtrl 对当前克隆图的引用；释放图之前必须调用。</summary>
        private static void ClearViewerImage()
        {
            if (overlayCtrl == null) return;
            overlayCtrl.ho_Image_Changed = null;
            overlayCtrl.ho_Image = null;
        }

        private static void ReleaseImage()
        {
            HObject image = overlayImage;
            overlayImage = null;
            image?.Dispose();
        }
    }
}
