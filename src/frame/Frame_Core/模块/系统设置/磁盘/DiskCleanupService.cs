using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Frame_Core.业务类;

namespace Frame_Core
{
    /// <summary>
    /// 生产图片自动清理。
    ///
    /// 触发：磁盘使用率达到“磁盘容量上限”后，由状态栏磁盘检查发起。
    /// 行为：先留一段缓冲期给人备份/手动清理；仍未回落到上限以下时，
    ///       按日期目录从旧到新，只删除图像文件（CSV/ini 等生产数据保留），
    ///       删除到使用率低于目标值即停。
    /// 安全：只处理数据根下形如 yyyy.MM.ddMainMachine / yyyy.MM.ddSlaveMachine 的日期目录；
    ///       跳过当天目录、当前正在写入的膜卷所在日期目录、待检目录；
    ///       复检NG默认永久保留；复检OK/已忽略按保留天数；
    ///       不跟随重解析点；与待检处置共用数据根锁。
    /// </summary>
    public static class DiskCleanupService
    {
        /// <summary>生产日期目录名，例如 2026.12.04MainMachine。</summary>
        private static readonly Regex DateDirectoryRegex =
            new Regex(@"^\d{4}\.\d{2}\.\d{2}(MainMachine|SlaveMachine)$", RegexOptions.Compiled);

        /// <summary>0 表示空闲，1 表示清理任务进行中。</summary>
        private static int _running;

        /// <summary>下一次允许请求清理的时刻。清理无进展时用它退避。</summary>
        private static DateTime _nextAllowedUtc = DateTime.MinValue;

        /// <summary>一次清理使用的策略快照，避免后台线程反复读 Project。</summary>
        private sealed class CleanupOptions
        {
            public int TargetPercent;
            public int WarningBufferMinutes;
            public int RetryMinutes;
            public int NoProgressBackoffMinutes;
            public int RetainReviewedDays;
            public int RetainReviewNgDays;
        }

        /// <summary>弹窗文案用：当前配置的缓冲分钟数。</summary>
        public static int GetWarningBufferMinutes()
        {
            DriveParameter drive = Project.Instance == null ? null : Project.Instance.driveParameter;
            if (drive == null) return ImageRetentionPolicy.DefaultCleanupWarningBufferMinutes;
            return Math.Max(0, drive.CleanupWarningBufferMinutes);
        }

        /// <summary>弹窗文案用：当前配置的清理目标百分比。</summary>
        public static int GetTargetPercent()
        {
            DriveParameter drive = Project.Instance == null ? null : Project.Instance.driveParameter;
            if (drive == null) return ImageRetentionPolicy.DefaultCleanupTargetPercent;
            return Math.Min(90, Math.Max(1, drive.CleanupTargetPercent));
        }

        /// <summary>
        /// 请求一次自动清理（非阻塞）。重复调用会因防重入/退避限制直接返回。
        /// </summary>
        /// <param name="dataRoot">生产数据根目录（initProdDataPath）。</param>
        /// <param name="currentMojuanPath">当前膜卷目录，其所在日期目录不会被清理。</param>
        /// <param name="triggerPercent">触发清理的磁盘使用率上限。</param>
        public static void RequestCleanup(string dataRoot, string currentMojuanPath, int triggerPercent)
        {
            if (string.IsNullOrWhiteSpace(dataRoot)) return;

            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;

            if (DateTime.UtcNow < _nextAllowedUtc)
            {
                Interlocked.Exchange(ref _running, 0);
                return;
            }

            CleanupOptions options = LoadOptions(triggerPercent);

            Task.Run(() =>
            {
                bool needBackoff = false;
                try
                {
                    needBackoff = CleanupCore(dataRoot, currentMojuanPath, triggerPercent, options);
                }
                catch (Exception ex)
                {
                    MessageNotify.AddErrorLog("【磁盘清理】自动清理异常", ex);
                }
                finally
                {
                    _nextAllowedUtc = DateTime.UtcNow.AddMinutes(
                        needBackoff ? options.NoProgressBackoffMinutes : options.RetryMinutes);
                    Interlocked.Exchange(ref _running, 0);
                }
            });
        }

        /// <summary>返回 true 表示没有进展，下一次要用退避间隔，避免反复扫描。</summary>
        private static bool CleanupCore(string dataRoot, string currentMojuanPath,
            int triggerPercent, CleanupOptions options)
        {
            string root = NormalizeDirectory(dataRoot);
            if (!Directory.Exists(root))
            {
                MessageNotify.AddErrorLog($"【磁盘清理】生产数据根不存在：{root}");
                return true;
            }

            // 缓冲期：分段检查使用率，用户已手动清理则直接放弃
            DateTime deadline = DateTime.UtcNow.AddMinutes(Math.Max(0, options.WarningBufferMinutes));
            while (DateTime.UtcNow < deadline)
            {
                double waitPercent = GetUsedPercent(root);
                if (waitPercent < 0 || waitPercent < triggerPercent)
                {
                    MessageNotify.AddDebugLog($"【磁盘清理】缓冲期内使用率已降到 {waitPercent:F2}%，取消自动清理");
                    return false;
                }
                Thread.Sleep(10000);
            }

            double used = GetUsedPercent(root);
            if (used < 0 || used < triggerPercent)
            {
                MessageNotify.AddDebugLog($"【磁盘清理】缓冲结束时使用率 {used:F2}%，无需清理");
                return false;
            }

            string excludeDateDir = GetTopLevelDirectoryName(root, currentMojuanPath);
            List<string> candidates = GetDateDirectories(root, excludeDateDir);
            if (candidates.Count == 0)
            {
                MessageNotify.AddErrorLog($"【磁盘清理】使用率 {used:F2}% 已超上限，但没有可清理的日期目录；请人工更换或清理磁盘");
                return true;
            }

            MessageNotify.AddDebugLog($"【磁盘清理】开始：使用率 {used:F2}%，目标 {options.TargetPercent}%，可清理日期目录 {candidates.Count} 个");

            int cleanedDirs = 0;
            long deletedFiles = 0;
            long skippedReviewDirs = 0;
            bool reachedTarget = false;

            foreach (string dir in candidates)
            {
                double before = used;
                int skipped;
                int deleted;

                // 与待检处置共用数据根锁：按日期目录短锁，避免长时间阻塞界面操作
                lock (ImageStorageLock.Get(root))
                {
                    deleted = DeleteImagesInDirectory(dir, options, out skipped);
                    RemoveEmptyDirectories(dir);
                }

                deletedFiles += deleted;
                skippedReviewDirs += skipped;
                cleanedDirs++;

                used = GetUsedPercent(root);
                MessageNotify.AddDebugLog($"【磁盘清理】{Path.GetFileName(dir)} 删除 {deleted} 张，跳过待检目录 {skipped} 个，当前使用率 {(used < 0 ? "未知" : used.ToString("F2") + "%")}");
                AppendCleanupRecord(root, Path.GetFileName(dir), deleted, skipped, before, used);

                if (used >= 0 && used < options.TargetPercent)
                {
                    reachedTarget = true;
                    break;
                }
            }

            if (reachedTarget)
            {
                try { TJBJInfo.AlarmClear(AlarmName.磁盘报警, root); } catch { }
                MessageNotify.AddDebugLog($"【磁盘清理】完成：清理 {cleanedDirs} 个日期目录、删除 {deletedFiles} 张图、跳过待检目录 {skippedReviewDirs} 个，使用率 {(used < 0 ? "未知" : used.ToString("F2") + "%")}");
                return false;
            }

            used = GetUsedPercent(root);
            string usedText = used < 0 ? "未知" : used.ToString("F2") + "%";
            MessageNotify.AddErrorLog($"【磁盘清理】已清理 {cleanedDirs} 个日期目录、删除 {deletedFiles} 张图、跳过待检目录 {skippedReviewDirs} 个，使用率仍为 {usedText}；待检图不会自动清理，请人工处置或更换磁盘");
            WarnPendingReviewBacklog(root, usedText, options);
            return true;
        }

        private static CleanupOptions LoadOptions(int triggerPercent)
        {
            CleanupOptions options = new CleanupOptions();
            DriveParameter drive = Project.Instance == null ? null : Project.Instance.driveParameter;
            if (drive != null)
            {
                ImageRetentionPolicy.Normalize(drive);
                options.TargetPercent = drive.CleanupTargetPercent;
                options.WarningBufferMinutes = drive.CleanupWarningBufferMinutes;
                options.RetryMinutes = drive.CleanupRetryMinutes;
                options.NoProgressBackoffMinutes = drive.CleanupNoProgressBackoffMinutes;
                options.RetainReviewedDays = drive.RetainReviewedDays;
                options.RetainReviewNgDays = drive.RetainReviewNgDays;
            }
            else
            {
                options.TargetPercent = ImageRetentionPolicy.DefaultCleanupTargetPercent;
                options.WarningBufferMinutes = ImageRetentionPolicy.DefaultCleanupWarningBufferMinutes;
                options.RetryMinutes = ImageRetentionPolicy.DefaultCleanupRetryMinutes;
                options.NoProgressBackoffMinutes = ImageRetentionPolicy.DefaultCleanupNoProgressBackoffMinutes;
                options.RetainReviewedDays = ImageRetentionPolicy.DefaultRetainReviewedDays;
                options.RetainReviewNgDays = ImageRetentionPolicy.DefaultRetainReviewNgDays;
            }

            // 目标必须低于触发值，否则删一张就停或永远停不下来
            if (options.TargetPercent >= triggerPercent)
            {
                options.TargetPercent = Math.Max(1, triggerPercent - 5);
            }
            return options;
        }

        /// <summary>取出数据根下的日期目录（排除当天与正在写入的日期目录），按由旧到新排序。</summary>
        private static List<string> GetDateDirectories(string root, string excludeDateDir)
        {
            List<string> dirs = new List<string>();
            string today = DateTime.Now.ToString("yyyy.MM.dd");

            foreach (string dir in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(name) || !DateDirectoryRegex.IsMatch(name)) continue;
                if (name.StartsWith(today, StringComparison.Ordinal)) continue;   // 当天仍在写入
                if (!string.IsNullOrEmpty(excludeDateDir) &&
                    name.Equals(excludeDateDir, StringComparison.OrdinalIgnoreCase)) continue; // 当前膜卷目录
                dirs.Add(dir);
            }

            // 日期目录名定长补零，字典序即时间序
            dirs.Sort(StringComparer.Ordinal);
            return dirs;
        }

        /// <summary>当前膜卷路径相对数据根的第一级目录（日期目录）；不在数据根下返回 null。</summary>
        private static string GetTopLevelDirectoryName(string root, string currentMojuanPath)
        {
            if (string.IsNullOrWhiteSpace(currentMojuanPath)) return null;

            try
            {
                string fullPath = Path.GetFullPath(currentMojuanPath);
                if (!fullPath.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return null;

                string rest = fullPath.Substring(root.Length).Trim('\\');
                if (rest.Length == 0) return null;

                int index = rest.IndexOf('\\');
                return index >= 0 ? rest.Substring(0, index) : rest;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 递归删除目录下的图像文件，返回删除成功数量；非图像文件保持不动。
        /// “待检”整棵跳过；复检NG默认永久保留；复检OK/已忽略按保留天数。
        /// </summary>
        private static int DeleteImagesInDirectory(string directory, CleanupOptions options,
            out int skippedReviewDirs)
        {
            int deleted = 0;
            skippedReviewDirs = 0;
            DateTime now = DateTime.Now;

            Stack<KeyValuePair<string, int>> pending = new Stack<KeyValuePair<string, int>>();
            pending.Push(new KeyValuePair<string, int>(directory, 0));

            while (pending.Count > 0)
            {
                KeyValuePair<string, int> current = pending.Pop();
                string currentDir = current.Key;
                int retainDays = current.Value;

                try
                {
                    foreach (string sub in Directory.GetDirectories(currentDir))
                    {
                        string name = Path.GetFileName(sub);

                        if (string.Equals(name, "待检", StringComparison.OrdinalIgnoreCase))
                        {
                            skippedReviewDirs++;
                            continue;
                        }

                        int childRetainDays = retainDays;
                        if (string.Equals(name, "复检NG", StringComparison.OrdinalIgnoreCase))
                        {
                            // 0 = 永久保留，整棵目录不进入
                            if (options.RetainReviewNgDays <= 0) continue;
                            childRetainDays = options.RetainReviewNgDays;
                        }
                        else if (string.Equals(name, "复检OK", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(name, "已忽略", StringComparison.OrdinalIgnoreCase))
                        {
                            childRetainDays = options.RetainReviewedDays;
                        }

                        try
                        {
                            // 不跟随联接点/符号链接，避免清理越界
                            if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                        }
                        catch
                        {
                            continue;
                        }
                        pending.Push(new KeyValuePair<string, int>(sub, childRetainDays));
                    }
                }
                catch (Exception)
                {
                    // 无权限或目录被占用时跳过该层
                }

                try
                {
                    foreach (string file in Directory.GetFiles(currentDir))
                    {
                        if (!ImageFileExtensions.IsImage(file)) continue;

                        if (retainDays > 0)
                        {
                            try
                            {
                                if (File.GetLastWriteTime(file) >= now.AddDays(-retainDays)) continue;
                            }
                            catch
                            {
                                continue;
                            }
                        }

                        try
                        {
                            File.Delete(file);
                            deleted++;
                            // 每删 200 张让出 IO 10ms，避免清理抢占正在保存的采集线程
                            if (deleted % 200 == 0) Thread.Sleep(10);
                        }
                        catch (IOException)
                        {
                            // 文件正被保存线程写入时跳过，留给下一轮清理
                        }
                        catch (UnauthorizedAccessException)
                        {
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                catch (Exception)
                {
                }
            }

            return deleted;
        }

        /// <summary>删除空的图片子目录；不动日期目录本身和待检目录。</summary>
        private static void RemoveEmptyDirectories(string root)
        {
            string[] subs;
            try
            {
                subs = Directory.GetDirectories(root);
            }
            catch
            {
                return;
            }

            foreach (string sub in subs)
            {
                string name = Path.GetFileName(sub);
                if (string.Equals(name, "待检", StringComparison.OrdinalIgnoreCase)) continue;

                try
                {
                    if ((File.GetAttributes(sub) & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch
                {
                    continue;
                }

                RemoveEmptyDirectories(sub);

                // 生产图片根保留，哪怕本轮图片已删空；下次写图直接复用
                bool keepRoot = string.Equals(name, ImageStorageLayout.ImageRootFolderName,
                    StringComparison.OrdinalIgnoreCase);

                try
                {
                    if (!keepRoot && Directory.GetFileSystemEntries(sub).Length == 0)
                    {
                        Directory.Delete(sub, false);
                    }
                }
                catch
                {
                }
            }
        }

        /// <summary>每清理一个日期目录追加一条记录，供数据分析工具提示“该日期已清理”。</summary>
        private static void AppendCleanupRecord(string root, string dateDirName, int deleted,
            int skippedReviewDirs, double beforePercent, double afterPercent)
        {
            try
            {
                string file = Path.Combine(root, "清理记录.csv");
                bool exists = File.Exists(file);

                using (StreamWriter writer = new StreamWriter(file, true, new UTF8Encoding(!exists)))
                {
                    if (!exists)
                    {
                        writer.WriteLine("时间,日期目录,删除张数,跳过待检目录,清理前使用率,清理后使用率");
                    }
                    writer.WriteLine(string.Join(",",
                        EscapeCsv(DateTime.Now.ToString("yyyy-MM-dd_HH:mm:ss")),
                        EscapeCsv(dateDirName),
                        deleted.ToString(),
                        skippedReviewDirs.ToString(),
                        beforePercent < 0 ? "未知" : beforePercent.ToString("F2"),
                        afterPercent < 0 ? "未知" : afterPercent.ToString("F2")));
                }
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【磁盘清理】写清理记录失败", ex);
            }
        }

        private static string EscapeCsv(string value)
        {
            if (value == null) return "";
            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>清理无进展且磁盘仍超限时提醒人工处理待检积压。</summary>
        private static void WarnPendingReviewBacklog(string root, string usedText, CleanupOptions options)
        {
            try
            {
                int pending = PendingReviewLedger.CountUnresolvedUnderRoot(root);
                TJBJInfo.AlarmWriteState(AlarmName.磁盘报警, root, StopAlarmStateEnum.报警,
                    $"磁盘使用率仍为 {usedText}。未处置待检 {pending} 条，待检图不会自动清理，请尽快人工复检；清理服务将在 {options.NoProgressBackoffMinutes} 分钟后重试。",
                    AlertRepeatPolicy.Throttled, AlertThrottle.DiskReminderMs);
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【磁盘清理】写待检积压告警失败", ex);
            }
        }

        /// <summary>磁盘已用百分比；无法读取时返回 -1。</summary>
        private static double GetUsedPercent(string path)
        {
            try
            {
                string driveRoot = Path.GetPathRoot(path);
                if (string.IsNullOrEmpty(driveRoot)) return -1;

                DriveInfo drive = new DriveInfo(driveRoot);
                if (!drive.IsReady || drive.TotalSize <= 0) return -1;

                return (1.0 - (double)drive.AvailableFreeSpace / drive.TotalSize) * 100.0;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>统一为带尾反斜杠的完整路径。</summary>
        private static string NormalizeDirectory(string path)
        {
            string full = Path.GetFullPath(path.Trim());
            return full.EndsWith("\\", StringComparison.Ordinal) ? full : full + "\\";
        }
    }
}
