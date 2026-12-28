using HalconDotNet;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Xml.Serialization;
using YYSD.UICore.Control;

namespace Frame_Core.pluginParams
{
    [Serializable]
    public class ParamsEdgeDetection : PluginParamsBase
    {
        [NonSerialized]
        [XmlIgnore]
        public HObject ho_Image;

        [ShowTextAttribute("判断是否启用")]
        [Description("判断是否启用")]
        public bool m_bIsEnable = false;

        [ShowTextAttribute("超时时间")]
        [Description("超时时间，单位ms")]
        public int m_nOverTime = 150;

        [ShowTextAttribute("检测模式")]
        [Description("0=全图检测，1=局部ROI检测")]
        public int m_nDetectMode = 1;

        [ShowTextAttribute("启用屏蔽ROI")]
        [Description("启用后扣除多个屏蔽ROI")]
        public bool m_bUseMaskRoi = false;

        [ShowTextAttribute("显示ViewROI")]
        [Description("是否显示ViewROI编辑框")]
        public bool m_bShowViewRoi = true;

        [ShowTextAttribute("启用位置跟随")]
        [Description("启用Base到Current的位置跟随")]
        public bool m_bUsePositionFollow = false;

        // ===== 检测区域 ROI1 =====
        [ShowTextAttribute("启用检测区域1")]
        [Description("启用后在检测区域1内做分析")]
        public bool m_bUseLocalRoi1 = true;

        public double m_fLocalRoi1Row1 = 1000;
        public double m_fLocalRoi1Col1 = 800;
        public double m_fLocalRoi1Row2 = 2600;
        public double m_fLocalRoi1Col2 = 3600;

        /// <summary>区域1 上偏移(Row)</summary>
        [Description("区域1 上偏移(Row)")]
        public double TopOffsetRow1 { get; set; } = 0;
        /// <summary>区域1 下偏移(Row)</summary>
        [Description("区域1 下偏移(Row)")]
        public double BottomOffsetRow1 { get; set; } = 0;
        /// <summary>区域1 左偏移(Col)</summary>
        [Description("区域1 左偏移(Col)")]
        public double LeftOffsetCol1 { get; set; } = 0;
        /// <summary>区域1 右偏移(Col)</summary>
        [Description("区域1 右偏移(Col)")]
        public double RightOffsetCol1 { get; set; } = 0;

        // ===== 检测区域 ROI2 =====
        [ShowTextAttribute("启用检测区域2")]
        [Description("启用后在检测区域2内做分析")]
        public bool m_bUseLocalRoi2 = false;

        public double m_fLocalRoi2Row1 = 1000;
        public double m_fLocalRoi2Col1 = 4000;
        public double m_fLocalRoi2Row2 = 2600;
        public double m_fLocalRoi2Col2 = 6800;

        /// <summary>区域2 上偏移(Row)</summary>
        [Description("区域2 上偏移(Row)")]
        public double TopOffsetRow2 { get; set; } = 0;
        /// <summary>区域2 下偏移(Row)</summary>
        [Description("区域2 下偏移(Row)")]
        public double BottomOffsetRow2 { get; set; } = 0;
        /// <summary>区域2 左偏移(Col)</summary>
        [Description("区域2 左偏移(Col)")]
        public double LeftOffsetCol2 { get; set; } = 0;
        /// <summary>区域2 右偏移(Col)</summary>
        [Description("区域2 右偏移(Col)")]
        public double RightOffsetCol2 { get; set; } = 0;

        public double m_fThresholdMin = 0;
        public double m_fThresholdMax = 180;
        public int m_nMorphMode = 4;
        public double m_fMorphRadius = 3.0;
        public int m_nSortFeature = 0;
        public int m_nSortDirection = 1;

        public double m_fBaseRow = 0;
        public double m_fBaseCol = 0;
        public double m_fBaseAngle = 0;
        public double m_fCurrentRow = 0;
        public double m_fCurrentCol = 0;
        public double m_fCurrentAngle = 0;

        [ShowTextAttribute("屏蔽ROI列表")]
        [Description("多个屏蔽ROI")]
        public List<EdgeMaskRoiParam> m_lMaskRoiParams = new List<EdgeMaskRoiParam>();

        [ShowTextAttribute("过滤条件列表")]
        [Description("多个SelectShape过滤条件")]
        public List<EdgeFilterRuleParam> m_lFilterRules = new List<EdgeFilterRuleParam>();

        [NonSerialized]
        [XmlIgnore]
        public HObject m_ho_OutRegion;

        [NonSerialized]
        [XmlIgnore]
        public HObject m_ho_OutSelectedRegion;

        [NonSerialized]
        [XmlIgnore]
        public HObject m_ho_OutLocalRoiRegion;

        [NonSerialized]
        [XmlIgnore]
        public HObject m_ho_OutMaskRoiRegion;

        [NonSerialized]
        [XmlIgnore]
        public List<EdgeRegionResultParam> m_lOutRegionResults = new List<EdgeRegionResultParam>();

        [NonSerialized]
        [XmlIgnore]
        public bool m_bIsFind = false;

        [NonSerialized]
        [XmlIgnore]
        public int m_nRegionCount = 0;

        [NonSerialized]
        [XmlIgnore]
        public HTuple m_HtuFollowMat2D;

        public ParamsEdgeDetection()
        {
        }
    }

    [Serializable]
    public class EdgeMaskRoiParam : XmlSerializationOperation
    {
        public int m_nDisplayNo = 1;
        public bool m_bIsEnable = true;
        public string m_strRoiName = "屏蔽ROI";
        public int m_nRoiShape = 0;
        public double m_fRow1 = 0;
        public double m_fCol1 = 0;
        public double m_fRow2 = 100;
        public double m_fCol2 = 100;
        public double m_fCenterRow = 50;
        public double m_fCenterCol = 50;
        public double m_fAngle = 0;
        public double m_fLength1 = 50;
        public double m_fLength2 = 20;
        public double m_fRadius = 30;
    }

    [Serializable]
    public class EdgeFilterRuleParam : XmlSerializationOperation
    {
        public bool m_bIsEnable = true;
        public string m_strFeature = "area";
        public double m_fMin = 0;
        public double m_fMax = 999999;
        public string m_strOperation = "and";
    }

    [Serializable]
    public class EdgeRegionResultParam : XmlSerializationOperation
    {
        public int m_nIndex = 0;
        public int m_nDefectKind = 0;
        public double m_fArea = 0;
        public double m_fCenterRow = 0;
        public double m_fCenterCol = 0;
        public double m_fRect2Row = 0;
        public double m_fRect2Col = 0;
        public double m_fRa = 0;
        public double m_fRb = 0;
        public double m_fLength1 = 0;
        public double m_fLength2 = 0;
        public double m_fAspectRatio = 0;
        public double m_fPhi = 0;
        public double m_fAngleDeg = 0;
        public double m_fCircularity = 0;
        public double m_fRectangularity = 0;
        public double m_fMeanGray = 0;
        public double m_fDeviationGray = 0;
        public double m_fMinGray = 0;
        public double m_fMaxGray = 0;
    }
}