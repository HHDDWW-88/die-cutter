using Frame_Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 加载一个膜卷的可分析记录：
    /// - 缺陷/尺寸过程数据 CSV（主数据源，含路径、判定、分类）；
    /// - 目录扫描补充整图（CSV 里没有整图路径）；
    /// - 待检台账补状态。
    /// 新旧目录布局都支持；旧卷没有台账时只读。
    /// </summary>
    public static class RollDataLoader
    {
        private const int MaxScannedImages = 50000;

        public static List<ProductionImageRecord> Load(ProductionRollInfo roll)
        {
            List<ProductionImageRecord> records = new List<ProductionImageRecord>();
            if (roll == null || string.IsNullOrEmpty(roll.Path) || !Directory.Exists(roll.Path)) return records;

            HashSet<string> knownImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                foreach (string file in Directory.GetFiles(roll.Path, "缺陷过程数据_*.csv", SearchOption.TopDirectoryOnly))
                {
                    LoadDefectCsv(file, roll, records, knownImages);
                }
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【数据分析】读取缺陷 CSV 失败：" + roll.Path, ex);
            }

            try
            {
                ScanImages(roll, records, knownImages);
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【数据分析】扫描图片目录失败：" + roll.Path, ex);
            }

            ApplyReviewState(roll, records);
            return records;
        }

        private static void LoadDefectCsv(string file, ProductionRollInfo roll,
            List<ProductionImageRecord> records, HashSet<string> knownImages)
        {
            string[] lines;
            try
            {
                lines = File.ReadAllLines(file, Encoding.UTF8);
            }
            catch
            {
                return;
            }

            if (lines.Length < 2) return;

            List<string> header = SplitCsvLine(lines[0]);
            Dictionary<string, int> map = BuildHeaderMap(header);

            string fileCam = ParseCameraFromFileName(Path.GetFileName(file));
            bool sizeFile = Path.GetFileName(file).IndexOf("尺寸工位", StringComparison.Ordinal) >= 0;

            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                List<string> f = SplitCsvLine(lines[i]);
                if (f.Count < 5) continue;

                string imagePath = GetField(f, map, "路径");
                string className = GetField(f, map, "名称");
                string plugin = GetField(f, map, "插件");
                // 无缺陷帧占位行（名称与路径均为空）只承载帧级回传结论，不属于缺陷记录；
                // 跳过它，避免数据分析页为每片 OK 生成无图“缺失”记录并挤掉真实缺陷。
                if (string.IsNullOrEmpty(className) && string.IsNullOrEmpty(imagePath)) continue;
                string camera = sizeFile ? GetField(f, map, "相机") : fileCam;
                if (string.IsNullOrEmpty(camera)) camera = fileCam;

                string station = InferStation(roll.Path, imagePath, camera, sizeFile);
                string verdict = InferVerdict(imagePath,
                    GetField(f, map, "回传结果"),
                    GetField(f, map, "是否NG"),
                    GetField(f, map, "是否保存"));

                string frameText = GetField(f, map, "帧号");
                long frameId;
                long.TryParse(frameText, out frameId);

                long productId = 0;
                string ea = GetField(f, map, "EA");
                long.TryParse(ea, out productId);

                ProductionImageRecord record = new ProductionImageRecord
                {
                    RollPath = roll.Path,
                    Station = station,
                    Camera = camera,
                    FrameId = frameId,
                    ProductId = productId,
                    Stream = "缺陷小图",
                    Verdict = verdict,
                    Plugin = plugin,
                    ClassName = className,
                    ImagePath = imagePath,
                    HasImage = !string.IsNullOrEmpty(imagePath) && File.Exists(imagePath),
                    Source = "CSV",
                    Time = ParseTime(GetField(f, map, "时间"))
                };

                double area, width, height;
                double.TryParse(GetField(f, map, "面积"), NumberStyles.Float, CultureInfo.InvariantCulture, out area);
                double.TryParse(GetField(f, map, "宽度"), NumberStyles.Float, CultureInfo.InvariantCulture, out width);
                double.TryParse(GetField(f, map, "高度"), NumberStyles.Float, CultureInfo.InvariantCulture, out height);
                record.Area = area;
                record.Width = width;
                record.Height = height;

                if (!string.IsNullOrEmpty(imagePath)) knownImages.Add(imagePath);
                records.Add(record);
            }
        }

        private static void ScanImages(ProductionRollInfo roll, List<ProductionImageRecord> records,
            HashSet<string> knownImages)
        {
            int scanned = 0;

            string imageRoot = string.IsNullOrEmpty(roll.ImageRootPath) ? roll.Path : roll.ImageRootPath;
            foreach (string file in Directory.EnumerateFiles(imageRoot, "*", SearchOption.AllDirectories))
            {
                if (scanned >= MaxScannedImages) break;
                if (!ImageFileExtensions.IsImage(file)) continue;
                if (knownImages.Contains(file)) continue;

                scanned++;
                string relative = file.Substring(imageRoot.TrimEnd('\\').Length).TrimStart('\\');
                string[] parts = relative.Split('\\');
                if (parts.Length < 2) continue;

                string station = "";
                string camera = "";
                string verdict = "";
                string stream = "";

                // 新布局可能带“生产图片”根（新卷）或不带（早期测试卷）；两种都要能读
                int offset = 0;
                if (parts.Length > 0 &&
                    string.Equals(parts[0], ImageStorageLayout.ImageRootFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    offset = 1;
                }

                if (parts.Length >= offset + 4 && IsStationDirectory(parts[offset]))
                {
                    station = parts[offset];
                    camera = parts[offset + 1];
                    verdict = parts[offset + 2];
                }
                else if (parts.Length >= offset + 3 && IsVerdictDirectory(parts[offset + 1]))
                {
                    // 新布局（已去掉工位层）：相机\判定\[类型]\文件
                    camera = parts[offset];
                    verdict = parts[offset + 1];
                    if (parts.Length >= offset + 4 && IsTypeDirectory(parts[offset + 2])) stream = parts[offset + 2];
                    station = ResolveStationByCameraDir(camera) ?? InferStationFromCamera(camera, stream);
                }
                else
                {
                    // 早期无工位布局：相机\流\文件
                    camera = parts[offset];
                    if (parts.Length >= offset + 2) stream = parts[offset + 1];
                    for (int i = 1; i < parts.Length - 1; i++)
                    {
                        if (parts[i] == "待检") verdict = "待检";
                        else if (parts[i] == "NG" && verdict != "待检") verdict = "NG";
                        else if (parts[i] == "OK" && verdict.Length == 0) verdict = "OK";
                        else if (parts[i] == "中间图" && verdict.Length == 0) verdict = "中间图";
                    }
                    station = InferStationFromCamera(camera, stream);
                }

                string fileName = Path.GetFileNameWithoutExtension(file);
                long frameId, productId;
                string parsedStream, parsedVerdict, plugin, className;
                ParseFileName(fileName, out frameId, out productId, out parsedStream, out parsedVerdict, out plugin, out className);

                if (string.IsNullOrEmpty(stream)) stream = parsedStream;
                if (string.IsNullOrEmpty(verdict)) verdict = parsedVerdict;

                records.Add(new ProductionImageRecord
                {
                    RollPath = roll.Path,
                    Station = station,
                    Camera = camera,
                    FrameId = frameId,
                    ProductId = productId,
                    Stream = string.IsNullOrEmpty(stream) ? parsedStream : stream,
                    Verdict = verdict,
                    Plugin = plugin,
                    ClassName = className,
                    ImagePath = file,
                    HasImage = true,
                    Sampled = fileName.IndexOf("_S_", StringComparison.Ordinal) >= 0,
                    Source = "目录",
                    Time = SafeLastWriteTime(file)
                });
            }
        }

        private static void ApplyReviewState(ProductionRollInfo roll, List<ProductionImageRecord> records)
        {
            try
            {
                PendingReviewLedger ledger = new PendingReviewLedger();
                ledger.Load(roll.Path);
                List<PendingReviewRecord> unresolved = ledger.GetUnresolved();
                if (unresolved.Count == 0) return;

                HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (PendingReviewRecord record in unresolved)
                {
                    if (record != null && !string.IsNullOrEmpty(record.RecordId)) ids.Add(record.RecordId);
                }

                Dictionary<string, PendingDispositionRecord> dispositions = LoadDispositions(roll.Path);

                foreach (ProductionImageRecord record in records)
                {
                    string id = PendingReviewLedger.BuildRecordId(record.Camera, record.FrameId, record.ProductId);
                    if (!ids.Contains(id) && record.Station == "尺寸工位")
                    {
                        // 尺寸待检台账按“尺寸工位”记 ID，缺陷明细行里是具体相机名
                        id = PendingReviewLedger.BuildRecordId("尺寸工位", record.FrameId, record.ProductId);
                    }

                    PendingDispositionRecord disposition;
                    if (dispositions.TryGetValue(id, out disposition) &&
                        string.Equals(disposition.Result, "成功", StringComparison.Ordinal))
                    {
                        record.ReviewId = id;
                        record.ReviewState = disposition.Action;

                        // 处置后旧路径失效，优先使用处置记录里的新路径
                        string moved = FirstExistingPath(disposition.NewPaths);
                        if (!string.IsNullOrEmpty(moved))
                        {
                            record.ImagePath = moved;
                            record.HasImage = true;
                        }
                    }
                    else if (ids.Contains(id))
                    {
                        record.ReviewId = id;
                        record.ReviewState = "待检";
                    }
                }
            }
            catch
            {
            }
        }

        private static Dictionary<string, PendingDispositionRecord> LoadDispositions(string rollPath)
        {
            Dictionary<string, PendingDispositionRecord> result =
                new Dictionary<string, PendingDispositionRecord>(StringComparer.OrdinalIgnoreCase);

            try
            {
                string file = Path.Combine(rollPath, PendingReviewLedger.DispositionFileName);
                if (!File.Exists(file)) return result;

                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                for (int i = 1; i < lines.Length; i++)
                {
                    if (string.IsNullOrWhiteSpace(lines[i])) continue;
                    List<string> f = SplitCsvLine(lines[i]);
                    if (f.Count < 8 || string.IsNullOrEmpty(f[0])) continue;

                    result[f[0]] = new PendingDispositionRecord
                    {
                        RecordId = f[0],
                        DisposedAt = f[1],
                        Action = f[2],
                        Operator = f[3],
                        OldPaths = f[4],
                        NewPaths = f[5],
                        Result = f[6],
                        Remark = f[7]
                    };
                }
            }
            catch
            {
            }
            return result;
        }

        private static string FirstExistingPath(string paths)
        {
            if (string.IsNullOrEmpty(paths)) return "";
            foreach (string path in paths.Split('|'))
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path)) return path;
            }
            return "";
        }

        private static Dictionary<string, int> BuildHeaderMap(List<string> header)
        {
            Dictionary<string, int> map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < header.Count; i++)
            {
                string name = header[i].Trim();
                if (name.Length > 0 && !map.ContainsKey(name)) map[name] = i;
            }
            return map;
        }

        private static string GetField(List<string> fields, Dictionary<string, int> map, string name)
        {
            int index;
            if (!map.TryGetValue(name, out index)) return "";
            return index >= 0 && index < fields.Count ? fields[index] : "";
        }

        private static bool IsStationDirectory(string name)
        {
            return name == "线扫工位" || name == "尺寸工位" || name == "裁切工位";
        }

        private static string InferStation(string rollPath, string imagePath, string camera, bool sizeFile)
        {
            if (!string.IsNullOrEmpty(imagePath))
            {
                if (imagePath.IndexOf("\\线扫工位\\", StringComparison.OrdinalIgnoreCase) >= 0) return "线扫工位";
                if (imagePath.IndexOf("\\尺寸工位\\", StringComparison.OrdinalIgnoreCase) >= 0) return "尺寸工位";
                if (imagePath.IndexOf("\\裁切工位\\", StringComparison.OrdinalIgnoreCase) >= 0) return "裁切工位";
            }
            if (sizeFile) return "尺寸工位";
            return InferStationFromCamera(camera, "");
        }

        private static string InferStationFromCamera(string camera, string stream)
        {
            if (string.IsNullOrEmpty(camera)) return "";
            if (camera == "上线扫" || camera == "下线扫") return "线扫工位";
            if (camera == "左上" || camera == "右上" || camera == "左下" || camera == "右下") return "尺寸工位";
            if (stream == "原图" || stream == "大图" || stream == "EA图") return "尺寸工位";
            return "未知工位";
        }

        private static bool IsVerdictDirectory(string name)
        {
            switch (name)
            {
                case "OK":
                case "NG":
                case "待检":
                case "中间图":
                case "复检OK":
                case "复检NG":
                case "已忽略":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsTypeDirectory(string name)
        {
            return name == "原图" || name == "大图" || name == "EA图" || name == "产品图" || name == "渲染图" || name == "缺陷小图";
        }

        /// <summary>按相机目录名反查项目配置的相机角色得到工位；配置未就绪时返回 null，由调用方走名称推断。</summary>
        private static string ResolveStationByCameraDir(string cameraDir)
        {
            try
            {
                int count = Service_Camera.GetCam_Names().Length;
                for (int i = 0; i < count; i++)
                {
                    if (!string.Equals(ImageStorageLayout.GetCameraDirectoryName(i), cameraDir, StringComparison.OrdinalIgnoreCase)) continue;
                    CamRole role;
                    if (Project.Instance != null && Project.Instance.baseProDevice != null &&
                        Project.Instance.baseProDevice.TryGetCamRole(i, out role))
                    {
                        switch (role)
                        {
                            case CamRole.模切主相机:
                            case CamRole.模切从相机:
                                return "线扫工位";
                            case CamRole.尺寸检测:
                                return "尺寸工位";
                            case CamRole.裁切纠偏:
                                return "裁切工位";
                        }
                    }
                    break;
                }
            }
            catch
            {
            }
            return null;
        }

        private static string InferVerdict(string imagePath, string verdictText, string isNgText, string isSaveText)
        {
            if (!string.IsNullOrEmpty(imagePath))
            {
                // 处置/复检目录记录的是图片最终去向，优先于原始回传结论
                if (imagePath.IndexOf("\\待检\\", StringComparison.OrdinalIgnoreCase) >= 0) return "待检";
                if (imagePath.IndexOf("\\复检OK\\", StringComparison.OrdinalIgnoreCase) >= 0) return "复检OK";
                if (imagePath.IndexOf("\\复检NG\\", StringComparison.OrdinalIgnoreCase) >= 0) return "复检NG";
                if (imagePath.IndexOf("\\已忽略\\", StringComparison.OrdinalIgnoreCase) >= 0) return "已忽略";
                if (imagePath.IndexOf("\\无工艺\\", StringComparison.OrdinalIgnoreCase) >= 0) return "无工艺";
            }

            // 新版 CSV 的“回传结果”是帧级三态结论，优先于按目录/是否NG 的旧推断；旧表无此列时自动回落
            if (!string.IsNullOrEmpty(verdictText)) return verdictText.Trim();

            if (!string.IsNullOrEmpty(imagePath))
            {
                if (imagePath.IndexOf("\\NG\\", StringComparison.OrdinalIgnoreCase) >= 0) return "NG";
                if (imagePath.IndexOf("\\OK\\", StringComparison.OrdinalIgnoreCase) >= 0) return "OK";
            }
            if (string.Equals(isNgText, "True", StringComparison.OrdinalIgnoreCase)) return "NG";
            return "OK";
        }

        private static void ParseFileName(string fileName, out long frameId, out long productId,
            out string stream, out string verdict, out string plugin, out string className)
        {
            frameId = 0;
            productId = 0;
            stream = "";
            verdict = "";
            plugin = "";
            className = "";

            string[] parts = fileName.Split('_');
            if (parts.Length >= 2)
            {
                long.TryParse(parts[0], out frameId);
                long.TryParse(parts[1], out productId);
            }

            if (parts.Length >= 3 && parts[2] == "缺陷小图")
            {
                stream = "缺陷小图";
                if (parts.Length >= 4) verdict = parts[3];
                if (parts.Length >= 5) plugin = parts[4];
                if (parts.Length >= 6) className = parts[5];
                return;
            }

            if (parts.Length >= 3)
            {
                stream = parts[2];
                if (parts.Length >= 4) verdict = parts[3];
            }
        }

        private static string ParseCameraFromFileName(string fileName)
        {
            const string prefix = "缺陷过程数据_";
            if (!fileName.StartsWith(prefix, StringComparison.Ordinal)) return "";
            string name = fileName.Substring(prefix.Length);
            if (name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            return name;
        }

        private static DateTime ParseTime(string text)
        {
            DateTime value;
            if (DateTime.TryParseExact(text, "yyyy-MM-dd_HH_mm_ss_fff",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out value)) return value;
            if (DateTime.TryParse(text, out value)) return value;
            return DateTime.MinValue;
        }

        private static DateTime SafeLastWriteTime(string file)
        {
            try { return File.GetLastWriteTime(file); }
            catch { return DateTime.MinValue; }
        }

        private static List<string> SplitCsvLine(string line)
        {
            List<string> fields = new List<string>();
            StringBuilder current = new StringBuilder();
            bool quoted = false;

            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (quoted)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            current.Append('"');
                            i++;
                        }
                        else
                        {
                            quoted = false;
                        }
                    }
                    else
                    {
                        current.Append(c);
                    }
                }
                else if (c == '"')
                {
                    quoted = true;
                }
                else if (c == ',')
                {
                    fields.Add(current.ToString());
                    current.Length = 0;
                }
                else
                {
                    current.Append(c);
                }
            }
            fields.Add(current.ToString());
            return fields;
        }
    }
}
