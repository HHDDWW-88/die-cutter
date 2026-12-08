using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Frame_Simulation.Log;

namespace Frame_Simulation.View
{
    /// <summary>
    /// Form_Simulation 的刷新部分。
    ///
    /// 状态全部靠"定时拉快照"，不靠事件推送：宿主那边是三条不同线程写的队列，
    /// 推事件过来还要在这里排队、去重，反而不如每 200ms 读一次快照简单可靠。
    /// 界面关掉不影响仿真，因为这里从不持有任何业务对象。
    /// </summary>
    public partial class Form_Simulation
    {
        private Timer _flushTimer;

        private long _lastBeatPulse = -1;
        private bool _beatOn;
        private DateTime _lastBeatAt = DateTime.MinValue;

        // 相机记录只保留最后一条：高频产能下不能每条都 BeginInvoke，否则 UI 消息队列会堆积
        private SimRecordItem _lastRecord;

        private void BindEvents()
        {
            if (_runtime == null) return;

            if (_runtime.Recorder != null) _runtime.Recorder.Recorded += OnRecorded;

            _flushTimer = new Timer { Interval = 200 };
            _flushTimer.Tick += (s, e) => { RefreshStations(); RefreshHeartbeat(); RefreshLastRecord(); RefreshTimings(); };
            _flushTimer.Start();
        }

        /// <summary>
        /// 记录只保留"最后一条"做单行提示：心跳已改为闪烁点，其余记录的价值在于
        /// 让人知道最近发生了什么，不需要历史列表。
        /// </summary>
        private void OnRecorded(SimRecordItem item)
        {
            if (item == null || item.Channel == SimRecordChannel.Plc) return;

            // 采集线程只写最后一条，由 200ms 定时器在 UI 线程取走并显示
            System.Threading.Volatile.Write(ref _lastRecord, item);
        }

        /// <summary>在 UI 线程更新状态行；文本没变就不赋值，避免无谓重绘。</summary>
        private void RefreshLastRecord()
        {
            if (_labCommon == null) return;

            SimRecordItem item = System.Threading.Volatile.Read(ref _lastRecord);
            if (item == null) return;

            string text = item.ToString();
            if (_labCommon.Text == text) return;
            _labCommon.Text = text;
        }

        private void RefreshStations()
        {
            IReadOnlyList<SimStationState> states = null;
            if (_runtime != null && _runtime.StationStateProvider != null)
            {
                try { states = _runtime.StationStateProvider(); }
                catch { states = null; }
            }

            for (int i = 0; i < 3; i++)
            {
                SimStationState s = states != null && i < states.Count ? states[i] : null;

                // 标题只写工位名（上线扫/下线扫/尺寸工位）。相机名不再拼进标题——
                // 按创建顺序取名字会取到别列的那台，标题就变成"上线扫 · 下线扫"这种两个工位的假象。
                // 相机改由正文第一行"相机"给出，且由宿主按角色填好。
                if (s != null && !string.IsNullOrEmpty(s.Name)) SetLabelText(_titleLabels[i], s.Name);

                SetLabelText(_stageLabels[i], s == null ? "未接入状态源" : FormatStage(s));
                SetLabelText(_queueLabels[i], s == null ? "—" : FormatQueue(s));

                // 颜色只在暂停状态变化时改；每拍无脑赋值会触发重绘，叠加深色背景就是闪烁。
                bool paused = s != null && s.QueueState == "已暂停";
                if (_queuePaused[i] != paused)
                {
                    _queuePaused[i] = paused;
                    if (paused) _queueLabels[i].ForeColor = Color.OrangeRed;
                    else _queueLabels[i].ResetForeColor();
                }
            }

            UpdatePlcLabel();
            UpdatePlcLinkButton();
            UpdateOperatorTriggerButton();
        }

        /// <summary>文本没变就不赋值；Label.Text 每次赋值都可能触发一次重绘。</summary>
        private static void SetLabelText(Label label, string text)
        {
            if (label == null) return;
            if (label.Text == text) return;
            label.Text = text;
        }

        private const int TimingRefreshMs = 500;
        private int _lastTimingTick;

        /// <summary>
        /// 三张耗时图：沿用“定时拉快照”，不订阅业务事件。
        /// 取快照失败时保持上一帧，不让异常打断 200ms 定时器。
        /// </summary>
        private void RefreshTimings()
        {
            if (_timingCharts == null || _runtime == null || _runtime.TimingProvider == null) return;

            // 三张图在 UI 线程同步渲染；限到 2Hz，避免高产能/调试器下把消息队列压死。
            int now = Environment.TickCount;
            if (unchecked(now - _lastTimingTick) < TimingRefreshMs) return;
            _lastTimingTick = now;

            IReadOnlyList<SimStationTimingState> states;
            try { states = _runtime.TimingProvider(); }
            catch { return; }

            if (states == null) return;

            for (int i = 0; i < _timingCharts.Length && i < states.Count; i++)
            {
                _timingCharts[i].Apply(states[i]);
            }
        }

        private static string FormatStage(SimStationState s)
        {
            string frameQueue = s.FrameQueueDepth < 0 ? "—" : s.FrameQueueDepth.ToString();
            return "相机      " + (string.IsNullOrEmpty(s.Cameras) ? "—" : s.Cameras) + Environment.NewLine +
                   "帧号      " + s.FrameId + Environment.NewLine +
                   "帧队列    " + frameQueue + Environment.NewLine +
                   "缓冲      " + (string.IsNullOrEmpty(s.BufferText) ? "—" : s.BufferText) + Environment.NewLine +
                   "丢帧      " + s.DroppedFrames + Environment.NewLine +
                   "状态      " + (string.IsNullOrEmpty(s.Stage) ? "—" : s.Stage);
        }

        private static string FormatQueue(SimStationState s)
        {
            return "深度      " + s.QueueDepth + " / " + s.QueueCapacity + Environment.NewLine +
                   "状态      " + (string.IsNullOrEmpty(s.QueueState) ? "—" : s.QueueState) + Environment.NewLine +
                   "队首帧号  " + (s.QueueHeadFrameId == 0 ? "—" : s.QueueHeadFrameId.ToString()) + Environment.NewLine +
                   "发送尝试  " + s.QueueHeadAttempts + Environment.NewLine +
                   "最近发出  " + (s.LastSentFrameId == 0 ? "—" : s.LastSentFrameId.ToString());
        }

        /// <summary>
        /// 心跳点：优先看专用心跳时间戳，变化即翻转一次颜色（五金固定 1 秒）；
        /// 没有专用来源时退回 PLC 服务端总收包计数（激光兜底）。
        /// 超过 3 秒没变化置灰——"不闪"本身就是要传达的信息。
        /// </summary>
        private void RefreshHeartbeat()
        {
            if (_runtime == null || _runtime.PlcLinkSuspended)
            {
                _heartbeat.BackColor = Color.Gainsboro;
                return;
            }

            long pulse;
            if (_runtime.HeartbeatPulseProvider != null)
            {
                try { pulse = _runtime.HeartbeatPulseProvider(); }
                catch { pulse = _lastBeatPulse; }
            }
            else if (_runtime.PlcServer != null)
            {
                pulse = _runtime.PlcServer.ReceivedCount;
            }
            else
            {
                _heartbeat.BackColor = Color.Gainsboro;
                return;
            }

            if (pulse != _lastBeatPulse)
            {
                _lastBeatPulse = pulse;
                _lastBeatAt = DateTime.Now;
                _beatOn = !_beatOn;
                _heartbeat.BackColor = _beatOn ? Color.SeaGreen : Color.LightGreen;
            }
            else if ((DateTime.Now - _lastBeatAt).TotalSeconds > 3)
            {
                _heartbeat.BackColor = Color.Gainsboro;
            }
        }

        private void ApplyCapacity()
        {
            if (_runtime == null) return;
            _runtime.SetCapacity((int)_numCapacity.Value);
            UpdateIntervalLabel();
        }

        private void UpdateIntervalLabel()
        {
            if (_runtime == null) { _labInterval.Text = ""; return; }
            _labInterval.Text = string.Format("≈ 每 {0} ms 一张", _runtime.Pacer.IntervalMs);
        }

        private void UpdatePlcLabel()
        {
            string text;
            Color color;

            if (_runtime != null && _runtime.PlcLinkSuspended)
            {
                text = "PLC：仿真断开";
                color = Color.Firebrick;
            }
            else if (_runtime == null || _runtime.PlcServer == null)
            {
                text = "PLC：未启动";
                color = Color.DimGray;
            }
            else
            {
                bool started = _runtime.PlcServer.IsStarted;
                text = started ? string.Format("PLC：监听 {0}", _runtime.PlcServer.Port) : "PLC：未启动";
                color = started ? Color.SeaGreen : Color.Firebrick;
            }

            SetLabelText(_labPlc, text);
            if (_labPlc != null && _labPlc.ForeColor != color) _labPlc.ForeColor = color;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_flushTimer != null) { _flushTimer.Stop(); _flushTimer.Dispose(); }
            if (_runtime != null && _runtime.Recorder != null) _runtime.Recorder.Recorded -= OnRecorded;
            base.OnFormClosed(e);
        }
    }
}