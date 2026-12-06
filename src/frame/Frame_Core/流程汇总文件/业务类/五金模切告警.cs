using System;

namespace Frame_Core.业务类
{
    /// <summary>
    /// 五金模切告警的领域入口。真正的去重、优先级与投递都在 <see cref="AlertCenter"/>：
    /// 这里只保留业务 key 常量与兼容签名，避免各调用点直接散落 AlertCenter.Raise。
    /// </summary>
    public static class 五金模切告警
    {
        public const string 尺寸帧号错位 = "尺寸帧号错位";
        public const string 帧结算异常 = "帧结算异常";
        public const string 故障暂停 = "故障暂停";

        /// <summary>参数为 (key, 标题, 正文)。优先级默认 Warning，可按故障严重度提升。</summary>
        public static void Raise(string key, string title, string message,
            AlertPriority priority = AlertPriority.Warning, Action retry = null)
        {
            AlertCenter.Raise(key, title, message, priority, retry);
        }

        public static void Dismiss(string key)
        {
            AlertCenter.Dismiss(key);
        }

        public static void DismissAll()
        {
            AlertCenter.DismissAll();
        }
    }
}
