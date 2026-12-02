using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ScottPlot;
using ScottPlot.Plottable;
using ScottPlot.WinForms;

namespace Frame_Simulation.View
{
    /// <summary>
    /// 一张工位视觉耗时折线图。
    ///
    /// 样式对齐主界面右侧曲线图（ScotPotUIUser）：Style[8] + Palette[6]、
    /// 线宽 1.5、红色十字光标。折线本身用中性色，每个数据点按判定另画标记：
    /// OK 绿、NG 红、待检黄。X 轴为帧号，Y 轴为耗时(ms)。
    /// 用 Scatter 而不是 Signal：窗口长度随样本数变化，避免固定缓冲前导 0 被画成平线。
    /// </summary>
    public sealed class SimTimingChart : UserControl
    {
        /// <summary>与 Frame_Core 的耗时窗口一致；ScatterPlot 的 Xs/Ys 只提供 getter，必须复用缓冲。</summary>
        private const int MaxPoints = 100;

        /// <summary>一条按判定分色的点集；线宽为 0，只画标记。</summary>
        private sealed class VerdictSeries
        {
            public ScatterPlot Plot;
            public readonly double[] Xs = new double[MaxPoints];
            public readonly double[] Ys = new double[MaxPoints];
            public int Count;

            public void Reset()
            {
                Count = 0;
                Plot.IsVisible = false;
                Plot.MaxRenderIndex = 0;
            }

            public void Add(double x, double y)
            {
                if (Count >= MaxPoints) return;
                Xs[Count] = x;
                Ys[Count] = y;
                Count++;
            }

            public void Commit()
            {
                if (Count == 0)
                {
                    Plot.IsVisible = false;
                    return;
                }

                Plot.MinRenderIndex = 0;
                Plot.MaxRenderIndex = Count - 1;
                Plot.IsVisible = true;
            }
        }

        private readonly FormsPlot _plotView;
        private readonly Label _stats;
        private readonly ScatterPlot _line;
        private readonly Crosshair _cross;
        private readonly VerdictSeries _okPoints;
        private readonly VerdictSeries _ngPoints;
        private readonly VerdictSeries _reviewPoints;
        private readonly double[] _xsBuffer = new double[MaxPoints];
        private readonly double[] _ysBuffer = new double[MaxPoints];
        private long _version = -1;

        public SimTimingChart(string title)
        {
            Dock = DockStyle.Fill;
            Margin = new Padding(4);
            DoubleBuffered = true;

            _plotView = new FormsPlot { Dock = DockStyle.Fill, Margin = new Padding(0) };
            _stats = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 22,
                Text = "等待数据",
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Padding = new Padding(6, 0, 4, 0),
                Font = new Font("Consolas", 9F),
            };

            // 先加 Fill 再加 Bottom：Dock 顺序与主窗体一致，统计行不会被图盖住。
            Controls.Add(_plotView);
            Controls.Add(_stats);

            Plot plt = _plotView.Plot;
            plt.Title(title);

            var styles = Style.GetStyles();
            var palettes = Palette.GetPalettes();
            if (styles.Length > 8 && palettes.Length > 6)
            {
                plt.Palette = palettes[6];
                plt.Style(styles[8]);
            }

            // 标记单位写在轴上；轴标题与刻度字号都比默认小一号，避免挤压折线区。
            plt.XLabel("帧序号");
            plt.YLabel("耗时 (ms)");
            plt.XAxis.LabelStyle(null, null, 9f, null);
            plt.YAxis.LabelStyle(null, null, 9f, null);
            plt.XAxis.TickLabelStyle(null, null, 8f, null, null);
            plt.YAxis.TickLabelStyle(null, null, 8f, null, null);

            // 中性折线；点颜色交给下面的三条分色点集，避免默认白色标记盖住判定色。
            _line = plt.AddScatter(_xsBuffer, _ysBuffer);
            _line.LineWidth = 1.5f;
            _line.LineStyle = LineStyle.Solid;
            _line.MarkerShape = MarkerShape.none;
            _line.MarkerSize = 0;
            _line.IsVisible = false;

            _okPoints = CreateSeries(plt, Color.LimeGreen);
            _ngPoints = CreateSeries(plt, Color.Red);
            _reviewPoints = CreateSeries(plt, Color.Yellow);

            _cross = plt.AddCrosshair(0, 0);
            _cross.Color = Color.Red;
            _cross.LineWidth = 1;
            _cross.IsVisible = false;

            _plotView.MouseMove += PlotView_MouseMove;
            _plotView.MouseLeave += PlotView_MouseLeave;

            SetEmpty();
        }

        private static VerdictSeries CreateSeries(Plot plt, Color color)
        {
            var series = new VerdictSeries();
            series.Plot = plt.AddScatter(series.Xs, series.Ys);
            series.Plot.LineWidth = 0;
            series.Plot.LineStyle = LineStyle.None;
            series.Plot.MarkerShape = MarkerShape.filledCircle;
            series.Plot.MarkerSize = 4;
            series.Plot.MarkerColor = color;
            series.Plot.Color = color;
            series.Plot.IsVisible = false;
            return series;
        }

        /// <summary>
        /// 数据版本未变直接返回，避免 200ms 定时器做无意义重绘。
        /// 产能按累计吞吐计算：完成片数 / 统计时长(秒)，单位产品片数/秒。
        /// 统计时长 = 首帧完成起点到最近一帧完成，不是单片耗时，也不是最近窗口平均。
        /// </summary>
        public void Apply(SimStationTimingState state)
        {
            if (state == null)
            {
                SetEmpty();
                return;
            }

            if (state.Version == _version) return;
            _version = state.Version;

            double[] values = state.ElapsedMs ?? new double[0];
            int[] frameIds = state.FrameIds ?? new int[0];
            SimTimingVerdict[] verdicts = state.Verdicts ?? new SimTimingVerdict[0];
            int count = Math.Min(values.Length, MaxPoints);
            if (count == 0)
            {
                SetEmpty();
                return;
            }

            _okPoints.Reset();
            _ngPoints.Reset();
            _reviewPoints.Reset();

            double minX = double.MaxValue;
            double maxX = double.MinValue;
            for (int i = 0; i < count; i++)
            {
                double x = i < frameIds.Length ? frameIds[i] : i + 1;
                double y = values[i];
                _xsBuffer[i] = x;
                _ysBuffer[i] = y;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;

                SimTimingVerdict verdict = i < verdicts.Length ? verdicts[i] : SimTimingVerdict.Ok;
                if (verdict == SimTimingVerdict.Ng) _ngPoints.Add(x, y);
                else if (verdict == SimTimingVerdict.Review) _reviewPoints.Add(x, y);
                else _okPoints.Add(x, y);
            }

            // ScatterPlot 的 Xs/Ys 是只读属性，数组本身可变：复用缓冲区，靠 MaxRenderIndex 截断。
            _line.MinRenderIndex = 0;
            _line.MaxRenderIndex = count - 1;
            _line.IsVisible = true;

            _okPoints.Commit();
            _ngPoints.Commit();
            _reviewPoints.Commit();

            double maxMs = state.MaxMs > 0 ? state.MaxMs : 1;
            double yMax = Math.Max(20, Math.Ceiling(maxMs * 1.2));
            double xMargin = maxX > minX ? Math.Max(2, (maxX - minX) * 0.03) : 10;
            double xMin = minX - xMargin;
            double xMax = maxX + xMargin;
            _plotView.Plot.SetAxisLimits(xMin, xMax, 0, yMax);
            SetFrameTicks(xMin, xMax);

            long lastFrameId = frameIds.Length > 0 ? frameIds[Math.Min(count, frameIds.Length) - 1] : 0;
            double capacityPerSecond = state.DurationMs > 0
                ? state.Count * 1000.0 / state.DurationMs
                : 0;
            // 产能放最前：窗口变窄时先保证新增指标可见，末尾统计交给 AutoEllipsis。
            _stats.Text = string.Format(
                "产能 {5:0.00} 片/秒 | 当前 {0:0.0} ms | 平均 {1:0.0} | 最大 {2:0.0} | 样本 {3} | 最近帧 {4}",
                state.LastMs, state.AvgMs, state.MaxMs, state.Count, lastFrameId, capacityPerSecond);

            RefreshPlot();
        }

        private void SetEmpty()
        {
            _line.IsVisible = false;
            _okPoints.Reset();
            _ngPoints.Reset();
            _reviewPoints.Reset();
            _stats.Text = "等待数据 | 产能 0.00 片/秒";
            _plotView.Plot.SetAxisLimits(0, 10, 0, 20);
            SetFrameTicks(0, 10);
            RefreshPlot();
        }

        /// <summary>帧号是整数：手动生成整数刻度，避免自动刻度出现 22.5 这类小数。</summary>
        private void SetFrameTicks(double minX, double maxX)
        {
            double span = maxX - minX;
            if (span <= 0) span = 10;

            double rawStep = span / 6.0;
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
            double normalized = rawStep / magnitude;
            double step = normalized <= 1 ? 1 : normalized <= 2 ? 2 : normalized <= 5 ? 5 : 10;
            step *= magnitude;
            if (step < 1) step = 1;

            List<double> positions = new List<double>();
            List<string> labels = new List<string>();
            double first = Math.Ceiling(minX / step) * step;
            for (double x = first; x <= maxX && positions.Count < 12; x += step)
            {
                positions.Add(x);
                labels.Add(((long)Math.Round(x)).ToString());
            }

            if (positions.Count > 0)
            {
                _plotView.Plot.XAxis.ManualTickPositions(positions.ToArray(), labels.ToArray());
            }
        }

        private void RefreshPlot()
        {
            // 坐标轴标签需要额外边距；数据量很小，不需要节流定时器。
            _plotView.Plot.Layout(left: 48, right: 8, top: 20, bottom: 34);
            _plotView.Refresh(lowQuality: true, skipIfCurrentlyRendering: true);
        }

        private void PlotView_MouseMove(object sender, MouseEventArgs e)
        {
            var (x, y) = _plotView.GetMouseCoordinates();
            _cross.X = x;
            _cross.Y = y;
            _cross.IsVisible = true;
            _plotView.Refresh(lowQuality: true, skipIfCurrentlyRendering: true);
        }

        private void PlotView_MouseLeave(object sender, EventArgs e)
        {
            _cross.IsVisible = false;
            _plotView.Refresh(lowQuality: true, skipIfCurrentlyRendering: true);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _plotView.MouseMove -= PlotView_MouseMove;
                _plotView.MouseLeave -= PlotView_MouseLeave;
                _stats.Dispose();
                _plotView.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
