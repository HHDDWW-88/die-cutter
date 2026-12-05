using System;
using System.IO;

namespace DefectRuleClassifier.Core.Serialization
{
    /// <summary>
    /// 配置文件路径约定：
    /// 软件根目录内的路径保存为相对路径，加载时按当前软件根解析；
    /// 旧机器遗留的绝对路径失效时，按常见运行目录名把尾部重定位到当前软件根。
    /// </summary>
    public static class PathPortability
    {
        private static readonly string[] RootMarkers =
        {
            "Config\\", "ZFormulaFile\\", "ZSystemConfigurationFile\\",
            "AIModel\\", "Plugins\\", "生产数据\\"
        };

        /// <summary>当前软件根目录（宿主 exe 所在目录）。</summary>
        public static string GetSoftwareRoot()
        {
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        /// <summary>相对路径按软件根解析；绝对路径原样返回。</summary>
        public static string Resolve(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            try
            {
                return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(GetSoftwareRoot(), path));
            }
            catch
            {
                // 非法路径字符等异常按原值返回，交给调用方按“路径不可用”处理
                return path;
            }
        }

        /// <summary>软件根内的路径转相对路径，根外的保持绝对。</summary>
        public static string ToPortable(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            string full = Resolve(path);
            string root = GetSoftwareRoot();
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                root += Path.DirectorySeparatorChar;
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                ? full.Substring(root.Length)
                : path;
        }

        /// <summary>路径存在则返回解析后的路径；旧机器的绝对路径失效时按当前软件根重定位，仍找不到返回原值。</summary>
        public static string RebaseIfMissing(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            string resolved = Resolve(path);
            if (File.Exists(resolved) || Directory.Exists(resolved)) return resolved;

            // 形如 D:\旧机器\...\bin\Release\Config\x.json：按 \Config\ 等目录名截取尾部重拼到当前根
            foreach (string marker in RootMarkers)
            {
                int index = resolved.IndexOf("\\" + marker, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                string candidate = Path.Combine(GetSoftwareRoot(), resolved.Substring(index + 1));
                if (File.Exists(candidate) || Directory.Exists(candidate)) return candidate;
            }
            return path;
        }

        /// <summary>路径存在（必要时重定位）则返回它，否则返回默认路径。</summary>
        public static string EnsureExistingOr(string path, string fallback)
        {
            string rebased = RebaseIfMissing(path);
            if (!string.IsNullOrWhiteSpace(rebased) && (File.Exists(rebased) || Directory.Exists(rebased)))
                return rebased;
            return fallback;
        }
    }
}
