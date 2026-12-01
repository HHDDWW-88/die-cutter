using Frame_Core;
using LogTool;
using System.Collections.Generic;

namespace Mef_VisionFrame
{
    /// <summary>
    /// 逐项连续 NG：每个检测项各自计数、各自阈值（工艺里的"连续数量"），
    /// 达到阈值就立刻把对应线别的"多次NG"信号置 1，2 秒后由信号层复位。
    ///
    /// 为什么不是工位级一个计数：连续 NG 的工艺含义是"同一个检测项连续 N 片不合格"。
    /// 工位级计数会把"这一片 A 项 NG、下一片 B 项 NG"也算成连续，PLC 拿到的是假报警。
    ///
    /// 为什么上线/下线各一套计数：PLC 上是两个独立点位，
    /// A 面满阈值不能把 B 面的信号带起来。
    /// </summary>
    public partial class Server_五金模切
    {
        /// <summary>
        /// 外观缺陷：键 = 相机下标 + 类名。
        /// A/B 两面是同一片的两个面，同名缺陷必须各算各的，否则会互相清零永远到不了阈值。
        /// </summary>
        private readonly Dictionary<int, Dictionary<string, int>> _defectConsecutiveCounts =
            new Dictionary<int, Dictionary<string, int>>();

        /// <summary>
        /// 尺寸项：键 = 项名。一个尺寸项只属于一路相机（跨相机项也只有一个名字），
        /// 每片只判一次，不存在两面问题。
        /// </summary>
        private readonly Dictionary<string, int> _sizeConsecutiveCounts = new Dictionary<string, int>();

        /// <summary>
        /// 外观待检连续计数：键 = 相机下标 + 类名。每片同一项最多 +1，
        /// 与 NG 逐缺陷实例计数不同，避免单片多处命中提前触发。
        /// </summary>
        private readonly Dictionary<int, Dictionary<string, int>> _defectReviewConsecutiveCounts =
            new Dictionary<int, Dictionary<string, int>>();

        /// <summary>尺寸待检连续计数：键 = 尺寸项名。每片同一项最多 +1。</summary>
        private readonly Dictionary<string, int> _sizeReviewConsecutiveCounts =
            new Dictionary<string, int>();

        private readonly object _consecutiveLock = new object();

        /// <summary>
        /// 缺陷帧开始：这一帧没被检出的类就是 OK，计数归零。
        /// 必须在取缺陷结果之前调用——一帧里没有缺陷时根本走不到逐项判定，
        /// 放在判定里清零会让"连续 NG 之后来一帧全 OK"的计数永远清不掉。
        /// </summary>
        private void ClearDefectFrameCounts(int camIndex)
        {
            lock (_consecutiveLock)
            {
                Dictionary<string, int> table = GetDefectCountTable(camIndex);
                foreach (string key in new List<string>(table.Keys)) table[key] = 0;
            }
        }

        /// <summary>记一次缺陷项的判定结果；返回 true 表示这一片该项满阈值，需要置多次NG信号。</summary>
        private bool RecordDefectConsecutiveNg(int camIndex, string name, bool isNG, int threshold)
        {
            lock (_consecutiveLock)
            {
                Dictionary<string, int> table = GetDefectCountTable(camIndex);

                if (threshold <= 0) { table.Remove(name); return false; }   // 连续数量填 0 = 该项不监视
                if (!isNG) { table[name] = 0; return false; }

                int count;
                table.TryGetValue(name, out count);
                count++;
                table[name] = count;

                if (count < threshold) return false;

                table[name] = 0;   // 满阈值报一次，然后重新计数
                return true;
            }
        }

        /// <summary>记一次尺寸项的判定结果；返回 true 表示这一片该项满阈值。</summary>
        private bool RecordSizeConsecutiveNg(string name, bool isNG, int threshold)
        {
            lock (_consecutiveLock)
            {
                if (threshold <= 0) { _sizeConsecutiveCounts.Remove(name); return false; }
                if (!isNG) { _sizeConsecutiveCounts[name] = 0; return false; }

                int count;
                _sizeConsecutiveCounts.TryGetValue(name, out count);
                count++;
                _sizeConsecutiveCounts[name] = count;

                if (count < threshold) return false;

                _sizeConsecutiveCounts[name] = 0;
                return true;
            }
        }

        private Dictionary<string, int> GetDefectCountTable(int camIndex)
        {
            Dictionary<string, int> table;
            if (!_defectConsecutiveCounts.TryGetValue(camIndex, out table))
            {
                table = new Dictionary<string, int>();
                _defectConsecutiveCounts[camIndex] = table;
            }
            return table;
        }

        /// <summary>
        /// 外观待检帧：命中次数直接累加；连续计数按“相机+类名”每片最多 +1。
        /// 只在整片待检且结算认领成功后调用；本帧未命中的类在这里归零。
        /// </summary>
        private void ApplyDefectReviewFrame(int camIndex, List<ReviewHit> hits)
        {
            if (hits == null) hits = new List<ReviewHit>();
            Data.DefectReviewCounters.AddHit(hits.Count);

            List<KeyValuePair<ReviewHit, int>> triggers = new List<KeyValuePair<ReviewHit, int>>();
            lock (_consecutiveLock)
            {
                Dictionary<string, int> table = GetDefectReviewCountTable(camIndex);
                Dictionary<string, ReviewHit> distinct = new Dictionary<string, ReviewHit>();
                foreach (ReviewHit hit in hits)
                {
                    if (hit == null || string.IsNullOrEmpty(hit.Name)) continue;
                    if (!distinct.ContainsKey(hit.Name)) distinct[hit.Name] = hit;
                }

                // 本帧没有命中的类全部归零：连续待检只跨连续片保持。
                foreach (string key in new List<string>(table.Keys))
                {
                    if (!distinct.ContainsKey(key)) table.Remove(key);
                }

                foreach (KeyValuePair<string, ReviewHit> pair in distinct)
                {
                    int threshold = pair.Value.Craft == null ? 0 : pair.Value.Craft.ContinuousCount;
                    if (threshold <= 0) { table.Remove(pair.Key); continue; }

                    int count;
                    table.TryGetValue(pair.Key, out count);
                    count++;
                    if (count < threshold)
                    {
                        table[pair.Key] = count;
                        continue;
                    }

                    table.Remove(pair.Key);
                    triggers.Add(new KeyValuePair<ReviewHit, int>(pair.Value, count));
                }
            }

            foreach (KeyValuePair<ReviewHit, int> trigger in triggers)
            {
                ReviewHit hit = trigger.Key;
                int threshold = hit.Craft == null ? 0 : hit.Craft.ContinuousCount;
                AppLog.Warn($"五金模切待检缺陷[{hit.Name}]连续达到阈值{threshold}，相机：{Service_Camera.GetCam_Name(camIndex)}");
                TriggerNgSignal(true, camIndex);
                Data.DefectReviewCounters.AddContinuousTrigger();
                WriteReviewContinuousAlarm("缺陷工位", hit.Name,
                    hit.Craft != null && hit.Craft.BJ_Continuous,
                    hit.Craft != null && hit.Craft.TJ_Continuous,
                    trigger.Value, threshold);
            }
        }

        /// <summary>本帧不是待检：清掉该相机的连续待检，下一片重新从 0 开始。</summary>
        private void ClearDefectReviewFrameCounts(int camIndex)
        {
            lock (_consecutiveLock)
            {
                _defectReviewConsecutiveCounts.Remove(camIndex);
            }
        }

        /// <summary>
        /// NG 片重置连续待检。相机下标无效时不知道属于哪条线，保守清空全部。
        /// </summary>
        private void ClearDefectReviewFrameCountsOnNg(int camIndex)
        {
            if (camIndex >= 0)
            {
                ClearDefectReviewFrameCounts(camIndex);
                return;
            }

            lock (_consecutiveLock)
            {
                _defectReviewConsecutiveCounts.Clear();
            }
        }

        private Dictionary<string, int> GetDefectReviewCountTable(int camIndex)
        {
            Dictionary<string, int> table;
            if (!_defectReviewConsecutiveCounts.TryGetValue(camIndex, out table))
            {
                table = new Dictionary<string, int>();
                _defectReviewConsecutiveCounts[camIndex] = table;
            }
            return table;
        }

        /// <summary>
        /// 尺寸待检按片记录：命中项 +1（每片每项一次），未命中项归零。
        /// 与外观不同，尺寸项在工位合成后才确定，所以由等待方在整片结论出来后调用一次。
        /// </summary>
        private void RecordSizeReviewFrame(List<SizeCraftStation_DieCuttingCut> allItems,
            List<SizeCraftStation_DieCuttingCut> reviewItems)
        {
            if (allItems == null) allItems = new List<SizeCraftStation_DieCuttingCut>();
            HashSet<string> pending = new HashSet<string>();
            if (reviewItems != null)
            {
                foreach (SizeCraftStation_DieCuttingCut item in reviewItems)
                {
                    if (item != null && !string.IsNullOrEmpty(item.Name)) pending.Add(item.Name);
                }
            }

            List<KeyValuePair<SizeCraftStation_DieCuttingCut, int>> triggers =
                new List<KeyValuePair<SizeCraftStation_DieCuttingCut, int>>();
            lock (_consecutiveLock)
            {
                HashSet<string> allNames = new HashSet<string>();
                foreach (SizeCraftStation_DieCuttingCut item in allItems)
                {
                    if (item != null && !string.IsNullOrEmpty(item.Name)) allNames.Add(item.Name);
                }
                foreach (string key in new List<string>(_sizeReviewConsecutiveCounts.Keys))
                {
                    if (!allNames.Contains(key)) _sizeReviewConsecutiveCounts.Remove(key);
                }

                HashSet<string> counted = new HashSet<string>();
                foreach (SizeCraftStation_DieCuttingCut item in allItems)
                {
                    if (item == null || string.IsNullOrEmpty(item.Name)) continue;
                    if (!counted.Add(item.Name)) continue;   // 同名项每片只算一次
                    int threshold = item.ReviewContinuousCount;
                    if (threshold <= 0) { _sizeReviewConsecutiveCounts.Remove(item.Name); continue; }

                    if (!pending.Contains(item.Name))
                    {
                        _sizeReviewConsecutiveCounts.Remove(item.Name);
                        continue;
                    }

                    int count;
                    _sizeReviewConsecutiveCounts.TryGetValue(item.Name, out count);
                    count++;
                    if (count < threshold)
                    {
                        _sizeReviewConsecutiveCounts[item.Name] = count;
                        continue;
                    }

                    _sizeReviewConsecutiveCounts.Remove(item.Name);
                    triggers.Add(new KeyValuePair<SizeCraftStation_DieCuttingCut, int>(item, count));
                }
            }

            foreach (KeyValuePair<SizeCraftStation_DieCuttingCut, int> trigger in triggers)
            {
                SizeCraftStation_DieCuttingCut item = trigger.Key;
                AppLog.Warn($"五金模切待检尺寸[{item.Name}]连续达到阈值{item.ReviewContinuousCount}");
                TriggerSizeNg();
                Data.SizeReviewCounters.AddContinuousTrigger();
                WriteReviewContinuousAlarm("尺寸工位", item.Name,
                    item.ReviewBJ_Continuous, item.ReviewTJ_Continuous,
                    trigger.Value, item.ReviewContinuousCount);
            }
        }

        /// <summary>本片不是待检：清掉尺寸连续待检，下一片重新从 0 开始。</summary>
        private void ClearSizeReviewFrameCounts()
        {
            lock (_consecutiveLock)
            {
                _sizeReviewConsecutiveCounts.Clear();
            }
        }

        /// <summary>连续待检触发：停机优先，其次报警；两个都没勾只发脉冲，不写 TJBJ。</summary>
        private static void WriteReviewContinuousAlarm(string source, string name,
            bool alarmEnabled, bool stopEnabled, int count, int threshold)
        {
            if (!alarmEnabled && !stopEnabled) return;
            string detail = $"{source}-{name}_连续待检：当前个数{count} > 设定个数{threshold}";
            TJBJInfo.AlarmWriteState(AlarmName.检测项报警停机,
                stopEnabled ? StopAlarmStateEnum.停机 : StopAlarmStateEnum.报警, detail);
        }

        /// <summary>换卷 / 复位 / 清数据时清空：连续计数跨卷没有意义。</summary>
        private void ClearConsecutiveCounts()
        {
            lock (_consecutiveLock)
            {
                _defectConsecutiveCounts.Clear();
                _sizeConsecutiveCounts.Clear();
                _defectReviewConsecutiveCounts.Clear();
                _sizeReviewConsecutiveCounts.Clear();
            }
        }
    }
}