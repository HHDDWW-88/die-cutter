using Frame_Core;
using Frame_Core.业务类;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mef_VisionFrame.Diagnostics
{
    /// <summary>
    /// 无人值守异常兜底。
    ///
    /// 能阻止进程退出的只有“捕获到具体线程”的异常：
    /// - UI 线程：ThreadException，仿真模式记录后继续消息循环；
    /// - 任务线程：UnobservedTaskException，记录并标记已观察；
    /// - 后台线程 CLR 未处理异常无法阻止终止，只能留下崩溃日志，由外部看门狗重启。
    /// </summary>
    internal static class UnattendedGuard
    {
        private static readonly object _logSync = new object();
        private static bool _modeKnown;
        private static bool _simulation;

        public static void Install()
        {
            // 必须在任何窗体创建之前设置，否则会抛 InvalidOperationException
            try { Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException); }
            catch (InvalidOperationException) { }

            Application.ThreadException -= OnThreadException;
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException -= OnAppDomainException;
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }

        /// <summary>启动初始化完成后调用，之后才能区分仿真/生产模式。</summary>
        public static void SetRunMode(RunModeEnum mode)
        {
            _simulation = mode == RunModeEnum.Simulation;
            _modeKnown = true;
        }

        private static void OnThreadException(object sender, System.Threading.ThreadExceptionEventArgs e)
        {
            WriteCrash("UI线程未处理异常", e.Exception);

            if (_modeKnown && _simulation)
            {
                // 仿真无人值守：记录后继续消息循环，不让一次界面异常结束整个长跑
                return;
            }

            // 自动模式无人值守：按异常签名 60 秒内只提示一次，不反复弹模态框；
            // 崩溃详情始终已写入独立 Crash 日志与 AppLog。
            try
            {
                string signature = (e.Exception.GetType().FullName ?? "Exception") + "|"
                    + (e.Exception.TargetSite == null ? "" :
                        (e.Exception.TargetSite.DeclaringType == null ? "" : e.Exception.TargetSite.DeclaringType.FullName)
                        + "." + e.Exception.TargetSite.Name);
                AlertCenter.RaiseThrottled("UI线程异常_" + signature, "UI线程异常",
                    e.Exception.GetType().Name + "：" + e.Exception.Message,
                    AlertThrottle.DataFaultMs, AlertPriority.Error);
            }
            catch
            {
                // 告警通道自身异常不能制造第二层异常
            }
        }

        private static void OnAppDomainException(object sender, UnhandledExceptionEventArgs e)
        {
            WriteCrash("后台线程未处理异常（进程即将终止）", e.ExceptionObject as Exception);
            try { log4net.LogManager.Flush(2000); } catch { }
        }

        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            WriteCrash("未观察的任务异常", e.Exception);
            try { e.SetObserved(); } catch { }
        }

        /// <summary>
        /// 独立崩溃日志：log4net 在 Project.INIProject 内才初始化，启动早期可能不可用。
        /// 日志自身任何异常都必须吞掉，不能在异常钩子里再抛。
        /// </summary>
        private static void WriteCrash(string title, Exception ex)
        {
            try
            {
                DateTime now = DateTime.Now;
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("===== " + now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " =====");
                sb.AppendLine("类型：" + title);
                sb.AppendLine("线程：" + System.Threading.Thread.CurrentThread.Name
                              + " (#" + System.Threading.Thread.CurrentThread.ManagedThreadId + ")");
                sb.AppendLine("进程运行：" + (DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).ToString());
                sb.AppendLine("GC 内存：" + GC.GetTotalMemory(false) + " 字节");
                sb.AppendLine("异常：" + (ex == null ? "(无托管异常)" : ex.ToString()));
                sb.AppendLine();

                string line = sb.ToString();
                lock (_logSync)
                {
                    try
                    {
                        string path = BuildLogPath(now);
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        File.AppendAllText(path, line, Encoding.UTF8);
                    }
                    catch
                    {
                        // 程序目录不可写时退回临时目录，仍然留下崩溃线索
                        string fallback = Path.Combine(Path.GetTempPath(),
                            "Mef_VisionFrame_Crash_" + now.ToString("yyyyMMdd") + ".log");
                        File.AppendAllText(fallback, line, Encoding.UTF8);
                    }
                }

                // 有 log4net 时再补一份到现场日志；未初始化/失败都不影响上面那份
                try { LogTool.AppLog.Error("[" + title + "]", ex); } catch { }
            }
            catch
            {
                // 崩溃日志失败时不能再抛
            }
        }

        private static string BuildLogPath(DateTime now)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(baseDir))
                    return Path.Combine(baseDir, "Log", "Crash_" + now.ToString("yyyyMMdd") + ".log");
            }
            catch { }

            return Path.Combine(Path.GetTempPath(), "Mef_VisionFrame_Crash_" + now.ToString("yyyyMMdd") + ".log");
        }
    }
}
