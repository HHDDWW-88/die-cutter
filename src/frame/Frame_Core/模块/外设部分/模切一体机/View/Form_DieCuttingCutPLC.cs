using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Frame_Core
{
    public partial class Form_DieCuttingCutPLC : Form
    {
        /// <summary>
        /// 直接持有基类：两种机型各有一个 PLC 服务实例、各有一份参数，
        /// 界面不该只认激光那一个（否则在五金机上点"连接"连的是激光的连接对象）。
        /// </summary>
        PLCCommunicationBase Server;

        /// <summary>心跳灯状态：跟随最近一次心跳成功时刻翻转，超 3 秒无变化置灰。</summary>
        private long _lastHeartbeatMs;
        private DateTime _lastHeartbeatAt = DateTime.MinValue;
        private bool _heartbeatOn;

        public Form_DieCuttingCutPLC(PLCCommunicationBase server)
        {
            InitializeComponent();
            FormStylingHook.Style(this);
            Server = server;
        }

        private void Form_DieCuttingCutPLC_Load(object sender, EventArgs e)
        {
            Text = $"PLC 通讯设置（{Project.Instance.systemInfo?.CraftType}）";
            ParamToView();
            RefreshHeartbeatLamp();
            timer_HeartbeatLamp.Start();
        }

        private void Form_DieCuttingCutPLC_FormClosed(object sender, FormClosedEventArgs e)
        {
            timer_HeartbeatLamp.Stop();
            timer_HeartbeatLamp.Dispose();
        }

        private void timer_HeartbeatLamp_Tick(object sender, EventArgs e)
        {
            RefreshHeartbeatLamp();
        }

        /// <summary>两种机型共用同一份心跳状态：五金/激光的空闲心跳都会上报到 PLC心跳状态。</summary>
        private void RefreshHeartbeatLamp()
        {
            if (Server == null || !Server.InitState)
            {
                SetHeartbeatLamp(Color.Gainsboro, "未连接", Color.DimGray);
                return;
            }

            long last = Frame_Core.业务参数类.PLC心跳状态.LastSuccessMs;
            if (last != _lastHeartbeatMs)
            {
                _lastHeartbeatMs = last;
                _lastHeartbeatAt = DateTime.Now;
                _heartbeatOn = !_heartbeatOn;
                SetHeartbeatLamp(_heartbeatOn ? Color.SeaGreen : Color.LightGreen, "心跳正常", Color.Green);
                return;
            }

            bool stale = _lastHeartbeatAt == DateTime.MinValue
                || (DateTime.Now - _lastHeartbeatAt).TotalSeconds > 3
                || Frame_Core.业务参数类.PLC心跳状态.IsTimedOut;
            if (stale)
            {
                SetHeartbeatLamp(Color.Gainsboro, "无心跳", Color.DimGray);
            }
        }

        private void SetHeartbeatLamp(Color color, string text, Color textColor)
        {
            panel_HeartbeatLamp.BackColor = color;
            label_HeartbeatState.Text = text;
            label_HeartbeatState.ForeColor = textColor;
        }

        public void ParamToView()
        {
            try
            {
                string[] comType = {
                  "Fins",
                   "CIP" ,
                    "S7"  ,
                     "ModbusTCP"  ,
                    };
                cbx_ComType.Items.Clear();
                cbx_ComType.DataSource = comType;

                cbx_ByteSelect.Items.Clear();
                cbx_ByteSelect.DataSource = Enum.GetValues(typeof(emDataFormat));


                cbx_ComType.SelectedIndex = Server.m_pLCDevParam.ComType;
                cbx_IsConnect.Checked = Server.m_pLCDevParam.IsConnect;
                cbx_ByteSelect.SelectedIndex = Server.m_pLCDevParam.nByteTrans;
                tbx_Local_IP.Text = Server.m_pLCDevParam.LocalPC_IP;
                tbx_Dev_IP.Text = Server.m_pLCDevParam.PLC_IP;
                num_DevPort.Value = Server.m_pLCDevParam.DevPort;
                chk_Reconnect.Checked = Server.m_pLCDevParam.AutoReconnect;
                num_ReconnectDelayMs.Value = Math.Max((int)num_ReconnectDelayMs.Minimum,
                    Math.Min((int)num_ReconnectDelayMs.Maximum, Server.m_pLCDevParam.ReconnectDelayMs));

                // 端到端超时只对五金有意义：激光通道不显示也不保存。
                PLCDevParam_五金 five = Server.m_pLCDevParam as PLCDevParam_五金;
                bool isFive = five != null;
                label_EndToEndTimeout.Visible = isFive;
                num_EndToEndTimeout.Visible = isFive;
                if (isFive)
                {
                    int timeout = Math.Max((int)num_EndToEndTimeout.Minimum,
                        Math.Min((int)num_EndToEndTimeout.Maximum, five.EndToEndTimeoutMs));
                    num_EndToEndTimeout.Value = timeout;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString());
            }
        }
        public void ViewToParam()
        {
            try
            {

                Server.m_pLCDevParam.ComType = cbx_ComType.SelectedIndex;
                Server.m_pLCDevParam.IsConnect = cbx_IsConnect.Checked;
                Server.m_pLCDevParam.nByteTrans = cbx_ByteSelect.SelectedIndex;
                Server.m_pLCDevParam.LocalPC_IP = tbx_Local_IP.Text.Replace(" ", "");
                Server.m_pLCDevParam.PLC_IP = tbx_Dev_IP.Text.Replace(" ", "");
                Server.m_pLCDevParam.DevPort = (int)num_DevPort.Value;
                Server.m_pLCDevParam.AutoReconnect = chk_Reconnect.Checked;
                Server.m_pLCDevParam.ReconnectDelayMs = (int)num_ReconnectDelayMs.Value;

                PLCDevParam_五金 five = Server.m_pLCDevParam as PLCDevParam_五金;
                if (five != null) five.EndToEndTimeoutMs = (int)num_EndToEndTimeout.Value;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.ToString());
            }
        }

        private void btn_Save_Click(object sender, EventArgs e)
        {
            ViewToParam();
            if (!Server.m_pLCDevParam.Save())
            {
                MessageBox.Show("参数保存失败");
                return;
            }
            // 热加载：连接字段变化才重连，仅超时变化不打断当前连接。
            IPlcChannel channel = Project.Instance.ActivePlcChannel;
            if (channel != null) channel.ApplyParams(Project.Instance);
            RefreshHeartbeatLamp();
        }


        private void btn_connectPLC_Click(object sender, EventArgs e)
        {
            // 先取界面值再连接，避免改完参数不点保存时仍用旧连接参数。
            ViewToParam();
            IPlcChannel channel = Project.Instance.ActivePlcChannel;
            if (channel != null) channel.Connect(Project.Instance);
            RefreshHeartbeatLamp();
        }

        private void btn_closePLC_Click(object sender, EventArgs e)
        {
            IPlcChannel channel = Project.Instance.ActivePlcChannel;
            if (channel != null) channel.Disconnect(Project.Instance);
            else Server.DisconnectManual();
            RefreshHeartbeatLamp();
        }
    }
}
