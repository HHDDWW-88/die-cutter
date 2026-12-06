using System;
using System.Collections.Generic;
using System.Linq;
using Frame_Core;
using Frame_Core.pluginParams;
using Frame_Core.业务参数类;
using Frame_Simulation.Config;

namespace Mef_VisionFrame.Simulation
{
    /// <summary>
    /// 仿真开始生产前的宿主侧校验：把流程模块与相机配置翻译成纯数据，
    /// 交给 StartPreflightChecker 判定。宿主不引用 Plugin.CACRunCalibration，
    /// 只读 ParamsCACRunCalibration 的矩阵 List，不使用 m_bHasValidMatrix。
    /// </summary>
    public static class SimStartPreflight
    {
        /// <summary>开始前（仅仿真）：矩阵/图片问题阻断。</summary>
        public static SimCheckResult CheckForStart()
        {
            return StartPreflightChecker.Check(new StartPreflightInput
            {
                Matrices = CollectMatrixItems(),
                Cameras = CollectImageItems(),
                ForStart = true,
            });
        }

        /// <summary>主界面提示条：矩阵与图片问题降为警告。</summary>
        public static List<string> GetStartupWarnings()
        {
            try
            {
                SimCheckResult result = StartPreflightChecker.Check(new StartPreflightInput
                {
                    Matrices = CollectMatrixItems(),
                    Cameras = CollectImageItems(),
                    ForStart = false,
                });
                return result.Entries.Select(e => e.ToLine()).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>真机开始前：矩阵只告警，不阻断（保持既有行为）。</summary>
        public static List<string> GetMatrixWarnings()
        {
            try
            {
                SimCheckResult result = StartPreflightChecker.Check(new StartPreflightInput
                {
                    Matrices = CollectMatrixItems(),
                    Cameras = null,
                    ForStart = false,
                });
                return result.Entries.Select(e => e.ToLine()).ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        private static List<CalibrationMatrixCheckItem> CollectMatrixItems()
        {
            List<CalibrationMatrixCheckItem> items = new List<CalibrationMatrixCheckItem>();
            if (Project.Instance == null || Project.Instance.m_ProcessList == null) return items;

            foreach (ProcessServices service in Project.Instance.m_ProcessList)
            {
                if (service == null || service.process == null || service.process.m_ModuleObjList == null) continue;

                foreach (IPlugin module in service.process.m_ModuleObjList)
                {
                    if (module == null) continue;
                    ParamsCACRunCalibration matrix = module.PluginParams as ParamsCACRunCalibration;
                    if (matrix == null) continue;

                    string reason;
                    MatrixIntegrity integrity = CalibrationMatrixValidator.Check(
                        matrix.m_lPixelToBoardMatrix, matrix.m_lBoardToPixelMatrix, out reason);

                    items.Add(new CalibrationMatrixCheckItem
                    {
                        ProcessId = service.process.processInfo == null ? -1 : service.process.processInfo.ProcessID,
                        ProcessName = service.process.processInfo == null ? "" : service.process.processInfo.ProcessName,
                        ModuleName = module.moduleInfo == null ? "棋盘格标定" : module.moduleInfo.ModuleName,
                        Enabled = matrix.m_bIsEnable,
                        Integrity = ToCheckIntegrity(integrity),
                        Reason = reason,
                    });
                }
            }

            return items;
        }

        private static List<SimCameraCheckItem> CollectImageItems()
        {
            SimCheckInput input = SimBootstrap.LastCheckInput;
            if (input == null)
            {
                SimBootstrap.RefreshImageProbes();
                input = SimBootstrap.LastCheckInput;
            }

            return input == null || input.Cameras == null
                ? new List<SimCameraCheckItem>()
                : new List<SimCameraCheckItem>(input.Cameras);
        }

        private static MatrixCheckIntegrity ToCheckIntegrity(MatrixIntegrity integrity)
        {
            switch (integrity)
            {
                case MatrixIntegrity.Valid: return MatrixCheckIntegrity.Valid;
                case MatrixIntegrity.Missing: return MatrixCheckIntegrity.Missing;
                default: return MatrixCheckIntegrity.Invalid;
            }
        }
    }
}
