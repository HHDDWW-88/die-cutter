using System;

namespace Mef_VisionFrame
{
    /// <summary>数据分析工具的一行统一记录。CSV、目录扫描、待检台账都归并到这里。</summary>
    public sealed class ProductionImageRecord
    {
        public string RollPath;
        public string Station;
        public string Camera;
        public int CamIndex = -1;
        public long FrameId;
        public long ProductId;
        public string Stream;
        public string Verdict;
        public string Plugin;
        public string ClassName;
        public DateTime Time;
        public string ImagePath;
        public bool HasImage;
        public bool Sampled;
        public double Area;
        public double Width;
        public double Height;
        public string ReviewState;
        public string ReviewId;
        public string Source;
        public string MissingReason;

        public string FrameText
        {
            get { return FrameId > 0 ? FrameId.ToString() : ""; }
        }
    }
}
