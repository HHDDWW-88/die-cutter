using DevMgmt.Light.Models;
using Frame_Core;
using FrameCommunity;
using LogTool;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 线程管理基类
    /// </summary>
    public class AThreadManageBase
    {
        public Thd_WorkClass thd_ImageShowAndSave = new Thd_WorkClass();

        public Thd_WorkClass thd_StopAlarm = new Thd_WorkClass();

        public Thd_WorkClass thd_LightControl = new Thd_WorkClass();

        public Thd_WorkClass thd_SimLoadImage = new Thd_WorkClass();

        public Thd_WorkClass thd_DataSave = new Thd_WorkClass();

        public Thd_WorkClass thd_DataProcess = new Thd_WorkClass();

        public Thd_WorkClass thd_Communication = new Thd_WorkClass();
        public virtual void InitThread()
        {

            TJBJInfo.Init();
            thd_StopAlarm.Start(50, "ThdStopAlarm");
            thd_StopAlarm.PerformWork -= StopAlarm;
            thd_StopAlarm.PerformWork += StopAlarm;

            // 不需要光源的机型（五金）不启动光源控制线程
            if (Project.Instance.UsesLight)
            {
                thd_LightControl.Start(500, "ThdLightControl");
                thd_LightControl.PerformWork -= LightControl;
                thd_LightControl.PerformWork += LightControl;
            }

            //thd_SimLoadImage.Start(300, "ThdSimLoadImage");
            //thd_SimLoadImage.PerformWork -= SimLoadImage;
            //thd_SimLoadImage.PerformWork += SimLoadImage;
        }


        /// <summary>
        /// 只消费 TJBJInfo 已接受的报警事件：不再扫描/改写报警状态，
        /// 去重与节流已由 TJBJInfo 内的 AlertPolicyCore 完成，持续故障不会每拍重复入队。
        /// </summary>
        public void StopAlarm()
        {
            try
            {
                List<StopAlarmMessage> stopMessages = TJBJInfo.m_qStopInfos.DequeueAll();
                List<StopAlarmMessage> alarmMessages = TJBJInfo.m_qAlarmInfos.DequeueAll();

                DrainAcceptedAlarms(stopMessages, "Stop");
                DrainAcceptedAlarms(alarmMessages, "Alarm");

                // 弹窗显示（保持原有串行模态确认）
                if (!ShowStopAlarm_Flag)
                {
                    if (stopAlarmMessageShow.Count > 0)
                    {
                        StopAlarmMessage stopAlarmessage = stopAlarmMessageShow.Dequeue();
                        switch (stopAlarmessage.Alarm_ShowType)
                        {
                            case AlarmShowType.弹窗确认:
                                ShowStopAlarm_Flag = true;
                                Task.Run(() =>
                                {
                                    ShowStopAlarm(stopAlarmessage);
                                });
                                break;
                            case AlarmShowType.权限确认:
                                break;
                            case AlarmShowType.刷卡确认:
                                break;
                            default:
                                break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Error(ex);
            }
        }

        /// <summary>处理一批已接受报警：发送停机报警、写停机报警日志、进报警页与弹窗队列。</summary>
        private void DrainAcceptedAlarms(List<StopAlarmMessage> messages, string kind)
        {
            if (messages == null || messages.Count == 0) return;

            List<string> tempInfoList = new List<string>();
            for (int i = 0; i < messages.Count; i++)
            {
                StopAlarmMessage message = messages[i];
                if (message == null) continue;

                string tempInfo = $"[{message.time}-{kind}]-[{message.name}--{message.currentLanguageName}]" + "---" + $"[{message.describe}]";
                tempInfoList.Add(tempInfo);

                // 原逻辑每处理一条停机/报警都会通知主设备；保持同等副作用。
                ProjectFactory.F_Server?.WorkServerBase?.SendStopAlarm(message.describe);
                ProjectFactory.F_Server?.WorkServerBase?.SendStopAlarm(30);

                AddShowStopAlarmInfo(message);
                MessageNotify.AddStopAlarm(message);
            }

            if (tempInfoList.Count > 0)
            {
                TJBJInfo.fileOperationINI.Write_SendLog_ini(TJBJInfo.TJBJInfoPath, tempInfoList, "\r\n");
            }
        }

        QueuePackage<StopAlarmMessage> stopAlarmMessageShow = new QueuePackage<StopAlarmMessage>();

        public void AddShowStopAlarmInfo(StopAlarmMessage stopAlarmessage)
        {
            stopAlarmMessageShow.Enqueue(stopAlarmessage, 20, true);
        }
        bool ShowStopAlarm_Flag = false;
        public void ShowStopAlarm(StopAlarmMessage stopAlarmessage)
        {
            using (Form_StopAlarm form = new Form_StopAlarm(stopAlarmessage))
            {
                form.StartPosition = FormStartPosition.CenterScreen;
                form.ShowDialog();
            }
            ShowStopAlarm_Flag = false;
        }


        public void LightControl()
        {
            try
            {
                thd_LightControl.m_semaphore.Wait();
                if (Project.Instance.LightOnOff) Project.Instance.M_LightControllerParam.l_LightControllerDevs.OpenAllLight();
                else Project.Instance.M_LightControllerParam.l_LightControllerDevs.ColseAllLight();
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Error(ex);
            }
        }


    }
}
