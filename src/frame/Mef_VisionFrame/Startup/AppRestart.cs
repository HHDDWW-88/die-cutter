using Frame_Core;
using LogTool;
using System;
using System.Windows.Forms;
using Process = System.Diagnostics.Process;
using ProcessStartInfo = System.Diagnostics.ProcessStartInfo;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 应用重启协调器：运行模式切换、配方切换等需要重启生效的场景共用。
    ///
    /// 调用方先保存需要生效的配置，调度本引导进程；旧进程随后释放设备并退出，
    /// 带 --relaunch 参数的独立引导进程等待旧 PID 结束后
    /// 以 --restart 拉起新进程，避免出现：
    /// 1. Application.Exit 触发主窗体关闭确认/拦截，旧进程不退出；
    /// 2. 新旧进程短暂并存时争用相机、PLC、日志文件与仿真服务端端口。
    /// </summary>
    internal static class AppRestart
    {
        private const int OldProcessExitTimeoutMs = 60000;
        private const string RelaunchArg = "--relaunch";

        /// <summary>启动 relaunch 引导进程；本进程随后负责释放设备并退出。</summary>
        public static bool TryScheduleRelaunch(out string error)
        {
            error = null;
            try
            {
                Process current = Process.GetCurrentProcess();
                // 必须走 ShellExecute：.NET Framework 的 UseShellExecute=false 走 CreateProcess 会继承
                // 父进程全部可继承句柄；仿真 PLC 的 9600 监听 socket 会被带入引导进程和新进程，
                // 旧进程退出后端口仍被占用，切回仿真时体检报端口 9600 已被占用。
                var psi = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    Arguments = RelaunchArg + " " + current.Id
                };
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>识别 --relaunch &lt;旧进程PID&gt; 启动参数。</summary>
        public static bool TryGetRelaunchPid(string[] args, out int pid)
        {
            pid = 0;
            if (args == null) return false;

            for (int i = 1; i + 1 < args.Length; i++)
            {
                if (string.Equals(args[i], RelaunchArg, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(args[i + 1], out pid)
                    && pid > 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>引导进程主流程：等旧进程退出后再拉起新进程。</summary>
        public static void RunRelaunchHelper(int oldPid)
        {
            try
            {
                bool exited;
                try
                {
                    using (Process oldProcess = Process.GetProcessById(oldPid))
                    {
                        exited = oldProcess.WaitForExit(OldProcessExitTimeoutMs);
                    }
                }
                catch (ArgumentException)
                {
                    // 旧进程已不存在，视为已退出。
                    exited = true;
                }

                if (!exited)
                {
                    MessageBox.Show(
                        "旧进程未在 " + (OldProcessExitTimeoutMs / 1000) + " 秒内退出，已取消自动重启。",
                        "重启失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                // 同上：避免继承句柄，保证新进程不会带着旧进程的 socket 启动。
                var psi = new ProcessStartInfo
                {
                    FileName = Application.ExecutablePath,
                    WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory,
                    UseShellExecute = true,
                    Arguments = "--restart"
                };
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "自动重启失败：" + ex.Message + Environment.NewLine + "请手动启动软件。",
                    "重启失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>释放设备与日志后直接退出当前进程，不触发主窗体关闭确认。</summary>
        public static void ReleaseDevicesAndExit()
        {
            try
            {
                Project.Instance.Close_Dev();
            }
            catch (Exception ex)
            {
                try { Log4netRecord.ErrorLog.Error("重启前释放设备异常", ex); } catch { }
            }

            try { log4net.LogManager.Flush(2000); } catch { }
            try { log4net.LogManager.Shutdown(); } catch { }
            Environment.Exit(0);
        }
    }
}
