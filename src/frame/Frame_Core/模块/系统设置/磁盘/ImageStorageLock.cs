using System;
using System.Collections.Generic;
using System.IO;

namespace Frame_Core
{
    /// <summary>
    /// 按膜卷根路径提供进程内互斥锁。
    /// 磁盘清理和待检处置都会移动/删除同一膜卷下的文件，必须串行，
    /// 否则会把刚移动的复检图当成普通旧图删掉。
    /// </summary>
    public static class ImageStorageLock
    {
        private static readonly Dictionary<string, object> Locks =
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Sync = new object();

        /// <summary>取某个膜卷的锁对象；同一路径始终返回同一实例。</summary>
        public static object Get(string rollPath)
        {
            string key = Normalize(rollPath);
            lock (Sync)
            {
                object gate;
                if (!Locks.TryGetValue(key, out gate))
                {
                    gate = new object();
                    Locks[key] = gate;
                }
                return gate;
            }
        }

        private static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            try
            {
                return Path.GetFullPath(path.Trim()).TrimEnd('\\', '/');
            }
            catch
            {
                return path.Trim();
            }
        }
    }
}
