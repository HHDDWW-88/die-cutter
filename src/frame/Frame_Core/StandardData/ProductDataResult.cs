using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Frame_Core
{
    /// <summary>
    /// 只存放数据，涉及内存类型不要放在这个类
    /// </summary>
    public class ProductDataResult
    {
        /// <summary>生成这份结果时使用的配方快照；在途结算按它收尾，避免跨版本混用。</summary>
        public RecipeSnapshot RecipeSnapshot { get; set; }

        public bool IsNG = true;

        /// <summary>是否待检：既不是 OK 也不是 NG，需要人工复检。NG 优先，两标志同时为真时按 NG 处理。</summary>
        public bool IsReview = false;

        /// <summary>三态结论。由 IsNG/IsReview 推导，避免调用方各自拼装优先级。</summary>
        public Frame_Core.业务参数类.FrameSettlementState Verdict
        {
            get { return Frame_Core.业务参数类.FrameSettlementRules.FromFlags(IsNG, IsReview); }
        }

        /// <summary>
        /// 是否重度缺陷
        /// </summary>
        public bool IsSevereDefect = true;

        public long m_nProductID = 0;
        public long m_nImageFrameID = 0;


        /// <summary>
        /// 缺陷最大等级信息
        /// </summary>
        public DefectSummary highestPriorityNgDefect { get; set; }

        /// <summary>
        /// 尺寸NG最大等级信息
        /// </summary>
        public SizeInfo highestPriorityNgSize { get; set; }

        /// <summary>
        /// 尺寸NG最大等级信息（工位）
        /// </summary>
        public SizeInfo highestPriorityNgSize_Station { get; set; }


        /// <summary>
        /// 所有缺陷信息
        /// </summary>
        public List<DefectSummary> defectSummaries { get; set; } = new List<DefectSummary>();

        /// <summary>
        /// 本片命中的待检缺陷类名。A/B 两面各一份，合片后按去重类名做累计待检。
        /// 只在整片结论为待检且结算认领成功时写入。
        /// </summary>
        public List<string> reviewDefectNames { get; set; } = new List<string>();

        /// <summary>
        /// 所有尺寸信息
        /// </summary>
        public List<SizeInfo> sizeInfos { get; set; } = new List<SizeInfo>();

        /// <summary>
        /// 所有尺寸信息（工位）
        /// </summary>
        public List<SizeInfo> SizeInfos_Station { get; set; } = new List<SizeInfo>();


        /// <summary>
        /// 缺陷信息
        /// </summary>
        public List<List<RowData>> DefectData { get; set; } = new List<List<RowData>>();

        /// <summary>
        /// 浅拷贝克隆方法
        /// </summary>
        public ProductDataResult Clone()
        {
            return (ProductDataResult)this.MemberwiseClone();
        }
    }
}
