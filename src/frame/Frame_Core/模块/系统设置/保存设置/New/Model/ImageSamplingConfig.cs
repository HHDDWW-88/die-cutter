namespace Frame_Core
{
    /// <summary>
    /// 每相机的图片抽样配置。
    ///
    /// 抽样只控制“保存模式本来允许保存”的 OK 图；NG、待检、缺陷小图不抽样。
    /// 旧 JSON 没有这个节点时由 ImageSaveParamConfig 的 getter 补默认值。
    /// </summary>
    public class ImageSamplingConfig
    {
        private bool _enabled = false;
        private ImageSamplingMode _mode = ImageSamplingMode.关闭;
        private int _frameInterval = 100;
        private int _hourlyQuota = 60;
        private bool _sampleIntermediate = true;
        private bool _sampleScreenshot = false;
        private int _decisionCacheMinutes = 10;

        /// <summary>是否启用抽样。</summary>
        public bool Enabled
        {
            get { return _enabled; }
            set { _enabled = value; }
        }

        /// <summary>抽样模式。</summary>
        public ImageSamplingMode Mode
        {
            get { return _mode; }
            set { _mode = value; }
        }

        /// <summary>每 N 帧保存 1 张，最小 1。</summary>
        public int FrameInterval
        {
            get { return _frameInterval; }
            set { _frameInterval = value < 1 ? 1 : value; }
        }

        /// <summary>每个自然小时最多保存 N 张，最小 1。</summary>
        public int HourlyQuota
        {
            get { return _hourlyQuota; }
            set { _hourlyQuota = value < 1 ? 1 : value; }
        }

        /// <summary>判定未知的中间图是否参与抽样。</summary>
        public bool SampleIntermediate
        {
            get { return _sampleIntermediate; }
            set { _sampleIntermediate = value; }
        }

        /// <summary>截图是否跟随整图抽样结果。</summary>
        public bool SampleScreenshot
        {
            get { return _sampleScreenshot; }
            set { _sampleScreenshot = value; }
        }

        /// <summary>同帧判定缓存时长（分钟），用于避免长卷内存无限增长。</summary>
        public int DecisionCacheMinutes
        {
            get { return _decisionCacheMinutes; }
            set { _decisionCacheMinutes = value < 1 ? 1 : value; }
        }

        /// <summary>复制一份，供“应用到全部相机”使用，避免多个相机共享同一实例。</summary>
        public ImageSamplingConfig Clone()
        {
            return new ImageSamplingConfig
            {
                Enabled = _enabled,
                Mode = _mode,
                FrameInterval = _frameInterval,
                HourlyQuota = _hourlyQuota,
                SampleIntermediate = _sampleIntermediate,
                SampleScreenshot = _sampleScreenshot,
                DecisionCacheMinutes = _decisionCacheMinutes
            };
        }
    }
}
