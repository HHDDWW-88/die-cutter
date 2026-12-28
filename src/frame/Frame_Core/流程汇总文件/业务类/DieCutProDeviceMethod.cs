using Frame_Core;
using Frame_Core.pluginParams;
using Frame_Core.业务参数类;
using FrameCommunity.Data;
using HalconDotNet;
using LogTool;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Frame_Core.业务类
{
    /// <summary>
    /// 模切类流程共用的算法工具（粗定位、标定板执行等）。
    ///
    /// 这些方法只依赖入参，不碰设备状态和配方，因此激光与五金共用同一份：
    /// 流程（取图、模块装配、结果投递）按机型各写一份，算法工具只有一份。
    /// </summary>
    public abstract class DieCutFlowAlgorithmBase : BaseProDevice
    {
        /// <summary>位置跟随的基准点来源模块名；改绑定时只改这里，界面显示与取数同源。</summary>
        protected const string 基准点来源模块 = "粗定位工具";

        /// <summary>标定转换失败的日志限流：激光与五金共用，同一流程/模块/原因 10 秒一条。</summary>
        private static readonly KeyedRateLimiter 标定转换失败日志限流 =
            new KeyedRateLimiter(MonotonicClock.NowMs, 256);

        /// <summary>给流程内指定模块写入位置跟随的基准点来源模块名。</summary>
        protected static void MarkReferenceSource(Process process, params string[] moduleNames)
        {
            foreach (string name in moduleNames)
            {
                PluginParamsBase p = process.GetModuleByName(name)?.PluginParams;
                if (p != null) p.m_strReferenceSourceModule = 基准点来源模块;
            }
        }

        /// <summary>
        /// 执行粗定位插件并梳理结果，生成基准点、边线数据及可视化十字标记。
        /// </summary>
        /// <param name="imageInfo">当前处理的图像信息</param>
        /// <param name="plugin">已初始化的粗定位插件实例（需实现 IPlugin）</param>
        /// <param name="processID">当前流程ID</param>
        /// <param name="crossPointInfos">结果列表（引用类型），用于存储交点、线条等数据</param>
        /// <param name="showWindow">显示窗口对象，用于添加十字线和边线的可视化元素</param>
        /// <param name="moduleName">模块名称（用于显示命名），若为 null 则使用 plugin.moduleInfo.ModuleName</param>
        /// <returns>返回插件执行结果（true/false）</returns>
        public bool ProcessCoarseLocation(
            ImageInfo imageInfo,
            IPlugin plugin,
            int processID,
            List<OutCrossGroup> crossPointInfos,
            ShowHalconWindow showWindow, out OutCrossGroup PointCross,
            string moduleName = null, bool defaultFalg = false)
        {
            PointCross = new OutCrossGroup();
            if (plugin == null)
                return false;

            // 获取参数并设置图像和禁用位置跟随
            var paramsFindIntersection = plugin.PluginParams as ParamsFindIntersection;
            if (paramsFindIntersection == null)
                return false;

            paramsFindIntersection.ho_Image = imageInfo.ho_image;
            paramsFindIntersection.m_bUsePositionFollow = false;

            // 模块名（若未指定则使用插件自身的名称）
            string modName = moduleName ?? plugin.moduleInfo.ModuleName;

            // 初始化基准点（默认当前设定值）
            PointInfo pointBase = new PointInfo()
            {
                Col = paramsFindIntersection.m_fCurrentCol,
                Row = paramsFindIntersection.m_fCurrentRow
            };

            // 执行插件
            bool success = plugin.ExecuteObj();

            // 构建两条边线信息
            LineInfo lineInfo1, lineInfo2;

            if (success)
            {
                // 执行成功：使用实际交点坐标
                pointBase.Col = paramsFindIntersection.hv_IntersectionColumn;
                pointBase.Row = paramsFindIntersection.hv_IntersectionRow;

                lineInfo1 = new LineInfo()
                {
                    ColBegin = paramsFindIntersection.hv_Line1_ColumnBegin,
                    RowBegin = paramsFindIntersection.hv_Line1_RowBegin,
                    ColEnd = paramsFindIntersection.hv_Line1_ColumnEnd,
                    RowEnd = paramsFindIntersection.hv_Line1_RowEnd,
                    IsLineSuccessfull = paramsFindIntersection.bl_Line1_FitSuccess,
                    StrLineName = $"{modName}_抓边1",
                    strMoudleName = modName,
                    nProcessID = processID
                };

                lineInfo2 = new LineInfo()
                {
                    ColBegin = paramsFindIntersection.hv_Line2_ColumnBegin,
                    RowBegin = paramsFindIntersection.hv_Line2_RowBegin,
                    ColEnd = paramsFindIntersection.hv_Line2_ColumnEnd,
                    RowEnd = paramsFindIntersection.hv_Line2_RowEnd,
                    IsLineSuccessfull = paramsFindIntersection.bl_Line2_FitSuccess,
                    StrLineName = $"{modName}_抓边2",
                    strMoudleName = modName,
                    nProcessID = processID
                };
            }
            else
            {
                // 执行失败：分别判断每条边是否拟合成功
                if (paramsFindIntersection.bl_Line1_FitSuccess)
                {
                    lineInfo1 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line1_ColumnBegin,
                        RowBegin = paramsFindIntersection.hv_Line1_RowBegin,
                        ColEnd = paramsFindIntersection.hv_Line1_ColumnEnd,
                        RowEnd = paramsFindIntersection.hv_Line1_RowEnd,
                        IsLineSuccessfull = true,
                        StrLineName = $"{modName}_抓边1",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
                else
                {
                    lineInfo1 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line1_RoiMidColumn,
                        RowBegin = paramsFindIntersection.hv_Line1_RoiMidRow,
                        ColEnd = paramsFindIntersection.hv_Line1_RoiMidColumn + 200,
                        RowEnd = paramsFindIntersection.hv_Line1_RoiMidRow + 200,
                        IsLineSuccessfull = false,
                        StrLineName = $"{modName}_抓边1",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }

                if (paramsFindIntersection.bl_Line2_FitSuccess)
                {
                    lineInfo2 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line2_ColumnBegin,
                        RowBegin = paramsFindIntersection.hv_Line2_RowBegin,
                        ColEnd = paramsFindIntersection.hv_Line2_ColumnEnd,
                        RowEnd = paramsFindIntersection.hv_Line2_RowEnd,
                        IsLineSuccessfull = true,
                        StrLineName = $"{modName}_抓边2",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
                else
                {
                    lineInfo2 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line2_RoiMidColumn,   // 修正为 Line2 的 ROI 中点
                        RowBegin = paramsFindIntersection.hv_Line2_RoiMidRow,
                        ColEnd = paramsFindIntersection.hv_Line2_RoiMidColumn + 200,
                        RowEnd = paramsFindIntersection.hv_Line2_RoiMidRow + 200,
                        IsLineSuccessfull = false,
                        StrLineName = $"{modName}_抓边2",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
            }
            //默认给出错误坐标
            if (defaultFalg)
            {
                pointBase.Col = -999;
                pointBase.Row = -999;

            }
            // 封装结果并添加到列表中
            OutCrossGroup outCrossGroup = new OutCrossGroup()
            {
                nProcessID = processID,
                ModuleName = modName,
                LineInfo1 = lineInfo1,
                LineInfo2 = lineInfo2,
                point = pointBase,
                reference_point = paramsFindIntersection.m_bUseReferencePoint
                    ? new PointInfo { Row = paramsFindIntersection.m_fReferenceRow, Col = paramsFindIntersection.m_fReferenceCol, bIsSuccess = true, ModuleName = modName, nProcessID = processID }
                    : new PointInfo { Row = 0, Col = 0, ModuleName = modName, nProcessID = processID }
            };
            crossPointInfos.Add(outCrossGroup);

            // 生成十字交叉线并添加到显示窗口
            HOperatorSet.GenCrossContourXld(out HObject cross, pointBase.Row, pointBase.Col, 10, 45);
            showWindow.m_regionShowInfos.Add(new RegionShowInfo()
            {
                m_hRegion = cross,
                m_stuGetColor = HalconColor.gold
            });
            showWindow.m_lineShowInfos.Add(lineInfo1.Copy());
            showWindow.m_lineShowInfos.Add(lineInfo2.Copy());
            PointCross = outCrossGroup;
            return success;
        }
        public bool ProcessCoarseLocation(
           ImageInfo imageInfo,
           IPlugin plugin,
           int processID,
           List<OutCrossGroup> crossPointInfos,
           ShowHalconWindow showWindow, out OutCrossGroup PointCross, PointInfo Point基准,
           PointInfo Point跟随, PointInfo Point示教点,
           string moduleName = null, bool defaultFalg = false, bool follow = false)
        {
            PointCross = new OutCrossGroup();
            if (plugin == null)
                return false;

            // 获取参数并设置图像
            var paramsFindIntersection = plugin.PluginParams as ParamsFindIntersection;
            if (paramsFindIntersection == null)
                return false;

            paramsFindIntersection.ho_Image = imageInfo.ho_image;
            // 默认不启用位置跟随，按调用方显式传入的标志执行，保证流程层与参数一致
            paramsFindIntersection.m_bUsePositionFollow = follow;
            paramsFindIntersection.m_fBaseCol = Point基准.Col;
            paramsFindIntersection.m_fBaseRow = Point基准.Row;
            paramsFindIntersection.m_fBaseAngle = 0;
            paramsFindIntersection.m_fCurrentCol = Point跟随.Col-Point示教点.Col;
            paramsFindIntersection.m_fCurrentRow = Point跟随.Row-Point示教点.Row;
            paramsFindIntersection.m_fCurrentAngle = 0;


            // 模块名（若未指定则使用插件自身的名称）
            string modName = moduleName ?? plugin.moduleInfo.ModuleName;

            // 初始化当前点（默认当前设定值）
            PointInfo pointCurrent = new PointInfo()
            {
                Col = paramsFindIntersection.m_fCurrentCol,
                Row = paramsFindIntersection.m_fCurrentRow
            };

            // 执行插件
            bool success = plugin.ExecuteObj();

            // 构建两条边线信息
            LineInfo lineInfo1, lineInfo2;

            if (success)
            {
                // 执行成功：使用实际交点坐标
                pointCurrent.Col = paramsFindIntersection.hv_IntersectionColumn;
                pointCurrent.Row = paramsFindIntersection.hv_IntersectionRow;
                pointCurrent.bIsSuccess = success;
                lineInfo1 = new LineInfo()
                {
                    ColBegin = paramsFindIntersection.hv_Line1_ColumnBegin,
                    RowBegin = paramsFindIntersection.hv_Line1_RowBegin,
                    ColEnd = paramsFindIntersection.hv_Line1_ColumnEnd,
                    RowEnd = paramsFindIntersection.hv_Line1_RowEnd,
                    IsLineSuccessfull = paramsFindIntersection.bl_Line1_FitSuccess,
                    StrLineName = $"{modName}_抓边1",
                    strMoudleName = modName,
                    nProcessID = processID
                };

                lineInfo2 = new LineInfo()
                {
                    ColBegin = paramsFindIntersection.hv_Line2_ColumnBegin,
                    RowBegin = paramsFindIntersection.hv_Line2_RowBegin,
                    ColEnd = paramsFindIntersection.hv_Line2_ColumnEnd,
                    RowEnd = paramsFindIntersection.hv_Line2_RowEnd,
                    IsLineSuccessfull = paramsFindIntersection.bl_Line2_FitSuccess,
                    StrLineName = $"{modName}_抓边2",
                    strMoudleName = modName,
                    nProcessID = processID
                };
            }
            else
            {
                // 执行失败：分别判断每条边是否拟合成功
                if (paramsFindIntersection.bl_Line1_FitSuccess)
                {
                    lineInfo1 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line1_ColumnBegin,
                        RowBegin = paramsFindIntersection.hv_Line1_RowBegin,
                        ColEnd = paramsFindIntersection.hv_Line1_ColumnEnd,
                        RowEnd = paramsFindIntersection.hv_Line1_RowEnd,
                        IsLineSuccessfull = true,
                        StrLineName = $"{modName}_抓边1",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
                else
                {
                    lineInfo1 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line1_RoiMidColumn,
                        RowBegin = paramsFindIntersection.hv_Line1_RoiMidRow,
                        ColEnd = paramsFindIntersection.hv_Line1_RoiMidColumn + 200,
                        RowEnd = paramsFindIntersection.hv_Line1_RoiMidRow + 200,
                        IsLineSuccessfull = false,
                        StrLineName = $"{modName}_抓边1",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }

                if (paramsFindIntersection.bl_Line2_FitSuccess)
                {
                    lineInfo2 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line2_ColumnBegin,
                        RowBegin = paramsFindIntersection.hv_Line2_RowBegin,
                        ColEnd = paramsFindIntersection.hv_Line2_ColumnEnd,
                        RowEnd = paramsFindIntersection.hv_Line2_RowEnd,
                        IsLineSuccessfull = true,
                        StrLineName = $"{modName}_抓边2",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
                else
                {
                    lineInfo2 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line2_RoiMidColumn,   // 修正为 Line2 的 ROI 中点
                        RowBegin = paramsFindIntersection.hv_Line2_RoiMidRow,
                        ColEnd = paramsFindIntersection.hv_Line2_RoiMidColumn + 200,
                        RowEnd = paramsFindIntersection.hv_Line2_RoiMidRow + 200,
                        IsLineSuccessfull = false,
                        StrLineName = $"{modName}_抓边2",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }

                //默认给出错误坐标
                if (defaultFalg)
                {
                    pointCurrent.Col = -999;
                    pointCurrent.Row = -999;


                }
            }
 
            // 封装结果并添加到列表中
            OutCrossGroup outCrossGroup = new OutCrossGroup()
            {
                nProcessID = processID,
                ModuleName = modName,
                LineInfo1 = lineInfo1,
                LineInfo2 = lineInfo2,
                point = pointCurrent,
                bIsSuccess=pointCurrent.bIsSuccess,
                reference_point = paramsFindIntersection.m_bUseReferencePoint
                    ? new PointInfo { Row = paramsFindIntersection.m_fReferenceRow, Col = paramsFindIntersection.m_fReferenceCol, bIsSuccess = true, ModuleName = modName, nProcessID = processID }
                    : new PointInfo { Row = 0, Col = 0, ModuleName = modName, nProcessID = processID }
            };
            crossPointInfos.Add(outCrossGroup);

            // 生成十字交叉线并添加到显示窗口
            HOperatorSet.GenCrossContourXld(out HObject cross, pointCurrent.Row, pointCurrent.Col, 10, 45);
            showWindow.m_regionShowInfos.Add(new RegionShowInfo()
            {
                m_hRegion = cross,
                m_stuGetColor = HalconColor.gold
            });
            showWindow.m_lineShowInfos.Add(lineInfo1.Copy());
            showWindow.m_lineShowInfos.Add(lineInfo2.Copy());
            PointCross = outCrossGroup;
            return success;
        }


        public bool ProcessCoarseLocation(
          ImageInfo imageInfo,
          IPlugin plugin,
          int processID,
          ShowHalconWindow showWindow, out OutCrossGroup PointCross, PointInfo Point基准,
          PointInfo Point跟随,
          string moduleName = null, bool defaultFalg = false, bool follow = false)
        {
            PointCross = new OutCrossGroup();
            if (plugin == null)
                return false;

            // 获取参数并设置图像
            var paramsFindIntersection = plugin.PluginParams as ParamsFindIntersection;
            if (paramsFindIntersection == null)
                return false;

            paramsFindIntersection.ho_Image = imageInfo.ho_image;
            paramsFindIntersection.m_bUsePositionFollow = follow;
            paramsFindIntersection.m_fBaseCol = Point基准.Col;
            paramsFindIntersection.m_fBaseRow = Point基准.Row;
            paramsFindIntersection.m_fBaseAngle = 0;
            paramsFindIntersection.m_fCurrentCol = Point跟随.Col;
            paramsFindIntersection.m_fCurrentRow = Point跟随.Row;
            paramsFindIntersection.m_fCurrentAngle = 0;


            // 模块名（若未指定则使用插件自身的名称）
            string modName = moduleName ?? plugin.moduleInfo.ModuleName;

            // 初始化当前点（默认当前设定值）
            PointInfo pointCurrent = new PointInfo()
            {
                Col = paramsFindIntersection.m_fCurrentCol,
                Row = paramsFindIntersection.m_fCurrentRow
            };

            // 执行插件
            bool success = plugin.ExecuteObj();

            // 构建两条边线信息
            LineInfo lineInfo1, lineInfo2;

            if (success)
            {
                // 执行成功：使用实际交点坐标
                pointCurrent.Col = paramsFindIntersection.hv_IntersectionColumn;
                pointCurrent.Row = paramsFindIntersection.hv_IntersectionRow;
                pointCurrent.bIsSuccess = success;
                lineInfo1 = new LineInfo()
                {
                    ColBegin = paramsFindIntersection.hv_Line1_ColumnBegin,
                    RowBegin = paramsFindIntersection.hv_Line1_RowBegin,
                    ColEnd = paramsFindIntersection.hv_Line1_ColumnEnd,
                    RowEnd = paramsFindIntersection.hv_Line1_RowEnd,
                    IsLineSuccessfull = paramsFindIntersection.bl_Line1_FitSuccess,
                    StrLineName = $"{modName}_抓边1",
                    strMoudleName = modName,
                    nProcessID = processID
                };

                lineInfo2 = new LineInfo()
                {
                    ColBegin = paramsFindIntersection.hv_Line2_ColumnBegin,
                    RowBegin = paramsFindIntersection.hv_Line2_RowBegin,
                    ColEnd = paramsFindIntersection.hv_Line2_ColumnEnd,
                    RowEnd = paramsFindIntersection.hv_Line2_RowEnd,
                    IsLineSuccessfull = paramsFindIntersection.bl_Line2_FitSuccess,
                    StrLineName = $"{modName}_抓边2",
                    strMoudleName = modName,
                    nProcessID = processID
                };
            }
            else
            {
                // 执行失败：分别判断每条边是否拟合成功
                if (paramsFindIntersection.bl_Line1_FitSuccess)
                {
                    lineInfo1 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line1_ColumnBegin,
                        RowBegin = paramsFindIntersection.hv_Line1_RowBegin,
                        ColEnd = paramsFindIntersection.hv_Line1_ColumnEnd,
                        RowEnd = paramsFindIntersection.hv_Line1_RowEnd,
                        IsLineSuccessfull = true,
                        StrLineName = $"{modName}_抓边1",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
                else
                {
                    lineInfo1 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line1_RoiMidColumn,
                        RowBegin = paramsFindIntersection.hv_Line1_RoiMidRow,
                        ColEnd = paramsFindIntersection.hv_Line1_RoiMidColumn + 200,
                        RowEnd = paramsFindIntersection.hv_Line1_RoiMidRow + 200,
                        IsLineSuccessfull = false,
                        StrLineName = $"{modName}_抓边1",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }

                if (paramsFindIntersection.bl_Line2_FitSuccess)
                {
                    lineInfo2 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line2_ColumnBegin,
                        RowBegin = paramsFindIntersection.hv_Line2_RowBegin,
                        ColEnd = paramsFindIntersection.hv_Line2_ColumnEnd,
                        RowEnd = paramsFindIntersection.hv_Line2_RowEnd,
                        IsLineSuccessfull = true,
                        StrLineName = $"{modName}_抓边2",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }
                else
                {
                    lineInfo2 = new LineInfo()
                    {
                        ColBegin = paramsFindIntersection.hv_Line2_RoiMidColumn,   // 修正为 Line2 的 ROI 中点
                        RowBegin = paramsFindIntersection.hv_Line2_RoiMidRow,
                        ColEnd = paramsFindIntersection.hv_Line2_RoiMidColumn + 200,
                        RowEnd = paramsFindIntersection.hv_Line2_RoiMidRow + 200,
                        IsLineSuccessfull = false,
                        StrLineName = $"{modName}_抓边2",
                        strMoudleName = modName,
                        nProcessID = processID
                    };
                }

                //默认给出错误坐标
                if (defaultFalg)
                {
                    pointCurrent.Col = -999;
                    pointCurrent.Row = -999;
                    pointCurrent.bIsSuccess = false;

                }
            }
 
            // 封装结果并添加到列表中
            OutCrossGroup outCrossGroup = new OutCrossGroup()
            {
                nProcessID = processID,
                ModuleName = modName,
                LineInfo1 = lineInfo1,
                LineInfo2 = lineInfo2,
                point = pointCurrent,
                bIsSuccess= pointCurrent.bIsSuccess,
                reference_point = paramsFindIntersection.m_bUseReferencePoint
                    ? new PointInfo { Row = paramsFindIntersection.m_fReferenceRow, Col = paramsFindIntersection.m_fReferenceCol, bIsSuccess = true, ModuleName = modName, nProcessID = processID }
                    : new PointInfo { Row = 0, Col = 0, ModuleName = modName, nProcessID = processID }
            };
         

            // 生成十字交叉线并添加到显示窗口
            HOperatorSet.GenCrossContourXld(out HObject cross, pointCurrent.Row, pointCurrent.Col, 10, 45);
            showWindow.m_regionShowInfos.Add(new RegionShowInfo()
            {
                m_hRegion = cross,
                m_stuGetColor = HalconColor.gold
            });
            showWindow.m_lineShowInfos.Add(lineInfo1.Copy());
            showWindow.m_lineShowInfos.Add(lineInfo2.Copy());
            PointCross = outCrossGroup;
            return success;
        }

        public bool ExecuteBoardCalibration(
        double inputPixelCol, double inputPixelRow,
        IPlugin plugin,
        ParamsCACRunCalibration param,
        out double outputBoardX, out double outputBoardY,
        out string errorMessage,
        string processId = "", string moduleName = "")
        {
            param.m_fInputPixelCol = inputPixelCol;
            param.m_fInputPixelRow = inputPixelRow;
            if (plugin.ExecuteObj())
            {
                outputBoardX = param.m_fOutputBoardX;
                outputBoardY = param.m_fOutputBoardY;
                errorMessage = null;
                return true;
            }
            else
            {
                outputBoardX = outputBoardY = 0;
                errorMessage = param.m_strRunMessage;
                long total;
                string key = $"{processId}|{moduleName}|{errorMessage}";
                if (标定转换失败日志限流.ShouldLog(key, 10000, out total))
                {
                    Log4netRecord.ErrorLog.Debug(
                        $"流程{processId}&&{moduleName}---{errorMessage}（累计 {total} 次）");
                }
                return false;
            }
        }
    }
}
