using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using Newtonsoft.Json.Linq;

namespace Frame_Core
{
    /// <summary>
    /// 模切缺陷类名的单一事实来源。
    ///
    /// 维护约束：流程新增/改名工位3缺陷类名时，必须同步本类；否则配方保存提示与
    /// “清理无效类型”会把它当成无效项。
    /// </summary>
    public static class DieCutDefectCatalog
    {
        #region 工位3：尺寸工位流程硬编码发出的类名

        public const string V角检测有无 = "V角检测有无";
        public const string 极片有无 = "极片有无";
        public const string 极耳翻折检测 = "极耳翻折检测";
        public const string 极耳余料检测 = "极耳余料检测";
        public const string 极耳涂布内翻检测 = "极耳涂布内翻检测";
        public const string 圆角翻折检测 = "圆角翻折检测";

        /// <summary>工位3运行期实际会产生、且需要配工艺规则的类名。</summary>
        public static readonly string[] Station3DefectNames =
        {
            V角检测有无,
            极片有无,
            极耳翻折检测,
            极耳余料检测,
            极耳涂布内翻检测,
            圆角翻折检测,
        };

        #endregion

        #region 工位1：EA 外观流程固定类名

        public const string 边缘破损 = "边缘破损";

        public const string 边缘漏箔 = "边缘漏箔";
        public const string AT漏金属 = "AT漏金属";
        public const string 涂布不良 = "涂布不良";
        public const string 未分类 = "未分类";

        /// <summary>两种机型的 EA 流程都会发出的固定类名（含分类超限/未分类兜底）。</summary>
        public static readonly string[] CommonStation1FixedNames =
        {
            边缘破损,
            边缘漏箔,
            AT漏金属,
            涂布不良,
            未分类,
        };

        /// <summary>五金裁图流程额外 emit 的类名。</summary>
        public const string 首片NG = "首片NG";
        public const string 裁图异常 = "裁图异常";

        public static readonly string[] WuJinStation1FixedNames =
        {
            首片NG,
            裁图异常,
        };

        #endregion

        /// <summary>名称统一去首尾空格；空值返回空串。</summary>
        public static string NormalizeName(string name)
        {
            return string.IsNullOrWhiteSpace(name) ? string.Empty : name.Trim();
        }

        /// <summary>按 Ordinal 判断名称是否已存在；比较前双方都去首尾空格。</summary>
        public static bool IsDuplicateName(string name, IEnumerable<string> existingNames)
        {
            string target = NormalizeName(name);
            if (target.Length == 0 || existingNames == null) return false;

            foreach (string existing in existingNames)
            {
                if (string.Equals(target, NormalizeName(existing), StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        /// <summary>找出工位3缺陷表里不属于运行期类名的项（含空名、首尾空格导致不匹配的项）。</summary>
        public static List<string> FindInvalidStation3Names(IEnumerable<string> names)
        {
            List<string> invalid = new List<string>();
            if (names == null) return invalid;

            foreach (string raw in names)
            {
                string name = NormalizeName(raw);
                if (name.Length == 0 || Array.IndexOf(Station3DefectNames, name) < 0)
                    invalid.Add(raw ?? string.Empty);
            }
            return invalid;
        }

        /// <summary>
        /// 五金工位1的候选类名：固定名 + 配方分类规则里的 NgTypes/OverflowClassName。
        /// 分类规则读不到时仍返回固定名，但 IsAuthoritative=false，界面只提示不硬警告。
        /// </summary>
        public static DefectNameCatalog GetWuJinStation1KnownNames(string processDirectory)
        {
            bool authoritative;
            List<string> classifierNames = ReadStation1ClassifierNames(processDirectory, out authoritative);

            List<string> names = new List<string>();
            AddDistinct(names, CommonStation1FixedNames);
            AddDistinct(names, WuJinStation1FixedNames);
            AddDistinct(names, classifierNames);
            return new DefectNameCatalog(names, authoritative);
        }

        /// <summary>
        /// 从配方的 Process 目录读涂布检测的 RuleConfigPath，再只读解析分类规则 JSON。
        /// 不创建目录、不改名文件；解析失败只记日志。
        /// </summary>
        public static List<string> ReadStation1ClassifierNames(string processDirectory, out bool authoritative)
        {
            authoritative = false;
            List<string> names = new List<string>();

            foreach (string configPath in CollectRuleConfigPaths(processDirectory))
            {
                if (TryReadClassifierNames(configPath, names))
                    authoritative = true;
            }

            if (!authoritative)
            {
                // 运行期插件在配置路径失效时也会回退到同一份默认配置，因此默认配置读成功同样算权威清单。
                string defaultPath = Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    "Config", "Plugin.DefectCoat", "FeatureRuleClassifierConfig.json");
                authoritative = TryReadClassifierNames(defaultPath, names);
            }

            return names;
        }

        /// <summary>扫描 Process 目录下所有模块参数 XML，收集根节点为 ParamsDefectCoat 的 RuleConfigPath。</summary>
        private static List<string> CollectRuleConfigPaths(string processDirectory)
        {
            List<string> paths = new List<string>();
            if (string.IsNullOrWhiteSpace(processDirectory) || !Directory.Exists(processDirectory))
                return paths;

            try
            {
                foreach (string file in Directory.EnumerateFiles(processDirectory, "*.xml", SearchOption.AllDirectories))
                {
                    try
                    {
                        XmlDocument document = new XmlDocument();
                        document.Load(file);
                        if (document.DocumentElement == null ||
                            !string.Equals(document.DocumentElement.Name, "ParamsDefectCoat", StringComparison.Ordinal))
                            continue;

                        XmlNode node = document.DocumentElement["RuleConfigPath"];
                        string path = node == null ? string.Empty : node.InnerText?.Trim();
                        if (string.IsNullOrWhiteSpace(path)) continue;

                        string fullPath = ResolveConfigPath(path);
                        if (fullPath == null) continue;
                        if (!paths.Any(p => string.Equals(p, fullPath, StringComparison.OrdinalIgnoreCase)))
                            paths.Add(fullPath);
                    }
                    catch (Exception ex)
                    {
                        MessageNotify.AddErrorLog($"读取缺陷分类规则路径失败：{file}\r\n{ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog($"扫描缺陷分类规则目录失败：{processDirectory}\r\n{ex.Message}");
            }

            return paths;
        }

        private static string ResolveConfigPath(string path)
        {
            string fullPath = Path.IsPathRooted(path)
                ? path
                : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);

            if (!File.Exists(fullPath) &&
                !fullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                string withJson = fullPath + ".json";
                if (File.Exists(withJson)) fullPath = withJson;
            }

            return File.Exists(fullPath) ? fullPath : null;
        }

        private static bool TryReadClassifierNames(string configPath, List<string> target)
        {
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
                return false;

            try
            {
                JObject root = JObject.Parse(File.ReadAllText(configPath, Encoding.UTF8));
                AddDistinct(target, ReadNames(root["NgTypes"] as JArray));

                string overflow = (string)root["OverflowClassName"];
                AddDistinct(target, new[] { overflow });
                AddDistinct(target, new[] { 未分类 });
                return true;
            }
            catch (Exception ex)
            {
                MessageNotify.AddErrorLog($"解析缺陷分类规则失败：{configPath}\r\n{ex.Message}");
                return false;
            }
        }

        private static IEnumerable<string> ReadNames(JArray array)
        {
            if (array == null) yield break;
            foreach (JToken token in array)
            {
                string name = (string)token?["Name"];
                if (!string.IsNullOrWhiteSpace(name)) yield return name;
            }
        }

        private static void AddDistinct(List<string> target, IEnumerable<string> names)
        {
            if (names == null) return;
            foreach (string raw in names)
            {
                string name = NormalizeName(raw);
                if (name.Length == 0) continue;
                if (target.Any(p => string.Equals(p, name, StringComparison.Ordinal))) continue;
                target.Add(name);
            }
        }

#if DEBUG
        static DieCutDefectCatalog()
        {
            // 纯逻辑自检：不依赖界面和文件。
            System.Diagnostics.Debug.Assert(Station3DefectNames.Length == 6, "工位3类名数量应为6");
            System.Diagnostics.Debug.Assert(Station3DefectNames.Distinct(StringComparer.Ordinal).Count() == 6, "工位3类名不应重复");
            System.Diagnostics.Debug.Assert(NormalizeName(" 极片有无 ") == 极片有无, "名称应去首尾空格");
            System.Diagnostics.Debug.Assert(IsDuplicateName(" 极片有无 ", Station3DefectNames), "查重应忽略首尾空格");
            System.Diagnostics.Debug.Assert(FindInvalidStation3Names(new[] { 极片有无, "空泊", "" }).Count == 2, "应筛选出2个无效项");
        }
#endif
    }

    /// <summary>某个工位的已知缺陷类名清单；IsAuthoritative=false 表示候选可能不全，界面不应硬警告。</summary>
    public sealed class DefectNameCatalog
    {
        public IReadOnlyList<string> Names { get; }
        public bool IsAuthoritative { get; }

        public DefectNameCatalog(IReadOnlyList<string> names, bool isAuthoritative)
        {
            Names = names ?? new List<string>();
            IsAuthoritative = isAuthoritative;
        }
    }
}
