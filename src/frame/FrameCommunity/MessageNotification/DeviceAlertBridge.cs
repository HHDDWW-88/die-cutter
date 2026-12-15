using System;

namespace FrameCommunity
{
    /// <summary>设备侧告警等级。</summary>
    public enum DeviceAlertLevel
    {
        Info = 0,
        Warning = 1,
        Error = 2,
    }

    /// <summary>设备侧告警提醒策略：Once 同一故障周期一次，Throttled 时间窗一次。</summary>
    public enum DeviceAlertMode
    {
        Once = 0,
        Throttled = 1,
    }

    /// <summary>
    /// 基础设施（相机/光源/板卡）到宿主告警中心的轻量桥。
    /// DevMgmt.Cameras/Light 不引用 Frame_Core，由 Mef_VisionFrame 启动时接线到 AlertCenter；
    /// 未接线（独立工具）时静默丢弃，设备层自身仍写日志，禁止在 SDK 回调里弹模态框。
    /// </summary>
    public static class DeviceAlertBridge
    {
        /// <summary>参数：key, title, message, level, mode, throttleMs。</summary>
        public static Action<string, string, string, DeviceAlertLevel, DeviceAlertMode, int> Notify;

        /// <summary>故障恢复：解除 key 对应的提醒抑制。</summary>
        public static Action<string> Resolve;

        public static void Report(string key, string title, string message,
            DeviceAlertLevel level = DeviceAlertLevel.Error,
            DeviceAlertMode mode = DeviceAlertMode.Once,
            int throttleMs = 0)
        {
            try
            {
                Action<string, string, string, DeviceAlertLevel, DeviceAlertMode, int> handler = Notify;
                if (handler != null) handler(key, title, message, level, mode, throttleMs);
            }
            catch
            {
                // 设备回调/采集线程不能被告警通道自身异常打断
            }
        }

        public static void Clear(string key)
        {
            if (string.IsNullOrEmpty(key)) return;
            try
            {
                Action<string> handler = Resolve;
                if (handler != null) handler(key);
            }
            catch
            {
            }
        }
    }
}
