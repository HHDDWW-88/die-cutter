using Frame_Core;
using Frame_MetalRun;
using LogTool;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevMgmt.Light.Models;

namespace Mef_VisionFrame
{
    public partial class UC_ToolView : UCViewBase
    {
        VMBase VM;
        private readonly ToolTip toolTips = new ToolTip
        {
            InitialDelay = 350,
            ReshowDelay = 100,
            AutoPopDelay = 6000,
        };

        public UC_ToolView(VMBase _VM)
        {
            InitializeComponent();
            VM = _VM;

            // 工具栏图标按视觉尺寸缩放：Button.Image 按原始像素绘制，
            // 资源里的图标比按钮本身还大，会顶到边框、压住圆角。
            btn_Reset.Image = Frame_Core.ImageScaler.Fit(Properties.Resources.icon_reset, 20, 20);

            ApplyToolGlyphs();
            ApplyToolTips();
            ApplyAutoModeVisibility();
            Frame_UI.ThemeService.ThemeChanged += OnThemeChanged;
            // 设计器已重写 Dispose(bool)，这里不再重复重写，用 Disposed 事件解订阅。
            Disposed += delegate
            {
                Frame_UI.ThemeService.ThemeChanged -= OnThemeChanged;
                toolTips.Dispose();
            };

            VM.BaseServer.RefreshToolView -= RefreshView;
            VM.BaseServer.RefreshToolView += RefreshView;
        }

        /// <summary>
        /// 五金自动模式不提供人工启停：按钮留着会让人以为可以手动停，
        /// 实际停机只能由复位/换卷/停线等入口触发。
        ///
        /// 仿真保留按钮——仿真本来就要人为开始和观察。
        /// </summary>
        private void ApplyAutoModeVisibility()
        {
            // 五金已改为“继续/暂停”，不再按运行模式隐藏；激光原本就始终显示。
            btn_run.Visible = true;
        }

        /// <summary>
        /// 图标按钮没有文字，鼠标悬停必须能说明用途。
        /// 只给“纯图标/语义不明”的按钮挂提示，带文字的按钮不重复一遍。
        /// </summary>
        private void ApplyToolTips()
        {
            toolTips.SetToolTip(btn_Prev, "上一片");
            toolTips.SetToolTip(btn_run, Project.Instance.Is五金模切
                ? "继续 / 暂停（只暂停视觉流程，PLC 结果发布不停止）"
                : "启动 / 停止");
            toolTips.SetToolTip(btn_next, "下一片");
            toolTips.SetToolTip(btn_Reset, "CCD 软件复位");
            toolTips.SetToolTip(btn_AutoSim, "切换仿真/运行模式（需已暂停且无缓存，自动重启生效，膜卷号沿用）");
            toolTips.SetToolTip(btn_ClearCutData, "清除纠偏队列");
            toolTips.SetToolTip(btn_FilmRollSwitch, "开始 / 结束膜卷");
            toolTips.SetToolTip(input_FilmRoll, "当前膜卷号");
        }

        /// <summary>
        /// 启动/上一片/下一片改用几何图标重绘。
        ///
        /// 不继续用 ▶ ■ ◀◀ 这类字符的原因：字形取决于系统字体收录情况
        /// （真机表现为上一片只剩一条竖杠、下一片与启动键同形），也不能跟随状态色。
        /// </summary>
        private void ApplyToolGlyphs()
        {
            bool dark = Frame_UI.ThemeService.CurrentThemeName == Frame_UI.UiThemeCatalog.DarkThemeName;
            Color ink = dark ? Color.FromArgb(232, 251, 255) : Color.FromArgb(20, 32, 44);

            // 五金启动键改为文字“继续/暂停”，始终显示；激光保留绿/红图标。
            if (Project.Instance.Is五金模切)
            {
                // 五金：继续/暂停只显示图标（Checked=运行中→暂停图标），语义交给悬停提示
                btn_run.UnCheckedText = string.Empty;
                btn_run.CheckedText = string.Empty;
                btn_run.UnCheckedImage = Frame_Core.ToolGlyph.Play(20,
                    Frame_Core.ToolGlyph.ContrastInk(btn_run.UnCheckedBackColor));
                btn_run.CheckedImage = Frame_Core.ToolGlyph.Pause(20,
                    Frame_Core.ToolGlyph.ContrastInk(btn_run.CheckedBackColor));
                btn_run.Size = new Size(34, 34);
            }
            else
            {
                // 启动键：图标墨色按当前状态底色反差推算（绿底深箭头 / 红底白方块）
                btn_run.UnCheckedText = string.Empty;
                btn_run.CheckedText = string.Empty;
                btn_run.UnCheckedImage = Frame_Core.ToolGlyph.Play(20, Frame_Core.ToolGlyph.ContrastInk(btn_run.UnCheckedBackColor));
                btn_run.CheckedImage = Frame_Core.ToolGlyph.Stop(20, Frame_Core.ToolGlyph.ContrastInk(btn_run.CheckedBackColor));
            }

            if (btn_run.Parent != null) btn_run.Parent.PerformLayout();

            btn_Prev.Text = string.Empty;
            btn_Prev.Image = Frame_Core.ToolGlyph.SkipPrev(18, ink);

            btn_next.Text = string.Empty;
            btn_next.Image = Frame_Core.ToolGlyph.SkipNext(18, ink);

            // 模式键：未选中=自动（齿轮/绿），选中=仿真（锥形瓶/琥珀）。
            // 墨色由各自底色反差推算，换配色不用再改这里。只显示图标，不带文字。
            btn_AutoSim.UnCheckedText = string.Empty;
            btn_AutoSim.CheckedText = string.Empty;
            btn_AutoSim.UnCheckedImage = Frame_Core.ToolGlyph.AutoMode(18,
                Frame_Core.ToolGlyph.ContrastInk(btn_AutoSim.UnCheckedBackColor));
            btn_AutoSim.CheckedImage = Frame_Core.ToolGlyph.SimMode(18,
                Frame_Core.ToolGlyph.ContrastInk(btn_AutoSim.CheckedBackColor));

            // 膜卷键：图标固定是卷轴，状态差异由底色（开始绿 / 结束蓝）承载。
            btn_FilmRollSwitch.UnCheckedImage = Frame_Core.ToolGlyph.FilmRoll(18,
                Frame_Core.ToolGlyph.ContrastInk(btn_FilmRollSwitch.UnCheckedBackColor));
            btn_FilmRollSwitch.CheckedImage = Frame_Core.ToolGlyph.FilmRoll(18,
                Frame_Core.ToolGlyph.ContrastInk(btn_FilmRollSwitch.CheckedBackColor));

            // 普通主题按钮：底色是 ButtonBg，墨色直接用正文色。
            btn_ClearCutData.Image = Frame_Core.ToolGlyph.ClearData(18, ink);

            // 换卷按钮可能尚未创建（Idle 且未进入工具栏刷新），存在时同步图标与文字色
            if (btn_SwitchRoll != null) ApplySwitchRollGlyph();
        }

        private void OnThemeChanged(object sender, Frame_UI.UiTokens tokens)
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(ApplyToolGlyphs)); return; }
            ApplyToolGlyphs();
        }
        private void UC_MainView_Load(object sender, EventArgs e)
        {
            RefreshView();
            panel_DataShow.GetType().GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(this.panel_DataShow, true);
        }

        /// <summary>
        /// 切换仿真 / 运行模式。仅在"设备已暂停（或未开始膜卷）、无图片缓存、无结果与在途缓存"时允许；
        /// 翻转 RunMode 落盘 SystemParam.json（膜卷号、配方等其余字段原样保留），随后自动重启软件，
        /// 新模式在新进程启动装配时生效。进程内不做相机/PLC 销毁重建，避免真机句柄残留。
        /// </summary>
        private void btn_AutoSim_Click(object sender, EventArgs e)
        {
            Server_五金模切 server = VM.BaseServer as Server_五金模切;
            MetalRunController run = server == null ? null : server.RunControl;

            // 五金机型：先按运行态与缓存前置条件把关；非五金机型没有这套控制器，直接放行。
            if (run != null)
            {
                if (run.State == MetalRunState.Running)
                {
                    MessageBox.Show("当前正在运行，请先暂停后再切换模式。", "切换模式",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (run.State == MetalRunState.Stopping)
                {
                    MessageBox.Show("正在停止排空，请等待排空结束后再切换模式。", "切换模式",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (run.State == MetalRunState.Faulted)
                {
                    MessageBox.Show("当前为故障态，请重启软件后再切换模式。", "切换模式",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                MetalRunPending pending = server.InspectPending() ?? new MetalRunPending();

                // 图片缓存：原始/已验收帧队列、正在执行的回调必须为 0。
                if (pending.FrameQueueCount > 0 || pending.CallbackInFlight > 0)
                {
                    MessageBox.Show("仍有图片缓存未处理，请清空后再切换模式：\r\n" + pending.FrameDetail,
                        "切换模式", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // 结果与在途缓存：核心结果队列、合片队列、在途产品必须为 0。
                if (pending.DrainRemaining > 0 || pending.InFlightProductCount > 0)
                {
                    MessageBox.Show("仍有结果或在途产品未处理，请清空后再切换模式：\r\n" + pending.ToDisplayText(),
                        "切换模式", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            bool toSimulation = !Project.Instance.Is_simulation;
            string targetMode = toSimulation ? "仿真模式" : "运行（自动）模式";
            string mojuanhao = Project.Instance.systemInfo.currentMojuanhao;

            DialogResult confirm = MessageBox.Show(
                "将切换为" + targetMode + "，软件将自动重启；当前膜卷号 " + mojuanhao + " 沿用。\r\n是否继续？",
                "切换运行模式", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (confirm != DialogResult.OK) return;

            // 只翻转运行模式；膜卷号/配方/机型等其余字段原样写回，重启后沿用同一膜卷号。
            Project.Instance.systemInfo.RunMode =
                toSimulation ? RunModeEnum.Simulation : RunModeEnum.Auto;
            if (!Project.Instance.systemInfo.Save())
            {
                MessageBox.Show("模式配置保存失败，请检查 SystemParam.json 是否可写。", "保存失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            RestartApplication();
        }

        /// <summary>
        /// 拉起本程序新进程后退出当前进程。带 --restart 参数，新进程据此跳过单实例拦截；
        /// 新进程启动装配时按落盘的新模式连接相机/PLC。
        /// </summary>
        private static void RestartApplication()
        {
            try
            {
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    Arguments = "--restart"
                };
                System.Diagnostics.Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("重启程序失败：" + ex.Message + "。请手动重启软件使新模式生效。",
                    "重启失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            Application.Exit();
        }

        private void btn_Prev_Click(object sender, EventArgs e)
        {
            if (StartMetalStep(false)) return;

            // 激光保留原空实现
        }

        private void btn_run_Click(object sender, EventArgs e)
        {
            MetalRunController run = MetalRun;
            if (run != null)
            {
                string error;
                if (run.State == MetalRunState.Running)
                {
                    if (!run.Pause(out error)) MessageBox.Show(error ?? "暂停失败");
                }
                else if (run.State == MetalRunState.Paused)
                {
                    if (!run.Resume(out error)) MessageBox.Show(error ?? "继续失败");
                }
                return;
            }

            ExecuteMethodClass.ExecuteMethodContainErrShow(() =>
            {
                if (Project.Instance.Is_Run)
                {
                    VM.BaseServer.StopRun();
                }
                else
                {
                    // 自动/仿真共用同一条启动路径：差异只存在于相机与 PLC 的底层实现。
                    VM.BaseServer.StartRun();
                }
            });
        }

        private void btn_next_Click(object sender, EventArgs e)
        {
            if (StartMetalStep(true)) return;

            if (Project.Instance.Is_simulation)
                VM.BaseData.M_SimRunCommand = SimRunCommand.SimNext;
        }

        /// <summary>
        /// 单步会阻塞到尺寸等齐最长 1.5s；放后台线程，避免主界面假死。
        /// 控制器 StepBusy 与按钮禁用共同防重入。
        /// </summary>
        private bool StartMetalStep(bool forward)
        {
            MetalRunController run = MetalRun;
            if (run == null) return false;

            // 仿真在途令牌会与单步手动帧号冲突；先让操作员确认丢弃，再清空执行
            bool discardInFlight = false;
            int inFlight = run.GetSimInFlightCount();
            if (inFlight > 0)
            {
                string message = "仿真有 " + inFlight + " 片在途，单步将丢弃这些仿真令牌，是否继续？";
                if (MessageBox.Show(message, "单步", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                    return true;
                discardInFlight = true;
            }

            btn_Prev.Enabled = false;
            btn_next.Enabled = false;

            Task.Run(() =>
            {
                string error = null;
                bool ok = false;
                try
                {
                    ok = run.Step(forward, discardInFlight, out error);
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                if (IsDisposed) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (!ok) MessageBox.Show(error ?? "单步执行失败");
                        RefreshView();   // 成功也要刷新：任一事件订阅者异常时按钮不能卡死
                    }));
                }
                catch (ObjectDisposedException) { }
            });

            return true;
        }

        private void switch_LightOnOff_Click(object sender, EventArgs e)
        {
            Project.Instance.LightOnOff = switch_LightOnOff.Checked;
            VM.BaseServer?.thd_LightControl.ReleaseSemaphore();
        }

        private void btn_Reset_Click(object sender, EventArgs e)
        {
            DialogResult result = System.Windows.Forms.MessageBox.Show("CCD软件复位？", "询问", MessageBoxButtons.YesNo);
            if (result == DialogResult.No) return;
            VM.BaseServer.Reset();
        }

        private void btn_FilmRollSwitch_Click(object sender, EventArgs e)
        {
            MetalRunController run = MetalRun;
            if (run != null)
            {
                if (run.State == MetalRunState.Stopping)
                {
                    string abortError;
                    if (!run.AbortStopping(out abortError))
                        MessageBox.Show(abortError ?? "全部中断失败");
                    return;
                }

                if (run.State == MetalRunState.Faulted)
                {
                    MessageBox.Show("当前为故障态，请重启软件。");
                    return;
                }

                if (run.State == MetalRunState.Idle)
                {
                    string startError;
                    if (!run.StartFilmRoll(input_FilmRoll.Text, out startError))
                        MessageBox.Show(startError ?? "开始膜卷失败");
                    return;
                }

                if (run.IsEndPending)
                {
                    string cancelError;
                    if (run.CancelEndRoll(out cancelError)) return;

                    // 恢复运行失败（例如流程线程已退出）时不能把用户困在“取消结束”上。
                    if (MessageBox.Show((cancelError ?? "取消结束失败") +
                            Environment.NewLine + Environment.NewLine +
                            "恢复运行失败，是否改为结束膜卷并清场？",
                            "结束膜卷", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    {
                        MetalRunPending ignored;
                        string endError;
                        if (run.EndFilmRoll(true, out ignored, out endError) == EndRollResult.Failed)
                            MessageBox.Show(endError ?? "结束膜卷失败");
                    }
                    return;
                }

                MetalRunPending pending;
                string error;
                EndRollResult result = run.EndFilmRoll(false, out pending, out error);

                if (result == EndRollResult.NeedsConfirm)
                {
                    string message =
                        "当前有 " + pending.InFlightProductCount + " 片在途产品（已过线扫、尚未产生尺寸帧）。" +
                        Environment.NewLine + Environment.NewLine +
                        "是：忽略这些在途产品并停止，尺寸工位不再处理后续触发。" + Environment.NewLine +
                        "否：取消结束，继续运行。";
                    if (MessageBox.Show(message, "结束膜卷", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                            MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    {
                        string cancelError;
                        if (!run.CancelEndRoll(out cancelError))
                            MessageBox.Show(cancelError ?? "取消结束失败");
                        return;
                    }

                    result = run.EndFilmRoll(true, out pending, out error);
                }

                if (result == EndRollResult.Failed)
                    MessageBox.Show(error ?? "结束膜卷失败");
                return;
            }

            if (!Project.Instance.Is_MojuanStart)
            {
                //开始膜卷
                VM.BaseServer.StartFilmRoll(input_FilmRoll.Text);
            }
            else
            {
                //结束膜卷
                VM.BaseServer.StopFilmRoll();
            }
        }


        public override void RefreshView()
        {
            // StateChanged 可能来自后台排空线程；未建句柄或已释放时不能再 Invoke。
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke((MethodInvoker)RefreshView); }
                catch (ObjectDisposedException) { }
                return;
            }

            ExecuteMethodClass.ExecuteMethod(() =>
            {
                this.Invoke((EventHandler)delegate
                {
                    btn_run.Checked = Project.Instance.Is_Run;
                    btn_AutoSim.Checked = Project.Instance.Is_simulation;
                    // 模式只读：不能用点击切换，但必须保持 Enabled —— WinForms 的 ToolTip 不会为禁用控件弹出。
                    // 因此这里不 Disabled，改由 btn_AutoSim_Click 把选中态拉回配置值。
                    btn_AutoSim.Enabled = true;
                    toolTips.SetToolTip(btn_AutoSim, Project.Instance.Is_simulation ? "仿真模式" : "自动模式");
                    btn_FilmRollSwitch.Checked = Project.Instance.Is_MojuanStart;
                    switch_LightOnOff.Checked = Project.Instance.LightOnOff;

                    MetalRunController run = MetalRun;
                    if (run != null)
                    {
                        UpdateMetalToolbar(run);
                        return;
                    }

                    if (Project.Instance.Is_simulation)
                    {
                        if (Project.Instance.Is_MojuanStart)
                        {
                            input_FilmRoll.Text = Project.Instance.systemInfo.currentMojuanhao;
                            btn_AutoSim.Enabled = true;
                            btn_Prev.Enabled = false;
                            btn_next.Enabled = false;
                            input_FilmRoll.Enabled = false;
                            btn_Reset.Enabled = false;
                        }
                        else
                        {
                            btn_AutoSim.Enabled = true;
                            btn_Prev.Enabled = true;
                            btn_next.Enabled = true;
                            input_FilmRoll.Enabled = true;
                            btn_Reset.Enabled = true;
                        }

                        if (Project.Instance.Is_Run)
                        {
                            switch_LightOnOff.Enabled = false;
                            btn_AutoSim.Enabled = true;
                            btn_Prev.Enabled = false;
                            btn_next.Enabled = false;
                        }
                        else
                        {
                            switch_LightOnOff.Enabled = true;
                            btn_AutoSim.Enabled = true;
                            btn_Prev.Enabled = true;
                            btn_next.Enabled = true;
                        }
                    }
                    else
                    {
                        if (Project.Instance.Is_MojuanStart)
                        {
                            input_FilmRoll.Text = Project.Instance.systemInfo.currentMojuanhao;
                            btn_AutoSim.Enabled = true;
                            btn_Prev.Enabled = false;
                            btn_next.Enabled = false;
                            input_FilmRoll.Enabled = false;
                            btn_Reset.Enabled = false;
                        }
                        else
                        {
                            btn_AutoSim.Enabled = true;
                            btn_Prev.Enabled = true;
                            btn_next.Enabled = true;
                            input_FilmRoll.Enabled = true;
                            btn_Reset.Enabled = true;
                        }

                        if (Project.Instance.Is_Run)
                        {
                            switch_LightOnOff.Enabled = false;                        
                        }
                        else
                        {
                            switch_LightOnOff.Enabled = true;
                        }
                    }
                
                });

            });
        }

        private MetalRunController MetalRun
        {
            get
            {
                Server_五金模切 metal = VM.BaseServer as Server_五金模切;
                return metal == null ? null : metal.RunControl;
            }
        }

        /// <summary>
        /// 五金工具栏：按钮可用性完全来自控制器，不在界面里重新推断运行状态。
        /// </summary>
        private void UpdateMetalToolbar(MetalRunController run)
        {
            MetalRunButtons buttons = run.GetButtons();
            bool started = run.State != MetalRunState.Idle;

            btn_run.Visible = true;
            btn_run.Enabled = buttons.CanTogglePause;
            btn_run.Checked = run.State == MetalRunState.Running;

            btn_FilmRollSwitch.Visible = true;
            btn_FilmRollSwitch.Enabled = buttons.CanStartRoll || buttons.CanEndRoll;
            btn_FilmRollSwitch.Checked = started;
            btn_FilmRollSwitch.CheckedText = buttons.EndRollText;
            if (started && !input_FilmRoll.Focused) input_FilmRoll.Text = Project.Instance.systemInfo.currentMojuanhao;

            input_FilmRoll.Enabled = buttons.CanEditRollName;
            switch_LightOnOff.Enabled = !started;

            // 自动模式没有“上一片/下一片”语义，直接隐藏；仿真暂停时才显示
            bool showStep = Project.Instance.Is_simulation;
            btn_Prev.Visible = showStep;
            btn_next.Visible = showStep;
            btn_Prev.Enabled = showStep && buttons.CanStepPrev;
            btn_next.Enabled = showStep && buttons.CanStepNext;

            // 五金没有裁切纠偏/软复位入口；隐藏而不是留着误点
            btn_Reset.Visible = false;
            btn_ClearCutData.Visible = false;

            UpdateSwitchRollButton(buttons, started);

            btn_AutoSim.Enabled = true;
            btn_AutoSim.Checked = Project.Instance.Is_simulation;
            toolTips.SetToolTip(btn_AutoSim, Project.Instance.Is_simulation ? "仿真模式" : "自动模式");
            toolTips.SetToolTip(btn_run, run.State == MetalRunState.Running
                ? "暂停（只暂停视觉流程，PLC 结果发布不停止）"
                : run.IsFaultPaused ? "故障暂停：排除故障后继续" : "继续");
            toolTips.SetToolTip(btn_FilmRollSwitch,
                run.State == MetalRunState.Stopping ? "全部中断：清空剩余队列并结束膜卷" :
                run.IsEndPending ? "取消结束：继续运行" :
                buttons.EndRollText);
        }

        private void btn_ClearCutData_Click(object sender, EventArgs e)
        {
            DialogResult result = System.Windows.Forms.MessageBox.Show("是否清除纠偏队列？", "询问", MessageBoxButtons.YesNo);
            if (result == DialogResult.No)
            {       
                return;
            }
            VM.BaseServer.ClearCutData(true);
        }
    }


}
