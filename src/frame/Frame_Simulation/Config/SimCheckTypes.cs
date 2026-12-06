using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Frame_Simulation.Config
{
    public enum SimCheckLevel
    {
        /// <summary>阻断：仿真跑不起来，必须修完才能继续。</summary>
        Blocking = 0,
        /// <summary>警告：能跑但结果可能不符合预期。</summary>
        Warning = 1,
        /// <summary>提示：只是告知，例如某项在仿真下被跳过。</summary>
        Info = 2
    }

    public class SimCheckEntry
    {
        public SimCheckLevel Level { get; set; }
        public string Item { get; set; }
        public string Message { get; set; }

        public string ToLine()
        {
            string tag = Level == SimCheckLevel.Blocking ? "阻断"
                       : Level == SimCheckLevel.Warning ? "警告" : "提示";
            return string.Format("[{0}] {1}：{2}", tag, Item, Message);
        }
    }

    /// <summary>某一台相机在仿真下的可见信息。由宿主从相机配置映射进来，检查器不认识框架类型。</summary>
    public class SimCameraCheckItem
    {
        public string Name { get; set; }
        public string ImageDir { get; set; }
        public int ImageCount { get; set; }

        /// <summary>相机配置声明的宽高；<=0 表示未配置。</summary>
        public int ExpectedWidth { get; set; }
        public int ExpectedHeight { get; set; }

        /// <summary>目录抽样得到的实际宽高；探针失败时为 0。</summary>
        public int ActualWidth { get; set; }
        public int ActualHeight { get; set; }

        /// <summary>是否成功探测图片头；失败只警告，不阻断。</summary>
        public bool ProbeAvailable { get; set; } = true;
        public string ProbeError { get; set; }

        /// <summary>同一目录内采样到的不同尺寸数量。</summary>
        public int DistinctSizeCount { get; set; }

        /// <summary>已通过 ImageSizeOverrides 显式声明“仿真分辨率与真机不同”。</summary>
        public bool ResolutionMismatchAllowed { get; set; }
    }

    /// <summary>启动体检的输入。全部是纯数据，检查器不引用 Frame_Core / DevMgmt.Cameras。</summary>
    public class SimCheckInput
    {
        public List<SimCameraCheckItem> Cameras { get; set; }
        public int PlcPort { get; set; }
        /// <summary>光源控制器是否已配置（仿真下不模拟，仅检查配置存在）。</summary>
        public bool LightConfigured { get; set; }
        /// <summary>运动控制卡是否已配置（仿真下不模拟，仅检查配置存在）。</summary>
        public bool MotionCardConfigured { get; set; }
        /// <summary>数据根目录是否可写。</summary>
        public string DataRoot { get; set; }

        public SimCheckInput()
        {
            Cameras = new List<SimCameraCheckItem>();
        }
    }

    public class SimCheckResult
    {
        public List<SimCheckEntry> Entries { get; private set; }

        public SimCheckResult()
        {
            Entries = new List<SimCheckEntry>();
        }

        public bool HasBlocking
        {
            get { return Entries.Any(e => e.Level == SimCheckLevel.Blocking); }
        }

        public void Add(SimCheckLevel level, string item, string message)
        {
            Entries.Add(new SimCheckEntry { Level = level, Item = item, Message = message });
        }

        public string Report()
        {
            if (Entries.Count == 0) return "仿真启动体检通过。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(HasBlocking ? "仿真启动体检未通过：" : "仿真启动体检通过（含告警）：");
            foreach (SimCheckEntry e in Entries.OrderBy(e => (int)e.Level)) sb.AppendLine("  " + e.ToLine());
            return sb.ToString();
        }
    }

    /// <summary>
    /// 仿真图片目录/尺寸规则。启动体检与开始前校验共用同一份，避免两处规则漂移：
    /// 启动阶段缺目录只警告（入口在主界面里），开始生产阶段则阻断。
    /// </summary>
    internal static class SimImageRules
    {
        public static void CheckCameras(SimCheckInput input, SimCheckResult result, bool forStart)
        {
            const string howTo = "请在『相机设置』里重新选择仿真图片目录，保存后即可开始仿真。";
            SimCheckLevel dirLevel = forStart ? SimCheckLevel.Blocking : SimCheckLevel.Warning;

            if (input.Cameras == null || input.Cameras.Count == 0)
            {
                result.Add(SimCheckLevel.Blocking, "相机", "没有任何相机配置，仿真无法产图。");
                return;
            }

            foreach (SimCameraCheckItem cam in input.Cameras)
            {
                string name = string.IsNullOrEmpty(cam.Name) ? "(未命名相机)" : cam.Name;

                if (string.IsNullOrWhiteSpace(cam.ImageDir))
                {
                    result.Add(dirLevel, "相机 " + name, "未配置仿真图片目录。" + howTo);
                    continue;
                }

                if (!Directory.Exists(cam.ImageDir))
                {
                    result.Add(dirLevel, "相机 " + name,
                        "仿真图片目录不存在：" + cam.ImageDir + "。" + howTo);
                    continue;
                }

                if (cam.ImageCount <= 0)
                {
                    result.Add(dirLevel, "相机 " + name,
                        "仿真图片目录里没有可用图片：" + cam.ImageDir + "。" + howTo);
                    continue;
                }

                if (!cam.ProbeAvailable)
                {
                    result.Add(SimCheckLevel.Warning, "相机 " + name,
                        "图片尺寸无法探测，已跳过尺寸一致性检查：" +
                        (string.IsNullOrEmpty(cam.ProbeError) ? cam.ImageDir : cam.ProbeError));
                    continue;
                }

                if (cam.DistinctSizeCount > 1)
                {
                    result.Add(forStart ? SimCheckLevel.Blocking : SimCheckLevel.Warning, "相机 " + name,
                        string.Format("同一目录内图片尺寸不一致（采样到 {0} 种）。目录：{1}",
                            cam.DistinctSizeCount, cam.ImageDir));
                    continue;
                }

                if (cam.ExpectedWidth > 0 && cam.ExpectedHeight > 0 &&
                    cam.ActualWidth > 0 && cam.ActualHeight > 0 &&
                    !SizeMatches(cam.ExpectedWidth, cam.ExpectedHeight, cam.ActualWidth, cam.ActualHeight))
                {
                    SimCheckLevel level = (!forStart || cam.ResolutionMismatchAllowed)
                        ? SimCheckLevel.Warning
                        : SimCheckLevel.Blocking;
                    result.Add(level, "相机 " + name,
                        string.Format("仿真图片尺寸 {0}×{1} 与相机配置 {2}×{3} 不符。目录：{4}。" +
                                      "请在相机设置中修正分辨率，或在 SimulationParam.json 的 ImageSizeOverrides 中声明该相机期望尺寸。",
                            cam.ActualWidth, cam.ActualHeight, cam.ExpectedWidth, cam.ExpectedHeight, cam.ImageDir));
                }
            }
        }

        private static bool SizeMatches(int expectedW, int expectedH, int actualW, int actualH)
        {
            // 允许宽高互换与 ±1px 误差：不同编码/裁剪工具可能差一行。
            bool same = Math.Abs(expectedW - actualW) <= 1 && Math.Abs(expectedH - actualH) <= 1;
            bool swapped = Math.Abs(expectedW - actualH) <= 1 && Math.Abs(expectedH - actualW) <= 1;
            return same || swapped;
        }
    }
}
