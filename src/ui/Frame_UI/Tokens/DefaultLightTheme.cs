using System.Collections.Generic;

namespace Frame_UI
{
    /// <summary>
    /// 默认浅色主题：与 BaoCode 浅色主题「Bao Light」配色对齐
    /// （底色 #F3F3F1 / 面板 #FCFBFA / 深面板 #E8E8E5 / 浮层 #E8E8E5 /
    ///  边框 #DDDCD9、#D3D1CE / 文本 #292927、#656360、#95948F /
    ///  主色 #E2B373 / 主色悬停 #D9A862 / 成功 #5C7F37 / 失败 #B0443A / 警示 #B08A2C）。
    /// 与 DefaultDarkTheme 语义角色一一对应。
    /// </summary>
    public static class DefaultLightTheme
    {
        public static UiTokens Create()
        {
            return new UiTokens
            {
                Canvas = UiColor.FromHex("#F3F3F1"),
                Panel = UiColor.FromHex("#FCFBFA"),
                PanelDeep = UiColor.FromHex("#E8E8E5"),
                GridLine = UiColor.FromHex("#E6E6E3"),

                Line = UiColor.FromHex("#D3D1CE"),
                Divider = UiColor.FromHex("#DDDCD9"),
                LineSubtle = UiColor.FromHex("#E6E6E3"),

                TextPrimary = UiColor.FromHex("#292927"),
                TextSecondary = UiColor.FromHex("#656360"),
                TextHint = UiColor.FromHex("#95948F"),

                AccentPrimary = UiColor.FromHex("#E2B373"),
                AccentSecondary = UiColor.FromHex("#7A55A8"),
                AccentMuted = UiColor.FromHex("#8F6528"),
                AccentHover = UiColor.FromHex("#D9A862"),

                StateOk = UiColor.FromHex("#5C7F37"),
                StateFail = UiColor.FromHex("#B0443A"),
                StateWarn = UiColor.FromHex("#B08A2C"),
                StateIdle = UiColor.FromHex("#AEADA8"),

                SelectionBg = UiColor.FromHex("#EFE5D5"),
                SelectionBorder = UiColor.FromHex("#E2B373"),
                ButtonBg = UiColor.FromHex("#E8E8E5"),
                ButtonBorder = UiColor.FromHex("#D3D1CE"),
                ButtonHoverBg = UiColor.FromHex("#EDECE9"),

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
                    { "相机", UiColor.FromHex("#5C7F37") },
                    { "测量", UiColor.FromHex("#E2B373") },
                    { "尺寸", UiColor.FromHex("#E2B373") },
                    { "检测", UiColor.FromHex("#7A55A8") },
                    { "瑕疵", UiColor.FromHex("#7A55A8") },
                    { "定位", UiColor.FromHex("#B08A2C") },
                    { "标定", UiColor.FromHex("#4F7398") },
                }
            };
        }
    }
}
