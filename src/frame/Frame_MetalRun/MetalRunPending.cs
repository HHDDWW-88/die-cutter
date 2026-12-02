using System.Text;

namespace Frame_MetalRun
{
    /// <summary>
    /// 结束膜卷前的未处理项快照。只统计会影响“这一片是否已被检”的数据；
    /// CSV 保存/统计合片属于统计输出，不纳入 PLC 未处理项（见设计文档）。
    /// </summary>
    public sealed class MetalRunPending
    {
        /// <summary>已验收帧数（各相机 alreadyDealGrabImage）。排空必须为 0。</summary>
        public int AcceptedFrameCount { get; set; }

        /// <summary>未验收原始帧数（各相机 QueueGrabImage）。只用于诊断与清理，不参与排空判定。</summary>
        public int RawFrameCount { get; set; }

        /// <summary>帧队列总帧数（原始 + 已验收），保留给换卷确认与诊断。</summary>
        public int FrameQueueCount { get; set; }

        /// <summary>按相机展开的帧队列明细，例如“上线扫 2 / 下线扫 1”。</summary>
        public string FrameDetail { get; set; }

        /// <summary>极片 EA 等待队列张数。</summary>
        public int EaQueueCount { get; set; }

        /// <summary>尺寸工位未凑齐的组数。</summary>
        public int SizeGroupCount { get; set; }

        /// <summary>三条 PLC 结果队列待发送条数（含待检）。</summary>
        public int PlcResultCount { get; set; }

        /// <summary>
        /// 在途产品：上线已取号、尺寸尚未取号的产品。
        /// 仿真取"下线令牌 + 未送达"；自动模式取上线取号 +1、尺寸首次取号 -1 的近似计数。
        /// 上下线独立后不再有帧号对应关系，只用于结束确认提示。
        /// </summary>
        public int InFlightProductCount { get; set; }

        /// <summary>A/B 合片在途片数（已判定、等待另一面配对）。</summary>
        public int MergeQueueCount { get; set; }

        /// <summary>暂停期间因超过每相机上限被丢弃的帧数（诊断用）。</summary>
        public int DroppedFrameCount { get; set; }

        /// <summary>正在执行的相机取图回调数。排空静默判定必须为 0。</summary>
        public int CallbackInFlight { get; set; }

        /// <summary>排空必须归零的核心队列：已验收帧、EA、尺寸组、PLC 结果。</summary>
        public int DrainCoreRemaining
        {
            get
            {
                return AcceptedFrameCount + EaQueueCount + SizeGroupCount + PlcResultCount;
            }
        }

        /// <summary>排空需要等待归零的队列：核心队列 + 合片队列。</summary>
        public int DrainRemaining
        {
            get { return DrainCoreRemaining + MergeQueueCount; }
        }

        /// <summary>全部未处理项总数（含原始队列、在途产品与暂停丢弃数）。</summary>
        public int Total
        {
            get
            {
                return FrameQueueCount + EaQueueCount + SizeGroupCount + PlcResultCount +
                       InFlightProductCount + MergeQueueCount + DroppedFrameCount;
            }
        }

        /// <summary>给结束确认弹窗用的分类文本。</summary>
        public string ToDisplayText()
        {
            StringBuilder sb = new StringBuilder();
            if (FrameQueueCount > 0)
            {
                sb.AppendLine("· 待处理图像：" + FrameQueueCount + " 帧" +
                              (string.IsNullOrEmpty(FrameDetail) ? "" : "（" + FrameDetail + "）"));
            }
            if (EaQueueCount > 0) sb.AppendLine("· 极片 EA 待判定：" + EaQueueCount + " 张");
            if (SizeGroupCount > 0) sb.AppendLine("· 尺寸未凑齐组：" + SizeGroupCount + " 组");
            if (PlcResultCount > 0) sb.AppendLine("· PLC 待发送结果：" + PlcResultCount + " 条（含待检）");
            if (InFlightProductCount > 0) sb.AppendLine("· 在途产品：" + InFlightProductCount + " 片");
            if (MergeQueueCount > 0) sb.AppendLine("· 合片在途：" + MergeQueueCount + " 片");
            if (DroppedFrameCount > 0) sb.AppendLine("· 暂停期间已丢弃：" + DroppedFrameCount + " 帧");

            if (sb.Length == 0) return "当前没有未处理项。";
            return sb.ToString().TrimEnd();
        }
    }
}
