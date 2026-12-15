using HalconDotNet;
using LogTool;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ViewROI3;
using Frame_Core.业务类;

namespace Frame_Core
{
    public static class PointInspectionWorks
    {
        public static FileOperationINI FileOperationINI = new FileOperationINI();

        /// <summary>
        /// 初始化点检功能
        /// </summary>
        /// <param name="M_CameraRelevancies"></param>
        public static void InitPointInspectionFunction()
        {
            // 相机未配置时（全新机器或 AllCamParam 为空）没有相机相关性对象，
            // 这里只是重置点检状态，拿不到就跳过——是否可用由后续流程校验去提示。
            SetDefectStateIgnored(0);
            SetDefectStateIgnored(1);

            if (Project.Instance.M_param_PointInspection != null)
            {
                Project.Instance.M_param_PointInspection.InitFinishEN = true;
            }
        }

        private static void SetDefectStateIgnored(int cameraIndex)
        {
            CameraRelevancy relevancy = Service_Camera.Get_CameraRelevancy(cameraIndex);
            if (relevancy == null || relevancy.m_PointInspectionStateParam == null) return;

            relevancy.m_PointInspectionStateParam.PointInspectionState_Defect = (int)PointInspectionStateEnum.已忽略;
        }

        /// <summary>
        /// 点检提示
        /// </summary>
        public static void PointInspectionHint()
        {
            try
            {
                if (!Project.Instance.M_param_PointInspection.InitFinishEN) return;
                if (Project.Instance.M_param_PointInspection.djEnabled)
                {
                    DateTime currentTime = DateTime.Now;
                    TimeSpan currentTimePart = currentTime.TimeOfDay;

                    TimeSpan BaibanTimePart = Project.Instance.M_param_PointInspection.djCaliTimeBaiban.TimeOfDay;
                    TimeSpan YeBanTimePart = Project.Instance.M_param_PointInspection.djCaliTimeYeBan.TimeOfDay;

                    //进入白班时间段
                    if (currentTimePart.Subtract(BaibanTimePart).TotalSeconds > 0 && currentTimePart.Subtract(BaibanTimePart).TotalHours < 1)
                    {
                        //复位点检完成标志
                        foreach (var item in Service_Camera.Get_AllCameraRelevancyList())
                        {
                            ///上一次点检时间超过1小时，进入白班或夜班时间段判断是否需要点检
                            DateTime lastOKTime_Size = item.m_PointInspectionStateParam.djLastOKTime_Size;
                            if (currentTime.Subtract(lastOKTime_Size).TotalHours >= 1)
                            {
                                if (item.m_PointInspectionStateParam.PointInspectionState_Size != (int)PointInspectionStateEnum.已忽略)
                                    item.m_PointInspectionStateParam.PointInspectionState_Size = (int)PointInspectionStateEnum.未点检;
                            }

                            ///上一次点检时间超过1小时，进入白班或夜班时间段判断是否需要点检
                            DateTime lastOKTime_Defect = item.m_PointInspectionStateParam.djLastOKTime_Defect;
                            if (currentTime.Subtract(lastOKTime_Defect).TotalHours >= 1)
                            {
                                if (item.m_PointInspectionStateParam.PointInspectionState_Defect != (int)PointInspectionStateEnum.已忽略)
                                    item.m_PointInspectionStateParam.PointInspectionState_Defect = (int)PointInspectionStateEnum.未点检;
                            }
                        }
                    }
                    //进入夜班时间段
                    else if (currentTimePart.Subtract(YeBanTimePart).TotalSeconds > 0 && currentTimePart.Subtract(YeBanTimePart).TotalHours < 1)
                    {
                        //复位点检完成标志
                        foreach (var item in Service_Camera.Get_AllCameraRelevancyList())
                        {
                            ///上一次点检时间超过1小时，进入白班或夜班时间段判断是否需要点检
                            DateTime lastOKTime_Size = item.m_PointInspectionStateParam.djLastOKTime_Size;
                            if (currentTime.Subtract(lastOKTime_Size).TotalHours >= 1)
                            {
                                if (item.m_PointInspectionStateParam.PointInspectionState_Size != (int)PointInspectionStateEnum.已忽略)
                                    item.m_PointInspectionStateParam.PointInspectionState_Size = (int)PointInspectionStateEnum.未点检;
                            }

                            ///上一次点检时间超过1小时，进入白班或夜班时间段判断是否需要点检
                            DateTime lastOKTime_Defect = item.m_PointInspectionStateParam.djLastOKTime_Defect;
                            if (currentTime.Subtract(lastOKTime_Defect).TotalHours >= 1)
                            {
                                if (item.m_PointInspectionStateParam.PointInspectionState_Defect != (int)PointInspectionStateEnum.已忽略)
                                    item.m_PointInspectionStateParam.PointInspectionState_Defect = (int)PointInspectionStateEnum.未点检;
                            }
                        }
                    }


                    // 未点检期间按节流窗口提醒；点检完成后解除抑制，下次到期重新弹。
                    if (!GetSizePointInspectionResult())
                    {
                        TJBJInfo.AlarmWriteState(AlarmName.已到点检时间请进行尺寸点检操作, "点检提示", StopAlarmStateEnum.报警, "",
                            AlertRepeatPolicy.Throttled, AlertThrottle.PeriodicReminderMs);
                    }
                    else
                    {
                        TJBJInfo.AlarmClear(AlarmName.已到点检时间请进行尺寸点检操作, "点检提示");
                    }

                    if (!GetDefectPointInspectionResult())
                    {
                        TJBJInfo.AlarmWriteState(AlarmName.已到点检时间请进行缺陷点检操作, "点检提示", StopAlarmStateEnum.报警, "",
                            AlertRepeatPolicy.Throttled, AlertThrottle.PeriodicReminderMs);
                    }
                    else
                    {
                        TJBJInfo.AlarmClear(AlarmName.已到点检时间请进行缺陷点检操作, "点检提示");
                    }
                }
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Error(ex);
            }
        }

        /// <summary>
        /// 获取点检结果
        /// </summary>
        /// <returns></returns>
        public static bool GetPointInspectionResult()
        {
            try
            {
                ////判断是否点检完成
                if (Project.Instance.M_param_PointInspection.djEnabled)
                {
                    return GetSizePointInspectionResult() && GetDefectPointInspectionResult();
                }
                //未启用返回true
                else
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Error(ex);
            }
            return false;
        }

        /// <summary>
        /// 获取尺寸点检结果
        /// </summary>
        /// <returns></returns>
        public static bool GetSizePointInspectionResult()
        {
            try
            {
              
                bool result = true;
                foreach (var item in Service_Camera.Get_AllCameraRelevancyList())
                {
                    bool b = true;
                    if ((item.m_PointInspectionStateParam.PointInspectionState_Size == (int)PointInspectionStateEnum.已忽略) ||
                        (item.m_PointInspectionStateParam.PointInspectionState_Size == (int)PointInspectionStateEnum.点检成功))
                    {
                        b = true;
                    }
                    else
                    {
                        b = false;
                    }
                    result &= b;
                }
                return result;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Error(ex);
            }
            return false;
        }

        /// <summary>
        /// 获取缺陷点检结果
        /// </summary>
        /// <returns></returns>
        public static bool GetDefectPointInspectionResult()
        {
            try
            {

                bool result = true;
                foreach (var item in Service_Camera.Get_AllCameraRelevancyList())
                {
                    bool b = true;
                    if ((item.m_PointInspectionStateParam.PointInspectionState_Defect == (int)PointInspectionStateEnum.已忽略) ||
                        (item.m_PointInspectionStateParam.PointInspectionState_Defect == (int)PointInspectionStateEnum.点检成功))
                    {
                        b = true;
                    }
                    else
                    {
                        b = false;
                    }
                    result &= b;
                }
                return result;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Error(ex);
            }
            return false;
        }

    
    }
}
