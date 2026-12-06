using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;

namespace Frame_Simulation.Config
{
    /// <summary>一次目录抽样的结果。只读图片头，不解码像素。</summary>
    public sealed class SimImageProbeResult
    {
        public bool Available { get; set; }
        public string Error { get; set; }
        public int SampleWidth { get; set; }
        public int SampleHeight { get; set; }
        public int DistinctSizeCount { get; set; }
    }

    /// <summary>
    /// 仿真图片尺寸探测。按目录抽样首/中/尾最多 8 张，用 GDI+ 只读文件头取宽高，
    /// 不调用 HOperatorSet.ReadImage，避免开始按钮在 UI 线程解码 16384×3618 的大图。
    /// </summary>
    public static class SimImageSizeProbe
    {
        private static readonly string[] Extensions = { ".bmp", ".png", ".jpg", ".jpeg", ".tif", ".tiff" };

        public static SimImageProbeResult ProbeDirectory(string dir, int maxSamples = 8)
        {
            SimImageProbeResult result = new SimImageProbeResult { Available = true };
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return result;

            List<string> files;
            try
            {
                files = Directory.GetFiles(dir)
                    .Where(p => Extensions.Any(ext => p.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch (Exception ex)
            {
                result.Available = false;
                result.Error = "枚举图片目录失败：" + ex.Message;
                return result;
            }

            if (files.Count == 0) return result;

            List<int> indexes = PickSamples(files.Count, Math.Max(1, maxSamples));
            HashSet<string> sizes = new HashSet<string>(StringComparer.Ordinal);
            int ok = 0;
            string lastError = null;

            foreach (int index in indexes)
            {
                string path = files[index];
                try
                {
                    Size size;
                    using (FileStream stream = File.OpenRead(path))
                    using (Image image = Image.FromStream(stream, false, false))
                    {
                        size = image.Size;
                    }

                    ok++;
                    sizes.Add(size.Width + "x" + size.Height);
                    if (result.SampleWidth <= 0)
                    {
                        result.SampleWidth = size.Width;
                        result.SampleHeight = size.Height;
                    }
                }
                catch (Exception ex)
                {
                    lastError = Path.GetFileName(path) + "：" + ex.Message;
                }
            }

            if (ok == 0)
            {
                result.Available = false;
                result.Error = "无法读取任何图片尺寸" + (string.IsNullOrEmpty(lastError) ? "" : "（" + lastError + "）");
                return result;
            }

            result.DistinctSizeCount = sizes.Count;
            return result;
        }

        private static List<int> PickSamples(int count, int max)
        {
            List<int> indexes = new List<int>();
            if (count <= 0) return indexes;
            if (count <= max)
            {
                for (int i = 0; i < count; i++) indexes.Add(i);
                return indexes;
            }

            indexes.Add(0);
            for (int i = 1; i < max - 1; i++)
            {
                indexes.Add((int)((long)i * (count - 1) / (max - 1)));
            }
            indexes.Add(count - 1);
            return indexes.Distinct().OrderBy(i => i).ToList();
        }
    }
}
