using System;
using System.Collections.Generic;

namespace Frame_Core.业务参数类
{
    /// <summary>预算校验用的相机类别。放在纯逻辑文件里，避免测试工程引入 CamRole/相机类型。</summary>
    public enum 预算相机类别
    {
        线扫 = 0,
        尺寸 = 1,
        其它 = 2,
    }

    /// <summary>
    /// 五金模切相机帧缓冲预算的纯逻辑：单位换算、范围校验、尺寸组最小值、总预算校验。
    /// 不引用 Halcon/相机/UI，便于 MetalRunHarness 直接链接测试。
    /// </summary>
    public static class 五金模切内存预算
    {
        public const int 最小兆字节 = 64;
        public const int 最大兆字节 = 1024;
        /// <summary>相机队列有效预算合计上限：总盘子 4GB，预留 1GB 给 EA/显示/拼接副本。</summary>
        public const int 相机队列总兆字节 = 3072;
        public const int 线扫建议兆字节 = 512;
        public const int 尺寸建议兆字节 = 256;

        /// <summary>校验每个相机的预算与合计；返回中文问题列表，空表示通过。</summary>
        public static List<string> Validate(IList<int> megabytes, IList<预算相机类别> kinds, IList<string> names)
        {
            List<string> problems = new List<string>();
            if (megabytes == null || kinds == null || names == null) return problems;

            long 线扫合计 = 0;
            long 其它合计 = 0;
            List<int> 尺寸预算 = new List<int>();

            for (int i = 0; i < megabytes.Count && i < kinds.Count; i++)
            {
                int mb = megabytes[i];
                string name = i < names.Count && !string.IsNullOrEmpty(names[i]) ? names[i] : ("相机" + i);
                预算相机类别 kind = kinds[i];
                int 建议 = kind == 预算相机类别.线扫 ? 线扫建议兆字节 :
                           kind == 预算相机类别.尺寸 ? 尺寸建议兆字节 : 线扫建议兆字节;

                if (mb < 最小兆字节 || mb > 最大兆字节)
                {
                    problems.Add(string.Format(
                        "相机 {0} 帧缓冲上限 {1}MB 未配置或越界（范围 {2}~{3}，建议 {4}MB）。",
                        name, mb, 最小兆字节, 最大兆字节, 建议));
                    continue;
                }

                if (kind == 预算相机类别.尺寸) 尺寸预算.Add(mb);
                else if (kind == 预算相机类别.线扫) 线扫合计 += mb;
                else 其它合计 += mb;
            }

            long 尺寸组最小 = 0;
            if (尺寸预算.Count > 0)
            {
                尺寸组最小 = 尺寸预算[0];
                for (int i = 1; i < 尺寸预算.Count; i++)
                    if (尺寸预算[i] < 尺寸组最小) 尺寸组最小 = 尺寸预算[i];
            }

            long 有效合计 = 线扫合计 + 尺寸组最小 + 其它合计;
            if (有效合计 > 相机队列总兆字节)
            {
                problems.Add(string.Format(
                    "相机队列有效预算合计 {0}MB 超过上限 {1}MB（线扫各自 + 尺寸组最小值一次；总盘子 4GB 预留 1GB）。",
                    有效合计, 相机队列总兆字节));
            }

            return problems;
        }

        /// <summary>尺寸三路共享预算 = 已配置的尺寸相机最小值；没有尺寸相机返回 0。</summary>
        public static int SizeGroupMegabytes(IList<int> megabytes, IList<预算相机类别> kinds)
        {
            if (megabytes == null || kinds == null) return 0;

            int min = 0;
            for (int i = 0; i < megabytes.Count && i < kinds.Count; i++)
            {
                if (kinds[i] != 预算相机类别.尺寸) continue;
                int mb = megabytes[i];
                if (mb < 最小兆字节 || mb > 最大兆字节) continue;
                if (min == 0 || mb < min) min = mb;
            }
            return min;
        }

        /// <summary>待处理字节 + 候选帧字节是否仍在预算内。</summary>
        public static bool Fits(long queuedBytes, long candidateBytes, int budgetMegabytes)
        {
            if (budgetMegabytes <= 0 || queuedBytes < 0 || candidateBytes < 0) return false;
            long limit = (long)budgetMegabytes * 1024L * 1024L;
            return queuedBytes + candidateBytes <= limit;
        }
    }
}
