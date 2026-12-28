using System.Collections.Generic;

namespace Frame_UI
{
    /// <summary>
    /// 默认深色主题：与 BaoCode 当前深色主题「Bao Dark」配色对齐
    /// （底色 #212120 / 面板 #282827 / 深面板 #1B1B1A / 浮层 #31312F /
    ///  边框 #373735、#474643 / 文本 #E1E0DC、#B0AFA9、#7E7D78 /
    ///  主色 #E5BA7D / 主色悬停 #EDC994 / 成功 #9DC08B / 失败 #E8877A）。
    /// 这里是整个仓库唯一允许出现十六进制色值的地方之一，
    /// 另一个允许位置是两个适配器的 Theme 资源文件。
    /// </summary>
    public static class DefaultDarkTheme
    {
        public static UiTokens Create()
        {
            return new UiTokens
            {
                Canvas = UiColor.FromHex("#212120"),
                Panel = UiColor.FromHex("#282827"),
                PanelDeep = UiColor.FromHex("#1B1B1A"),
                GridLine = UiColor.FromHex("#2E2E2C"),

                Line = UiColor.FromHex("#474643"),
                Divider = UiColor.FromHex("#373735"),
                LineSubtle = UiColor.FromHex("#2E2E2C"),

                TextPrimary = UiColor.FromHex("#E1E0DC"),
                TextSecondary = UiColor.FromHex("#B0AFA9"),
                TextHint = UiColor.FromHex("#7E7D78"),

                AccentPrimary = UiColor.FromHex("#E5BA7D"),
                AccentSecondary = UiColor.FromHex("#BFA0C9"),
                AccentMuted = UiColor.FromHex("#EDC994"),
                AccentHover = UiColor.FromHex("#EDC994"),

                StateOk = UiColor.FromHex("#9DC08B"),
                StateFail = UiColor.FromHex("#E8877A"),
                StateWarn = UiColor.FromHex("#D4A645"),
                StateIdle = UiColor.FromHex("#7E7D78"),

                SelectionBg = UiColor.FromHex("#423B30"),
                SelectionBorder = UiColor.FromHex("#E5BA7D"),
                ButtonBg = UiColor.FromHex("#31312F"),
                ButtonBorder = UiColor.FromHex("#474643"),
                ButtonHoverBg = UiColor.FromHex("#373633"),

                FontFamily = "Microsoft YaHei UI",
                FontSizeTitle = 15f,
                FontSizeBody = 13f,
                FontSizeCaption = 11f,

                SpacingXs = 4,
                SpacingSm = 8,
                SpacingMd = 14,
                SpacingLg = 20,
                RadiusCard = 0,
                RadiusInput = 2,
                ControlHeight = 32,

                CategoryColors = new Dictionary<string, UiColor>
                {
                    { "相机", UiColor.FromHex("#9DC08B") },
                    { "测量", UiColor.FromHex("#E5BA7D") },
                    { "尺寸", UiColor.FromHex("#E5BA7D") },
                    { "检测", UiColor.FromHex("#BFA0C9") },
                    { "瑕疵", UiColor.FromHex("#BFA0C9") },
                    { "定位", UiColor.FromHex("#D4A645") },
                    { "标定", UiColor.FromHex("#8FA9C2") },
                }
            };
        }
    }
}
