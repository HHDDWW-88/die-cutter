using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Frame_Core;
using Frame_Core.业务类;

namespace Mef_VisionFrame
{
    static class Program
    {
        /// <summary>
        /// 应用程序的主入口点。
        /// </summary>
        [STAThread]
        static void Main()
        {
            // 统一参数根路径：所有基于 Environment.CurrentDirectory 的配置/插件路径都以程序目录为准，
            // 避免 Release 从其它工作目录启动时“保存到一个目录、重启后读另一个目录”。
            Environment.CurrentDirectory = AppDomain.CurrentDomain.BaseDirectory;

            string[] startupArgs = Environment.GetCommandLineArgs();

            // relaunch 引导模式：只等旧进程退出后拉起新进程，不初始化任何业务与设备。
            int relaunchPid;
            if (AppRestart.TryGetRelaunchPid(startupArgs, out relaunchPid))
            {
                AppRestart.RunRelaunchHelper(relaunchPid);
                return;
            }

            // 必须在任何 MessageBox/窗体创建之前安装：后台线程与 UI 线程都要留下崩溃日志
            Mef_VisionFrame.Diagnostics.UnattendedGuard.Install();

            // 自重启场景：由 relaunch 引导在旧进程退出后拉起新进程并带 --restart，
            // 新进程放行单实例检查（引导进程可能尚未完全退出）。
            bool restarting = startupArgs.Any(a => string.Equals(a, "--restart", StringComparison.OrdinalIgnoreCase));
            if (!restarting && System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName).Length > 1)
            {
                System.Windows.Forms.MessageBox.Show("已有另一個程序在运行！", "提示信息");
                Application.Exit();
            }
            else
            {
                // 启动自检：配置缺失不阻断启动（各参数会退化到默认值），
                // 但必须把缺失项告诉操作员，否则会出现"能启动、但什么都不工作"。
                try
                {
                    List<string> problems = Frame_Core.StartupPreflight.Validate();
                    if (problems.Count > 0)
                    {
                        string text = "以下配置缺失，程序将以默认值继续启动："
                            + Environment.NewLine + Environment.NewLine
                            + string.Join(Environment.NewLine, problems.ToArray());
                        MessageBox.Show(text, "配置不完整", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("启动自检异常（不影响启动）：" + ex.Message, "配置检查",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                //注入并激活HSL
                bool result = HookHSL.HSLAuthorization.SetAuthorizationCode();
                if (!result)
                    MessageBox.Show("通讯模块加载失败", "失败", MessageBoxButtons.OK, MessageBoxIcon.Error);

                //加载插件        
                // pluginservice.CreateAllPlugins();
                PluginService.InitializPlugin();
                PluginService.BuildContainer();
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                // WinForm 统一样式的唯一接线点：
                // Frame_Core 只暴露 Action<Form>，不引用 UI 层；样式实现留在 Frame_UI.WinForms。
                // 未接线前所有窗体按各自 Designer 渲染，接线后全局一致。
                Frame_Core.FormStylingHook.OnFormCreated = Frame_UI.WinForms.WinFormsThemeApplier.Apply;

                // WPF 同理：Frame_Core 只暴露 Action<Window>，实现留在 Frame_UI.Wpf。
                Frame_Core.WpfStylingHook.OnWindowCreated = Frame_UI.Wpf.ThemeScope.Ensure;

                // 图标对比墨色同样按令牌解析：Frame_Core 不能引用 Frame_UI，走外部注入
                Frame_Core.ToolGlyph.ContrastInkResolver = delegate(System.Drawing.Color background)
                {
                    double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255d;
                    bool light = Frame_UI.ThemeService.CurrentThemeName == Frame_UI.UiThemeCatalog.LightThemeName;
                    if (luminance > 0.62)
                    {
                        return light
                            ? Frame_UI.WinForms.ColorBridge.TextPrimary
                            : Frame_UI.WinForms.ColorBridge.Canvas;
                    }
                    return light
                        ? Frame_UI.WinForms.ColorBridge.Canvas
                        : Frame_UI.WinForms.ColorBridge.TextPrimary;
                };

                // AntdUI 自绘控件不吃 BackColor/ForeColor，必须走它自己的全局开关。
                // 工艺视图链（FormCraftBase : AntdUI.Window）依赖这一步才会跟着变深色。
                Frame_UI.WinForms.AntdUiThemeAdapter.Apply(Frame_UI.ThemeService.Current);

                // 主题切换（深/浅）：启用运行期切换，切换时重刷 AntdUI 全局方案
                // 与所有已打开的 WinForm 窗体；WPF 侧由 ThemeScope 订阅同一事件。
                // 已知边界：个别把画刷固化进字段的视图（如调试卡片）需重新打开才能完全跟随。
                Frame_UI.ThemeService.EnableRuntimeSwitch();
                Frame_UI.ThemeService.ThemeChanged += delegate
                {
                    Frame_UI.WinForms.AntdUiThemeAdapter.Apply(Frame_UI.ThemeService.Current);
                    foreach (System.Windows.Forms.Form openForm in System.Windows.Forms.Application.OpenForms)
                    {
                        Frame_UI.WinForms.WinFormsThemeApplier.Apply(openForm);
                    }
                };

                // 仿真：必须在项目初始化之前挂上钩子（INIProject 内部按运行模式起仿真服务端）
                Mef_VisionFrame.Simulation.SimBootstrap.Attach();

                // 日志初始化/换路径失败改走统一告警；未接线时 LogTool 仍保留原弹窗。
                // 必须早于 INIProject：日志初始化异常发生在启动早期，不能退回模态框。
                LogTool.Log4netRecord.ErrorNotifier = (message, ex) =>
                    Frame_Core.业务类.AlertCenter.RaiseOnce(
                        "日志异常", "日志异常",
                        message + (ex == null ? "" : Environment.NewLine + ex),
                        Frame_Core.业务类.AlertPriority.Error);

                // 相机/光源/板卡等基础设施的告警统一投递到 AlertCenter，不再在 SDK 回调中弹模态框。
                FrameCommunity.DeviceAlertBridge.Notify = (key, title, message, level, mode, throttleMs) =>
                {
                    Frame_Core.业务类.AlertPriority pr = level == FrameCommunity.DeviceAlertLevel.Error
                        ? Frame_Core.业务类.AlertPriority.Error
                        : level == FrameCommunity.DeviceAlertLevel.Warning
                            ? Frame_Core.业务类.AlertPriority.Warning
                            : Frame_Core.业务类.AlertPriority.Info;
                    if (mode == FrameCommunity.DeviceAlertMode.Throttled)
                        Frame_Core.业务类.AlertCenter.RaiseThrottled(key, title, message,
                            throttleMs > 0 ? throttleMs : Frame_Core.业务类.AlertThrottle.DeviceFaultMs, pr);
                    else
                        Frame_Core.业务类.AlertCenter.RaiseOnce(key, title, message, pr);
                };
                FrameCommunity.DeviceAlertBridge.Resolve = key => Frame_Core.业务类.AlertCenter.Dismiss(key);

                // 初始化阶段与 UI 阶段分开：能不能进主界面在这里决定。
                // 失败时这里直接退出，不构造 Form_Main，也就不会装配 Server。
                if (!StartupBootstrap.Run()) return;

                // 运行模式已在 INIProject 中读取；告知异常兜底，之后 UI 异常才能区分仿真/生产
                Mef_VisionFrame.Diagnostics.UnattendedGuard.SetRunMode(Project.Instance.systemInfo.RunMode);

                Application.Run(new Form_Main());
            }
         
        }
    }
}
