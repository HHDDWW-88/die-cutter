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
    /// 线宽 1.5、红色十字光标。两条折线：端到端（入队→结算）用中性色，
    /// 处理（视觉线程取图→结算）用蓝色虚线；端到端数据点仍按判定着色：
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
        private readonly ScatterPlot _processLine;
        private readonly Crosshair _cross;
        private readonly VerdictSeries _okPoints;
        private readonly VerdictSeries _ngPoints;
        private readonly VerdictSeries _reviewPoints;
        private readonly double[] _xsBuffer = new double[MaxPoints];
        private readonly double[] _ysBuffer = new double[MaxPoints];
        private readonly double[] _processYsBuffer = new double[MaxPoints];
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
                Height = 40,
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
            _line.Label = "端到端";

            // 处理线：从视觉线程取图到结算，不含 alreadyDealGrabImage 排队。
            _processLine = plt.AddScatter(_xsBuffer, _processYsBuffer);
            _processLine.LineWidth = 1.2f;
            _processLine.LineStyle = LineStyle.Dash;
            _processLine.MarkerShape = MarkerShape.none;
            _processLine.MarkerSize = 0;
            _processLine.Color = Color.DeepSkyBlue;
            _processLine.Label = "处理";
            _processLine.IsVisible = false;
            plt.Legend(true, Alignment.UpperRight);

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
        /// 数据版本未变时只刷新统计文本：吞吐是滚动窗口，暂停/停触发的空洞滑出后
        /// 即使没有新样本，数值也应随之回落；折线没变就不重绘。
        /// </summary>
        public void Apply(SimStationTimingState state)
        {
            if (state == null)
            {
                SetEmpty();
                return;
            }

            if (state.Version == _version)
            {
                if (state.Count > 0) UpdateStats(state);
                return;
            }
            _version = state.Version;

            double[] values = state.ElapsedMs ?? new double[0];
            double[] processValues = state.ProcessElapsedMs ?? new double[0];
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
                double processY = i < processValues.Length ? processValues[i] : y;
                _xsBuffer[i] = x;
                _ysBuffer[i] = y;
                _processYsBuffer[i] = processY;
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

            _processLine.MinRenderIndex = 0;
            _processLine.MaxRenderIndex = count - 1;
            _processLine.IsVisible = true;

            _okPoints.Commit();
            _ngPoints.Commit();
            _reviewPoints.Commit();

            double maxMs = Math.Max(state.MaxMs, state.ProcessMaxMs);
            if (maxMs <= 0) maxMs = 1;
            double yMax = Math.Max(20, Math.Ceiling(maxMs * 1.2));
            double xMargin = maxX > minX ? Math.Max(2, (maxX - minX) * 0.03) : 10;
            double xMin = minX - xMargin;
            double xMax = maxX + xMargin;
            _plotView.Plot.SetAxisLimits(xMin, xMax, 0, yMax);
            SetFrameTicks(xMin, xMax);

            UpdateStats(state);

            RefreshPlot();
        }

        /// <summary>
        /// 指标行：实际吞吐是最近 10 秒的滚动窗口完成率，单站能力 = 1000/处理平均耗时。
        /// 两者口径不同——实际吞吐受上游供料节拍限制，单站能力是工位自身上限。
        /// </summary>
        private void UpdateStats(SimStationTimingState state)
        {
            double processAvgMs = state.ProcessAvgMs > 0 ? state.ProcessAvgMs : state.AvgMs;
            double processingCapacity = processAvgMs > 0 ? 1000.0 / processAvgMs : 0;
            // 指标放最前：窗口变窄时先保证关键指标可见，末尾统计交给 AutoEllipsis。
            // 单站能力三工位都展示：处理耗时从视觉取图算起、不含帧队列排队，
            // 端到端耗时含排队，不能拿来折算能力。
            string head = string.Format("实际吞吐 {0:0.00} 片/秒 | 单站能力 {1:0.0} 片/秒",
                state.ThroughputPerSecond, processingCapacity);
            head += string.Format(" | 样本 {0} | 最近帧 {1}", state.Count, LastFrameIdOf(state));
            string text = head + Environment.NewLine + string.Format(
                "端到端 当前/均/最大 {0:0}/{1:0}/{2:0} ms | 处理 {3:0}/{4:0}/{5:0} ms",
                state.LastMs, state.AvgMs, state.MaxMs,
                state.ProcessLastMs, state.ProcessAvgMs, state.ProcessMaxMs);

            // 滚动窗口让文本每拍都可能变化；文本相同不重复赋值，避免无谓重绘。
            if (_stats.Text != text) _stats.Text = text;
        }

        /// <summary>图上的最后一个帧号；样本按 MaxPoints 截断，与折线保持一致。</summary>
        private static long LastFrameIdOf(SimStationTimingState state)
        {
            int[] frameIds = state.FrameIds ?? new int[0];
            int count = Math.Min((state.ElapsedMs ?? new double[0]).Length, MaxPoints);
            return count > 0 && frameIds.Length > 0
                ? frameIds[Math.Min(count, frameIds.Length) - 1]
                : 0;
        }

        private void SetEmpty()
        {
            _line.IsVisible = false;
            _processLine.IsVisible = false;
            _okPoints.Reset();
            _ngPoints.Reset();
            _reviewPoints.Reset();
            _stats.Text = "等待数据 | 实际吞吐 0.00 片/秒";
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
