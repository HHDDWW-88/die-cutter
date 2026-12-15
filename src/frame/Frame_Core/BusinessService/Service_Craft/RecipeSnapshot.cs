using System;

namespace Frame_Core
{
    /// <summary>
    /// 配方快照：版本号 + 已完整初始化的配方对象。发布后只读，运行期不再原地修改。
    /// </summary>
    public sealed class RecipeSnapshot
    {
        public readonly long Version;
        public readonly CraftBase Craft;

        public RecipeSnapshot(long version, CraftBase craft)
        {
            Version = version;
            Craft = craft;
        }

        /// <summary>取多个快照中版本最旧的一个；用于在途片/组按进入时的旧快照收尾。</summary>
        public static RecipeSnapshot PickOldest(params RecipeSnapshot[] snapshots)
        {
            RecipeSnapshot oldest = null;
            if (snapshots == null) return null;
            for (int i = 0; i < snapshots.Length; i++)
            {
                RecipeSnapshot item = snapshots[i];
                if (item == null) continue;
                if (oldest == null || item.Version < oldest.Version) oldest = item;
            }
            return oldest;
        }
    }

    /// <summary>
    /// 流程线程的帧级配方上下文：每帧开始时固定当帧快照，帧内所有工艺读取都走同一版本。
    /// shortcut: 流程内派生的 ThreadPool 并行分支读不到 ThreadStatic 帧快照，会回落最新快照；
    /// 保存只在暂停窗口发生，当前正在执行的帧极短，升级为 AsyncLocal 或显式传快照时再处理。
    /// </summary>
    public static class RecipeContext
    {
        [ThreadStatic] private static RecipeSnapshot _frameSnapshot;

        public static RecipeSnapshot CurrentFrameSnapshot
        {
            get { return _frameSnapshot; }
        }

        public static void BeginFrame(RecipeSnapshot snapshot)
        {
            _frameSnapshot = snapshot;
        }

        public static void EndFrame()
        {
            _frameSnapshot = null;
        }

        /// <summary>当前生效的工艺参数：帧内取帧快照，帧外取已发布的最新快照。</summary>
        public static CraftBase CurrentCraft
        {
            get
            {
                RecipeSnapshot frame = _frameSnapshot;
                if (frame != null) return frame.Craft;
                return Project.Instance == null ? null : Project.Instance.CurrentRecipeSnapshot.Craft;
            }
        }
    }
}
