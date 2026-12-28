using System;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace Frame_UI.WinForms
{
    /// <summary>
    /// WinForms 窗口几何策略：显示前把初始尺寸/最小尺寸/位置收敛到当前显示器工作区，
    /// 避免按大屏写死的窗体在不同分辨率主机上超出屏幕。
    ///
    /// 由两个统一入口接入：WinFormsThemeApplier.Apply（FormStylingHook 链路）与
    /// WinFormsShell.Attach（插件窗体链路）；同一窗体重复接入无副作用。
    /// </summary>
    public static class WindowBoundsGuard
    {
        /// <summary>窗口与工作区边缘保留的最小间距（像素）。</summary>
        private const int WorkAreaMargin = 16;

        private static readonly ConditionalWeakTable<Form, State> States =
            new ConditionalWeakTable<Form, State>();

        private sealed class State
        {
            public Rectangle WorkArea;
        }

        /// <summary>给指定窗体接入几何策略；同一窗体重复调用无副作用。</summary>
        public static void Ensure(Form form)
        {
            if (form == null) return;
            if (form.Site != null && form.Site.DesignMode) return;
            if (!form.TopLevel) return;

            State existing;
            if (States.TryGetValue(form, out existing)) return;
            States.Add(form, new State());
            form.Load += OnLoad;
            form.Shown += OnShown;
        }

        private static void OnLoad(object sender, EventArgs e)
        {
            Form form = sender as Form;
            if (form == null || !form.TopLevel) return;
            State state;
            if (!States.TryGetValue(form, out state)) return;

            Rectangle work = ResolveWorkArea(form);
            state.WorkArea = work;
            int maxWidth = Math.Max(240, work.Width - WorkAreaMargin * 2);
            int maxHeight = Math.Max(180, work.Height - WorkAreaMargin * 2);

            if (form.MinimumSize.Width > maxWidth || form.MinimumSize.Height > maxHeight)
            {
                form.MinimumSize = new Size(
                    Math.Min(form.MinimumSize.Width, maxWidth),
                    Math.Min(form.MinimumSize.Height, maxHeight));
            }

            if (form.WindowState != FormWindowState.Normal) return;

            int width = form.Width;
            int height = form.Height;
            if (width <= maxWidth && height <= maxHeight) return;

            form.Size = new Size(Math.Min(width, maxWidth), Math.Min(height, maxHeight));
            // 固定布局窗体缩小后开启滚动，保证右侧/底部控件仍可操作；Dock/Anchor 布局不会因此多出滚动条。
            if (!form.AutoScroll) form.AutoScroll = true;
        }

        private static void OnShown(object sender, EventArgs e)
        {
            Form form = sender as Form;
            if (form == null || !form.TopLevel || form.WindowState != FormWindowState.Normal) return;
            State state;
            if (!States.TryGetValue(form, out state)) return;

            Rectangle work = state.WorkArea;
            if (work.Width <= 0 || work.Height <= 0) work = ResolveWorkArea(form);

            Rectangle bounds = form.Bounds;
            int maxLeft = Math.Max(work.Left, work.Right - bounds.Width);
            int maxTop = Math.Max(work.Top, work.Bottom - bounds.Height);
            int left = Math.Min(Math.Max(bounds.Left, work.Left), maxLeft);
            int top = Math.Min(Math.Max(bounds.Top, work.Top), maxTop);
            if (left != bounds.Left || top != bounds.Top)
                form.Location = new Point(left, top);
        }

        private static Rectangle ResolveWorkArea(Form form)
        {
            try
            {
                if (form.StartPosition == FormStartPosition.CenterParent && form.Owner != null)
                    return Screen.FromControl(form.Owner).WorkingArea;
                return Screen.FromControl(form).WorkingArea;
            }
            catch
            {
                return Screen.PrimaryScreen.WorkingArea;
            }
        }
    }
}
