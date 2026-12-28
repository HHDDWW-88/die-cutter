using Plugin.EdgeDetection.Models;
using HalconDotNet;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Frame_Core.pluginParams;
using static FrameCommunity.公共类.EnumToltal;
using FrameCommunity.公共类;
namespace Plugin.EdgeDetection.Core
{
    public interface IEdgeDetectionEngine
    {
        EdgeDetectionResult Run(HObject image, EdgeDetectionParams parameters);
    }

    public sealed class EdgeDetectionEngine : IEdgeDetectionEngine
    {
        /// <summary>
        /// 候选数量硬上限：超过后不再逐区域提取特征，直接输出合并缺陷区域，避免碎渣连通域暴涨拖垮节拍。
        /// 对标涂布缺陷检测的候选超限兜底策略。
        /// </summary>
        private const int MaxCandidateCount = 800;

        public EdgeDetectionResult Run(HObject image, EdgeDetectionParams parameters)
        {
            EdgeDetectionResult result = new EdgeDetectionResult();
            Stopwatch watch = Stopwatch.StartNew();

            HObject gray = null;
            HObject domain = null;
            HObject reduced = null;
            HObject lowRegion = null;
            HObject highRegion = null;
            HObject unionRegion = null;
            HObject masked = null;
            HObject morph = null;
            HObject connected = null;
            HObject selected = null;
            HObject sorted = null;

            try
            {
                if (image == null || !image.IsInitialized())
                {
                    result.Success = false;
                    result.Message = "Input image is empty.";
                    return result;
                }

                parameters = parameters ?? new EdgeDetectionParams();
                NormalizeThreshold(parameters);
                EdgeDetectionFollowTransformer transformer = new EdgeDetectionFollowTransformer(parameters);

                HOperatorSet.CountChannels(image, out HTuple channels);
                if (channels.I > 1) HOperatorSet.Rgb1ToGray(image, out gray);
                else gray = image.CopyObj(1, -1);

                List<RoiParam> enabledLocalRois = null;
                if (parameters.DetectMode == DetectRangeMode.LocalRoi && parameters.EnableLocalRoi)
                {
                    enabledLocalRois = new List<RoiParam>();
                    if (parameters.LocalRoi1 != null && parameters.LocalRoi1.Enabled) enabledLocalRois.Add(parameters.LocalRoi1);
                    if (parameters.LocalRoi2 != null && parameters.LocalRoi2.Enabled) enabledLocalRois.Add(parameters.LocalRoi2);
                }

                if (enabledLocalRois != null && enabledLocalRois.Count > 0)
                {
                    domain = BuildDomain(enabledLocalRois, transformer);
                    result.LocalRoiRegion = domain.CopyObj(1, -1);
                    HOperatorSet.ReduceDomain(gray, domain, out reduced);
                }
                else
                {
                    reduced = gray.CopyObj(1, -1);
                }

                // 正常区间 [ThresholdMin, ThresholdMax]：
                // 灰度 < Min 为低段（候选破损 Damage），灰度 > Max 为高段（候选漏箔 Bare），区间内正常。
                double normalMin = parameters.ThresholdMin;
                double normalMax = parameters.ThresholdMax;

                // 两次阈值分割出低段、高段；Halcon threshold 两端闭区间，边界值不属于异常段
                if (normalMin > 0)
                    HOperatorSet.Threshold(reduced, out lowRegion, 0, normalMin - 1);
                else
                    HOperatorSet.GenEmptyRegion(out lowRegion);
                if (normalMax < 255)
                    HOperatorSet.Threshold(reduced, out highRegion, normalMax + 1, 255);
                else
                    HOperatorSet.GenEmptyRegion(out highRegion);

                // 亮暗先合并：后续屏蔽、形态学、连通、过滤、排序、特征提取只做一次（对标涂布缺陷检测流水线）。
                HOperatorSet.Union2(lowRegion, highRegion, out unionRegion);
                result.ThresholdRegions = unionRegion.CopyObj(1, -1);

                ApplyMaskRois(unionRegion, parameters, transformer, out masked, out HObject unionMask);
                result.MaskRoiRegion = unionMask;
                unionMask = null;

                ApplyMorphology(masked, parameters, out morph);
                if (RegionArea(morph) <= 0)
                {
                    // 正常区间内没有异常像素时 threshold/connection 会留下空区域对象，
                    // 面积过滤下限为 0 时会误当成缺陷输出，这里直接作为无缺陷返回。
                    result.Success = true;
                    result.Message = "No region passed filters.";
                    return result;
                }

                HOperatorSet.Connection(morph, out connected);

                // 过滤条件逐条筛选；面积类规则建议排在最前，先砍掉碎渣连通域。
                selected = connected.CopyObj(1, -1);
                foreach (FilterRuleParam filter in parameters.Filters)
                {
                    if (filter == null || !filter.Enabled) continue;
                    HObject temp = null;
                    HOperatorSet.SelectShape(selected, out temp, filter.Feature, filter.Operation, filter.Min, filter.Max);
                    selected.Dispose();
                    selected = temp;
                }

                if (RegionArea(selected) <= 0)
                {
                    result.Success = true;
                    result.Message = "No region passed filters.";
                    return result;
                }

                HOperatorSet.CountObj(selected, out HTuple selCount);

                // 候选数量兜底：超限不再逐区域算特征，合并成单个区域并补一条特征，
                // 保证下游拿到 1 个有效结果而不是空列表静默判 OK。
                if (selCount.I > MaxCandidateCount)
                {
                    HObject merged = null;
                    try
                    {
                        HOperatorSet.Union1(selected, out merged);
                    }
                    catch
                    {
                        merged?.Dispose();
                        merged = selected.CopyObj(1, -1);
                    }
                    result.ResultRegions = merged;
                    FillFeatures(result.ResultRegions, gray, lowRegion, highRegion, result.Regions);
                    for (int reIdx = 0; reIdx < result.Regions.Count; reIdx++)
                        result.Regions[reIdx].Index = reIdx + 1;
                    result.Success = true;
                    result.Message = $"候选数量超限({selCount.I}>{MaxCandidateCount})，已合并为单区域输出";
                    return result;
                }

                ApplyRegionSort(selected, parameters, out sorted);

                // 类别在特征提取阶段按“与低段/高段交集面积”判定，避免双侧各跑一遍连通与排序。
                FillFeatures(sorted, gray, lowRegion, highRegion, result.Regions);

                // 两类结果统一编号：ResultRegions 与列表顺序一一对应。
                for (int reIdx = 0; reIdx < result.Regions.Count; reIdx++)
                {
                    result.Regions[reIdx].Index = reIdx + 1;
                }

                result.ResultRegions = sorted.CopyObj(1, -1);
                result.Success = true;
                result.Message = result.Regions.Count > 0 ? "OK" : "No region passed filters.";
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = ex.Message;
                return result;
            }
            finally
            {
                watch.Stop();
                result.ElapsedMs = watch.ElapsedMilliseconds;
                gray?.Dispose();
                domain?.Dispose();
                reduced?.Dispose();
                lowRegion?.Dispose();
                highRegion?.Dispose();
                unionRegion?.Dispose();
                masked?.Dispose();
                morph?.Dispose();
                connected?.Dispose();
                selected?.Dispose();
                sorted?.Dispose();
            }
        }

        private static HObject BuildDomain(List<RoiParam> enabledLocalRois, EdgeDetectionFollowTransformer transformer)
        {
            HObject domain = null;
            foreach (RoiParam raw in enabledLocalRois)
            {
                RoiParam roi = transformer.TransformLocalRect(raw);

                HObject rect = null;
                HObject concat = null;
                HOperatorSet.GenRectangle1(out rect, roi.Row1, roi.Col1, roi.Row2, roi.Col2);
                if (domain == null)
                {
                    domain = rect;
                }
                else
                {
                    HOperatorSet.Union2(domain, rect, out concat);
                    domain.Dispose();
                    domain = concat;
                    concat = null;
                    rect.Dispose();
                }
            }
            return domain;
        }

        private static void NormalizeThreshold(EdgeDetectionParams p)
        {
            if (p.ThresholdMax < p.ThresholdMin)
            {
                double t = p.ThresholdMin;
                p.ThresholdMin = p.ThresholdMax;
                p.ThresholdMax = t;
            }
            p.ThresholdMin = Math.Max(0, Math.Min(255, p.ThresholdMin));
            p.ThresholdMax = Math.Max(0, Math.Min(255, p.ThresholdMax));
        }

        private static void ApplyMaskRois(HObject source, EdgeDetectionParams p, EdgeDetectionFollowTransformer transformer, out HObject output, out HObject unionMaskOutput)
        {
            output = source.CopyObj(1, -1);
            unionMaskOutput = null;
            if (!p.EnableMaskRoi || p.MaskRois == null) return;

            HObject unionMask = null;
            foreach (RoiParam roiParam in p.MaskRois)
            {
                if (roiParam == null || !roiParam.Enabled) continue;
                HObject mask = null;
                HObject concat = null;
                try
                {
                    RoiParam roi = transformer.TransformRoi(roiParam);
                    CreateRoiRegion(roi, out mask);
                    if (unionMask == null)
                    {
                        unionMask = mask.CopyObj(1, -1);
                    }
                    else
                    {
                        HOperatorSet.Union2(unionMask, mask, out concat);
                        unionMask.Dispose();
                        unionMask = concat;
                        concat = null;
                    }
                }
                finally
                {
                    mask?.Dispose();
                    concat?.Dispose();
                }
            }

            if (unionMask == null) return;
            unionMaskOutput = unionMask.CopyObj(1, -1);

            HObject diff = null;
            try
            {
                HOperatorSet.Difference(output, unionMask, out diff);
                output.Dispose();
                output = diff;
                diff = null;
            }
            finally
            {
                unionMask.Dispose();
                diff?.Dispose();
            }
        }

        private static void CreateRoiRegion(RoiParam roi, out HObject region)
        {
            switch (roi.Shape)
            {
                case RoiShapeType.Rectangle2:
                    HOperatorSet.GenRectangle2(out region, roi.CenterRow, roi.CenterCol, roi.Angle, roi.Length1, roi.Length2);
                    break;
                case RoiShapeType.Circle:
                    HOperatorSet.GenCircle(out region, roi.CenterRow, roi.CenterCol, roi.Radius);
                    break;
                default:
                    HOperatorSet.GenRectangle1(out region, roi.Row1, roi.Col1, roi.Row2, roi.Col2);
                    break;
            }
        }

        private static void ApplyMorphology(HObject source, EdgeDetectionParams p, out HObject output)
        {
            HObject temp = null;
            double radius = Math.Max(0.1, p.MorphRadius);
            try
            {
                switch (p.MorphMode)
                {
                    case MorphMode.Open:
                        HOperatorSet.OpeningCircle(source, out output, radius);
                        break;
                    case MorphMode.Close:
                        HOperatorSet.ClosingCircle(source, out output, radius);
                        break;
                    case MorphMode.FillUp:
                        HOperatorSet.FillUp(source, out output);
                        break;
                    case MorphMode.OpenClose:
                        HOperatorSet.OpeningCircle(source, out temp, radius);
                        HOperatorSet.ClosingCircle(temp, out output, radius);
                        break;
                    case MorphMode.CloseOpen:
                        HOperatorSet.ClosingCircle(source, out temp, radius);
                        HOperatorSet.OpeningCircle(temp, out output, radius);
                        break;
                    default:
                        output = source.CopyObj(1, -1);
                        break;
                }
            }
            finally
            {
                temp?.Dispose();
            }
        }

        private static void ApplyRegionSort(HObject source, EdgeDetectionParams p, out HObject output)
        {
            HOperatorSet.CountObj(source, out HTuple count);
            if (count.I <= 1)
            {
                output = source.CopyObj(1, -1);
                return;
            }

            List<SortItem> items = new List<SortItem>();
            for (int i = 1; i <= count.I; i++)
            {
                HObject one = null;
                try
                {
                    HOperatorSet.SelectObj(source, out one, i);
                    HOperatorSet.AreaCenter(one, out HTuple area, out HTuple row, out HTuple col);
                    double key = area.D;
                    if (p.SortFeature == SortFeature.Row) key = row.D;
                    if (p.SortFeature == SortFeature.Column) key = col.D;
                    items.Add(new SortItem { Index = i, Key = key });
                }
                finally
                {
                    one?.Dispose();
                }
            }

            bool desc = p.SortDirection == SortDirection.Desc;
            items.Sort((a, b) => desc ? b.Key.CompareTo(a.Key) : a.Key.CompareTo(b.Key));
            output = null;
            foreach (SortItem item in items)
            {
                HObject one = null;
                HObject concat = null;
                try
                {
                    HOperatorSet.SelectObj(source, out one, item.Index);
                    if (output == null) output = one.CopyObj(1, -1);
                    else
                    {
                        HOperatorSet.ConcatObj(output, one, out concat);
                        output.Dispose();
                        output = concat;
                        concat = null;
                    }
                }
                finally
                {
                    one?.Dispose();
                    concat?.Dispose();
                }
            }
            if (output == null) output = source.CopyObj(1, -1);
        }

        private static void FillFeatures(HObject regions, HObject gray, HObject lowRegion, HObject highRegion, List<BlobRegionFeature> result)
        {
            HOperatorSet.CountObj(regions, out HTuple count);
            for (int i = 1; i <= count.I; i++)
            {
                HObject one = null;
                HObject oneLow = null;
                HObject oneHigh = null;
                try
                {
                    HOperatorSet.SelectObj(regions, out one, i);
                    HOperatorSet.AreaCenter(one, out HTuple area, out HTuple row, out HTuple col);
                    HOperatorSet.Intensity(one, gray, out HTuple mean, out HTuple deviation);
                    HOperatorSet.Circularity(one, out HTuple circularity);
                    HOperatorSet.Rectangularity(one, out HTuple rectangularity);
                    HOperatorSet.SmallestRectangle2(one, out HTuple rectRow, out HTuple rectCol, out HTuple phi, out HTuple length1, out HTuple length2);
                    HOperatorSet.EllipticAxis(one, out HTuple ra, out HTuple rb, out HTuple phiAxis);

                    // 类别判定：与低段/高段分别求交，交集面积大的一侧定类别。
                    HOperatorSet.Intersection(one, lowRegion, out oneLow);
                    HOperatorSet.Intersection(one, highRegion, out oneHigh);
                    double lowArea = RegionArea(oneLow);
                    double highArea = RegionArea(oneHigh);
                    DefectKind kind = highArea > lowArea ? DefectKind.Bare : DefectKind.Damage;

                    TryGetGrayMinMax(one, gray, out double minGray, out double maxGray);

                    double shortLen = Math.Min(length1.D, length2.D);
                    double longLen = Math.Max(length1.D, length2.D);
                    double ratio = shortLen <= 0 ? 0 : longLen / shortLen;
                    double phiValue = phiAxis.Length > 0 ? phiAxis.D : phi.D;

                    result.Add(new BlobRegionFeature
                    {
                        Index = i,
                        DefectKind = (int)kind,
                        Area = area.D,
                        Row = row.D,
                        Col = col.D,
                        Rect2Row = rectRow.D,
                        Rect2Col = rectCol.D,
                        Ra = ra.D,
                        Rb = rb.D,
                        Ratio = ratio,
                        MeanGray = mean.D,
                        DeviationGray = deviation.D,
                        MinGray = minGray,
                        MaxGray = maxGray,
                        Circularity = circularity.D,
                        Rectangularity = rectangularity.D,
                        Phi = phiValue,
                        AngleDeg = phiValue * 180.0 / Math.PI,
                        Length1 = length1.D,
                        Length2 = length2.D
                    });
                }
                finally
                {
                    one?.Dispose();
                    oneLow?.Dispose();
                    oneHigh?.Dispose();
                }
            }
        }

        /// <summary>计算区域总面积，空对象或异常时返回 0。</summary>
        private static double RegionArea(HObject region)
        {
            if (region == null || !region.IsInitialized()) return 0;
            try
            {
                HOperatorSet.AreaCenter(region, out HTuple area, out HTuple _, out HTuple __);
                return area.TupleLength() == 0 ? 0 : area.TupleSum().D;
            }
            catch
            {
                return 0;
            }
        }

        private static void TryGetGrayMinMax(HObject region, HObject gray, out double minGray, out double maxGray)
        {
            minGray = 0;
            maxGray = 0;
            try
            {
                HOperatorSet.GrayFeatures(region, gray, "min", out HTuple minValue);
                HOperatorSet.GrayFeatures(region, gray, "max", out HTuple maxValue);
                minGray = minValue.D;
                maxGray = maxValue.D;
            }
            catch
            {
                minGray = 0;
                maxGray = 0;
            }
        }

        private sealed class SortItem
        {
            public int Index;
            public double Key;
        }
    }
}
