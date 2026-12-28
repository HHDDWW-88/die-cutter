using DefectRuleClassifier.Core.Serialization;
using System;
using System.IO;

namespace Plugin.DefectCoatAvgGray.Services
{
    /// <summary>
    /// 统一生成 Demo 和后续插件集成使用的默认参数路径。
    /// 默认放在软件根目录下的 Config\Plugin.DefectCoatAvgGray，用户仍可在界面手动改到其他模块路径。
    ///
    /// 注意：基础设施 DefectRuleClassifier 有独立的同名服务，默认是
    /// Config\DefectDetectProcessDemo\FeatureRuleClassifierConfig.xml；本类默认是 .json。
    /// 两者服务于不同工具，不要互相替换。
    /// </summary>
    public static class DefaultConfigPathService
    {
        /// <summary>模块默认配置目录名。最终目录为 软件根目录\Config\Plugin.DefectCoatAvgGray。</summary>
        private const string ModuleDirectoryName = "Plugin.DefectCoatAvgGray";

        /// <summary>特征值分类规则默认文件名。传统分类器和 AI 配置会基于该路径改扩展名生成。</summary>
        private const string FeatureRuleFileName = "FeatureRuleClassifierConfig.json";

        /// <summary>获取当前宿主软件根目录。插件 DLL 被宿主加载后，该值通常是宿主 exe 所在目录。</summary>
        public static string GetSoftwareRoot()
        {
            return AppDomain.CurrentDomain.BaseDirectory;
        }

        /// <summary>获取本插件默认配置目录，不负责创建目录。</summary>
        public static string GetModuleConfigDirectory()
        {
            return Path.Combine(GetSoftwareRoot(), "Config", ModuleDirectoryName);
        }

        /// <summary>获取特征值分类规则默认路径。</summary>
        public static string GetDefaultFeatureRulePath()
        {
            return Path.Combine(GetModuleConfigDirectory(), FeatureRuleFileName);
        }

        /// <summary>根据特征规则路径生成传统分类器配置路径，保证三类配置位于同一组文件。</summary>
        public static string GetDefaultModelClassifierPath(string featureRulePath)
        {
            return Path.ChangeExtension(EnsureFeatureRulePath(featureRulePath), ".ModelClassifier.json");
        }

        /// <summary>根据特征规则路径生成 AI 分类配置路径，保证三类配置位于同一组文件。</summary>
        public static string GetDefaultAiClassifierPath(string featureRulePath)
        {
            return Path.ChangeExtension(EnsureFeatureRulePath(featureRulePath), ".AiClassifier.json");
        }

        /// <summary>当外部未指定规则路径时回退到默认路径；不会检查文件是否存在。</summary>
        public static string EnsureFeatureRulePath(string path)
        {
            return string.IsNullOrWhiteSpace(path) ? GetDefaultFeatureRulePath() : path;
        }

        /// <summary>
        /// 运行期加载前使用：配置路径存在则保留，不存在则回退默认路径。
        /// 界面编辑路径时仍用 EnsureFeatureRulePath，避免把用户刚输入、尚未保存的新路径改掉。
        /// </summary>
        public static string EnsureRuntimeFeatureRulePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return GetDefaultFeatureRulePath();

            string resolved = ResolvePath(path);
            string withJson = resolved.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? resolved
                : resolved + ".json";
            return File.Exists(withJson) ? ResolvePath(path) : GetDefaultFeatureRulePath();
        }

        /// <summary>
        /// 解析配置里记录的模型/规则路径。
        /// 绝对路径原样返回（老现场配置不受影响）；相对路径按软件根目录解析，
        /// 这样配置 JSON 才能随程序一起拷到另一台机器而仍然有效。
        /// </summary>
        public static string ResolvePath(string path)
        {
            return PathPortability.Resolve(path);
        }

        /// <summary>旧机器绝对路径失效时按当前软件根重定位；找不到返回原值。</summary>
        public static string RebaseIfMissing(string path)
        {
            return PathPortability.RebaseIfMissing(path);
        }

        /// <summary>路径存在（必要时重定位）则返回它，否则返回默认路径。</summary>
        public static string EnsureExistingOr(string path, string fallback)
        {
            return PathPortability.EnsureExistingOr(path, fallback);
        }

        /// <summary>软件根内的路径转相对路径保存，根外的保持绝对。</summary>
        public static string ToPortable(string path)
        {
            return PathPortability.ToPortable(path);
        }
    }
}
