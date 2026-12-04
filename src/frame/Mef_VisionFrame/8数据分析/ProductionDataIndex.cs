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
    /// 不依赖 NG.csv，旧的 FMain 分析工具已不再使用。
    /// </summary>
    public static class ProductionDataIndex
    {
        public static List<ProductionRollInfo> Scan(string dataRoot)
        {
            List<ProductionRollInfo> rolls = new List<ProductionRollInfo>();
            if (string.IsNullOrWhiteSpace(dataRoot) || !Directory.Exists(dataRoot)) return rolls;

            string root = dataRoot.TrimEnd('\\') + "\\";

            try
            {
                foreach (string dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        if (!IsRollDirectory(dir)) continue;

                        string relative = dir.Substring(root.Length);
                        rolls.Add(new ProductionRollInfo
                        {
                            Path = dir,
                            DisplayName = relative,
                            IsNewLayout = File.Exists(Path.Combine(dir, ImageStorageLayout.MarkerFileName)),
                            LastWriteTime = Directory.GetLastWriteTime(dir)
                        });
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }

            rolls.Sort((a, b) => b.LastWriteTime.CompareTo(a.LastWriteTime));
            return rolls;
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
