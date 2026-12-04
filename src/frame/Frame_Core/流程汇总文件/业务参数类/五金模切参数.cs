using Frame_Core.业务类;
using FrameCommunity.Data;
using System;
using System.Collections.Generic;

namespace Frame_Core.业务参数类
{
    /// <summary>线扫相机的安装位置。安装位置决定它在帧号链路里的角色。</summary>
    public enum 线扫安装位
    {
        上线 = 0,
        下线 = 1,
    }

    /// <summary>
    /// 五金线扫相机（模切主 / 从）的业务参数。
    ///
    /// 与基类的唯一差别是帧号来源：上线、下线两个独立工位各自自增。
    /// 入队、销毁、信号量这些既有逻辑仍由基类执行，这里只决定"这一帧要不要、号是多少"。
    /// </summary>
    public sealed class 五金模切LineScanParam : DieCutParam
    {
        private readonly 线扫安装位 _side;
        private readonly FrameTriggerGate _gate = new FrameTriggerGate(50);

        public 五金模切LineScanParam(string cameraName, 线扫安装位 side)
            : base(cameraName)
        {
            _side = side;
        }

        /// <summary>本路线扫对应的工位，供取图流程登记处理耗时。</summary>
        public 五金模切帧序号.FrameStation Station
        {
            get
            {
                return _side == 线扫安装位.上线
                    ? 五金模切帧序号.FrameStation.上线扫
                    : 五金模切帧序号.FrameStation.下线扫;
            }
        }

        protected override bool TryAssignFrameId(ImageInfo image)
        {
            // 相机没给出有效图（与基类同口径），直接不要；拒绝方负责释放
            if (image.image_ID == 0)
            {
                image.Dispose();
                return false;
            }

            // 50ms 内的重复触发属于正常抖动：不占号、不提示，图必须释放
            if (!_gate.Accept())
            {
                image.Dispose();
                return false;
            }

            // 上下线两个独立工位：各自自增，互不校验。
            // 产品未到视野时这一帧是黑图，交由 EA 流程判 NG，不在这里丢帧。
            int frameId = _side == 线扫安装位.上线
                ? 五金模切帧序号.LineScan.NextUp()
                : 五金模切帧序号.LineScan.NextDown();

            image.image_ID = frameId;
            五金模切帧序号.Register(frameId, _side == 线扫安装位.上线
                ? 五金模切帧序号.FrameStation.上线扫
                : 五金模切帧序号.FrameStation.下线扫);

            if (_side == 线扫安装位.上线)
            {
                五金模切帧序号.ProductEnteredLineScan();
            }

            return true;
        }

        /// <summary>每相机内存预算：待处理帧 + 新帧不超过 MaxPendingMegabytes。</summary>
        protected override bool 允许接收新帧(ImageInfo image)
        {
            五金模切帧速率.NoteTrigger(_side == 线扫安装位.上线
                ? 五金模切帧序号.FrameStation.上线扫
                : 五金模切帧序号.FrameStation.下线扫);
            long bytes = ResolveFrameBytes(image);
            if (bytes <= 0) return true;          // 尺寸未知：放行，下一帧重算
            int mb = MaxPendingMegabytes;
            if (mb <= 0) return true;             // 未配置由开始校验拦截，运行中不静默丢帧

            int pending = QueueGrabImage.Count + alreadyDealGrabImage.Count;
            long queued = (long)pending * bytes;
            if (五金模切内存预算.Fits(queued, bytes, mb))
            {
                if (queued + bytes < (long)mb * 1024L * 1024L / 2)
                    五金模切帧门控.ResetDropAlert(DisplayName ?? strCamreaName);
                return true;
            }

            NoteDroppedFrame();
            五金模切帧门控.NoteDropped(DisplayName ?? strCamreaName, "线扫缓冲已满");
            return false;
        }

        protected override bool ShouldDiscardAllQueuedImages()
        {
            return !五金模切帧门控.Accepting;
        }

        protected override void OnFrameIntakeEnter()
        {
            五金模切帧门控.EnterCallback();
        }

        protected override void OnFrameIntakeExit()
        {
            五金模切帧门控.ExitCallback();
        }

        public override void Dispose()
        {
            _gate.Reset();
            base.Dispose();
        }
    }

    /// <summary>
    /// 五金尺寸相机（尺寸 1/2/3）的业务参数。
    ///
    /// 帧号由尺寸工位的组窗口统一分配：三路在同一窗口内到达就复用同一个号，
    /// 合并槽才能通过比较帧号发现"三路处理的不是同一片"。
    /// </summary>
    public sealed class 五金模切SizeParam : SizeDetectParam
    {
        private readonly FrameTriggerGate _gate = new FrameTriggerGate(50);

        private static readonly object _registrySync = new object();
        private static readonly List<WeakReference> _registry = new List<WeakReference>();

        public 五金模切SizeParam(string cameraName)
            : base(cameraName)
        {
            lock (_registrySync)
            {
                _registry.RemoveAll(w => !w.IsAlive);
                _registry.Add(new WeakReference(this));
            }
        }

        private static List<五金模切SizeParam> AliveSizeParams()
        {
            List<五金模切SizeParam> list = new List<五金模切SizeParam>();
            lock (_registrySync)
            {
                _registry.RemoveAll(w => !w.IsAlive);
                foreach (WeakReference wr in _registry)
                {
                    var param = wr.Target as 五金模切SizeParam;
                    if (param != null) list.Add(param);
                }
            }
            return list;
        }

        protected override bool TryAssignFrameId(ImageInfo image)
        {
            if (image.image_ID == 0)
            {
                image.Dispose();
                return false;
            }

            if (!_gate.Accept())
            {
                image.Dispose();
                return false;
            }

            int frameId = 五金模切帧序号.Size.Acquire(strCamreaName);
            if (frameId <= 0)
            {
                // 仿真令牌空/尺寸先到：没有可用产品号，丢弃这一帧，不能把 0 写进 image_ID 并登记
                image.Dispose();
                return false;
            }

            image.image_ID = frameId;
            五金模切帧序号.Register(frameId, 五金模切帧序号.FrameStation.尺寸);
            五金模切帧序号.ProductReachedSize(frameId);
            return true;
        }

        /// <summary>尺寸三路共享预算：三路待处理字节 + 新帧 ≤ min(三路预算)。</summary>
        protected override bool 允许接收新帧(ImageInfo image)
        {
            五金模切帧速率.NoteTrigger(五金模切帧序号.FrameStation.尺寸);
            long bytes = ResolveFrameBytes(image);
            if (bytes <= 0) return true;
            int mb = 五金模切内存预算读取.GetSizeGroupMegabytes();
            if (mb <= 0) return true;

            long queued = 0;
            foreach (五金模切SizeParam param in AliveSizeParams())
            {
                long fb = param.CachedFrameBytes > 0 ? param.CachedFrameBytes : bytes;
                queued += (long)(param.QueueGrabImage.Count + param.alreadyDealGrabImage.Count) * fb;
            }

            if (五金模切内存预算.Fits(queued, bytes, mb))
            {
                if (queued + bytes < (long)mb * 1024L * 1024L / 2)
                    五金模切帧门控.ResetDropAlert(DisplayName ?? strCamreaName);
                return true;
            }

            // 一路丢帧即撤销本片所在组：本组按缺路超时/NG，下一片新号，避免跨片复用。
            五金模切帧序号.Size.AbortWindow(strCamreaName);
            NoteDroppedFrame();
            五金模切帧门控.NoteDropped(DisplayName ?? strCamreaName, "尺寸组缓冲已满");
            return false;
        }

        protected override bool ShouldDiscardAllQueuedImages()
        {
            return !五金模切帧门控.Accepting;
        }

        protected override void OnFrameIntakeEnter()
        {
            五金模切帧门控.EnterCallback();
        }

        protected override void OnFrameIntakeExit()
        {
            五金模切帧门控.ExitCallback();
        }

        public override void Dispose()
        {
            _gate.Reset();
            base.Dispose();
        }
    }
}