using Frame_Core.业务类;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 统一非模态告警窗。
    ///
    /// 设计约束：
    /// - 告警点分布在相机回调、视觉、通讯线程，窗体只能在 UI 线程创建；
    ///   AlertCenter 只发事件，这里统一 BeginInvoke 并管理窗口生命周期。
    /// - 窗口以主界面为 owner，因此始终位于主界面之上；不用全局 TopMost，
    ///   避免盖住其它软件。
    /// - 多个告警按优先级排序摆放；最高优先级最后 BringToFront，
    ///   主界面每次被激活也重排一次，保证“最高优先级永远在最前”。
    /// </summary>
    public sealed class Form_告警 : Form
    {
        private static readonly object _sync = new object();
        private static readonly Dictionary<string, Form_告警> _open =
            new Dictionary<string, Form_告警>(StringComparer.Ordinal);

        private static Form _owner;
        private static bool _attached;

        private readonly string _key;
        private readonly Label _caption;
        private readonly TextBox _body;
        private readonly Button _retryButton;
        private AlertRequest _request;
        private bool _closingFromCenter;

        private Form_告警(AlertRequest request)
        {
            _request = request;
            _key = request.Key;

            Text = "告警";
            StartPosition = FormStartPosition.Manual;
            Size = new Size(560, 230);
            MinimumSize = new Size(420, 200);
            TopMost = false;
            ShowInTaskbar = true;

            _caption = new Label
            {
                Text = request.Title,
                Font = new Font("Microsoft YaHei", 12F, FontStyle.Bold),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 44,
                Padding = new Padding(16, 12, 16, 0),
            };

            _body = new TextBox
            {
                Text = FormatBody(request),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                Dock = DockStyle.Fill,
                Font = new Font("Microsoft YaHei", 9.5F),
                TabStop = true,
            };

            FlowLayoutPanel footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 52,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(8, 8, 8, 8),
            };

            Button ok = new Button
            {
                Text = "知道了",
                DialogResult = DialogResult.OK,
                Size = new Size(96, 32),
            };
            ok.Click += (s, e) => Close();

            _retryButton = new Button
            {
                Text = "重试",
                Size = new Size(96, 32),
                Visible = request.Retry != null,
            };
            _retryButton.Click += (s, e) =>
            {
                Action action = _request == null ? null : _request.Retry;
                string key = _request == null ? null : _request.Key;
                _closingFromCenter = true;   // 显式 Dismiss，FormClosed 不再重复确认
                AlertCenter.Dismiss(key);    // 先解除抑制，重试失败才能重新弹
                if (!IsDisposed) Close();
                if (action != null) action();
            };

            footer.Controls.Add(ok);
            footer.Controls.Add(_retryButton);

            Controls.Add(_body);
            Controls.Add(footer);
            Controls.Add(_caption);

            FormClosed += (s, e) =>
            {
                Frame_UI.ThemeService.ThemeChanged -= OnThemeChanged;
                lock (_sync) { _open.Remove(_key); }

                // 用户关窗只算确认：Once/Throttled 仍在原故障周期内保持抑制；
                // 程序侧关闭不再回调，避免 Dismissed 事件反复关窗。
                if (!_closingFromCenter && _request != null)
                    AlertCenter.Acknowledge(_request.Key);
            };

            // 统一主题：窗体与控件颜色由 WinFormsThemeApplier 按令牌下发
            Frame_Core.FormStylingHook.Style(this);

            // 主题切换时应用器会把标题文字刷回主文字色，这里补回优先级配色
            Frame_UI.ThemeService.ThemeChanged += OnThemeChanged;

            UpdatePriorityStyle();
        }

        private void OnThemeChanged(object sender, Frame_UI.UiTokens tokens)
        {
            if (IsDisposed) return;
            UpdatePriorityStyle();
        }

        /// <summary>在主窗体创建后调用一次。会补显示启动阶段已产生的 pending 告警。</summary>
        public static void Attach(Form owner)
        {
            if (owner == null) return;

            lock (_sync)
            {
                if (_attached && ReferenceEquals(_owner, owner)) return;
                _owner = owner;
                _attached = true;
            }

            AlertCenter.Raised -= OnRaised;
            AlertCenter.Raised += OnRaised;
            AlertCenter.Dismissed -= OnDismissed;
            AlertCenter.Dismissed += OnDismissed;
            AlertCenter.DismissedAll -= OnDismissedAll;
            AlertCenter.DismissedAll += OnDismissedAll;

            owner.Activated -= OnOwnerActivated;
            owner.Activated += OnOwnerActivated;
            owner.FormClosed -= OnOwnerClosed;
            owner.FormClosed += OnOwnerClosed;

            List<AlertRequest> pending = AlertCenter.Snapshot();
            foreach (AlertRequest request in pending)
                ShowRequest(request, false);
        }

        /// <summary>主窗体关闭时解绑。告警窗是 owner 的从属窗体，随主窗体一起关闭。</summary>
        public static void Detach()
        {
            AlertCenter.Raised -= OnRaised;
            AlertCenter.Dismissed -= OnDismissed;
            AlertCenter.DismissedAll -= OnDismissedAll;

            Form owner;
            lock (_sync)
            {
                owner = _owner;
                _owner = null;
                _attached = false;
            }

            if (owner != null && !owner.IsDisposed)
            {
                owner.Activated -= OnOwnerActivated;
                owner.FormClosed -= OnOwnerClosed;
            }

            CloseAllFromCenter();
        }

        private static void OnOwnerClosed(object sender, FormClosedEventArgs e)
        {
            Detach();
        }

        private static void OnOwnerActivated(object sender, EventArgs e)
        {
            // 主界面每次回到前台，重新按优先级置前，防止用户点过其它告警后最高优先级被压到后面
            LayoutOpenWindows();
        }

        private static void OnRaised(AlertRequest request, bool isUpdate)
        {
            if (request == null) return;
            RunOnUi(delegate { ShowRequest(request, isUpdate); });
        }

        private static void OnDismissed(string key)
        {
            RunOnUi(delegate { CloseByKeyFromCenter(key); });
        }

        private static void OnDismissedAll()
        {
            RunOnUi(CloseAllFromCenter);
        }

        /// <summary>事件可能在任意线程触发；统一切回 owner 的 UI 线程。</summary>
        private static void RunOnUi(Action action)
        {
            Form owner;
            lock (_sync) { owner = _owner; }
            if (action == null || owner == null || owner.IsDisposed) return;

            try
            {
                if (owner.InvokeRequired) owner.BeginInvoke(action);
                else action();
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        /// <summary>只在 UI 线程调用。</summary>
        private static void ShowRequest(AlertRequest request, bool isUpdate)
        {
            Form owner;
            Form_告警 window;
            lock (_sync)
            {
                owner = _owner;
                _open.TryGetValue(request.Key, out window);
            }
            if (owner == null || owner.IsDisposed) return;

            if (window == null || window.IsDisposed)
            {
                window = new Form_告警(request);
                lock (_sync) { _open[request.Key] = window; }
                window.Show(owner);
            }
            else
            {
                window.UpdateRequest(request);
                window.WindowState = FormWindowState.Normal;
            }

            LayoutOpenWindows();
        }

        private void UpdateRequest(AlertRequest request)
        {
            _request = request;
            if (_caption.Text != request.Title) _caption.Text = request.Title;
            string body = FormatBody(request);
            if (_body.Text != body) _body.Text = body;
            _retryButton.Visible = request.Retry != null;
            UpdatePriorityStyle();
        }

        /// <summary>重复事件只累计计数，下次通知/重开窗口时显示，避免逐帧刷新界面。</summary>
        private static string FormatBody(AlertRequest request)
        {
            if (request == null) return "";
            string message = request.Message ?? "";
            if (request.Occurrences > 1)
            {
                message += "\r\n\r\n累计 " + request.Occurrences + " 次，最近 "
                    + request.LastOccurredAt.ToString("HH:mm:ss");
            }
            return message;
        }

        private void UpdatePriorityStyle()
        {
            switch (_request.Priority)
            {
                case AlertPriority.Critical:
                case AlertPriority.Error:
                    _caption.ForeColor = Frame_UI.WinForms.ColorBridge.StateFail;
                    break;
                case AlertPriority.Warning:
                    _caption.ForeColor = Frame_UI.WinForms.ColorBridge.StateWarn;
                    break;
                default:
                    _caption.ForeColor = Frame_UI.WinForms.ColorBridge.TextSecondary;
                    break;
            }
        }

        /// <summary>只在 UI 线程调用：按优先级升序摆放，最高优先级最后置前。</summary>
        private static void LayoutOpenWindows()
        {
            Form owner;
            List<Form_告警> windows;
            lock (_sync)
            {
                owner = _owner;
                windows = new List<Form_告警>(_open.Values);
            }
            if (owner == null || owner.IsDisposed) return;

            // 先剔除已释放窗口，避免排序/定位时访问已销毁句柄
            windows.RemoveAll(w => w == null || w.IsDisposed);

            windows.Sort(delegate (Form_告警 a, Form_告警 b)
            {
                int byPriority = ((int)a._request.Priority).CompareTo((int)b._request.Priority);
                if (byPriority != 0) return byPriority;
                return a._request.Sequence.CompareTo(b._request.Sequence);
            });

            Rectangle working = Screen.FromControl(owner).WorkingArea;
            int width = 560;
            int height = 230;
            int gap = 8;
            int top = Math.Max(working.Top + 16, owner.Top + 16);
            int left = Math.Min(owner.Right - width - 16, working.Right - width - 16);
            if (left < working.Left + 16) left = working.Left + 16;

            int maxVisible = Math.Max(1, (working.Bottom - top - 16) / (height + gap));

            for (int i = 0; i < windows.Count; i++)
            {
                Form_告警 window = windows[i];
                window.StartPosition = FormStartPosition.Manual;
                window.Bounds = new Rectangle(left,
                    i < maxVisible ? top + i * (height + gap)
                                   : top + (maxVisible - 1) * (height + gap) + (i - maxVisible + 1) * 28,
                    width, height);
            }

            // 从低到高依次置前，最高的最后调用，因而位于所有告警窗最前
            foreach (Form_告警 window in windows) window.BringToFront();
        }

        private static void CloseByKeyFromCenter(string key)
        {
            Form_告警 window;
            lock (_sync) { _open.TryGetValue(key, out window); }
            if (window == null || window.IsDisposed) return;

            window._closingFromCenter = true;
            try { window.Close(); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static void CloseAllFromCenter()
        {
            List<Form_告警> windows;
            lock (_sync) { windows = new List<Form_告警>(_open.Values); }

            foreach (Form_告警 window in windows)
            {
                if (window == null || window.IsDisposed) continue;
                window._closingFromCenter = true;
                try { window.Close(); }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }
        }
    }
}
