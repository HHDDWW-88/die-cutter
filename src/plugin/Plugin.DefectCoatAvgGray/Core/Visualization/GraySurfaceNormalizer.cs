using System;
using System.Collections.Generic;
using System.Threading;

namespace Plugin.DefectCoatAvgGray.Core.Visualization
{
    /// <summary>
    /// 把 ROI 原始灰度转换为三维局部特征增强曲面：
    /// 调用 GrayFeatureEnhancer 生成局部统计特征与高度，再按网格块聚合为 [-1,1] 高度。
    /// </summary>
    public static class GraySurfaceNormalizer
    {
        /// <summary>显示网格单边最大格数。</summary>
        public const int DefaultMaxGridSize = 128;

        private struct LocalMask
        {
            public int R1;
            public int R2;
            public int C1;
            public int C2;
        }

        /// <summary>
        /// 按 Rectangle1 取整规则裁剪 ROI 到图像范围。
        /// 完全落在图像外返回 false；坐标顺序反转会自动归一化。
        /// </summary>
        public static bool TryClipRect(int imageWidth, int imageHeight, RoiRect roi,
            out int row0, out int col0, out int row2, out int col2)
        {
            row0 = 0;
            col0 = 0;
            row2 = 0;
            col2 = 0;
            if (imageWidth <= 0 || imageHeight <= 0) return false;
            if (!IsFinite(roi.Row1) || !IsFinite(roi.Col1) || !IsFinite(roi.Row2) || !IsFinite(roi.Col2)) return false;

            int r1 = RoundPixel(Math.Min(roi.Row1, roi.Row2));
            int r2 = RoundPixel(Math.Max(roi.Row1, roi.Row2));
            int c1 = RoundPixel(Math.Min(roi.Col1, roi.Col2));
            int c2 = RoundPixel(Math.Max(roi.Col1, roi.Col2));
            if (r2 < 0 || c2 < 0 || r1 > imageHeight - 1 || c1 > imageWidth - 1) return false;

            row0 = Math.Max(0, r1);
            row2 = Math.Min(imageHeight - 1, r2);
            col0 = Math.Max(0, c1);
            col2 = Math.Min(imageWidth - 1, c2);
            return row0 <= row2 && col0 <= col2;
        }

        /// <summary>
        /// 生成局部特征增强曲面数据。source 必须是已裁剪的 ROI 灰度缓冲（byte 或 float）；
        /// maskRects 使用整图像素坐标。
        /// </summary>
        public static GraySurfaceData Build(GrayRoiSource source, IList<RoiRect> maskRects,
            int maxGrid = DefaultMaxGridSize,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (maxGrid < 1) maxGrid = DefaultMaxGridSize;
            if (source == null || source.Width <= 0 || source.Height <= 0)
                return CreateEmpty(null, null, 0, 0, 0, 0, 0, null);

            int width = source.Width;
            int height = source.Height;
            int pixelCount = width * height;
            bool hasBytes = source.GrayBytes != null && source.GrayBytes.Length >= pixelCount;
            bool hasFloats = source.Gray != null && source.Gray.Length >= pixelCount;
            if (!hasBytes && !hasFloats)
                return CreateEmpty(null, null, 0, 0, 0, 0, 0, null);
            byte[] byteGray = hasBytes ? source.GrayBytes : null;
            float[] floatGray = hasBytes ? null : source.Gray;

            List<RoiRect> clippedMasks = new List<RoiRect>();
            List<LocalMask> localMasks = new List<LocalMask>();
            List<RoiRect> localMaskRects = new List<RoiRect>();
            if (maskRects != null)
            {
                foreach (RoiRect rect in maskRects)
                {
                    if (!IsFinite(rect.Row1) || !IsFinite(rect.Col1) || !IsFinite(rect.Row2) || !IsFinite(rect.Col2))
                        continue;
                    int r1 = RoundPixel(Math.Min(rect.Row1, rect.Row2));
                    int r2 = RoundPixel(Math.Max(rect.Row1, rect.Row2));
                    int c1 = RoundPixel(Math.Min(rect.Col1, rect.Col2));
                    int c2 = RoundPixel(Math.Max(rect.Col1, rect.Col2));
                    int localR1 = Math.Max(0, r1 - source.Row0);
                    int localR2 = Math.Min(height - 1, r2 - source.Row0);
                    int localC1 = Math.Max(0, c1 - source.Col0);
                    int localC2 = Math.Min(width - 1, c2 - source.Col0);
                    if (localR1 > localR2 || localC1 > localC2) continue;
                    localMasks.Add(new LocalMask { R1 = localR1, R2 = localR2, C1 = localC1, C2 = localC2 });
                    localMaskRects.Add(new RoiRect(localR1, localC1, localR2, localC2));
                    clippedMasks.Add(new RoiRect(
                        source.Row0 + localR1, source.Col0 + localC1,
                        source.Row0 + localR2, source.Col0 + localC2));
                }
            }

            int gridWidth;
            int gridHeight;
            if (width <= maxGrid && height <= maxGrid)
            {
                gridWidth = width;
                gridHeight = height;
            }
            else
            {
                double factor = maxGrid / (double)Math.Max(width, height);
                // 源边 >=2 时降采样后也至少保留 2 格，避免极端长宽比 ROI 退化成 1 行/列无法建面
                gridWidth = Math.Max(Math.Min(2, width), RoundPixel(width * factor));
                gridHeight = Math.Max(Math.Min(2, height), RoundPixel(height * factor));
                if (gridWidth > width) gridWidth = width;
                if (gridHeight > height) gridHeight = height;
            }

            return BuildFeatureSurface(source, byteGray, floatGray, localMasks, localMaskRects,
                clippedMasks, gridWidth, gridHeight, cancellationToken);
        }

        /// <summary>
        /// 调用 GrayFeatureEnhancer 在低分辨率工作图上生成局部统计特征与高度，
        /// 再按网格块聚合局部高度（块内取幅值前 25% 均值，符号取块内最大幅值像素），直接输出 [-1,1] 高度。
        /// </summary>
        private static GraySurfaceData BuildFeatureSurface(GrayRoiSource source, byte[] byteGray, float[] floatGray,
            List<LocalMask> localMasks, List<RoiRect> localMaskRects, List<RoiRect> clippedMasks,
            int gridWidth, int gridHeight, CancellationToken cancellationToken)
        {
            int width = source.Width;
            int height = source.Height;
            int pixelCount = width * height;
            GrayFeatureResult feature = GrayFeatureEnhancer.Analyze(source, localMaskRects, cancellationToken);
            if (feature == null || feature.Feature == null || feature.HeightMap == null
                || feature.Width <= 0 || feature.Height <= 0
                || feature.Feature.Length < feature.Width * feature.Height
                || feature.HeightMap.Length < feature.Width * feature.Height)
                return CreateEmpty(floatGray, byteGray, source.Row0, source.Col0, width, height, 0,
                    clippedMasks.ToArray());

            int featureWidth = feature.Width;
            int featureHeight = feature.Height;
            int gridCount = gridWidth * gridHeight;
            double[] cellValues = new double[gridCount];
            bool[,] maskedGrid = new bool[gridHeight, gridWidth];
            double maxPositive = 0;
            double maxNegative = 0;
            int maskedPixelCount = CountMaskedPixels(localMasks);
            int invalidPixelCount = feature.InvalidPixelCount;
            int maxCellWidth = (featureWidth + gridWidth - 1) / gridWidth + 1;
            int maxCellHeight = (featureHeight + gridHeight - 1) / gridHeight + 1;
            int cellBufferLength = Math.Max(1, maxCellWidth * maxCellHeight);
            float[] featureMap = feature.Feature;
            float[] heightMap = feature.HeightMap;
            bool[] outputValidMap = feature.OutputValid;
            double[] rowMaxPositive = new double[gridHeight];
            double[] rowMaxNegative = new double[gridHeight];
            int[] rowMaskedCells = new int[gridHeight];

            // 网格聚合按行并行：并行度按网格总格数动态缩放，小网格自动退回串行
            ParallelWork.RunByWork(gridHeight, gridCount, 1024, cancellationToken, gy =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                float[] cellMagBuffer = new float[cellBufferLength];
                double localMaxPositive = 0;
                double localMaxNegative = 0;
                int localMaskedCells = 0;
                int rStart = gy * height / gridHeight;
                int rEnd = (gy + 1) * height / gridHeight;
                if (rEnd <= rStart) rEnd = Math.Min(height, rStart + 1);
                int frStart = gy * featureHeight / gridHeight;
                int frEnd = (gy + 1) * featureHeight / gridHeight;
                if (frEnd <= frStart) frEnd = Math.Min(featureHeight, frStart + 1);
                if (frStart >= featureHeight) frStart = featureHeight - 1;
                if (frEnd > featureHeight) frEnd = featureHeight;
                for (int gx = 0; gx < gridWidth; gx++)
                {
                    int cStart = gx * width / gridWidth;
                    int cEnd = (gx + 1) * width / gridWidth;
                    if (cEnd <= cStart) cEnd = Math.Min(width, cStart + 1);
                    int fcStart = gx * featureWidth / gridWidth;
                    int fcEnd = (gx + 1) * featureWidth / gridWidth;
                    if (fcEnd <= fcStart) fcEnd = Math.Min(featureWidth, fcStart + 1);
                    if (fcStart >= featureWidth) fcStart = featureWidth - 1;
                    if (fcEnd > featureWidth) fcEnd = featureWidth;

                    bool cellMasked = false;
                    if (localMasks.Count > 0)
                    {
                        for (int m = 0; m < localMasks.Count; m++)
                        {
                            LocalMask mask = localMasks[m];
                            if (mask.R1 < rEnd && mask.R2 >= rStart && mask.C1 < cEnd && mask.C2 >= cStart)
                            {
                                cellMasked = true;
                                break;
                            }
                        }
                    }

                    int cellIndex = gy * gridWidth + gx;
                    if (cellMasked)
                    {
                        maskedGrid[gy, gx] = true;
                        localMaskedCells++;
                        cellValues[cellIndex] = 0;
                        continue;
                    }

                    int nz = 0;
                    double maxAbs = 0;
                    double maxSigned = 0;
                    double cellRawPos = 0;
                    double cellRawNeg = 0;
                    bool cellHasInvalid = false;
                    int cellBufferLimit = cellMagBuffer.Length;
                    for (int r = frStart; r < frEnd; r++)
                    {
                        int rowOffset = r * featureWidth;
                        for (int c = fcStart; c < fcEnd; c++)
                        {
                            int featureIndex = rowOffset + c;
                            if (outputValidMap != null && featureIndex < outputValidMap.Length
                                && !outputValidMap[featureIndex])
                            {
                                cellHasInvalid = true;
                                continue;
                            }
                            double rawValue = featureMap[featureIndex];
                            if (!double.IsNaN(rawValue) && !double.IsInfinity(rawValue))
                            {
                                if (rawValue > cellRawPos) cellRawPos = rawValue;
                                else if (rawValue < 0 && -rawValue > cellRawNeg) cellRawNeg = -rawValue;
                            }
                            double value = heightMap[featureIndex];
                            if (double.IsNaN(value) || double.IsInfinity(value)) continue;
                            double abs = Math.Abs(value);
                            if (abs > 0 && nz < cellBufferLimit)
                            {
                                cellMagBuffer[nz++] = (float)abs;
                                if (abs > maxAbs)
                                {
                                    maxAbs = abs;
                                    maxSigned = value;
                                }
                            }
                        }
                    }
                    if (cellHasInvalid)
                    {
                        maskedGrid[gy, gx] = true;
                        localMaskedCells++;
                        cellValues[cellIndex] = 0;
                        continue;
                    }
                    if (nz == 0)
                    {
                        cellValues[cellIndex] = 0;
                        continue;
                    }
                    if (cellRawPos > localMaxPositive) localMaxPositive = cellRawPos;
                    if (cellRawNeg > localMaxNegative) localMaxNegative = cellRawNeg;
                    Array.Sort(cellMagBuffer, 0, nz);
                    int topCount = Math.Max(1, (nz + 3) / 4);
                    double sum = 0;
                    for (int i = nz - topCount; i < nz; i++) sum += cellMagBuffer[i];
                    double magnitude = sum / topCount;
                    double signedValue = maxSigned >= 0 ? magnitude : -magnitude;
                    cellValues[cellIndex] = signedValue;
                }
                rowMaxPositive[gy] = localMaxPositive;
                rowMaxNegative[gy] = localMaxNegative;
                rowMaskedCells[gy] = localMaskedCells;
            });
            int maskedCellCount = 0;
            for (int gy = 0; gy < gridHeight; gy++)
            {
                if (rowMaxPositive[gy] > maxPositive) maxPositive = rowMaxPositive[gy];
                if (rowMaxNegative[gy] > maxNegative) maxNegative = rowMaxNegative[gy];
                maskedCellCount += rowMaskedCells[gy];
            }

            int ignoredCount = Math.Min(pixelCount, maskedPixelCount + invalidPixelCount);
            int validCount = pixelCount - ignoredCount;
            int unmaskedCellCount = gridCount - maskedCellCount;
            if (unmaskedCellCount <= 0 || validCount <= 0)
                return CreateEmpty(floatGray, byteGray, source.Row0, source.Col0, width, height,
                    ignoredCount, clippedMasks.ToArray());

            float[,] heights = new float[gridHeight, gridWidth];
            bool anyNonZero = false;
            for (int gy = 0; gy < gridHeight; gy++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int gx = 0; gx < gridWidth; gx++)
                {
                    if (maskedGrid[gy, gx])
                    {
                        heights[gy, gx] = 0;
                        continue;
                    }
                    double z = cellValues[gy * gridWidth + gx];
                    if (z > 1) z = 1;
                    if (z < -1) z = -1;
                    heights[gy, gx] = (float)z;
                    if (Math.Abs(z) > 1e-9) anyNonZero = true;
                }
            }

            GrayLocalField localField = feature.LocalField;
            return new GraySurfaceData
            {
                GridWidth = gridWidth,
                GridHeight = gridHeight,
                SourceRow0 = source.Row0,
                SourceCol0 = source.Col0,
                SourceWidth = width,
                SourceHeight = height,
                Heights = heights,
                Masked = maskedGrid,
                SourceGray = floatGray,
                SourceGrayBytes = byteGray,
                SourceFeature = featureMap,
                SourceFeatureHeight = heightMap,
                FeatureValid = feature.OutputValid,
                FeatureLocalField = localField,
                FeatureWidth = featureWidth,
                FeatureHeight = featureHeight,
                SourceEnhancedGray = feature.EnhancedGray,
                EnhancedWidth = featureWidth,
                EnhancedHeight = featureHeight,
                MaskRects = clippedMasks.ToArray(),
                MaxPositiveExcess = maxPositive,
                MaxNegativeExcess = maxNegative,
                ValidPixelCount = validCount,
                MaskedPixelCount = ignoredCount,
                IsEmpty = false,
                IsFlat = !anyNonZero,
                FeatureDeadbandLow = localField != null ? localField.DeadbandLowMedian : feature.DeadbandLow,
                FeatureDeadbandLowMin = localField != null ? localField.DeadbandLowMin : feature.DeadbandLow,
                FeatureDeadbandLowMax = localField != null ? localField.DeadbandLowMax : feature.DeadbandLow,
                FeatureDeadbandHigh = localField != null ? localField.DeadbandHighMedian : feature.DeadbandHigh,
                FeatureDeadbandHighMin = localField != null ? localField.DeadbandHighMin : feature.DeadbandHigh,
                FeatureDeadbandHighMax = localField != null ? localField.DeadbandHighMax : feature.DeadbandHigh,
                FeatureEdgeGate = localField != null ? localField.EdgeGateMedian : feature.EdgeGate,
                FeatureEdgeGateMin = localField != null ? localField.EdgeGateMin : feature.EdgeGate,
                FeatureEdgeGateMax = localField != null ? localField.EdgeGateMax : feature.EdgeGate,
                FeatureNoiseSigma = localField != null ? localField.SigmaMedian : feature.NoiseSigma
            };
        }

        /// <summary>用坐标压缩法计算 ROI 局部屏蔽矩形并集覆盖的像素数。</summary>
        private static int CountMaskedPixels(List<LocalMask> masks)
        {
            if (masks == null || masks.Count == 0) return 0;
            List<int> rowEdges = new List<int>();
            List<int> colEdges = new List<int>();
            for (int i = 0; i < masks.Count; i++)
            {
                LocalMask mask = masks[i];
                rowEdges.Add(mask.R1);
                rowEdges.Add(mask.R2 + 1);
                colEdges.Add(mask.C1);
                colEdges.Add(mask.C2 + 1);
            }
            rowEdges.Sort();
            colEdges.Sort();
            long total = 0;
            for (int r = 0; r < rowEdges.Count - 1; r++)
            {
                int r0 = rowEdges[r];
                int r1 = rowEdges[r + 1];
                if (r1 <= r0) continue;
                for (int c = 0; c < colEdges.Count - 1; c++)
                {
                    int c0 = colEdges[c];
                    int c1 = colEdges[c + 1];
                    if (c1 <= c0) continue;
                    bool covered = false;
                    for (int m = 0; m < masks.Count; m++)
                    {
                        LocalMask mask = masks[m];
                        if (mask.R1 <= r0 && mask.R2 >= r1 - 1 && mask.C1 <= c0 && mask.C2 >= c1 - 1)
                        {
                            covered = true;
                            break;
                        }
                    }
                    if (covered) total += (long)(r1 - r0) * (c1 - c0);
                }
            }
            return total > int.MaxValue ? int.MaxValue : (int)total;
        }

        private static GraySurfaceData CreateEmpty(float[] sourceGray, byte[] sourceGrayBytes,
            int row0, int col0, int width, int height, int maskedCount, RoiRect[] maskRects)
        {
            return new GraySurfaceData
            {
                GridWidth = 0,
                GridHeight = 0,
                SourceRow0 = row0,
                SourceCol0 = col0,
                SourceWidth = width,
                SourceHeight = height,
                Heights = new float[0, 0],
                Masked = new bool[0, 0],
                SourceGray = sourceGray,
                SourceGrayBytes = sourceGrayBytes,
                MaskRects = maskRects ?? new RoiRect[0],
                MaxPositiveExcess = 0,
                MaxNegativeExcess = 0,
                ValidPixelCount = 0,
                MaskedPixelCount = maskedCount,
                IsEmpty = true,
                IsFlat = true
            };
        }

        private static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        private static int RoundPixel(double value)
        {
            // 极端坐标先限幅再取整，避免 double 转 int 溢出成未定义值
            if (value <= int.MinValue) return int.MinValue + 1;
            if (value >= int.MaxValue) return int.MaxValue;
            return (int)Math.Round(value, MidpointRounding.AwayFromZero);
        }
    }
}
