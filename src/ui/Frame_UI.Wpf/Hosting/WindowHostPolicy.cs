using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace Frame_UI.Wpf
{
    /// <summary>
    /// WPF 窗口几何策略：所有 WPF 窗口统一在首次显示时把初始尺寸/最小尺寸/位置收敛到当前显示器工作区，
    /// 并把无边框窗口的最大化范围限制在工作区内。
    ///
    /// 不再是按窗口逐个打补丁：ThemeScope.Ensure 会调用 Attach（所有窗口构造期都会经过这里），
    /// Install 再挂 Window.Loaded 类处理器兜底未走 ThemeScope 的代码创建窗口。
    /// 约束按目标窗口所在显示器的物理工作区换算为 DIP 计算，天然适配不同分辨率与 DPI。
    /// </summary>
    public static class WindowHostPolicy
    {
        /// <summary>窗口与工作区边缘保留的最小间距（DIP）。</summary>
        private const double WorkAreaMargin = 16.0;

        private const int WmGetMinMaxInfo = 0x0024;
        private const int MonitorDefaultToNearest = 2;

        private static readonly ConditionalWeakTable<Window, State> States =
            new ConditionalWeakTable<Window, State>();

        private static bool installed;

        private sealed class State
        {
            public HwndSource Source;
        }

        /// <summary>安装全局兜底：所有 Window 首次 Loaded 时自动接入策略。可重复调用。</summary>
        public static void Install()
        {
            if (installed) return;
            installed = true;
            EventManager.RegisterClassHandler(
                typeof(Window),
                FrameworkElement.LoadedEvent,
                new RoutedEventHandler(OnAnyWindowLoaded),
                true);
        }

        /// <summary>给指定窗口接入几何策略；同一窗口重复调用无副作用。</summary>
        public static void Attach(Window window)
        {
            if (window == null) return;
            State state;
            if (States.TryGetValue(window, out state)) return;
            state = new State();
            States.Add(window, state);
            window.SourceInitialized += OnSourceInitialized;
            window.Loaded += OnLoaded;
            window.DpiChanged += OnDpiChanged;
        }

        private static void OnAnyWindowLoaded(object sender, RoutedEventArgs e)
        {
            Window window = sender as Window;
            if (window == null) return;
            Attach(window);
            ApplyBounds(window, true);
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            Window window = sender as Window;
            if (window == null) return;
            ApplyBounds(window, true);
        }

        private static void OnDpiChanged(object sender, DpiChangedEventArgs e)
        {
            Window window = sender as Window;
            if (window == null) return;
            window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                ApplyBounds(window, true);
            }));
        }

        private static void OnSourceInitialized(object sender, EventArgs e)
        {
            Window window = sender as Window;
            if (window == null) return;
            State state;
            if (!States.TryGetValue(window, out state) || state.Source != null) return;

            HwndSource source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle) as HwndSource;
            if (source == null) return;
            state.Source = source;

            // 普通边框窗口的最大化由系统按工作区处理；只有无边框/WindowChrome 自定义外壳需要补 WM_GETMINMAXINFO。
            if (window.WindowStyle == WindowStyle.None || WindowChrome.GetWindowChrome(window) != null)
                source.AddHook(WndProc);
        }

        /// <summary>把窗口尺寸/最小尺寸/位置限制到当前显示器工作区内；clampPosition=false 时只处理尺寸。</summary>
        private static void ApplyBounds(Window window, bool clampPosition)
        {
            try
            {
                if (window == null) return;
                Rect work = GetWorkArea(window);
                if (work.Width <= 0 || work.Height <= 0) return;

                double maxWidth = Math.Max(200.0, work.Width - WorkAreaMargin * 2.0);
                double maxHeight = Math.Max(150.0, work.Height - WorkAreaMargin * 2.0);

                // 最小尺寸不能大于工作区可用尺寸，否则窗口永远放不下
                if (window.MinWidth > maxWidth) window.MinWidth = maxWidth;
                if (window.MinHeight > maxHeight) window.MinHeight = maxHeight;

                if (window.SizeToContent != SizeToContent.Manual)
                {
                    // 自动量测窗口：限制最大尺寸，避免内容把窗口撑出屏幕
                    if (double.IsInfinity(window.MaxWidth) || window.MaxWidth > maxWidth) window.MaxWidth = maxWidth;
                    if (double.IsInfinity(window.MaxHeight) || window.MaxHeight > maxHeight) window.MaxHeight = maxHeight;
                }
                else
                {
                    if (!double.IsNaN(window.Width) && window.Width > maxWidth) window.Width = maxWidth;
                    if (!double.IsNaN(window.Height) && window.Height > maxHeight) window.Height = maxHeight;
                }

                if (!clampPosition || window.WindowState != WindowState.Normal) return;

                double width = double.IsNaN(window.Width) ? window.ActualWidth : window.Width;
                double height = double.IsNaN(window.Height) ? window.ActualHeight : window.Height;
                if (width <= 0 || height <= 0) return;

                double left = window.Left;
                double top = window.Top;
                if (double.IsNaN(left) || double.IsNaN(top))
                {
                    left = work.Left + (work.Width - width) / 2.0;
                    top = work.Top + (work.Height - height) / 2.0;
                }

                double maxLeft = Math.Max(work.Left, work.Right - width);
                double maxTop = Math.Max(work.Top, work.Bottom - height);
                left = Math.Min(Math.Max(left, work.Left), maxLeft);
                top = Math.Min(Math.Max(top, work.Top), maxTop);

                if (Math.Abs(window.Left - left) > 0.5) window.Left = left;
                if (Math.Abs(window.Top - top) > 0.5) window.Top = top;
            }
            catch
            {
                // 窗口销毁/句柄切换期间的边界异常不影响显示
            }
        }

        private static Rect GetWorkArea(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
                if (monitor != IntPtr.Zero)
                {
                    MonitorInfo info = new MonitorInfo();
                    info.cbSize = Marshal.SizeOf(typeof(MonitorInfo));
                    if (GetMonitorInfo(monitor, ref info))
                    {
                        Matrix transform = Matrix.Identity;
                        HwndSource source = HwndSource.FromHwnd(hwnd) as HwndSource;
                        if (source != null && source.CompositionTarget != null)
                            transform = source.CompositionTarget.TransformFromDevice;
                        Point topLeft = transform.Transform(new Point(info.rcWork.Left, info.rcWork.Top));
                        Point bottomRight = transform.Transform(new Point(info.rcWork.Right, info.rcWork.Bottom));
                        return new Rect(topLeft, bottomRight);
                    }
                }
            }
            return SystemParameters.WorkArea;
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WmGetMinMaxInfo) return IntPtr.Zero;

            IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            if (monitor == IntPtr.Zero) return IntPtr.Zero;

            MonitorInfo info = new MonitorInfo();
            info.cbSize = Marshal.SizeOf(typeof(MonitorInfo));
            if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;

            MinMaxInfo mmi = (MinMaxInfo)Marshal.PtrToStructure(lParam, typeof(MinMaxInfo));
            mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
            mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
            mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
            mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
            Marshal.StructureToPtr(mmi, lParam, true);
            handled = true;
            return IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MinMaxInfo
        {
            public NativePoint ptReserved;
            public NativePoint ptMaxSize;
            public NativePoint ptMaxPosition;
            public NativePoint ptMinTrackSize;
            public NativePoint ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int cbSize;
            public NativeRect rcMonitor;
            public NativeRect rcWork;
            public int dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);
    }
}
