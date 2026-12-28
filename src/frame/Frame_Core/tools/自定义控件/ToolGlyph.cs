using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Frame_Core
{
    /// <summary>
    /// 工具栏几何图标（播放 / 停止 / 上一片 / 下一片）。
    ///
    /// 存在理由：这些按钮以前用字符文本（▶ ■ ◀◀ ▶▶）冒充图标，
    /// 字形取决于系统字体是否收录（真机表现：上一片只剩一条竖杠、下一片和启动键同形），
    /// 也不能跟随状态配色。这里用 GDI+ 直接画，字号/DPI/字体都无关。
    /// </summary>
    public static class ToolGlyph
    {
        /// <summary>实心三角，指向右（启动）。</summary>
        public static Image Play(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float h = size * 0.72f;
                float w = h * 0.86f;
                float left = size * 0.22f;
                float top = (size - h) / 2f;
                g.FillPolygon(new SolidBrush(ink), new[]
                {
                    new PointF(left, top),
                    new PointF(left, top + h),
                    new PointF(left + w, top + h / 2f)
                });
            });
        }

        /// <summary>实心方块（运行中 / 停止）。</summary>
        public static Image Stop(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float side = size * 0.56f;
                float pos = (size - side) / 2f;
                g.FillRectangle(new SolidBrush(ink), pos, pos, side, side);
            });
        }

        /// <summary>竖线 + 左向三角（回到上一片）。</summary>
        public static Image SkipPrev(int size, Color ink)
        {
            return Draw(size, g => DrawSkip(g, size, ink, true));
        }

        /// <summary>右向三角 + 竖线（推进到下一片）。</summary>
        public static Image SkipNext(int size, Color ink)
        {
            return Draw(size, g => DrawSkip(g, size, ink, false));
        }

        /// <summary>眼睛（相机标题栏的“预览”）。</summary>
        public static Image Preview(int size, Color ink)
        {
            return Draw(size, g =>
            {
                // 以 32 格为设计网格再按 size 缩放，14px 下笔画不出画布
                float u = size / 32f;
                using (Pen pen = new Pen(ink, Math.Max(1.5f, 2.6f * u)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;

                    // 眼廓：上下各一条贝塞尔弧闭合成杏仁形
                    using (GraphicsPath eye = new GraphicsPath())
                    {
                        eye.AddBezier(3f * u, 16f * u, 9f * u, 6f * u, 23f * u, 6f * u, 29f * u, 16f * u);
                        eye.AddBezier(29f * u, 16f * u, 23f * u, 26f * u, 9f * u, 26f * u, 3f * u, 16f * u);
                        g.DrawPath(pen, eye);
                    }

                    // 瞳孔
                    using (SolidBrush pupil = new SolidBrush(ink))
                    {
                        g.FillEllipse(pupil, 12.5f * u, 12.5f * u, 7f * u, 7f * u);
                    }
                }
            });
        }

        /// <summary>四角外扩箭头（相机标题栏的“适应”）。</summary>
        public static Image FitWindow(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float u = size / 32f;
                using (Pen pen = new Pen(ink, Math.Max(1.5f, 2.6f * u)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    for (int i = 0; i < 4; i++)
                    {
                        DrawCornerArrow(g, pen, u, (i & 1) != 0, (i & 2) != 0);
                    }
                }
            });
        }

        /// <summary>从中心附近指向一个角的箭头（right=右、bottom=下）。</summary>
        private static void DrawCornerArrow(Graphics g, Pen pen, float u, bool right, bool bottom)
        {
            float sx = right ? 1f : -1f;
            float sy = bottom ? 1f : -1f;
            float cx = 16f * u;
            float cy = 16f * u;
            float tipX = cx + sx * 12f * u;
            float tipY = cy + sy * 12f * u;

            g.DrawLine(pen, cx + sx * 3f * u, cy + sy * 3f * u, tipX, tipY);
            // 箭头两翼：从箭尖沿水平/竖直方向折回
            g.DrawLine(pen, tipX, tipY, tipX - sx * 5f * u, tipY);
            g.DrawLine(pen, tipX, tipY, tipX, tipY - sy * 5f * u);
        }

        /// <summary>齿轮（自动模式：设备自动运行）。</summary>
        public static Image AutoMode(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float c = size / 2f;
                float r = size * 0.28f;
                float tooth = size * 0.13f;
                using (Pen pen = new Pen(ink, Math.Max(1.4f, size * 0.11f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawEllipse(pen, c - r, c - r, r * 2f, r * 2f);
                    for (int i = 0; i < 8; i++)
                    {
                        double angle = i * Math.PI / 4d;
                        float cos = (float)Math.Cos(angle);
                        float sin = (float)Math.Sin(angle);
                        g.DrawLine(pen,
                            c + cos * r, c + sin * r,
                            c + cos * (r + tooth), c + sin * (r + tooth));
                    }
                }
                using (SolidBrush brush = new SolidBrush(ink))
                {
                    float hub = r * 0.34f;
                    g.FillEllipse(brush, c - hub, c - hub, hub * 2f, hub * 2f);
                }
            });
        }

        /// <summary>锥形瓶（仿真模式：不接设备的离线跑图）。</summary>
        public static Image SimMode(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float c = size / 2f;
                float neckHalf = size * 0.08f;
                float top = size * 0.16f;
                float shoulder = size * 0.42f;
                float bottom = size * 0.84f;
                float footHalf = size * 0.32f;

                using (Pen pen = new Pen(ink, Math.Max(1.4f, size * 0.09f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLine(pen, c - neckHalf, top, c - neckHalf, shoulder);
                    g.DrawLine(pen, c + neckHalf, top, c + neckHalf, shoulder);
                    g.DrawLine(pen, c - neckHalf, shoulder, c - footHalf, bottom);
                    g.DrawLine(pen, c + neckHalf, shoulder, c + footHalf, bottom);
                    g.DrawLine(pen, c - footHalf, bottom, c + footHalf, bottom);
                    g.DrawLine(pen, c - footHalf * 0.55f, size * 0.68f, c + footHalf * 0.55f, size * 0.68f);
                }
            });
        }

        /// <summary>垃圾篓（清除数据）。</summary>
        public static Image ClearData(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float c = size / 2f;
                float lidY = size * 0.28f;
                float bodyTop = size * 0.34f;
                float bodyBottom = size * 0.84f;
                float half = size * 0.26f;

                using (Pen pen = new Pen(ink, Math.Max(1.4f, size * 0.09f)))
                {
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLine(pen, size * 0.16f, lidY, size * 0.84f, lidY);
                    g.DrawLine(pen, c - size * 0.10f, size * 0.18f, c + size * 0.10f, size * 0.18f);
                    g.DrawLine(pen, c - size * 0.10f, size * 0.18f, c - size * 0.10f, lidY);
                    g.DrawLine(pen, c + size * 0.10f, size * 0.18f, c + size * 0.10f, lidY);
                    g.DrawLine(pen, c - half, bodyTop, c - half * 0.8f, bodyBottom);
                    g.DrawLine(pen, c + half, bodyTop, c + half * 0.8f, bodyBottom);
                    g.DrawLine(pen, c - half * 0.8f, bodyBottom, c + half * 0.8f, bodyBottom);
                    g.DrawLine(pen, c - size * 0.08f, size * 0.42f, c - size * 0.05f, size * 0.76f);
                    g.DrawLine(pen, c + size * 0.08f, size * 0.42f, c + size * 0.05f, size * 0.76f);
                }
            });
        }

        /// <summary>卷轴（开始 / 结束膜卷）。</summary>
        public static Image FilmRoll(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float c = size / 2f;
                float outer = size * 0.30f;
                float inner = size * 0.12f;

                using (Pen pen = new Pen(ink, Math.Max(1.4f, size * 0.10f)))
                {
                    g.DrawEllipse(pen, c - outer, c - outer, outer * 2f, outer * 2f);
                    g.DrawEllipse(pen, c - inner, c - inner, inner * 2f, inner * 2f);
                    // 卷尾：从外圆右下角伸出一小段
                    g.DrawLine(pen, c + outer * 0.72f, c + outer * 0.72f, size * 0.92f, size * 0.92f);
                }
            });
        }

        /// <summary>换卷：上下两条反向箭头（交换）。</summary>
        public static Image SwitchRoll(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float u = size / 32f;
                float x0 = 7f * u;
                float x1 = 25f * u;
                float yTop = 12f * u;
                float yBottom = 20f * u;
                float a = 4.5f * u;

                using (Pen pen = new Pen(ink, Math.Max(1.4f, 2.4f * u)))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, x0, yTop, x1 - a * 0.6f, yTop);
                    g.DrawLine(pen, x1, yBottom, x0 + a * 0.6f, yBottom);
                }

                using (SolidBrush brush = new SolidBrush(ink))
                {
                    // 上箭头在右端，指右
                    g.FillPolygon(brush, new[]
                    {
                        new PointF(x1, yTop),
                        new PointF(x1 - a, yTop - a * 0.6f),
                        new PointF(x1 - a, yTop + a * 0.6f)
                    });
                    // 下箭头在左端，指左
                    g.FillPolygon(brush, new[]
                    {
                        new PointF(x0, yBottom),
                        new PointF(x0 + a, yBottom - a * 0.6f),
                        new PointF(x0 + a, yBottom + a * 0.6f)
                    });
                }
            });
        }

        /// <summary>两条竖杠（暂停）。</summary>
        public static Image Pause(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float barWidth = size * 0.20f;
                float gap = size * 0.18f;
                float height = size * 0.58f;
                float top = (size - height) / 2f;
                float left = (size - (barWidth * 2 + gap)) / 2f;

                using (SolidBrush brush = new SolidBrush(ink))
                {
                    g.FillRectangle(brush, left, top, barWidth, height);
                    g.FillRectangle(brush, left + barWidth + gap, top, barWidth, height);
                }
            });
        }

        /// <summary>空心圆点（空闲）。</summary>
        public static Image IdleDot(int size, Color ink)
        {
            return Draw(size, g =>
            {
                float ring = size * 0.56f;
                float left = (size - ring) / 2f;
                using (Pen pen = new Pen(ink, Math.Max(1.4f, size * 0.12f)))
                {
                    g.DrawEllipse(pen, left, left, ring, ring);
                }
            });
        }

        /// <summary>
        /// 宿主注入的主题墨色解析器：参数为背景色，返回可读的前景墨色。
        /// Frame_Core 不能引用 Frame_UI，因此由宿主启动时接到 ColorBridge 令牌。
        /// </summary>
        public static Func<Color, Color> ContrastInkResolver;

        /// <summary>
        /// 按背景亮度选前景墨色：亮底用深墨、暗底用浅墨。
        /// 启动键绿底配深色箭头、运行键红底配白方块，都由这一条规则统一得出。
        /// </summary>
        public static Color ContrastInk(Color background)
        {
            Func<Color, Color> resolver = ContrastInkResolver;
            if (resolver != null) return resolver(background);

            double luminance = (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255d;
            return luminance > 0.62 ? Color.FromArgb(6, 16, 24) : Color.White;
        }

        private static void DrawSkip(Graphics g, int size, Color ink, bool prev)
        {
            float h = size * 0.56f;
            float w = h * 0.78f;
            float top = (size - h) / 2f;
            float barWidth = Math.Max(1.6f, size * 0.09f);
            float margin = size * 0.18f;

            if (prev)
            {
                float barLeft = margin;
                g.FillRectangle(new SolidBrush(ink), barLeft, top, barWidth, h);
                float tipLeft = barLeft + barWidth;
                g.FillPolygon(new SolidBrush(ink), new[]
                {
                    new PointF(tipLeft + w, top),
                    new PointF(tipLeft + w, top + h),
                    new PointF(tipLeft, top + h / 2f)
                });
            }
            else
            {
                float barLeft = size - margin - barWidth;
                g.FillRectangle(new SolidBrush(ink), barLeft, top, barWidth, h);
                float tipLeft = barLeft - w;
                g.FillPolygon(new SolidBrush(ink), new[]
                {
                    new PointF(tipLeft, top),
                    new PointF(tipLeft, top + h),
                    new PointF(tipLeft + w, top + h / 2f)
                });
            }
        }

        private static Image Draw(int size, Action<Graphics> paint)
        {
            if (size <= 0) size = 16;

            Bitmap bmp = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                paint(g);
            }
            return bmp;
        }
    }
}