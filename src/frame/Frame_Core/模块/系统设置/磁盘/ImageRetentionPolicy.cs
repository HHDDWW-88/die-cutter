namespace Frame_Core
{
    /// <summary>
    /// 图片保留策略的默认值与范围校验。
    /// 实际可配置字段平铺在 DriveParameter，沿用现有磁盘参数 XML；
    /// 这个类只负责常量、兜底和旧值迁移，避免再引入一套持久化。
    /// </summary>
    public static class ImageRetentionPolicy
    {
        public const int DefaultCleanupTargetPercent = 85;
        public const int DefaultCleanupWarningBufferMinutes = 5;
        public const int DefaultCleanupRetryMinutes = 10;
        public const int DefaultCleanupNoProgressBackoffMinutes = 30;
        public const int DefaultRetainReviewedDays = 30;
        public const int DefaultRetainReviewNgDays = 0;
        public const int DefaultPendingReviewWarnCount = 100;

        /// <summary>百分比限制在 1..90，非法值取默认。</summary>
        public static int ClampPercent(int value, int fallback)
        {
            if (value < 1 || value > 90) return fallback;
            return value;
        }

        /// <summary>整数限制在指定范围，非法值取默认。</summary>
        public static int ClampRange(int value, int min, int max, int fallback)
        {
            if (value < min || value > max) return fallback;
            return value;
        }

        /// <summary>启动时把旧配置里的非法值拉回合法范围。</summary>
        public static void Normalize(DriveParameter parameter)
        {
            if (parameter == null) return;
            parameter.CleanupTargetPercent = ClampPercent(parameter.CleanupTargetPercent, DefaultCleanupTargetPercent);
            parameter.CleanupWarningBufferMinutes = ClampRange(parameter.CleanupWarningBufferMinutes, 0, 600, DefaultCleanupWarningBufferMinutes);
            parameter.CleanupRetryMinutes = ClampRange(parameter.CleanupRetryMinutes, 0, 600, DefaultCleanupRetryMinutes);
            parameter.CleanupNoProgressBackoffMinutes = ClampRange(parameter.CleanupNoProgressBackoffMinutes, 0, 1440, DefaultCleanupNoProgressBackoffMinutes);
            parameter.RetainReviewedDays = ClampRange(parameter.RetainReviewedDays, 0, 3650, DefaultRetainReviewedDays);
            parameter.RetainReviewNgDays = ClampRange(parameter.RetainReviewNgDays, 0, 3650, DefaultRetainReviewNgDays);
            parameter.PendingReviewWarnCount = ClampRange(parameter.PendingReviewWarnCount, 0, 100000, DefaultPendingReviewWarnCount);
        }
    }
}
