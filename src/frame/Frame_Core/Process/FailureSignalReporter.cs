using System;
using System.Collections.Generic;
using System.Text;
using Frame_Core.业务类;

namespace Frame_Core
{
    /// <summary>
    /// 模块失败/流程异常的上报收敛。
    ///
    /// 同一个 key 每卷只入队一次停机报警、只弹一次告警；后续只累计次数。
    /// 失败帧仍然每帧产生，但报警页、告警窗不再被同一原因刷屏。
    /// 计数在结束膜卷/恢复时通过 Summary 输出，信息不丢。
    /// </summary>
    public sealed class FailureSignalReporter
    {
        private const int MaxKeys = 128;
        private const string OverflowKey = "__failure_overflow__";

        private readonly object _sync = new object();
        private readonly Dictionary<string, long> _counts = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> _reported = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _alertKeys = new HashSet<string>(StringComparer.Ordinal);
        private long _overflowCount;

        /// <summary>模块执行失败：每 key 每卷只入队停机报警一次，并弹一次告警。</summary>
        public void ReportModuleFailure(StopAlarmMessage alarm, string title, string message)
        {
            string key = alarm != null && !string.IsNullOrEmpty(alarm.name)
                ? alarm.name
                : (!string.IsNullOrEmpty(title) ? title : "模块失败");

            if (!Register(key))
            {
                key = OverflowKey;
                if (!Register(key)) return;
            }

            if (!MarkFirst(key)) return;

            if (alarm != null && key != OverflowKey)
            {
                try { MessageNotify.AddStopAlarm(alarm); }
                catch { /* 报警页失败不能打断流程 */ }
            }

            RaiseAlert(key, title, message);
        }

        /// <summary>流程内捕获的异常：每 key 每卷只弹一次告警，明细交给限流日志。</summary>
        public void ReportFlowException(string key, string title, string message)
        {
            if (string.IsNullOrEmpty(key)) key = "流程异常";
            if (!Register(key))
            {
                key = OverflowKey;
                if (!Register(key)) return;
            }

            if (!MarkFirst(key)) return;
            RaiseAlert(key, title, message);
        }

        public long TotalCount(string key)
        {
            if (key == null) return 0;
            lock (_sync)
            {
                long count;
                return _counts.TryGetValue(key, out count) ? count : 0;
            }
        }

        /// <summary>开始新卷/恢复时清空去重与计数，并撤掉本 reporter 的告警。</summary>
        public void ResetRun()
        {
            string[] alertKeys;
            lock (_sync)
            {
                alertKeys = new string[_alertKeys.Count];
                _alertKeys.CopyTo(alertKeys);
                _counts.Clear();
                _reported.Clear();
                _alertKeys.Clear();
                _overflowCount = 0;
            }

            foreach (string key in alertKeys)
            {
                try { AlertCenter.Dismiss(key); }
                catch { }
            }
        }

        public string Summary()
        {
            lock (_sync)
            {
                if (_counts.Count == 0) return "";

                StringBuilder sb = new StringBuilder();
                foreach (KeyValuePair<string, long> pair in _counts)
                {
                    sb.Append(pair.Key).Append(" = ").Append(pair.Value).Append(" 次；");
                }
                // 超容量后不再新增 key，只累计被拒绝的记录次数，避免长期运行内存增长
                if (_overflowCount > 0) sb.Append("超容量未单独计数的失败 ").Append(_overflowCount).Append(" 次");
                return sb.ToString();
            }
        }

        private bool Register(string key)
        {
            lock (_sync)
            {
                long count;
                if (_counts.TryGetValue(key, out count))
                {
                    _counts[key] = count + 1;
                    return true;
                }

                if (_counts.Count >= MaxKeys)
                {
                    _overflowCount++;
                    return false;
                }

                _counts[key] = 1;
                return true;
            }
        }

        private bool MarkFirst(string key)
        {
            lock (_sync) { return _reported.Add(key); }
        }

        private void RaiseAlert(string key, string title, string message)
        {
            lock (_sync) { _alertKeys.Add(key); }
            try
            {
                AlertCenter.RaiseOnce(key, string.IsNullOrEmpty(title) ? "模块失败" : title,
                    message ?? "", AlertPriority.Error);
            }
            catch
            {
                // 告警通道失败不能反向打断流程；计数仍保留
            }
        }
    }
}
