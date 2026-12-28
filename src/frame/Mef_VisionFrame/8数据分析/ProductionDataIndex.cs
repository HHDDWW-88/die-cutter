using Frame_Core;
using System;
using System.Collections.Generic;
using System.IO;

namespace Mef_VisionFrame
{
    /// <summary>一个可加载的膜卷目录。</summary>
    public sealed class ProductionRollInfo
    {
        public string Path;
        /// <summary>图片根目录；新结构下与 CSV/台账根分属不同类型目录，旧卷与 Path 相同。</summary>
        public string ImageRootPath;
        public string DisplayName;
        public bool IsNewLayout;
        public DateTime LastWriteTime;

        public override string ToString()
        {
            return DisplayName;
        }
    }

    /// <summary>
    /// 扫描生产数据根，找出所有膜卷目录。
    /// 判定依据：目录下有图像结构标记，或缺陷/尺寸过程数据 CSV。
    /// 新结构下 CSV/台账在 csv文件\配方\卷号，图片在 生产图片\配方\卷号，按 机器根\配方\卷号 配对。
    /// </summary>
    public static class ProductionDataIndex
    {
        private const string CsvFolderName = "csv文件";
        private const string LogFolderName = "log";

        public static List<ProductionRollInfo> Scan(string dataRoot)
        {
            List<ProductionRollInfo> rolls = new List<ProductionRollInfo>();
            if (string.IsNullOrWhiteSpace(dataRoot) || !Directory.Exists(dataRoot)) return rolls;

            string root = dataRoot.TrimEnd('\\') + "\\";

            var byKey = new Dictionary<string, ProductionRollInfo>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        string key = BuildRollKey(root, dir, out bool isImageFolder);
                        if (string.IsNullOrEmpty(key)) continue;

                        if (IsRollDirectory(dir) || isImageFolder)
                        {
                            ProductionRollInfo roll;
                            bool isNew = !byKey.TryGetValue(key, out roll);
                            if (isNew)
                            {
                                roll = new ProductionRollInfo { Path = dir, ImageRootPath = dir };
                                byKey[key] = roll;
                            }
                            if (IsRollDirectory(dir))
                            {
                                roll.Path = dir;
                                roll.DisplayName = dir.Substring(root.Length);
                                roll.IsNewLayout = File.Exists(Path.Combine(dir, ImageStorageLayout.MarkerFileName));
                            }
                            if (isImageFolder) roll.ImageRootPath = dir;
                            if (isNew || IsRollDirectory(dir)) roll.LastWriteTime = Directory.GetLastWriteTime(dir);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            rolls.AddRange(byKey.Values);
            rolls.Sort((a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));
            return rolls;
        }

        /// <summary>
        /// 计算卷配对键。新结构 机器根\类型\配方\卷号 → 键 机器根\配方\卷号；旧结构 机器根\配方\卷号 → 原相对路径。
        /// isImageFolder 仅在卷号层（新结构第四段）标记该目录是否位于“生产图片”分支；相机/判定层返回 null 跳过。
        /// </summary>
        private static string BuildRollKey(string root, string dir, out bool isImageFolder)
        {
            isImageFolder = false;
            string rel;
            try { rel = dir.Substring(root.Length).TrimStart('\\'); }
            catch { return null; }

            string[] parts = rel.Split('\\');
            if (parts.Length == 4 && IsTypeFolder(parts[1]))
            {
                isImageFolder = string.Equals(parts[1], ImageStorageLayout.ImageRootFolderName, StringComparison.OrdinalIgnoreCase);
                return parts[0] + "\\" + parts[2] + "\\" + parts[3];
            }
            if (parts.Length >= 3 && !IsTypeFolder(parts[1]))
            {
                return rel;
            }
            return null;
        }

        private static bool IsTypeFolder(string name)
        {
            return string.Equals(name, CsvFolderName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ImageStorageLayout.ImageRootFolderName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, LogFolderName, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsRollDirectory(string dir)
        {
            if (File.Exists(Path.Combine(dir, ImageStorageLayout.MarkerFileName))) return true;
            if (Directory.GetFiles(dir, "缺陷过程数据_*.csv", SearchOption.TopDirectoryOnly).Length > 0) return true;
            if (Directory.GetFiles(dir, "尺寸过程数据_*.csv", SearchOption.TopDirectoryOnly).Length > 0) return true;
            return false;
        }
    }
}