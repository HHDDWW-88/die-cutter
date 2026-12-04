using System;
using System.Collections.Generic;

namespace Frame_Core
{
    /// <summary>某相机当前小时的抽样统计。</summary>
    public struct ImageSamplingStats
    {
        public long Attempted;
        public long Saved;
        public long Suppressed;
    }

    /// <summary>
    /// 图片抽样保存服务。
    ///
    /// 设计约束：
    /// - 只用帧号判定，不依赖帧率；
    /// - 同一帧的原图/大图/EA图/截图共享一次判定，不重复消耗配额；
    /// - 每相机独立计数；换卷、重启、改配置时 ResetAll；
    /// - 只决定“是否保存”，不改变显示、CSV、PLC。
    /// </summary>
    public class ImageSamplingService
    {
        private const int MaxCameras = 16;
        private const int MaxCachedFrames = 4096;

        private sealed class DecisionCacheEntry
        {
            public bool Allow;
            public DateTime Time;
        }

        private sealed class CameraState
        {
            public readonly object Sync = new object();
            public readonly Dictionary<long, DecisionCacheEntry> Decisions =
                new Dictionary<long, DecisionCacheEntry>();

            /// <summary>配额窗口的自然小时，格式 yyyyMMddHH。</summary>
            public string HourKey = "";

            public int SavedThisHour;
            public int LastTimeSlot = -1;

            /// <summary>统计窗口，和 HourKey 分开：按帧间隔模式也要输出小时统计。</summary>
            public string StatsHourKey = "";
            public long Attempted;
            public long Saved;
            public long Suppressed;
        }

        private readonly CameraState[] _states = new CameraState[MaxCameras];
        private readonly object _statesLock = new object();

        /// <summary>
        /// 判断本帧的 OK 图是否保存。
        /// </summary>
        /// <param name="camIndex">相机下标，每相机独立计数。</param>
        /// <param name="frameId">帧号；同一帧的多个图流共用。</param>
        /// <param name="isIntermediate">判定未知的中间图（原图/大图）。</param>
        /// <param name="cfg">该相机的抽样配置。</param>
        /// <param name="now">当前时间。</param>
        public bool ShouldSave(int camIndex, long frameId, bool isIntermediate,
            ImageSamplingConfig cfg, DateTime now)
        {
            if (cfg == null || !cfg.Enabled || cfg.Mode == ImageSamplingMode.关闭) return true;
            if (isIntermediate && !cfg.SampleIntermediate) return true;

            // 帧号无效时不抽样，宁可多存也不能把不同帧当成同一帧
            if (frameId <= 0) return true;

            CameraState state = GetState(camIndex);
            lock (state.Sync)
            {
                RollStatsHour(state, camIndex, now);

                DecisionCacheEntry cached;
                if (state.Decisions.TryGetValue(frameId, out cached)) return cached.Allow;

                state.Attempted++;

                bool allow;
                if (cfg.Mode == ImageSamplingMode.按帧间隔)
                {
                    int interval = cfg.FrameInterval < 1 ? 1 : cfg.FrameInterval;
                    allow = frameId % interval == 0;
                }
                else
                {
                    string hour = now.ToString("yyyyMMddHH");
                    if (state.HourKey != hour)
                    {
                        state.HourKey = hour;
                        state.SavedThisHour = 0;
                        state.LastTimeSlot = -1;
                    }

                    int quota = cfg.HourlyQuota < 1 ? 1 : cfg.HourlyQuota;
                    if (state.SavedThisHour >= quota)
                    {
                        allow = false;
                    }
                    else
                    {
                        // 把一小时切成 quota 个时间片，每个时间片只取第一帧，避免整点连拍
                        int seconds = now.Minute * 60 + now.Second;
                        int slot = (int)((long)seconds * quota / 3600);
                        allow = slot > state.LastTimeSlot;
                        if (allow)
                        {
                            state.LastTimeSlot = slot;
                            state.SavedThisHour++;
                        }
                    }
                }

                if (allow) state.Saved++;
                else state.Suppressed++;

                state.Decisions[frameId] = new DecisionCacheEntry { Allow = allow, Time = now };
                TrimCache(state, cfg.DecisionCacheMinutes, frameId, allow, now);

                return allow;
            }
        }

        /// <summary>换卷、重启、改配置后清空所有相机计数与缓存。</summary>
        public void ResetAll()
        {
            for (int i = 0; i < _states.Length; i++)
            {
                CameraState state;
                lock (_statesLock)
                {
                    state = _states[i];
                }
                if (state == null) continue;

                lock (state.Sync)
                {
                    state.Decisions.Clear();
                    state.HourKey = "";
                    state.SavedThisHour = 0;
                    state.LastTimeSlot = -1;
                    state.StatsHourKey = "";
                    state.Attempted = 0;
                    state.Saved = 0;
                    state.Suppressed = 0;
                }
            }
        }

        /// <summary>读取某相机当前小时的抽样统计，供界面显示。</summary>
        public ImageSamplingStats GetStats(int camIndex)
        {
            CameraState state = GetState(camIndex);
            lock (state.Sync)
            {
                return new ImageSamplingStats
                {
                    Attempted = state.Attempted,
                    Saved = state.Saved,
                    Suppressed = state.Suppressed
                };
            }
        }

        private CameraState GetState(int camIndex)
        {
            if (camIndex < 0 || camIndex >= _states.Length) camIndex = 0;

            lock (_statesLock)
            {
                if (_states[camIndex] == null) _states[camIndex] = new CameraState();
                return _states[camIndex];
            }
        }

        /// <summary>跨小时时把上一小时统计写日志，再清空统计窗口。</summary>
        private void RollStatsHour(CameraState state, int camIndex, DateTime now)
        {
            string hour = now.ToString("yyyyMMddHH");
            if (state.StatsHourKey == hour) return;

            if (!string.IsNullOrEmpty(state.StatsHourKey) && state.Attempted > 0)
            {
                string camName;
                try { camName = Service_Camera.GetCam_Name(camIndex); }
                catch { camName = "Cam" + camIndex; }

                MessageNotify.AddDebugLog(
                    $"【抽样保存】{camName} 上一小时：尝试 {state.Attempted}，保存 {state.Saved}，抽样抑制 {state.Suppressed}");
            }

            state.StatsHourKey = hour;
            state.Attempted = 0;
            state.Saved = 0;
            state.Suppressed = 0;
        }

        /// <summary>
        /// 限制缓存规模。优先清掉超过缓存时长的旧帧；仍超限则整体清空。
        /// 清空后把当前帧的判定补回去，避免同一帧后续图流被重新判定。
        /// </summary>
        private static void TrimCache(CameraState state, int cacheMinutes,
            long currentFrameId, bool currentAllow, DateTime now)
        {
            if (state.Decisions.Count <= MaxCachedFrames) return;

            int minutes = cacheMinutes < 1 ? 1 : cacheMinutes;
            DateTime limit = now.AddMinutes(-minutes);
            List<long> expired = null;

            foreach (KeyValuePair<long, DecisionCacheEntry> pair in state.Decisions)
            {
                if (pair.Value.Time >= limit) continue;
                if (expired == null) expired = new List<long>();
                expired.Add(pair.Key);
            }

            if (expired != null)
            {
                foreach (long key in expired) state.Decisions.Remove(key);
            }

            if (state.Decisions.Count > MaxCachedFrames)
            {
                state.Decisions.Clear();
                state.Decisions[currentFrameId] = new DecisionCacheEntry
                {
                    Allow = currentAllow,
                    Time = now
                };
            }
        }
    }
}
