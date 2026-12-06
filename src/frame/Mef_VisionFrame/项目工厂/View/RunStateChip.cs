using Frame_Core;
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>状态栏运行态 chip。与 Frame_MetalRun.MetalRunState 一一对应，避免 UI 直接依赖控制器。</summary>
    public enum RunStateChipState
    {
        Idle = 0,
        Paused = 1,
        Running = 2,
        Stopping = 3,
        Faulted = 4,
        /// <summary>故障暂停：视觉挂起且帧入口已关闭，可人工继续或结束膜卷。</summary>
        FaultPaused = 5,
    }

    /// <summary>
    /// 底部状态栏的空闲/暂停/运行/停止中/故障指示器。
    /// 自绘而不是复用 StatusLabelItem：需要图标 + 状态色 + Tooltip + 停止进度条。
    /// </summary>
    internal sealed class RunStateChip : Control
    {
        private RunStateChipState _state = RunStateChipState.Idle;
        private string _tooltip = string.Empty;
        private readonly Timer _progressTimer;
        private int _progressPhase;

        public RunStateChip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint
                     | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint
                     | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);

            BackColor = Color.Transparent;
            Size = new Size(92, 22);
            Margin = new Padding(3, 4, 6, 4);
            Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            Cursor = Cursors.Default;
            _tooltip = BuildTooltip(_state);

            _progressTimer = new Timer { Interval = 50 };
            _progressTimer.Tick += OnProgressTick;
        }

        public RunStateChipState State
        {
            get { return _state; }
        }

        public string TooltipText
        {
            get { return _tooltip; }
        }

        public void SetState(RunStateChipState state)
        {
            if (_state == state) return;

            _state = state;
            _tooltip = BuildTooltip(state);

            if (state == RunStateChipState.Stopping)
            {
                _progressPhase = 0;
                _progressTimer.Start();
            }
            else
            {
                _progressTimer.Stop();
            }

            Invalidate();
        }

        private void OnProgressTick(object sender, EventArgs e)
        {
            if (_state != RunStateChipState.Stopping) return;
            _progressPhase = (_progressPhase + 4) % 120;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Color back = StateColor(_state);
            string text = StateText(_state);

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            using (GraphicsPath path = RoundedRect(new Rectangle(0, 0, Width - 1, Height - 1), Height / 2f))
            using (SolidBrush brush = new SolidBrush(back))
            {
                e.Graphics.FillPath(brush, path);
            }

            int iconSize = 13;
            int iconTop = (Height - iconSize) / 2;
            using (Image icon = StateIcon(_state, iconSize))
            {
                if (icon != null) e.Graphics.DrawImage(icon, 8, iconTop, iconSize, iconSize);
            }

            TextRenderer.DrawText(
                e.Graphics,
                text,
                Font,
                new Rectangle(27, 0, Width - 31, Height),
                Color.White,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            if (_state == RunStateChipState.Stopping)
            {
                DrawProgress(e.Graphics);
            }
        }

        /// <summary>停止中的移动进度条：只表达“还在处理”，不承诺百分比。</summary>
        private void DrawProgress(Graphics graphics)
        {
            int trackLeft = 7;
            int trackWidth = Math.Max(10, Width - 14);
            int trackTop = Height - 5;

            using (SolidBrush track = new SolidBrush(Color.FromArgb(70, Color.White)))
            {
                graphics.FillRectangle(track, trackLeft, trackTop, trackWidth, 2);
            }

            int segmentWidth = Math.Max(18, trackWidth / 3);
            int travel = Math.Max(1, trackWidth - segmentWidth);
            int left = trackLeft + (_progressPhase * travel / 119);

            using (SolidBrush segment = new SolidBrush(Color.FromArgb(230, Color.White)))
            {
                graphics.FillRectangle(segment, left, trackTop, segmentWidth, 2);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _progressTimer != null)
            {
                _progressTimer.Stop();
                _progressTimer.Dispose();
            }
            base.Dispose(disposing);
        }

        private static string StateText(RunStateChipState state)
        {
            switch (state)
            {
                case RunStateChipState.Running: return "运行";
                case RunStateChipState.Paused: return "暂停";
                case RunStateChipState.FaultPaused: return "故障暂停";
                case RunStateChipState.Stopping: return "停止中";
                case RunStateChipState.Faulted: return "故障";
                default: return "空闲";
            }
        }

        private static Color StateColor(RunStateChipState state)
        {
            switch (state)
            {
                case RunStateChipState.Running: return UC_StateView.NormalBackColor;
                case RunStateChipState.Paused: return Frame_UI.WinForms.ColorBridge.StateWarn;
                case RunStateChipState.FaultPaused: return Frame_UI.WinForms.ColorBridge.StateFail;
                case RunStateChipState.Stopping: return Frame_UI.WinForms.ColorBridge.StateWarn;
                case RunStateChipState.Faulted: return Frame_UI.WinForms.ColorBridge.StateFail;
                default: return Frame_UI.WinForms.ColorBridge.StateIdle;
            }
        }

        private static Image StateIcon(RunStateChipState state, int size)
        {
            switch (state)
            {
                case RunStateChipState.Running: return ToolGlyph.Play(size, Color.White);
                case RunStateChipState.Paused: return ToolGlyph.Pause(size, Color.White);
                case RunStateChipState.FaultPaused: return ToolGlyph.Stop(size, Color.White);
                case RunStateChipState.Stopping: return ToolGlyph.Pause(size, Color.White);
                case RunStateChipState.Faulted: return ToolGlyph.Stop(size, Color.White);
                default: return ToolGlyph.IdleDot(size, Color.White);
            }
        }

        private static string BuildTooltip(RunStateChipState state)
        {
            switch (state)
            {
                case RunStateChipState.Running:
                    return "运行中：视觉流程正在处理帧。点【暂停】只暂停视觉，PLC 结果发布不停止。";
                case RunStateChipState.Paused:
                    return "已暂停：视觉流程暂停。自动模式帧仍会入队（每相机上限 8 帧），PLC 继续发布；仿真模式不读取本地图片。";
                case RunStateChipState.FaultPaused:
                    return "故障暂停：配置无效、必需模块失败或流程异常连续达到阈值。帧入口已关闭、视觉已挂起；排除故障后点【继续】，或结束膜卷。";
                case RunStateChipState.Stopping:
                    return "正在停止：已停止帧触发，正在排空视觉与 PLC 剩余队列。点【结束膜卷】可全部中断。";
                case RunStateChipState.Faulted:
                    return "故障：停止或换卷降级失败，生产状态不确定。请重启软件。";
                default:
                    return "空闲：未开始膜卷。PLC 触发不会产生结果，请先点【开始膜卷】。";
            }
        }

        private static GraphicsPath RoundedRect(Rectangle bounds, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            path.AddArc(bounds.Left, bounds.Top, d, d, 180f, 90f);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270f, 90f);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0f, 90f);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
    }
}
