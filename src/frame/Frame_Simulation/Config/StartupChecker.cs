using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Frame_Simulation.Config
{
    /// <summary>
    /// 启动体检。仿真的价值一半在"能跑"，另一半在"跑错时能立刻说清哪里错"，
    /// 所以这里把问题分成阻断/警告/提示三级，而不是笼统一个 MessageBox。
    /// </summary>
    public static class StartupChecker
    {
        public static SimCheckResult Check(SimulationConfig config, SimCheckInput input)
        {
            SimCheckResult result = new SimCheckResult();
            if (input == null) input = new SimCheckInput();

            CheckConfig(config, result);
            CheckCameras(input, result);
            CheckPlc(input, result);
            CheckPeripherals(input, result);
            CheckDataRoot(input, result);

            return result;
        }

        private static void CheckConfig(SimulationConfig config, SimCheckResult result)
        {
            if (config == null)
            {
                result.Add(SimCheckLevel.Blocking, "仿真配置", "配置为空，无法启动。");
                return;
            }

            bool blocking;
            foreach (string problem in config.Validate(out blocking))
            {
                result.Add(blocking ? SimCheckLevel.Blocking : SimCheckLevel.Warning, "仿真配置", problem);
            }

            if (config.CapacityPerMinute > 0)
            {
                result.Add(SimCheckLevel.Info, "节拍",
                    string.Format("产能 {0} 片/分 → 每 {1} ms 取一张图。", config.CapacityPerMinute, config.FrameIntervalMs));
            }
        }

        private static void CheckCameras(SimCheckInput input, SimCheckResult result)
        {
            // 启动阶段缺目录只警告：主界面入口在软件里，阻断会让用户无法进去修。
            SimImageRules.CheckCameras(input, result, false);
        }

        private static void CheckPlc(SimCheckInput input, SimCheckResult result)
        {
            if (input.PlcPort < 1 || input.PlcPort > 65535)
            {
                result.Add(SimCheckLevel.Blocking, "PLC", "监听端口非法：" + input.PlcPort);
                return;
            }

            if (!IsPortFree(input.PlcPort))
            {
                result.Add(SimCheckLevel.Blocking, "PLC",
                    string.Format("端口 {0} 已被占用，PLC 仿真服务端无法启动。", input.PlcPort));
            }
        }

        private static void CheckPeripherals(SimCheckInput input, SimCheckResult result)
        {
            if (!input.LightConfigured)
            {
                result.Add(SimCheckLevel.Warning, "光源", "未检测到光源控制器配置；仿真不模拟光源，流程若依赖光源状态会表现异常。");
            }

            if (!input.MotionCardConfigured)
            {
                result.Add(SimCheckLevel.Warning, "运控IO", "未检测到运动控制卡配置；仿真不模拟 IO，心跳脉冲与工位信号不会真实产生。");
            }
        }

        private static void CheckDataRoot(SimCheckInput input, SimCheckResult result)
        {
            if (string.IsNullOrWhiteSpace(input.DataRoot)) return;
            try
            {
                if (!Directory.Exists(input.DataRoot)) Directory.CreateDirectory(input.DataRoot);
                result.Add(SimCheckLevel.Info, "数据目录", input.DataRoot);
            }
            catch (Exception ex)
            {
                result.Add(SimCheckLevel.Blocking, "数据目录", "无法创建/访问：" + ex.Message);
            }
        }

        /// <summary>探测端口是否可绑定。占用了就是阻断项，不要等到服务端启动才报。</summary>
        private static bool IsPortFree(int port)
        {
            try
            {
                System.Net.Sockets.TcpListener listener =
                    new System.Net.Sockets.TcpListener(System.Net.IPAddress.Any, port);
                listener.Start();
                listener.Stop();
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}