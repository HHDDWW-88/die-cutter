using System;
using System.IO;
using System.Text;

namespace Frame_Core
{
    /// <summary>生产图片所属工位。目录第一级。</summary>
    public enum ImageStation
    {
        线扫工位,
        尺寸工位,
        裁切工位,
        未知工位
    }

    /// <summary>生产图片判定。目录第三级；无工艺按 NG 归档但文件名保留。</summary>
    public enum ImageVerdict
    {
        OK,
        NG,
        待检,
        无工艺,
        中间图,
        复检OK,
        复检NG,
        已忽略
    }

    /// <summary>整图图像流。作为文件名的一段，不再单独建目录。</summary>
    public enum ImageStream
    {
        原图,
        大图,
        EA图
    }

    /// <summary>
    /// 生产图片新目录规范与文件名构建。
    ///
    /// 目录：{膜卷}\生产图片\{工位}\{相机}\{判定}\
    /// 文件：帧号_片号_流_判定[_S]_时间.ext
    /// 缺陷小图：帧号_片号_缺陷小图_判定_插件_分类_A.._W.._H.._序号_时间.ext
    ///
    /// 图片统一下沉到膜卷下的“生产图片”根，CSV/台账仍留在膜卷根；
    /// 旧布局是否继续写由调用方用 IsNewLayout 判断，避免修改旧卷的既有路径。
    /// </summary>
    public static class ImageStorageLayout
    {
        /// <summary>新布局标记文件。升级时正在生产的旧卷没有它，继续旧布局。</summary>
        public const string MarkerFileName = "图像结构.ini";

        /// <summary>膜卷下生产图片的根目录名；CSV、台账和布局标记不放在这里。</summary>
        public const string ImageRootFolderName = "生产图片";

        /// <summary>Windows 路径留出余量：超过这个长度先截断文件名。</summary>
        private const int MaxFullPathLength = 240;

        public static bool IsNewLayout(string rollPath)
        {
            if (string.IsNullOrEmpty(rollPath)) return false;
            try
            {
                return File.Exists(Path.Combine(rollPath, MarkerFileName));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>新膜卷创建后写标记；重复调用幂等。</summary>
        public static void EnsureLayoutMarker(string rollPath)
        {
            if (string.IsNullOrEmpty(rollPath)) return;
            try
            {
                Directory.CreateDirectory(rollPath);
                string file = Path.Combine(rollPath, MarkerFileName);
                if (!File.Exists(file))
                {
                    File.WriteAllText(file, "Version=2\r\n", new UTF8Encoding(false));
                }
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【存图】写图像结构标记失败：" + rollPath, ex);
            }
        }

        /// <summary>相机下标 → 工位目录名。</summary>
        public static string GetStationDirectoryName(int camIndex)
        {
            try
            {
                CamRole role;
                if (Project.Instance != null &&
                    Project.Instance.baseProDevice != null &&
                    Project.Instance.baseProDevice.TryGetCamRole(camIndex, out role))
                {
                    switch (role)
                    {
                        case CamRole.模切主相机:
                        case CamRole.模切从相机:
                            return ImageStation.线扫工位.ToString();
                        case CamRole.尺寸检测:
                            return ImageStation.尺寸工位.ToString();
                        case CamRole.裁切纠偏:
                            return ImageStation.裁切工位.ToString();
                    }
                }
            }
            catch
            {
                // 画像未就绪时回退未知工位，不阻断保存
            }
            return ImageStation.未知工位.ToString();
        }

        /// <summary>相机目录名：清洗非法字符；同名相机追加物理下标防覆盖。</summary>
        public static string GetCameraDirectoryName(int camIndex)
        {
            string name = SanitizeToken(GetCameraName(camIndex), 24);
            int duplicateBefore = 0;
            for (int i = 0; i < camIndex; i++)
            {
                if (string.Equals(SanitizeToken(GetCameraName(i), 24), name, StringComparison.OrdinalIgnoreCase))
                    duplicateBefore++;
            }
            return duplicateBefore > 0 ? string.Format("{0:D2}_{1}", camIndex, name) : name;
        }

        /// <summary>判定目录名。无工艺归入 NG，便于按 NG 清理和统计。</summary>
        public static string GetVerdictDirectoryName(ImageVerdict verdict)
        {
            switch (verdict)
            {
                case ImageVerdict.OK: return "OK";
                case ImageVerdict.NG: return "NG";
                case ImageVerdict.待检: return "待检";
                case ImageVerdict.无工艺: return "NG";
                case ImageVerdict.中间图: return "中间图";
                case ImageVerdict.复检OK: return "复检OK";
                case ImageVerdict.复检NG: return "复检NG";
                case ImageVerdict.已忽略: return "已忽略";
                default: return "NG";
            }
        }

        /// <summary>新布局图片目录：生产图片\{工位}\{相机}\{判定}\{类型}。类型文件夹名与保存设置界面标签一一对应。</summary>
        public static string GetImageDirectory(string rollPath, int camIndex, ImageVerdict verdict)
            => GetImageDirectory(rollPath, camIndex, verdict, null);

        /// <summary>新布局图片目录；categoryFolder 为空时不加类型层（兼容旧调用）。</summary>
        public static string GetImageDirectory(string rollPath, int camIndex, ImageVerdict verdict, string categoryFolder)
        {
            string dir = Path.Combine(
                rollPath,
                ImageRootFolderName,
                GetStationDirectoryName(camIndex),
                GetCameraDirectoryName(camIndex),
                GetVerdictDirectoryName(verdict));
            return string.IsNullOrWhiteSpace(categoryFolder)
                ? dir
                : Path.Combine(dir, SanitizeToken(categoryFolder, 24));
        }

        /// <summary>截图类型文件夹名（界面对应“渲染图”行）。</summary>
        public const string ScreenshotCategoryFolderName = "渲染图";

        /// <summary>缺陷小图类型文件夹名（界面对应“缺陷小图”行）。</summary>
        public const string DefectCategoryFolderName = "缺陷小图";

        /// <summary>整图流类型 → 界面类型文件夹名：原图→原图，大图→大图，EA图→产品图。</summary>
        public static string GetCategoryFolderName(ImageStream stream)
        {
            switch (stream)
            {
                case ImageStream.大图: return "大图";
                case ImageStream.EA图: return "产品图";
                default: return "原图";
            }
        }

        /// <summary>膜卷下的生产图片根路径（不创建目录）。</summary>
        public static string GetImageRootPath(string rollPath)
        {
            return Path.Combine(rollPath, ImageRootFolderName);
        }

        /// <summary>整图文件名。</summary>
        public static string BuildImageFileName(long frameId, long productId, ImageStream stream,
            ImageVerdict verdict, bool sampled, DateTime time)
        {
            // 帧号_时间；片号/流/判定/抽样标记不进文件名（目录已按类型、判定分层）
            return string.Format("{0:D8}_{1}",
                frameId,
                time.ToString("yyyyMMdd-HHmmss-fff"));
        }

        /// <summary>
        /// 截图的文件名：非 NG/待检加“_渲染图”后缀；NG 用最高优先级缺陷分类名、
        /// 待检用第一个待检分类名结尾，分类名缺失分别兜底“_NG”“_待检”。
        /// </summary>
        public static string BuildScreenshotFileName(long frameId, long productId, ImageStream stream,
            ImageVerdict verdict, bool sampled, DateTime time, string defectName = null, string reviewName = null)
        {
            string stamp = time.ToString("yyyyMMdd-HHmmss-fff");
            if (verdict == ImageVerdict.NG)
            {
                // NG：后缀取缺陷分类名，取不到兜底 _NG；片号/流/抽样标记不进文件名
                string category = string.IsNullOrWhiteSpace(defectName)
                    ? "NG"
                    : SanitizeToken(defectName, 24);
                return string.Format("{0:D8}_{1}_{2}", frameId, stamp, category);
            }
            if (verdict == ImageVerdict.待检)
            {
                // 待检：后缀取第一个待检分类名，取不到兜底 _待检
                string category = string.IsNullOrWhiteSpace(reviewName)
                    ? "待检"
                    : SanitizeToken(reviewName, 24);
                return string.Format("{0:D8}_{1}_{2}", frameId, stamp, category);
            }
            // 帧号_时间_渲染图；片号/流/判定/抽样标记不进文件名
            return string.Format("{0:D8}_{1}_渲染图", frameId, stamp);
        }

        /// <summary>缺陷小图文件名，插件和分类进文件名，避免再建两层目录。</summary>
        public static string BuildDefectFileName(long frameId, long productId, ImageVerdict verdict,
            string plugin, string className, double area, double width, double height,
            int index, DateTime time)
        {
            // 帧号_插件_分类_序号__时间；片号/判定/面积宽高不再进文件名，序号保留防同帧同类多缺陷覆盖
            return string.Format("{0:D8}_{1}_{2}_{3:D3}__{4}",
                frameId,
                SanitizeToken(plugin, 16),
                SanitizeToken(className, 24),
                index,
                time.ToString("yyyyMMdd-HHmmss-fff"));
        }

        /// <summary>文件名超长时截断主体并追加稳定哈希；目录本身过长时只能尽量缩短。</summary>
        public static string GuardPathLength(string directory, string fileName)
        {
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(fileName)) return fileName;

            string full = Path.Combine(directory, fileName);
            if (full.Length <= MaxFullPathLength) return fileName;

            string ext = Path.GetExtension(fileName);
            string body = Path.GetFileNameWithoutExtension(fileName);
            string hash = StableHash(fileName);
            int keep = MaxFullPathLength - directory.Length - ext.Length - hash.Length - 2;
            if (keep < 8) keep = 8;
            if (body.Length > keep) body = body.Substring(0, keep);
            return body + "_" + hash + ext;
        }

        /// <summary>文件名/目录名清洗：替换 Windows 非法字符，压缩连续下划线，限制长度。</summary>
        public static string SanitizeToken(string token, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(token)) return "-";

            StringBuilder builder = new StringBuilder(token.Length);
            foreach (char c in token.Trim())
            {
                if (c < 32 || c == '\\' || c == '/' || c == ':' || c == '*' || c == '?' ||
                    c == '"' || c == '<' || c == '>' || c == '|')
                {
                    builder.Append('_');
                }
                else
                {
                    builder.Append(c);
                }
            }

            string result = builder.ToString();
            while (result.Contains("__")) result = result.Replace("__", "_");
            result = result.Trim('_', ' ', '.');
            if (result.Length == 0) return "-";
            if (result.Length > maxLength) result = result.Substring(0, maxLength);
            return result;
        }

        private static string GetVerdictToken(ImageVerdict verdict)
        {
            return verdict == ImageVerdict.无工艺 ? "无工艺" : GetVerdictDirectoryName(verdict);
        }

        private static string GetCameraName(int camIndex)
        {
            try
            {
                return Service_Camera.GetCam_Name(camIndex);
            }
            catch
            {
                return "Cam" + camIndex;
            }
        }

        /// <summary>稳定哈希，只用于超长文件名兜底，不参与业务判断。</summary>
        private static string StableHash(string text)
        {
            uint hash = 5381;
            for (int i = 0; i < text.Length; i++)
            {
                hash = ((hash << 5) + hash) + text[i];
            }
            return (hash & 0xFFFF).ToString("X4");
        }
    }
}
