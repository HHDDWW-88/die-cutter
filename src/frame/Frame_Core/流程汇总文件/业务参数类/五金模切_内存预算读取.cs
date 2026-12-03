using System;
using System.Collections.Generic;
using Frame_Core;

namespace Frame_Core.业务参数类
{
    /// <summary>
    /// 从当前工程相机配置读取五金帧缓冲预算，供启动状态栏与开始膜卷校验共用。
    /// 只读内存里的 CameraParameter，不碰磁盘；纯校验逻辑在 五金模切内存预算 里。
    /// </summary>
    public static class 五金模切内存预算读取
    {
        /// <summary>当前五金相机预算问题列表；非五金或配置未加载时返回空。</summary>
        public static List<string> ValidateCurrent()
        {
            List<string> problems = new List<string>();
            try
            {
                Project project = Project.Instance;
                if (project == null || project.systemInfo == null ||
                    project.systemInfo.CraftType != MaterialCrafEnum.五金模切)
                    return problems;

                var profile = DeviceProfileRegistry.Resolve(MaterialCrafEnum.五金模切);
                var devs = project.M_CamParam == null ? null : project.M_CamParam.l_CameraDevs;
                if (profile == null || devs == null) return problems;

                List<int> megabytes = new List<int>();
                List<预算相机类别> kinds = new List<预算相机类别>();
                List<string> names = new List<string>();

                for (int i = 0; i < profile.CamSlots.Count && i < devs.Count; i++)
                {
                    var dev = devs[i];
                    if (dev == null || dev.CameraParameter == null) continue;

                    CamSlotDef slot = profile.CamSlots[i];
                    megabytes.Add(dev.CameraParameter.MaxPendingMegabytes);
                    kinds.Add(ToKind(slot.Role));
                    names.Add(string.IsNullOrEmpty(dev.CameraParameter.CameraName)
                        ? slot.DisplayName
                        : dev.CameraParameter.CameraName);
                }

                return 五金模切内存预算.Validate(megabytes, kinds, names);
            }
            catch
            {
                // 配置读取异常交给启动自检/日志，不在这里阻断。
                return problems;
            }
        }

        /// <summary>
        /// 相机配置保存后把预算/显示名刷新到运行期 BaseProParam；
        /// 否则开始校验看到新值、运行时还在用旧预算。
        /// </summary>
        public static void RefreshBindings()
        {
            try
            {
                Project project = Project.Instance;
                if (project == null || project.systemInfo == null ||
                    project.systemInfo.CraftType != MaterialCrafEnum.五金模切)
                    return;

                var profile = DeviceProfileRegistry.Resolve(MaterialCrafEnum.五金模切);
                var device = project.baseProDevice;
                var devs = project.M_CamParam == null ? null : project.M_CamParam.l_CameraDevs;
                if (profile == null || device == null || devs == null) return;

                for (int i = 0; i < profile.CamSlots.Count && i < devs.Count; i++)
                {
                    var dev = devs[i];
                    if (dev == null || dev.CameraParameter == null) continue;
                    BaseProParam param;
                    if (!device.m_DicCamOperaParam.TryGetValue(i, out param) || param == null) continue;

                    CamSlotDef slot = profile.CamSlots[i];
                    param.MaxPendingMegabytes = dev.CameraParameter.MaxPendingMegabytes;
                    param.DisplayName = string.IsNullOrEmpty(dev.CameraParameter.CameraName)
                        ? slot.DisplayName
                        : dev.CameraParameter.CameraName;
                }
            }
            catch { }
        }

        /// <summary>当前尺寸三路共享预算（最小值）；读不到返回 0。</summary>
        public static int GetSizeGroupMegabytes()
        {
            try
            {
                Project project = Project.Instance;
                if (project == null || project.systemInfo == null ||
                    project.systemInfo.CraftType != MaterialCrafEnum.五金模切)
                    return 0;

                var profile = DeviceProfileRegistry.Resolve(MaterialCrafEnum.五金模切);
                var devs = project.M_CamParam == null ? null : project.M_CamParam.l_CameraDevs;
                if (profile == null || devs == null) return 0;

                List<int> megabytes = new List<int>();
                List<预算相机类别> kinds = new List<预算相机类别>();

                for (int i = 0; i < profile.CamSlots.Count && i < devs.Count; i++)
                {
                    var dev = devs[i];
                    if (dev == null || dev.CameraParameter == null) continue;
                    megabytes.Add(dev.CameraParameter.MaxPendingMegabytes);
                    kinds.Add(ToKind(profile.CamSlots[i].Role));
                }

                return 五金模切内存预算.SizeGroupMegabytes(megabytes, kinds);
            }
            catch
            {
                return 0;
            }
        }

        private static 预算相机类别 ToKind(CamRole role)
        {
            if (role == CamRole.模切主相机 || role == CamRole.模切从相机) return 预算相机类别.线扫;
            if (role == CamRole.尺寸检测) return 预算相机类别.尺寸;
            return 预算相机类别.其它;
        }
    }
}
