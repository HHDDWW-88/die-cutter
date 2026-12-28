using DefectRuleClassifier.Core.Models;
using Extensions;
using Frame_Core;
using Frame_Core.pluginParams;
using Frame_Core.业务参数类;
using Frame_Core.流程汇总文件.产品类;
using FrameCommunity.Data;
using HalconDotNet;
using LogTool;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Frame_Core.业务类
{
    /// <summary>
    /// 五金模切的流程内容：裁图 / 极片 EA / 极片尺寸（含带极耳）。
    ///
    /// 这一份是从 DieCutProDevice 复制过来的，刻意保持独立：激光模切改流程时不会连带改动五金，
    /// 反之亦然。与激光的差异只允许出现在下面三处，改的时候请只改这三处：
    ///   1. 相机号一律取 process.processInfo.CameraID（激光的裁图流程用 ProcessID 推相机号）；
    ///   2. 配方类型是 CraftParam_DieCutBase（激光写的是 CraftParam_DieCuttingCut）；
    ///   3. 没有纠偏流程。
    /// </summary>
    partial class 五金模切ProDevice
    {
        public void InitCropProcess(Process process)
        {
            process.m_ModuleObjList.Clear();
            int ProcessID = process.processInfo.ProcessID;
            try
            {

                string pluginName;
                IPlugin Plugin;

                pluginName = "图像裁切工具(槽位，侧基准边)";
                IPlugin PluginCropLength = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                PluginCropLength.moduleInfo.ModuleName = "拼大图模块";
                PluginCropLength.moduleInfo.PluginName = pluginName;
                ParamsCropPart CropSideLengthParams = PluginCropLength.PluginParams as ParamsCropPart; //里氏转换
                CropSideLengthParams.CropShaftCol = 0;
                CropSideLengthParams.CropShaftRow = 0;
                process.AddModuleObj(PluginCropLength);

                //基准边，用与涂层定位使用
                ParamsMeasureLine Params;
                pluginName = "直线抓边工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "涂层抓边定位";
                Plugin.moduleInfo.PluginName = pluginName;
                Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);


                pluginName = "两线交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "精定位交点模块";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsFindIntersection paramsFindIntersection = Plugin.PluginParams as ParamsFindIntersection;
                process.AddModuleObj(Plugin);

                pluginName = "图像裁切工具(槽位，侧基准边)";
                IPlugin PluginCropSmall = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                PluginCropSmall.moduleInfo.ModuleName = "拼小图模块";
                PluginCropSmall.moduleInfo.PluginName = pluginName;
                ParamsCropPart CropSideSmallParams = PluginCropSmall.PluginParams as ParamsCropPart; //里氏转换
                CropSideSmallParams.CropShaftCol = 0;
                CropSideSmallParams.CropShaftRow = 0;
                process.AddModuleObj(PluginCropSmall);

                //pluginName = "模板匹配工具";
                //IPlugin PluginMatch = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                //PluginMatch.moduleInfo.ModuleName = "极耳&&Mark匹配";
                //PluginMatch.moduleInfo.PluginName = pluginName;
                //ParamsTemplateMatch paramsTemplateMatch = PluginMatch.PluginParams as ParamsTemplateMatch; //里氏转换
                //process.AddModuleObj(PluginMatch);


                //pluginName = "凸点测量检测";
                //IPlugin PluginReusableMeasure = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                //PluginReusableMeasure.moduleInfo.ModuleName = "精定位模块";
                //PluginReusableMeasure.moduleInfo.ModuleRemarks = "凸点测量检测插件&&精定位模块";
                //PluginReusableMeasure.moduleInfo.PluginName = pluginName;
                //ParamsReusableMeasureDetect paramsReusableMeasureDetect = PluginReusableMeasure.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                //process.AddModuleObj(PluginReusableMeasure);



            }
            catch (Exception ee)
            {
                MessageNotify.AddErrorLog($"流程{ProcessID}__IniBaseCropProcess()方法异常\n+{ee.ToString()}");
                // throw;
            }
        }

        //初始化流程
        /// <summary>
        /// 线扫相机处理流程-裁拼图从相机
        /// </summary>
        /// <param name="process"></param>

        public void InitEaProcess(Process process)
        {

            //接工艺，判断阴阳机型，0，阴极（带AT），1，阳极（不带AT）,统一右侧为极耳侧
            int PoleMode = (int)m_craft.Electrode;
            process.m_ModuleObjList.Clear();
            int ProcessID = process.processInfo.ProcessID;
            int tabISLeft = m_craft.Get_GlobalVariableItem("极耳在左侧").Value.ToInt();

            try
            {

                string pluginName;
                IPlugin Plugin;

                //基准边，用与涂层定位使用
                ParamsMeasureLine Params;
                pluginName = "直线抓边工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "左侧涂层抓边定位";
                Plugin.moduleInfo.PluginName = pluginName;
                Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);

                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "右侧涂层抓边定位";
                Plugin.moduleInfo.PluginName = pluginName;
                Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);


                //Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                //Plugin.moduleInfo.ModuleName = "极耳抓边定位";
                //Plugin.moduleInfo.PluginName = pluginName;
                //Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                //process.AddModuleObj(Plugin);

                // AT 插件常驻创建：关闭时由 IsModuleDisabledByCraft 灰显，并由运行期 if(isAT) 跳过执行
                pluginName = "直线抓边工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "AT抓边定位";
                Plugin.moduleInfo.PluginName = pluginName;
                Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "AT漏金属检测模块";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsBlobAnalysis paramsATBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);




              /*  pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "边缘破损检测模块";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsBlobAnalysis paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);*/



                pluginName = "涂布缺陷检测";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "涂布检测";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsDefectCoat paramsDefectCoat = Plugin.PluginParams as ParamsDefectCoat; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "边缘检测工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "边缘破损检测";
                Plugin.moduleInfo.PluginName = pluginName;
                process.AddModuleObj(Plugin);


            }
            catch (Exception ee)
            {
                MessageNotify.AddErrorLog($"流程{ProcessID}__InitEAProcess()方法异常\n+{ee.ToString()}");
                // throw;
            }
        }
        /// <summary>
        /// 不带极耳侧
        /// </summary>
        /// <param name="process"></param>

        public void InitSizeProcess(Process process)
        {
            process.m_ModuleObjList.Clear();
            int ProcessID = process.processInfo.ProcessID;
            string pluginName;
            IPlugin Plugin;
            try
            {
                pluginName = "CAC运行标定";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "棋盘格标定";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsCACRunCalibration paramsCACRunCalibration = Plugin.PluginParams as ParamsCACRunCalibration;
                process.AddModuleObj(Plugin);

                //粗定位交点工具
                pluginName = "两线交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "粗定位工具";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsFindIntersection paramsFindIntersection = Plugin.PluginParams as ParamsFindIntersection;
                process.AddModuleObj(Plugin);

                pluginName = "凸点测量检测";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "V角凸点1";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsReusableMeasureDetect paramsReusableMeasureDetect = Plugin.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "凸点测量检测";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "V角凸点2";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsReusableMeasureDetect = Plugin.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极片有无";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsBlobAnalysis paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "顶部V角检测有无";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "圆角翻折检测";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);

            }
            catch (Exception ee)
            {
                MessageNotify.AddErrorLog($"流程{ProcessID}__InitSizeProcess()方法异常\n+{ee.ToString()}");
                // throw;
            }

        }

        //带极耳侧

        public void InitSizeTabProcess(Process process)
        {
            //接工艺，判断阴阳机型，0，阴极（带AT），1，阳极（不带AT）,统一右侧为极耳侧
            int PoleMode = 0;
            process.m_ModuleObjList.Clear();
            int ProcessID = process.processInfo.ProcessID;
            int tabISLeft = m_craft.Get_GlobalVariableItem("极耳在左侧").Value.ToInt();

            try
            {

                string pluginName;
                IPlugin Plugin;

                pluginName = "CAC运行标定";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "棋盘格标定";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsCACRunCalibration paramsCACRunCalibration = Plugin.PluginParams as ParamsCACRunCalibration;
                process.AddModuleObj(Plugin);


                //粗定位交点工具
                pluginName = "两线交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "粗定位工具";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsFindIntersection paramsFindIntersection = Plugin.PluginParams as ParamsFindIntersection;
                process.AddModuleObj(Plugin);

                //粗定位交点工具
                pluginName = "两线交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳左侧交点";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsFindIntersection = Plugin.PluginParams as ParamsFindIntersection;
                process.AddModuleObj(Plugin);

                pluginName = "直线抓边工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极片右侧抓边";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsMeasureLine Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "直线抓边工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳右侧抓边";
                Plugin.moduleInfo.PluginName = pluginName;
                Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);


                // AT 插件常驻创建：关闭时由 IsModuleDisabledByCraft 灰显，并由运行期 if(isAT) 跳过执行
                pluginName = "直线抓边工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极片AT抓边";
                Plugin.moduleInfo.PluginName = pluginName;
                Params = Plugin.PluginParams as ParamsMeasureLine; //里氏转换
                process.AddModuleObj(Plugin);



                pluginName = "组合交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳右侧组合交点";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsCombPoint paramsCombPoint = Plugin.PluginParams as ParamsCombPoint;
                process.AddModuleObj(Plugin);


                pluginName = "组合交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极片右侧组合交点";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsCombPoint = Plugin.PluginParams as ParamsCombPoint;
                process.AddModuleObj(Plugin);

                pluginName = "组合交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳左根部组合交点";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsCombPoint = Plugin.PluginParams as ParamsCombPoint;
                process.AddModuleObj(Plugin);


                pluginName = "组合交点工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳右根部组合交点";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsCombPoint = Plugin.PluginParams as ParamsCombPoint;
                process.AddModuleObj(Plugin);

                //pluginName = "凸点测量检测";
                //Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                //Plugin.moduleInfo.ModuleName = "左侧V角凸点1";
                //Plugin.moduleInfo.PluginName = pluginName;
                //ParamsReusableMeasureDetect paramsReusableMeasureDetect = Plugin.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                //process.AddModuleObj(Plugin);

                //pluginName = "凸点测量检测";
                //Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                //Plugin.moduleInfo.ModuleName = "左侧V角凸点2";
                //Plugin.moduleInfo.PluginName = pluginName;
                //paramsReusableMeasureDetect = Plugin.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                //process.AddModuleObj(Plugin);

                pluginName = "凸点测量检测";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "右侧V角凸点1";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsReusableMeasureDetect paramsReusableMeasureDetect = Plugin.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "凸点测量检测";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "右侧V角凸点2";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsReusableMeasureDetect = Plugin.PluginParams as ParamsReusableMeasureDetect; //里氏转换
                process.AddModuleObj(Plugin);

                //pluginName = "Blob分析工具";
                //Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                //Plugin.moduleInfo.ModuleName = "左底部V角检测有无";
                //Plugin.moduleInfo.PluginName = pluginName;
                //ParamsBlobAnalysis paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                //process.AddModuleObj(Plugin);

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "右底部V角检测有无";
                Plugin.moduleInfo.PluginName = pluginName;
                ParamsBlobAnalysis paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极片有无";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);


                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳翻折检测";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);


                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳余料检测";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);

                /* pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "极耳涂布内翻检测";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin); */

                pluginName = "Blob分析工具";
                Plugin = PluginService.GetInstance<IPlugin>(PluginService.pluginsDictionary[pluginName].PluginsBuildName);
                Plugin.moduleInfo.ModuleName = "圆角翻折检测";
                Plugin.moduleInfo.PluginName = pluginName;
                paramsBlobAnalysis = Plugin.PluginParams as ParamsBlobAnalysis; //里氏转换
                process.AddModuleObj(Plugin);


            }
            catch (Exception ee)
            {
                MessageNotify.AddErrorLog($"流程{ProcessID}__InitSizePoleEarProcss()方法异常\n+{ee.ToString()}");
                //throw;
            }
        }


        /// <summary>
        /// 线扫相机裁图流程（主/从共用，相机号取流程的 CameraID）
        /// </summary>
        /// <param name="process"></param>

        public void RunCropProcess(Process process)
        {
            // catch 里要用：帧出队之后才有帧号；只有确认产出了 EA 图才由 EA 流程结算，
            // 否则裁图异常的那一帧没有任何人会给它结论
            int camID = 0;
            DieCutParam ProParam相机模切业务 = null;
            ImageInfo InfoImgInfo = null;
            bool eaEnqueued = false;
            bool infoHandedToEa = false;          // InfoImgInfo 本身交给了 EA 队列（首片分支）
            bool infoDelivered = false;           // 窗口已交给 Server 队列（所有权转移）
            bool frameImageAssignedToWindow = false; // 原图已挂到显示窗口
            HObject poolImage = null;             // 两帧拼图池导出的外部图；未投递时 catch 归还
            try
            {
                int ProcessID = process.processInfo.ProcessID;
                // 五金：相机号取流程声明，不从流程 ID 推——流程清单顺序变了也不会读错相机
                camID = process.processInfo.CameraID;
                int CurCamSide = camID;
                //设置当前流程绑定核
                SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(SetCpuID(ProcessID)));
                //标定系数
                double Calipix_y = Service_Camera.GetCam_CalibrationValue_Y(camID);
                double Calipix_x = Service_Camera.GetCam_CalibrationValue_X(camID);
                //这里接工艺
                // double ABMis = (m_craft.Get_GlobalVariableItem(camID, "CamABGap")?.Value.ToDouble() ?? 0) / Calipix_y;
                //裁图高度比例系数
                double CropHeightScale = (m_craft.Get_GlobalVariableItem("CropHeightScale")?.Value.ToDouble() ?? 1);

                //工艺基准位：列取产品左边缘（横向不跟随），行取极耳水平边在拼接图里的基准行（行跟随的零点）
                PointInfo point基准 = new PointInfo()
                {
                    Col = (m_craft.Get_GlobalVariableItem(camID, "DefCamEALftBaseCol")?.Value.ToDouble() ?? 0),
                    Row = (m_craft.Get_GlobalVariableItem(camID, "DefCamEALftBaseRow")?.Value.ToDouble() ?? 0)
                };
                //默认切刀位置
                double CutLine = (m_craft.Get_GlobalVariableItem(camID, "DefCutPos")?.Value.ToDouble() ?? 0);
                
                //极片高度
                double PieHeight = (m_craft.Get_GlobalVariableItem("PieHeight")?.Value.ToDouble() ?? 0) / Calipix_y;
                //居中裁图偏移距离
                double midLine = PieHeight/2-(m_craft.Get_GlobalVariableItem("CropCenterOffset")?.Value.ToDouble() ?? 0) / Calipix_y;

                double midLineTemp = 0;
                double topLineTemp = 0;
                double bottomLineTemp = 0;

                Thread CurrentThread = Thread.CurrentThread;
                CurrentThread.Priority = ThreadPriority.Highest;

                // 选择参数和队列基于是否模拟
                ProParam相机模切业务 = m_DicCamOperaParam[camID] as DieCutParam;
                var imageQueue = ProParam相机模切业务.alreadyDealGrabImage;
                //通过信号量把控线程
                ProParam相机模切业务.semaphoreSlimCam.Wait(50);
                if (imageQueue.Count > 0) // 检查主相机的图像队列是否有图像
                {
                    DieCutImageProduct Product模切帧图 = new DieCutImageProduct();
                    HOperatorSet.CountSeconds(out Product模切帧图.detectionTime.Image_StartTime);

                    InfoImgInfo = imageQueue.Dequeue();
                    FrameOutcomeScope.MarkWork();
                    var lineParam = ProParam相机模切业务 as 五金模切LineScanParam;
                    if (lineParam != null)
                    {
                        五金模切帧计时.ProcessBegin((int)InfoImgInfo.image_ID, lineParam.Station);
                        五金模切帧计时.VisionBegin((int)InfoImgInfo.image_ID, lineParam.Station);
                    }
                    InfoImgInfo.nFirstLineEncoderCount = (long)((InfoImgInfo.image_ID - 1) * InfoImgInfo.imageHeight);
                    InfoImgInfo.nLastLineEncoderCount = (long)(InfoImgInfo.image_ID * InfoImgInfo.imageHeight);

                    //计算当前图片绝对位置
                    ProParam相机模切业务.nFristAbsPosPixel = (long)((InfoImgInfo.image_ID - 1) * InfoImgInfo.imageHeight);
                    ProParam相机模切业务.nLastAbsPosPixel = (long)(InfoImgInfo.image_ID * InfoImgInfo.imageHeight);



                    // 拼大图要用上一帧的图，而原图窗口在回调返回后就会被释放，
                    // 所以 imageInfos 必须持有自己的副本，不能和 showHalconGroup 共享同一个 HObject。
                    HObject cachedImage = InfoImgInfo.ho_image != null ? InfoImgInfo.ho_image.CopyObj(1, -1) : null;
                    ProParam相机模切业务.imageInfos.Add(new ImageInfo()
                    {
                        ho_image = cachedImage,
                        image_ID = InfoImgInfo.image_ID,
                        imageWidth = InfoImgInfo.imageWidth,
                        imageHeight = InfoImgInfo.imageHeight,
                        nFirstLineEncoderCount = InfoImgInfo.nFirstLineEncoderCount,
                        nLastLineEncoderCount = InfoImgInfo.nLastLineEncoderCount,
                    });

                    if (ProParam相机模切业务.imageInfos.Count > 2)
                    {
                        // 副本由这里回收：谁创建谁释放，避免越拼越多
                        ProParam相机模切业务.imageInfos[0].ho_image?.Dispose();
                        ProParam相机模切业务.imageInfos.RemoveAt(0);
                    }


                    Product模切帧图.showHalconGroup = new System.Collections.ObjectModel.ObservableCollection<ShowHalconWindow>();
                    Product模切帧图.showHalconGroup.Add(new ShowHalconWindow()
                    {
                        WindowName = "原图",
                        m_nImageFrameID = InfoImgInfo.image_ID,

                    });
                    Product模切帧图.showHalconGroup.Add(new ShowHalconWindow()
                    {
                        WindowName = "拼接后",
                        m_nImageFrameID = InfoImgInfo.image_ID,

                    });
                    //用临时变量转接对象
                    ShowHalconWindow ShowHalconWindow1 = Product模切帧图.showHalconGroup[0];
                    ShowHalconWindow ShowHalconWindow2 = Product模切帧图.showHalconGroup[1];

                    //得有两张才能拼接大图
                    if (ProParam相机模切业务.imageInfos.Count == 2)
                    {
                        //第一步,拼接大图显示
                        IPlugin CropPlugin = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"拼大图模块");
                        ParamsCropPart CropPartParams = CropPlugin.PluginParams as ParamsCropPart; //里氏转换
                        CropPartParams.list_ImageInfo = ProParam相机模切业务.imageInfos;
                         // 队列维护：新帧 Add 到末尾、超 2 帧 RemoveAt(0)，所以 imageInfos[0] 是上一帧、imageInfos[1] 是最新帧。
                         // 拼图顺序沿用 960714e 之前：image1=上一帧放上方（y=0），image2=最新帧放下方，拼接必须传两张不同的图。
                         // 下方 4 个 NG 出口（EnqueueNgEA / 裁剪越界 / 拼小图失败 / 拼大图失败）取 image1（=上一帧），保持"补上一帧完整图"的语义。
                        ImageInfo image1 = ProParam相机模切业务.imageInfos[0];
                        ImageInfo image2 = ProParam相机模切业务.imageInfos[1];

                        //裁图前置环节失败时的统一 NG 出口。
                        //收尾动作必须与越界分支一致：EnqueueEAImage / semaphoreSlim.Release / nEAId++ 缺一步，
                        //EA 队列长度就会与触发次数失配，EA 流程会永久卡死。
                        void EnqueueNgEA(string 原因)
                        {
                            ImageInfo ngImage = new ImageInfo();
                            ngImage.NgType = 1;
                            ngImage.ho_image = 安全复制(image1, InfoImgInfo);
                            ngImage.EAID = ProParam相机模切业务.nEAId;
                            ngImage.image_ID = InfoImgInfo.image_ID;
                            ngImage.nFirstLineEncoderCount = image1.nFirstLineEncoderCount;
                            ngImage.nLastLineEncoderCount = image1.nLastLineEncoderCount;
                            ngImage.imageWidth = InfoImgInfo.imageWidth;
                            ngImage.imageHeight = ngImage.nLastLineEncoderCount - ngImage.nFirstLineEncoderCount;
                            ngImage.ImageDescription = $"第{ngImage.EAID}片EA";

                            eaEnqueued = EnqueueEaOrAbandon(ProParam相机模切业务, ngImage, camID);
                            ProParam相机模切业务.nEAId++;

                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo { m_strMessage = 原因, m_stuGetColor = HalconColor.red });
                            LogCropNgReason(camID, 原因);
                            HOperatorSet.CountSeconds(out Product模切帧图.detectionTime.Image_EndTime);
                            infoDelivered = true;
                            ProParam相机模切业务.ProductCallBack(Product模切帧图);
                        }

                        //归一化
                        NormalizaLocation2((int)image1.image_ID, (image1.imageHeight + image2.imageHeight) / 2, image1.imageHeight, out int id, out double line);

                        CropPartParams.PartSizeRow = (int)((image1.imageHeight + image2.imageHeight));
                        CropPartParams.PartSizeCol = image1.imageWidth;
                        CropPartParams.PartCenterID = id;
                        CropPartParams.PartCenterRow = line;
                        CropPartParams.PartCenterCol = image1.imageWidth / 2;
                        bool flag = false;
                        HObject concatImage = null;
                        HOperatorSet.CountSeconds(out HTuple start);
                        try
                        {
                            // 池优先：预分配缓存 + memcpy + 零拷贝导出；失败则回退旧算子路径。
                            poolImage = ProParam相机模切业务.TryStitchTwoFrames(image1.ho_image, image2.ho_image);
                            if (poolImage != null)
                            {
                                CropPartParams.Image_part = poolImage;
                            }
                            else
                            {
                                HOperatorSet.ConcatObj(image1.ho_image, image2.ho_image, out concatImage);
                                HOperatorSet.TileImagesOffset(concatImage, out CropPartParams.Image_part, (new HTuple(0)).TupleConcat(image1.imageHeight), (new HTuple(0)).TupleConcat(0),
                                                             (new HTuple(-1)).TupleConcat(-1), (new HTuple(-1)).TupleConcat(-1), (new HTuple(-1)).TupleConcat(-1), (new HTuple(-1)).TupleConcat(-1),
                                                              image1.imageWidth, image1.imageHeight + image2.imageHeight);
                            }
                            flag = true;
                        }
                        catch (OutOfMemoryException)
                        {
                            // 内存已不可信，交给外层/看门狗，不在本层吞掉
                            throw;
                        }
                        catch (Exception)
                        {
                            flag = false;
                            //throw;
                        }
                        finally
                        {
                            // 中间拼接图只是 TileImagesOffset 的输入，必须立刻释放：
                            // 否则每帧都有一张 118MB 的图等 GC 终结器，分配压力会把提交内存推高。
                            if (concatImage != null)
                            {
                                concatImage.Dispose();
                            }
                        }
                        HOperatorSet.CountSeconds(out HTuple end1);

                        CropPartParams.m_fElapsedMs = (end1.D - start.D) * 1000.0;
                        CropPartParams.m_bRunSuccess = flag;
                        TwoFrameStitchPool.LogTiming(camID, CropPartParams.m_fElapsedMs, poolImage != null);

                        if (flag)
                        {
                            ShowHalconWindow1.m_hImage = InfoImgInfo.ho_image;
                            frameImageAssignedToWindow = true;
                            ShowHalconWindow1.m_nImageFrameID = InfoImgInfo.image_ID;

                            ShowHalconWindow2.m_hImage = CropPartParams.Image_part;
                            ShowHalconWindow2.m_nImageFrameID = InfoImgInfo.image_ID;

                            //if (CropPartParams.hv_ImagePartBeginID != image1.image_ID)
                            //{

                            //    MessageNotify.AddErrorLog("裁拼图模块执行失败:" + "裁剪后的图像开始ID与传入的图像ID不一致");
                            //    HOperatorSet.CountSeconds(out Product模切帧图.detectionTime.Image_EndTime);
                            //    ProParam相机模切业务.ProductCallBack(Product模切帧图);
                            //    return;
                            //}


                            IPlugin PluginLine = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"涂层抓边定位");
                            ParamsMeasureLine paramsMeasureLine = PluginLine.PluginParams as ParamsMeasureLine;
                            paramsMeasureLine.ho_Image = CropPartParams.Image_part;
                            LineInfo MeasureLineInfo = new LineInfo() { StrLineName = "涂层抓边定位", strMoudleName = "涂层抓边定位", nProcessID = ProcessID };


                            //抓边结果总结
                            //DetectEdgeValueAssign 的返回值恒为 false（内部 IsExecuteSuccess 从未置位），
                            //成败只能取插件 ExecuteObj 的原始返回值。
                            bool 抓边成功 = PluginLine.ExecuteObj();
                            DetectEdgeValueAssign(paramsMeasureLine, 抓边成功, MeasureLineInfo, ShowHalconWindow2.m_messageShowInfos,
                                       ShowHalconWindow2.m_lineShowInfos, ShowHalconWindow2.m_regionShowInfos);

                            Product模切帧图.LineInfosResult.Add(MeasureLineInfo);

                            //ROI 框的是极耳的水平边：拟合线两端被 ROI 左右边界决定，中点列恒等于 ROI 中点列，
                            //不含位置信息；真正随产品浮动的是这条水平边的行。所以跟随量取行、列固定传基准，
                            //否则刚体变换退化成零偏移，精定位 ROI 实质从不跟随。
                            //行跟随必须开启：极耳在拼接图里的行随触发相位漂移，不跟随精定位必然脱靶。
                            //基准行优先取配方 DefCamEALftBaseRow；未配置（<=0）时退回抓边 ROI 自身的中点行，
                            //ROI 就是配方认为"极耳应该在这"的位置，它的中点行天然是跟随零点，永远可用。
                            double 基准行 = point基准.Row > 0 ? point基准.Row : paramsMeasureLine.hv_RoiMidRow;
                            PointInfo point跟随 = new PointInfo()
                            {
                                Col = point基准.Col,
                                Row = (MeasureLineInfo.RowBegin + MeasureLineInfo.RowEnd) / 2
                            };
                            PointInfo pointMatch = new PointInfo() { Col = point基准.Col, Row = 基准行 };

                            if (!抓边成功)
                            {
                                EnqueueNgEA("涂层抓边定位失败，精定位无法确定行跟随量");
                                return;
                            }
                            IPlugin Plugin精定位交点模块 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"精定位交点模块");
                            ImageInfo imageInfo = new ImageInfo() { ho_image = CropPartParams.Image_part };
                            bool success = ProcessCoarseLocation(imageInfo, Plugin精定位交点模块, ProcessID, ShowHalconWindow2, out OutCrossGroup Cross精定位交点模块, pointMatch, point跟随, "精定位模块", true, true);
                            if (!success)
                            {
                                LogAlgorithmFailure($"流程{Plugin精定位交点模块.moduleInfo.ProcessID}的{Plugin精定位交点模块.moduleInfo.ModuleName}执行失败");
                                //裁断行只能来自精定位交点：退回上一片或 DefCutPos 会静默裁错小图，
                                //所以这里直接判 NG，让问题在结果上暴露出来。
                                EnqueueNgEA("精定位交点模块执行失败，裁断行不可信");
                                return;
                            }

                            // 生成十字交叉线并添加到显示窗口
                            HOperatorSet.GenCrossContourXld(out HObject cross1, Cross精定位交点模块.point.Row, Cross精定位交点模块.point.Col, 20, 45);
                            ShowHalconWindow2.m_regionShowInfos.Add(new RegionShowInfo()
                            {
                                m_hRegion = cross1,
                                m_stuGetColor = HalconColor.gold
                            });
                            CutLine = Cross精定位交点模块.point.Row;

                            //这里进行位置推算
                            //第一步，判断位置是否满足裁图条件
                            HOperatorSet.GetImageSize(CropPartParams.Image_part, out HTuple width, out HTuple height);

                            // 精定位测出来的裁断位不一定可信：cam1 上它会锁到拼接图里一个固定特征，
                            // 每片都给出近似恒定的行号（实测 5162，而工艺配置 DefCutPos=3178），
                            // 按它裁图必然越出图像高度、整片 EA 直接判 NG。越界时退回 DefCutPos。
                            double defCutPos = (m_craft.Get_GlobalVariableItem(process.processInfo.CameraID, "DefCutPos")?.Value.ToDouble() ?? 0);
                            double cropHalf = (PieHeight * CropHeightScale) / 2;
                            if (defCutPos > 0)
                            {
                                bool measuredBad = CutLine + midLine - cropHalf < 0 || CutLine + midLine + cropHalf > height;
                                bool defOk = defCutPos + midLine - cropHalf >= 0 && defCutPos + midLine + cropHalf <= height;
                                if (measuredBad && defOk)
                                {
                                    CutLine = defCutPos;
                                }
                            }

                            midLineTemp = midLine + CutLine;
                            topLineTemp = midLineTemp - (PieHeight * CropHeightScale) / 2;
                            bottomLineTemp = midLineTemp + (PieHeight * CropHeightScale) / 2;

                            //第二步，判断三个位置是否满足裁图条件，<0,或者大于图像高度都不行,日志输出各自位置值，正常来说不应该出现这种情况，一定是参数存在问题

                            if (topLineTemp < 0 || topLineTemp > height || bottomLineTemp < 0 || bottomLineTemp > height || midLineTemp < 0 || midLineTemp > height)
                            {
                                ImageInfo EAImageInfo = new ImageInfo();
                                EAImageInfo.NgType = 1;
                                EAImageInfo.ho_image = 安全复制(image1, InfoImgInfo);
                                EAImageInfo.EAID = ProParam相机模切业务.nEAId;
                                EAImageInfo.image_ID = InfoImgInfo.image_ID;
                                EAImageInfo.nFirstLineEncoderCount = image1.nFirstLineEncoderCount;
                                EAImageInfo.nLastLineEncoderCount = image1.nLastLineEncoderCount;
                                EAImageInfo.imageWidth = InfoImgInfo.imageWidth;
                                EAImageInfo.imageHeight = EAImageInfo.nLastLineEncoderCount - EAImageInfo.nFirstLineEncoderCount;
                                EAImageInfo.ImageDescription = $"第{EAImageInfo.EAID}片EA";

                                eaEnqueued = EnqueueEaOrAbandon(ProParam相机模切业务, EAImageInfo, camID);

                                ProParam相机模切业务.nEAId++;

                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = ("裁剪后的图像不满足裁图条件\n" + "裁剪后的图像上边位置值:" + topLineTemp.ToString() + "\n裁剪后的图像下边位置值:" + bottomLineTemp.ToString() + "\n裁剪后的图像中间位置值:" + midLineTemp.ToString()), m_stuGetColor = HalconColor.red });

                                ShowHalconWindow1.m_nImageFrameID = InfoImgInfo.image_ID;
                                ShowHalconWindow1.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });

                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId - 1}" });
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId - 1}_首行裁断位", m_bIsWindow = false, m_fCol = image1.imageWidth / 2, m_fRow = 1 });
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId - 1}_尾行裁断位", m_bIsWindow = false, m_fCol = image1.imageWidth / 2, m_fRow = image1.imageHeight });

                                ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = 1, RowEnd = 1, ColBegin = 0, ColEnd = image1.imageWidth });
                                ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = image1.imageHeight, RowEnd = image1.imageHeight, ColBegin = 0, ColEnd = image1.imageWidth });

                                // 窗口红字照常每帧显示；文件日志按固定 key 限流，避免带位置数值的动态 key 绕开限流
                                LogCropNgReason(camID, "裁图条件不满足",
                                    "裁剪后的图像不满足裁图条件\n" +
                                    "裁剪后的图像上边位置值:" + topLineTemp.ToString() +
                                    "\n裁剪后的图像下边位置值:" + bottomLineTemp.ToString() +
                                    "\n裁剪后的图像中间位置值:" + midLineTemp.ToString());
                                HOperatorSet.CountSeconds(out Product模切帧图.detectionTime.Image_EndTime);

                                infoDelivered = true;

                                ProParam相机模切业务.ProductCallBack(Product模切帧图);
                                return;
                            }

                            //第三步裁图，用于完整EA使用
                            List<ImageInfo> imageInfos = new List<ImageInfo>();
                            imageInfos.Add(new ImageInfo() { ho_image = CropPartParams.Image_part, image_ID = 1 });
                            IPlugin EACropPlugin = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"拼小图模块");

                            ParamsCropPart EACropPartParams = EACropPlugin.PluginParams as ParamsCropPart; //里氏转换
                            EACropPartParams.list_ImageInfo = imageInfos;
                            EACropPartParams.PartSizeRow = (bottomLineTemp - topLineTemp);
                            EACropPartParams.PartSizeCol = width;
                            EACropPartParams.PartCenterID = 1;
                            EACropPartParams.PartCenterRow = midLineTemp;
                            EACropPartParams.PartCenterCol = width / 2;


                            if (EACropPlugin.ExecuteObj())
                            {

                                ImageInfo EAImageInfo = new ImageInfo();
                                EAImageInfo.ho_image = EACropPartParams.Image_part;
                                EAImageInfo.EAID = ProParam相机模切业务.nEAId;
                                EAImageInfo.image_ID = InfoImgInfo.image_ID;
                                EAImageInfo.nFirstLineEncoderCount = image1.nFirstLineEncoderCount + ((int)EACropPartParams.hv_ImagePartBeginRow.D) + (int)((image1.imageHeight + image2.imageHeight) * 0.05 / 2);
                                EAImageInfo.nLastLineEncoderCount = EAImageInfo.nFirstLineEncoderCount + (int)(bottomLineTemp - topLineTemp);
                                EAImageInfo.imageWidth = InfoImgInfo.imageWidth;
                                EAImageInfo.imageHeight = EAImageInfo.nLastLineEncoderCount - EAImageInfo.nFirstLineEncoderCount;
                                EAImageInfo.ImageDescription = $"第{EAImageInfo.EAID}片EA";

                                eaEnqueued = EnqueueEaOrAbandon(ProParam相机模切业务, EAImageInfo, camID);

                            }
                            else
                            {

                                ImageInfo EAImageInfo = new ImageInfo();
                                EAImageInfo.NgType = 1;
                                EAImageInfo.ho_image = 安全复制(image1, InfoImgInfo);
                                EAImageInfo.EAID = ProParam相机模切业务.nEAId;
                                EAImageInfo.image_ID = InfoImgInfo.image_ID;
                                EAImageInfo.nFirstLineEncoderCount = image1.nFirstLineEncoderCount;
                                EAImageInfo.nLastLineEncoderCount = image1.nLastLineEncoderCount;
                                EAImageInfo.imageWidth = InfoImgInfo.imageWidth;
                                EAImageInfo.imageHeight = EAImageInfo.nLastLineEncoderCount - EAImageInfo.nFirstLineEncoderCount;
                                EAImageInfo.ImageDescription = $"第{EAImageInfo.EAID}片EA";

                                eaEnqueued = EnqueueEaOrAbandon(ProParam相机模切业务, EAImageInfo, camID);

                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = "拼小图模块失败", m_stuGetColor = HalconColor.red });
                                ShowHalconWindow1.m_nImageFrameID = InfoImgInfo.image_ID;
                                ShowHalconWindow1.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                                ShowHalconWindow2.m_nProductID = ProParam相机模切业务.nEAId;
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}" });
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}_首行裁断位", m_bIsWindow = false, m_fCol = image1.imageWidth / 2, m_fRow = 1 });
                                ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}_尾行裁断位", m_bIsWindow = false, m_fCol = image1.imageWidth / 2, m_fRow = image1.imageHeight });

                                ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = 1, RowEnd = 1, ColBegin = 0, ColEnd = image1.imageWidth });
                                ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = image1.imageHeight, RowEnd = image1.imageHeight, ColBegin = 0, ColEnd = image1.imageWidth });
                                ProParam相机模切业务.nEAId++;

                                //不应该失败，肯定跟参数设置有关
                                LogCropNgReason(camID, "拼小图模块失败",
                                    "拼小图模块执行失败:" + "不应该失败，推理的肯定跟参数设置有关，检查参数");
                                HOperatorSet.CountSeconds(out Product模切帧图.detectionTime.Image_EndTime);
                                infoDelivered = true;
                                ProParam相机模切业务.ProductCallBack(Product模切帧图);
                                return;

                            }

                            ShowHalconWindow1.m_nImageFrameID = InfoImgInfo.image_ID;
                            ShowHalconWindow1.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                            ShowHalconWindow2.m_nImageFrameID = InfoImgInfo.image_ID;
                            ShowHalconWindow2.m_nProductID = ProParam相机模切业务.nEAId;

                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}" });
                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}_首行裁断位", m_bIsWindow = false, m_fCol = width / 2, m_fRow = EACropPartParams.hv_ImagePartBeginRow });
                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}_尾行裁断位", m_bIsWindow = false, m_fCol = width / 2, m_fRow = EACropPartParams.hv_ImagePartEndRow });

                            ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = EACropPartParams.hv_ImagePartBeginRow, RowEnd = EACropPartParams.hv_ImagePartBeginRow, ColBegin = 0, ColEnd = width });
                            ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = EACropPartParams.hv_ImagePartEndRow, RowEnd = EACropPartParams.hv_ImagePartEndRow, ColBegin = 0, ColEnd = width });
                            ProParam相机模切业务.nEAId++;



                        }
                        else
                        {
                            ImageInfo EAImageInfo = new ImageInfo();
                            EAImageInfo.NgType = 1;
                            EAImageInfo.ho_image = image1.ho_image.CopyObj(1, -1);
                            EAImageInfo.EAID = ProParam相机模切业务.nEAId;
                            EAImageInfo.image_ID = InfoImgInfo.image_ID;
                            EAImageInfo.nFirstLineEncoderCount = image1.nFirstLineEncoderCount;
                            EAImageInfo.nLastLineEncoderCount = image1.nLastLineEncoderCount;
                            EAImageInfo.imageWidth = InfoImgInfo.imageWidth;
                            EAImageInfo.imageHeight = EAImageInfo.nLastLineEncoderCount - EAImageInfo.nFirstLineEncoderCount;
                            EAImageInfo.ImageDescription = $"第{EAImageInfo.EAID}片EA";

                            EnqueueEaOrAbandon(ProParam相机模切业务, EAImageInfo, camID);



                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = "拼接大图失败", m_stuGetColor = HalconColor.red });
                            ShowHalconWindow1.m_hImage = InfoImgInfo.ho_image;
                            frameImageAssignedToWindow = true;
                            ShowHalconWindow1.m_nImageFrameID = InfoImgInfo.image_ID;
                            ShowHalconWindow1.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                            ShowHalconWindow2.m_hImage = InfoImgInfo.ho_image.CopyObj(1, -1);
                            ShowHalconWindow2.m_nImageFrameID = InfoImgInfo.image_ID;
                            ShowHalconWindow2.m_nProductID = ProParam相机模切业务.nEAId;

                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}" });
                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}_首行裁断位", m_bIsWindow = false, m_fCol = image1.imageWidth / 2, m_fRow = 1 });
                            ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}_尾行裁断位", m_bIsWindow = false, m_fCol = image1.imageWidth / 2, m_fRow = image1.imageHeight });
                            ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = 1, RowEnd = 1, ColBegin = 0, ColEnd = image1.imageWidth });
                            ShowHalconWindow2.m_lineShowInfos.Add(new LineInfo() { RowBegin = image1.imageHeight, RowEnd = image1.imageHeight, ColBegin = 0, ColEnd = image1.imageWidth });
                            ProParam相机模切业务.nEAId++;
                            LogCropNgReason(camID, "裁拼图模块失败",
                                "裁拼图模块执行失败:" + "检查传入的参数是否正确");
                        }

                    }
                    //这里为开机的第一片，默认用第一片
                    else
                    {

                        InfoImgInfo.EAID = ProParam相机模切业务.nEAId;
                        InfoImgInfo.NgType = 2;
                        InfoImgInfo.ImageDescription = "首片NG";

                        eaEnqueued = EnqueueEaOrAbandon(ProParam相机模切业务, InfoImgInfo, camID);
                        infoHandedToEa = true;


                        ShowHalconWindow1.m_hImage = InfoImgInfo.ho_image.CopyObj(1, -1);
                        ShowHalconWindow1.m_nImageFrameID = InfoImgInfo.image_ID;

                        ShowHalconWindow1.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                        ShowHalconWindow2.m_hImage = InfoImgInfo.ho_image.CopyObj(1, -1);
                        ShowHalconWindow2.m_nImageFrameID = InfoImgInfo.image_ID;
                        ShowHalconWindow2.m_nProductID = ProParam相机模切业务.nEAId;
                        ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前帧号:{InfoImgInfo.image_ID.ToString()}" });
                        ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前EA号:{ProParam相机模切业务.nEAId}" });

                        ProParam相机模切业务.nEAId++;
                    }

                    HOperatorSet.CountSeconds(out Product模切帧图.detectionTime.Image_EndTime);
                    HTuple end = (Product模切帧图.detectionTime.Image_EndTime - Product模切帧图.detectionTime.Image_StartTime) * 1000;
                    ShowHalconWindow2.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时:{end.D.ToString("0.00")}" });

                    // 拼图失败时原图没有交给任何窗口（首片分支已转移给 EA 队列），必须在这里释放
                    if (!frameImageAssignedToWindow && !infoHandedToEa)
                    {
                        InfoImgInfo?.Dispose();
                    }

                    infoDelivered = true;
                    ProParam相机模切业务.ProductCallBack(Product模切帧图);


                }


            }
            catch (OutOfMemoryException)
            {
                // 内存已不可信：交给 ProcessServices/看门狗，不能按帧吞掉继续跑
                throw;
            }
            catch (Exception ee)
            {
                FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, ee.Message);
                LogFlowException(process.processInfo.ProcessID, "ProProcessCropBaseCam()", ee);

                // 裁图流程不直接写 PLC 结论：线扫的结论由 EA 线程按队列顺序结算，
                // 这里从别的线程 Abandon 会越过更早的帧。做法是补一张 NG 的 EA 标记，
                // 让 EA 流程按序把这一帧判成 NG。
                TryEnqueueCropFailureEa(ee, InfoImgInfo, ProParam相机模切业务, camID, eaEnqueued);

                // 异常时原图可能还没交给窗口或 EA 队列：补释放，避免每帧漏一张 56MB
                if (!infoHandedToEa && !infoDelivered)
                {
                    try { InfoImgInfo?.Dispose(); } catch { }
                }

                // 池图未投递：归还租约；已投递则由显示/存图管线释放。
                TwoFrameStitchPool.ReleaseUndeliveredStitchImage(poolImage, infoDelivered);
            }
        }

        /// <summary>
        /// 裁图流程异常且尚未产出 EA 图时，补一张 NG 标记交给 EA 线程按序结算。
        /// 已经产出 EA 图说明 EA 线程会照常判定，这里不能再补，否则同一帧会出两张图。
        /// </summary>
        private void TryEnqueueCropFailureEa(Exception error, ImageInfo imageInfo, DieCutParam param, int camID, bool eaEnqueued)
        {
            if (imageInfo == null || imageInfo.image_ID <= 0) return;   // 帧还没出队，没有可结算对象

            var station = camID == 0
                ? 五金模切帧序号.FrameStation.上线扫
                : 五金模切帧序号.FrameStation.下线扫;

            if (eaEnqueued) return;
            // 已经由其它路径结算（例如 EA 队列溢出时补过 NG）就不再补
            if (FrameSettlement.Query((int)imageInfo.image_ID, station) != FrameSettlementState.Open) return;

            if (param == null)
            {
                // 连相机参数都拿不到，EA 流程同样跑不起来，只能放弃这一帧
                五金模切帧序号.Abandon((int)imageInfo.image_ID, station, "裁图异常且相机参数缺失：" + error.Message);
                return;
            }

            ImageInfo ngImage = new ImageInfo
            {
                NgType = 1,
                EAID = param.nEAId,
                image_ID = imageInfo.image_ID,
                ImageDescription = $"第{param.nEAId}片EA（裁图异常）",
                imageWidth = imageInfo.imageWidth,
                imageHeight = imageInfo.imageHeight,
                nFirstLineEncoderCount = imageInfo.nFirstLineEncoderCount,
                nLastLineEncoderCount = imageInfo.nLastLineEncoderCount,
            };

            // 原图可能已被拼图/显示环节释放，CopyObj 会抛 HALCON 异常；
            // 这里只是补一张 NG 标记，复制失败也要让 EA 流程按序结算
            try { ngImage.ho_image = 安全复制(imageInfo, imageInfo); }
            catch (Exception copyEx) { AppLog.Error("裁图异常补 NG 时复制原图失败：" + copyEx.Message); }

            param.nEAId++;

            if (!EnqueueEaOrAbandon(param, ngImage, camID))
            {
                AppLog.Error($"裁图异常补 NG 标记时 EA 队列已满，帧 {imageInfo.image_ID}");
            }

            LogFlowException(0, "裁图流程异常已按NG交给EA", error);
        }



        /// <summary>
        /// 线扫2预处理流程
        /// </summary>
        /// <param name="process"></param>

        public void RunEaProcess(Process process)
        {
            int ProcessID = process.processInfo.ProcessID;
            // 本帧帧号：catch 里要用它补一条 NG，必须声明在 try 外
            int currentFrameId = 0;
            // 图是否已交给显示队列；没有交付的图必须在 catch 里释放，否则逐帧泄漏
            ImageInfo EAimageInfo = null;
            bool eaDelivered = false;
            try
            {


                // 相机号一律取流程的 CameraID：同一种流程会挂到多路相机上，
                // 用 ProcessID 奇偶去推相机号在流程清单顺序变化时会串到别的相机。
                int CID = process.processInfo.CameraID;
                int CurCamSide = CID;

                //设置当前流程绑定核
                SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(SetCpuID(ProcessID)));
                //标定系数
                double Calipix_y = Service_Camera.GetCam_CalibrationValue_Y(CID);
                double Calipix_x = Service_Camera.GetCam_CalibrationValue_X(CID);

                int tabISLeft = m_craft.Get_GlobalVariableItem("极耳在左侧").Value.ToInt();
                bool isAT = m_craft.Get_GlobalVariableItem("带AT").Value.ToBool();

                //承接极性，方便切换
                int PoleMode = (int)m_craft.Electrode;


                //极片高度，这里接工艺
                double PieHeight = (m_craft.Get_GlobalVariableItem("PieHeight")?.Value.ToDouble() ?? 0) / Calipix_y;
                double PieWidth = (m_craft.Get_GlobalVariableItem("PieWidth")?.Value.ToDouble() ?? 0) / Calipix_x;
                double ATWidth = (m_craft.Get_GlobalVariableItem("AtWidth")?.Value.ToDouble() ?? 0) / Calipix_x;
                double BrokenWidth = (m_craft.Get_GlobalVariableItem(CID, "BreakAreaW")?.Value.ToDouble() ?? 0) / Calipix_x;

                //这里接左侧抓边的基准，基准要设置好
                PointInfo point基准 = new PointInfo() { Col = (m_craft.Get_GlobalVariableItem(CID, "DefCamEALftBaseCol")?.Value.ToDouble() ?? 0), Row = 0 };


                //可正可负
                //涂布左偏移//mm//pixel 
                double CoatLeftCol = (m_craft.Get_GlobalVariableItem(CID, "CoatLftCol1")?.Value.ToDouble() ?? 0) / Calipix_x;
                //涂布右偏移//mm
                double CoatRightCol = (m_craft.Get_GlobalVariableItem(CID, "CoatRgtCol2")?.Value.ToDouble() ?? 0) / Calipix_x;
                //涂布上偏移//mm
                double CoatTopRow = (m_craft.Get_GlobalVariableItem(CID, "CoatTopRow1")?.Value.ToDouble() ?? 0) / Calipix_y;
                //涂布下偏移//mm
                double CoatBottomRow = (m_craft.Get_GlobalVariableItem(CID, "CoatTopRow2")?.Value.ToDouble() ?? 0) / Calipix_y;

                //可正可负
                //破损左偏移//mm//pixel 
                double BrokenLeftCol = (m_craft.Get_GlobalVariableItem(CID, "BreakLftCol1")?.Value.ToDouble() ?? 0) / Calipix_x;
                //破损右偏移//mm
                double BrokenRightCol = (m_craft.Get_GlobalVariableItem(CID, "BreakRgtCol2")?.Value.ToDouble() ?? 0) / Calipix_x;
                //破损上偏移//mm
                double BrokenTopRow = (m_craft.Get_GlobalVariableItem(CID, "BreakTopRow1")?.Value.ToDouble() ?? 0) / Calipix_y;
                //下偏移//mm
                double BrokenBottomRow = (m_craft.Get_GlobalVariableItem(CID, "BreakBotRow2")?.Value.ToDouble() ?? 0) / Calipix_y;


                //AT左偏移//mm//pixel
                double ATLeftCol = (m_craft.Get_GlobalVariableItem(CID, "AtLftCol1")?.Value.ToDouble() ?? 0) / Calipix_x;
                //AT右偏移//mm
                double ATRightCol = (m_craft.Get_GlobalVariableItem(CID, "AtLftCol2")?.Value.ToDouble() ?? 0) / Calipix_x;
                //AT上偏移//mm
                double ATTopRow = (m_craft.Get_GlobalVariableItem(CID, "AtTopRow1")?.Value.ToDouble() ?? 0) / Calipix_y;
                //AT下偏移//mm
                double ATBottomRow = (m_craft.Get_GlobalVariableItem(CID, "AtBotRow2")?.Value.ToDouble() ?? 0) / Calipix_y;


                // 选择参数和队列基于是否模拟

                DieCutParam ProParm模切业务 = m_DicCamOperaParam[CID] as DieCutParam;
                //通过信号量把控线程
                ProParm模切业务.semaphoreSlim.Wait(30);

                if (TryTakeEAImage(ProParm模切业务, out EAimageInfo))
                {
                    FrameOutcomeScope.MarkWork();
                    currentFrameId = (int)EAimageInfo.image_ID;
                    五金模切帧计时.EaBegin(currentFrameId,
                        CID == 0 ? 五金模切帧序号.FrameStation.上线扫 : 五金模切帧序号.FrameStation.下线扫);
                    DieCutEAProduct Product极片EA = new DieCutEAProduct();
                    // 帧号写进产品：Server 侧异常补结算不依赖显示窗口是否构造完整
                    Product极片EA.FrameId = (int)EAimageInfo.image_ID;
                    HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_StartTime);
                    Product极片EA.showHalconGroup = new System.Collections.ObjectModel.ObservableCollection<ShowHalconWindow>();
                    Product极片EA.showHalconGroup.Add(new ShowHalconWindow()
                    {
                        WindowName = "原图",
                        m_hImage = EAimageInfo.ho_image,
                        m_nImageFrameID = EAimageInfo.image_ID,
                        m_nProductID = EAimageInfo.EAID,

                    });

                    //用临时变量转接对象
                    ShowHalconWindow ShowHalconWindow = Product极片EA.showHalconGroup[0];

                    // 抓边失败（无料/全黑图）统一出口：置 NG 后短路，不再跑依赖无效几何的检测。
                    // 不调用 AddStopAlarm：产品未进入视野是正常触发相位，不是设备故障。
                    void ForceNgEa(string reason)
                    {
                        Product极片EA.ForceNg = true;
                        Product极片EA.ForceNgReason = reason;
                        HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                        ProParm模切业务.ProductCallBackCraft(Product极片EA);
                        eaDelivered = true;
                    }

                    //不进入检测，默认NG
                    if (EAimageInfo.NgType > 0)
                    {
                        HOperatorSet.GenEmptyObj(out HObject region);
                        HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                        HTuple end2 = (Product极片EA.detectionTime.Image_EndTime - Product极片EA.detectionTime.Image_StartTime) * 1000;
                        ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时:{end2.D.ToString("0.00")}" });

                        NgDefectResult ngDefect = new NgDefectResult();
                        ngDefect.T_ModuleName = "裁图流程";
                        // 拼接/裁图没成功时这里只是占位结果：不能再借"涂布不良"这个名字，
                        // 否则良率表里"涂布不良"会恒等于总数，真正的原因被埋掉。
                        ngDefect.ClassName = EAimageInfo.NgType == 2 ? DieCutDefectCatalog.首片NG : DieCutDefectCatalog.裁图异常;
                        ngDefect.Area = 999999;
                        ngDefect.HeightPx = 999999;
                        ngDefect.WidthPx = 999999;
                        ngDefect.Height = 999999;
                        ngDefect.Width = 999999;
                        ngDefect.PixelToMmH = Calipix_x;
                        ngDefect.PixelToMmV = Calipix_y;
                        ngDefect.Region = region;
                        // NG 小图会进轮播队列并在显示后 Dispose，必须给副本：
                        // 直接用 EA 窗口那张图，会让 EA 画面在 NG 队列释放后变成空对象（黑屏）。
                        ngDefect.CropImage = EAimageInfo.ho_image != null && EAimageInfo.ho_image.IsInitialized()
                            ? EAimageInfo.ho_image.CopyObj(1, -1)
                            : null;
                        Product极片EA.ngDefectResults.Add(ngDefect);
                        ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;
                        return;

                    }




                    #region 左侧涂层抓边定位
                    IPlugin Plugin左侧涂层抓边定位 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"左侧涂层抓边定位");
                    ParamsMeasureLine params左侧涂层抓边定位 = Plugin左侧涂层抓边定位.PluginParams as ParamsMeasureLine;
                    params左侧涂层抓边定位.ho_Image = EAimageInfo.ho_image;
                    LineInfo Line左侧涂层抓边定位 = new LineInfo() { StrLineName = "左侧涂层抓边定位", strMoudleName = "左侧涂层抓边定位", nProcessID = ProcessID };
                    //抓边结果总结
                    bool 左抓边成功 = Plugin左侧涂层抓边定位.ExecuteObj();
                    DetectEdgeValueAssign(params左侧涂层抓边定位, 左抓边成功, Line左侧涂层抓边定位, ShowHalconWindow.m_messageShowInfos,
                               ShowHalconWindow.m_lineShowInfos, ShowHalconWindow.m_regionShowInfos);
                    Product极片EA.LineInfosResult.Add(Line左侧涂层抓边定位);
                    if (!左抓边成功)
                    {
                        // 左侧失败会污染右侧/AT/涂布/破损的 ROI，必须在这里短路
                        ForceNgEa("左侧涂层抓边定位失败，产品可能未进入视野");
                        return;
                    }
                    #endregion

                    #region 右侧涂层抓边定位 
                    IPlugin Plugin右侧涂层抓边定位 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"右侧涂层抓边定位");
                    ParamsMeasureLine params右侧涂层抓边定位 = Plugin右侧涂层抓边定位.PluginParams as ParamsMeasureLine;
                    params右侧涂层抓边定位.ho_Image = EAimageInfo.ho_image;
                    params右侧涂层抓边定位.hv_RoiMidColumn = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2 + PieWidth;
                    //params右侧涂层抓边定位.hv_RoiMidRow = (Line左侧涂层抓边定位.RowBegin + Line左侧涂层抓边定位.RowEnd) / 2;
                    LineInfo Line右侧涂层抓边定位 = new LineInfo() { StrLineName = "右侧涂层抓边定位", strMoudleName = "右侧涂层抓边定位", nProcessID = ProcessID };
                    bool 右抓边成功 = Plugin右侧涂层抓边定位.ExecuteObj();
                    DetectEdgeValueAssign(params右侧涂层抓边定位, 右抓边成功, Line右侧涂层抓边定位, ShowHalconWindow);
                    Product极片EA.LineInfosResult.Add(Line右侧涂层抓边定位);
                    if (!右抓边成功)
                    {
                        ForceNgEa("右侧涂层抓边定位失败，产品可能未进入视野");
                        return;
                    }
                    #endregion


                    LineInfo LineAT抓边定位 = new LineInfo() { StrLineName = "AT抓边定位", strMoudleName = "AT抓边定位", nProcessID = ProcessID };
                    #region AT抓边定位
                    if (isAT)
                    {
                        //增加AT抓边
                        IPlugin PluginAT抓边定位 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"AT抓边定位");
                        ParamsMeasureLine paramsAT抓边定位 = PluginAT抓边定位.PluginParams as ParamsMeasureLine;
                        paramsAT抓边定位.ho_Image = EAimageInfo.ho_image;
                        //paramsAT抓边定位.hv_RoiMidColumn = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2 + PieWidth + ATWidth; ;
                        paramsAT抓边定位.hv_RoiMidColumn = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2 - ATWidth; ;
                        //paramsAT抓边定位.hv_RoiMidRow = (Line左侧涂层抓边定位.RowBegin + Line左侧涂层抓边定位.RowEnd) / 2;
                        LineAT抓边定位 = new LineInfo() { StrLineName = "AT抓边定位", strMoudleName = "AT抓边定位", nProcessID = ProcessID };
                        bool AT抓边成功 = PluginAT抓边定位.ExecuteObj();
                        DetectEdgeValueAssign(paramsAT抓边定位, AT抓边成功, LineAT抓边定位, ShowHalconWindow);
                        Product极片EA.LineInfosResult.Add(LineAT抓边定位);
                        if (!AT抓边成功)
                        {
                            ForceNgEa("AT抓边定位失败，产品可能未进入视野");
                            return;
                        }
                    }

                    #endregion
                    //抓边定位


                    ////检测区域信息

                    #region 涂布缺陷检测
                    //检测涂层//插件需设置好涂布范围//位置跟随拿抓边定位的
                    IPlugin Plugin涂布缺陷检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"涂布检测");

                    ParamsDefectCoat params涂布缺陷检测 = Plugin涂布缺陷检测.PluginParams as ParamsDefectCoat;
                    //offsetX的意思是默认涂层不跟随
                    double offsetX = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2 - point基准.Col;
                    params涂布缺陷检测.ho_Image = EAimageInfo.ho_image;
                    // params涂布缺陷检测.LocalRoi.Col1 = ((Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2) + offsetX;
                    //params涂布缺陷检测.LocalRoi.Col2 = ((Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2) - offsetX + PieWidth;
                    params涂布缺陷检测.LocalRoi.Col1 = ((Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2) + CoatLeftCol;
                    params涂布缺陷检测.LocalRoi.Col2 = ((Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2) + PieWidth - CoatRightCol;
                    params涂布缺陷检测.LocalRoi.Row1 = 1 + CoatTopRow;
                    params涂布缺陷检测.LocalRoi.Row2 = EAimageInfo.imageHeight - 1 - CoatBottomRow;
                    // params涂布缺陷检测.LocalRoi.TopOffsetRow = CoatTopRow;
                    //params涂布缺陷检测.LocalRoi.BottomOffsetRow = CoatBottomRow;
                    //params涂布缺陷检测.LocalRoi.LeftOffsetCol = CoatLeftCol;
                    //params涂布缺陷检测.LocalRoi.RightOffsetCol = CoatRightCol;
                    params涂布缺陷检测.PixelToMmH = Calipix_x;
                    params涂布缺陷检测.PixelToMmV = Calipix_y;

                    //位置跟随
                    params涂布缺陷检测.EnablePositionFollow =false;//默认不跟随
                    //params涂布缺陷检测.BaseCol = point基准.Col;
                    params涂布缺陷检测.BaseCol = 0;
                    params涂布缺陷检测.BaseRow = 0;
                    params涂布缺陷检测.BaseAngle = 0;
                    //params涂布缺陷检测.CurrentCol = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2;
                    params涂布缺陷检测.CurrentCol = 0;
                    params涂布缺陷检测.CurrentRow = 0;
                    params涂布缺陷检测.CurrentAngle = 0;

                    if (Plugin涂布缺陷检测.ExecuteObj())
                    {
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = params涂布缺陷检测.ho_DetectRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                        if (params涂布缺陷检测.MaskRois.Count > 0 && params涂布缺陷检测.ho_MaskRoiRegion != null)
                        {
                            ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = params涂布缺陷检测.ho_MaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                        }


                        if (params涂布缺陷检测.NgResults.Count > 0)
                        {
                            Product极片EA.ngDefectResults = params涂布缺陷检测.NgResults;
                            foreach (DefectRuleClassifier.Core.Models.NgDefectResult coatDefect in Product极片EA.ngDefectResults)
                            {
                                if (coatDefect != null && string.IsNullOrEmpty(coatDefect.T_ModuleName))
                                    coatDefect.T_ModuleName = "涂布检测";
                            }
                            params涂布缺陷检测.NgResults = new System.Collections.ObjectModel.ObservableCollection<DefectRuleClassifier.Core.Models.NgDefectResult>();

                        }


                    }
                    else
                    {
                        //涂布检测模块出问题，需排查原因，不能开机，停机处理
                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "涂布检测模块出问题", describe = "涂布检测模块出问题，需排查原因，不能开机，停机处理" });

                        // 检测没跑完，这一片不能按 OK 回传
                        Product极片EA.ForceNg = true;
                        Product极片EA.ForceNgReason = "涂布检测模块执行失败";
                        HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                        ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                        return;
                    }
                    #endregion

                  
                   #region 边缘破损检测模块

                    //检测边缘破损//位置跟随一定要启用//用的就是左侧抓边跟随定位//检测区域用offsetX默认不跟随

                    LineInfo Line破损基准 = isAT ? LineAT抓边定位 : Line左侧涂层抓边定位;
                  /*
                    IPlugin Plugin边缘破损检测模块 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"边缘破损检测模块");
                    ParamsBlobAnalysis params边缘破损检测模块 = Plugin边缘破损检测模块.PluginParams as ParamsBlobAnalysis;
                    params边缘破损检测模块.ho_Image = EAimageInfo.ho_image;
                    params边缘破损检测模块.m_fLocalRoiCol1 = (Line破损基准.ColBegin + Line破损基准.ColEnd) / 2 + BrokenLeftCol;
                    params边缘破损检测模块.m_fLocalRoiCol2 = params边缘破损检测模块.m_fLocalRoiCol1 + BrokenWidth - BrokenRightCol;
                    params边缘破损检测模块.m_fLocalRoiRow1 = 1 + BrokenTopRow;
                    params边缘破损检测模块.m_fLocalRoiRow2 = EAimageInfo.imageHeight - 1 - BrokenBottomRow;

                    params边缘破损检测模块.m_bUsePositionFollow = false;//默认不跟随
                    /*params边缘破损检测模块.TopOffsetRow = BrokenTopRow;
                    params边缘破损检测模块.BottomOffsetRow = BrokenBottomRow;
                    params边缘破损检测模块.LeftOffsetCol = BrokenLeftCol;
                    params边缘破损检测模块.RightOffsetCol = BrokenRightCol;

                    //params边缘破损检测模块.m_fBaseCol = point基准.Col;
                    params边缘破损检测模块.m_fBaseCol = 0;
                    params边缘破损检测模块.m_fBaseRow = 0;
                    params边缘破损检测模块.m_fBaseAngle = 0;
                    //params边缘破损检测模块.m_fCurrentCol = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2;
                    params边缘破损检测模块.m_fCurrentCol = 0;
                    params边缘破损检测模块.m_fCurrentRow = 0;
                    params边缘破损检测模块.m_fCurrentAngle = 0;
                    params边缘破损检测模块.m_bUsePositionFollow = true;

                    if (params边缘破损检测模块.m_bIsEnable)
                    {
                        if (Plugin边缘破损检测模块.ExecuteObj())
                        {
                            ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = params边缘破损检测模块.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                            if (params边缘破损检测模块.m_lMaskRoiParams.Count > 0 && params边缘破损检测模块.m_ho_OutMaskRoiRegion != null)
                            {
                                ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = params边缘破损检测模块.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                            }

                            foreach (var item in params边缘破损检测模块.m_lOutRegionResults)
                            {
                                try
                                {
                                    //paramsBlobAnalysis.m_lOutRegionResults[item.m_nIndex].m_fCenterRow = (lineInfo.RowBegin + lineInfo.RowEnd) / 2;
                                    HOperatorSet.SelectObj(params边缘破损检测模块.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                    HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                    HOperatorSet.CropPart(EAimageInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                    NgDefectResult ngDefect = new NgDefectResult();
                                    ngDefect.T_ModuleName = "边缘破损检测";
                                    ngDefect.ClassName = DieCutDefectCatalog.边缘破损;
                                    ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                    ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                    ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                    ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                    ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                    ngDefect.PixelToMmH = Calipix_x;
                                    ngDefect.PixelToMmV = Calipix_y;
                                    ngDefect.Region = temp;
                                    ngDefect.CropImage = imagePart;
                                    Product极片EA.ngDefectResults.Add(ngDefect);
                                }
                                catch (Exception ee)
                                {
                                    //边缘破损模块输出问题，需排查原因，不能开机，停机处理
                                    ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "边缘破损模块输出问题", describe = "边缘破损模块输出问题，需排查原因，不能开机，停机处理" });

                                    Product极片EA.ForceNg = true;
                                    Product极片EA.ForceNgReason = "边缘破损模块输出异常";
                                    HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                                    ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                                    return;
                                    //throw;
                                }


                            }
                        }
                        else
                        {
                            //边缘破损检测模块出问题，需排查原因，不能开机，停机处理
                            ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "边缘破损检测模块", describe = "边缘破损检测模块，需排查原因，不能开机，停机处理" });

                            Product极片EA.ForceNg = true;
                            Product极片EA.ForceNgReason = "边缘破损检测模块执行失败";
                            HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                            ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                            return;
                        }
                    }

*/
                    #endregion     
                    

                    //检测边缘破损//用的就是左侧抓边跟随定位//检测区域用offsetX默认不跟随

                    IPlugin Plugin边缘破损检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"边缘破损检测");
                    ParamsEdgeDetection params边缘破损检测 = Plugin边缘破损检测 == null ? null : Plugin边缘破损检测.PluginParams as ParamsEdgeDetection;
                    if (params边缘破损检测 == null)
                    {
                        // 插件未部署或标准模块被误删时给出明确停机告警，避免空引用直接打断 EA 流程
                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "边缘破损检测", describe = "未找到边缘破损检测模块或参数类型不匹配，需排查插件与流程配置" });
                        Product极片EA.ForceNg = true;
                        Product极片EA.ForceNgReason = "边缘破损检测模块缺失";
                        HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                        ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;
                        return;
                    }
                    params边缘破损检测.ho_Image = EAimageInfo.ho_image;

                    // 局部 ROI 模式，显式启用两个检测区域（ROI1 左边缘、ROI2 右边缘）
                    params边缘破损检测.m_nDetectMode = 1;
                    params边缘破损检测.m_bUseLocalRoi1 = true;
                    params边缘破损检测.m_bUseLocalRoi2 = true;

                    double 破损基准Col = (Line破损基准.ColBegin + Line破损基准.ColEnd) / 2;

                    // ROI1：左边缘破损带；沿用旧单 ROI 语义，宽度扣除右偏移，避免区域越过配置宽度
                    params边缘破损检测.m_fLocalRoi1Col1 = 破损基准Col + BrokenLeftCol;
                    params边缘破损检测.m_fLocalRoi1Col2 = params边缘破损检测.m_fLocalRoi1Col1 + Math.Max(0, BrokenWidth - BrokenRightCol);
                    params边缘破损检测.m_fLocalRoi1Row1 = 1 + BrokenTopRow;
                    params边缘破损检测.m_fLocalRoi1Row2 = EAimageInfo.imageHeight - 1 - BrokenBottomRow;

                    // ROI2：右边缘破损带；右边界从右边缘内缩 BrokenRightCol，再向极片内侧展开 BrokenWidth
                    params边缘破损检测.m_fLocalRoi2Col2 = 破损基准Col + PieWidth - BrokenRightCol;
                    params边缘破损检测.m_fLocalRoi2Col1 = params边缘破损检测.m_fLocalRoi2Col2 - BrokenWidth;
                    params边缘破损检测.m_fLocalRoi2Row1 = 1 + BrokenTopRow;
                    params边缘破损检测.m_fLocalRoi2Row2 = EAimageInfo.imageHeight - 1 - BrokenBottomRow;

                    // 区域按图像绝对坐标定位，默认不跟随；基准/当前点归零，避免配置残留导致跟随误偏
                    params边缘破损检测.m_bUsePositionFollow = false;
                    params边缘破损检测.m_fBaseRow = 0;
                    params边缘破损检测.m_fBaseCol = 0;
                    params边缘破损检测.m_fBaseAngle = 0;



                    params边缘破损检测.m_fCurrentRow = 0;
                    params边缘破损检测.m_fCurrentCol = 0;
                    params边缘破损检测.m_fCurrentAngle = 0;
           
                    if (params边缘破损检测.m_bIsEnable)
                    {
                        if (Plugin边缘破损检测.ExecuteObj())
                        {
                            ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = params边缘破损检测.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                            if (params边缘破损检测.m_lMaskRoiParams.Count > 0 && params边缘破损检测.m_ho_OutMaskRoiRegion != null)
                            {
                                ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = params边缘破损检测.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                            }

                            // 遍历边缘检测模块输出的缺陷区域结果（破损/漏箔合并后的同一列表）
                            foreach (var item in params边缘破损检测.m_lOutRegionResults)
                            {
                                try
                                {
                                    // 按结果项索引从输出区域集合中取出当前缺陷区域（索引与区域集合一一对应，Halcon 为 1 基）
                                    HOperatorSet.SelectObj(params边缘破损检测.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                    // 求该区域的最小外接正矩形，得到上下左右边界 row1/col1/row2/col2
                                    HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                    // 以缺陷质心为中心裁取 NG 小图；宽/高取外接框尺寸与 68px 的较大值，保证小图留有余边
                                    HOperatorSet.CropPart(EAimageInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                    NgDefectResult ngDefect = new NgDefectResult();
                                    // 类别标签：1=边缘漏箔，0=边缘破损；分别回填模块名与缺陷类别
                                    bool 漏箔 = item.m_nDefectKind == 1;
                                    ngDefect.T_ModuleName = 漏箔 ? "边缘漏箔检测" : "边缘破损检测";
                                    ngDefect.ClassName = 漏箔 ? DieCutDefectCatalog.边缘漏箔 : DieCutDefectCatalog.边缘破损;
                                    // 像素面积按像元尺寸换算为 mm²
                                    ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                    ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                    ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                    // 像素长宽按像元尺寸换算为 mm
                                    ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                    ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                    ngDefect.PixelToMmH = Calipix_x;
                                    ngDefect.PixelToMmV = Calipix_y;
                                    // 保留缺陷区域对象与裁出的小图
                                    ngDefect.Region = temp;
                                    ngDefect.CropImage = imagePart;
                                    // 加入本极片的缺陷结果列表
                                    Product极片EA.ngDefectResults.Add(ngDefect);
                                }
                                catch (Exception ee)
                                {
                                    //边缘破损模块输出问题，需排查原因，不能开机，停机处理
                                    ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "边缘破损模块输出问题", describe = "边缘破损模块输出问题，需排查原因，不能开机，停机处理" });

                                    Product极片EA.ForceNg = true;
                                    Product极片EA.ForceNgReason = "边缘破损模块输出异常";
                                    HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                                    ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                                    return;
                                    //throw;
                                }


                            }
                        }
                        else
                        {
                            //边缘破损检测出问题，需排查原因，不能开机，停机处理
                            ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "边缘破损检测", describe = "边缘破损检测，需排查原因，不能开机，停机处理" });

                            Product极片EA.ForceNg = true;
                            Product极片EA.ForceNgReason = "边缘破损检测执行失败";
                            HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                            ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                            return;
                        }
                    }


                    #region AT漏金属检测模块
                    if (isAT)
                    {
                        
                        //检测边缘破损//位置跟随一定要启用//用的就是左侧抓边跟随定位//检测层不跟随
                        IPlugin PluginAT漏金属检测模块 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"AT漏金属检测模块");
                        ParamsBlobAnalysis paramsAT漏金属检测模块 = PluginAT漏金属检测模块.PluginParams as ParamsBlobAnalysis;
                        paramsAT漏金属检测模块.ho_Image = EAimageInfo.ho_image;
                        paramsAT漏金属检测模块.m_fLocalRoiRow1 = 1 + ATTopRow;
                        //paramsAT漏金属检测模块.m_fLocalRoiCol1 = (LineAT抓边定位.ColBegin + LineAT抓边定位.ColEnd) / 2 - offsetX; 
                        paramsAT漏金属检测模块.m_fLocalRoiCol1 = (LineAT抓边定位.ColBegin + LineAT抓边定位.ColEnd) / 2 + ATLeftCol;
                        paramsAT漏金属检测模块.m_fLocalRoiRow2 = EAimageInfo.imageHeight - 1 - ATBottomRow;
                        //paramsAT漏金属检测模块.m_fLocalRoiCol2 = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2 - offsetX;
                        paramsAT漏金属检测模块.m_fLocalRoiCol2 = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2 - ATRightCol;

                        paramsAT漏金属检测模块.m_bUsePositionFollow = false;//默认不跟随
                        /*paramsAT漏金属检测模块.TopOffsetRow = ATTopRow;
                        paramsAT漏金属检测模块.BottomOffsetRow = ATBottomRow;
                        paramsAT漏金属检测模块.LeftOffsetCol = ATLeftCol;
                        paramsAT漏金属检测模块.RightOffsetCol = ATRightCol;*/

                        //paramsAT漏金属检测模块.m_fBaseCol = point基准.Col;
                        paramsAT漏金属检测模块.m_fBaseCol = 0;
                        paramsAT漏金属检测模块.m_fBaseRow = 0;
                        paramsAT漏金属检测模块.m_fBaseAngle = 0;

                        //paramsAT漏金属检测模块.m_fCurrentCol = (Line左侧涂层抓边定位.ColBegin + Line左侧涂层抓边定位.ColEnd) / 2;
                        paramsAT漏金属检测模块.m_fCurrentCol = 0;
                        paramsAT漏金属检测模块.m_fCurrentRow = 0;
                        paramsAT漏金属检测模块.m_fCurrentAngle = 0;
                        paramsAT漏金属检测模块.m_bUsePositionFollow = true;


                        if (paramsAT漏金属检测模块.m_bIsEnable)
                        {
                            if (PluginAT漏金属检测模块.ExecuteObj())
                            {
                                ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = paramsAT漏金属检测模块.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                if (paramsAT漏金属检测模块.m_lMaskRoiParams.Count > 0 && paramsAT漏金属检测模块.m_ho_OutMaskRoiRegion != null)
                                {
                                    ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = paramsAT漏金属检测模块.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                }
                                foreach (var item in paramsAT漏金属检测模块.m_lOutRegionResults)
                                {
                                    try
                                    {
                                        // paramsBlobMetal.m_lOutRegionResults[item.m_nIndex].m_fCenterRow = (lineInfo.RowBegin + lineInfo.RowEnd) / 2;
                                        HOperatorSet.SelectObj(paramsAT漏金属检测模块.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                        HOperatorSet.CropPart(EAimageInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                        NgDefectResult ngDefect = new NgDefectResult();
                                        ngDefect.T_ModuleName = "AT漏金属检测";
                                        ngDefect.ClassName = DieCutDefectCatalog.AT漏金属;
                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                        ngDefect.PixelToMmH = Calipix_x;
                                        ngDefect.PixelToMmV = Calipix_y;
                                        ngDefect.Region = temp;
                                        ngDefect.CropImage = imagePart;
                                        Product极片EA.ngDefectResults.Add(ngDefect);
                                    }
                                    catch (Exception ee)
                                    {
                                        //边缘破损模块输出问题，需排查原因，不能开机，停机处理
                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "AT漏金属检测模块", describe = "AT漏金属检测模块输出问题，需排查原因，不能开机，停机处理" });

                                        Product极片EA.ForceNg = true;
                                        Product极片EA.ForceNgReason = "AT漏金属检测模块输出异常";
                                        HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                                        ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                                        return;
                                        //throw;
                                    }


                                }
                            }
                            else
                            {
                                //涂布检测模块出问题，需排查原因，不能开机，停机处理
                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = "AT漏金属检测模块", describe = "AT漏金属检测模块出问题，需排查原因，不能开机，停机处理" });

                                Product极片EA.ForceNg = true;
                                Product极片EA.ForceNgReason = "AT漏金属检测模块执行失败";
                                HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                                ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;

                                return;
                            }
                        }





                    }
                    #endregion


                    HOperatorSet.CountSeconds(out Product极片EA.detectionTime.Image_EndTime);
                    HTuple end = (Product极片EA.detectionTime.Image_EndTime - Product极片EA.detectionTime.Image_StartTime) * 1000;
                    ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时:{end.D.ToString("0.00")}" });

                    ProParm模切业务.ProductCallBackCraft(Product极片EA); eaDelivered = true;


                }

            }
            catch (OutOfMemoryException)
            {
                // 内存已不可信：交给 ProcessServices/看门狗，不能按帧吞掉继续跑
                throw;
            }
            catch (Exception ee)
            {
                FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, ee.Message);
                LogFlowException(ProcessID, "ProProcessEACam()", ee);

                // 图还没交给显示队列就异常：在这里释放，否则每帧泄漏一张 EA 图
                if (!eaDelivered && EAimageInfo != null)
                {
                    try { EAimageInfo.Dispose(); } catch { }
                }

                // 异常必须给出结论：少一条结论 = PLC 少一拍，外部表现是机构停在等结果，
                // 比判错更严重。正常分支都已回调过，这里只补没走完的那一帧。
                业务参数类.五金模切帧序号.Abandon(currentFrameId,
                    process.processInfo.CameraID == 0 ? 业务参数类.五金模切帧序号.FrameStation.上线扫
                                                      : 业务参数类.五金模切帧序号.FrameStation.下线扫,
                    "EA 流程异常：" + ee.Message);

                // 异常已由 LogFlowException（FailureSignalReporter）按每个流程每卷只上报一次，
                // 这里不再重复 Raise，避免同一异常同时出现两个告警窗。
                // throw;
            }
        }

        /// <summary>并行检测分支失败的统一原因。分支内只标记，结论由主流程统一回调。</summary>
        private const string SizeBranchFailed = "并行检测分支执行失败";

        /// <summary>
        /// 并行检测分支的失败标记。
        /// 分支内不能直接 ProductCallBack：那时 ngDefectResults 还没合并，
        /// 提前回调会把不完整的数据判成结论；主流程末尾统一回调一次，
        /// 由 ForceNg 把这一片判成 NG。
        /// </summary>
        private sealed class SizeFailureBox
        {
            private int _failed;
            public string Reason;

            public void Fail(string reason)
            {
                if (Interlocked.Exchange(ref _failed, 1) == 0) Reason = reason;
            }

            public bool Failed { get { return Volatile.Read(ref _failed) != 0; } }
        }

        /// <summary>只有第一路尺寸相机是尺寸工位的顺序结算线程。</summary>
        private static bool IsFirstSizeRoute(int camID)
        {
            int firstCam;
            return Project.Instance.baseProDevice.TryGetCamIndex(CamRole.尺寸检测, 0, out firstCam)
                   && firstCam == camID;
        }

        /// <summary>
        /// 尺寸相机极耳侧检测
        /// </summary>
        /// <param name="process"></param>

        public void RunSizeTabProcess(Process process)
        {
            int ProcessID = process.processInfo.ProcessID;
            int camID = process.processInfo.CameraID;
            int CurCamSide = camID;
            int PoleMode = 0;
            // catch 里补结算要用
            int currentFrameId = 0;
            //HTuple end=0;
            try
            {
                // 配方缺项时这里会返回 null：必须放进 try 内，否则未捕获异常会带走整条流程线程
                GlobalVariableItem 极耳在左侧项 = m_craft.Get_GlobalVariableItem("极耳在左侧");
                GlobalVariableItem 带AT项 = m_craft.Get_GlobalVariableItem("带AT");
                int tabISLeft = 极耳在左侧项 == null ? 0 : 极耳在左侧项.Value.ToInt();
                bool isAT = 带AT项 != null && 带AT项.Value.ToBool();

                //设置当前流程绑定核
                SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(SetCpuID(ProcessID)));

                // V角总开关：每帧读取并同步插件启用位，配方改动无需重启流程
                bool v角检测启用 = ReadV角检测启用();
                SyncV角插件启用(process, v角检测启用);
                bool 圆角翻折检测启用 = Read圆角翻折检测启用();
                Sync圆角翻折插件启用(process, 圆角翻折检测启用);

                //标定系数
                double Calipix_y = Service_Camera.GetCam_CalibrationValue_Y(camID);
                double Calipix_x = Service_Camera.GetCam_CalibrationValue_X(camID);
                //工艺粗定位基准
                //初基准点/预留承接工艺

                PointInfo point基准 = new PointInfo()
                {
                    Col = (m_craft.Get_GlobalVariableItem(camID, "CamBaseCol")?.Value.ToDouble() ?? 0),
                    Row = (m_craft.Get_GlobalVariableItem(camID, "CamBaseRow")?.Value.ToDouble() ?? 0)
                };


                SizeDetectParam ProParam尺寸业务 = m_DicCamOperaParam[camID] as SizeDetectParam;
                var imageQueue = ProParam尺寸业务.alreadyDealGrabImage;
                ProParam尺寸业务.semaphoreSlimCam.Wait(45);
                if (imageQueue.Count > 0)
                {


                    ImageInfo InfoImgInfo = imageQueue.Dequeue();
                    FrameOutcomeScope.MarkWork();
                    五金模切帧计时.ProcessBegin((int)InfoImgInfo.image_ID, 五金模切帧序号.FrameStation.尺寸);
                    五金模切帧计时.VisionBegin((int)InfoImgInfo.image_ID, 五金模切帧序号.FrameStation.尺寸);
                    currentFrameId = (int)InfoImgInfo.image_ID;

                    SizeDectectProduct Product尺寸 = new SizeDectectProduct();
                    Product尺寸.FrameId = (int)InfoImgInfo.image_ID;
                    var failure = new SizeFailureBox();

                    Product尺寸.showHalconGroup = new System.Collections.ObjectModel.ObservableCollection<ShowHalconWindow>();
                    Product尺寸.showHalconGroup.Add(new ShowHalconWindow()
                    {
                        WindowName = "原图",
                        m_nImageFrameID = InfoImgInfo.image_ID,
                        m_hImage = InfoImgInfo.ho_image,

                    });
                    ShowHalconWindow ShowHalconWindow = Product尺寸.showHalconGroup[0];
                    HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_StartTime);
                    #region 交点模块执行
                    //初定位//当找不到基准点的时候使用位置跟随的基准点//模块需要提前设置好位置跟随的默认基准，但不要启用位置跟随//默认line2为水平方向
                    IPlugin PluginIntersection = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"粗定位工具");

                    bool success = ProcessCoarseLocation(InfoImgInfo, PluginIntersection, ProcessID, Product尺寸.CrossPointInfos, ShowHalconWindow, out OutCrossGroup Cross粗定位工具PointInfo, "粗定位工具");
                    if (!success)
                    {
                        LogAlgorithmFailure($"流程{PluginIntersection.moduleInfo.ProcessID}的{PluginIntersection.moduleInfo.ModuleName}执行失败");
                    }

                    PointInfo 基准点 = Product尺寸.CrossPointInfos
                        .LastOrDefault(c => c.ModuleName == 基准点来源模块)?.reference_point
                        ?? new PointInfo { Row = 0, Col = 0 };


                    //极耳左侧交点//默认line2为水平方向

                    PluginIntersection = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳左侧交点");
                    success = ProcessCoarseLocation(InfoImgInfo, PluginIntersection, ProcessID, Product尺寸.CrossPointInfos, ShowHalconWindow, out OutCrossGroup Cross极耳左侧交点Info, point基准, Cross粗定位工具PointInfo.point, 基准点, "极耳左侧交点", true, false);
                    if (!success)
                    {
                        LogAlgorithmFailure($"流程{PluginIntersection.moduleInfo.ProcessID}的{PluginIntersection.moduleInfo.ModuleName}执行失败");
                    }
                    #endregion

                    #region 抓边模块执行
                    IPlugin PluginMeasureLine = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极片右侧抓边");
                    ParamsMeasureLine paramsMeasureLine = PluginMeasureLine.PluginParams as ParamsMeasureLine;
                    paramsMeasureLine.ho_Image = InfoImgInfo.ho_image;
                    paramsMeasureLine.m_bUsePositionFollow = true;
                    paramsMeasureLine.m_fBaseCol = point基准.Col;
                    paramsMeasureLine.m_fBaseRow = point基准.Row;
                    paramsMeasureLine.m_fBaseAngle = 0;
                    paramsMeasureLine.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                    paramsMeasureLine.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                    paramsMeasureLine.m_fCurrentAngle = 0;

                    LineInfo Line极片右侧抓边Info = new LineInfo() { StrLineName = "极片右侧抓边", strMoudleName = "极片右侧抓边", nProcessID = ProcessID };

                    //抓边结果总结
                    DetectEdgeValueAssign(paramsMeasureLine, PluginMeasureLine.ExecuteObj(), Line极片右侧抓边Info, ShowHalconWindow.m_messageShowInfos,
                               ShowHalconWindow.m_lineShowInfos, ShowHalconWindow.m_regionShowInfos);

                    Product尺寸.LineInfosResult.Add(Line极片右侧抓边Info);


                    PluginMeasureLine = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳右侧抓边");
                    paramsMeasureLine = PluginMeasureLine.PluginParams as ParamsMeasureLine;
                    paramsMeasureLine.ho_Image = InfoImgInfo.ho_image;
                    paramsMeasureLine.m_bUsePositionFollow = true;
                    paramsMeasureLine.m_fBaseCol = point基准.Col;
                    paramsMeasureLine.m_fBaseRow = point基准.Row;
                    paramsMeasureLine.m_fBaseAngle = 0;
                    paramsMeasureLine.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                    paramsMeasureLine.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                    paramsMeasureLine.m_fCurrentAngle = 0;

                    LineInfo Line极耳右侧抓边Info = new LineInfo() { StrLineName = "极耳右侧抓边", strMoudleName = "极耳右侧抓边", nProcessID = ProcessID };

                    //抓边结果总结
                    DetectEdgeValueAssign(paramsMeasureLine, PluginMeasureLine.ExecuteObj(), Line极耳右侧抓边Info, ShowHalconWindow.m_messageShowInfos,
                               ShowHalconWindow.m_lineShowInfos, ShowHalconWindow.m_regionShowInfos);
                    Product尺寸.LineInfosResult.Add(Line极耳右侧抓边Info);
                    if (isAT)
                    {
                        LineInfo Line极片AT抓边Info;
                        PluginMeasureLine = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极片AT抓边");
                        paramsMeasureLine = PluginMeasureLine.PluginParams as ParamsMeasureLine;
                        paramsMeasureLine.ho_Image = InfoImgInfo.ho_image;
                        paramsMeasureLine.m_bUsePositionFollow = true;
                        paramsMeasureLine.m_fBaseCol = point基准.Col;
                        paramsMeasureLine.m_fBaseRow = point基准.Row;
                        paramsMeasureLine.m_fBaseAngle = 0;
                        paramsMeasureLine.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                        paramsMeasureLine.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                        paramsMeasureLine.m_fCurrentAngle = 0;

                        Line极片AT抓边Info = new LineInfo() { StrLineName = "极片AT抓边", strMoudleName = "极片AT抓边", nProcessID = ProcessID };

                        //抓边结果总结
                        DetectEdgeValueAssign(paramsMeasureLine, PluginMeasureLine.ExecuteObj(), Line极片AT抓边Info, ShowHalconWindow.m_messageShowInfos,
                                   ShowHalconWindow.m_lineShowInfos, ShowHalconWindow.m_regionShowInfos);
                        Product尺寸.LineInfosResult.Add(Line极片AT抓边Info);
                    }
                    #endregion

                    #region 组合交点模块行

                    #region 极耳右侧组合交点
                    IPlugin Plugin极耳右侧组合交点 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳右侧组合交点");
                    ParamsCombPoint params极耳右侧组合交点 = Plugin极耳右侧组合交点.PluginParams as ParamsCombPoint;
                    params极耳右侧组合交点.ho_Image = InfoImgInfo.ho_image;
                    params极耳右侧组合交点.LineInfo1 = Line极耳右侧抓边Info.Copy();
                    params极耳右侧组合交点.LineInfo2 = Cross极耳左侧交点Info.LineInfo2.Copy();

                    PointInfo point极耳右侧组合交点 = new PointInfo();
                    if (Plugin极耳右侧组合交点.ExecuteObj())
                    {
                        point极耳右侧组合交点.Col = params极耳右侧组合交点.hv_IntersectionColumn;
                        point极耳右侧组合交点.Row = params极耳右侧组合交点.hv_IntersectionRow;
                        point极耳右侧组合交点.ModuleName = "极耳右侧组合交点";
                        point极耳右侧组合交点.nProcessID = ProcessID;
                        point极耳右侧组合交点.bIsSuccess = true;


                    }
                    else
                    {
                        LogAlgorithmFailure($"流程{Plugin极耳右侧组合交点.moduleInfo.ProcessID}&&{Plugin极耳右侧组合交点.moduleInfo.ModuleName}---{params极耳右侧组合交点.m_strRunMessage}");
                    }

                    Product尺寸.PointResults.Add(point极耳右侧组合交点.Copy());
                    #endregion

                    #region 极片右侧组合交点
                    IPlugin 极片右侧组合交点 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极片右侧组合交点");
                    ParamsCombPoint params极片右侧组合交点 = 极片右侧组合交点.PluginParams as ParamsCombPoint;
                    params极片右侧组合交点.ho_Image = InfoImgInfo.ho_image;
                    params极片右侧组合交点.LineInfo1 = Line极片右侧抓边Info.Copy();
                    params极片右侧组合交点.LineInfo2 = Cross粗定位工具PointInfo.LineInfo2.Copy();

                    PointInfo point极片右侧组合交点 = new PointInfo();
                    if (极片右侧组合交点.ExecuteObj())
                    {
                        point极片右侧组合交点.Col = params极片右侧组合交点.hv_IntersectionColumn;
                        point极片右侧组合交点.Row = params极片右侧组合交点.hv_IntersectionRow;
                        point极片右侧组合交点.ModuleName = "极片右侧组合交点";
                        point极片右侧组合交点.nProcessID = ProcessID;
                        point极片右侧组合交点.bIsSuccess = true;

                    }
                    else
                    {
                        LogAlgorithmFailure($"流程{极片右侧组合交点.moduleInfo.ProcessID}&&{极片右侧组合交点.moduleInfo.ModuleName}---{params极片右侧组合交点.m_strRunMessage}");
                    }

                    Product尺寸.PointResults.Add(point极片右侧组合交点.Copy());
                    #endregion

                    #region 极耳左根部组合交点
                    IPlugin Plugin极耳左根部组合交点 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳左根部组合交点");
                    ParamsCombPoint params极耳左根部组合交点 = Plugin极耳左根部组合交点.PluginParams as ParamsCombPoint;
                    params极耳左根部组合交点.ho_Image = InfoImgInfo.ho_image;
                    params极耳左根部组合交点.LineInfo1 = Cross粗定位工具PointInfo.LineInfo2.Copy();
                    params极耳左根部组合交点.LineInfo2 = Cross极耳左侧交点Info.LineInfo1.Copy();

                    PointInfo point极耳左根部组合交点 = new PointInfo();
                    if (Plugin极耳左根部组合交点.ExecuteObj())
                    {
                        point极耳左根部组合交点.Col = params极耳左根部组合交点.hv_IntersectionColumn;
                        point极耳左根部组合交点.Row = params极耳左根部组合交点.hv_IntersectionRow;
                        point极耳左根部组合交点.ModuleName = "极耳左根部组合交点";
                        point极耳左根部组合交点.nProcessID = ProcessID;
                        point极耳左根部组合交点.bIsSuccess = true;


                    }
                    else
                    {
                        LogAlgorithmFailure($"流程{Plugin极耳左根部组合交点.moduleInfo.ProcessID}&&{Plugin极耳左根部组合交点.moduleInfo.ModuleName}---{params极耳左根部组合交点.m_strRunMessage}");
                    }

                    Product尺寸.PointResults.Add(point极耳左根部组合交点);
                    #endregion

                    #region 极耳右根部组合交点
                    IPlugin Plugin极耳右根部组合交点 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳右根部组合交点");
                    ParamsCombPoint params极耳右根部组合交点 = Plugin极耳右根部组合交点.PluginParams as ParamsCombPoint;
                    params极耳右根部组合交点.ho_Image = InfoImgInfo.ho_image;
                    params极耳右根部组合交点.LineInfo1 = Cross粗定位工具PointInfo.LineInfo2.Copy();
                    params极耳右根部组合交点.LineInfo2 = Line极耳右侧抓边Info.Copy();

                    PointInfo point极耳右根部组合交点 = new PointInfo();
                    if (Plugin极耳右根部组合交点.ExecuteObj())
                    {
                        point极耳右根部组合交点.Col = params极耳右根部组合交点.hv_IntersectionColumn;
                        point极耳右根部组合交点.Row = params极耳右根部组合交点.hv_IntersectionRow;
                        point极耳右根部组合交点.ModuleName = "极耳右根部组合交点";
                        point极耳右根部组合交点.nProcessID = ProcessID;
                        point极耳右根部组合交点.bIsSuccess = true;


                    }
                    else
                    {
                        LogAlgorithmFailure($"流程{Plugin极耳右根部组合交点.moduleInfo.ProcessID}&&{Plugin极耳右根部组合交点.moduleInfo.ModuleName}---{params极耳右根部组合交点.m_strRunMessage}");
                    }

                    Product尺寸.PointResults.Add(point极耳右根部组合交点);
                    HOperatorSet.GenCrossContourXld(out HObject cross组合交点, point极耳右根部组合交点.Row, point极耳右根部组合交点.Col, 10, 45);
                    ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross组合交点, m_stuGetColor = HalconColor.gold });
                    HOperatorSet.GenCrossContourXld(out cross组合交点, point极耳左根部组合交点.Row, point极耳左根部组合交点.Col, 10, 45);
                    ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross组合交点, m_stuGetColor = HalconColor.gold });
                    HOperatorSet.GenCrossContourXld(out cross组合交点, point极片右侧组合交点.Row, point极片右侧组合交点.Col, 10, 45);
                    ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross组合交点, m_stuGetColor = HalconColor.gold });

                    #endregion

                    #endregion

                    #region 凸点测量检测模块执行
                    // 总开关关闭：整段 V角凸点测量都不执行（不建点、不进 PointResults、不画十字）
                    if (v角检测启用)
                    {
                        //PointInfo point左侧V角凸点1 = new PointInfo() { nProcessID = ProcessID, ModuleName = "左侧V角凸点1" };
                        //PointInfo point左侧V角凸点2 = new PointInfo() { nProcessID = ProcessID, ModuleName = "左侧V角凸点2" };
                        PointInfo point右侧V角凸点1 = new PointInfo() { nProcessID = ProcessID, ModuleName = "右侧V角凸点1" };
                        PointInfo point右侧V角凸点2 = new PointInfo() { nProcessID = ProcessID, ModuleName = "右侧V角凸点2" };
                        //HOperatorSet.GenCrossContourXld(out HObject cross, point左侧V角凸点1.Row, point左侧V角凸点1.Col, 10, 45);
                        //ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                        //HOperatorSet.GenCrossContourXld(out cross, point左侧V角凸点2.Row, point左侧V角凸点2.Col, 10, 45);
                        //ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                        HOperatorSet.GenCrossContourXld(out HObject cross, point右侧V角凸点1.Row, point右侧V角凸点1.Col, 10, 45);
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                        HOperatorSet.GenCrossContourXld(out cross, point右侧V角凸点2.Row, point右侧V角凸点2.Col, 10, 45);
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });


                        //开下并行//减少耗时
                        Parallel.Invoke(
                     //#region point左侧V角凸点1
                        //() =>

                        //{
                            //IPlugin Plugin左侧V角凸点1 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"左侧V角凸点1");
                            //ParamsReusableMeasureDetect Params左侧V角凸点1 = Plugin左侧V角凸点1.PluginParams as ParamsReusableMeasureDetect;
                            //Params左侧V角凸点1.ho_Image = InfoImgInfo.ho_image;
                            //Params左侧V角凸点1.EnableJumpDetection = true;
                            //Params左侧V角凸点1.m_bUsePositionFollow = true;
                            //Params左侧V角凸点1.m_bCurrentPoseValid = true;
                            //Params左侧V角凸点1.m_fBaseCol = point基准.Col;
                            //Params左侧V角凸点1.m_fBaseRow = point基准.Row;
                            //Params左侧V角凸点1.m_fBaseAngle = 0;
                            //Params左侧V角凸点1.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                            //Params左侧V角凸点1.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                            // Params左侧V角凸点1.m_fCurrentRow = 0;
                            //if (Plugin左侧V角凸点1.ExecuteObj())
                            //{
                                //if (Params左侧V角凸点1.EnableJumpDetection)
                                //{
                                    //point左侧V角凸点1.Col = Params左侧V角凸点1.JumpOutput.IntersectionCol;
                                    //point左侧V角凸点1.Row = Params左侧V角凸点1.JumpOutput.IntersectionRow;
                                    //point左侧V角凸点1.ModuleName = "左侧V角凸点1";
                                    //point左侧V角凸点1.nProcessID = ProcessID;
                                    //point左侧V角凸点1.bIsSuccess = true;

                                //}



                            //}
                            //else
                            //{

                                //LogAlgorithmFailure($"流程{Plugin左侧V角凸点1.moduleInfo.ProcessID}&&{Plugin左侧V角凸点1.moduleInfo.ModuleName}---{Params左侧V角凸点1.m_strRunMessage}");
                            //}
                        //},
                        //#endregion, 
                        //#region point左侧V角凸点2
                        //() =>

                        //{

                            //IPlugin Plugin左侧V角凸点2 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"左侧V角凸点2");
                            //ParamsReusableMeasureDetect Params左侧V角凸点2 = Plugin左侧V角凸点2.PluginParams as ParamsReusableMeasureDetect;
                            //Params左侧V角凸点2.ho_Image = InfoImgInfo.ho_image;
                            //Params左侧V角凸点2.EnableJumpDetection = true;
                            //Params左侧V角凸点2.m_bUsePositionFollow = true;
                            //Params左侧V角凸点2.m_bCurrentPoseValid = true;
                            //Params左侧V角凸点2.m_fBaseCol = point基准.Col;
                            //Params左侧V角凸点2.m_fBaseRow = point基准.Row;
                            //Params左侧V角凸点2.m_fBaseAngle = 0;
                            //Params左侧V角凸点2.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                            //Params左侧V角凸点2.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                            //Params左侧V角凸点2.m_fCurrentRow = 0;
                            //if (Plugin左侧V角凸点2.ExecuteObj())
                            //{
                                //if (Params左侧V角凸点2.EnableJumpDetection)
                                //{
                                    //point左侧V角凸点2.Col = Params左侧V角凸点2.JumpOutput.IntersectionCol;
                                    //point左侧V角凸点2.Row = Params左侧V角凸点2.JumpOutput.IntersectionRow;
                                    //point左侧V角凸点2.ModuleName = "左侧V角凸点2";
                                    //point左侧V角凸点2.nProcessID = ProcessID;
                                    //point左侧V角凸点2.bIsSuccess = true;

                                //}



                            //}
                            //else
                            //{

                                //LogAlgorithmFailure($"流程{Plugin左侧V角凸点2.moduleInfo.ProcessID}&&{Plugin左侧V角凸点2.moduleInfo.ModuleName}---{Params左侧V角凸点2.m_strRunMessage}");
                            //}
                        //},
                        //#endregion
                     //
                        #region point右侧V角凸点1
                        () =>
                        {
                            IPlugin Plugin右侧V角凸点1 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"右侧V角凸点1");
                            ParamsReusableMeasureDetect Params右侧V角凸点1 = Plugin右侧V角凸点1.PluginParams as ParamsReusableMeasureDetect;
                            Params右侧V角凸点1.ho_Image = InfoImgInfo.ho_image;
                            Params右侧V角凸点1.EnableJumpDetection = true;
                            Params右侧V角凸点1.m_bUsePositionFollow = true;
                            Params右侧V角凸点1.m_bCurrentPoseValid = true;
                            Params右侧V角凸点1.m_fBaseCol = point基准.Col;
                            Params右侧V角凸点1.m_fBaseRow = point基准.Row;
                            Params右侧V角凸点1.m_fBaseAngle = 0;
                            Params右侧V角凸点1.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                            Params右侧V角凸点1.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                            //Params右侧V角凸点1.m_fCurrentRow = 0;
                            if (Plugin右侧V角凸点1.ExecuteObj())
                            {
                                if (Params右侧V角凸点1.EnableJumpDetection)
                                {
                                    point右侧V角凸点1.Col = Params右侧V角凸点1.JumpOutput.IntersectionCol;
                                    point右侧V角凸点1.Row = Params右侧V角凸点1.JumpOutput.IntersectionRow;
                                    point右侧V角凸点1.ModuleName = "右侧V角凸点1";
                                    point右侧V角凸点1.nProcessID = ProcessID;
                                    point右侧V角凸点1.bIsSuccess = true;

                                }



                            }
                            else
                            {

                                LogAlgorithmFailure($"流程{Plugin右侧V角凸点1.moduleInfo.ProcessID}&&{Plugin右侧V角凸点1.moduleInfo.ModuleName}---{Params右侧V角凸点1.m_strRunMessage}");
                            }
                        },
                        #endregion
                        #region point右侧V角凸点2
                        () =>
                        {
                            IPlugin Plugin右侧V角凸点2 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"右侧V角凸点2");
                            ParamsReusableMeasureDetect Params右侧V角凸点2 = Plugin右侧V角凸点2.PluginParams as ParamsReusableMeasureDetect;
                            Params右侧V角凸点2.ho_Image = InfoImgInfo.ho_image;
                            Params右侧V角凸点2.EnableJumpDetection = true;
                            Params右侧V角凸点2.m_bUsePositionFollow = true;
                            Params右侧V角凸点2.m_bCurrentPoseValid = true;
                            Params右侧V角凸点2.m_fBaseCol = point基准.Col;
                            Params右侧V角凸点2.m_fBaseRow = point基准.Row;
                            Params右侧V角凸点2.m_fBaseAngle = 0;
                            Params右侧V角凸点2.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                            Params右侧V角凸点2.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                            //Params右侧V角凸点2.m_fCurrentRow = 0;
                            if (Plugin右侧V角凸点2.ExecuteObj())
                            {
                                if (Params右侧V角凸点2.EnableJumpDetection)
                                {
                                    point右侧V角凸点2.Col = Params右侧V角凸点2.JumpOutput.IntersectionCol;
                                    point右侧V角凸点2.Row = Params右侧V角凸点2.JumpOutput.IntersectionRow;
                                    point右侧V角凸点2.ModuleName = "右侧V角凸点2";
                                    point右侧V角凸点2.nProcessID = ProcessID;
                                    point右侧V角凸点2.bIsSuccess = true;
                                }



                            }
                            else
                            {

                                LogAlgorithmFailure($"流程{Plugin右侧V角凸点2.moduleInfo.ProcessID}&&{Plugin右侧V角凸点2.moduleInfo.ModuleName}---{Params右侧V角凸点2.m_strRunMessage}");
                            }
                        }
                        #endregion
                        );

                        // Product尺寸.PointResults.Add(point左侧V角凸点1);
                        //Product尺寸.PointResults.Add(point左侧V角凸点2);
                        Product尺寸.PointResults.Add(point右侧V角凸点1);
                        Product尺寸.PointResults.Add(point右侧V角凸点2);
                       // HOperatorSet.GenCrossContourXld(out cross, point左侧V角凸点1.Row, point左侧V角凸点1.Col, 10, 45);
                       //ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                       // HOperatorSet.GenCrossContourXld(out cross, point左侧V角凸点2.Row, point左侧V角凸点2.Col, 10, 45);
                       // ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                        HOperatorSet.GenCrossContourXld(out cross, point右侧V角凸点1.Row, point右侧V角凸点1.Col, 10, 45);
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                        HOperatorSet.GenCrossContourXld(out cross, point右侧V角凸点2.Row, point右侧V角凸点2.Col, 10, 45);
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });

                    }
                    #endregion

                    #region Blob模块执行
                    //ObservableCollection<NgDefectResult> ngDefect左底部V角检测有无 = new ObservableCollection<NgDefectResult>();
                    ObservableCollection<NgDefectResult> ngDefect右底部V角检测有无 = new ObservableCollection<NgDefectResult>();
                    ObservableCollection<NgDefectResult> ngDefect极片有无 = new ObservableCollection<NgDefectResult>();
                    ObservableCollection<NgDefectResult> ngDefect极耳翻折检测 = new ObservableCollection<NgDefectResult>();
                    ObservableCollection<NgDefectResult> ngDefect极耳余料检测 = new ObservableCollection<NgDefectResult>();
                    // ObservableCollection<NgDefectResult> ngDefect极耳涂布内翻检测 = new ObservableCollection<NgDefectResult>(); 
                    ObservableCollection<NgDefectResult> ngDefect圆角翻折检测 = new ObservableCollection<NgDefectResult>();
                    //List<RegionShowInfo> RegionShow左底部V角检测有无 = new List<RegionShowInfo>();
                    List<RegionShowInfo> RegionShow右底部V角检测有无 = new List<RegionShowInfo>();
                    List<RegionShowInfo> RegionShow极片有无 = new List<RegionShowInfo>();
                    List<RegionShowInfo> RegionShow极耳翻折检测 = new List<RegionShowInfo>();
                    List<RegionShowInfo> RegionShow极耳余料检测 = new List<RegionShowInfo>();
                    // List<RegionShowInfo> RegionShow极耳涂布内翻检测 = new List<RegionShowInfo>(); 
                    List<RegionShowInfo> RegionShow圆角翻折检测 = new List<RegionShowInfo>();

                    //开并行吧，毕竟也耗时间
                    Parallel.Invoke(
                  //#region 左底部V角检测有无
                        //() =>
                        //{
                            //if (!v角检测启用) return;
                            //IPlugin Plugin左底部V角检测有无 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"左底部V角检测有无");
                            //ParamsBlobAnalysis params左底部V角检测有无 = Plugin左底部V角检测有无.PluginParams as ParamsBlobAnalysis;
                            //params左底部V角检测有无.ho_Image = InfoImgInfo.ho_image;
                            //params左底部V角检测有无.m_fBaseCol = point基准.Col;
                            //params左底部V角检测有无.m_fBaseRow = point基准.Row;
                            // paramsBlobAnalysis.m_fBaseAngle = 0;
                            //params左底部V角检测有无.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                            //params左底部V角检测有无.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                            // paramsBlobAnalysis.m_fCurrentAngle = 0;
                            //params左底部V角检测有无.m_bUsePositionFollow = true;
                            //if (params左底部V角检测有无.m_bIsEnable)
                            //{
                                //if (Plugin左底部V角检测有无.ExecuteObj())
                                //{
                                    //RegionShow左底部V角检测有无.Add(new RegionShowInfo() { m_hRegion = params左底部V角检测有无.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                    //if (params左底部V角检测有无.m_lMaskRoiParams.Count > 0 && params左底部V角检测有无.m_ho_OutMaskRoiRegion != null)
                                    //{
                                        //RegionShow左底部V角检测有无.Add(new RegionShowInfo() { m_hRegion = params左底部V角检测有无.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                    //}

                                    //foreach (var item in params左底部V角检测有无.m_lOutRegionResults)
                                    //{
                                        //try
                                        //{

                                            //HOperatorSet.SelectObj(params左底部V角检测有无.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                            //HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                            //HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                            //NgDefectResult ngDefect = new NgDefectResult();
                                            //ngDefect.T_ModuleName = "左底部V角检测";
                                            //ngDefect.ClassName = DieCutDefectCatalog.V角检测有无;
                                            //ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                            //ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                            //ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                            //ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                            //ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                            //ngDefect.PixelToMmH = Calipix_x;
                                            //ngDefect.PixelToMmV = Calipix_y;
                                            //ngDefect.Region = temp;
                                            //ngDefect.CropImage = imagePart;
                                            //ngDefect左底部V角检测有无.Add(ngDefect);


                                        //}
                                        //catch (Exception ee)
                                        //{

                                            //ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"结果__流程{Plugin左底部V角检测有无.moduleInfo.ProcessID}&&{Plugin左底部V角检测有无.moduleInfo.ModuleName}", describe = $"流程{Plugin左底部V角检测有无.moduleInfo.ProcessID}&&{Plugin左底部V角检测有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                            //HTuple end1 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                            //ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end1.D.ToString("0.00")}" });
                                            //HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                            //failure.Fail(SizeBranchFailed);
                                            //return;
                                            //throw;
                                        //}


                                    //}
                                //}
                                //else
                                //{
                                    //ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin左底部V角检测有无.moduleInfo.ProcessID}&&{Plugin左底部V角检测有无.moduleInfo.ModuleName}", describe = $"流程{Plugin左底部V角检测有无.moduleInfo.ProcessID}&&{Plugin左底部V角检测有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                    //HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                    //failure.Fail(SizeBranchFailed);
                                    //return;
                                //}
                            //}



                        //},
                    //#endregion
                  //
                    #region 右底部V角检测有无
                            () =>
                            {
                                if (!v角检测启用) return;
                                IPlugin Plugin右底部V角检测有无 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"右底部V角检测有无");
                                ParamsBlobAnalysis params右底部V角检测有无 = Plugin右底部V角检测有无.PluginParams as ParamsBlobAnalysis;
                                params右底部V角检测有无.ho_Image = InfoImgInfo.ho_image;
                                params右底部V角检测有无.m_fBaseCol = point基准.Col;
                                params右底部V角检测有无.m_fBaseRow = point基准.Row;
                                // paramsBlobAnalysis.m_fBaseAngle = 0;
                                params右底部V角检测有无.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                                params右底部V角检测有无.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                                // paramsBlobAnalysis.m_fCurrentAngle = 0;
                                params右底部V角检测有无.m_bUsePositionFollow = true;

                                if (params右底部V角检测有无.m_bIsEnable)
                                {
                                    if (Plugin右底部V角检测有无.ExecuteObj())
                                    {

                                        RegionShow右底部V角检测有无.Add(new RegionShowInfo() { m_hRegion = params右底部V角检测有无.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                        if (params右底部V角检测有无.m_lMaskRoiParams.Count > 0 && params右底部V角检测有无.m_ho_OutMaskRoiRegion != null)
                                        {
                                            RegionShow右底部V角检测有无.Add(new RegionShowInfo() { m_hRegion = params右底部V角检测有无.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                        }

                                        foreach (var item in params右底部V角检测有无.m_lOutRegionResults)
                                        {
                                            try
                                            {

                                                HOperatorSet.SelectObj(params右底部V角检测有无.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                                HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                                HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                                NgDefectResult ngDefect = new NgDefectResult();
                                                ngDefect.T_ModuleName = "右底部V角检测";
                                                ngDefect.ClassName = DieCutDefectCatalog.V角检测有无;
                                                ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                                ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                                ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                                ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                                ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                                ngDefect.PixelToMmH = Calipix_x;
                                                ngDefect.PixelToMmV = Calipix_y;
                                                ngDefect.Region = temp;
                                                ngDefect.CropImage = imagePart;
                                                ngDefect右底部V角检测有无.Add(ngDefect);

                                            }
                                            catch (Exception ee)
                                            {
                                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin右底部V角检测有无.moduleInfo.ProcessID}&&{Plugin右底部V角检测有无.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin右底部V角检测有无.moduleInfo.ProcessID}&&{Plugin右底部V角检测有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                                HTuple end2 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                                ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end2.D.ToString("0.00")}" });
                                                failure.Fail(SizeBranchFailed);
                                                return;
                                                //throw;
                                            }


                                        }
                                    }
                                    else
                                    {

                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin右底部V角检测有无.moduleInfo.ProcessID}&&{Plugin右底部V角检测有无.moduleInfo.ModuleName}", describe = $"流程{Plugin右底部V角检测有无.moduleInfo.ProcessID}&&{Plugin右底部V角检测有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                        failure.Fail(SizeBranchFailed);
                                        return;
                                    }
                                }

                            },
                    #endregion

                    #region 极片有无
                    () =>
                    {
                        IPlugin Plugin极片有无 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极片有无");
                        ParamsBlobAnalysis params极片有无 = Plugin极片有无.PluginParams as ParamsBlobAnalysis;
                        params极片有无.ho_Image = InfoImgInfo.ho_image;
                        params极片有无.m_fBaseCol = point基准.Col;
                        params极片有无.m_fBaseRow = point基准.Row;
                        // paramsBlobAnalysis.m_fBaseAngle = 0;
                        params极片有无.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                        params极片有无.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                        // paramsBlobAnalysis.m_fCurrentAngle = 0;
                        params极片有无.m_bUsePositionFollow = true;

                        if (params极片有无.m_bIsEnable)
                        {
                            if (Plugin极片有无.ExecuteObj())
                            {
                                RegionShow极片有无.Add(new RegionShowInfo() { m_hRegion = params极片有无.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                if (params极片有无.m_lMaskRoiParams.Count > 0 && params极片有无.m_ho_OutMaskRoiRegion != null)
                                {
                                    RegionShow极片有无.Add(new RegionShowInfo() { m_hRegion = params极片有无.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                }

                                foreach (var item in params极片有无.m_lOutRegionResults)
                                {
                                    try
                                    {

                                        HOperatorSet.SelectObj(params极片有无.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                        HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                        NgDefectResult ngDefect = new NgDefectResult();
                                        ngDefect.T_ModuleName = "极片有无检测";
                                        ngDefect.ClassName = DieCutDefectCatalog.极片有无;
                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                        ngDefect.PixelToMmH = Calipix_x;
                                        ngDefect.PixelToMmV = Calipix_y;
                                        ngDefect.Region = temp;
                                        ngDefect.CropImage = imagePart;
                                        ngDefect极片有无.Add(ngDefect);

                                    }
                                    catch (Exception ee)
                                    {
                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                        HTuple end3 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                        ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end3.D.ToString("0.00")}" });
                                        failure.Fail(SizeBranchFailed);
                                        return;
                                        //throw;
                                    }


                                }
                            }
                            else
                            {

                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}", describe = $"流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                failure.Fail(SizeBranchFailed);
                                return;
                            }
                        }


                    },
                    #endregion ，

                    #region 极耳翻折检测
                              () =>
                              {
                                  IPlugin Plugin极耳翻折检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳翻折检测");
                                  ParamsBlobAnalysis params极耳翻折检测 = Plugin极耳翻折检测.PluginParams as ParamsBlobAnalysis;
                                  params极耳翻折检测.ho_Image = InfoImgInfo.ho_image;
                                  params极耳翻折检测.m_fBaseCol = point基准.Col;
                                  params极耳翻折检测.m_fBaseRow = point基准.Row;
                                  // paramsBlobAnalysis.m_fBaseAngle = 0;
                                  params极耳翻折检测.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                                  params极耳翻折检测.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                                  // paramsBlobAnalysis.m_fCurrentAngle = 0;
                                  params极耳翻折检测.m_bUsePositionFollow = true;

                                  if (params极耳翻折检测.m_bIsEnable)
                                  {
                                      if (Plugin极耳翻折检测.ExecuteObj())
                                      {
                                          RegionShow极耳翻折检测.Add(new RegionShowInfo() { m_hRegion = params极耳翻折检测.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                          if (params极耳翻折检测.m_lMaskRoiParams.Count > 0 && params极耳翻折检测.m_ho_OutMaskRoiRegion != null)
                                          {
                                              RegionShow极耳翻折检测.Add(new RegionShowInfo() { m_hRegion = params极耳翻折检测.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                          }

                                          foreach (var item in params极耳翻折检测.m_lOutRegionResults)
                                          {
                                              try
                                              {

                                                  HOperatorSet.SelectObj(params极耳翻折检测.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                                  HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                                  HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                                  NgDefectResult ngDefect = new NgDefectResult();
                                                  ngDefect.T_ModuleName = "极耳翻折检测";
                                                  ngDefect.ClassName = DieCutDefectCatalog.极耳翻折检测;
                                                  ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                                  ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                                  ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                                  ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                                  ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                                  ngDefect.PixelToMmH = Calipix_x;
                                                  ngDefect.PixelToMmV = Calipix_y;
                                                  ngDefect.Region = temp;
                                                  ngDefect.CropImage = imagePart;
                                                  ngDefect极耳翻折检测.Add(ngDefect);

                                              }
                                              catch (Exception ee)
                                              {
                                                  ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极耳翻折检测.moduleInfo.ProcessID}&&{Plugin极耳翻折检测.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin极耳翻折检测.moduleInfo.ProcessID}&&{Plugin极耳翻折检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                                  HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                                  HTuple end4 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                                  ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end4.D.ToString("0.00")}" });
                                                  failure.Fail(SizeBranchFailed);
                                                  return;
                                                  //throw;
                                              }


                                          }
                                      }
                                      else
                                      {

                                          ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极耳翻折检测.moduleInfo.ProcessID}&&{Plugin极耳翻折检测.moduleInfo.ModuleName}", describe = $"流程{Plugin极耳翻折检测.moduleInfo.ProcessID}&&{Plugin极耳翻折检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                          HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                          failure.Fail(SizeBranchFailed);
                                          return;
                                      }
                                  }


                              },
                    #endregion

                    #region 极耳余料检测
                                    () =>
                                    {
                                        IPlugin Plugin极耳余料检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳余料检测");
                                        ParamsBlobAnalysis params极耳余料检测 = Plugin极耳余料检测.PluginParams as ParamsBlobAnalysis;
                                        params极耳余料检测.ho_Image = InfoImgInfo.ho_image;
                                        params极耳余料检测.m_fBaseCol = point基准.Col;
                                        params极耳余料检测.m_fBaseRow = point基准.Row;
                                        // paramsBlobAnalysis.m_fBaseAngle = 0;
                                        params极耳余料检测.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                                        params极耳余料检测.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                                        // paramsBlobAnalysis.m_fCurrentAngle = 0;
                                        params极耳余料检测.m_bUsePositionFollow = true;
                                        if (params极耳余料检测.m_bIsEnable)
                                        {
                                            if (Plugin极耳余料检测.ExecuteObj())
                                            {

                                                RegionShow极耳余料检测.Add(new RegionShowInfo() { m_hRegion = params极耳余料检测.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                                if (params极耳余料检测.m_lMaskRoiParams.Count > 0 && params极耳余料检测.m_ho_OutMaskRoiRegion != null)
                                                {
                                                    RegionShow极耳余料检测.Add(new RegionShowInfo() { m_hRegion = params极耳余料检测.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                                }

                                                foreach (var item in params极耳余料检测.m_lOutRegionResults)
                                                {
                                                    try
                                                    {

                                                        HOperatorSet.SelectObj(params极耳余料检测.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                                        HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                                        NgDefectResult ngDefect = new NgDefectResult();
                                                        ngDefect.T_ModuleName = "极耳余料检测";
                                                        ngDefect.ClassName = DieCutDefectCatalog.极耳余料检测;
                                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                                        ngDefect.PixelToMmH = Calipix_x;
                                                        ngDefect.PixelToMmV = Calipix_y;
                                                        ngDefect.Region = temp;
                                                        ngDefect.CropImage = imagePart;
                                                        ngDefect极耳余料检测.Add(ngDefect);

                                                    }
                                                    catch (Exception ee)
                                                    {
                                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极耳余料检测.moduleInfo.ProcessID}&&{Plugin极耳余料检测.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin极耳余料检测.moduleInfo.ProcessID}&&{Plugin极耳余料检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                                        HTuple end5 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                                        ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end5.D.ToString("0.00")}" });
                                                        failure.Fail(SizeBranchFailed);
                                                        return;
                                                        //throw;
                                                    }


                                                }
                                            }
                                            else
                                            {

                                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极耳余料检测.moduleInfo.ProcessID}&&{Plugin极耳余料检测.moduleInfo.ModuleName}", describe = $"流程{Plugin极耳余料检测.moduleInfo.ProcessID}&&{Plugin极耳余料检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                                HTuple end6 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                                ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end6.D.ToString("0.00")}" });
                                                failure.Fail(SizeBranchFailed);
                                                return;
                                            }
                                        }

                                    }
                    #endregion

                    /* #region 极耳涂布内翻检测
                                    () =>
                                    {


                                        IPlugin Plugin极耳涂布内翻检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极耳涂布内翻检测");
                                        ParamsBlobAnalysis params极耳涂布内翻检测 = Plugin极耳涂布内翻检测.PluginParams as ParamsBlobAnalysis;
                                        params极耳涂布内翻检测.ho_Image = InfoImgInfo.ho_image;
                                        params极耳涂布内翻检测.m_fBaseCol = point基准.Col;
                                        params极耳涂布内翻检测.m_fBaseRow = point基准.Row;
                                        // paramsBlobAnalysis.m_fBaseAngle = 0;
                                        params极耳涂布内翻检测.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                                        params极耳涂布内翻检测.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                                        // paramsBlobAnalysis.m_fCurrentAngle = 0;
                                        params极耳涂布内翻检测.m_bUsePositionFollow = true;
                                        if (params极耳涂布内翻检测.m_bIsEnable)
                                        {
                                            if (Plugin极耳涂布内翻检测.ExecuteObj())
                                            {
                                                RegionShow极耳涂布内翻检测.Add(new RegionShowInfo() { m_hRegion = params极耳涂布内翻检测.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                                if (params极耳涂布内翻检测.m_lMaskRoiParams.Count > 0 && params极耳涂布内翻检测.m_ho_OutMaskRoiRegion != null)
                                                {
                                                    RegionShow极耳涂布内翻检测.Add(new RegionShowInfo() { m_hRegion = params极耳涂布内翻检测.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                                }

                                                foreach (var item in params极耳涂布内翻检测.m_lOutRegionResults)
                                                {
                                                    try
                                                    {

                                                        HOperatorSet.SelectObj(params极耳涂布内翻检测.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                                        HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                                        NgDefectResult ngDefect = new NgDefectResult();
                                                        ngDefect.T_ModuleName = "极耳涂布内翻检测";
                                                        ngDefect.ClassName = DieCutDefectCatalog.极耳涂布内翻检测;
                                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                                        ngDefect.PixelToMmH = Calipix_x;
                                                        ngDefect.PixelToMmV = Calipix_y;
                                                        ngDefect.Region = temp;
                                                        ngDefect.CropImage = imagePart;
                                                        ngDefect极耳涂布内翻检测.Add(ngDefect);

                                                    }
                                                    catch (Exception ee)
                                                    {
                                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极耳涂布内翻检测.moduleInfo.ProcessID}&&{Plugin极耳涂布内翻检测.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin极耳涂布内翻检测.moduleInfo.ProcessID}&&{Plugin极耳涂布内翻检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                                        HTuple end7 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                                        ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end7.D.ToString("0.00")}" });
                                                        failure.Fail(SizeBranchFailed);
                                                        return;
                                                        //throw;
                                                    }


                                                }
                                            }
                                            else
                                            {

                                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极耳涂布内翻检测.moduleInfo.ProcessID}&&{Plugin极耳涂布内翻检测.moduleInfo.ModuleName}", describe = $"流程{Plugin极耳涂布内翻检测.moduleInfo.ProcessID}&&{Plugin极耳涂布内翻检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                                HTuple end8 = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                                                ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end8.D.ToString("0.00")}" });

                                                failure.Fail(SizeBranchFailed);
                                                return;
                                            }
                                        }



                                    }
                                    #endregion */
                                    );

                    #region 圆角翻折检测
                    if (圆角翻折检测启用)
                    {
                        IPlugin Plugin圆角翻折检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"圆角翻折检测");
                        ParamsBlobAnalysis params圆角翻折检测 = Plugin圆角翻折检测.PluginParams as ParamsBlobAnalysis;
                        params圆角翻折检测.ho_Image = InfoImgInfo.ho_image;
                        params圆角翻折检测.m_fBaseCol = point基准.Col;
                        params圆角翻折检测.m_fBaseRow = point基准.Row;
                        params圆角翻折检测.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                        params圆角翻折检测.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                        params圆角翻折检测.m_bUsePositionFollow = true;
                        if (params圆角翻折检测.m_bIsEnable)
                        {
                            if (Plugin圆角翻折检测.ExecuteObj())
                            {
                                RegionShow圆角翻折检测.Add(new RegionShowInfo() { m_hRegion = params圆角翻折检测.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                if (params圆角翻折检测.m_lMaskRoiParams.Count > 0 && params圆角翻折检测.m_ho_OutMaskRoiRegion != null)
                                {
                                    RegionShow圆角翻折检测.Add(new RegionShowInfo() { m_hRegion = params圆角翻折检测.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                }

                                foreach (var item in params圆角翻折检测.m_lOutRegionResults)
                                {
                                    try
                                    {
                                        HOperatorSet.SelectObj(params圆角翻折检测.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                        HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                        NgDefectResult ngDefect = new NgDefectResult();
                                        ngDefect.T_ModuleName = "圆角翻折检测";
                                        ngDefect.ClassName = DieCutDefectCatalog.圆角翻折检测;
                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                        ngDefect.PixelToMmH = Calipix_x;
                                        ngDefect.PixelToMmV = Calipix_y;
                                        ngDefect.Region = temp;
                                        ngDefect.CropImage = imagePart;
                                        ngDefect圆角翻折检测.Add(ngDefect);
                                    }
                                    catch (Exception ee)
                                    {
                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}&&{Plugin圆角翻折检测.moduleInfo.ModuleName}", describe = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}&&{Plugin圆角翻折检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                        failure.Fail(SizeBranchFailed);
                                    }
                                }
                            }
                            else
                            {
                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}&&{Plugin圆角翻折检测.moduleInfo.ModuleName}", describe = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}——出问题，需排查原因，不能开机，停机处理" });
                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                failure.Fail(SizeBranchFailed);
                            }
                        }
                    }
                    #endregion
                   // Product尺寸.ngDefectResults.AddRange(ngDefect左底部V角检测有无);
                    Product尺寸.ngDefectResults.AddRange(ngDefect右底部V角检测有无);
                    Product尺寸.ngDefectResults.AddRange(ngDefect极耳翻折检测);
                    Product尺寸.ngDefectResults.AddRange(ngDefect极耳余料检测);
                    /* Product尺寸.ngDefectResults.AddRange(ngDefect极耳涂布内翻检测); */
                    Product尺寸.ngDefectResults.AddRange(ngDefect圆角翻折检测);
                    Product尺寸.ngDefectResults.AddRange(ngDefect极片有无);

                    // 并行分支里任何一路失败都不能当成 OK：数据不完整，交 Server 判 NG
                    if (failure.Failed)
                    {
                        Product尺寸.ForceNg = true;
                        Product尺寸.ForceNgReason = failure.Reason;
                        // 并行分支在 ThreadPool 上执行，ThreadStatic 作用域不可见；回到流程线程统一标记。
                        FrameOutcomeScope.MarkFailure(FrameFailureKind.RequiredModule, failure.Reason);
                        LogAlgorithmFailure($"尺寸流程并行检测失败：{failure.Reason}");
                    }

                   // ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow左底部V角检测有无);
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow右底部V角检测有无);
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow极耳翻折检测);
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow极耳余料检测);
                    /* ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow极耳涂布内翻检测); */
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow圆角翻折检测);
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow极片有无);
                    #endregion

                    #region 棋盘格坐标转换
                    IPlugin plugin棋盘格标定 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"棋盘格标定");
                    ParamsCACRunCalibration params棋盘格标定 = plugin棋盘格标定?.PluginParams as ParamsCACRunCalibration;
                    // 每帧只检查一次矩阵：无效时整段跳过，不能对每个坐标调用插件。
                    // 模块缺失/禁用保持像素域，不当作失败；矩阵无效属于配置问题，必须 ForceNg。
                    BoardCalibrationCheck calib = BoardCalibrationGuard.Check(plugin棋盘格标定, params棋盘格标定);
                    bool b标定可用 = calib.CanConvert;
                    if (calib.Status == BoardCalibrationStatus.Invalid)
                    {
                        Product尺寸.ForceNg = true;
                        Product尺寸.ForceNgReason = "棋盘格标定矩阵无效：" + calib.Reason;
                        FrameOutcomeScope.MarkFailure(FrameFailureKind.ConfigInvalid, calib.Reason);
                        LogAlgorithmFailure($"流程{ProcessID} 棋盘格标定不可用：{calib.Reason}");
                    }
                    if (b标定可用)
                    {
                        params棋盘格标定.ho_Image = InfoImgInfo.ho_image;
                    }

                    //直线转换坐标
                    for (int i = 0; i < Product尺寸.LineInfosResult.Count; i++)
                    {
                        LineInfo lineInfo = Product尺寸.LineInfosResult[i].Copy();
                        double boardX = 0; double boardY = 0;
                        string errorMessage = null;

                        //起点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(lineInfo.ColBegin, lineInfo.RowBegin,
                           plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            lineInfo.ColBegin = boardX;
                            lineInfo.RowBegin = boardY;
                        }

                        //终点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(lineInfo.ColEnd, lineInfo.RowEnd,
                           plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            lineInfo.ColEnd = boardX;
                            lineInfo.RowEnd = boardY;
                        }
                        //端点已换算到棋盘物理坐标；点集若留在像素域，ParallelLineFit 会把几何质心拉回像素域，
                        //与无点集的交点线（只用端点）混算，线线距离就会差一个标定量级。这里统一丢弃点集，两类线同口径。
                        //Halcon 的端点本就是这组点拟合出的线两端，丢点集的精度损失可忽略。
                        lineInfo.PtsRow = null;
                        lineInfo.PtsCol = null;
                        Product尺寸.LineInfosResult[i] = lineInfo;
                    }

                    //直线交点工具坐标转换
                    for (int i = 0; i < Product尺寸.CrossPointInfos.Count; i++)
                    {
                        OutCrossGroup outCrossGroup = Product尺寸.CrossPointInfos[i].Copy();
                        double boardX = 0; double boardY = 0;
                        string errorMessage = null;

                        //直线1起点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo1.ColBegin, outCrossGroup.LineInfo1.RowBegin,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo1.ColBegin = boardX;
                            outCrossGroup.LineInfo1.RowBegin = boardY;
                        }
                        //直线1终点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo1.ColEnd, outCrossGroup.LineInfo1.RowEnd,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo1.ColEnd = boardX;
                            outCrossGroup.LineInfo1.RowEnd = boardY;
                        }
                        //直线2起点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo2.ColBegin, outCrossGroup.LineInfo2.RowBegin,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo2.ColBegin = boardX;
                            outCrossGroup.LineInfo2.RowBegin = boardY;
                        }
                        //直线2终点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo2.ColEnd, outCrossGroup.LineInfo2.RowEnd,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo2.ColEnd = boardX;
                            outCrossGroup.LineInfo2.RowEnd = boardY;
                        }
                        //交点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.point.Col, outCrossGroup.point.Row,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.point.Col = boardX;
                            outCrossGroup.point.Row = boardY;
                        }

                        Product尺寸.CrossPointInfos[i] = outCrossGroup;
                    }

                    //点坐标转换
                    for (int i = 0; i < Product尺寸.PointResults.Count; i++)
                    {
                        PointInfo point = Product尺寸.PointResults[i].Copy();
                        double boardX = 0; double boardY = 0;
                        string errorMessage = null;

                        if (b标定可用 && ExecuteBoardCalibration(point.Col, point.Row,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            point.Col = boardX;
                            point.Row = boardY;
                        }

                        Product尺寸.PointResults[i] = point;
                    }

                    #endregion

                    //赋值
                    ShowHalconWindow.m_hImage = InfoImgInfo.ho_image;
                    ShowHalconWindow.m_nImageFrameID = InfoImgInfo.image_ID;
                    ShowHalconWindow.m_nProductID = InfoImgInfo.image_ID;

                    HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                    HTuple end = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                    ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end.D.ToString("0.00")}" });
                    ProParam尺寸业务.ProductCallBack(Product尺寸);


                }

            }
            catch (OutOfMemoryException)
            {
                // 内存已不可信：交给 ProcessServices/看门狗，不能按帧吞掉继续跑
                throw;
            }
            catch (Exception ee)
            {
                FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, ee.Message);
                LogFlowException(ProcessID, "ProProcess极片尺寸带极耳检测流程()", ee);

                // 只有第一路能直接写结论；另外两路交给第一路等齐超时兜底，
                // 从别的路线程直接入队会越过更早的帧，把 PLC 的结论错位
                if (currentFrameId > 0 && IsFirstSizeRoute(camID))
                {
                    五金模切帧序号.Abandon(currentFrameId, 五金模切帧序号.FrameStation.尺寸,
                        "尺寸流程异常：" + ee.Message);
                }

                // 尺寸流程异常已由 LogFlowException 按每流程每卷一次上报。
            }
        }

        /// <summary>
        /// 不带极耳侧
        /// </summary>
        /// <param name="process"></param>

        public void RunSizeProcess(Process process)
        {
            int ProcessID = process.processInfo.ProcessID;
            int camID = process.processInfo.CameraID;
            int CurCamSide = camID;
            int PoleMode = 0;
            int CID = camID;
            // catch 里补结算要用
            int currentFrameId = 0;
            try
            {


                //设置当前流程绑定核
                SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(SetCpuID(ProcessID)));

                // V角总开关：每帧读取并同步插件启用位，配方改动无需重启流程
                bool v角检测启用 = ReadV角检测启用();
                SyncV角插件启用(process, v角检测启用);
                bool 圆角翻折检测启用 = Read圆角翻折检测启用();
                Sync圆角翻折插件启用(process, 圆角翻折检测启用);

                //标定系数
                double Calipix_y = Service_Camera.GetCam_CalibrationValue_Y(camID);
                double Calipix_x = Service_Camera.GetCam_CalibrationValue_X(camID);
                //工艺粗定位基准
                //初基准点/预留承接工艺

                PointInfo point基准 = new PointInfo()
                {
                    Col = (m_craft.Get_GlobalVariableItem(CID, "CamBaseCol")?.Value.ToDouble() ?? 0),
                    Row = (m_craft.Get_GlobalVariableItem(CID, "CamBaseRow")?.Value.ToDouble() ?? 0)
                };


                SizeDetectParam ProParam尺寸业务 = m_DicCamOperaParam[CID] as SizeDetectParam;
                var imageQueue = ProParam尺寸业务.alreadyDealGrabImage;
                ProParam尺寸业务.semaphoreSlimCam.Wait(45);
                if (imageQueue.Count > 0)
                {
                    ImageInfo InfoImgInfo = imageQueue.Dequeue();
                    FrameOutcomeScope.MarkWork();
                    五金模切帧计时.ProcessBegin((int)InfoImgInfo.image_ID, 五金模切帧序号.FrameStation.尺寸);
                    五金模切帧计时.VisionBegin((int)InfoImgInfo.image_ID, 五金模切帧序号.FrameStation.尺寸);
                    currentFrameId = (int)InfoImgInfo.image_ID;

                    SizeDectectProduct Product尺寸 = new SizeDectectProduct();
                    Product尺寸.FrameId = (int)InfoImgInfo.image_ID;
                    var failure = new SizeFailureBox();
                    HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_StartTime);
                    Product尺寸.showHalconGroup = new System.Collections.ObjectModel.ObservableCollection<ShowHalconWindow>();

                    Product尺寸.showHalconGroup.Add(new ShowHalconWindow()
                    {
                        WindowName = "原图",
                        m_nImageFrameID = InfoImgInfo.image_ID,
                        m_hImage = InfoImgInfo.ho_image,

                    });

                    ShowHalconWindow ShowHalconWindow = Product尺寸.showHalconGroup[0];
                    #region 交点模块执行
                    IPlugin PluginIntersection = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"粗定位工具");

                    bool success = ProcessCoarseLocation(InfoImgInfo, PluginIntersection, ProcessID, Product尺寸.CrossPointInfos, ShowHalconWindow, out OutCrossGroup Cross粗定位工具PointInfo, "粗定位工具");
                    if (!success)
                    {
                        LogAlgorithmFailure($"流程{PluginIntersection.moduleInfo.ProcessID}的{PluginIntersection.moduleInfo.ModuleName}执行失败");
                    }

                    PointInfo 基准点 = Product尺寸.CrossPointInfos
                        .LastOrDefault(c => c.ModuleName == 基准点来源模块)?.reference_point
                        ?? new PointInfo { Row = 0, Col = 0 };

                    #endregion

                    #region 凸点测量检测模块执行
                    // 总开关关闭：整段 V角凸点测量都不执行（不建点、不进 PointResults、不画十字）
                    if (v角检测启用)
                    {
                        PointInfo pointV角凸点1 = new PointInfo() { nProcessID = ProcessID, ModuleName = "V角凸点1" };
                        PointInfo pointV角凸点2 = new PointInfo() { nProcessID = ProcessID, ModuleName = "V角凸点2" };
                        Parallel.Invoke
                            (
                        #region V角凸点1
                            () =>
                            {
                                IPlugin PluginV角凸点1 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"V角凸点1");
                                ParamsReusableMeasureDetect ParamsV角凸点1 = PluginV角凸点1.PluginParams as ParamsReusableMeasureDetect;
                                ParamsV角凸点1.ho_Image = InfoImgInfo.ho_image;
                                ParamsV角凸点1.EnableJumpDetection = true;
                                ParamsV角凸点1.m_bUsePositionFollow = true;
                                ParamsV角凸点1.m_bCurrentPoseValid = true;
                                ParamsV角凸点1.m_fBaseCol = point基准.Col;
                                ParamsV角凸点1.m_fBaseRow = point基准.Row;
                                ParamsV角凸点1.m_fBaseAngle = 0;
                                ParamsV角凸点1.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                                ParamsV角凸点1.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                                //ParamsV角凸点1.m_fCurrentRow = 0;
                                if (PluginV角凸点1.ExecuteObj())
                                {
                                    if (ParamsV角凸点1.EnableJumpDetection)
                                    {
                                        pointV角凸点1.Col = ParamsV角凸点1.JumpOutput.IntersectionCol;
                                        pointV角凸点1.Row = ParamsV角凸点1.JumpOutput.IntersectionRow;
                                        pointV角凸点1.bIsSuccess = true;
                                    }



                                }
                                else
                                {

                                    LogAlgorithmFailure($"流程{PluginV角凸点1.moduleInfo.ProcessID}&&{PluginV角凸点1.moduleInfo.ModuleName}---{ParamsV角凸点1.m_strRunMessage}");
                                }
                            },
                        #endregion

                        #region V角凸点2
                            () =>
                            {
                                IPlugin PluginV角凸点2 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"V角凸点2");
                                ParamsReusableMeasureDetect ParamsV角凸点2 = PluginV角凸点2.PluginParams as ParamsReusableMeasureDetect;
                                ParamsV角凸点2.ho_Image = InfoImgInfo.ho_image;
                                ParamsV角凸点2.EnableJumpDetection = true;
                                ParamsV角凸点2.m_bUsePositionFollow = true;
                                ParamsV角凸点2.m_bCurrentPoseValid = true;
                                ParamsV角凸点2.m_fBaseCol = point基准.Col;
                                ParamsV角凸点2.m_fBaseRow = point基准.Row;
                                ParamsV角凸点2.m_fBaseAngle = 0;
                                ParamsV角凸点2.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                                ParamsV角凸点2.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                                //ParamsV角凸点2.m_fCurrentRow = 0;
                                if (PluginV角凸点2.ExecuteObj())
                                {
                                    if (ParamsV角凸点2.EnableJumpDetection)
                                    {
                                        pointV角凸点2.Col = ParamsV角凸点2.JumpOutput.IntersectionCol;
                                        pointV角凸点2.Row = ParamsV角凸点2.JumpOutput.IntersectionRow;
                                        pointV角凸点2.bIsSuccess = true;
                                    }



                                }
                                else
                                {

                                    LogAlgorithmFailure($"流程{PluginV角凸点2.moduleInfo.ProcessID}&&{PluginV角凸点2.moduleInfo.ModuleName}---{ParamsV角凸点2.m_strRunMessage}");
                                }
                            }
                        #endregion
                            )
                          ;

                        Product尺寸.PointResults.Add(pointV角凸点1);
                        Product尺寸.PointResults.Add(pointV角凸点2);
                        HOperatorSet.GenCrossContourXld(out HObject cross, pointV角凸点1.Row, pointV角凸点1.Col, 10, 45);
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });
                        HOperatorSet.GenCrossContourXld(out cross, pointV角凸点2.Row, pointV角凸点2.Col, 10, 45);
                        ShowHalconWindow.m_regionShowInfos.Add(new RegionShowInfo() { m_hRegion = cross, m_stuGetColor = HalconColor.gold });

                    }
                    #endregion

                    #region Blob模块执行
                    ObservableCollection<NgDefectResult> ngDefect极片有无 = new ObservableCollection<NgDefectResult>();
                    ObservableCollection<NgDefectResult> ngDefect顶部V角检测有无 = new ObservableCollection<NgDefectResult>();
                    ObservableCollection<NgDefectResult> ngDefect圆角翻折检测 = new ObservableCollection<NgDefectResult>();
                    List<RegionShowInfo> RegionShow极片有无 = new List<RegionShowInfo>();
                    List<RegionShowInfo> RegionShow顶部V角检测有无 = new List<RegionShowInfo>();
                    List<RegionShowInfo> RegionShow圆角翻折检测 = new List<RegionShowInfo>();
                    Parallel.Invoke(

                    #region 极片有无
                        () =>
                        {
                            IPlugin Plugin极片有无 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"极片有无");
                            ParamsBlobAnalysis params极片有无 = Plugin极片有无.PluginParams as ParamsBlobAnalysis;
                            params极片有无.ho_Image = InfoImgInfo.ho_image;
                            params极片有无.m_fBaseCol = point基准.Col;
                            params极片有无.m_fBaseRow = point基准.Row;
                            // paramsBlobAnalysis.m_fBaseAngle = 0;
                            params极片有无.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                            params极片有无.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                            // paramsBlobAnalysis.m_fCurrentAngle = 0;
                            params极片有无.m_bUsePositionFollow = true;
                            if (params极片有无.m_bIsEnable)
                            {
                                if (Plugin极片有无.ExecuteObj())
                                {
                                    RegionShow极片有无.Add(new RegionShowInfo() { m_hRegion = params极片有无.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                    if (params极片有无.m_lMaskRoiParams.Count > 0 && params极片有无.m_ho_OutMaskRoiRegion != null)
                                    {
                                        RegionShow极片有无.Add(new RegionShowInfo() { m_hRegion = params极片有无.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                    }


                                    foreach (var item in params极片有无.m_lOutRegionResults)
                                    {
                                        try
                                        {

                                            HOperatorSet.SelectObj(params极片有无.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                            HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                            HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                            NgDefectResult ngDefect = new NgDefectResult();
                                            ngDefect.T_ModuleName = "极片有无检测";
                                            ngDefect.ClassName = DieCutDefectCatalog.极片有无;
                                            ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                            ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                            ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                            ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                            ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                            ngDefect.PixelToMmH = Calipix_x;
                                            ngDefect.PixelToMmV = Calipix_y;
                                            ngDefect.Region = temp;
                                            ngDefect.CropImage = imagePart;
                                            ngDefect极片有无.Add(ngDefect);

                                        }
                                        catch (Exception ee)
                                        {
                                            ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });

                                            HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                            failure.Fail(SizeBranchFailed);
                                            return;
                                            //throw;
                                        }


                                    }
                                }
                                else
                                {

                                    ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}", describe = $"流程{Plugin极片有无.moduleInfo.ProcessID}&&{Plugin极片有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });

                                    HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                    failure.Fail(SizeBranchFailed);
                                    return;
                                }
                            }

                        },
                    #endregion

                    #region 顶部V角检测有无
                    () =>
                    {
                        if (!v角检测启用) return;
                        IPlugin Plugin顶部V角检测有无 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"顶部V角检测有无");
                        ParamsBlobAnalysis params顶部V角检测有无 = Plugin顶部V角检测有无.PluginParams as ParamsBlobAnalysis;
                        params顶部V角检测有无.ho_Image = InfoImgInfo.ho_image;
                        params顶部V角检测有无.m_fBaseCol = point基准.Col;
                        params顶部V角检测有无.m_fBaseRow = point基准.Row;
                        // paramsBlobAnalysis.m_fBaseAngle = 0;
                        params顶部V角检测有无.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                        params顶部V角检测有无.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                        // paramsBlobAnalysis.m_fCurrentAngle = 0;
                        params顶部V角检测有无.m_bUsePositionFollow = true;
                        if (params顶部V角检测有无.m_bIsEnable)
                        {
                            if (Plugin顶部V角检测有无.ExecuteObj())
                            {
                                RegionShow顶部V角检测有无.Add(new RegionShowInfo() { m_hRegion = params顶部V角检测有无.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                if (params顶部V角检测有无.m_lMaskRoiParams.Count > 0 && params顶部V角检测有无.m_ho_OutMaskRoiRegion != null)
                                {
                                    RegionShow顶部V角检测有无.Add(new RegionShowInfo() { m_hRegion = params顶部V角检测有无.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                }

                                foreach (var item in params顶部V角检测有无.m_lOutRegionResults)
                                {
                                    try
                                    {

                                        HOperatorSet.SelectObj(params顶部V角检测有无.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                        HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                        NgDefectResult ngDefect = new NgDefectResult();
                                        ngDefect.T_ModuleName = "顶部V角检测";
                                        ngDefect.ClassName = DieCutDefectCatalog.V角检测有无;
                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                        ngDefect.PixelToMmH = Calipix_x;
                                        ngDefect.PixelToMmV = Calipix_y;
                                        ngDefect.Region = temp;
                                        ngDefect.CropImage = imagePart;
                                        ngDefect顶部V角检测有无.Add(ngDefect);

                                    }
                                    catch (Exception ee)
                                    {
                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin顶部V角检测有无.moduleInfo.ProcessID}&&{Plugin顶部V角检测有无.moduleInfo.ModuleName}", describe = $"结果__流程{Plugin顶部V角检测有无.moduleInfo.ProcessID}&&{Plugin顶部V角检测有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });

                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                        failure.Fail(SizeBranchFailed);
                                        return;
                                        //throw;
                                    }


                                }
                            }
                            else
                            {

                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin顶部V角检测有无.moduleInfo.ProcessID}&&{Plugin顶部V角检测有无.moduleInfo.ModuleName}", describe = $"流程{Plugin顶部V角检测有无.moduleInfo.ProcessID}&&{Plugin顶部V角检测有无.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });

                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                failure.Fail(SizeBranchFailed);
                                return;
                            }
                        }

                        ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow极片有无);
                        ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow顶部V角检测有无);
                    }



                    #endregion

                      );
                    #endregion

                    #region 圆角翻折检测
                    if (圆角翻折检测启用)
                    {
                        IPlugin Plugin圆角翻折检测 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"圆角翻折检测");
                        ParamsBlobAnalysis params圆角翻折检测 = Plugin圆角翻折检测.PluginParams as ParamsBlobAnalysis;
                        params圆角翻折检测.ho_Image = InfoImgInfo.ho_image;
                        params圆角翻折检测.m_fBaseCol = point基准.Col;
                        params圆角翻折检测.m_fBaseRow = point基准.Row;
                        params圆角翻折检测.m_fCurrentCol = Cross粗定位工具PointInfo.point.Col - 基准点.Col;
                        params圆角翻折检测.m_fCurrentRow = Cross粗定位工具PointInfo.point.Row - 基准点.Row;
                        params圆角翻折检测.m_bUsePositionFollow = true;
                        if (params圆角翻折检测.m_bIsEnable)
                        {
                            if (Plugin圆角翻折检测.ExecuteObj())
                            {
                                RegionShow圆角翻折检测.Add(new RegionShowInfo() { m_hRegion = params圆角翻折检测.m_ho_OutLocalRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                if (params圆角翻折检测.m_lMaskRoiParams.Count > 0 && params圆角翻折检测.m_ho_OutMaskRoiRegion != null)
                                {
                                    RegionShow圆角翻折检测.Add(new RegionShowInfo() { m_hRegion = params圆角翻折检测.m_ho_OutMaskRoiRegion.CopyObj(1, -1), m_stuGetColor = HalconColor.orange });
                                }

                                foreach (var item in params圆角翻折检测.m_lOutRegionResults)
                                {
                                    try
                                    {
                                        HOperatorSet.SelectObj(params圆角翻折检测.m_ho_OutSelectedRegion, out HObject temp, item.m_nIndex);
                                        HOperatorSet.SmallestRectangle1(temp, out HTuple row1, out HTuple col1, out HTuple row2, out HTuple col2);
                                        HOperatorSet.CropPart(InfoImgInfo.ho_image, out HObject imagePart, item.m_fCenterRow, item.m_fCenterCol, (col1 - col2).TupleAbs() > 68 ? (col1 - col2).TupleAbs() : (HTuple)68, (row1 - row2).TupleAbs() * 1.1 > 68 ? (row1 - row2).TupleAbs() * 1.1 : (HTuple)68);
                                        NgDefectResult ngDefect = new NgDefectResult();
                                        ngDefect.T_ModuleName = "圆角翻折检测";
                                        ngDefect.ClassName = DieCutDefectCatalog.圆角翻折检测;
                                        ngDefect.Area = item.m_fArea * Calipix_x * Calipix_y;
                                        ngDefect.HeightPx = (row1 - row2).TupleAbs();
                                        ngDefect.WidthPx = (col1 - col2).TupleAbs();
                                        ngDefect.Height = (row1 - row2).TupleAbs() * Calipix_y;
                                        ngDefect.Width = (col1 - col2).TupleAbs() * Calipix_x;
                                        ngDefect.PixelToMmH = Calipix_x;
                                        ngDefect.PixelToMmV = Calipix_y;
                                        ngDefect.Region = temp;
                                        ngDefect.CropImage = imagePart;
                                        ngDefect圆角翻折检测.Add(ngDefect);
                                    }
                                    catch (Exception ee)
                                    {
                                        ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}&&{Plugin圆角翻折检测.moduleInfo.ModuleName}", describe = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}&&{Plugin圆角翻折检测.moduleInfo.ModuleName}——出问题，需排查原因，不能开机，停机处理" });
                                        HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                        failure.Fail(SizeBranchFailed);
                                    }
                                }
                            }
                            else
                            {
                                ReportModuleFailure(new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, name = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}&&{Plugin圆角翻折检测.moduleInfo.ModuleName}", describe = $"流程{Plugin圆角翻折检测.moduleInfo.ProcessID}——出问题，需排查原因，不能开机，停机处理" });
                                HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                                failure.Fail(SizeBranchFailed);
                            }
                        }
                    }
                    #endregion
                    Product尺寸.ngDefectResults.AddRange(ngDefect极片有无);
                    Product尺寸.ngDefectResults.AddRange(ngDefect顶部V角检测有无);
                    Product尺寸.ngDefectResults.AddRange(ngDefect圆角翻折检测);

                    // 并行分支里任何一路失败都不能当成 OK：数据不完整，交 Server 判 NG
                    if (failure.Failed)
                    {
                        Product尺寸.ForceNg = true;
                        Product尺寸.ForceNgReason = failure.Reason;
                        // 并行分支在 ThreadPool 上执行，ThreadStatic 作用域不可见；回到流程线程统一标记。
                        FrameOutcomeScope.MarkFailure(FrameFailureKind.RequiredModule, failure.Reason);
                        LogAlgorithmFailure($"尺寸流程并行检测失败：{failure.Reason}");
                    }

                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow极片有无);
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow顶部V角检测有无);
                    ShowHalconWindow.m_regionShowInfos.AddRange(RegionShow圆角翻折检测);

                    #region 棋盘格坐标转换
                    IPlugin plugin棋盘格标定 = process.m_ModuleObjList.Find(c => c.moduleInfo.ModuleName == $"棋盘格标定");
                    ParamsCACRunCalibration params棋盘格标定 = plugin棋盘格标定?.PluginParams as ParamsCACRunCalibration;
                    // 每帧只检查一次矩阵：无效时整段跳过，不能对每个坐标调用插件。
                    // 模块缺失/禁用保持像素域，不当作失败；矩阵无效属于配置问题，必须 ForceNg。
                    BoardCalibrationCheck calib = BoardCalibrationGuard.Check(plugin棋盘格标定, params棋盘格标定);
                    bool b标定可用 = calib.CanConvert;
                    if (calib.Status == BoardCalibrationStatus.Invalid)
                    {
                        Product尺寸.ForceNg = true;
                        Product尺寸.ForceNgReason = "棋盘格标定矩阵无效：" + calib.Reason;
                        FrameOutcomeScope.MarkFailure(FrameFailureKind.ConfigInvalid, calib.Reason);
                        LogAlgorithmFailure($"流程{ProcessID} 棋盘格标定不可用：{calib.Reason}");
                    }
                    if (b标定可用)
                    {
                        params棋盘格标定.ho_Image = InfoImgInfo.ho_image;
                    }

                    //直线转换坐标
                    for (int i = 0; i < Product尺寸.LineInfosResult.Count; i++)
                    {
                        LineInfo lineInfo = Product尺寸.LineInfosResult[i].Copy();
                        double boardX = 0; double boardY = 0;
                        string errorMessage = null;

                        //起点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(lineInfo.ColBegin, lineInfo.RowBegin,
                           plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            lineInfo.ColBegin = boardX;
                            lineInfo.RowBegin = boardY;
                        }

                        //终点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(lineInfo.ColEnd, lineInfo.RowEnd,
                           plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            lineInfo.ColEnd = boardX;
                            lineInfo.RowEnd = boardY;
                        }
                        //端点已换算到棋盘物理坐标；点集若留在像素域，ParallelLineFit 会把几何质心拉回像素域，
                        //与无点集的交点线（只用端点）混算，线线距离就会差一个标定量级。这里统一丢弃点集，两类线同口径。
                        //Halcon 的端点本就是这组点拟合出的线两端，丢点集的精度损失可忽略。
                        lineInfo.PtsRow = null;
                        lineInfo.PtsCol = null;
                        Product尺寸.LineInfosResult[i] = lineInfo;
                    }

                    //直线交点工具坐标转换
                    for (int i = 0; i < Product尺寸.CrossPointInfos.Count; i++)
                    {
                        OutCrossGroup outCrossGroup = Product尺寸.CrossPointInfos[i].Copy();
                        double boardX = 0; double boardY = 0;
                        string errorMessage = null;

                        //直线1起点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo1.ColBegin, outCrossGroup.LineInfo1.RowBegin,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo1.ColBegin = boardX;
                            outCrossGroup.LineInfo1.RowBegin = boardY;
                        }
                        //直线1终点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo1.ColEnd, outCrossGroup.LineInfo1.RowEnd,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo1.ColEnd = boardX;
                            outCrossGroup.LineInfo1.RowEnd = boardY;
                        }
                        //直线2起点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo2.ColBegin, outCrossGroup.LineInfo2.RowBegin,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo2.ColBegin = boardX;
                            outCrossGroup.LineInfo2.RowBegin = boardY;
                        }
                        //直线2终点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.LineInfo2.ColEnd, outCrossGroup.LineInfo2.RowEnd,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.LineInfo2.ColEnd = boardX;
                            outCrossGroup.LineInfo2.RowEnd = boardY;
                        }
                        //交点坐标转换：标定成功才写物理坐标，失败保留像素坐标
                        if (b标定可用 && ExecuteBoardCalibration(outCrossGroup.point.Col, outCrossGroup.point.Row,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            outCrossGroup.point.Col = boardX;
                            outCrossGroup.point.Row = boardY;
                        }

                        Product尺寸.CrossPointInfos[i] = outCrossGroup;
                    }

                    //点坐标转换
                    for (int i = 0; i < Product尺寸.PointResults.Count; i++)
                    {
                        PointInfo point = Product尺寸.PointResults[i].Copy();
                        double boardX = 0; double boardY = 0;
                        string errorMessage = null;

                        if (b标定可用 && ExecuteBoardCalibration(point.Col, point.Row,
                            plugin棋盘格标定, params棋盘格标定, out boardX, out boardY, out errorMessage))
                        {
                            point.Col = boardX;
                            point.Row = boardY;
                        }

                        Product尺寸.PointResults[i] = point;
                    }

                    #endregion

                    //赋值
                    ShowHalconWindow.m_hImage = InfoImgInfo.ho_image;
                    ShowHalconWindow.m_nImageFrameID = InfoImgInfo.image_ID;
                    ShowHalconWindow.m_nProductID = InfoImgInfo.image_ID;
                    HOperatorSet.CountSeconds(out Product尺寸.detectionTime.Image_EndTime);
                    HTuple end = (Product尺寸.detectionTime.Image_EndTime - Product尺寸.detectionTime.Image_StartTime) * 1000;
                    ShowHalconWindow.m_messageShowInfos.Add(new MessageShowInfo() { m_strMessage = $"当前耗时：{end.D.ToString("0.00")}" });
                    ProParam尺寸业务.ProductCallBack(Product尺寸);
                }
            }
            catch (OutOfMemoryException)
            {
                // 内存已不可信：交给 ProcessServices/看门狗，不能按帧吞掉继续跑
                throw;
            }
            catch (Exception ee)
            {
                FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, ee.Message);
                LogFlowException(ProcessID, "ProProcess极片尺寸检测流程()", ee);

                // 只有第一路能直接写结论；另外两路交给第一路等齐超时兜底，
                // 从别的路线程直接入队会越过更早的帧，把 PLC 的结论错位
                if (currentFrameId > 0 && IsFirstSizeRoute(camID))
                {
                    五金模切帧序号.Abandon(currentFrameId, 五金模切帧序号.FrameStation.尺寸,
                        "尺寸流程异常：" + ee.Message);
                }

                // 尺寸流程异常已由 LogFlowException 按每流程每卷一次上报。
            }
        }

        #region V角总开关

        /// <summary>读取五金配方的 V角总开关；配方未加载时按启用处理。</summary>
        private bool ReadV角检测启用()
        {
            CraftParam_五金模切 craft = m_craft as CraftParam_五金模切;
            return craft == null || craft.V角检测启用;
        }

        /// <summary>按当前配方开关同步所有流程里的 V角插件启用位。</summary>
        private void SyncV角插件启用()
        {
            bool enabled = ReadV角检测启用();
            ProcessManager manager = Project.Instance.Process流程插件管理者;
            if (manager?.List == null) return;

            for (int i = 0; i < manager.List.Count; i++)
            {
                SyncV角插件启用(manager.List[i].process, enabled);
            }
        }

        /// <summary>同步单个流程的 V角插件启用位。</summary>
        private static void SyncV角插件启用(Process process, bool enabled)
        {
            if (process?.m_ModuleObjList == null) return;
            SyncV角模块启用(process, CraftParam_五金模切.V角凸点模块名, enabled);
            SyncV角模块启用(process, CraftParam_五金模切.V角检测模块名, enabled);
        }

        /// <summary>
        /// 只改插件参数 m_bIsEnable，不改 moduleInfo.IsUse。
        /// 配方开关禁用由 CraftParam_DieCutBase.IsModuleDisabledByCraft 派生：调试界面据此灰显，不隐藏模块；
        /// m_bIsEnable 是插件 ExecuteObj 的实际门禁，界面上显示为“模块启用/启用插件”。
        /// </summary>
        private static void SyncV角模块启用(Process process, string[] moduleNames, bool enabled)
        {
            for (int i = 0; i < moduleNames.Length; i++)
            {
                IPlugin plugin = process.GetModuleByName(moduleNames[i]);
                if (plugin == null) continue;

                ParamsBlobAnalysis blob = plugin.PluginParams as ParamsBlobAnalysis;
                if (blob != null) { blob.m_bIsEnable = enabled; continue; }

                ParamsReusableMeasureDetect measure = plugin.PluginParams as ParamsReusableMeasureDetect;
                if (measure != null) measure.m_bIsEnable = enabled;
            }
        }

        #endregion

        #region 圆角翻折检测开关

        /// <summary>读取五金配方的圆角翻折总开关；配方未加载时按启用处理。</summary>
        private bool Read圆角翻折检测启用()
        {
            CraftParam_五金模切 craft = m_craft as CraftParam_五金模切;
            return craft == null || craft.圆角翻折检测启用;
        }

        /// <summary>同步单个流程的圆角翻折插件启用位。</summary>
        private static void Sync圆角翻折插件启用(Process process, bool enabled)
        {
            if (process?.m_ModuleObjList == null) return;
            SyncV角模块启用(process, CraftParam_五金模切.圆角翻折检测模块名, enabled);
        }

        #endregion

        /// <summary>
        /// 取一张可用图像的副本。
        ///
        /// 拼图失败时会拿"图片缓存里的上一帧"做 NG 存档，但那个 HObject 可能已经被
        /// 显示/保存通道释放（key=0），直接 CopyObj 会抛 HALCON #4056 并打断整条流程线程。
        /// 这里先校验再复制，缓存不可用就退回当前帧的图，保证流程不中断。
        /// </summary>
        private static HObject 安全复制(ImageInfo 优先, ImageInfo 兜底)
        {
            if (优先?.ho_image != null && 优先.ho_image.IsInitialized())
            {
                HObject copy = 优先.ho_image.CopyObj(1, -1);
                return copy;
            }
            if (兜底?.ho_image != null && 兜底.ho_image.IsInitialized())
            {
                HObject copy = 兜底.ho_image.CopyObj(1, -1);
                return copy;
            }
            return null;
        }

        /// <summary>流程模块重建后重注入位置跟随的基准点来源，保证界面显示与代码绑定一致。</summary>
        public override void RefreshFollowSources()
        {
            foreach (var item in Project.Instance.m_ProcessList)
            {
                MarkReferenceSource(item.process,
                    "极耳左侧交点", "极片右侧抓边", "极耳右侧抓边", "极片AT抓边",
                    "左侧V角凸点1", "左侧V角凸点2", "右侧V角凸点1", "右侧V角凸点2",
                    "左底部V角检测有无", "右底部V角检测有无", "极片有无",
                    "极耳翻折检测", "极耳余料检测", "极耳涂布内翻检测",
                    "V角凸点1", "V角凸点2", "顶部V角检测有无", "圆角翻折检测");
            }
        }
    }
}