using Frame_Core.pluginParams;
using FrameCommunity.公共类;
using HalconDotNet;
using Plugin.EdgeDetection.Models;
using System.Collections.Generic;


namespace Plugin.EdgeDetection.Core
{

    public static class EdgeDetectionParamsMapper
    {
        public static EdgeDetectionParams ToRuntime(ParamsEdgeDetection source)
        {
            EdgeDetectionParams target = new EdgeDetectionParams();
            if (source == null) return target;

            target.InputImage = source.ho_Image;
            target.DetectMode = source.m_nDetectMode == 0 ? DetectRangeMode.Global : DetectRangeMode.LocalRoi;
            target.m_bIsEnable = source.m_bIsEnable;
            target.EnableLocalRoi = source.m_bUseLocalRoi1 || source.m_bUseLocalRoi2;
            target.EnableMaskRoi = source.m_bUseMaskRoi;
            target.ShowViewRoi = source.m_bShowViewRoi;
            target.EnablePositionFollow = source.m_bUsePositionFollow;
            target.LocalRoi1 = new RoiParam
            {
                Index = 1,
                Enabled = source.m_bUseLocalRoi1,
                Name = "LocalRoi1",
                Shape = RoiShapeType.Rectangle1,
                Row1 = source.m_fLocalRoi1Row1,
                Col1 = source.m_fLocalRoi1Col1,
                Row2 = source.m_fLocalRoi1Row2,
                Col2 = source.m_fLocalRoi1Col2,
                TopOffsetRow = source.TopOffsetRow1,
                BottomOffsetRow = source.BottomOffsetRow1,
                LeftOffsetCol = source.LeftOffsetCol1,
                RightOffsetCol = source.RightOffsetCol1
            };
            target.LocalRoi2 = new RoiParam
            {
                Index = 2,
                Enabled = source.m_bUseLocalRoi2,
                Name = "LocalRoi2",
                Shape = RoiShapeType.Rectangle1,
                Row1 = source.m_fLocalRoi2Row1,
                Col1 = source.m_fLocalRoi2Col1,
                Row2 = source.m_fLocalRoi2Row2,
                Col2 = source.m_fLocalRoi2Col2,
                TopOffsetRow = source.TopOffsetRow2,
                BottomOffsetRow = source.BottomOffsetRow2,
                LeftOffsetCol = source.LeftOffsetCol2,
                RightOffsetCol = source.RightOffsetCol2
            };
           
            target.ThresholdMin = source.m_fThresholdMin;
            target.ThresholdMax = source.m_fThresholdMax;
            target.MorphMode = (MorphMode)source.m_nMorphMode;
            target.MorphRadius = source.m_fMorphRadius;
            target.SortFeature = (SortFeature)source.m_nSortFeature;
            target.SortDirection = (SortDirection)source.m_nSortDirection;
            target.BaseRow = source.m_fBaseRow;
            target.BaseCol = source.m_fBaseCol;
            target.BaseAngle = source.m_fBaseAngle;
            target.CurrentRow = source.m_fCurrentRow;
            target.CurrentCol = source.m_fCurrentCol;
            target.CurrentAngle = source.m_fCurrentAngle;

            target.MaskRois = new List<RoiParam>();
            if (source.m_lMaskRoiParams != null)
            {
                foreach (EdgeMaskRoiParam item in source.m_lMaskRoiParams)
                {
                    if (item == null) continue;
                    target.MaskRois.Add(ToRuntime(item));
                }
            }

            target.Filters = new List<FilterRuleParam>();
            if (source.m_lFilterRules != null)
            {
                foreach (EdgeFilterRuleParam item in source.m_lFilterRules)
                {
                    if (item == null) continue;
                    target.Filters.Add(new FilterRuleParam
                    {
                        Enabled = item.m_bIsEnable,
                        Feature = item.m_strFeature,
                        Min = item.m_fMin,
                        Max = item.m_fMax,
                        Operation = item.m_strOperation
                    });
                }
            }

            return target;
        }

        public static void ApplyToFrame(EdgeDetectionParams source, ParamsEdgeDetection target)
        {
            if (source == null || target == null) return;

            target.m_nDetectMode = source.DetectMode == DetectRangeMode.Global ? 0 : 1;
            target.m_bIsEnable = source.m_bIsEnable;
            target.m_bUseLocalRoi1 = source.LocalRoi1.Enabled;
            target.m_bUseLocalRoi2 = source.LocalRoi2.Enabled;
            target.m_bUseMaskRoi = source.EnableMaskRoi;
            target.m_bShowViewRoi = source.ShowViewRoi;
            target.m_bUsePositionFollow = source.EnablePositionFollow;
            target.m_fLocalRoi1Row1 = source.LocalRoi1.Row1;
            target.m_fLocalRoi1Col1 = source.LocalRoi1.Col1;
            target.m_fLocalRoi1Row2 = source.LocalRoi1.Row2;
            target.m_fLocalRoi1Col2 = source.LocalRoi1.Col2;
            target.TopOffsetRow1 = source.LocalRoi1.TopOffsetRow;
            target.BottomOffsetRow1 = source.LocalRoi1.BottomOffsetRow;
            target.LeftOffsetCol1 = source.LocalRoi1.LeftOffsetCol;
            target.RightOffsetCol1 = source.LocalRoi1.RightOffsetCol;
            target.m_fLocalRoi2Row1 = source.LocalRoi2.Row1;
            target.m_fLocalRoi2Col1 = source.LocalRoi2.Col1;
            target.m_fLocalRoi2Row2 = source.LocalRoi2.Row2;
            target.m_fLocalRoi2Col2 = source.LocalRoi2.Col2;
            target.TopOffsetRow2 = source.LocalRoi2.TopOffsetRow;
            target.BottomOffsetRow2 = source.LocalRoi2.BottomOffsetRow;
            target.LeftOffsetCol2 = source.LocalRoi2.LeftOffsetCol;
            target.RightOffsetCol2 = source.LocalRoi2.RightOffsetCol;

            target.m_fThresholdMin = source.ThresholdMin;
            target.m_fThresholdMax = source.ThresholdMax;
            target.m_nMorphMode = (int)source.MorphMode;
            target.m_fMorphRadius = source.MorphRadius;
            target.m_nSortFeature = (int)source.SortFeature;
            target.m_nSortDirection = (int)source.SortDirection;
            target.m_fBaseRow = source.BaseRow;
            target.m_fBaseCol = source.BaseCol;
            target.m_fBaseAngle = source.BaseAngle;
            target.m_fCurrentRow = source.CurrentRow;
            target.m_fCurrentCol = source.CurrentCol;
            target.m_fCurrentAngle = source.CurrentAngle;

            target.m_lMaskRoiParams.Clear();
            foreach (RoiParam item in source.MaskRois)
            {
                target.m_lMaskRoiParams.Add(ToFrame(item));
            }

            target.m_lFilterRules.Clear();
            foreach (FilterRuleParam item in source.Filters)
            {
                target.m_lFilterRules.Add(new EdgeFilterRuleParam
                {
                    m_bIsEnable = item.Enabled,
                    m_strFeature = item.Feature,
                    m_fMin = item.Min,
                    m_fMax = item.Max,
                    m_strOperation = item.Operation
                });
            }
        }

        public static void ApplyResult(EdgeDetectionResult result, ParamsEdgeDetection target)
        {
            if (target == null) return;

            ReleaseOutputHObjects(target);
            target.m_lOutRegionResults = new List<EdgeRegionResultParam>();
            target.m_bRunSuccess = result != null && result.Success;
            target.m_bIsFind = result != null && result.Regions.Count > 0;
            target.m_nRegionCount = result == null ? 0 : result.Regions.Count;
            target.m_fElapsedMs = result == null ? 0 : result.ElapsedMs;
            target.m_strRunMessage = result == null ? "Not run" : result.Message;

            if (result == null) return;

            if (result.ThresholdRegions != null && result.ThresholdRegions.IsInitialized())
            {
                target.m_ho_OutRegion = result.ThresholdRegions.CopyObj(1, -1);
            }

            if (result.ResultRegions != null && result.ResultRegions.IsInitialized())
            {
                target.m_ho_OutSelectedRegion = result.ResultRegions.CopyObj(1, -1);
            }

            if (result.LocalRoiRegion != null && result.LocalRoiRegion.IsInitialized())
            {
                target.m_ho_OutLocalRoiRegion = result.LocalRoiRegion.CopyObj(1, -1);
            }
     

            if (result.MaskRoiRegion != null && result.MaskRoiRegion.IsInitialized())
            {
                target.m_ho_OutMaskRoiRegion = result.MaskRoiRegion.CopyObj(1, -1);
            }

            foreach (BlobRegionFeature item in result.Regions)
            {
             
                target.m_lOutRegionResults.Add(new EdgeRegionResultParam
                {
                    m_nIndex = item.Index,
                    m_nDefectKind = item.DefectKind,
                    m_fArea = item.Area,
                    m_fCenterRow = item.Row,
                    m_fCenterCol = item.Col,
                    m_fRect2Row = item.Rect2Row,
                    m_fRect2Col = item.Rect2Col,
                    m_fRa = item.Ra,
                    m_fRb = item.Rb,
                    m_fLength1 = item.Length1,
                    m_fLength2 = item.Length2,
                    m_fAspectRatio = item.Ratio,
                    m_fPhi = item.Phi,
                    m_fAngleDeg = item.AngleDeg,
                    m_fCircularity = item.Circularity,
                    m_fRectangularity = item.Rectangularity,
                    m_fMeanGray = item.MeanGray,
                    m_fDeviationGray = item.DeviationGray,
                    m_fMinGray = item.MinGray,
                    m_fMaxGray = item.MaxGray
                });
            }
        }

        /// <summary>
        /// 释放边缘检测插件写入 ParamsEdgeDetection 的输出 HObject。
        /// 注意：不释放 target.ho_Image，输入图像由流程或上游模块管理。
        /// </summary>
        public static void ReleaseOutputHObjects(ParamsEdgeDetection target)
        {
            if (target == null) return;

            target.m_ho_OutRegion?.Dispose();
            target.m_ho_OutRegion = null;

            target.m_ho_OutSelectedRegion?.Dispose();
            target.m_ho_OutSelectedRegion = null;

            target.m_ho_OutLocalRoiRegion?.Dispose();
            target.m_ho_OutLocalRoiRegion = null;

            target.m_ho_OutMaskRoiRegion?.Dispose();
            target.m_ho_OutMaskRoiRegion = null;

      


            target.m_lOutRegionResults.Clear();

        }
        private static RoiParam ToRuntime(EdgeMaskRoiParam item)
        {
            return new RoiParam
            {
                Enabled = item.m_bIsEnable,
                Index = item.m_nDisplayNo,
                Name = item.m_strRoiName,
                Shape = (RoiShapeType)item.m_nRoiShape,
                Row1 = item.m_fRow1,
                Col1 = item.m_fCol1,
                Row2 = item.m_fRow2,
                Col2 = item.m_fCol2,
                CenterRow = item.m_fCenterRow,
                CenterCol = item.m_fCenterCol,
                Angle = item.m_fAngle,
                Length1 = item.m_fLength1,
                Length2 = item.m_fLength2,
                Radius = item.m_fRadius
            };
        }

        private static EdgeMaskRoiParam ToFrame(RoiParam item)
        {
            return new EdgeMaskRoiParam
            {
                m_bIsEnable = item.Enabled,
                m_nDisplayNo = item.Index,
                m_strRoiName = item.Name,
                m_nRoiShape = (int)item.Shape,
                m_fRow1 = item.Row1,
                m_fCol1 = item.Col1,
                m_fRow2 = item.Row2,
                m_fCol2 = item.Col2,
                m_fCenterRow = item.CenterRow,
                m_fCenterCol = item.CenterCol,
                m_fAngle = item.Angle,
                m_fLength1 = item.Length1,
                m_fLength2 = item.Length2,
                m_fRadius = item.Radius
            };
        }
    }
}
