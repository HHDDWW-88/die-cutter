using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Diagnostics;
using System.Threading;
using Frame_Core.业务类;

namespace Frame_Core
{

    public static class MyMetrics
    {
    
        // 复用同一个 Process 实例
        private static readonly System.Diagnostics.Process _p = System.Diagnostics.Process.GetCurrentProcess();

        private static readonly PerformanceCounter _pcMem =
           new PerformanceCounter("Process", "Working Set - Private", _p.ProcessName);

        public static double fWorkingSetMBValue = 0;
        public static double fCpuValue = 0;

        
        #region  内存：对齐任务管理器“内存”列（专用工作集）
        /// <summary>
        /// 与任务管理器“内存”列完全一致（专用工作集，单位 MB，保留 2 位小数）
        /// </summary>
        public static double GetPrivateWorkingSetMB()
        {
            // 第一次拿值可能为 0，强制 NextValue 一次
            double kb = _pcMem.NextValue();
            fWorkingSetMBValue = Math.Round(kb / 1024.0 / 1024.0, 2);
            return fWorkingSetMBValue;
        }
        #endregion

        #region  CPU：对齐任务管理器“CPU”列（单核归一化）
        private static TimeSpan _prevCpu;
        private static DateTime _prevUtc;
        private static bool _inited;

        /// <summary>
        /// 与任务管理器“CPU”列一致：100 表示单核跑满，保留 2 位小数
        /// </summary>
        public static double GetCpuPercentLikeTaskManager()
        {
            if (!_inited)   // 第一次强制采样 50 ms，避免返回 0
            {
                _p.Refresh();
                _prevCpu = _p.TotalProcessorTime;
                _prevUtc = DateTime.UtcNow;
                Thread.Sleep(50);
                _inited = true;
            }

            _p.Refresh();
            var newCpu = _p.TotalProcessorTime;
            var newUtc = DateTime.UtcNow;

            double cpuMs = (newCpu - _prevCpu).TotalMilliseconds;
            double wallMs = (newUtc - _prevUtc).TotalMilliseconds;

            // 任务管理器把 100 % 定义为“单核跑满”，所以除以核心数
            double singleCorePct = cpuMs / wallMs / Environment.ProcessorCount * 100.0;

            _prevCpu = newCpu;
            _prevUtc = newUtc;
            fCpuValue = Math.Round(singleCorePct, 2);
            return fCpuValue;
        }
        #endregion
    }
    public class StateManage
    {

        public static StatusLevel DiskInterval = StatusLevel.Normal;
        public static string DiskSpace = "";

        static bool firstExecute = true;
        static DateTime diskUpdateTime = DateTime.Now;
        /// <summary>
        /// 驱动器检测空间1为>30%，2为5%-30%，0为<5%
        /// </summary>
        /// <param name="diskInterval"></param>
        /// <param name="diskSpace"></param>
        /// <returns></returns>
        public static bool CheckDriveFreeSpace()
        {
            bool disk_flag = false;
            try
            {
                DateTime currentTime = DateTime.Now;
                TimeSpan t_HourSpan = currentTime.Subtract(diskUpdateTime);
                if (t_HourSpan.Minutes >= 1 || firstExecute)
                {
                    firstExecute = false;
                    diskUpdateTime = currentTime;

                    //检测磁盘状态
                    DriveInfo[] Drives = DriveInfo.GetDrives();

                    // 磁盘检查跟随“路径设置”的生产数据根，而不是旧的盘符参数
                    string dataRootDrive = string.IsNullOrEmpty(Project.Instance.paramPathSet.initProdDataPath)
                        ? null
                        : Path.GetPathRoot(Project.Instance.paramPathSet.initProdDataPath);
                    foreach (DriveInfo di in Drives)
                    {

                        if (dataRootDrive != null && di.Name.Equals(dataRootDrive, StringComparison.OrdinalIgnoreCase))
                        {
                            double Percent = (double)di.AvailableFreeSpace / (double)di.TotalSize * 100;
                            DiskSpace = Percent.ToString("F2");
                            DiskSpace = $"{DiskSpace}%";
                            if (Percent > 30)
                            {
                                DiskInterval = StatusLevel.Normal;
                                disk_flag = true;
                            }
                            else if (Percent <= 30 && Percent > 5)
                            {
                                DiskInterval = StatusLevel.Warning;
                                disk_flag = true;
                            }
                            else if (Percent <= 5)
                            {
                                DiskInterval = StatusLevel.Alarm;
                                disk_flag = true;
                            }

                            // 达到容量上限：先弹窗提示备份/手动清理，再按设置清理最旧日期的生产图片
                            double usedPercent = 100.0 - Percent;
                            // 上限固定不超过 90%，防止旧配置里的更大值绕过清理阈值
                            int limitPercent = Math.Min(Math.Max(Project.Instance.driveParameter.DriveCapacityLimit, 1), 90);
                            // 迟滞复位：回落到清理目标以下才允许下次超限重新弹，避免阈值附近震荡刷屏
                            double rearmPercent = Math.Min(limitPercent, Math.Max(1, Project.Instance.driveParameter.CleanupTargetPercent));
                            if (usedPercent >= limitPercent)
                            {
                                if (!Project.Instance.driveParameter.IsShowedWarning)
                                {
                                    Project.Instance.driveParameter.IsShowedWarning = true;
                                    Project.Instance.driveParameter.Save();
                                    ShowCapacityWarning(di.Name, usedPercent, limitPercent);
                                }

                                if (Project.Instance.driveParameter.IsAutoCleanup)
                                {
                                    DiskCleanupService.RequestCleanup(
                                        Project.Instance.paramPathSet.initProdDataPath,
                                        Project.Instance.paramPathSet.ProductMojuanPath,
                                        limitPercent);
                                }
                            }
                            else if (Project.Instance.driveParameter.IsShowedWarning && usedPercent < rearmPercent)
                            {
                                // 使用率已回落并留出迟滞，重置标记，下次超限重新提示
                                Project.Instance.driveParameter.IsShowedWarning = false;
                                Project.Instance.driveParameter.Save();
                            }

                            if (Project.Instance.driveParameter.IsAlarm && usedPercent > limitPercent)
                            {
                                TJBJInfo.AlarmWriteState(AlarmName.磁盘报警, di.Name, StopAlarmStateEnum.停机,
                                    $"磁盘：{di.Name} 已使用率为 {usedPercent:F2} %，已达到设定值 {limitPercent} %，请更换磁盘",
                                    AlertRepeatPolicy.Once);
                            }
                            else
                            {
                                TJBJInfo.AlarmClear(AlarmName.磁盘报警, di.Name);
                            }



                        }
                    }
                }
            }
            catch (Exception)
            {


            }
       
            return disk_flag;
        }

        /// <summary>
        /// 磁盘容量弹窗提示。
        /// MessageBox 放到后台线程：状态栏刷新频率高，不能在 UI 线程等待用户点确定。
        /// DefaultDesktopOnly 让无主窗体的弹窗显示在最前，避免被主界面盖住。
        /// </summary>
        private static void ShowCapacityWarning(string driveName, double usedPercent, int limitPercent)
        {
            Task.Run(() =>
            {
                try
                {
                    string cleanupText = Project.Instance.driveParameter.IsAutoCleanup
                        ? $"系统将在 {DiskCleanupService.GetWarningBufferMinutes()} 分钟后自动删除最旧日期的生产图片，" +
                          $"清理到 {DiskCleanupService.GetTargetPercent()}% 以下。"
                        : "自动清理未开启，请人工清理或备份旧数据。";

                    MessageBox.Show(
                        $"磁盘 {driveName} 已使用 {usedPercent:F1}%，达到设定上限 {limitPercent}%。\r\n" +
                        "请先备份或手动清理旧数据。\r\n" + cleanupText,
                        "磁盘容量警告",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button1,
                        MessageBoxOptions.DefaultDesktopOnly);
                }
                catch (Exception ex)
                {
                    MessageNotify.AddErrorLog("【磁盘清理】弹出容量警告失败", ex);
                }
            });
        }



    }




}
