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
            Server.m_pLCDevParam.Save();
        }


        private void btn_connectPLC_Click(object sender, EventArgs e)
        {
            // 手动连接也要带上五金端到端超时，否则会退回 HSL 默认的 5000/10000ms。
            PLCDevParam_五金 five = Server.m_pLCDevParam as PLCDevParam_五金;
            int timeoutMs = five == null ? 0 : Math.Max(50, five.EndToEndTimeoutMs);
            Server.Connect(Server.m_pLCDevParam.IsConnect, Server.m_pLCDevParam.GetPLCType(), (CommunicationProtocolEnum)Server.m_pLCDevParam.ComType,
                     Server.m_pLCDevParam.PLC_IP,  Server.m_pLCDevParam.DevPort, (emDataFormat) Server.m_pLCDevParam.nByteTrans,
                     resultWriteTimeoutMs: timeoutMs);
        }

        private void btn_closePLC_Click(object sender, EventArgs e)
        {
            Server.Disconnect();
        }
    }
}
