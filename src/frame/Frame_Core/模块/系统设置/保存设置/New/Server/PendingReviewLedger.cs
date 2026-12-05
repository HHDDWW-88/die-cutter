using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Frame_Core
{
    /// <summary>一条待检创建记录：以“帧 + 相机”为单位。</summary>
    public sealed class PendingReviewRecord
    {
        public string RecordId;
        public string CreatedAt;
        public string RollName;
        public string Station;
        public string Camera;
        public long FrameId;
        public long ProductId;
        public string Plugins;
        public string Classes;
        public string ImagePaths;
        public string Rules;
        public string ImageStream;
    }

    /// <summary>一条待检处置记录。追加式，最后一条同 ID 的结果为准。</summary>
    public sealed class PendingDispositionRecord
    {
        public string RecordId;
        public string DisposedAt;
        public string Action;
        public string Operator;
        public string OldPaths;
        public string NewPaths;
        public string Result;
        public string Remark;
    }

    /// <summary>
    /// 待检台账。
    ///
    /// 创建和处置分两个文件：生产线程只追加创建，分析工具只追加处置，
    /// 避免同一文件并发写；解析时以处置文件的最后结果为准。
    /// 未处置（无成功记录）的待检图不参与磁盘自动清理。
    /// </summary>
    public class PendingReviewLedger
    {
        public const string CreatedFileName = "待检创建.csv";
        public const string DispositionFileName = "待检处置.csv";

        private const string CreatedHeader = "记录ID,创建时间,膜卷,工位,相机,帧号,片号,插件,分类,缺陷小图路径,待检规则,整图流";
        private const string DispositionHeader = "记录ID,处置时间,动作,处置人,旧路径,新路径,结果,备注";

        private readonly object _sync = new object();
        private readonly Dictionary<string, PendingReviewRecord> _created =
            new Dictionary<string, PendingReviewRecord>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _lastResult =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string RollPath { get; private set; }

        /// <summary>从膜卷根加载创建/处置记录；文件不存在时得到空台账。</summary>
        public void Load(string rollPath)
        {
            lock (_sync)
            {
                RollPath = string.IsNullOrWhiteSpace(rollPath) ? "" : rollPath.TrimEnd('\\') + "\\";
                _created.Clear();
                _lastResult.Clear();

                if (RollPath.Length == 0) return;

                LoadCreated(Path.Combine(RollPath, CreatedFileName));
                LoadDispositions(Path.Combine(RollPath, DispositionFileName));
                TrimResolved();
            }
        }

        /// <summary>
        /// 已成功处置的记录不再驻留内存：72h 长跑时台账不能让每条历史待检都占一个字典项。
        /// 未处置/失败的记录必须保留，GetUnresolved 语义不变。
        /// </summary>
        private void TrimResolved()
        {
            List<string> resolved = null;
            foreach (KeyValuePair<string, string> pair in _lastResult)
            {
                if (!string.Equals(pair.Value, "成功", StringComparison.Ordinal)) continue;
                if (resolved == null) resolved = new List<string>();
                resolved.Add(pair.Key);
            }

            // 没有创建记录的处置 ID 对 GetUnresolved 无意义，一并清掉
            List<string> orphan = null;
            foreach (string id in _lastResult.Keys)
            {
                if (_created.ContainsKey(id)) continue;
                if (orphan == null) orphan = new List<string>();
                orphan.Add(id);
            }

            if (resolved != null)
            {
                foreach (string id in resolved)
                {
                    _created.Remove(id);
                    _lastResult.Remove(id);
                }
            }

            if (orphan != null)
            {
                foreach (string id in orphan) _lastResult.Remove(id);
            }
        }

        public bool AppendCreated(PendingReviewRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.RecordId)) return false;

            lock (_sync)
            {
                if (RollPath == null || RollPath.Length == 0) return false;
                if (_created.ContainsKey(record.RecordId)) return false;

                try
                {
                    AppendLine(Path.Combine(RollPath, CreatedFileName), CreatedHeader, string.Join(",",
                        Escape(record.RecordId),
                        Escape(record.CreatedAt),
                        Escape(record.RollName),
                        Escape(record.Station),
                        Escape(record.Camera),
                        record.FrameId.ToString(),
                        record.ProductId.ToString(),
                        Escape(record.Plugins),
                        Escape(record.Classes),
                        Escape(record.ImagePaths),
                        Escape(record.Rules),
                        Escape(record.ImageStream)));

                    _created[record.RecordId] = record;
                    return true;
                }
                catch (Exception ex)
                {
                    MessageNotify.AddErrorLog("【待检】写创建记录失败", ex);
                    return false;
                }
            }
        }

        public bool AppendDisposition(PendingDispositionRecord record)
        {
            if (record == null || string.IsNullOrEmpty(record.RecordId)) return false;

            lock (_sync)
            {
                if (RollPath == null || RollPath.Length == 0) return false;

                try
                {
                    AppendLine(Path.Combine(RollPath, DispositionFileName), DispositionHeader, string.Join(",",
                        Escape(record.RecordId),
                        Escape(record.DisposedAt),
                        Escape(record.Action),
                        Escape(record.Operator),
                        Escape(record.OldPaths),
                        Escape(record.NewPaths),
                        Escape(record.Result),
                        Escape(record.Remark)));

                    string result = record.Result ?? "";
                    _lastResult[record.RecordId] = result;

                    // 成功后不再驻留内存；重复 AppendCreated 的旧 ID 去重随之失效，
                    // 但 RecordId 来自只结算一次的帧，正常流程不会再次创建同一条待检。
                    if (string.Equals(result, "成功", StringComparison.Ordinal))
                    {
                        _created.Remove(record.RecordId);
                        _lastResult.Remove(record.RecordId);
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    MessageNotify.AddErrorLog("【待检】写处置记录失败", ex);
                    return false;
                }
            }
        }

        /// <summary>未处置（最后结果不是“成功”）的记录。</summary>
        public List<PendingReviewRecord> GetUnresolved()
        {
            lock (_sync)
            {
                List<PendingReviewRecord> result = new List<PendingReviewRecord>();
                foreach (KeyValuePair<string, PendingReviewRecord> pair in _created)
                {
                    string last;
                    if (_lastResult.TryGetValue(pair.Key, out last) &&
                        string.Equals(last, "成功", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    result.Add(pair.Value);
                }
                return result;
            }
        }

        public int CountUnresolved()
        {
            return GetUnresolved().Count;
        }

        /// <summary>统计数据根下所有膜卷的未处置待检数量。只在清理无进展时调用。</summary>
        public static int CountUnresolvedUnderRoot(string dataRoot)
        {
            int total = 0;
            try
            {
                if (string.IsNullOrWhiteSpace(dataRoot) || !Directory.Exists(dataRoot)) return 0;

                foreach (string file in Directory.EnumerateFiles(dataRoot, CreatedFileName, SearchOption.AllDirectories))
                {
                    try
                    {
                        PendingReviewLedger ledger = new PendingReviewLedger();
                        ledger.Load(Path.GetDirectoryName(file));
                        total += ledger.CountUnresolved();
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
            return total;
        }

        public static string BuildRecordId(string camera, long frameId, long productId)
        {
            string cam = ImageStorageLayout.SanitizeToken(camera, 24);
            return cam + "-" + frameId + "-" + productId;
        }

        private void LoadCreated(string file)
        {
            if (!File.Exists(file)) return;

            try
            {
                using (StreamReader reader = new StreamReader(file, Encoding.UTF8))
                {
                    string line;
                    bool header = true;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (header)
                        {
                            header = false;
                            continue;
                        }
                        if (string.IsNullOrWhiteSpace(line)) continue;

                        List<string> f = SplitCsvLine(line);
                        if (f.Count < 12) continue;

                        PendingReviewRecord record = new PendingReviewRecord
                        {
                            RecordId = f[0],
                            CreatedAt = f[1],
                            RollName = f[2],
                            Station = f[3],
                            Camera = f[4],
                            FrameId = ParseLong(f[5]),
                            ProductId = ParseLong(f[6]),
                            Plugins = f[7],
                            Classes = f[8],
                            ImagePaths = f[9],
                            Rules = f[10],
                            ImageStream = f[11]
                        };

                        if (!string.IsNullOrEmpty(record.RecordId))
                        {
                            _created[record.RecordId] = record;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【待检】读创建记录失败：" + file, ex);
            }
        }

        private void LoadDispositions(string file)
        {
            if (!File.Exists(file)) return;

            try
            {
                using (StreamReader reader = new StreamReader(file, Encoding.UTF8))
                {
                    string line;
                    bool header = true;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (header)
                        {
                            header = false;
                            continue;
                        }
                        if (string.IsNullOrWhiteSpace(line)) continue;

                        List<string> f = SplitCsvLine(line);
                        if (f.Count < 8 || string.IsNullOrEmpty(f[0])) continue;
                        _lastResult[f[0]] = f[6] ?? "";
                    }
                }
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog("【待检】读处置记录失败：" + file, ex);
            }
        }

        private static void AppendLine(string file, string header, string line)
        {
            bool exists = File.Exists(file);
            using (StreamWriter writer = new StreamWriter(file, true, new UTF8Encoding(!exists)))
            {
                if (!exists) writer.WriteLine(header);
                writer.WriteLine(line);
                writer.Flush();
            }
        }

        private static string Escape(string value)
        {
            if (value == null) return "";
            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>解析一行 CSV，支持双引号转义；台账字段不跨行。</summary>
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

        private static long ParseLong(string text)
        {
            long value;
            return long.TryParse(text, out value) ? value : 0;
        }
    }
}
