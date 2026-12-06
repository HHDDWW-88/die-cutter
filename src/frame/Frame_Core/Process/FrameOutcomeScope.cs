using System;
using System.Collections.Generic;
using System.Text;

namespace Frame_Core
{
    /// <summary>
    /// 流程线程的每帧结果作用域。由 ProcessServices 每帧 Begin/End，
    /// 流程在关键失败点 MarkWork/MarkFailure；无活动作用域时全部 no-op，
    /// 因此激光流程不设置 OutcomeSink 时没有副作用。
    /// </summary>
    public static class FrameOutcomeScope
    {
        [ThreadStatic] private static bool _active;
        [ThreadStatic] private static bool _worked;
        [ThreadStatic] private static FrameFailureKind _failure;
        [ThreadStatic] private static bool _isStep;
        [ThreadStatic] private static string _rootReason;
        [ThreadStatic] private static List<string> _details;

        public static bool IsActive
        {
            get { return _active; }
        }

        public static void Begin(bool isStep)
        {
            _active = true;
            _worked = false;
            _failure = FrameFailureKind.None;
            _isStep = isStep;
            _rootReason = null;
            if (_details == null) _details = new List<string>(4);
            _details.Clear();
        }

        /// <summary>取到图并进入本帧处理。无图空轮询不要调用。</summary>
        public static void MarkWork()
        {
            if (_active) _worked = true;
        }

        /// <summary>标记一个应熔断的失败。同帧多次调用只保留最高严重度根因，细节最多 3 条。</summary>
        public static void MarkFailure(FrameFailureKind kind, string reason)
        {
            if (!_active || kind == FrameFailureKind.None) return;

            if (kind > _failure)
            {
                _failure = kind;
                _rootReason = reason;
                _details.Clear();
                if (!string.IsNullOrEmpty(reason)) _details.Add(reason);
                return;
            }

            if (_details == null) _details = new List<string>(4);
            if (_details.Count < 3 && !string.IsNullOrEmpty(reason) && !_details.Contains(reason))
            {
                _details.Add(reason);
            }
        }

        public static FrameOutcome End()
        {
            FrameOutcome outcome = new FrameOutcome
            {
                Worked = _worked,
                Failure = _failure,
                Reason = BuildReason(),
                IsStep = _isStep,
            };

            _active = false;
            _worked = false;
            _failure = FrameFailureKind.None;
            _isStep = false;
            _rootReason = null;
            if (_details != null) _details.Clear();
            return outcome;
        }

        private static string BuildReason()
        {
            if (_details == null || _details.Count == 0) return _rootReason;

            if (_details.Count == 1) return _details[0];

            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _details.Count; i++)
            {
                if (i > 0) sb.Append("；");
                sb.Append(_details[i]);
            }
            return sb.ToString();
        }
    }
}
