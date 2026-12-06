using Frame_Core;
using System;
using System.Collections.Generic;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 一路相机的显示单元：物理相机下标 + 它在界面上占用的标题位与图像流。
    /// 控件仍由 Designer 固定绘制，本表只声明"这一路用哪几个"。
    /// </summary>
    internal sealed class CamDisplayUnit
    {
        /// <summary>物理相机下标，连续 0..N-1，与 M_CamParam.l_CameraDevs 顺序对齐。</summary>
        public int CamIndex;

        /// <summary>所属 tab 分组（"线扫" / "面阵"）。当前仅声明，B 档动态建格子时才使用。</summary>
        public string TabGroup;

        /// <summary>该路占用的标题位。一路可能占多个（cam0/1 同时有大图与 EA 图）。</summary>
        public List<CamTitleSlot> Titles = new List<CamTitleSlot>();

        /// <summary>原图只存不显（无显示队列）。仅 cam0/1 有。</summary>
        public CamStreamUnit RawSaveOnly;

        /// <summary>主图：cam0/1 为大图，cam2..5 为原图。</summary>
        public CamStreamUnit Main;

        /// <summary>EA 图。仅 cam0/1 有。</summary>
        public CamStreamUnit Ea;

        /// <summary>NG 缺陷图（轮播池）。除 cam2 外都有。</summary>
        public CamStreamUnit Ng;
    }

    internal sealed class CamTitleSlot
    {
        public UC_HalconWindow Control;

        /// <summary>"大图" / "EA图" / null（尺寸相机无后缀）。</summary>
        public string Suffix;

        public static CamTitleSlot Of(UC_HalconWindow control, string suffix = null)
        {
            return new CamTitleSlot { Control = control, Suffix = suffix };
        }
    }

    /// <summary>
    /// 一类图像流（原图 / 大图 / EA 图 / NG 图）的队列组合。
    /// ShowQueue 为 null 表示只保存不显示；FixedWindow 与 Pool 同时为 null 表示不显示。
    /// ScreenshotSaveQueue 与 HighScreenshotQueue 同时为 null 表示该流不产生截图。
    /// </summary>
    /// <summary>显示模式。仿真只保留最新帧；生产保持逐帧显示/保存/截图。</summary>
    internal enum DisplayMode
    {
        Production = 0,
        Simulation = 1,
    }

    internal sealed class CamStreamUnit
    {
        /// <summary>显示模式。由构建显示单元的界面按 Project.Is_simulation 决定。</summary>
        public DisplayMode Mode = DisplayMode.Production;

        /// <summary>仿真显示单槽。仅 FixedWindow 主流使用；NG 轮播与生产路径不使用。</summary>
        public LatestWinsSlot<ShowHalconWindow> SimSlot;

        /// <summary>固定显示格子。与 Pool 二选一。</summary>
        public NewDisplayWindowClass FixedWindow;

        /// <summary>轮播池取格子（NG 用）。有状态：每取一次推进一格，只能在真正显示时取一次。</summary>
        public Func<NewDisplayWindowClass> Pool;

        public ImageQueueData ShowQueue;
        public ImageQueueData SaveQueue;
        public ImageQueueData DisposeQueue;
        public ImageQueueData ScreenshotSaveQueue;
        public ImageQueueData HighScreenshotQueue;

        private bool HasScreenshot
        {
            get { return ScreenshotSaveQueue != null && HighScreenshotQueue != null; }
        }

        /// <summary>只保存不显示（cam0/1 的原图流：生产者直接把图塞进 Save 队列）。</summary>
        public static CamStreamUnit SaveOnly(ImageQueueData saveQueue, ImageQueueData disposeQueue)
        {
            return new CamStreamUnit { SaveQueue = saveQueue, DisposeQueue = disposeQueue };
        }

        /// <summary>固定格子显示 + 保存。两个截图队列都为 null 时不产生截图（大图流即如此）。</summary>
        public static CamStreamUnit ShowAt(NewDisplayWindowClass window, ImageQueueData showQueue, ImageQueueData saveQueue, ImageQueueData disposeQueue,
                                           ImageQueueData screenshotSaveQueue = null, ImageQueueData highScreenshotQueue = null)
        {
            return new CamStreamUnit
            {
                FixedWindow = window,
                ShowQueue = showQueue,
                SaveQueue = saveQueue,
                DisposeQueue = disposeQueue,
                ScreenshotSaveQueue = screenshotSaveQueue,
                HighScreenshotQueue = highScreenshotQueue
            };
        }

        /// <summary>轮播池显示 + 保存。池不参与截图，避免每路多取一次格子导致串位。</summary>
        public static CamStreamUnit RotateAt(Func<NewDisplayWindowClass> pool, ImageQueueData showQueue, ImageQueueData saveQueue, ImageQueueData disposeQueue)
        {
            return new CamStreamUnit
            {
                Pool = pool,
                ShowQueue = showQueue,
                SaveQueue = saveQueue,
                DisposeQueue = disposeQueue
            };
        }

        /// <summary>
        /// 按"显示 -> 保存 -> 高清截图 -> 截图保存"的固定顺序处理一路流。
        /// 顺序与改造前逐行一致，不可调整：显示回调会把图像转存到 SaveQueue。
        ///
        /// displayEnabled=false 用于界面收起/不在图像页时：画面不画、轮播池不推进，
        /// 但图仍然走 ShowQueue -> SaveQueue 的同一条流水线，所以缺陷小图照常落盘，
        /// 显示队列也不会因为没人取而堆起来。
        /// </summary>
        public static void Handle(CamStreamUnit stream, bool displayEnabled = true)
        {
            if (stream == null) return;

            // 仿真：主图/EA 只画最新一帧；原图只存不显直接释放；NG 轮播仍走下面的 FIFO。
            if (stream.Mode == DisplayMode.Simulation)
            {
                if (stream.ShowQueue == null && stream.SaveQueue != null)
                {
                    DrainSimulationQueue(stream.SaveQueue);
                    return;
                }
                if (stream.FixedWindow != null && stream.ShowQueue != null)
                {
                    HandleSimulation(stream, displayEnabled);
                    return;
                }
            }

            if (stream.ShowQueue != null)
            {
                if (!displayEnabled)
                {
                    // 委托传 null：ShowImagesAsync 内部是 ?.Invoke，图仍会转存到 SaveQueue。
                    // 池不在这里 ResolveShowWindow，轮播下标因此保持不动。
                    Server_ImageProcess.ShowImagesAsync(null, stream.ShowQueue, stream.SaveQueue);
                }
                // 取格子必须留在 lambda 内部：队列为空时原本不会推进轮播索引
                else if (stream.HasScreenshot)
                {
                    Server_ImageProcess.ShowImagesAsync(
                        (showHalconWindow) => Server_ImageProcess.ImageShowCallback(stream.ResolveShowWindow(), showHalconWindow, stream.ScreenshotSaveQueue, stream.HighScreenshotQueue),
                        stream.ShowQueue, stream.SaveQueue);
                }
                else
                {
                    Server_ImageProcess.ShowImagesAsync(
                        (showHalconWindow) => Server_ImageProcess.ImageShowCallback(stream.ResolveShowWindow(), showHalconWindow),
                        stream.ShowQueue, stream.SaveQueue);
                }
            }


            Server_ImageProcess.SaveImagesAsync(Server_ImageProcess.ImageSaveCallback, stream.SaveQueue, stream.DisposeQueue);

            if (!stream.HasScreenshot) return;

            // 截图一律落在固定格子：轮播流不参与截图，避免二次取格子导致串位
            Server_ImageProcess.HighScreenshotAsync(
                (showHalconWindow) => Server_ImageProcess.HighScreenshotCallback(stream.FixedWindow, showHalconWindow, stream.ScreenshotSaveQueue),
                stream.HighScreenshotQueue);

            Server_ImageProcess.SaveScreenshotAsync(Server_ImageProcess.ScreenshotSaveCallback, stream.ScreenshotSaveQueue);
        }

        /// <summary>
        /// 仿真主图/EA：每 tick 清空显示队列，只把最后一帧投给单槽。
        /// 其余帧立即释放，不再进入 SaveQueue/DisposeQueue 串行链（仿真本来就不存盘）。
        /// </summary>
        private static void HandleSimulation(CamStreamUnit stream, bool displayEnabled)
        {
            if (stream.ShowQueue == null) return;

            List<ShowHalconWindow> frames = stream.ShowQueue.DataQueue.DequeueAll();
            if (frames == null || frames.Count == 0) return;

            // 界面收起/不在该页：不画，全部释放，避免不可见的大图驻留。
            if (!displayEnabled || stream.SimSlot == null)
            {
                for (int i = 0; i < frames.Count; i++) frames[i]?.Dispose();
                return;
            }

            ShowHalconWindow latest = frames[frames.Count - 1];
            for (int i = 0; i < frames.Count - 1; i++) frames[i]?.Dispose();

            if (!stream.SimSlot.Post(latest))
            {
                // Post 在槽已释放时已负责释放 latest；这里不能再 Dispose，避免二次释放。
            }
        }

        private static void DrainSimulationQueue(ImageQueueData queue)
        {
            if (queue == null) return;

            while (queue.DataQueue.TryDequeue(out ShowHalconWindow item))
            {
                item?.Dispose();
            }
        }

        /// <summary>
        /// 仿真停止产图后释放最后一张驻留帧。可从显示线程调用（内部调度到 UI 线程）；
        /// 无驻留帧时是不产生调度的空操作，可每 tick 调用。
        /// </summary>
        public void ClearSimulationDisplay()
        {
            if (SimSlot != null) SimSlot.RequestClear();
        }

        /// <summary>释放仿真单槽。必须在 UI 线程调用。</summary>
        public void DisposeSimulation()
        {
            if (SimSlot != null)
            {
                SimSlot.Dispose();
                SimSlot = null;
            }
        }

        private NewDisplayWindowClass ResolveShowWindow()
        {
            return FixedWindow ?? (Pool != null ? Pool() : null);
        }
    }
}