using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Plugin.DefectCoatAvgGray.Core.Visualization
{
    /// <summary>局部统计参数采样结果（工作像素坐标处的双线性插值参数）。</summary>
    public struct GrayLocalParams
    {
        public double DeadbandLow;
        public double DeadbandHigh;
        public double Sigma;
        public double EdgeGate;
        public double EnvelopePos;
        public double EnvelopeNeg;
    }

    /// <summary>
    /// 局部统计参数场：节点网格上保存局部噪声尺度、死区、边缘门限和极值噪声包络，
    /// 支持按工作图坐标双线性插值采样，节点间连续无硬接缝。
    /// </summary>
    public sealed class GrayLocalField
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int NodesX { get; set; }
        public int NodesY { get; set; }
        public double[] Sigma { get; set; }
        public double[] DeadbandLow { get; set; }
        public double[] DeadbandHigh { get; set; }
        public double[] EdgeGate { get; set; }
        public double[] EnvelopePos { get; set; }
        public double[] EnvelopeNeg { get; set; }

        public double DeadbandLowMedian { get; set; }
        public double DeadbandLowMin { get; set; }
        public double DeadbandLowMax { get; set; }
        public double DeadbandHighMedian { get; set; }
        public double DeadbandHighMin { get; set; }
        public double DeadbandHighMax { get; set; }
        public double EdgeGateMedian { get; set; }
        public double EdgeGateMin { get; set; }
        public double EdgeGateMax { get; set; }
        public double SigmaMedian { get; set; }
        public double SigmaMin { get; set; }
        public double SigmaMax { get; set; }

        /// <summary>按工作图连续坐标采样局部参数，节点中心约定与 CLAHE 分块中心一致。</summary>
        public void Sample(double col, double row, out GrayLocalParams result)
        {
            result = new GrayLocalParams();
            if (Width <= 0 || Height <= 0 || NodesX <= 0 || NodesY <= 0
                || Sigma == null || DeadbandLow == null || DeadbandHigh == null
                || EdgeGate == null || EnvelopePos == null || EnvelopeNeg == null)
                return;
            int nodesX = NodesX;
            int nodesY = NodesY;
            double fx = (col + 0.5) * nodesX / Width - 0.5;
            double fy = (row + 0.5) * nodesY / Height - 0.5;
            int tx0 = (int)Math.Floor(fx);
            double ax = fx - tx0;
            if (tx0 < 0)
            {
                tx0 = 0;
                ax = 0;
            }
            else if (tx0 > nodesX - 1)
            {
                tx0 = nodesX - 1;
                ax = 0;
            }
            int tx1 = Math.Min(nodesX - 1, tx0 + 1);
            if (tx0 == nodesX - 1) ax = 0;
            int ty0 = (int)Math.Floor(fy);
            double ay = fy - ty0;
            if (ty0 < 0)
            {
                ty0 = 0;
                ay = 0;
            }
            else if (ty0 > nodesY - 1)
            {
                ty0 = nodesY - 1;
                ay = 0;
            }
            int ty1 = Math.Min(nodesY - 1, ty0 + 1);
            if (ty0 == nodesY - 1) ay = 0;
            int i00 = ty0 * nodesX + tx0;
            int i10 = ty0 * nodesX + tx1;
            int i01 = ty1 * nodesX + tx0;
            int i11 = ty1 * nodesX + tx1;
            double w00 = (1 - ax) * (1 - ay);
            double w10 = ax * (1 - ay);
            double w01 = (1 - ax) * ay;
            double w11 = ax * ay;
            result.DeadbandLow = Interp(DeadbandLow, i00, i10, i01, i11, w00, w10, w01, w11);
            result.DeadbandHigh = Interp(DeadbandHigh, i00, i10, i01, i11, w00, w10, w01, w11);
            result.Sigma = Interp(Sigma, i00, i10, i01, i11, w00, w10, w01, w11);
            result.EdgeGate = Interp(EdgeGate, i00, i10, i01, i11, w00, w10, w01, w11);
            result.EnvelopePos = Interp(EnvelopePos, i00, i10, i01, i11, w00, w10, w01, w11);
            result.EnvelopeNeg = Interp(EnvelopeNeg, i00, i10, i01, i11, w00, w10, w01, w11);
        }

        private static double Interp(double[] values, int i00, int i10, int i01, int i11,
            double w00, double w10, double w01, double w11)
        {
            return values[i00] * w00 + values[i10] * w10 + values[i01] * w01 + values[i11] * w11;
        }
    }

    /// <summary>
    /// 原图模式特征增强结果：原始带符号特征、局部软饱和高度、增强灰度底图与局部统计参数场。
    /// </summary>
    public sealed class GrayFeatureResult
    {
        /// <summary>带符号原始超阈量（行优先，灰度当量）：正=亮缺陷/亮侧边缘，负=暗缺陷/暗侧边缘。</summary>
        public float[] Feature { get; set; }
        /// <summary>局部信噪比软饱和高度（行优先，范围 [-1,1]），直接作为曲面高度。</summary>
        public float[] HeightMap { get; set; }
        /// <summary>CLAHE 增强并与平滑灰度融合后的显示底图（行优先 byte）。</summary>
        public byte[] EnhancedGray { get; set; }
        /// <summary>局部统计参数场。</summary>
        public GrayLocalField LocalField { get; set; }
        /// <summary>特征图与增强底图的工作宽度（可能小于 ROI 原始宽度）。</summary>
        public int Width { get; set; }
        /// <summary>特征图与增强底图的工作高度（可能小于 ROI 原始高度）。</summary>
        public int Height { get; set; }
        /// <summary>工作分辨率有效像素掩膜（false=屏蔽或无效），供网格聚合标记屏蔽块。</summary>
        public bool[] OutputValid { get; set; }
        /// <summary>局部死区暗侧中位值（兼容摘要，像素计算不使用该标量）。</summary>
        public double DeadbandLow { get; set; }
        /// <summary>局部死区亮侧中位值。</summary>
        public double DeadbandHigh { get; set; }
        /// <summary>局部边缘门限中位值。</summary>
        public double EdgeGate { get; set; }
        /// <summary>局部噪声标准差中位值。</summary>
        public double NoiseSigma { get; set; }
        /// <summary>无效非有限像素数量。</summary>
        public int InvalidPixelCount { get; set; }
    }

    /// <summary>
    /// 按数组类型和长度复用工作缓冲，降低每轮特征计算反复分配大数组带来的 GC 压力。
    /// Rent 返回的数组内容未清零，调用方需按需覆盖或 Clear；计算结束后用 Return 归还。
    /// </summary>
    internal static class WorkPool<T>
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<int, Stack<T[]>> Buckets = new Dictionary<int, Stack<T[]>>();
        private static long cachedBytes;
        private const long MaxCachedBytes = 16L * 1024 * 1024;

        public static T[] Rent(int length)
        {
            if (length <= 0) return new T[0];
            lock (Sync)
            {
                Stack<T[]> stack;
                if (Buckets.TryGetValue(length, out stack) && stack.Count > 0)
                {
                    T[] buffer = stack.Pop();
                    cachedBytes -= ByteSize(buffer);
                    return buffer;
                }
            }
            return new T[length];
        }

        public static void Return(T[] buffer)
        {
            if (buffer == null || buffer.Length == 0) return;
            long bytes = ByteSize(buffer);
            if (bytes > MaxCachedBytes) return;
            lock (Sync)
            {
                if (cachedBytes + bytes > MaxCachedBytes) return;
                Stack<T[]> stack;
                if (!Buckets.TryGetValue(buffer.Length, out stack))
                {
                    stack = new Stack<T[]>();
                    Buckets[buffer.Length] = stack;
                }
                stack.Push(buffer);
                cachedBytes += bytes;
            }
        }

        private static long ByteSize(T[] buffer)
        {
            int elementSize = 1;
            Type t = typeof(T);
            if (t == typeof(float) || t == typeof(int) || t == typeof(uint)) elementSize = 4;
            else if (t == typeof(double)) elementSize = 8;
            return (long)buffer.Length * elementSize;
        }
    }

    /// <summary>
    /// 并行执行策略：首次并行前读取设备逻辑核数，预留至少 1 个逻辑核给 UI/相机/通信线程，
    /// 并行度封顶 8 且随工作量缩放；单核或小任务自动退回串行。
    /// </summary>
    internal static class ParallelWork
    {
        /// <summary>并行度上限，避免多核设备上过度调度。</summary>
        public const int MaxDegreeCap = 8;
        /// <summary>设备允许的最大并行度（逻辑核数 - 1，上限 8，最少 1）。</summary>
        public static readonly int MaxDegree = DetectMaxDegree();

        private static int DetectMaxDegree()
        {
            int logical = Environment.ProcessorCount;
            if (logical <= 1) return 1;
            return Math.Max(1, Math.Min(MaxDegreeCap, logical - 1));
        }

        /// <summary>按工作项数与每线程最小工作量计算并行度，返回 1 表示串行。</summary>
        public static int ResolveDegree(int workItems, int minItemsPerThread)
        {
            if (MaxDegree <= 1 || workItems <= 1) return 1;
            int perThread = minItemsPerThread < 1 ? 1 : minItemsPerThread;
            int byWork = workItems / perThread;
            if (byWork < 1) byWork = 1;
            return Math.Min(MaxDegree, Math.Min(workItems, byWork));
        }

        /// <summary>执行 0..count-1 循环体：并行度足够时并行，否则串行，避免小任务付调度开销。</summary>
        public static void Run(int count, int minItemsPerThread, CancellationToken token, Action<int> body)
        {
            RunByWork(count, count, minItemsPerThread, token, body);
        }

        /// <summary>迭代次数与并行度工作量分离（如按行遍历网格但按总格数决定并行度）。</summary>
        public static void RunByWork(int count, int workItems, int minItemsPerThread, CancellationToken token, Action<int> body)
        {
            int degree = ResolveDegree(workItems, minItemsPerThread);
            if (degree <= 1)
            {
                for (int i = 0; i < count; i++) body(i);
                return;
            }
            Parallel.For(0, count, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = degree }, body);
        }
    }

    /// <summary>
    /// 原图模式局部统计特征增强管线：
    /// 1. 缺陷保真降采样：块均值 + 块内正负最大偏差 + 单位尺度；
    /// 2. 稳健照明锚点 + 归一化局部背景，前景/缺陷不参与背景和阈值统计；
    /// 3. 节点网格局部噪声/死区/边缘门限/极值包络，双线性插值成参数场；
    /// 4. 均值/正负极值/边缘多通道按局部信噪比软饱和成高度，大缺陷饱和不再稀释小缺陷；
    /// 5. CLAHE 分块裁剪双线性插值仅生成显示底图。
    /// </summary>
    public static class GrayFeatureEnhancer
    {
        /// <summary>边缘幅值折算为等效灰度偏差的比例。</summary>
        public const double EdgeAmplitudeScale = 0.25;
        /// <summary>CLAHE 裁剪限幅倍数（相对分块均值）。</summary>
        public const double ClaheClipFactor = 3.0;
        /// <summary>最终显示灰度中 CLAHE 结果的融合比例。</summary>
        public const double ClaheBlend = 0.65;
        /// <summary>CLAHE 残差辅助通道权重（保留常量兼容，局部管线不再使用）。</summary>
        public const double ClaheChannelWeight = 0.5;
        /// <summary>无谷值时按稳健标准差的多少倍取死区。</summary>
        public const double NoiseDeadbandFactor = 3.0;
        /// <summary>最小背景死区（灰度级，乘 UnitScale）。</summary>
        public const double MinDeadband = 1.0;
        /// <summary>最小边缘门限（幅值，乘 UnitScale）。</summary>
        public const double MinEdgeGate = 1.0;
        /// <summary>工作图最大边长。</summary>
        public const int DefaultWorkingMaxSize = 384;
        /// <summary>噪声尺度下限（乘 UnitScale）。</summary>
        public const double SigmaFloor = 0.25;
        /// <summary>死区/门限相对局部噪声的上限系数。</summary>
        public const double LocalUpperSigmaFactor = 6.0;
        /// <summary>信噪比软饱和尺度系数：excess / (factor * sigma)。</summary>
        public const double SoftSaturationSigmaFactor = 6.0;
        /// <summary>节点每轴最大数量。</summary>
        public const int MaxNodesPerAxis = 16;
        /// <summary>节点最小背景样本数（大图）。</summary>
        public const int MinNodeBackgroundSamples = 64;
        /// <summary>小图退化后的最小背景样本数。</summary>
        public const int SmallImageNodeSamples = 16;
        /// <summary>局部背景源像素半径。</summary>
        public const double BackgroundSourceRadius = 24.0;
        /// <summary>极值噪声包络分位。</summary>
        public const double EnvelopeQuantile = 0.975;

        private const int TileCount = 8;
        private const int MaxNodeSubSamples = 256;
        private const int LocalHistogramBins = 257;
        private const int LocalHistogramCenter = 128;

        private static readonly int[,] Gaussian3x3 =
        {
            { 1, 2, 1 },
            { 2, 4, 2 },
            { 1, 2, 1 }
        };

        /// <summary>
        /// 分析 ROI 原始灰度，生成局部特征、局部高度与增强底图。localMasks 为 ROI 局部坐标屏蔽矩形。
        /// </summary>
        public static GrayFeatureResult Analyze(GrayRoiSource source, IList<RoiRect> localMasks,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source == null || source.Width <= 0 || source.Height <= 0) return null;
            int width = source.Width;
            int height = source.Height;
            int pixelCount = width * height;
            bool hasBytes = source.GrayBytes != null && source.GrayBytes.Length >= pixelCount;
            bool hasFloats = source.Gray != null && source.Gray.Length >= pixelCount;
            if (!hasBytes && !hasFloats) return null;
            byte[] sourceBytes = hasBytes ? source.GrayBytes : null;
            float[] sourceFloats = hasBytes ? null : source.Gray;

            int workWidth = width;
            int workHeight = height;
            int maxSide = Math.Max(width, height);
            if (maxSide > DefaultWorkingMaxSize)
            {
                double factor = DefaultWorkingMaxSize / (double)maxSide;
                workWidth = Math.Max(2, (int)Math.Round(width * factor, MidpointRounding.AwayFromZero));
                workHeight = Math.Max(2, (int)Math.Round(height * factor, MidpointRounding.AwayFromZero));
                if (workWidth > width) workWidth = width;
                if (workHeight > height) workHeight = height;
            }

            bool[] sourceInvalid = null;
            int invalidCount = 0;
            if (sourceFloats != null)
            {
                sourceInvalid = WorkPool<bool>.Rent(pixelCount);
                Array.Clear(sourceInvalid, 0, pixelCount);
                bool hasSourceMasks = localMasks != null && localMasks.Count > 0;
                for (int r = 0; r < height; r++)
                {
                    int rowOffset = r * width;
                    for (int c = 0; c < width; c++)
                    {
                        int idx = rowOffset + c;
                        double v = sourceFloats[idx];
                        if (double.IsNaN(v) || double.IsInfinity(v))
                        {
                            sourceInvalid[idx] = true;
                            // 屏蔽区内的无效像素已由屏蔽计数覆盖，避免与屏蔽像素重复计数
                            if (!hasSourceMasks || !IsMasked(localMasks, r, c)) invalidCount++;
                        }
                    }
                }
            }
            if (invalidCount >= pixelCount)
            {
                if (sourceInvalid != null) WorkPool<bool>.Return(sourceInvalid);
                return CreateEmptyResult(workWidth, workHeight, invalidCount);
            }

            int workCount = workWidth * workHeight;
            float[] mean = WorkPool<float>.Rent(workCount);
            float[] posDev = WorkPool<float>.Rent(workCount);
            float[] negDev = WorkPool<float>.Rent(workCount);
            bool[] valid = WorkPool<bool>.Rent(workCount);
            IList<RoiRect> workMasks = localMasks;
            try
            {
                if (workWidth != width || workHeight != height)
                {
                    DownsampleExtrema(sourceBytes, sourceFloats, sourceInvalid, localMasks,
                        width, height, workWidth, workHeight,
                        mean, posDev, negDev, valid, cancellationToken);
                    workMasks = ScaleMasks(localMasks, width, height, workWidth, workHeight);
                }
                else
                {
                    Array.Clear(posDev, 0, workCount);
                    Array.Clear(negDev, 0, workCount);
                    for (int i = 0; i < workCount; i++)
                    {
                        if (sourceBytes != null)
                        {
                            mean[i] = sourceBytes[i];
                            valid[i] = true;
                        }
                        else if (sourceInvalid != null && sourceInvalid[i])
                        {
                            mean[i] = 0f;
                            valid[i] = false;
                        }
                        else
                        {
                            mean[i] = sourceFloats[i];
                            valid[i] = true;
                        }
                    }
                }
                if (sourceInvalid != null)
                {
                    WorkPool<bool>.Return(sourceInvalid);
                    sourceInvalid = null;
                }
                bool isByte = sourceBytes != null;
                double unitScale = 1.0;
                double displayLow = 0.0;
                double displayHigh = 255.0;
                if (!isByte)
                    ComputeUnitScaleAndDisplayRange(mean, valid, workMasks, workWidth, out unitScale, out displayLow, out displayHigh);
                return AnalyzeLocal(mean, posDev, negDev, valid, workMasks,
                    workWidth, workHeight, width, height, isByte, unitScale, displayLow, displayHigh,
                    invalidCount, cancellationToken);
            }
            finally
            {
                if (sourceInvalid != null) WorkPool<bool>.Return(sourceInvalid);
                WorkPool<float>.Return(mean);
                WorkPool<float>.Return(posDev);
                WorkPool<float>.Return(negDev);
                WorkPool<bool>.Return(valid);
            }
        }

        private static GrayFeatureResult CreateEmptyResult(int width, int height, int invalidCount)
        {
            int count = Math.Max(0, width * height);
            GrayLocalField field = new GrayLocalField
            {
                Width = width,
                Height = height,
                NodesX = 0,
                NodesY = 0,
                Sigma = new double[0],
                DeadbandLow = new double[0],
                DeadbandHigh = new double[0],
                EdgeGate = new double[0],
                EnvelopePos = new double[0],
                EnvelopeNeg = new double[0]
            };
            return new GrayFeatureResult
            {
                Feature = new float[count],
                HeightMap = new float[count],
                EnhancedGray = new byte[count],
                OutputValid = new bool[count],
                LocalField = field,
                Width = width,
                Height = height,
                DeadbandLow = MinDeadband,
                DeadbandHigh = MinDeadband,
                EdgeGate = MinEdgeGate,
                NoiseSigma = 0,
                InvalidPixelCount = invalidCount
            };
        }

        /// <summary>
        /// 缺陷保真降采样：块内有效像素的输出均值与相对均值的最大正/负偏差，源图只读一遍；按工作行并行。
        /// </summary>
        private static void DownsampleExtrema(byte[] srcBytes, float[] srcFloats, bool[] srcInvalid,
            IList<RoiRect> localMasks, int srcWidth, int srcHeight, int workWidth, int workHeight,
            float[] mean, float[] posDev, float[] negDev, bool[] valid,
            CancellationToken cancellationToken)
        {
            bool hasMasks = localMasks != null && localMasks.Count > 0;
            ParallelWork.Run(workHeight, 8, cancellationToken, wy =>
            {
                int rStart = wy * srcHeight / workHeight;
                int rEnd = (wy + 1) * srcHeight / workHeight;
                if (rEnd <= rStart) rEnd = Math.Min(srcHeight, rStart + 1);
                for (int wx = 0; wx < workWidth; wx++)
                {
                    int cStart = wx * srcWidth / workWidth;
                    int cEnd = (wx + 1) * srcWidth / workWidth;
                    if (cEnd <= cStart) cEnd = Math.Min(srcWidth, cStart + 1);
                    double sum = 0;
                    double min = double.MaxValue;
                    double max = double.MinValue;
                    int count = 0;
                    bool anyInvalid = false;
                    for (int r = rStart; r < rEnd; r++)
                    {
                        int rowOffset = r * srcWidth;
                        for (int c = cStart; c < cEnd; c++)
                        {
                            if (hasMasks && IsMasked(localMasks, r, c)) continue;
                            int idx = rowOffset + c;
                            double v;
                            if (srcBytes != null)
                            {
                                v = srcBytes[idx];
                            }
                            else
                            {
                                if (srcInvalid != null && srcInvalid[idx])
                                {
                                    anyInvalid = true;
                                    continue;
                                }
                                v = srcFloats[idx];
                                if (double.IsNaN(v) || double.IsInfinity(v))
                                {
                                    anyInvalid = true;
                                    continue;
                                }
                            }
                            sum += v;
                            if (v < min) min = v;
                            if (v > max) max = v;
                            count++;
                        }
                    }
                    int outIdx = wy * workWidth + wx;
                    if (count <= 0 || anyInvalid)
                    {
                        mean[outIdx] = count > 0 ? (float)(sum / count) : 0f;
                        posDev[outIdx] = 0f;
                        negDev[outIdx] = 0f;
                        valid[outIdx] = false;
                        continue;
                    }
                    double m = sum / count;
                    mean[outIdx] = (float)m;
                    posDev[outIdx] = (float)Math.Max(0, max - m);
                    negDev[outIdx] = (float)Math.Max(0, m - min);
                    valid[outIdx] = true;
                }
            });
        }

        /// <summary>把 ROI 原分辨率屏蔽矩形按降采样块边界映射到工作分辨率（块与屏蔽区有交集即标记）。</summary>
        private static IList<RoiRect> ScaleMasks(IList<RoiRect> masks, int srcWidth, int srcHeight,
            int workWidth, int workHeight)
        {
            List<RoiRect> scaled = new List<RoiRect>();
            if (masks == null || masks.Count == 0) return scaled;
            for (int i = 0; i < masks.Count; i++)
            {
                RoiRect rect = masks[i];
                // 与 IsMasked 保持闭区间语义：整数坐标直接取整，单行/单列屏蔽也保留
                int r1 = Clamp((int)Math.Round(Math.Min(rect.Row1, rect.Row2), MidpointRounding.AwayFromZero), 0, srcHeight - 1);
                int r2 = Clamp((int)Math.Round(Math.Max(rect.Row1, rect.Row2), MidpointRounding.AwayFromZero), 0, srcHeight - 1);
                int c1 = Clamp((int)Math.Round(Math.Min(rect.Col1, rect.Col2), MidpointRounding.AwayFromZero), 0, srcWidth - 1);
                int c2 = Clamp((int)Math.Round(Math.Max(rect.Col1, rect.Col2), MidpointRounding.AwayFromZero), 0, srcWidth - 1);
                if (r1 > r2 || c1 > c2) continue;
                int wr1 = -1, wr2 = -1, wc1 = -1, wc2 = -1;
                for (int wy = 0; wy < workHeight; wy++)
                {
                    int s0 = wy * srcHeight / workHeight;
                    int s1 = (wy + 1) * srcHeight / workHeight;
                    if (s1 <= s0) s1 = Math.Min(srcHeight, s0 + 1);
                    if (s1 > s0 && s0 <= r2 && s1 - 1 >= r1)
                    {
                        if (wr1 < 0) wr1 = wy;
                        wr2 = wy;
                    }
                }
                for (int wx = 0; wx < workWidth; wx++)
                {
                    int s0 = wx * srcWidth / workWidth;
                    int s1 = (wx + 1) * srcWidth / workWidth;
                    if (s1 <= s0) s1 = Math.Min(srcWidth, s0 + 1);
                    if (s1 > s0 && s0 <= c2 && s1 - 1 >= c1)
                    {
                        if (wc1 < 0) wc1 = wx;
                        wc2 = wx;
                    }
                }
                if (wr1 < 0 || wc1 < 0) continue;
                scaled.Add(new RoiRect(wr1, wc1, wr2, wc2));
            }
            return scaled;
        }

        /// <summary>非 byte 输入按未屏蔽有效像素的稳健动态范围计算特征单位尺度与显示映射范围。</summary>
        private static void ComputeUnitScaleAndDisplayRange(float[] mean, bool[] valid, IList<RoiRect> masks,
            int width, out double unitScale, out double displayLow, out double displayHigh)
        {
            // 先统计未屏蔽有效像素；按有效像素序号等距抽样，窄有效带（仅剩少数行列）也必被覆盖
            int totalValid = 0;
            for (int r = 0; r < mean.Length / width; r++)
            {
                for (int c = 0; c < width; c++)
                {
                    int idx = r * width + c;
                    if (valid == null || !valid[idx]) continue;
                    if (masks != null && masks.Count > 0 && IsMasked(masks, r, c)) continue;
                    totalValid++;
                }
            }
            if (totalValid <= 0)
            {
                unitScale = 1.0;
                displayLow = 0;
                displayHigh = 1;
                return;
            }
            int stride = Math.Max(1, (totalValid + 16383) / 16384);
            int sampleCount = 0;
            float[] samples = new float[Math.Min(totalValid, 16384) + 1];
            int seen = 0;
            for (int r = 0; r < mean.Length / width; r++)
            {
                for (int c = 0; c < width; c++)
                {
                    int idx = r * width + c;
                    if (valid == null || !valid[idx]) continue;
                    if (masks != null && masks.Count > 0 && IsMasked(masks, r, c)) continue;
                    if (seen % stride == 0 && sampleCount < samples.Length)
                        samples[sampleCount++] = mean[idx];
                    seen++;
                }
            }
            if (sampleCount <= 0)
            {
                unitScale = 1.0;
                displayLow = 0;
                displayHigh = 1;
                return;
            }
            Array.Sort(samples, 0, sampleCount);
            int lowIdx = (int)Math.Floor((sampleCount - 1) * 0.005);
            int highIdx = (int)Math.Ceiling((sampleCount - 1) * 0.995);
            if (lowIdx < 0) lowIdx = 0;
            if (highIdx >= sampleCount) highIdx = sampleCount - 1;
            displayLow = samples[lowIdx];
            displayHigh = samples[highIdx];
            double range = displayHigh - displayLow;
            double magnitude = Math.Max(Math.Abs(displayLow), Math.Abs(displayHigh));
            double relativeFloor = Math.Max(magnitude, 1e-12) * 1e-6;
            if (range <= relativeFloor)
            {
                range = relativeFloor;
                displayHigh = displayLow + range;
            }
            unitScale = Math.Max(range / 255.0, Math.Max(magnitude, 1e-12) * 1e-12);
        }

        private static GrayFeatureResult AnalyzeLocal(float[] mean, float[] posDev, float[] negDev,
            bool[] valid, IList<RoiRect> masks, int width, int height, int sourceWidth, int sourceHeight,
            bool isByte, double unitScale, double displayLow, double displayHigh,
            int invalidCount, CancellationToken cancellationToken)
        {
            int pixelCount = width * height;
            double minDeadband = MinDeadband * unitScale;
            double minEdgeGate = MinEdgeGate * unitScale;
            double sigmaFloor = SigmaFloor * unitScale;

            bool[] outputValid = new bool[pixelCount];
            bool hasMasks = masks != null && masks.Count > 0;
            int validCount = 0;
            for (int r = 0; r < height; r++)
            {
                int rowOffset = r * width;
                for (int c = 0; c < width; c++)
                {
                    int idx = rowOffset + c;
                    bool ok = valid[idx] && !(hasMasks && IsMasked(masks, r, c));
                    outputValid[idx] = ok;
                    if (ok) validCount++;
                }
            }
            if (validCount <= 0)
            {
                return CreateEmptyResult(width, height, invalidCount);
            }

            float[] anchor = WorkPool<float>.Rent(pixelCount);
            float[] filtered = WorkPool<float>.Rent(pixelCount);
            float[] temp = WorkPool<float>.Rent(pixelCount);
            float[] box3 = WorkPool<float>.Rent(pixelCount);
            float[] sampleA = WorkPool<float>.Rent(pixelCount);
            float[] sampleB = WorkPool<float>.Rent(pixelCount);
            float[] sampleC = WorkPool<float>.Rent(pixelCount);
            float[] sampleD = WorkPool<float>.Rent(pixelCount);
            bool[] background = WorkPool<bool>.Rent(pixelCount);
            bool[] refined = WorkPool<bool>.Rent(pixelCount);
            float[] backgroundField = WorkPool<float>.Rent(pixelCount);
            int integralSize = (width + 1) * (height + 1);
            double[] integralWeight = WorkPool<double>.Rent(integralSize);
            double[] integralSum = WorkPool<double>.Rent(integralSize);
            float[] sobelMag = WorkPool<float>.Rent(pixelCount);
            try
            {
            // 稳健照明锚点（只用有效未屏蔽像素）
            FitIlluminationAnchor(mean, outputValid, width, height, unitScale, anchor, cancellationToken);

            // 滤波/梯度/显示用图：屏蔽与无效像素以照明锚点填充，避免掩膜/无效边界制造假边缘和污染邻域
            for (int i = 0; i < pixelCount; i++)
                filtered[i] = outputValid[i] ? mean[i] : anchor[i];

            BoxBlurHorizontal(filtered, temp, width, height, 3, cancellationToken);
            BoxBlurVertical(temp, box3, width, height, 3, cancellationToken);

            // 全局稳健噪声初值（高通残差）与背景初始权重（相对照明锚点残差）共用同一批有效像素样本；
            // 两路中位数与 MAD 选择相互独立，分别并行执行以缩短串行选择等待。
            int sampleCount = 0;
            for (int i = 0; i < pixelCount; i++)
            {
                if (!outputValid[i]) continue;
                sampleA[sampleCount] = filtered[i] - box3[i];
                sampleC[sampleCount] = mean[i] - anchor[i];
                sampleCount++;
            }
            double sigma0 = sigmaFloor;
            double anchorScale = sigmaFloor;
            if (sampleCount > 0)
            {
                int k = (sampleCount - 1) / 2;
                float[] medianPair = new float[2];
                ParallelWork.Run(2, 1, cancellationToken, idx =>
                {
                    medianPair[idx] = SelectKth(idx == 0 ? sampleA : sampleC, sampleCount, k);
                });
                float medianH = medianPair[0];
                float anchorMedian = medianPair[1];
                for (int i = 0; i < sampleCount; i++)
                {
                    sampleB[i] = Math.Abs(sampleA[i] - medianH);
                    sampleD[i] = Math.Abs(sampleC[i] - anchorMedian);
                }
                float[] madPair = new float[2];
                ParallelWork.Run(2, 1, cancellationToken, idx =>
                {
                    madPair[idx] = SelectKth(idx == 0 ? sampleB : sampleD, sampleCount, k);
                });
                sigma0 = Math.Max(1.4826 * madPair[0], sigmaFloor);
                anchorScale = Math.Max(1.4826 * madPair[1], sigma0);
            }
            double bgThreshold = Math.Max(NoiseDeadbandFactor * anchorScale, minDeadband);
            int bgCount = 0;
            for (int i = 0; i < pixelCount; i++)
            {
                bool isBackground = outputValid[i] && Math.Abs(mean[i] - anchor[i]) <= bgThreshold;
                background[i] = isBackground;
                if (isBackground) bgCount++;
            }
            if (bgCount < Math.Max(1, validCount / 4))
            {
                // 照明拟合异常或前景过多时退回到全部有效像素作为背景候选
                for (int i = 0; i < pixelCount; i++)
                {
                    background[i] = outputValid[i];
                }
            }

            // 归一化局部背景；源像素半径换算到工作坐标，纯扩大 ROI 不改变物理支撑范围
            int radiusX = Math.Max(2, (int)Math.Round(BackgroundSourceRadius * width / Math.Max(1, sourceWidth)));
            int radiusY = Math.Max(2, (int)Math.Round(BackgroundSourceRadius * height / Math.Max(1, sourceHeight)));
            for (int iter = 0; iter < 2; iter++)
            {
                WeightedBoxBlur(filtered, background, outputValid, width, height, radiusX, radiusY,
                    anchor, backgroundField, integralWeight, integralSum, cancellationToken);
                int refinedCount = 0;
                for (int i = 0; i < pixelCount; i++)
                {
                    bool keep = outputValid[i] && Math.Abs(mean[i] - backgroundField[i]) <= bgThreshold;
                    refined[i] = keep;
                    if (keep) refinedCount++;
                }
                if (refinedCount >= Math.Max(4, validCount / 8))
                {
                    bool[] swap = background;
                    background = refined;
                    refined = swap;
                }
            }
            WeightedBoxBlur(filtered, background, outputValid, width, height, radiusX, radiusY,
                anchor, backgroundField, integralWeight, integralSum, cancellationToken);

            // 预计算 Sobel 幅值（节点门限和像素融合共用；基于锚点填充图避免屏蔽/无效边界假边缘）
            ComputeSobelMagnitude(filtered, sobelMag, width, height, cancellationToken);

            GrayLocalField localField = BuildLocalField(mean, posDev, negDev, backgroundField,
                outputValid, background, sobelMag, width, height, unitScale, sigmaFloor,
                minDeadband, minEdgeGate, sampleA, sampleB, cancellationToken);

            // CLAHE 仅生成显示底图（屏蔽/无效区使用锚点填充值，邻域平滑不产生掩膜边）
            float[] display = temp; // 复用 temp 数组
            if (isByte)
            {
                for (int i = 0; i < pixelCount; i++)
                {
                    double v = filtered[i];
                    if (v < 0) v = 0; else if (v > 255) v = 255;
                    display[i] = (float)v;
                }
            }
            else
            {
                double span = Math.Max(1e-12, displayHigh - displayLow);
                for (int i = 0; i < pixelCount; i++)
                {
                    double v = (filtered[i] - displayLow) / span * 255.0;
                    if (v < 0) v = 0; else if (v > 255) v = 255;
                    display[i] = (float)v;
                }
            }
            float[] displaySmooth = box3; // 复用 box3 数组
            SmoothGaussian3x3(null, display, null, displaySmooth, width, height, cancellationToken);
            byte[] enhancedGray = new byte[pixelCount];
            BuildClahe(displaySmooth, width, height, masks, null, enhancedGray, enhancedGray, cancellationToken);

            float[] feature = new float[pixelCount];
            float[] heightMap = new float[pixelCount];
            double softScale = SoftSaturationSigmaFactor;
            ParallelWork.Run(height, 8, cancellationToken, r =>
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                int rowOffset = r * width;
                int r0 = r > 0 ? r - 1 : 0;
                int r2 = r < height - 1 ? r + 1 : height - 1;
                for (int c = 0; c < width; c++)
                {
                    int idx = rowOffset + c;
                    if (!outputValid[idx]) continue;
                    localField.Sample(c, r, out GrayLocalParams p);
                    double bestAbsZ = 0;
                    double bestZ = 0;
                    double bestRaw = 0;

                    double e0 = mean[idx] - backgroundField[idx];
                    double excess0 = 0;
                    if (e0 > p.DeadbandHigh) excess0 = e0 - p.DeadbandHigh;
                    else if (e0 < -p.DeadbandLow) excess0 = e0 + p.DeadbandLow;
                    ConsiderChannel(excess0, p.Sigma, sigmaFloor, softScale, ref bestAbsZ, ref bestZ, ref bestRaw);

                    double ePlus = mean[idx] + posDev[idx] - backgroundField[idx]
                        - p.DeadbandHigh - p.EnvelopePos;
                    if (ePlus > 0)
                        ConsiderChannel(ePlus, Math.Max(p.Sigma, p.EnvelopePos / 3.0), sigmaFloor, softScale,
                            ref bestAbsZ, ref bestZ, ref bestRaw);

                    double darkMag = -(mean[idx] - negDev[idx] - backgroundField[idx])
                        - p.DeadbandLow - p.EnvelopeNeg;
                    if (darkMag > 0)
                        ConsiderChannel(-darkMag, Math.Max(p.Sigma, p.EnvelopeNeg / 3.0), sigmaFloor, softScale,
                            ref bestAbsZ, ref bestZ, ref bestRaw);

                    double mag = sobelMag[idx];
                    if (mag > p.EdgeGate)
                    {
                        double equivalent = (mag - p.EdgeGate) * EdgeAmplitudeScale;
                        int c0 = c > 0 ? c - 1 : 0;
                        int c2 = c < width - 1 ? c + 1 : width - 1;
                        double localSum = filtered[r0 * width + c0] + filtered[r0 * width + c] + filtered[r0 * width + c2]
                            + filtered[r * width + c0] + filtered[idx] + filtered[r * width + c2]
                            + filtered[r2 * width + c0] + filtered[r2 * width + c] + filtered[r2 * width + c2];
                        double contrast = filtered[idx] - localSum / 9.0;
                        double signedEdge = contrast >= 0 ? equivalent : -equivalent;
                        ConsiderChannel(signedEdge, p.Sigma, sigmaFloor, softScale,
                            ref bestAbsZ, ref bestZ, ref bestRaw);
                    }
                    heightMap[idx] = (float)bestZ;
                    feature[idx] = (float)bestRaw;
                }
            });

            return new GrayFeatureResult
            {
                Feature = feature,
                HeightMap = heightMap,
                EnhancedGray = enhancedGray,
                OutputValid = outputValid,
                LocalField = localField,
                Width = width,
                Height = height,
                DeadbandLow = localField.DeadbandLowMedian,
                DeadbandHigh = localField.DeadbandHighMedian,
                EdgeGate = localField.EdgeGateMedian,
                NoiseSigma = localField.SigmaMedian,
                InvalidPixelCount = invalidCount
            };
            }
            finally
            {
                WorkPool<float>.Return(anchor);
                WorkPool<float>.Return(filtered);
                WorkPool<float>.Return(temp);
                WorkPool<float>.Return(box3);
                WorkPool<float>.Return(sampleA);
                WorkPool<float>.Return(sampleB);
                WorkPool<float>.Return(sampleC);
                WorkPool<float>.Return(sampleD);
                WorkPool<bool>.Return(background);
                WorkPool<bool>.Return(refined);
                WorkPool<float>.Return(backgroundField);
                WorkPool<double>.Return(integralWeight);
                WorkPool<double>.Return(integralSum);
                WorkPool<float>.Return(sobelMag);
            }
        }

        private static void ConsiderChannel(double signedExcess, double sigma, double sigmaFloor, double softScale,
            ref double bestAbsZ, ref double bestZ, ref double bestRaw)
        {
            double absExcess = Math.Abs(signedExcess);
            if (absExcess <= 0) return;
            double scale = Math.Max(sigma, sigmaFloor);
            double n = absExcess / (softScale * scale);
            double z = n / Math.Sqrt(1 + n * n);
            if (signedExcess < 0) z = -z;
            double absZ = Math.Abs(z);
            if (absZ > bestAbsZ)
            {
                bestAbsZ = absZ;
                bestZ = z;
                bestRaw = signedExcess;
            }
        }

        /// <summary>稳健二次曲面照明锚点：Tukey 重加权最小二乘，退化时退回常数中位平面。</summary>
        private static void FitIlluminationAnchor(float[] mean, bool[] valid, int width, int height,
            double unitScale, float[] anchor, CancellationToken cancellationToken)
        {
            int total = width * height;
            int validCount = 0;
            for (int i = 0; i < total; i++)
                if (valid[i]) validCount++;
            if (validCount <= 0)
            {
                for (int i = 0; i < total; i++) anchor[i] = 0f;
                return;
            }
            int stride = Math.Max(1, (validCount + 4095) / 4096);
            int maxSamples = Math.Min(validCount, (validCount + stride - 1) / stride) + 1;
            double[] su = WorkPool<double>.Rent(maxSamples);
            double[] sv = WorkPool<double>.Rent(maxSamples);
            double[] sg = WorkPool<double>.Rent(maxSamples);
            double[] weights = WorkPool<double>.Rent(maxSamples);
            double[] absResiduals = WorkPool<double>.Rent(maxSamples);
            try
            {
                int sampleCount = 0;
                int validIndex = 0;
                for (int i = 0; i < total && sampleCount < maxSamples; i++)
                {
                    if (!valid[i]) continue;
                    if (validIndex % stride == 0)
                    {
                        int r = i / width;
                        int c = i - r * width;
                        su[sampleCount] = width > 1 ? (c + 0.5) * 2.0 / width - 1.0 : 0;
                        sv[sampleCount] = height > 1 ? (r + 0.5) * 2.0 / height - 1.0 : 0;
                        sg[sampleCount] = mean[i];
                        sampleCount++;
                    }
                    validIndex++;
                }
                if (sampleCount <= 0)
                {
                    // 极端情况下退回有效像素中位值常数平面
                    double sum = 0;
                    int cnt = 0;
                    for (int i = 0; i < total; i++)
                        if (valid[i]) { sum += mean[i]; cnt++; }
                    float median = cnt > 0 ? (float)(sum / cnt) : 0f;
                    for (int i = 0; i < total; i++) anchor[i] = median;
                    return;
                }
                double[] coeff = new double[6];
                for (int i = 0; i < sampleCount; i++) weights[i] = 1.0;
                bool solved = false;
                double scaleFloor = Math.Max(0.25 * unitScale, double.Epsilon);
                for (int iter = 0; iter < 3; iter++)
                {
                    if (!SolveQuadraticSurface(su, sv, sg, weights, sampleCount, coeff))
                    {
                        solved = false;
                        break;
                    }
                    solved = true;
                    for (int i = 0; i < sampleCount; i++)
                    {
                        double pred = EvaluateQuadratic(coeff, su[i], sv[i]);
                        absResiduals[i] = Math.Abs(sg[i] - pred);
                    }
                    Array.Sort(absResiduals, 0, sampleCount);
                    double medianAbs = absResiduals[(sampleCount - 1) / 2];
                    double tukeyScale = Math.Max(1.4826 * medianAbs, scaleFloor);
                    double cutoff = 4.685 * tukeyScale;
                    int positiveWeights = 0;
                    for (int i = 0; i < sampleCount; i++)
                    {
                        double pred = EvaluateQuadratic(coeff, su[i], sv[i]);
                        double r = Math.Abs(sg[i] - pred);
                        if (r >= cutoff)
                        {
                            weights[i] = 0;
                        }
                        else
                        {
                            double t = r / cutoff;
                            double w = (1 - t * t) * (1 - t * t);
                            weights[i] = w;
                            if (w > 1e-12) positiveWeights++;
                        }
                    }
                    if (positiveWeights < 6) break;
                }
                if (!solved)
                {
                    Array.Copy(sg, absResiduals, sampleCount);
                    Array.Sort(absResiduals, 0, sampleCount);
                    double median = absResiduals[(sampleCount - 1) / 2];
                    coeff[0] = median;
                    for (int i = 1; i < 6; i++) coeff[i] = 0;
                }
                ParallelWork.Run(height, 8, cancellationToken, r =>
                {
                    if ((r & 31) == 0) cancellationToken.ThrowIfCancellationRequested();
                    double v = height > 1 ? (r + 0.5) * 2.0 / height - 1.0 : 0;
                    int rowOffset = r * width;
                    for (int c = 0; c < width; c++)
                    {
                        double u = width > 1 ? (c + 0.5) * 2.0 / width - 1.0 : 0;
                        anchor[rowOffset + c] = (float)EvaluateQuadratic(coeff, u, v);
                    }
                });
            }
            finally
            {
                WorkPool<double>.Return(su);
                WorkPool<double>.Return(sv);
                WorkPool<double>.Return(sg);
                WorkPool<double>.Return(weights);
                WorkPool<double>.Return(absResiduals);
            }
        }

        private static double EvaluateQuadratic(double[] coeff, double u, double v)
        {
            return coeff[0] + coeff[1] * u + coeff[2] * v
                + coeff[3] * u * u + coeff[4] * u * v + coeff[5] * v * v;
        }

        private static bool SolveQuadraticSurface(double[] su, double[] sv, double[] sg,
            double[] weights, int count, double[] coeff)
        {
            double[,] a = new double[6, 6];
            double[] b = new double[6];
            double[] basis = new double[6];
            for (int i = 0; i < count; i++)
            {
                double w = weights[i];
                if (w <= 0) continue;
                double u = su[i];
                double v = sv[i];
                basis[0] = 1;
                basis[1] = u;
                basis[2] = v;
                basis[3] = u * u;
                basis[4] = u * v;
                basis[5] = v * v;
                for (int r = 0; r < 6; r++)
                {
                    double wr = w * basis[r];
                    for (int c = 0; c < 6; c++)
                        a[r, c] += wr * basis[c];
                    b[r] += wr * sg[i];
                }
            }
            for (int col = 0; col < 6; col++)
            {
                int pivot = col;
                double max = Math.Abs(a[col, col]);
                for (int r = col + 1; r < 6; r++)
                {
                    double av = Math.Abs(a[r, col]);
                    if (av > max)
                    {
                        max = av;
                        pivot = r;
                    }
                }
                if (max <= 1e-12) return false;
                if (pivot != col)
                {
                    for (int c = col; c < 6; c++)
                    {
                        double tmp = a[col, c];
                        a[col, c] = a[pivot, c];
                        a[pivot, c] = tmp;
                    }
                    double tb = b[col];
                    b[col] = b[pivot];
                    b[pivot] = tb;
                }
                double diag = a[col, col];
                for (int r = col + 1; r < 6; r++)
                {
                    double factor = a[r, col] / diag;
                    if (factor == 0) continue;
                    for (int c = col; c < 6; c++)
                        a[r, c] -= factor * a[col, c];
                    b[r] -= factor * b[col];
                }
            }
            for (int r = 5; r >= 0; r--)
            {
                double sum = b[r];
                for (int c = r + 1; c < 6; c++)
                    sum -= a[r, c] * coeff[c];
                coeff[r] = sum / a[r, r];
                if (double.IsNaN(coeff[r]) || double.IsInfinity(coeff[r])) return false;
            }
            return true;
        }

        /// <summary>归一化加权盒式模糊：只用背景像素，覆盖率低时平滑回退到照明锚点。</summary>
        private static void WeightedBoxBlur(float[] mean, bool[] background, bool[] valid,
            int width, int height, int radiusX, int radiusY, float[] anchor, float[] output,
            double[] integralWeight, double[] integralSum, CancellationToken cancellationToken)
        {
            int stride = width + 1;
            int rows = height + 1;
            Array.Clear(integralWeight, 0, rows * stride);
            Array.Clear(integralSum, 0, rows * stride);
            for (int r = 0; r < height; r++)
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                double rowWeight = 0;
                double rowSum = 0;
                int srcRow = r * width;
                int prevRow = r * stride;
                int curRow = (r + 1) * stride;
                for (int c = 0; c < width; c++)
                {
                    int idx = srcRow + c;
                    if (valid[idx] && background[idx])
                    {
                        rowWeight += 1;
                        rowSum += mean[idx];
                    }
                    integralWeight[curRow + c + 1] = integralWeight[prevRow + c + 1] + rowWeight;
                    integralSum[curRow + c + 1] = integralSum[prevRow + c + 1] + rowSum;
                }
            }
            int fullArea = (2 * radiusX + 1) * (2 * radiusY + 1);
            ParallelWork.Run(height, 8, cancellationToken, r =>
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                int r0 = Math.Max(0, r - radiusY);
                int r1 = Math.Min(height - 1, r + radiusY);
                int top = r0 * stride;
                int bottom = (r1 + 1) * stride;
                int rowOffset = r * width;
                for (int c = 0; c < width; c++)
                {
                    int idx = rowOffset + c;
                    int c0 = Math.Max(0, c - radiusX);
                    int c1 = Math.Min(width - 1, c + radiusX);
                    double sumW = integralWeight[bottom + c1 + 1] - integralWeight[top + c1 + 1]
                        - integralWeight[bottom + c0] + integralWeight[top + c0];
                    if (sumW <= 0)
                    {
                        output[idx] = anchor[idx];
                        continue;
                    }
                    double sumS = integralSum[bottom + c1 + 1] - integralSum[top + c1 + 1]
                        - integralSum[bottom + c0] + integralSum[top + c0];
                    double localBg = sumS / sumW;
                    double clippedArea = (double)(r1 - r0 + 1) * (c1 - c0 + 1);
                    double completeness = clippedArea / fullArea;
                    double coverage = sumW / Math.Max(1.0, clippedArea);
                    // 边界窗口截断会引入梯度偏移：窗口不完整时回退到照明锚点；背景样本不足同理
                    double edgeAlpha;
                    if (completeness >= 0.95) edgeAlpha = 1;
                    else if (completeness <= 0.8) edgeAlpha = 0;
                    else edgeAlpha = (completeness - 0.8) / 0.15;
                    double bgAlpha = coverage >= 0.25 ? 1 : Math.Max(0, coverage / 0.25);
                    double alpha = edgeAlpha * bgAlpha;
                    output[idx] = (float)(anchor[idx] + alpha * (localBg - anchor[idx]));
                }
            });
        }

        private static void ComputeSobelMagnitude(float[] gray, float[] mag, int width, int height,
            CancellationToken cancellationToken)
        {
            ParallelWork.Run(height, 8, cancellationToken, r =>
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                int rowOffset = r * width;
                int r0 = r > 0 ? r - 1 : 0;
                int r2 = r < height - 1 ? r + 1 : height - 1;
                for (int c = 0; c < width; c++)
                {
                    int c0 = c > 0 ? c - 1 : 0;
                    int c2 = c < width - 1 ? c + 1 : width - 1;
                    double gx = (gray[r0 * width + c2] + 2 * gray[r * width + c2] + gray[r2 * width + c2])
                        - (gray[r0 * width + c0] + 2 * gray[r * width + c0] + gray[r2 * width + c0]);
                    double gy = (gray[r2 * width + c0] + 2 * gray[r2 * width + c] + gray[r2 * width + c2])
                        - (gray[r0 * width + c0] + 2 * gray[r0 * width + c] + gray[r0 * width + c2]);
                    mag[rowOffset + c] = (float)Math.Sqrt(gx * gx + gy * gy);
                }
            });
        }

        private static GrayLocalField BuildLocalField(float[] mean, float[] posDev, float[] negDev,
            float[] backgroundField, bool[] outputValid, bool[] background, float[] sobelMag,
            int width, int height, double unitScale, double sigmaFloor, double minDeadband, double minEdgeGate,
            float[] bufferA, float[] bufferB, CancellationToken cancellationToken)
        {
            int nodesX = Math.Min(MaxNodesPerAxis, Math.Max(1, width / 16));
            int nodesY = Math.Min(MaxNodesPerAxis, Math.Max(1, height / 16));
            int nodeCount = nodesX * nodesY;
            double[] sigmaArr = new double[nodeCount];
            double[] lowArr = new double[nodeCount];
            double[] highArr = new double[nodeCount];
            double[] gateArr = new double[nodeCount];
            double[] envPosArr = new double[nodeCount];
            double[] envNegArr = new double[nodeCount];
            bool[] nodeValid = new bool[nodeCount];
            int pixelCount = width * height;
            int bgTotal = 0;
            for (int i = 0; i < pixelCount; i++)
                if (background[i]) bgTotal++;
            int minSamples = bgTotal > 0
                ? Math.Max(4, Math.Min(MinNodeBackgroundSamples, bgTotal / 8))
                : 0;

            // 全局背景回退参数：用于全部节点无效或无法由邻域填补的极端小 ROI / 重屏蔽场景
            double fallbackSigma = sigmaFloor;
            double fallbackLow = minDeadband;
            double fallbackHigh = minDeadband;
            double fallbackGate = minEdgeGate;
            double fallbackEnvPos = 0;
            double fallbackEnvNeg = 0;
            double strideX = width / (double)nodesX;
            double strideY = height / (double)nodesY;
            int maxColSpan = Math.Min(width, ((width + nodesX - 1) / nodesX) * 2 + 2);
            int maxRowSpan = Math.Min(height, ((height + nodesY - 1) / nodesY) * 2 + 2);
            int maxSupport = Math.Max(1, Math.Min(pixelCount, maxColSpan * maxRowSpan));
            ParallelWork.Run(nodesY, 1, cancellationToken, ny =>
            {
                if ((ny & 3) == 0) cancellationToken.ThrowIfCancellationRequested();
                float[] nodeBufA = WorkPool<float>.Rent(maxSupport);
                float[] edgeBuf = WorkPool<float>.Rent(maxSupport);
                float[] envPosBuf = WorkPool<float>.Rent(maxSupport);
                float[] envNegBuf = WorkPool<float>.Rent(maxSupport);
                float[] subA = WorkPool<float>.Rent(MaxNodeSubSamples);
                float[] subB = WorkPool<float>.Rent(MaxNodeSubSamples);
                int[] hist = WorkPool<int>.Rent(LocalHistogramBins);
                int[] histSmooth = WorkPool<int>.Rent(LocalHistogramBins);
                try
                {
                double centerRow = (ny + 0.5) * strideY;
                int r0 = ClampInt((int)Math.Floor(centerRow - strideY), 0, height - 1);
                int r1 = ClampInt((int)Math.Floor(centerRow + strideY), 0, height - 1);
                if (r1 < r0) r1 = r0;
                for (int nx = 0; nx < nodesX; nx++)
                {
                    double centerCol = (nx + 0.5) * strideX;
                    int c0 = ClampInt((int)Math.Floor(centerCol - strideX), 0, width - 1);
                    int c1 = ClampInt((int)Math.Floor(centerCol + strideX), 0, width - 1);
                    if (c1 < c0) c1 = c0;
                    // 单次扫描收集背景残差与极值偏差，减少节点支持窗遍历次数
                    int count = 0;
                    for (int r = r0; r <= r1; r++)
                    {
                        int rowOffset = r * width;
                        for (int c = c0; c <= c1; c++)
                        {
                            int idx = rowOffset + c;
                            if (!background[idx]) continue;
                            nodeBufA[count] = mean[idx] - backgroundField[idx];
                            envPosBuf[count] = posDev[idx];
                            envNegBuf[count] = negDev[idx];
                            count++;
                        }
                    }
                    if (count < minSamples) continue;

                    // 1) 局部噪声 σ：背景残差的中位绝对偏差（MAD）稳健尺度；抽稀到固定样本量控制耗时
                    int subStep = Math.Max(1, count / MaxNodeSubSamples);
                    int subCount = 0;
                    for (int i = 0; i < count && subCount < MaxNodeSubSamples; i += subStep)
                        subA[subCount++] = nodeBufA[i];
                    int midSample = (subCount - 1) / 2;
                    float medianResidual = SelectKth(subA, subCount, midSample);
                    for (int i = 0; i < subCount; i++) subB[i] = Math.Abs(subA[i] - medianResidual);
                    float madResidual = SelectKth(subB, subCount, midSample);
                    double sigma = Math.Max(1.4826 * madResidual, sigmaFloor);

                    // 2) 局部残差死区：零中心误差直方图峰谷 + 噪声上下限钳制
                    double range = Math.Max(8 * sigma, 4 * minDeadband);
                    double binStep = range / LocalHistogramCenter;
                    Array.Clear(hist, 0, hist.Length);
                    for (int i = 0; i < count; i++)
                    {
                        double e = nodeBufA[i];
                        int bin = (int)Math.Round(e / binStep) + LocalHistogramCenter;
                        if (bin < 0) bin = 0; else if (bin >= LocalHistogramBins) bin = LocalHistogramBins - 1;
                        hist[bin]++;
                    }
                    SmoothHistogram3(hist, histSmooth, LocalHistogramBins);
                    int searchRadius = Math.Max((int)Math.Ceiling(
                        Math.Max(3 * sigma, 2 * minDeadband) / binStep), 1);
                    int searchStart = Math.Max(0, LocalHistogramCenter - searchRadius);
                    int searchEnd = Math.Min(LocalHistogramBins - 1, LocalHistogramCenter + searchRadius);
                    int peakBin = LocalHistogramCenter;
                    int peakValue = -1;
                    for (int i = searchStart; i <= searchEnd; i++)
                    {
                        if (histSmooth[i] > peakValue)
                        {
                            peakValue = histSmooth[i];
                            peakBin = i;
                        }
                    }
                    int minPeakCount = Math.Max(4, count / 50);
                    int riseFloor = Math.Max(2, count / 100);
                    double fallback = NoiseDeadbandFactor * sigma;
                    double upperCap = Math.Max(minDeadband, LocalUpperSigmaFactor * sigma);
                    double deadbandLow;
                    double deadbandHigh;
                    if (peakValue >= minPeakCount)
                    {
                        double valleyLow;
                        double valleyHigh;
                        bool foundLow = TryFindLocalValley(histSmooth, peakBin, -1, riseFloor, out valleyLow);
                        bool foundHigh = TryFindLocalValley(histSmooth, peakBin, 1, riseFloor, out valleyHigh);
                        double lowBoundary = (foundLow ? valleyLow : 0) * binStep;
                        double highBoundary = (foundHigh ? valleyHigh : 0) * binStep;
                        deadbandLow = Clamp(Math.Max(Math.Max(lowBoundary, fallback), minDeadband), minDeadband, upperCap);
                        deadbandHigh = Clamp(Math.Max(Math.Max(highBoundary, fallback), minDeadband), minDeadband, upperCap);
                    }
                    else
                    {
                        deadbandLow = Clamp(fallback, minDeadband, upperCap);
                        deadbandHigh = deadbandLow;
                    }

                    // 3) 局部边缘门限：背景 Sobel 幅值直方图 + 稳健尺度上限
                    int edgeCount = 0;
                    double maxEdge = 0;
                    for (int r = r0; r <= r1; r++)
                    {
                        int rowOffset = r * width;
                        for (int c = c0; c <= c1; c++)
                        {
                            int idx = rowOffset + c;
                            if (background[idx])
                            {
                                float ev = sobelMag[idx];
                                edgeBuf[edgeCount++] = ev;
                                if (ev > maxEdge) maxEdge = ev;
                            }
                        }
                    }
                    double medianEdge = 0;
                    double gate;
                    double edgeEpsilon = Math.Max(1e-300, 1e-6 * Math.Max(unitScale, 1e-300));
                    if (maxEdge <= edgeEpsilon)
                    {
                        double sigmaEdge0 = Math.Max(Math.Sqrt(24.0) * sigma, sigmaFloor);
                        gate = Math.Max(minEdgeGate, medianEdge + 3 * sigmaEdge0);
                    }
                    else
                    {
                        double edgeStep = maxEdge / (LocalHistogramBins - 1);
                        Array.Clear(hist, 0, hist.Length);
                        for (int i = 0; i < edgeCount; i++)
                        {
                            int bin = (int)Math.Round(edgeBuf[i] / edgeStep);
                            if (bin < 0) bin = 0; else if (bin >= LocalHistogramBins) bin = LocalHistogramBins - 1;
                            hist[bin]++;
                        }
                        SmoothHistogram3(hist, histSmooth, LocalHistogramBins);
                        long cumulative = 0;
                        long half = (edgeCount + 1L) / 2;
                        int medianBin = 0;
                        for (int i = 0; i < LocalHistogramBins; i++)
                        {
                            cumulative += hist[i];
                            if (cumulative >= half)
                            {
                                medianBin = i;
                                break;
                            }
                        }
                        medianEdge = medianBin * edgeStep;

                        int edgeSubStep = Math.Max(1, edgeCount / 128);
                        int edgeSubCount = 0;
                        for (int i = 0; i < edgeCount && edgeSubCount < MaxNodeSubSamples; i += edgeSubStep)
                            subA[edgeSubCount++] = edgeBuf[i];
                        for (int i = 0; i < edgeSubCount; i++) subB[i] = Math.Abs(subA[i] - (float)medianEdge);
                        float madEdge = SelectKth(subB, edgeSubCount, (edgeSubCount - 1) / 2);
                        double sigmaMadEdge = 1.4826 * madEdge;
                        double sigmaEdge = Math.Max(sigmaMadEdge, Math.Sqrt(24.0) * sigma);
                        if (sigmaEdge <= 0) sigmaEdge = sigmaFloor;

                        int edgePeak = 0;
                        int edgePeakValue = -1;
                        for (int i = 0; i < LocalHistogramBins; i++)
                        {
                            if (histSmooth[i] > edgePeakValue)
                            {
                                edgePeakValue = histSmooth[i];
                                edgePeak = i;
                            }
                        }
                        double valley = 0;
                        bool found = edgePeakValue >= minPeakCount
                            && TryFindEdgeValley(histSmooth, edgePeak, riseFloor, out valley);
                        // 与残差死区一致：谷值不能低于背景噪声门限，避免离散噪声的假谷降低门限
                        double noiseFloorGate = medianEdge + NoiseDeadbandFactor * sigmaEdge;
                        double candidate = found
                            ? Math.Max(Math.Max(valley * edgeStep, medianEdge), noiseFloorGate)
                            : noiseFloorGate;
                        double cap = medianEdge + LocalUpperSigmaFactor * sigmaEdge;
                        gate = Math.Min(candidate, cap);
                        if (gate < minEdgeGate) gate = minEdgeGate;
                    }

                    // 4) 极值噪声包络：背景块 PosDev/NegDev 的 97.5% 分位；抽稀固定样本量
                    int envSubStep = Math.Max(1, count / MaxNodeSubSamples);
                    int envSubCount = 0;
                    for (int i = 0; i < count && envSubCount < MaxNodeSubSamples; i += envSubStep)
                        subA[envSubCount++] = envPosBuf[i];
                    int envIndex = Math.Min(envSubCount - 1, Math.Max(0,
                        (int)Math.Ceiling(envSubCount * EnvelopeQuantile) - 1));
                    float envPos = SelectKth(subA, envSubCount, envIndex);
                    envSubCount = 0;
                    for (int i = 0; i < count && envSubCount < MaxNodeSubSamples; i += envSubStep)
                        subA[envSubCount++] = envNegBuf[i];
                    float envNeg = SelectKth(subA, envSubCount, envIndex);

                    int nodeIndex = ny * nodesX + nx;
                    sigmaArr[nodeIndex] = sigma;
                    lowArr[nodeIndex] = deadbandLow;
                    highArr[nodeIndex] = deadbandHigh;
                    gateArr[nodeIndex] = gate;
                    envPosArr[nodeIndex] = envPos;
                    envNegArr[nodeIndex] = envNeg;
                    nodeValid[nodeIndex] = true;
                }
                }
                finally
                {
                    WorkPool<float>.Return(nodeBufA);
                    WorkPool<float>.Return(edgeBuf);
                    WorkPool<float>.Return(envPosBuf);
                    WorkPool<float>.Return(envNegBuf);
                    WorkPool<float>.Return(subA);
                    WorkPool<float>.Return(subB);
                    WorkPool<int>.Return(hist);
                    WorkPool<int>.Return(histSmooth);
                }
            });

            // 无效节点填补：没有有效节点时用全局稳健回退值；否则逐层由邻近有效节点平均
            int validNodes = 0;
            for (int i = 0; i < nodeCount; i++)
                if (nodeValid[i]) validNodes++;
            if (validNodes < nodeCount && bgTotal > 0)
            {
                if (bgTotal > 0)
                {
                    int midGlobal = (bgTotal - 1) / 2;
                    int c = 0;
                    for (int i = 0; i < pixelCount; i++)
                        if (background[i]) bufferA[c++] = mean[i] - backgroundField[i];
                    float medianRes = SelectKth(bufferA, bgTotal, midGlobal);
                    for (int i = 0; i < bgTotal; i++) bufferB[i] = Math.Abs(bufferA[i] - medianRes);
                    float madRes = SelectKth(bufferB, bgTotal, midGlobal);
                    fallbackSigma = Math.Max(1.4826 * madRes, sigmaFloor);
                    double upperCapGlobal = Math.Max(minDeadband, LocalUpperSigmaFactor * fallbackSigma);
                    fallbackLow = Clamp(Math.Max(NoiseDeadbandFactor * fallbackSigma, minDeadband),
                        minDeadband, upperCapGlobal);
                    fallbackHigh = fallbackLow;

                    c = 0;
                    for (int i = 0; i < pixelCount; i++)
                        if (background[i]) bufferA[c++] = sobelMag[i];
                    float medianEdgeGlobal = SelectKth(bufferA, bgTotal, midGlobal);
                    for (int i = 0; i < bgTotal; i++) bufferB[i] = Math.Abs(bufferA[i] - medianEdgeGlobal);
                    float madEdgeGlobal = SelectKth(bufferB, bgTotal, midGlobal);
                    double sigmaEdgeGlobal = Math.Max(1.4826 * madEdgeGlobal, Math.Sqrt(24.0) * fallbackSigma);
                    if (sigmaEdgeGlobal <= 0) sigmaEdgeGlobal = sigmaFloor;
                    fallbackGate = Math.Max(minEdgeGate, medianEdgeGlobal + NoiseDeadbandFactor * sigmaEdgeGlobal);

                    int envGlobalIndex = Math.Min(bgTotal - 1, Math.Max(0,
                        (int)Math.Ceiling(bgTotal * EnvelopeQuantile) - 1));
                    c = 0;
                    for (int i = 0; i < pixelCount; i++)
                        if (background[i]) bufferA[c++] = posDev[i];
                    fallbackEnvPos = SelectKth(bufferA, bgTotal, envGlobalIndex);
                    c = 0;
                    for (int i = 0; i < pixelCount; i++)
                        if (background[i]) bufferA[c++] = negDev[i];
                    fallbackEnvNeg = SelectKth(bufferA, bgTotal, envGlobalIndex);
                }
            }
            if (validNodes == 0)
            {
                for (int i = 0; i < nodeCount; i++)
                {
                    sigmaArr[i] = fallbackSigma;
                    lowArr[i] = fallbackLow;
                    highArr[i] = fallbackHigh;
                    gateArr[i] = fallbackGate;
                    envPosArr[i] = fallbackEnvPos;
                    envNegArr[i] = fallbackEnvNeg;
                    nodeValid[i] = true;
                }
            }
            else if (validNodes < nodeCount)
            {
                double[,] tempVals = new double[nodeCount, 6];
                bool[] pending = new bool[nodeCount];
                for (int layer = 0; layer < nodesX + nodesY + 4; layer++)
                {
                    Array.Clear(pending, 0, nodeCount);
                    bool anyPending = false;
                    for (int ny = 0; ny < nodesY; ny++)
                    {
                        for (int nx = 0; nx < nodesX; nx++)
                        {
                            int ni = ny * nodesX + nx;
                            if (nodeValid[ni]) continue;
                            double sumS = 0, sumL = 0, sumH = 0, sumG = 0, sumEp = 0, sumEn = 0;
                            int cnt = 0;
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                int yy = ny + dy;
                                if (yy < 0 || yy >= nodesY) continue;
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    if (dx == 0 && dy == 0) continue;
                                    int xx = nx + dx;
                                    if (xx < 0 || xx >= nodesX) continue;
                                    int nidx = yy * nodesX + xx;
                                    if (!nodeValid[nidx]) continue;
                                    sumS += sigmaArr[nidx];
                                    sumL += lowArr[nidx];
                                    sumH += highArr[nidx];
                                    sumG += gateArr[nidx];
                                    sumEp += envPosArr[nidx];
                                    sumEn += envNegArr[nidx];
                                    cnt++;
                                }
                            }
                            if (cnt <= 0) continue;
                            tempVals[ni, 0] = sumS / cnt;
                            tempVals[ni, 1] = sumL / cnt;
                            tempVals[ni, 2] = sumH / cnt;
                            tempVals[ni, 3] = sumG / cnt;
                            tempVals[ni, 4] = sumEp / cnt;
                            tempVals[ni, 5] = sumEn / cnt;
                            pending[ni] = true;
                            anyPending = true;
                        }
                    }
                    for (int i = 0; i < nodeCount; i++)
                    {
                        if (!pending[i]) continue;
                        sigmaArr[i] = tempVals[i, 0];
                        lowArr[i] = tempVals[i, 1];
                        highArr[i] = tempVals[i, 2];
                        gateArr[i] = tempVals[i, 3];
                        envPosArr[i] = tempVals[i, 4];
                        envNegArr[i] = tempVals[i, 5];
                        nodeValid[i] = true;
                    }
                    if (!anyPending) break;
                }
                for (int i = 0; i < nodeCount; i++)
                {
                    if (!nodeValid[i])
                    {
                        sigmaArr[i] = fallbackSigma;
                        lowArr[i] = fallbackLow;
                        highArr[i] = fallbackHigh;
                        gateArr[i] = fallbackGate;
                        envPosArr[i] = fallbackEnvPos;
                        envNegArr[i] = fallbackEnvNeg;
                        nodeValid[i] = true;
                    }
                }
            }

            GrayLocalField field = new GrayLocalField
            {
                Width = width,
                Height = height,
                NodesX = nodesX,
                NodesY = nodesY,
                Sigma = sigmaArr,
                DeadbandLow = lowArr,
                DeadbandHigh = highArr,
                EdgeGate = gateArr,
                EnvelopePos = envPosArr,
                EnvelopeNeg = envNegArr
            };
            Summarize(sigmaArr, out double sigmaMedian, out double sigmaMin, out double sigmaMax);
            Summarize(lowArr, out double lowMedian, out double lowMin, out double lowMax);
            Summarize(highArr, out double highMedian, out double highMin, out double highMax);
            Summarize(gateArr, out double gateMedian, out double gateMin, out double gateMax);
            field.SigmaMedian = sigmaMedian;
            field.SigmaMin = sigmaMin;
            field.SigmaMax = sigmaMax;
            field.DeadbandLowMedian = lowMedian;
            field.DeadbandLowMin = lowMin;
            field.DeadbandLowMax = lowMax;
            field.DeadbandHighMedian = highMedian;
            field.DeadbandHighMin = highMin;
            field.DeadbandHighMax = highMax;
            field.EdgeGateMedian = gateMedian;
            field.EdgeGateMin = gateMin;
            field.EdgeGateMax = gateMax;
            return field;
        }

        private static void Summarize(double[] values, out double median, out double min, out double max)
        {
            median = 0;
            min = 0;
            max = 0;
            if (values == null || values.Length == 0) return;
            double[] copy = new double[values.Length];
            Array.Copy(values, copy, values.Length);
            Array.Sort(copy);
            min = copy[0];
            max = copy[copy.Length - 1];
            median = copy[(copy.Length - 1) / 2];
        }

        private static bool TryFindLocalValley(int[] smoothed, int peakBin, int direction, int riseFloor,
            out double boundary)
        {
            boundary = 0;
            int runMin = int.MaxValue;
            int minBin = peakBin;
            bool movedDown = false;
            for (int bin = peakBin + direction; bin >= 0 && bin < smoothed.Length; bin += direction)
            {
                int value = smoothed[bin];
                if (!movedDown || value < runMin)
                {
                    runMin = value;
                    minBin = bin;
                    movedDown = true;
                }
                else if (movedDown
                    && value - runMin >= riseFloor
                    && value - runMin >= Math.Max(2, runMin / 2))
                {
                    double distance = Math.Abs(minBin - LocalHistogramCenter);
                    if (distance <= 0) return false;
                    boundary = distance;
                    return true;
                }
            }
            return false;
        }

        private static bool TryFindEdgeValley(int[] smoothed, int peakBin, int riseFloor, out double boundary)
        {
            boundary = 0;
            int runMin = int.MaxValue;
            int minBin = peakBin;
            bool movedDown = false;
            for (int bin = peakBin + 1; bin < smoothed.Length; bin++)
            {
                int value = smoothed[bin];
                if (!movedDown || value < runMin)
                {
                    runMin = value;
                    minBin = bin;
                    movedDown = true;
                }
                else if (movedDown
                    && value - runMin >= riseFloor
                    && value - runMin >= Math.Max(2, runMin / 2))
                {
                    if (minBin <= peakBin) return false;
                    double dist = minBin;
                    if (dist <= 0) return false;
                    boundary = dist;
                    return true;
                }
            }
            return false;
        }

        private static void SmoothHistogram3(int[] source, int[] destination, int length)
        {
            for (int i = 0; i < length; i++)
            {
                int a = source[i > 0 ? i - 1 : 0];
                int b = source[i];
                int c = source[i < length - 1 ? i + 1 : length - 1];
                destination[i] = (a + b + c) / 3;
            }
        }

        /// <summary>
        /// 原地 quickselect：返回数组 [0,n) 中第 k 小元素值，数组顺序会被改变。
        /// 全局中位数由 AnalyzeLocal 在独立缓冲上并行调用；小样本节点计算在线程内串行调用。
        /// </summary>
        private static float SelectKth(float[] values, int n, int k)
        {
            if (n <= 0) return 0f;
            if (k < 0) k = 0;
            else if (k >= n) k = n - 1;
            int left = 0;
            int right = n - 1;
            while (left < right)
            {
                float pivot = values[(left + right) >> 1];
                int i = left;
                int j = right;
                while (i <= j)
                {
                    while (values[i] < pivot) i++;
                    while (values[j] > pivot) j--;
                    if (i <= j)
                    {
                        float tmp = values[i];
                        values[i] = values[j];
                        values[j] = tmp;
                        i++;
                        j--;
                    }
                }
                if (k <= j) right = j;
                else if (k >= i) left = i;
                else break;
            }
            return values[k];
        }

        private static void SmoothGaussian3x3(byte[] byteGray, float[] floatGray, bool[] invalid,
            float[] dst, int width, int height, CancellationToken cancellationToken)
        {
            ParallelWork.Run(height, 8, cancellationToken, r =>
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                int rowOffset = r * width;
                int r0 = r > 0 ? r - 1 : 0;
                int r2 = r < height - 1 ? r + 1 : height - 1;
                for (int c = 0; c < width; c++)
                {
                    int idx = rowOffset + c;
                    if (invalid != null && invalid[idx])
                    {
                        dst[idx] = 0f;
                        continue;
                    }
                    int c0 = c > 0 ? c - 1 : 0;
                    int c2 = c < width - 1 ? c + 1 : width - 1;
                    double sum = 0;
                    int weightSum = 0;
                    for (int dy = 0; dy < 3; dy++)
                    {
                        int rr = dy == 0 ? r0 : (dy == 1 ? r : r2);
                        int rrOffset = rr * width;
                        for (int dx = 0; dx < 3; dx++)
                        {
                            int cc = dx == 0 ? c0 : (dx == 1 ? c : c2);
                            int nIdx = rrOffset + cc;
                            if (invalid != null && invalid[nIdx]) continue;
                            int wt = Gaussian3x3[dy, dx];
                            double value = byteGray != null ? byteGray[nIdx] : floatGray[nIdx];
                            sum += value * wt;
                            weightSum += wt;
                        }
                    }
                    dst[idx] = weightSum > 0 ? (float)(sum / weightSum) : 0f;
                }
            });
        }

        private static void BoxBlurHorizontal(float[] src, float[] dst, int width, int height,
            int kernel, CancellationToken cancellationToken)
        {
            int radius = kernel / 2;
            ParallelWork.Run(height, 8, cancellationToken, r =>
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                int rowOffset = r * width;
                double sum = 0;
                for (int i = -radius; i <= radius; i++)
                    sum += src[rowOffset + Clamp(i, 0, width - 1)];
                for (int c = 0; c < width; c++)
                {
                    dst[rowOffset + c] = (float)(sum / kernel);
                    int outCol = Clamp(c - radius, 0, width - 1);
                    int inCol = Clamp(c + radius + 1, 0, width - 1);
                    sum += src[rowOffset + inCol] - src[rowOffset + outCol];
                }
            });
        }

        private static void BoxBlurVertical(float[] src, float[] dst, int width, int height,
            int kernel, CancellationToken cancellationToken)
        {
            int radius = kernel / 2;
            ParallelWork.Run(width, 8, cancellationToken, c =>
            {
                if ((c & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                double sum = 0;
                for (int i = -radius; i <= radius; i++)
                    sum += src[Clamp(i, 0, height - 1) * width + c];
                for (int r = 0; r < height; r++)
                {
                    dst[r * width + c] = (float)(sum / kernel);
                    int outRow = Clamp(r - radius, 0, height - 1);
                    int inRow = Clamp(r + radius + 1, 0, height - 1);
                    sum += src[inRow * width + c] - src[outRow * width + c];
                }
            });
        }

        /// <summary>
        /// 分块直方图 CLAHE：8×8 分块、裁剪限幅后均匀回填、累积分布映射、按分块中心双线性插值。
        /// 只生成增强显示底图。
        /// </summary>
        private static void BuildClahe(float[] smooth, int width, int height,
            IList<RoiRect> masks, bool[] invalid, byte[] claheMap, byte[] enhancedGray,
            CancellationToken cancellationToken)
        {
            int tilesX = Math.Min(TileCount, width);
            int tilesY = Math.Min(TileCount, height);
            int tileCount = tilesX * tilesY;
            int[][] hist = new int[tileCount][];
            int[] validCounts = new int[tileCount];
            for (int t = 0; t < tileCount; t++) hist[t] = new int[256];

            ParallelWork.Run(tilesY, 1, cancellationToken, ty =>
            {
                int rStart = (ty * height + tilesY - 1) / tilesY;
                int rEnd = ((ty + 1) * height + tilesY - 1) / tilesY;
                for (int r = rStart; r < rEnd; r++)
                {
                    int rowOffset = r * width;
                    for (int c = 0; c < width; c++)
                    {
                        int idx = rowOffset + c;
                        if ((invalid != null && invalid[idx]) || IsMasked(masks, r, c)) continue;
                        int bin = (int)(smooth[idx] + 0.5);
                        if (bin < 0) bin = 0;
                        else if (bin > 255) bin = 255;
                        int tx = c * tilesX / width;
                        int t = ty * tilesX + tx;
                        hist[t][bin]++;
                        validCounts[t]++;
                    }
                }
            });

            byte[] luts = new byte[tileCount * 256];
            ParallelWork.Run(tileCount, 1, cancellationToken, t =>
            {
                int[] h = hist[t];
                int valid = validCounts[t];
                int lutOffset = t * 256;
                if (valid <= 0)
                {
                    for (int b = 0; b < 256; b++) luts[lutOffset + b] = (byte)b;
                    return;
                }
                int clip = Math.Max(1, (int)Math.Round(ClaheClipFactor * valid / 256.0));
                int excess = 0;
                for (int b = 0; b < 256; b++)
                {
                    if (h[b] > clip)
                    {
                        excess += h[b] - clip;
                        h[b] = clip;
                    }
                }
                int bonus = excess / 256;
                int remainder = excess - bonus * 256;
                long cumulative = 0;
                for (int b = 0; b < 256; b++)
                {
                    cumulative += h[b] + bonus + (b < remainder ? 1 : 0);
                    int mapped = (int)Math.Round(cumulative * 255.0 / valid);
                    if (mapped < 0) mapped = 0;
                    else if (mapped > 255) mapped = 255;
                    luts[lutOffset + b] = (byte)mapped;
                }
            });

            int[] tx0Array = new int[width];
            int[] tx1Array = new int[width];
            double[] axArray = new double[width];
            for (int c = 0; c < width; c++)
            {
                double fx = (c + 0.5) * tilesX / width - 0.5;
                int tx0 = (int)Math.Floor(fx);
                double ax = fx - tx0;
                if (tx0 < 0)
                {
                    tx0 = 0;
                    ax = 0;
                }
                int tx1 = Math.Min(tilesX - 1, tx0 + 1);
                if (tx0 > tilesX - 1)
                {
                    tx0 = tilesX - 1;
                    tx1 = tx0;
                    ax = 0;
                }
                tx0Array[c] = tx0;
                tx1Array[c] = tx1;
                axArray[c] = ax;
            }
            ParallelWork.Run(height, 8, cancellationToken, r =>
            {
                if ((r & 15) == 0) cancellationToken.ThrowIfCancellationRequested();
                double fy = (r + 0.5) * tilesY / height - 0.5;
                int ty0 = (int)Math.Floor(fy);
                double ay = fy - ty0;
                if (ty0 < 0)
                {
                    ty0 = 0;
                    ay = 0;
                }
                int ty1 = Math.Min(tilesY - 1, ty0 + 1);
                if (ty0 > tilesY - 1)
                {
                    ty0 = tilesY - 1;
                    ty1 = ty0;
                    ay = 0;
                }
                int rowTop = ty0 * tilesX;
                int rowBottom = ty1 * tilesX;
                double wy0 = 1 - ay;
                double wy1 = ay;
                int rowOffset = r * width;
                for (int c = 0; c < width; c++)
                {
                    int idx = rowOffset + c;
                    double baseValue = smooth[idx];
                    if (baseValue < 0) baseValue = 0;
                    else if (baseValue > 255) baseValue = 255;
                    if (invalid != null && invalid[idx])
                    {
                        byte bv = (byte)(baseValue + 0.5);
                        claheMap[idx] = bv;
                        enhancedGray[idx] = bv;
                        continue;
                    }
                    int bin = (int)(baseValue + 0.5);
                    int tx0 = tx0Array[c];
                    int tx1 = tx1Array[c];
                    double ax = axArray[c];
                    double v00 = luts[(rowTop + tx0) * 256 + bin];
                    double v10 = luts[(rowTop + tx1) * 256 + bin];
                    double v01 = luts[(rowBottom + tx0) * 256 + bin];
                    double v11 = luts[(rowBottom + tx1) * 256 + bin];
                    double val = wy0 * ((1 - ax) * v00 + ax * v10)
                        + wy1 * ((1 - ax) * v01 + ax * v11);
                    int mapped = (int)(val + 0.5);
                    if (mapped < 0) mapped = 0;
                    else if (mapped > 255) mapped = 255;
                    claheMap[idx] = (byte)mapped;
                    double blended = baseValue + ClaheBlend * (mapped - baseValue);
                    int enhanced = (int)(blended + 0.5);
                    if (enhanced < 0) enhanced = 0;
                    else if (enhanced > 255) enhanced = 255;
                    enhancedGray[idx] = (byte)enhanced;
                }
            });
        }

        private static bool IsMasked(IList<RoiRect> masks, int row, int col)
        {
            if (masks == null || masks.Count == 0) return false;
            for (int i = 0; i < masks.Count; i++)
            {
                RoiRect rect = masks[i];
                if (row >= rect.Row1 && row <= rect.Row2 && col >= rect.Col1 && col <= rect.Col2)
                    return true;
            }
            return false;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
