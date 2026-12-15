using Frame_Core;
using Frame_MetalRun;
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 配方发布后的统一应用入口（激光/五金共用）：
    /// 1) 结构型参数（极耳在左侧）只允许空闲时修改，发布后重建流程拓扑；
    /// 2) 同步缺陷极性、设备侧与服务端从配方派生的运行参数；
    /// 3) 刷新主视图的配方派生定义（保留当前卷累计统计）。
    /// 运行/暂停窗口内只允许改非结构参数；在途片/组按各自快照收尾，恢复后新帧从最新快照读取。
    /// </summary>
    public static class RecipeHotApply
    {
        private const int ProcessIdleTimeoutMs = 5000;

        /// <summary>极耳在左侧决定哪路尺寸相机跑带极耳流程，属于流程拓扑型参数。</summary>
        public static bool NeedsTopologyRebuild(CraftBase oldCraft, CraftBase newCraft)
        {
            CraftParam_DieCutBase oldDieCut = oldCraft as CraftParam_DieCutBase;
            CraftParam_DieCutBase newDieCut = newCraft as CraftParam_DieCutBase;
            if (oldDieCut == null || newDieCut == null) return false;
            return ReadTabIsLeft(oldDieCut) != ReadTabIsLeft(newDieCut);
        }

        private static bool ReadTabIsLeft(CraftParam_DieCutBase craft)
        {
            GlobalVariableItem item = craft.Get_GlobalVariableItem("极耳在左侧");
            return item != null && item.Value.ToInt() == 1;
        }

        /// <summary>膜卷是否进行中（运行/暂停/停止排空/故障）；空闲才允许修改流程拓扑型参数。</summary>
        public static bool IsRollActive()
        {
            MetalRunController run = GetMetalRun();
            if (run != null) return run.State != MetalRunState.Idle;
            return Project.Instance != null && (Project.Instance.Is_Run || Project.Instance.Is_MojuanStart);
        }

        /// <summary>保存前检查：极耳在左侧只允许空闲修改；结构变化需重建流程，先确认当前帧已结束。</summary>
        public static bool CanPrepareStructuralChange(CraftBase oldCraft, CraftBase draftCraft, out string error)
        {
            error = null;
            if (!NeedsTopologyRebuild(oldCraft, draftCraft)) return true;
            if (IsRollActive())
            {
                error = "极耳在左侧决定流程结构，运行中或暂停期间禁止修改，请先结束当前膜卷。";
                return false;
            }
            if (!WaitAllProcessesIdle(ProcessIdleTimeoutMs))
            {
                error = "当前流程仍有帧在处理，请稍后重试保存。";
                return false;
            }
            return true;
        }

        /// <summary>发布新快照后应用；oldSnapshot 为发布前快照，newSnapshot 为已发布快照。</summary>
        public static bool Apply(RecipeSnapshot oldSnapshot, RecipeSnapshot newSnapshot, out string error)
        {
            error = null;
            try
            {
                if (oldSnapshot != null && newSnapshot != null
                    && NeedsTopologyRebuild(oldSnapshot.Craft, newSnapshot.Craft))
                {
                    if (IsRollActive())
                    {
                        error = "极耳在左侧决定流程结构，运行中或暂停期间禁止修改，请先结束当前膜卷。";
                        return false;
                    }
                    if (!WaitAllProcessesIdle(ProcessIdleTimeoutMs))
                    {
                        error = "流程仍在处理当前帧，配方已保存但流程未重建，请稍后重新保存。";
                        return false;
                    }

                    if (!Project.Instance.ReadProject())
                    {
                        error = "配方已保存，但流程重建失败：" + Project.Instance.Process流程插件管理者.LastError;
                        return false;
                    }
                }

                // 极性写入缺陷模块参数；流程重建时 Load 已做过一次，未重建时在这里同步
                Project.Instance.Process流程插件管理者.SyncDefectPolarity();
                // V角等设备侧模块启用位立即同步
                Project.Instance.baseProDevice?.ApplyRecipeChange();
                // 服务端派生运行参数（信号通道、脉宽/心跳、纠偏参数等）
                ProjectFactory.F_Server?.WorkServerBase?.ApplyRecipeChange();

                // 主视图按新配方重建“定义”，保留当前卷累计统计
                ProjectFactory.F_View?.ProjectView?.OnRecipeChanged();
                return true;
            }
            catch (Exception ex)
            {
                error = "配方已保存，但应用新参数异常：" + ex.Message;
                return false;
            }
        }

        private static bool WaitAllProcessesIdle(int timeoutMs)
        {
            List<ProcessServices> services = Project.Instance.m_ProcessList;
            if (services == null) return true;
            Stopwatch sw = Stopwatch.StartNew();
            foreach (ProcessServices service in services)
            {
                if (service == null) continue;
                int remaining = timeoutMs - (int)sw.ElapsedMilliseconds;
                if (remaining < 0) remaining = 0;
                if (!service.WaitIdle(remaining)) return false;
            }
            return true;
        }

        private static MetalRunController GetMetalRun()
        {
            Server_五金模切 metal = ProjectFactory.F_Server == null
                ? null
                : ProjectFactory.F_Server.WorkServerBase as Server_五金模切;
            return metal == null ? null : metal.RunControl;
        }
    }
}
