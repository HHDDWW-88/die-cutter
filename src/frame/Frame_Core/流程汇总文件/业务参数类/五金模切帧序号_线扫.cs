using System;

namespace Frame_Core.业务参数类
{
    /// <summary>
    /// 线扫工位帧号：上线、下线各自独立计数，互不校验。
    ///
    /// 真实工艺里上下线是两台独立相机，设备一运行就可能同时触发；产品未进入视野时
    /// 得到的是全黑图，由视觉流程判 NG。因此下线不再需要"不超过上线最新帧号"的约束，
    /// 也不再丢帧/钳位——两路各自按自己的触发次数 +1 即可。
    /// </summary>
    public sealed class LineScanFrameSequencer
    {
        private readonly object _sync = new object();
        private int _upFrameId;   // 最新已分配的上线帧号
        private int _downFrameId; // 最新已分配的下线帧号

        public int UpFrameId { get { lock (_sync) { return _upFrameId; } } }
        public int DownFrameId { get { lock (_sync) { return _downFrameId; } } }

        /// <summary>
        /// 下线分配帧号后的回调。仿真用它把下线接受的产品号交给尺寸工位。
        ///
        /// 上下线独立计数，这里不再比较上线帧号；尺寸只跟下线自己的号走，
        /// 物理顺序仍是 上线 → 下线 → 尺寸。
        /// </summary>
        public static Action<int> DownFrameAssigned;

        /// <summary>上线按下发号，永远成功。序号从 1 开始。</summary>
        public int NextUp()
        {
            int id;
            lock (_sync) { id = ++_upFrameId; }
            return id;
        }

        /// <summary>
        /// 下线独立发号，永远成功。与上线计数器互不读取、互不校验。
        /// 产品未到视野时相机仍会触发，这一帧由视觉流程按黑图判 NG。
        /// </summary>
        public int NextDown()
        {
            int id;
            lock (_sync) { id = ++_downFrameId; }

            // 回调放在锁外：仿真在回调里登记尺寸令牌，不能把它拖进序号器锁。
            NotifyDownAccepted(id);
            return id;
        }

        /// <summary>下线接受一帧后的回调（仿真用它给尺寸工位送产品令牌）。</summary>
        private static void NotifyDownAccepted(int frameId)
        {
            Action<int> handler = DownFrameAssigned;
            if (handler == null) return;

            // 回调在相机取图线程上执行：编排器异常不能沿回调链抛到 SimCamera 外层
            try { handler(frameId); }
            catch (Exception ex) { LogTool.AppLog.Error("下线产品令牌通知失败：" + ex); }
        }

        /// <summary>换卷/复位：两个工位各自归零，重新从 1 开始。</summary>
        public void Reset()
        {
            lock (_sync)
            {
                _upFrameId = 0;
                _downFrameId = 0;
            }
        }
    }
}