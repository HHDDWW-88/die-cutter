using System;
using System.Collections.Generic;
using System.IO;

namespace Frame_Core
{
    /// <summary>
    /// 图像文件扩展名统一表。
    /// 目录枚举、磁盘清理等多处共用，避免各写一份后漏改（例如以后启用 3D 深度图）。
    /// </summary>
    public static class ImageFileExtensions
    {
        /// <summary>支持的图像扩展名（带点、小写）。</summary>
        public static readonly string[] All =
        {
            ".bmp", ".jpg", ".jpeg", ".png", ".gif", ".tiff", ".tif", ".webp", ".ico"
        };

        /// <summary>忽略大小写的查找集合。</summary>
        public static readonly HashSet<string> Set =
            new HashSet<string>(All, StringComparer.OrdinalIgnoreCase);

        /// <summary>路径是否为支持的图像文件。</summary>
        public static bool IsImage(string path)
        {
            return !string.IsNullOrEmpty(path) && Set.Contains(Path.GetExtension(path));
        }
    }
}
