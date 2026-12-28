using System;
using System.Drawing;
using System.Reflection;

namespace Frame_UI.WinForms
{
    /// <summary>
    /// AntdUI 主题适配器。
    ///
    /// 存在理由：工艺视图链（FormCraftBase : AntdUI.Window）用的是 AntdUI 自绘控件，
    /// 它们不吃 WinFormsThemeApplier 下发的 BackColor/ForeColor —— 真机表现为
    /// "背景变了、控件还是原样"。AntdUI 必须走它自己的全局开关。
    ///
    /// 为什么用反射而不是直接引用 AntdUI：
    ///   1. AntdUI 是第三方 DLL（DLL\UiDLL\AntdUI.dll），只有部分工程引用它；
    ///      加编译期依赖会把这份耦合扩散到整个 UI 层。
    ///   2. 只用到 Config.Mode / Config.Font 与 Style.LoadCustom，
    ///      代价远小于一处强类型依赖。
    ///
    /// 统一主题色（实测 API，以 AntdUI 1.6.13 为准）：
    ///   Config 只暴露 Mode（TAMode.Auto/Light/Dark）/ Font 等开关，不接受自定义颜色；
    ///   但 Style.LoadCustom(IColor&lt;Color&gt;) 可以塞进自定义色板，Theme.Dark/Light 的颜色属性可写。
    ///   因此按令牌生成色板（以当前明暗基板为底，只覆盖映射到的属性），再 LoadCustom 替换 Style.Db。
    ///
    /// 注意：Config.Mode 的 setter 会把 Style.Db 重置回 AntdUI 内置色板（实测），
    /// 所以调用顺序必须是先设 Mode、再 LoadCustom；反过来自定义颜色会被覆盖掉。
    /// 1.6.13 也没有 Config.IsDark（早期版本的成员），全局深色必须写 Config.Mode。
    /// </summary>
    public static class AntdUiThemeAdapter
    {
        /// <summary>是否已找到 AntdUI（未引用该库的工程里为 false，调用即静默跳过）。</summary>
        public static bool IsAvailable
        {
            get { return ResolveConfigType() != null; }
        }

        /// <summary>把 AntdUI 切到与当前主题一致的色板并统一字体。幂等，可在任意时刻重复调用。</summary>
        public static void Apply(UiTokens tokens)
        {
            Type config = ResolveConfigType();
            if (config == null) return;

            try
            {
                // Config.Mode 是 TAMode 枚举（Auto/Light/Dark），按当前主题映射。
                PropertyInfo mode = config.GetProperty("Mode", BindingFlags.Public | BindingFlags.Static);
                if (mode != null && mode.CanWrite && mode.PropertyType.IsEnum)
                {
                    string modeName = ThemeService.CurrentThemeName == UiThemeCatalog.LightThemeName
                        ? "Light"
                        : "Dark";
                    object value = Enum.Parse(mode.PropertyType, modeName);
                    mode.SetValue(null, value, null);
                }

                // 必须在设置 Mode 之后：Mode 的 setter 会重置 Style.Db，先 LoadCustom 会被覆盖。
                ApplyPalette(config, tokens);

                PropertyInfo font = config.GetProperty("Font", BindingFlags.Public | BindingFlags.Static);
                if (font != null && font.CanWrite && tokens != null && !string.IsNullOrEmpty(tokens.FontFamily))
                {
                    font.SetValue(null, new Font(tokens.FontFamily, 9f), null);
                }
            }
            catch (Exception)
            {
                // 外观适配失败不应影响业务启动：AntdUI 版本差异时不抛到调用方。
            }
        }

        /// <summary>
        /// 按 UiTokens 生成 AntdUI 色板并替换 Style.Db。
        /// 以当前明暗对应的 Theme.Dark/Light 为底：未映射属性（如 Fill* 低透明叠加色）沿用 AntdUI 原值，
        /// 避免把不透明令牌色填进需要透明度的绘制逻辑。
        /// </summary>
        private static void ApplyPalette(Type config, UiTokens tokens)
        {
            if (tokens == null) return;

            Assembly assembly = config.Assembly;
            Type styleType = assembly.GetType("AntdUI.Style", false);
            bool isLight = ThemeService.CurrentThemeName == UiThemeCatalog.LightThemeName;
            Type paletteType = assembly.GetType(isLight ? "AntdUI.Theme.Light" : "AntdUI.Theme.Dark", false);
            if (styleType == null || paletteType == null) return;

            MethodInfo loadCustom = FindLoadCustom(styleType);
            if (loadCustom == null) return;

            object palette = Activator.CreateInstance(paletteType);
            Color canvas = ToColor(tokens.Canvas);
            // 主色/状态色上的墨色：按底色亮度在深浅两个令牌色之间选（暗色主题深墨=画布色，浅色主题深墨=正文色）
            Color lightInk = isLight ? canvas : ToColor(tokens.TextPrimary);
            Color darkInk = isLight ? ToColor(tokens.TextPrimary) : canvas;

            // 主色与状态色
            Color primary = ToColor(tokens.AccentPrimary);
            Set(palette, paletteType, "Primary", primary);
            Set(palette, paletteType, "PrimaryColor", InkFor(primary, lightInk, darkInk));
            Set(palette, paletteType, "PrimaryHover", ToColor(tokens.AccentHover));
            Set(palette, paletteType, "PrimaryActive", Blend(primary, canvas, 0.25));
            Set(palette, paletteType, "PrimaryBg", ToColor(tokens.SelectionBg));

            SetState(palette, paletteType, "Success", ToColor(tokens.StateOk), canvas, lightInk, darkInk);
            SetState(palette, paletteType, "Warning", ToColor(tokens.StateWarn), canvas, lightInk, darkInk);
            SetState(palette, paletteType, "Error", ToColor(tokens.StateFail), canvas, lightInk, darkInk);
            SetState(palette, paletteType, "Info", primary, canvas, lightInk, darkInk);

            // 文本
            Set(palette, paletteType, "TextBase", ToColor(tokens.TextPrimary));
            Set(palette, paletteType, "Text", ToColor(tokens.TextPrimary));
            Set(palette, paletteType, "TextSecondary", ToColor(tokens.TextSecondary));
            Set(palette, paletteType, "TextTertiary", ToColor(tokens.TextHint));
            Set(palette, paletteType, "TextQuaternary", ToColor(tokens.TextHint));

            // 背景
            Set(palette, paletteType, "BgBase", canvas);
            Set(palette, paletteType, "BgLayout", canvas);
            Set(palette, paletteType, "BgContainer", ToColor(tokens.Panel));
            Set(palette, paletteType, "BgElevated", ToColor(tokens.SelectionBg));

            // 边框与分隔线
            Set(palette, paletteType, "BorderColor", ToColor(tokens.Line));
            Set(palette, paletteType, "BorderSecondary", ToColor(tokens.LineSubtle));
            Set(palette, paletteType, "BorderColorDisable", ToColor(tokens.LineSubtle));
            Set(palette, paletteType, "Split", ToColor(tokens.Divider));

            // 默认控件、标签、悬浮态与滑块禁用态
            Set(palette, paletteType, "DefaultBg", ToColor(tokens.ButtonBg));
            Set(palette, paletteType, "DefaultColor", ToColor(tokens.TextPrimary));
            Set(palette, paletteType, "DefaultBorder", ToColor(tokens.ButtonBorder));
            Set(palette, paletteType, "TagDefaultBg", ToColor(tokens.SelectionBg));
            Set(palette, paletteType, "TagDefaultColor", ToColor(tokens.TextSecondary));
            Set(palette, paletteType, "HoverBg", ToColor(tokens.ButtonHoverBg));
            Set(palette, paletteType, "HoverColor", ToColor(tokens.TextPrimary));
            Set(palette, paletteType, "SliderHandleColorDisabled", ToColor(tokens.StateIdle));

            // 备注：Fill/FillSecondary/FillTertiary/FillQuaternary 是半透明叠加色（白/黑 + alpha），
            // 保留基板自带值即可随明暗自适应，不能直接映射成不透明令牌色。

            loadCustom.Invoke(null, new object[] { palette });
        }

        /// <summary>状态色家族：主色 + 叠加在画布上的底/描边/悬浮/激活，随明暗自适应。</summary>
        private static void SetState(object palette, Type paletteType, string name, Color main, Color canvas, Color lightInk, Color darkInk)
        {
            Set(palette, paletteType, name, main);
            Set(palette, paletteType, name + "Color", InkFor(main, lightInk, darkInk));
            Set(palette, paletteType, name + "Bg", Blend(main, canvas, 0.85));
            Set(palette, paletteType, name + "Border", Blend(main, canvas, 0.55));
            Set(palette, paletteType, name + "Hover", Blend(main, canvas, 0.20));
            Set(palette, paletteType, name + "Active", Blend(main, canvas, 0.35));
        }

        /// <summary>按属性名写颜色；版本差异缺属性时静默跳过，不影响其余配色。</summary>
        private static void Set(object palette, Type paletteType, string name, Color color)
        {
            PropertyInfo property = paletteType.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property != null && property.CanWrite && property.PropertyType == typeof(Color))
            {
                property.SetValue(palette, color, null);
            }
        }

        /// <summary>取 LoadCustom(IColor&lt;Color&gt;) 重载：另一个重载吃 string 色板，不能混用。</summary>
        private static MethodInfo FindLoadCustom(Type styleType)
        {
            foreach (MethodInfo method in styleType.GetMethods(BindingFlags.Public | BindingFlags.Static))
            {
                if (method.Name != "LoadCustom") continue;
                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length == 1
                    && parameters[0].ParameterType.IsGenericType
                    && parameters[0].ParameterType.GetGenericArguments()[0] == typeof(Color))
                {
                    return method;
                }
            }
            return null;
        }

        private static Color ToColor(UiColor color)
        {
            return Color.FromArgb(color.R, color.G, color.B);
        }

        /// <summary>按底色亮度选墨色：亮底用深墨、暗底用浅墨（阈值与 ToolGlyph 的对比墨色一致）。</summary>
        private static Color InkFor(Color background, Color lightInk, Color darkInk)
        {
            double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255d;
            return luminance > 0.55 ? darkInk : lightInk;
        }

        /// <summary>向 background 混合 amount（0~1）：浅色主题得到更浅的色调，深色主题得到更暗的色调。</summary>
        private static Color Blend(Color color, Color background, double amount)
        {
            return Color.FromArgb(
                (int)Math.Round(color.R * (1 - amount) + background.R * amount),
                (int)Math.Round(color.G * (1 - amount) + background.G * amount),
                (int)Math.Round(color.B * (1 - amount) + background.B * amount));
        }

        /// <summary>
        /// 定位 AntdUI.Config 类型。
        ///
        /// 不能用 AppDomain.CurrentDomain.GetAssemblies() 遍历：
        /// 程序集是按需加载的，而本方法在 Program.cs 启动阶段调用，
        /// 此时还没有任何代码触碰过 AntdUI 的类型，它压根不在已加载列表里，
        /// 结果恒为 null、适配器静默跳过（真机表现就是"背景变了、控件没变"）。
        /// 因此必须按程序集名解析，由运行时自行加载。
        /// </summary>
        private static Type ResolveConfigType()
        {
            // 优先按"类型, 程序集"全名解析；AntdUI.dll 已随宿主输出，可被加载。
            Type resolved = Type.GetType("AntdUI.Config, AntdUI", false);
            if (resolved != null) return resolved;

            // 兜底：显式按名称加载（未引用 AntdUI 的工程会抛，直接放弃）。
            try
            {
                Assembly assembly = Assembly.Load("AntdUI");
                return assembly == null ? null : assembly.GetType("AntdUI.Config", false);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
