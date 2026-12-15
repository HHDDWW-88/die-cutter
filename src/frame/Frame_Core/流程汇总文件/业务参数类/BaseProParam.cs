using FrameCommunity;
using FrameCommunity.Data;
using HalconDotNet;
using LogTool;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace Frame_Core
{
    public class BaseProParam : IDisposable
    {

        private static readonly ConcurrentDictionary<int, SemaphoreSlim> camSemaphoreMap = new ConcurrentDictionary<int, SemaphoreSlim>();
        /// <summary>
        /// 原始图像信号
        /// </summary>
        public SemaphoreSlim semaphoreSlimCam => camSemaphoreMap.GetOrAdd(_camID, _ => new SemaphoreSlim(0, 100));

        public readonly int _camID;


        /// <summary>
        /// 相机的图像ID，默认第一片为1，预处理使用
        /// </summary>
        public int nCurProImgId = 1;
        /// <summary>
        /// EA计数索引
        /// </summary>
        public int nEAId = 1;

        /// <summary>
        /// 相机名字
        /// </summary>
        public string strCamreaName { get; }

        private static readonly ConcurrentDictionary<int, SemaphoreSlim> camSemaphoreMapSlim = new ConcurrentDictionary<int, SemaphoreSlim>();
        

        /// <summary>
        /// 裁图EA信号
        /// </summary>
        public SemaphoreSlim semaphoreSlim => camSemaphoreMapSlim.GetOrAdd(_camID, _ => new SemaphoreSlim(0, 100));




        /// <summary>
        /// 相机枚举
        /// </summary>
        public CameraEnum cameraEnum = CameraEnum.Cam1;
        /// <summary>
        /// 相机图像队列
        /// </summary>
        public List<ImageInfo> m_listImageInfo_Cam = new List<ImageInfo>();
        public QueuePackage<ImageInfo> QueueGrabImage = new QueuePackage<ImageInfo>();
        public bool bIs3D = false;
        /// <summary>
        /// 用于3D图像队列
        /// </summary>
        public QueuePackage<Image3DClass> Queue3DImage = new QueuePackage<Image3DClass>();
        /// <summary>
        /// 已经处理的图像队列
        /// </summary>
        public QueuePackage<ImageInfo> alreadyDealGrabImage = new QueuePackage<ImageInfo>();
        public QueuePackage<Image3DClass> alreadyDealGrabImage3D = new QueuePackage<Image3DClass>();


        public Action<ProductBase> ProductCallBack; //原相机图像单帧回调 -预处理
        public Action<ProductBase> ProductCallBackCraft; //EA图像单帧回调 - 工艺流程


        public delegate void AutoCalibration(CameraEnum camName, HObject ho_image); //自动标定委托
        public AutoCalibration AutoCalibrationDelegate;//自动标定委托
        public object m_lImgInfolock = new object();

        /// <summary>
        /// 销毁的图像数
        /// </summary>
        public int disposeImageCount = 0;

        /// <summary>此相机的帧缓冲预算(MB)；由相机配置绑定，0=未配置。</summary>
        public int MaxPendingMegabytes { get; set; }

        /// <summary>界面/告警用的相机显示名（上线扫/左上等），由绑定填充。</summary>
        public string DisplayName { get; set; }

        private int _droppedFrames;
        /// <summary>本代际因缓冲预算被丢弃的帧数。</summary>
        public int DroppedFrames { get { return Volatile.Read(ref _droppedFrames); } }

        private long _frameBytes = -1;
        private int _frameWidth = -1;
        private int _frameHeight = -1;

        /// <summary>本路单帧字节数缓存；未算出时为 -1。</summary>
        public long CachedFrameBytes { get { return Interlocked.Read(ref _frameBytes); } }

        /// <summary>按预算换算出的线扫帧数上限；尺寸工位不使用（走组预算）。</summary>
        public int MaxPendingFrames
        {
            get
            {
                long bytes = CachedFrameBytes;
                if (MaxPendingMegabytes <= 0 || bytes <= 0) return 0;
                long frames = (long)MaxPendingMegabytes * 1024L * 1024L / bytes;
                if (frames < 1) frames = 1;
                return frames > int.MaxValue ? int.MaxValue : (int)frames;
            }
        }

        protected void NoteDroppedFrame()
        {
            Interlocked.Increment(ref _droppedFrames);
        }

        /// <summary>按实际 HObject 宽高/通道/位深计算单帧字节，尺寸变化时重算。</summary>
        protected long ResolveFrameBytes(ImageInfo image)
        {
            if (image == null || image.ho_image == null) return 0;

            long cached = Interlocked.Read(ref _frameBytes);
            if (cached > 0 && image.imageWidth == _frameWidth && image.imageHeight == _frameHeight)
                return cached;

            try
            {
                HOperatorSet.GetImageSize(image.ho_image, out HTuple width, out HTuple height);
                HOperatorSet.CountChannels(image.ho_image, out HTuple channels);
                HOperatorSet.GetImageType(image.ho_image, out HTuple type);

                int bpp = BytesPerPixel(type.S);
                long bytes = (long)width.I * height.I * Math.Max(1, channels.I) * bpp;
                if (bytes <= 0) return 0;

                _frameWidth = width.I;
                _frameHeight = height.I;
                Interlocked.Exchange(ref _frameBytes, bytes);
                return bytes;
            }
            catch
            {
                return 0;
            }
        }

        private static int BytesPerPixel(string type)
        {
            if (string.IsNullOrEmpty(type)) return 1;
            switch (type.ToLowerInvariant())
            {
                case "int2":
                case "uint2": return 2;
                case "int4":
                case "uint4":
                case "real": return 4;
                case "int8":
                case "complex": return 8;
                default: return 1;
            }
        }

        private void ResetBufferStats()
        {
            _frameWidth = -1;
            _frameHeight = -1;
            Interlocked.Exchange(ref _frameBytes, -1);
            Interlocked.Exchange(ref _droppedFrames, 0);
        }

        public BaseProParam(string cameraName)
        {
            strCamreaName = cameraName;
            Enum.TryParse(cameraName, out CameraEnum camEnum);
            _camID = (int)camEnum;
        }


        public virtual void Dispose()
        {

            while (QueueGrabImage.Count > 0)
            {
                QueueGrabImage.Dequeue()?.Dispose();
            }

            while (alreadyDealGrabImage.Count > 0)
            {
                alreadyDealGrabImage.Dequeue()?.Dispose();
            }
            if (m_listImageInfo_Cam.Count() > 0)
            {
                foreach (var item in m_listImageInfo_Cam)
                {
                    item?.Dispose();
                }
            }
            m_listImageInfo_Cam.Clear();

            while (Queue3DImage.Count > 0)
            {
                Queue3DImage.Dequeue().Dispose();
            }

            nCurProImgId = 1;
            nEAId = 1;
            ResetBufferStats();
            // throw new NotImplementedException();
        }

        /// <summary>
        /// 为新到的图分配业务帧号。返回 false 表示这一帧不要（无效图 / 重复触发 /
        /// 帧号校验失败），调用方不入队；被拒绝的图由拒绝方负责释放。
        ///
        /// 默认实现保持各机型原有语义：每相机独立自增，激光走的就是这段。
        /// 五金由专属子类覆写为工位级序号，基类行为不变。
        /// </summary>
        protected virtual bool TryAssignFrameId(ImageInfo image)
        {
            if (image.image_ID == 0)
            {
                image.Dispose();
                return false;
            }
            image.image_ID = nCurProImgId;
            nCurProImgId++;
            return true;
        }

        /// <summary>
        /// 当前帧是否允许进入帧队列。检查点在 TryAssignFrameId 之前：
        /// 拒绝的帧不占帧号、不产生待检，避免 PLC 永远等不到结论。
        /// 默认永远允许，激光/其它机型行为不变；五金按每相机/尺寸组内存预算覆写。
        /// </summary>
        protected virtual bool 允许接收新帧(ImageInfo image)
        {
            return true;
        }

        /// <summary>
        /// 帧入口是否已经关闭。默认 false，保持激光等机型原行为；
        /// 五金覆写为“门控不接受新帧”，关闭时一次清空驱动队列，避免只丢一张后继续积压。
        /// </summary>
        protected virtual bool ShouldDiscardAllQueuedImages()
        {
            return false;
        }

        /// <summary>相机取图回调进入/退出通知。默认空实现；五金用它统计回调在途数。</summary>
        protected virtual void OnFrameIntakeEnter()
        {
        }

        protected virtual void OnFrameIntakeExit()
        {
        }

        /// <summary>一次清空驱动队列中尚未验收的图，逐张释放。</summary>
        private void DrainQueuedGrabImages()
        {
            List<ImageInfo> pending = QueueGrabImage.DequeueAll();
            if (pending == null || pending.Count == 0) return;

            disposeImageCount += pending.Count;
            Log4netRecord.RunLog.Debug(strCamreaName + "批量销毁未验收图像 " + pending.Count +
                                        " 张，累计：" + disposeImageCount);
            foreach (ImageInfo image in pending)
            {
                image?.Dispose();
            }
        }

        /// <summary>
        /// 信号量已到上限时静默忽略：消费线程本来就会每 50ms 检查队列，
        /// 不依赖 Release 才能取到帧；抛 SemaphoreFullException 反而会把回调线程打断。
        /// </summary>
        private void ReleaseCamSemaphore()
        {
            try
            {
                semaphoreSlimCam.Release();
            }
            catch (SemaphoreFullException)
            {
            }
        }

        /// <summary>
        /// 回调数据处理
        /// </summary>
        public virtual void CallBackImgDataDeal()
        {
            OnFrameIntakeEnter();
            try
            {
                // 未运行或五金入口已关：一次清空所有已缓存图，避免只丢一张、残留随触发增长
                if (!Project.Instance.GetStates() || ShouldDiscardAllQueuedImages())
                {
                    DrainQueuedGrabImages();
                    return;
                }

                if (QueueGrabImage.Count == 0) return;

                disposeImageCount = 0;
                ImageInfo InfoImgInfo;
                try
                {
                    if (!QueueGrabImage.TryDequeue(out InfoImgInfo))
                    {
                        return;
                    }

                    if (InfoImgInfo != null)
                    {
                        // 积压超限/正在清场：在取号前丢弃，避免产生无结论的 Pending
                        if (!允许接收新帧(InfoImgInfo))
                        {
                            // 这里是“积压上限”的正常拒绝：保留已有积压，只丢当前一张。
                            // 入口整体关闭的情况已在上面的 ShouldDiscardAllQueuedImages 分支一次清空。
                            InfoImgInfo.Dispose();
                            return;
                        }

                        // 成功取图即恢复：下次来源再异常可再提醒一次
                        Frame_Core.业务类.AlertCenter.Dismiss("图像来源为空_" + strCamreaName);
                        Frame_Core.业务类.AlertCenter.Dismiss("图像来源异常_" + strCamreaName);
                        if (TryAssignFrameId(InfoImgInfo))
                        {
                            alreadyDealGrabImage.Enqueue(InfoImgInfo);
                            ReleaseCamSemaphore();
                        }
                    }
                    else
                    {
                        // 回调线程不能用模态框：无人值守时会永久阻塞取图链
                        Frame_Core.业务类.AlertCenter.RaiseOnce(
                            "图像来源为空_" + strCamreaName, "图像来源为空",
                            strCamreaName + "图像来源为空",
                            Frame_Core.业务类.AlertPriority.Error);
                    }
                }
                catch (Exception ee)
                {
                    Frame_Core.业务类.AlertCenter.RaiseOnce(
                        "图像来源异常_" + strCamreaName, "图像来源异常",
                        strCamreaName + "图像来源为空:" + ee,
                        Frame_Core.业务类.AlertPriority.Error);
                }
            }
            finally
            {
                OnFrameIntakeExit();
            }
        }

    }
}
