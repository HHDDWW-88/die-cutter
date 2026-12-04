using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.Composition.Primitives;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using YYSD.UICore.Control;

namespace Frame_Core
{
    [Serializable]
    /// <summary>
    /// 磁盘参数
    /// </summary>
    public class DriveParameter : XmlSerializationOperation
    {
        [ShowTextAttribute("是否启用分盘存储")]
        [Description("是否启用分盘存储")]
        public bool IsEnable { set; get; }

        [Description("当前盘符")]
        public string driveName { set; get; } = "E:\\";

        [Description("设定盘符容量上限")]
        public int DriveCapacityLimit { set; get; }=90;

        [ShowTextAttribute("达到上限自动清理旧图")]
        [Description("达到容量上限时自动清理最旧日期的生产图片")]
        public bool IsAutoCleanup { set; get; } = true;

        [Description("自动清理目标使用率，低于该值停止")]
        public int CleanupTargetPercent { set; get; } = ImageRetentionPolicy.DefaultCleanupTargetPercent;

        [Description("容量警告后等待分钟，给现场备份/手动清理")]
        public int CleanupWarningBufferMinutes { set; get; } = ImageRetentionPolicy.DefaultCleanupWarningBufferMinutes;

        [Description("两次自动清理的最小间隔分钟")]
        public int CleanupRetryMinutes { set; get; } = ImageRetentionPolicy.DefaultCleanupRetryMinutes;

        [Description("无文件可删仍超目标时的退避分钟")]
        public int CleanupNoProgressBackoffMinutes { set; get; } = ImageRetentionPolicy.DefaultCleanupNoProgressBackoffMinutes;

        [Description("复检OK/已忽略图片保留天数")]
        public int RetainReviewedDays { set; get; } = ImageRetentionPolicy.DefaultRetainReviewedDays;

        [Description("复检NG图片保留天数，0=永久")]
        public int RetainReviewNgDays { set; get; } = ImageRetentionPolicy.DefaultRetainReviewNgDays;

        [Description("待检积压告警数量")]
        public int PendingReviewWarnCount { set; get; } = ImageRetentionPolicy.DefaultPendingReviewWarnCount;

        [ShowTextAttribute("是否报警停机")]
        [Description("是否报警停机")]
        public bool IsAlarm { set; get; }=false;

        [Description("是否已显示弹窗")]
        public bool  IsShowedWarning { set; get; } = false;

    }
}
