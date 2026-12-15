using Frame_Core;
using Frame_Core.业务参数类;
using Frame_Core.业务类;
using Frame_MetalRun;
using Frame_Simulation.Capture;
using Frame_Simulation.Config;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MetalRunHarness
{
    /// <summary>
    /// 五金运行控制器的脱离界面测试。
    /// 覆盖：状态迁移、暂停不硬停、结束确认、换卷、单步门禁、PLC 发布顺序、暂停帧门控、尺寸手动帧号、
    /// 帧结果作用域与失败熔断、开始前校验、仿真最新帧槽。不启动 Halcon/相机/主界面。
    /// </summary>
    internal static class Program
    {
        private static int _failed;

        private static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            Console.WriteLine("== Frame_MetalRun Harness ==");

            TestStateMachine();
            TestStartRoll();
            TestPauseResume();
            TestEndRoll();
            TestEndRollCancelAndConfirm();
            TestEndRollFailure();
            TestEndRollDegraded();
            TestStoppingButtonsAndAbort();
            TestDrainCleanup();
            TestInFlightCounter();
            TestSwitchRoll();
            TestSwitchRollRejects();
            TestSwitchRollConfirmAndFailures();
            TestSwitchRollDuringStep();
            TestPendingMergeQueue();
            TestStep();
            TestStepDiscardInFlight();
            TestPublisher();
            TestPublisherDrainMode();
            TestFrameGate();
            TestMemoryBudget();
            TestRateMonitor();
            TestHeartbeatState();
            TestSizeManualFrameId();
            TestSizeLateCameraKeepsGroup();
            TestSizeStaleGroupNotBackfilled();
            TestLineScanIndependentCounters();
            TestLiveFramesStationScoped();
            TestFrameTiming();
            TestFrameSettlement();
            TestSettlementPipeline();
            TestFrameWindow();
            TestSettlementWindowBounded();
            TestFrameTimingBounded();
            TestPublisherSingleAttempt();
            TestPublisherOutcomes();
            TestTryGetStartMs();
            TestFrameTimingBreakdown();
            TestOrchestratorGrid();
            TestAlertCenterPriority();
            TestAlertPolicyCore();
            TestAlertCenterPolicies();
            TestCalibrationMatrixValidator();
            TestKeyedRateLimiter();
            TestFrameOutcomeScope();
            TestFrameFailurePolicy();
            TestStartPreflight();
            TestLatestWinsSlot();
            TestFaultPause();
            TestRecipeSnapshot();

            Console.WriteLine(_failed == 0 ? "ALL PASS" : ("FAILED: " + _failed));
            return _failed == 0 ? 0 : 1;
        }

        /// <summary>配方快照：版本取最旧与帧级上下文锁定/释放。</summary>
        private static void TestRecipeSnapshot()
        {
            CraftBase c1 = new CraftBase();
            CraftBase c2 = new CraftBase();
            CraftBase c3 = new CraftBase();
            RecipeSnapshot s1 = new RecipeSnapshot(1, c1);
            RecipeSnapshot s2 = new RecipeSnapshot(2, c2);
            RecipeSnapshot s3 = new RecipeSnapshot(3, c3);

            Check(ReferenceEquals(RecipeSnapshot.PickOldest(null, s3, s1, s2), s1),
                "PickOldest 取版本最旧快照");
            Check(RecipeSnapshot.PickOldest(null, null) == null,
                "PickOldest 无快照返回 null");

            RecipeContext.BeginFrame(s2);
            Check(ReferenceEquals(RecipeContext.CurrentFrameSnapshot, s2)
                  && ReferenceEquals(RecipeContext.CurrentCraft, c2),
                "帧上下文内读取当帧快照");
            RecipeContext.EndFrame();
            Check(RecipeContext.CurrentFrameSnapshot == null,
                "结束帧后清空帧快照");
            Check(ReferenceEquals(RecipeContext.CurrentCraft, Project.Instance.craftBase),
                "帧外回退到已发布快照");
        }

        private static void Check(bool condition, string name)
        {
            if (condition)
            {
                Console.WriteLine("[PASS] " + name);
            }
            else
            {
                _failed++;
                Console.WriteLine("[FAIL] " + name);
            }
        }

        private static void TestFrameWindow()
        {
            FrameWindow<int, string> window = new FrameWindow<int, string>(3);
            List<int> evicted = new List<int>();
            window.OnEvicted = delegate(int key, string value) { lock (evicted) evicted.Add(key); };

            Check(window.TryAdd(1, "a") && window.TryAdd(2, "b") && window.TryAdd(3, "c"),
                "FrameWindow 容量内添加");
            Check(!window.TryAdd(2, "x"), "FrameWindow 重复键不覆盖");
            Check(window.TryAdd(4, "d"), "FrameWindow 超过容量添加成功");

            string windowValue;
            Check(!window.TryGetValue(1, out windowValue) && window.Count == 3,
                "FrameWindow 最旧条目被淘汰");
            Check(evicted.Count == 1 && evicted[0] == 1, "FrameWindow 淘汰回调只触发一次");
            Check(window.Remove(2) && !window.ContainsKey(2), "FrameWindow Remove 生效");
            Check(window.TryAdd(2, "b2") && window.Count == 3, "FrameWindow 移除后可重新添加");
            Check(window.TryAdd(5, "e") && !window.ContainsKey(3),
                "FrameWindow 重新添加的键按新顺序淘汰");

            window.Clear();
            Check(window.Count == 0, "FrameWindow Clear 清空");
        }

        private static void TestSettlementWindowBounded()
        {
            const 五金模切帧序号.FrameStation Up = 五金模切帧序号.FrameStation.上线扫;
            int capacity = FrameWindow<int, int>.DefaultCapacity;

            FrameSettlement.NewGeneration();
            for (int i = 1; i <= capacity + 1; i++) FrameSettlement.Begin(i, Up);

            Check(!FrameSettlement.TryClaim(1, Up, false, SettlementSource.Appearance, "窗口外"),
                "FrameSettlement 超出窗口的迟到结论被拒");
            Check(FrameSettlement.TryClaim(capacity + 1, Up, false, SettlementSource.Appearance, "窗口内"),
                "FrameSettlement 窗口内最新帧可结算");
            Check(FrameSettlement.OpenCount <= capacity, "FrameSettlement OpenCount 有界");
            Check(FrameSettlement.EvictedOpenCount >= 1, "FrameSettlement 淘汰 Open 有计数");
        }

        private static void TestFrameTimingBounded()
        {
            const 五金模切帧序号.FrameStation Up = 五金模切帧序号.FrameStation.上线扫;
            int capacity = FrameWindow<int, int>.DefaultCapacity;

            五金模切帧计时.Enabled = true;
            五金模切帧计时.NewGeneration(1);
            for (int i = 1; i <= capacity + 1; i++)
                五金模切帧计时.Begin(i, Up, 1);

            // 第 1 帧已被窗口淘汰：End 不应产生样本；最新帧应产生一条
            五金模切帧计时.End(1, Up, FrameSettlementState.Ok);
            五金模切帧计时.End(capacity + 1, Up, FrameSettlementState.Ok);

            FrameTimingSnapshot snapshot = 五金模切帧计时.GetSnapshot()[0];
            Check(snapshot.Count == 1 && snapshot.FrameIds[0] == capacity + 1,
                "FrameTiming 窗口淘汰后不产生旧帧样本");
            五金模切帧计时.Enabled = false;
        }

        private static void TestPublisherSingleAttempt()
        {
            PlcResultChannel channel = new PlcResultChannel("single", 4);
            int writes = 0;
            PlcResultPublisher publisher = new PlcResultPublisher(
                new[] { channel },
                (ch, item) =>
                {
                    writes++;
                    return PlcWriteOutcome.Failed;
                });

            channel.Enqueue(1, PlcResult.Ok);
            publisher.Start();
            Thread.Sleep(300);
            publisher.Dispose();

            Check(writes == 1, "写失败只尝试一次");
            Check(channel.Count == 0, "写失败丢弃当前结果");
            Check(!channel.IsPaused, "写失败不暂停通道");
        }

        private static void TestPublisherOutcomes()
        {
            PlcResultChannel channel = new PlcResultChannel("outcomes", 4);
            PlcWriteOutcome[] outcomes =
            {
                PlcWriteOutcome.Failed,
                PlcWriteOutcome.Expired,
                PlcWriteOutcome.Sent,
            };
            int index = 0;
            PlcResultPublisher publisher = new PlcResultPublisher(
                new[] { channel },
                (ch, item) =>
                {
                    PlcWriteOutcome outcome = outcomes[index < outcomes.Length ? index : outcomes.Length - 1];
                    index++;
                    return outcome;
                });

            channel.Enqueue(1, PlcResult.Ok);
            channel.Enqueue(2, PlcResult.Ng);
            channel.Enqueue(3, PlcResult.Review);
            publisher.Start();
            Thread.Sleep(300);
            publisher.Dispose();

            Check(index == 3, "每条结果各尝试一次");
            Check(channel.Count == 0, "失败/过期后继续消费后续结果");
        }

        private static void TestTryGetStartMs()
        {
            五金模切帧计时.Enabled = true;
            五金模切帧计时.NewGeneration(1);
            五金模切帧计时.Begin(21, 五金模切帧序号.FrameStation.上线扫, 1);

            long startMs;
            Check(五金模切帧计时.TryGetStartMs(21, 五金模切帧序号.FrameStation.上线扫, out startMs)
                && startMs > 0, "Register 后能取到起点");

            五金模切帧计时.End(21, 五金模切帧序号.FrameStation.上线扫, FrameSettlementState.Ok);
            Check(!五金模切帧计时.TryGetStartMs(21, 五金模切帧序号.FrameStation.上线扫, out startMs),
                "End 后起点已移除");

            五金模切帧计时.Enabled = false;
        }

        private static void TestFrameTimingBreakdown()
        {
            五金模切帧计时.Enabled = true;
            五金模切帧计时.NewGeneration(1);
            五金模切帧计时.Begin(31, 五金模切帧序号.FrameStation.上线扫, 1);
            五金模切帧计时.ProcessBegin(31, 五金模切帧序号.FrameStation.上线扫);
            五金模切帧计时.VisionBegin(31, 五金模切帧序号.FrameStation.上线扫);
            Thread.Sleep(5);
            五金模切帧计时.VisionEnd(31, 五金模切帧序号.FrameStation.上线扫);

            FrameTimingResult result = 五金模切帧计时.End(
                31, 五金模切帧序号.FrameStation.上线扫, FrameSettlementState.Ok);

            Check(result.Measured, "End 返回已测量分段");
            Check(result.VerdictMs >= result.StartMs, "结论时刻不早于起点");
            Check(result.QueueWaitMs >= 0 && result.VisionMs >= 0 && result.SettleMs >= 0, "分段耗时非负");
            Check(result.QueueWaitMs + result.VisionMs + result.SettleMs
                <= result.VerdictMs - result.StartMs, "分段之和不超端到端");

            五金模切帧计时.Enabled = false;
        }

        private static void TestOrchestratorGrid()
        {
            Check(SimTriggerOrchestrator.ComputeDue(0, 2000, 500, 0) == 500,
                "网格：epoch 后首拍");
            Check(SimTriggerOrchestrator.ComputeDue(0, 2000, 500, 600) == 2500,
                "网格：节拍内已过首拍取下一拍");
            Check(SimTriggerOrchestrator.ComputeDue(0, 2000, 10000, 10001) == 12000,
                "网格：offset 大于 interval 不跳拍");
            Check(SimTriggerOrchestrator.ComputeDue(0, 2000, 10000, 10000) == 10000,
                "网格：正好到期返回当前拍");
            Check(SimTriggerOrchestrator.ComputeDue(0, 2000, 0, 2000) == 2000,
                "网格：整数拍对齐");
        }

        private static void TestAlertCenterPriority()
        {
            AlertCenter.DismissAll();
            int raised = 0;
            Action<AlertRequest, bool> handler = delegate { raised++; };

            AlertCenter.Raised += handler;
            try
            {
                AlertCenter.Raise("k1", "标题1", "正文1", AlertPriority.Warning);
                AlertCenter.Raise("k1", "标题1", "正文1", AlertPriority.Error);

                List<AlertRequest> snapshot = AlertCenter.Snapshot();
                Check(snapshot.Count == 1 && snapshot[0].Priority == AlertPriority.Error,
                    "AlertCenter 同 key 只保留一条并升级优先级");
                Check(raised == 2, "AlertCenter 优先级升级会重新投递");

                AlertCenter.Raise("k2", "标题2", "正文2", AlertPriority.Critical);
                snapshot = AlertCenter.Snapshot();
                Check(snapshot.Count == 2 && snapshot[0].Key == "k2",
                    "AlertCenter 高优先级排在最前");

                AlertCenter.Dismiss("k1");
                Check(AlertCenter.Snapshot().Count == 1, "AlertCenter Dismiss 只移除指定 key");

                AlertCenter.DismissAll();
                Check(AlertCenter.Snapshot().Count == 0, "AlertCenter DismissAll 清空");
            }
            finally
            {
                AlertCenter.Raised -= handler;
                AlertCenter.DismissAll();
            }
        }

        private static void TestAlertPolicyCore()
        {
            long now = 1000;
            AlertPolicyCore core = new AlertPolicyCore(() => now, 8);

            // Once：同周期只提醒一次，确认不解除，Reset 后重新武装，优先级升级可重新提醒
            AlertDecision d = core.Decide("once", AlertRepeatPolicy.Once, 0, AlertPriority.Warning);
            Check(d.Notify && d.Occurrences == 1, "Policy Once 首次提醒");
            now += 100;
            d = core.Decide("once", AlertRepeatPolicy.Once, 0, AlertPriority.Warning);
            Check(!d.Notify && d.Occurrences == 2, "Policy Once 同周期抑制并累计次数");
            core.Acknowledge("once");
            d = core.Decide("once", AlertRepeatPolicy.Once, 0, AlertPriority.Warning);
            Check(!d.Notify, "Policy Once 用户确认后仍抑制");
            d = core.Decide("once", AlertRepeatPolicy.Once, 0, AlertPriority.Error);
            Check(d.Notify && d.IsUpdate, "Policy Once 优先级升级重新提醒");
            core.Reset("once");
            d = core.Decide("once", AlertRepeatPolicy.Once, 0, AlertPriority.Warning);
            Check(d.Notify && d.Occurrences == 1, "Policy Once Reset 后重新武装");

            // Throttled：窗口内抑制、窗口外提醒
            now = 1000;
            d = core.Decide("thr", AlertRepeatPolicy.Throttled, 1000, AlertPriority.Warning);
            Check(d.Notify, "Policy Throttled 首次提醒");
            now = 1500;
            d = core.Decide("thr", AlertRepeatPolicy.Throttled, 1000, AlertPriority.Warning);
            Check(!d.Notify && d.Occurrences == 2, "Policy Throttled 窗口内抑制并累计");
            now = 2000;
            d = core.Decide("thr", AlertRepeatPolicy.Throttled, 1000, AlertPriority.Warning);
            Check(d.Notify && !d.IsUpdate && d.Occurrences == 3, "Policy Throttled 窗口外向再次提醒");
            core.Acknowledge("thr");
            now = 2500;
            d = core.Decide("thr", AlertRepeatPolicy.Throttled, 1000, AlertPriority.Warning);
            Check(!d.Notify, "Policy Throttled 确认后窗口内仍抑制");
            now = 3000;
            d = core.Decide("thr", AlertRepeatPolicy.Throttled, 1000, AlertPriority.Warning);
            Check(d.Notify && d.Occurrences == 5, "Policy Throttled 确认后窗口外仍可提醒");

            // Repeatable：窗口未关去重，确认后下一次事件重新提醒
            now = 5000;
            d = core.Decide("rep", AlertRepeatPolicy.Repeatable, 0, AlertPriority.Warning);
            Check(d.Notify, "Policy Repeatable 首次提醒");
            d = core.Decide("rep", AlertRepeatPolicy.Repeatable, 0, AlertPriority.Warning);
            Check(!d.Notify && d.Occurrences == 2, "Policy Repeatable 未确认同 key 合并");
            core.Acknowledge("rep");
            d = core.Decide("rep", AlertRepeatPolicy.Repeatable, 0, AlertPriority.Warning);
            Check(d.Notify && !d.IsUpdate, "Policy Repeatable 确认后下一次事件重新提醒");

            core.ResetAll();
            Check(core.TotalCount("rep") == 0, "Policy ResetAll 清空计数");
        }

        private static void TestAlertCenterPolicies()
        {
            AlertCenter.DismissAll();
            long now = 10000;
            AlertCenter.PolicyCore = new AlertPolicyCore(() => now);
            int raised = 0;
            Action<AlertRequest, bool> handler = delegate { raised++; };
            AlertCenter.Raised += handler;
            try
            {
                AlertCenter.RaiseOnce("p_once", "标题", "正文", AlertPriority.Error);
                Check(raised == 1, "AlertCenter RaiseOnce 首次提醒");
                AlertCenter.Acknowledge("p_once");
                Check(AlertCenter.Snapshot().Count == 0, "AlertCenter 确认后 Snapshot 不再显示");
                AlertCenter.RaiseOnce("p_once", "标题", "正文", AlertPriority.Error);
                Check(raised == 1, "AlertCenter RaiseOnce 关窗后同一周期不重弹");
                AlertCenter.Dismiss("p_once");
                AlertCenter.RaiseOnce("p_once", "标题", "正文", AlertPriority.Error);
                Check(raised == 2, "AlertCenter RaiseOnce Dismiss 后重新提醒");

                AlertCenter.RaiseThrottled("p_thr", "标题", "正文", 1000, AlertPriority.Warning);
                Check(raised == 3, "AlertCenter RaiseThrottled 首次提醒");
                now += 500;
                AlertCenter.RaiseThrottled("p_thr", "标题", "正文", 1000, AlertPriority.Warning);
                Check(raised == 3, "AlertCenter RaiseThrottled 窗口内不重弹");
                AlertRequest thr = AlertCenter.Snapshot().Find(x => x.Key == "p_thr");
                Check(thr != null && thr.Occurrences == 2, "AlertCenter Throttled 窗口内累计次数");
                now += 1000;
                AlertCenter.RaiseThrottled("p_thr", "标题", "正文", 1000, AlertPriority.Warning);
                Check(raised == 4, "AlertCenter RaiseThrottled 窗口外再次提醒");

                AlertCenter.ResetRun();
                Check(AlertCenter.Snapshot().Count == 0, "AlertCenter ResetRun 清空告警");
            }
            finally
            {
                AlertCenter.Raised -= handler;
                AlertCenter.DismissAll();
                AlertCenter.PolicyCore = new AlertPolicyCore();
            }
        }

        private static bool WaitState(MetalRunController run, MetalRunState state, int timeoutMs)
        {
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < timeoutMs)
            {
                if (run.State == state) return true;
                Thread.Sleep(10);
            }
            return run.State == state;
        }

        private static void TestStateMachine()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);

            Check(run.State == MetalRunState.Idle, "初始 Idle");
            MetalRunButtons buttons = run.GetButtons();
            Check(buttons.CanStartRoll && !buttons.CanEndRoll && !buttons.CanTogglePause, "Idle 按钮矩阵");
            Check(!buttons.CanStepPrev && !buttons.CanStepNext, "Idle 上下片禁用");
            Check(buttons.CanEditRollName && !buttons.CanSwitchRoll, "Idle 卷号可编辑、换卷禁用");
        }

        private static void TestStartRoll()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);

            host.RecipeOk = false;
            string error;
            Check(!run.StartFilmRoll("R1", out error) && run.State == MetalRunState.Idle, "配方校验失败不改变状态");
            Check(!host.Calls.Contains("prepare") && !host.Calls.Contains("start"), "配方校验失败无副作用");

            host.RecipeOk = true;
            host.Calls.Clear();
            Check(run.StartFilmRoll("R1", out error), "开始膜卷成功");
            Check(run.State == MetalRunState.Running, "开始后 Running");
            Check(string.Join(">", host.Calls.ToArray()) == "validateRecipe>validateRoll>prepare>clear>start",
                "开始膜卷调用顺序");
            Check(host.Started, "宿主标记已启动");
        }

        private static void TestPauseResume()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            run.StartFilmRoll("R2", out error);

            Check(run.Pause(out error), "暂停成功");
            Check(run.State == MetalRunState.Paused, "暂停后 Paused");
            Check(host.Paused, "宿主已挂起");
            Check(!host.Calls.Contains("stop"), "暂停不调用硬停");

            Check(run.Resume(out error), "继续成功");
            Check(run.State == MetalRunState.Running, "继续后 Running");
            Check(!host.Paused, "宿主已恢复");
        }

        private static void TestEndRoll()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;

            run.StartFilmRoll("R3", out error);
            host.Calls.Clear();
            host.Pending = new MetalRunPending();
            Check(run.EndFilmRoll(false, out pending, out error) == EndRollResult.Stopping, "无在途产品直接进入 Stopping");
            Check(run.State == MetalRunState.Stopping, "结束请求后状态为 Stopping");
            Check(WaitState(run, MetalRunState.Idle, 5000), "排空后回到 Idle");
            Check(host.Calls.Contains("closeTrigger"), "结束先关闭帧触发");
            Check(host.Calls.Contains("beginDrain"), "结束后进入排空模式");
            Check(host.Calls.Contains("stop"), "排空后调用硬停清场");
            Check(host.Calls.IndexOf("closeTrigger") < host.Calls.IndexOf("beginDrain"), "关闭触发早于排空");
            Check(host.Calls.IndexOf("beginDrain") < host.Calls.IndexOf("stop"), "排空早于硬停");
        }

        private static void TestEndRollCancelAndConfirm()
        {
            FakeHost host = new FakeHost { IsSimulation = true };
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;

            run.StartFilmRoll("C1", out error);
            host.InFlight = 2;
            host.Pending = new MetalRunPending { InFlightProductCount = 2 };
            host.Calls.Clear();

            Check(run.EndFilmRoll(false, out pending, out error) == EndRollResult.NeedsConfirm, "有在途产品需要确认");
            Check(run.State == MetalRunState.Paused, "确认前保持 Paused");
            Check(!host.Calls.Contains("stop"), "未确认不硬停");
            Check(pending.InFlightProductCount == 2, "在途产品计数");
            Check(run.GetButtons().EndRollText == "取消结束", "待确认时结束按钮变取消");

            Check(run.CancelEndRoll(out error), "取消结束成功");
            Check(run.State == MetalRunState.Running, "结束前 Running，取消后回 Running");
            Check(host.Calls.Contains("openTrigger:running"), "取消结束重新打开触发");
            Check(host.Calls.Contains("resume"), "取消结束恢复流程");

            FakeHost manualHost = new FakeHost { IsSimulation = true };
            MetalRunController manualRun = new MetalRunController(manualHost);
            manualRun.StartFilmRoll("C2", out error);
            manualRun.Pause(out error);
            manualHost.InFlight = 1;
            manualHost.Pending = new MetalRunPending { InFlightProductCount = 1 };
            Check(manualRun.EndFilmRoll(false, out pending, out error) == EndRollResult.NeedsConfirm, "手动暂停结束需要确认");
            Check(manualRun.CancelEndRoll(out error), "手动暂停取消结束");
            Check(manualRun.State == MetalRunState.Paused, "手动暂停取消后保持 Paused");
            Check(manualHost.Calls.Contains("openTrigger:paused"), "手动暂停取消后触发保持暂停语义");

            Check(manualRun.Resume(out error), "手动暂停后继续");
            manualHost.InFlight = 1;
            manualHost.Pending = new MetalRunPending { InFlightProductCount = 1 };
            Check(manualRun.EndFilmRoll(false, out pending, out error) == EndRollResult.NeedsConfirm, "确认前仍提示");
            Check(manualRun.EndFilmRoll(true, out pending, out error) == EndRollResult.Stopping, "确认后进入 Stopping");
            Check(manualHost.Calls.Contains("clearInFlight"), "仿真确认后丢弃在途令牌");
            Check(WaitState(manualRun, MetalRunState.Idle, 5000), "确认后排空完成");
        }

        private static void TestEndRollFailure()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;

            run.StartFilmRoll("R6", out error);
            host.Pending = new MetalRunPending();
            host.StopFailures = 1;

            Check(run.EndFilmRoll(true, out pending, out error) == EndRollResult.Stopping, "结束请求已接受");
            Check(WaitState(run, MetalRunState.Idle, 8000), "清场失败重试后成功");
            Check(host.StopCalls >= 2, "StopAndClear 有重试");

            FakeHost fatal = new FakeHost();
            MetalRunController fatalRun = new MetalRunController(fatal);
            fatalRun.StartFilmRoll("R7", out error);
            fatal.Pending = new MetalRunPending();
            fatal.StopFailures = 10;
            fatalRun.EndFilmRoll(true, out pending, out error);
            Check(WaitState(fatalRun, MetalRunState.Faulted, 8000), "反复清场失败进入 Faulted");
            MetalRunButtons buttons = fatalRun.GetButtons();
            Check(buttons.Faulted && !buttons.CanStartRoll && !buttons.CanEndRoll &&
                  !buttons.CanTogglePause && !buttons.CanEditRollName && !buttons.CanSwitchRoll,
                "Faulted 全部生产入口禁用");
        }

        private static void TestEndRollDegraded()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;
            EndRollResult finished = EndRollResult.Stopping;
            run.EndRollFinished += (r, e) => finished = r;

            run.StartFilmRoll("R8", out error);
            host.Pending = new MetalRunPending();
            host.StopOk = false;
            host.StopDegraded = true;

            Check(run.EndFilmRoll(true, out pending, out error) == EndRollResult.Stopping, "结束请求已接受");
            Check(WaitState(run, MetalRunState.Idle, 8000), "复位失败降级 Idle");
            Thread.Sleep(50);
            Check(finished == EndRollResult.Failed, "降级通过完成事件报告失败");
            Check(!string.IsNullOrEmpty(run.LastStopError), "降级给出原因");
        }

        private static void TestStoppingButtonsAndAbort()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;

            run.StartFilmRoll("S1", out error);
            host.Pending = new MetalRunPending { AcceptedFrameCount = 1, FrameQueueCount = 1 };
            host.PendingAcceptedSteps = 1000;

            Check(run.EndFilmRoll(true, out pending, out error) == EndRollResult.Stopping, "进入 Stopping");
            MetalRunButtons buttons = run.GetButtons();
            Check(buttons.CanEndRoll && buttons.EndRollText == "全部中断", "停止中按钮变全部中断");
            Check(!buttons.CanTogglePause && !buttons.CanEditRollName && !buttons.CanSwitchRoll, "停止中禁用其它入口");

            Check(run.AbortStopping(out error), "全部中断请求成功");
            Check(WaitState(run, MetalRunState.Idle, 8000), "全部中断后回到 Idle");
            Check(host.StopCalls >= 1, "全部中断仍然硬停清场");
        }

        private static void TestDrainCleanup()
        {
            FakeHost sizeHost = new FakeHost { SettleClearsSize = true };
            MetalRunController sizeRun = new MetalRunController(sizeHost);
            string error;
            MetalRunPending pending;

            sizeRun.StartFilmRoll("D1", out error);
            sizeHost.Pending = new MetalRunPending { SizeGroupCount = 1 };
            sizeRun.EndFilmRoll(true, out pending, out error);
            Check(WaitState(sizeRun, MetalRunState.Idle, 8000), "孤儿尺寸组不阻塞结束");
            Check(sizeHost.Calls.Contains("settleOrphanSize"), "孤儿尺寸组按 NG 结案");

            FakeHost mergeHost = new FakeHost { ClearMergeClears = true };
            MetalRunController mergeRun = new MetalRunController(mergeHost);
            mergeRun.StartFilmRoll("D2", out error);
            mergeHost.Pending = new MetalRunPending { MergeQueueCount = 1 };
            mergeRun.EndFilmRoll(true, out pending, out error);
            Check(WaitState(mergeRun, MetalRunState.Idle, 8000), "无法配对的合片不阻塞结束");
            Check(mergeHost.Calls.Contains("clearMerge"), "合片队列在宽限期后清空");
        }

        private static void TestInFlightCounter()
        {
            五金模切帧序号.Reset();
            Check(五金模切帧序号.InFlightProducts == 0, "在途计数初始为 0");

            五金模切帧序号.ProductEnteredLineScan();
            五金模切帧序号.ProductEnteredLineScan();
            Check(五金模切帧序号.InFlightProducts == 2, "上线取号增加在途");

            五金模切帧序号.ProductReachedSize(1);
            五金模切帧序号.ProductReachedSize(1);
            Check(五金模切帧序号.InFlightProducts == 1, "尺寸同一帧号只扣一次");

            五金模切帧序号.ProductReachedSize(2);
            Check(五金模切帧序号.InFlightProducts == 0, "尺寸扣减到 0");

            五金模切帧序号.ProductReachedSize(3);
            Check(五金模切帧序号.InFlightProducts == 0, "在途计数不会为负");

            五金模切帧序号.Reset();
            Check(五金模切帧序号.InFlightProducts == 0, "Reset 清空在途计数");
        }

        private static void TestSwitchRoll()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;

            run.StartFilmRoll("S1", out error);
            Check(run.Pause(out error), "换卷前暂停");

            host.Calls.Clear();
            host.Pending = new MetalRunPending();
            Check(run.SwitchFilmRoll("S2", false, out pending, out error) == SwitchRollResult.Completed,
                "暂停态换卷成功");
            Check(run.State == MetalRunState.Paused, "换卷后仍 Paused");
            Check(string.Join(">", host.Calls.ToArray()) == "validateRoll>wait>inspect>switch:S2",
                "换卷调用顺序");
            Check(!host.Calls.Contains("start"), "换卷不重启流程");
            Check(!host.Calls.Contains("stop"), "换卷不硬停");

            MetalRunButtons buttons = run.GetButtons();
            Check(buttons.CanSwitchRoll && buttons.CanEditRollName, "暂停态换卷与卷号可编辑");
        }

        private static void TestSwitchRollRejects()
        {
            string error;
            MetalRunPending pending;

            FakeHost idleHost = new FakeHost();
            MetalRunController idleRun = new MetalRunController(idleHost);
            Check(idleRun.SwitchFilmRoll("X1", false, out pending, out error) == SwitchRollResult.Failed
                  && idleRun.State == MetalRunState.Idle, "Idle 下换卷拒绝");
            Check(!string.IsNullOrEmpty(error) && error.Contains("开始膜卷"), "Idle 换卷提示先开始");
            Check(!idleHost.Calls.Contains("switch:X1"), "Idle 拒绝无宿主副作用");

            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            run.StartFilmRoll("X2", out error);
            host.Calls.Clear();
            Check(run.SwitchFilmRoll("X3", false, out pending, out error) == SwitchRollResult.Failed
                  && run.State == MetalRunState.Running, "Running 下换卷拒绝");
            Check(!string.IsNullOrEmpty(error) && error.Contains("暂停"), "Running 换卷提示先暂停");
            Check(!host.Calls.Contains("switch:X3"), "Running 拒绝无宿主副作用");

            MetalRunButtons runningButtons = run.GetButtons();
            Check(!runningButtons.CanEditRollName && !runningButtons.CanSwitchRoll, "Running 卷号锁定、换卷禁用");
        }

        private static void TestSwitchRollConfirmAndFailures()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);
            string error;
            MetalRunPending pending;

            run.StartFilmRoll("C1", out error);
            run.Pause(out error);
            host.Pending = new MetalRunPending { FrameQueueCount = 2, MergeQueueCount = 1 };
            host.Calls.Clear();

            Check(run.SwitchFilmRoll("C2", false, out pending, out error) == SwitchRollResult.NeedsConfirm,
                "有未处理项需要确认");
            Check(run.State == MetalRunState.Paused, "确认前保持 Paused");
            Check(pending.Total == 3, "未处理项含合片在途");
            Check(!host.Calls.Contains("switch:C2"), "未确认不执行换卷");

            Check(run.SwitchFilmRoll("C2", true, out pending, out error) == SwitchRollResult.Completed,
                "确认后换卷成功");
            Check(run.State == MetalRunState.Paused, "确认换卷后仍 Paused");

            host.Pending = new MetalRunPending();
            host.SwitchResult = SwitchRollResult.Failed;
            Check(run.SwitchFilmRoll("C3", true, out pending, out error) == SwitchRollResult.Failed,
                "宿主失败原样返回");
            Check(run.State == MetalRunState.Paused, "宿主失败保持 Paused");

            host.SwitchResult = SwitchRollResult.DegradedToIdle;
            Check(run.SwitchFilmRoll("C4", true, out pending, out error) == SwitchRollResult.DegradedToIdle,
                "宿主降级返回 DegradedToIdle");
            Check(run.State == MetalRunState.Idle, "降级后进入 Idle");

            FakeHost failHost = new FakeHost();
            MetalRunController failRun = new MetalRunController(failHost);
            failRun.StartFilmRoll("C5", out error);
            failRun.Pause(out error);
            failHost.Pending = new MetalRunPending();
            failHost.SwitchResult = SwitchRollResult.DegradeFailed;
            failHost.SwitchReason = "降级结束也失败。请重启软件后再生产。";
            Check(failRun.SwitchFilmRoll("C6", true, out pending, out error) == SwitchRollResult.DegradeFailed,
                "降级失败原样返回");
            Check(failRun.State == MetalRunState.Faulted, "降级失败进入 Faulted");
            Check(error != null && error.Contains("重启"), "降级失败提示重启软件");
        }

        private static void TestSwitchRollDuringStep()
        {
            FakeHost host = new FakeHost { IsSimulation = true, StepBlocks = true };
            MetalRunController run = new MetalRunController(host);
            string error;
            run.StartFilmRoll("D1", out error);
            run.Pause(out error);

            Task<bool> stepTask = Task.Run(() =>
            {
                string stepError;
                return run.Step(true, false, out stepError);
            });
            Check(host.StepStarted.Wait(1000), "单步已进入宿主");

            MetalRunPending pending;
            string switchError;
            Check(run.SwitchFilmRoll("D2", false, out pending, out switchError) == SwitchRollResult.Failed,
                "单步执行中拒绝换卷");
            Check(!string.IsNullOrEmpty(switchError) && switchError.Contains("单步"), "单步中换卷提示单步");

            host.StepRelease.Set();
            Check(stepTask.Wait(3000), "单步完成");
        }

        private static void TestPendingMergeQueue()
        {
            MetalRunPending pending = new MetalRunPending { MergeQueueCount = 3 };
            Check(pending.Total == 3, "合片在途计入未处理总数");
            Check(pending.ToDisplayText().Contains("合片在途"), "确认文案包含合片在途");
        }

        private static void TestStep()
        {
            FakeHost host = new FakeHost { IsSimulation = true };
            MetalRunController run = new MetalRunController(host);
            string error;

            run.StartFilmRoll("R5", out error);
            run.Pause(out error);

            host.Calls.Clear();
            Check(run.Step(true, false, out error), "仿真暂停单步成功");
            Check(host.Calls.Contains("step"), "调用宿主单步");
            Check(run.State == MetalRunState.Paused, "单步后仍 Paused");

            host.IsSimulation = false;
            Check(!run.Step(true, false, out error), "自动模式拒绝单步");
        }

        private static void TestStepDiscardInFlight()
        {
            FakeHost host = new FakeHost { IsSimulation = true, SimInFlight = 5 };
            MetalRunController run = new MetalRunController(host);
            string error;

            run.StartFilmRoll("S9", out error);
            run.Pause(out error);

            Check(run.GetSimInFlightCount() == 5, "读取仿真在途数");
            host.Calls.Clear();
            Check(run.Step(true, true, out error), "确认丢弃后单步成功");
            Check(host.LastStepDiscard, "丢弃标志已传给宿主");

            host.Calls.Clear();
            Check(run.Step(true, false, out error), "普通单步成功");
            Check(!host.LastStepDiscard, "普通单步不丢弃在途");
        }

        private static void TestPublisher()
        {
            PlcResultChannel channel = new PlcResultChannel("harness", 4);
            List<int> writes = new List<int>();
            PlcResultPublisher publisher = new PlcResultPublisher(
                new[] { channel },
                (ch, item) =>
                {
                    lock (writes) { writes.Add((int)item.Value); }
                    return PlcWriteOutcome.Sent;
                });

            channel.Enqueue(7, PlcResult.Review);
            channel.Enqueue(7, PlcResult.Ok);
            publisher.Start();
            Thread.Sleep(300);
            publisher.Dispose();

            Check(channel.Count == 0, "PLC 发布器排空队列");
            Check(writes.Count == 2 && writes[0] == 3 && writes[1] == 1, "Review→Result 顺序");
        }

        private static void TestPublisherDrainMode()
        {
            PlcResultChannel channel = new PlcResultChannel("drain", 4);
            PlcResultPublisher publisher = new PlcResultPublisher(
                new[] { channel },
                (ch, item) => PlcWriteOutcome.Failed);

            channel.Enqueue(7, PlcResult.Review);
            channel.Enqueue(7, PlcResult.Ok);
            publisher.EnterDrainMode();      // 排空模式：失败即丢弃，不保留队首
            publisher.Start();
            Thread.Sleep(300);
            publisher.Dispose();

            Check(channel.Count == 0, "排空模式丢弃剩余结果");
            Check(!channel.IsPaused, "排空模式不暂停通道");

            PlcResultChannel normal = new PlcResultChannel("normal", 4);
            PlcResultPublisher normalPublisher = new PlcResultPublisher(
                new[] { normal }, (ch, item) => PlcWriteOutcome.Failed);
            normal.Enqueue(8, PlcResult.Ok);
            normalPublisher.Start();
            Thread.Sleep(300);
            normalPublisher.Dispose();

            Check(!normal.IsPaused && normal.Count == 0, "正常模式失败即丢弃、不暂停、不保留队首");
        }

        private static void TestFrameGate()
        {
            五金模切帧门控.ResetForRun();
            五金模切帧门控.Accepting = false;
            Check(五金模切帧门控.DropCount == 0, "清场期间不产生丢帧计数");

            五金模切帧门控.Accepting = true;
            五金模切帧门控.ResetForRun();
            五金模切帧门控.NoteDropped("测试相机", "单元测试");
            Check(五金模切帧门控.DropCount == 1, "预算拒绝累计丢帧数");
            五金模切帧门控.ResetDropCount();
            Check(五金模切帧门控.DropCount == 0, "ResetDropCount 清零");
        }

        private static void TestMemoryBudget()
        {
            List<int> mb = new List<int> { 512, 512, 256, 256, 256 };
            List<预算相机类别> kinds = new List<预算相机类别>
            {
                预算相机类别.线扫, 预算相机类别.线扫,
                预算相机类别.尺寸, 预算相机类别.尺寸, 预算相机类别.尺寸,
            };
            List<string> names = new List<string> { "上线扫", "下线扫", "左上", "左下", "右下" };
            Check(五金模切内存预算.Validate(mb, kinds, names).Count == 0, "预算合法时通过");
            Check(五金模切内存预算.SizeGroupMegabytes(mb, kinds) == 256, "尺寸组预算取最小值");

            mb[0] = 0;
            Check(五金模切内存预算.Validate(mb, kinds, names).Count > 0, "预算缺失被拒绝");
            mb[0] = 63;
            Check(五金模切内存预算.Validate(mb, kinds, names).Count > 0, "低于下限被拒绝");
            mb[0] = 1025;
            Check(五金模切内存预算.Validate(mb, kinds, names).Count > 0, "高于上限被拒绝");

            List<int> over = new List<int> { 1024, 1024, 1024, 1024 };
            List<预算相机类别> overKinds = new List<预算相机类别>
            {
                预算相机类别.线扫, 预算相机类别.线扫, 预算相机类别.尺寸, 预算相机类别.其它,
            };
            Check(五金模切内存预算.Validate(over, overKinds, names).Count > 0, "有效合计超过 3GB 被拒绝");

            Check(五金模切内存预算.Fits(0, 1024 * 1024 - 1, 1), "预算内 1MB 边界通过");
            Check(五金模切内存预算.Fits(0, 1024 * 1024 + 1, 1) == false, "超过 1MB 边界拒绝");
            Check(五金模切内存预算.Fits(0, 1, 0) == false, "预算 0 拒绝");
        }

        private static void TestRateMonitor()
        {
            Frame_Core.业务参数类.五金模切帧速率.Reset();
            long start = Frame_Core.业务参数类.MonotonicClock.NowMs();

            for (int i = 0; i < 60; i++)
            {
                long t = start + i * 500;
                Frame_Core.业务参数类.五金模切帧速率.NoteTrigger(五金模切帧序号.FrameStation.上线扫, t);
                Frame_Core.业务参数类.五金模切帧速率.NoteCompleted(五金模切帧序号.FrameStation.上线扫, t);
            }
            var warm = Frame_Core.业务参数类.五金模切帧速率.Evaluate(start + 10000);
            var stable = Frame_Core.业务参数类.五金模切帧速率.Evaluate(start + 31000);
            Check(warm.Count == 0 && stable.Count == 0, "预热期与速率比≈1 不报警");

            Frame_Core.业务参数类.五金模切帧速率.Reset();
            long high = Frame_Core.业务参数类.MonotonicClock.NowMs();
            for (int i = 0; i < 80; i++)
            {
                long t = high + i * 500;  // 40 秒
                for (int k = 0; k < 10; k++)
                    Frame_Core.业务参数类.五金模切帧速率.NoteTrigger(五金模切帧序号.FrameStation.上线扫, t);
                Frame_Core.业务参数类.五金模切帧速率.NoteCompleted(五金模切帧序号.FrameStation.上线扫, t);
            }
            var first = Frame_Core.业务参数类.五金模切帧速率.Evaluate(high + 31000);
            var second = Frame_Core.业务参数类.五金模切帧速率.Evaluate(high + 36000);
            Check(first.Count == 0 && second.Exists(a => a.弹窗), "触发持续快于视觉时连续两次后报警");

            Frame_Core.业务参数类.五金模切帧速率.Reset();
            long size = Frame_Core.业务参数类.MonotonicClock.NowMs();
            // 30 秒内 30 片，每片三路触发一次、结算一次：触发数 /3 后与完成率相等。
            for (int i = 0; i < 90; i++)
            {
                long t = size + i * 333;
                Frame_Core.业务参数类.五金模切帧速率.NoteTrigger(五金模切帧序号.FrameStation.尺寸, t);
            }
            for (int i = 0; i < 30; i++)
                Frame_Core.业务参数类.五金模切帧速率.NoteCompleted(五金模切帧序号.FrameStation.尺寸, size + i * 1000);
            Check(Frame_Core.业务参数类.五金模切帧速率.Evaluate(size + 31000)
                .Exists(a => a.工位 == 五金模切帧序号.FrameStation.尺寸 && a.弹窗) == false,
                "尺寸三路触发按 /3 折算后不误报");
        }

        private static void TestHeartbeatState()
        {
            Frame_Core.业务参数类.PLC心跳状态.Reset();
            Check(!Frame_Core.业务参数类.PLC心跳状态.IsTimedOut, "心跳初始未断链");
            Check(Frame_Core.业务参数类.PLC心跳状态.LastSuccessMs == 0, "心跳初始没有成功时间");
            Frame_Core.业务参数类.PLC心跳状态.Report(false);
            Frame_Core.业务参数类.PLC心跳状态.Report(false);
            Frame_Core.业务参数类.PLC心跳状态.Report(false);
            Check(Frame_Core.业务参数类.PLC心跳状态.IsTimedOut, "连续 3 次心跳失败判为断链");
            Frame_Core.业务参数类.PLC心跳状态.Report(true);
            long firstBeat = Frame_Core.业务参数类.PLC心跳状态.LastSuccessMs;
            Check(firstBeat > 0, "心跳成功记录时间戳");
            Check(!Frame_Core.业务参数类.PLC心跳状态.IsTimedOut, "心跳恢复后解除断链");
            Thread.Sleep(5);
            Frame_Core.业务参数类.PLC心跳状态.Report(true);
            Check(Frame_Core.业务参数类.PLC心跳状态.LastSuccessMs > firstBeat, "心跳成功时间随每次写入更新");

            // 共用心跳驱动：按周期翻转、到期才触发、写入失败计数与上报
            Frame_Core.业务参数类.PLC心跳状态.Reset();
            var beats = new List<bool>();
            int dueCount = 0;
            var driver = new Frame_Core.业务参数类.PLC心跳驱动(
                () => 500,
                v => { beats.Add(v); return true; },
                () => dueCount++);
            Check(driver.Tick(1000), "心跳驱动首次调用即到期");
            Check(driver.Tick(1200) == false, "心跳驱动未到周期不触发");
            Check(driver.Tick(1500), "心跳驱动到周期触发");
            Check(beats.Count == 2 && beats[0] && !beats[1], "心跳驱动每次翻转 0/1");
            Check(dueCount == 2, "心跳驱动到期回调次数一致");
            Check(!Frame_Core.业务参数类.PLC心跳状态.IsTimedOut, "心跳驱动成功后未断链");

            Frame_Core.业务参数类.PLC心跳状态.Reset();
            var failDriver = new Frame_Core.业务参数类.PLC心跳驱动(() => 1000, v => false);
            failDriver.Tick(10);
            failDriver.Tick(1010);
            failDriver.Tick(2010);
            Check(Frame_Core.业务参数类.PLC心跳状态.IsTimedOut, "连续 3 次驱动写失败判为断链");
        }

        private static void TestSizeManualFrameId()
        {
            SizeFrameSequencer sequencer = new SizeFrameSequencer();
            sequencer.PushManualFrameId(42);

            Check(sequencer.Acquire("左上") == 42, "手动帧号第一路");
            Check(sequencer.Acquire("左下") == 42, "同组第二路同号");
            Check(sequencer.Acquire("右下") == 42, "同组第三路同号");
            Check(sequencer.Acquire("左上") == 43, "下一组回到自增");
        }

        /// <summary>迟到的一路回填旧组：不能把下一片的帧挤成本组第 3 路，否则三路帧号永久错开。</summary>
        private static void TestSizeLateCameraKeepsGroup()
        {
            SizeFrameSequencer sequencer = new SizeFrameSequencer();

            Check(sequencer.Acquire("左上") == 1, "迟到组：左上先到开组");
            Check(sequencer.Acquire("右下") == 1, "迟到组：右下并入本组");
            Check(sequencer.Acquire("左上") == 2, "迟到组：左上下一片另开新组");
            Check(sequencer.Acquire("左下") == 1, "迟到组：左下迟到回填旧组");
            Check(sequencer.Acquire("右下") == 2, "迟到组：右下并入下一片");
            Check(sequencer.Acquire("左下") == 2, "迟到组：左下随下一片封组");
            Check(sequencer.Acquire("左上") == 3, "迟到组：封组后新号自增");
        }

        /// <summary>静默保护：旧组成员静默过久，本帧不能再回填，否则两片会被拼成一组且帧号相同。</summary>
        private static void TestSizeStaleGroupNotBackfilled()
        {
            SizeFrameSequencer sequencer = new SizeFrameSequencer();
            sequencer.MaxJoinIdleMilliseconds = 10;

            Check(sequencer.Acquire("左上") == 1, "静默组：左上先到开组");
            Thread.Sleep(40);
            Check(sequencer.Acquire("左下") == 2, "静默组：超时后不回填旧组，另开新组");
            Check(sequencer.LastWindowMissing == 2, "静默组：旧组按缺 2 路封组");
            Check(sequencer.Acquire("右下") == 2, "静默组：右下并入新组");
            Check(sequencer.Acquire("左上") == 2, "静默组：左上补齐新组");
            Check(sequencer.LastWindowMissing == 0, "静默组：新组到齐");
            Check(sequencer.Acquire("左上") == 3, "静默组：封组后新号自增");
        }

        /// <summary>上下线是两个独立工位：各自自增，互不读取、互不校验。</summary>
        private static void TestLineScanIndependentCounters()
        {
            LineScanFrameSequencer sequencer = new LineScanFrameSequencer();

            for (int i = 1; i <= 5; i++)
                Check(sequencer.NextUp() == i, "上线独立自增 " + i);

            Check(sequencer.NextDown() == 1, "下线从 1 开始，不受上线 5 影响");
            Check(sequencer.NextDown() == 2, "下线继续自增");
            Check(sequencer.NextUp() == 6, "上线继续自增，不受下线影响");

            sequencer.Reset();
            Check(sequencer.UpFrameId == 0 && sequencer.DownFrameId == 0, "Reset 后上下线都归零");
            Check(sequencer.NextDown() == 1, "Reset 后下线重新从 1 开始");
        }

        /// <summary>存活帧按 (工位, 帧号) 区分：上线帧 5 不能让下线帧 5 通过。</summary>
        private static void TestLiveFramesStationScoped()
        {
            五金模切帧序号.Reset();
            五金模切帧序号.Register(5, 五金模切帧序号.FrameStation.上线扫);

            Check(五金模切帧序号.IsLive(5, 五金模切帧序号.FrameStation.上线扫),
                "上线帧 5 存活");
            Check(!五金模切帧序号.IsLive(5, 五金模切帧序号.FrameStation.下线扫),
                "上线帧 5 不代表下线帧 5 存活");
        }

        /// <summary>视觉耗时：三工位独立、尺寸三路只记一次、暂停不采样、换代清空。</summary>
        private static void TestFrameTiming()
        {
            const 五金模切帧序号.FrameStation Up = 五金模切帧序号.FrameStation.上线扫;
            const 五金模切帧序号.FrameStation Down = 五金模切帧序号.FrameStation.下线扫;
            const 五金模切帧序号.FrameStation Size = 五金模切帧序号.FrameStation.尺寸;

            五金模切帧计时.Enabled = false;
            五金模切帧计时.NewGeneration(0);
            五金模切帧计时.Begin(1, Up, 0);
            五金模切帧计时.End(1, Up, FrameSettlementState.Ng);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 0, "未启用时不采样");

            五金模切帧计时.Enabled = true;
            五金模切帧计时.NewGeneration(0);

            五金模切帧计时.Begin(1, Up, 0);
            Thread.Sleep(15);
            五金模切帧计时.ProcessBegin(1, Up);
            Thread.Sleep(10);
            五金模切帧计时.End(1, Up, FrameSettlementState.Ok);
            FrameTimingSnapshot up = 五金模切帧计时.GetSnapshot()[0];
            Check(up.Count == 1 && up.FrameIds[0] == 1 && up.LastMs >= 20, "上线完成一帧并记录端到端耗时");
            Check(up.ProcessElapsedMs.Length == 1 && up.ProcessLastMs >= 5 && up.ProcessLastMs < up.LastMs,
                "处理耗时从视觉取图开始，不包含入队排队");
            Check(up.Verdicts[0] == FrameSettlementState.Ok, "样本携带 OK 判定");
            Check(up.ThroughputPerSecond > 0, "窗口吞吐覆盖首帧");

            五金模切帧计时.End(1, Up, FrameSettlementState.Ok);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 1, "重复 End 不产生第二条样本");

            // 上下线同号是常态：两个工位各记各的
            五金模切帧计时.Begin(1, Down, 0);
            Thread.Sleep(5);
            五金模切帧计时.End(1, Down, FrameSettlementState.Ng);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 1, "下线同号不影响上线");
            Check(五金模切帧计时.GetSnapshot()[1].Count == 1, "下线同号独立记录");
            Check(五金模切帧计时.GetSnapshot()[1].Verdicts[0] == FrameSettlementState.Ng, "样本携带 NG 判定");

            // 尺寸三路重复 Register/ Begin，只产生一个起点
            五金模切帧计时.Begin(7, Size, 0);
            五金模切帧计时.Begin(7, Size, 0);
            五金模切帧计时.Begin(7, Size, 0);
            五金模切帧计时.ProcessBegin(7, Size);
            五金模切帧计时.ProcessBegin(7, Size);
            五金模切帧计时.ProcessBegin(7, Size);
            Thread.Sleep(5);
            五金模切帧计时.End(7, Size, FrameSettlementState.Review);
            Check(五金模切帧计时.GetSnapshot()[2].Count == 1, "尺寸三路同号只记一次");
            Check(五金模切帧计时.GetSnapshot()[2].Verdicts[0] == FrameSettlementState.Review, "样本携带待检判定");
            Check(五金模切帧计时.GetSnapshot()[2].ProcessElapsedMs.Length == 1, "尺寸三路处理起点只记第一路");

            // 暂停期间不采样
            五金模切帧计时.Suspend();
            五金模切帧计时.Begin(2, Up, 0);
            五金模切帧计时.End(2, Up, FrameSettlementState.Ok);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 1, "暂停期间不产生样本");
            五金模切帧计时.Resume();

            // 换代清空
            五金模切帧计时.NewGeneration(1);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 0 &&
                  五金模切帧计时.GetSnapshot()[1].Count == 0 &&
                  五金模切帧计时.GetSnapshot()[2].Count == 0, "换代清空三工位样本");

            // 新代际的帧可以重新开始；旧代际迟到帧不能清掉新数据
            五金模切帧计时.Begin(1, Up, 0);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 0, "旧代际 Begin 被忽略");
            五金模切帧计时.Begin(1, Up, 1);
            Thread.Sleep(5);
            五金模切帧计时.End(1, Up, FrameSettlementState.Ok);
            Check(五金模切帧计时.GetSnapshot()[0].Count == 1, "新代际重新采样");

            五金模切帧计时.Enabled = false;
        }

        /// <summary>结算守卫：一帧只允许一次终态，尺寸三路同号共享一次结算。</summary>
        private static void TestFrameSettlement()
        {
            const 五金模切帧序号.FrameStation LineScan = 五金模切帧序号.FrameStation.上线扫;
            const 五金模切帧序号.FrameStation DownLine = 五金模切帧序号.FrameStation.下线扫;
            const 五金模切帧序号.FrameStation Size = 五金模切帧序号.FrameStation.尺寸;

            FrameSettlement.NewGeneration();

            Check(!FrameSettlement.TryClaim(1, LineScan, false, SettlementSource.Appearance, "未登记"),
                "未登记的帧不能结算");

            Check(FrameSettlement.Begin(1, LineScan), "登记帧号 1");
            Check(FrameSettlement.Begin(1, LineScan), "同代际重复登记幂等");

            Check(FrameSettlement.TryClaim(1, LineScan, false, SettlementSource.Appearance, "OK"),
                "第一次认领成功");
            Check(!FrameSettlement.TryClaim(1, LineScan, true, SettlementSource.ServerJudge, "重复"),
                "第二次认领被拒");
            Check(FrameSettlement.Query(1, LineScan) == FrameSettlementState.Ok, "终态保持 OK");

            Check(!FrameSettlement.Begin(0, LineScan), "帧号 0 不能登记");
            Check(!FrameSettlement.TryClaim(0, LineScan, true, SettlementSource.ServerJudge, "0"),
                "帧号 0 不能结算");

            // 上下线独立后同号是常态：同一帧号在两个工位是两个独立结算项
            FrameSettlement.Begin(3, LineScan);
            FrameSettlement.Begin(3, DownLine);
            Check(FrameSettlement.TryClaim(3, DownLine, true, SettlementSource.Appearance, "下线 NG"),
                "下线同号独立认领成功");
            Check(FrameSettlement.Query(3, LineScan) == FrameSettlementState.Open,
                "下线结算不影响上线同号帧");
            Check(FrameSettlement.TryClaim(3, LineScan, false, SettlementSource.Appearance, "上线 OK"),
                "上线同号独立认领成功");

            // 尺寸三路共用帧号：登记三次仍只有一次结算机会
            FrameSettlement.Begin(7, Size);
            FrameSettlement.Begin(7, Size);
            FrameSettlement.Begin(7, Size);
            Check(FrameSettlement.TryClaim(7, Size, true, SettlementSource.Route, "单路异常"),
                "尺寸三路第一次认领成功");
            Check(!FrameSettlement.TryClaim(7, Size, false, SettlementSource.Group, "组成功"),
                "尺寸三路同一帧不会出现第二条结论");

            // 入队失败回滚后允许重新认领
            FrameSettlement.Begin(9, LineScan);
            FrameSettlement.TryClaim(9, LineScan, true, SettlementSource.ServerJudge, "先认领");
            Check(FrameSettlement.Reopen(9, LineScan), "队列满时回滚认领");
            Check(FrameSettlement.TryClaim(9, LineScan, false, SettlementSource.Appearance, "重新认领"),
                "回滚后可以再次结算");

            // 待检也是终态：写入后不可再被 OK/NG 覆盖
            FrameSettlement.Begin(5, LineScan);
            Check(FrameSettlement.TryClaim(5, LineScan, FrameSettlementState.Review,
                    SettlementSource.Appearance, "待检"),
                "待检认领成功");
            Check(!FrameSettlement.TryClaim(5, LineScan, true, SettlementSource.ServerJudge, "覆盖"),
                "待检终态不可被 NG 覆盖");
            Check(FrameSettlement.Query(5, LineScan) == FrameSettlementState.Review,
                "终态保持待检");

            Check(FrameSettlementRules.FromFlags(false, true) == FrameSettlementState.Review,
                "待检标志合成");
            Check(FrameSettlementRules.Combine(FrameSettlementState.Review, FrameSettlementState.Ng)
                    == FrameSettlementState.Ng,
                "NG 优先于待检");

            // 换卷/停机换代后旧帧作废
            FrameSettlement.Begin(11, LineScan);
            FrameSettlement.NewGeneration();
            Check(!FrameSettlement.TryClaim(11, LineScan, true, SettlementSource.ServerJudge, "旧代际"),
                "旧代际的迟到结算被拒");

            FrameSettlement.Begin(12, LineScan);
            FrameSettlement.Begin(13, LineScan);
            Check(FrameSettlement.OpenCount == 2, "OpenCount 只统计未结算帧");
        }

        /// <summary>
        /// 结算链路端到端：帧分配投 Pending → 认领结论 → 放弃/迟到结论被拒 → 发布器按序写出。
        /// 用真实的 FrameSettlement + 五金模切帧序号 + PlcResultChannel + PlcResultPublisher，
        /// 只把 Server 的 SettleAndEnqueue 换成测试内的同构实现（Server 依赖界面与 Halcon，无法引用）。
        /// </summary>
        private static void TestSettlementPipeline()
        {
            const 五金模切帧序号.FrameStation LineScan = 五金模切帧序号.FrameStation.上线扫;
            const 五金模切帧序号.FrameStation Size = 五金模切帧序号.FrameStation.尺寸;

            PlcResultChannel channel = new PlcResultChannel("pipeline", 16);

            // 帧分配阶段不再写结果点位：这里只记一次分配，不向队列投递任何值。
            int assignedCount = 0;
            Action<int, 五金模切帧序号.FrameStation> onAssigned =
                (id, st) => { Interlocked.Increment(ref assignedCount); };
            Action<int, 五金模切帧序号.FrameStation, string> onAbandoned =
                (id, st, reason) => { SettleForTest(channel, id, st, true); };

            五金模切帧序号.Reset();
            五金模切帧序号.FrameAssigned += onAssigned;
            五金模切帧序号.FrameAbandoned += onAbandoned;
            try
            {
                // 场景 A：正常结论先到，迟到异常不能再补
                五金模切帧序号.Register(1, LineScan);
                Check(SettleForTest(channel, 1, LineScan, false), "场景A 正常结论认领成功");
                五金模切帧序号.Abandon(1, LineScan, "迟到异常");
                Check(assignedCount == 1, "场景A 帧分配只记账不投递");
                Check(Sequence(channel).SequenceEqual(new[] { 1 }), "场景A 只发结论，迟到异常不补第二条");

                // 场景 B：放弃先到，正常结论后到被拒
                channel.Clear();
                五金模切帧序号.Register(2, LineScan);
                五金模切帧序号.Abandon(2, LineScan, "流程异常");
                Check(!SettleForTest(channel, 2, LineScan, false), "场景B 迟到 OK 被拒");
                Check(Sequence(channel).SequenceEqual(new[] { 2 }), "场景B 放弃补一条 NG");

                // 场景 C：尺寸三路同号，只一条结论
                channel.Clear();
                五金模切帧序号.Register(7, Size);
                五金模切帧序号.Register(7, Size);
                五金模切帧序号.Register(7, Size);
                Check(SettleForTest(channel, 7, Size, false), "场景C 尺寸工位结论认领成功");
                Check(!SettleForTest(channel, 7, Size, true), "场景C 尺寸三路不会补第二条");
                Check(Sequence(channel).SequenceEqual(new[] { 1 }), "场景C 三路同号只发一条结论");

                // 场景 D：发布器按入队顺序写出
                List<int> writes = new List<int>();
                PlcResultPublisher publisher = new PlcResultPublisher(
                    new[] { channel },
                    (ch, item) =>
                    {
                        lock (writes) { writes.Add((int)item.Value); }
                        return PlcWriteOutcome.Sent;
                    });
                publisher.Start();
                Thread.Sleep(300);
                publisher.Dispose();
                Check(writes.SequenceEqual(new[] { 1 }), "场景D 发布顺序只含结论");

                // 场景 F：待检结论发布为 3，且不依赖帧分配阶段
                channel.Clear();
                五金模切帧序号.Register(3, LineScan);
                Check(SettleForTest(channel, 3, LineScan, FrameSettlementState.Review), "场景F 待检认领成功");
                Check(Sequence(channel).SequenceEqual(new[] { 3 }), "场景F 待检写入 3，且只写一次");

                // 场景 G：尺寸通道同样支持待检 3（接口表 Size 点位定义）
                channel.Clear();
                五金模切帧序号.Register(11, Size);
                Check(SettleForTest(channel, 11, Size, FrameSettlementState.Review), "场景G 尺寸待检认领成功");
                Check(Sequence(channel).SequenceEqual(new[] { 3 }), "场景G 尺寸通道写入 3");

                // 场景 E：队列满时回滚认领，排空后可以重新结算
                PlcResultChannel small = new PlcResultChannel("small", 1);
                FrameSettlement.NewGeneration();
                五金模切帧序号.Register(9, LineScan);
                small.Enqueue(9, PlcResult.Review);   // 占满
                Check(!SettleForTest(small, 9, LineScan, true), "场景E 队列满时结算失败");
                Check(FrameSettlement.Query(9, LineScan) == FrameSettlementState.Open, "场景E 认领已回滚");
                small.Clear();
                Check(SettleForTest(small, 9, LineScan, true), "场景E 排空后可以重新结算");
            }
            finally
            {
                五金模切帧序号.FrameAssigned -= onAssigned;
                五金模切帧序号.FrameAbandoned -= onAbandoned;
                五金模切帧序号.Reset();
            }
        }

        /// <summary>Server.SettleAndEnqueue 的同构实现：认领 → 入队 → 失败回滚。</summary>
        private static bool SettleForTest(PlcResultChannel channel, int frameId,
            五金模切帧序号.FrameStation station, bool isNg)
        {
            return SettleForTest(channel, frameId, station,
                isNg ? FrameSettlementState.Ng : FrameSettlementState.Ok);
        }

        /// <summary>三态同构实现：值为 3 只代表待检结论。</summary>
        private static bool SettleForTest(PlcResultChannel channel, int frameId,
            五金模切帧序号.FrameStation station, FrameSettlementState verdict)
        {
            if (!FrameSettlement.TryClaim(frameId, station, verdict, SettlementSource.ServerJudge, "harness"))
                return false;

            PlcResult value =
                verdict == FrameSettlementState.Ng ? PlcResult.Ng :
                verdict == FrameSettlementState.Review ? PlcResult.Review :
                PlcResult.Ok;

            if (!channel.Enqueue(frameId, value))
            {
                FrameSettlement.Reopen(frameId, station);
                return false;
            }
            return true;
        }

        private static int[] Sequence(PlcResultChannel channel)
        {
            PlcResultItem[] items = channel.Snapshot();
            int[] values = new int[items.Length];
            for (int i = 0; i < items.Length; i++) values[i] = (int)items[i].Value;
            return values;
        }

        /// <summary>假宿主：只记录调用，不碰真实流程/队列/PLC。</summary>
        private static void TestCalibrationMatrixValidator()
        {
            List<double> six = Enumerable.Range(0, 6).Select(i => (double)i).ToList();
            string reason;
            Check(CalibrationMatrixValidator.Check(six, six, out reason) == MatrixIntegrity.Valid,
                "矩阵校验：6 个有限值有效");

            Check(CalibrationMatrixValidator.Check(new List<double>(), six, out reason) == MatrixIntegrity.Missing,
                "矩阵校验：空 List Missing");
            Check(CalibrationMatrixValidator.Check(null, six, out reason) == MatrixIntegrity.Missing,
                "矩阵校验：null Missing");

            List<double> nan = new List<double>(six);
            nan[2] = double.NaN;
            Check(CalibrationMatrixValidator.Check(six, nan, out reason) == MatrixIntegrity.Invalid,
                "矩阵校验：NaN Invalid");
        }

        private static void TestKeyedRateLimiter()
        {
            long now = 0;
            KeyedRateLimiter limiter = new KeyedRateLimiter(() => now, 8);
            long count;

            Check(limiter.ShouldLog("a", 1000, out count) && count == 1, "限流：首次放行");
            Check(!limiter.ShouldLog("a", 1000, out count) && count == 2, "限流：间隔内抑制但计数增长");
            now = 999;
            Check(!limiter.ShouldLog("a", 1000, out count), "限流：未到间隔仍抑制");
            now = 1000;
            Check(limiter.ShouldLog("a", 1000, out count) && count == 4, "限流：跨间隔放行");
            Check(limiter.ShouldLog("b", 1000, out count), "限流：不同 key 独立");
            limiter.Reset("a");
            Check(limiter.ShouldLog("a", 1000, out count) && count == 1, "限流：Reset 后重新放行");
        }

        private static void TestFrameOutcomeScope()
        {
            FrameOutcomeScope.Begin(false);
            FrameOutcome work = FrameOutcomeScope.End();
            Check(work.IsNoWork, "帧结果：未 MarkWork 为 NoWork");

            FrameOutcomeScope.Begin(false);
            FrameOutcomeScope.MarkWork();
            FrameOutcome success = FrameOutcomeScope.End();
            Check(success.Worked && !success.IsFailure, "帧结果：取图且无失败为 Success");

            FrameOutcomeScope.Begin(false);
            FrameOutcomeScope.MarkWork();
            FrameOutcomeScope.MarkFailure(FrameFailureKind.RequiredModule, "模块A");
            FrameOutcomeScope.MarkFailure(FrameFailureKind.ConfigInvalid, "矩阵无效");
            FrameOutcome failure = FrameOutcomeScope.End();
            Check(failure.Failure == FrameFailureKind.ConfigInvalid, "帧结果：高严重度覆盖根因");
            Check(failure.Reason != null && failure.Reason.Contains("矩阵无效"), "帧结果：根因可取");

            // End 后作用域失效，MarkFailure 不能污染下一帧
            FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, "泄漏");
            FrameOutcomeScope.Begin(false);
            FrameOutcomeScope.MarkWork();
            FrameOutcome next = FrameOutcomeScope.End();
            Check(!next.IsFailure, "帧结果：End 后不泄漏");
        }

        private static void TestFrameFailurePolicy()
        {
            FrameFailurePolicyOptions options = new FrameFailurePolicyOptions
            {
                ConfigInvalidThreshold = 3,
                RequiredModuleThreshold = 3,
                FlowExceptionThreshold = 3,
                AnyKindSafetyThreshold = 6,
            };
            FrameFailurePolicy policy = new FrameFailurePolicy(options);
            List<FrameFaultSignal> signals = new List<FrameFaultSignal>();
            policy.FaultDetected += signal => { lock (signals) signals.Add(signal); };

            FakeOutcomeSource size = new FakeOutcomeSource { ProcessId = 7, ProcessName = "尺寸" };
            FakeOutcomeSource ea = new FakeOutcomeSource { ProcessId = 8, ProcessName = "EA" };
            policy.RegisterSource(size);
            policy.RegisterSource(ea);

            FrameOutcome noWork = new FrameOutcome();
            FrameOutcome success = new FrameOutcome { Worked = true };
            FrameOutcome config = FailureOutcome(FrameFailureKind.ConfigInvalid, "矩阵无效");
            FrameOutcome module = FailureOutcome(FrameFailureKind.RequiredModule, "模块失败");

            // 空轮询不能清连续计数
            policy.OnFrameOutcome(size, config);
            policy.OnFrameOutcome(size, config);
            policy.OnFrameOutcome(size, noWork);
            Check(signals.Count == 0, "失败策略：空轮询不清零");
            policy.OnFrameOutcome(size, config);
            Check(signals.Count == 1 && signals[0].Kind == FrameFailureKind.ConfigInvalid,
                "失败策略：三次配置无效触发");

            // latch 后继续失败不重复发信号
            policy.OnFrameOutcome(size, config);
            policy.OnFrameOutcome(size, config);
            Check(signals.Count == 1, "失败策略：每流程每轮只触发一次");

            // Reset 重新武装
            policy.Reset();
            policy.OnFrameOutcome(size, config);
            policy.OnFrameOutcome(size, config);
            policy.OnFrameOutcome(size, config);
            Check(signals.Count == 2, "失败策略：Reset 后重新触发");

            // Success 只清该流程的连续计数
            policy.Reset();
            signals.Clear();
            policy.OnFrameOutcome(ea, module);
            policy.OnFrameOutcome(ea, module);
            policy.OnFrameOutcome(ea, success);
            policy.OnFrameOutcome(ea, module);
            policy.OnFrameOutcome(ea, module);
            Check(signals.Count == 0, "失败策略：Success 清零后重新累计");
            policy.OnFrameOutcome(ea, module);
            Check(signals.Count == 1 && signals[0].ProcessId == 8,
                "失败策略：清零后再连续三次触发对应流程");

            // 类别交替时单类阈值不触发，由安全阈值兜底
            policy.Reset();
            signals.Clear();
            policy.OnFrameOutcome(ea, config);
            policy.OnFrameOutcome(ea, module);
            policy.OnFrameOutcome(ea, config);
            policy.OnFrameOutcome(ea, module);
            policy.OnFrameOutcome(ea, config);
            Check(signals.Count == 0, "失败策略：类别交替时单类阈值不触发");
            policy.OnFrameOutcome(ea, module);
            Check(signals.Count == 1, "失败策略：交替六次由安全阈值触发");

            // 单步只计数不触发整线暂停
            policy.Reset();
            signals.Clear();
            FakeOutcomeSource step = new FakeOutcomeSource { ProcessId = 9, ProcessName = "单步" };
            policy.RegisterSource(step);
            for (int i = 0; i < 10; i++)
            {
                FrameOutcome stepOutcome = module;
                stepOutcome.IsStep = true;
                policy.OnFrameOutcome(step, stepOutcome);
            }
            Check(signals.Count == 0, "失败策略：单步失败不触发整线暂停");

            // 不同流程的计数互不影响
            policy.Reset();
            signals.Clear();
            policy.OnFrameOutcome(size, module);
            policy.OnFrameOutcome(size, module);
            policy.OnFrameOutcome(ea, config);
            policy.OnFrameOutcome(ea, config);
            Check(signals.Count == 0, "失败策略：不同流程计数互不影响");
        }

        private static FrameOutcome FailureOutcome(FrameFailureKind kind, string reason)
        {
            return new FrameOutcome { Worked = true, Failure = kind, Reason = reason };
        }

        private sealed class FakeOutcomeSource : IFrameOutcomeSource
        {
            public int ProcessId { get; set; }
            public string ProcessName { get; set; }
        }

        private static void TestStartPreflight()
        {
            StartPreflightInput matrixInput = new StartPreflightInput
            {
                Matrices = new List<CalibrationMatrixCheckItem>
                {
                    new CalibrationMatrixCheckItem
                    {
                        ProcessId = 1, ProcessName = "左上", ModuleName = "棋盘格标定",
                        Enabled = true, Integrity = MatrixCheckIntegrity.Missing, Reason = "矩阵为空",
                    },
                },
                Cameras = null,
                ForStart = true,
            };
            Check(StartPreflightChecker.Check(matrixInput).HasBlocking, "开始校验：启用且空矩阵阻断");

            matrixInput.Matrices[0].Enabled = false;
            Check(!StartPreflightChecker.Check(matrixInput).HasBlocking, "开始校验：禁用矩阵不阻断");

            StartPreflightInput imageInput = new StartPreflightInput
            {
                Matrices = new List<CalibrationMatrixCheckItem>(),
                Cameras = new List<SimCameraCheckItem>
                {
                    new SimCameraCheckItem
                    {
                        Name = "上线扫",
                        ImageDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "不存在的仿真目录"),
                        ImageCount = 1,
                    },
                },
                ForStart = true,
            };
            Check(StartPreflightChecker.Check(imageInput).HasBlocking, "开始校验：图片目录不存在阻断");

            imageInput.ForStart = false;
            Check(!StartPreflightChecker.Check(imageInput).HasBlocking, "启动体检：目录问题只警告");
        }

        private sealed class TestDisposable : IDisposable
        {
            public int Value;
            public bool Disposed;
            public void Dispose() { Disposed = true; }
        }

        private static void TestLatestWinsSlot()
        {
            Action scheduled = null;
            List<TestDisposable> painted = new List<TestDisposable>();
            LatestWinsSlot<TestDisposable> slot = new LatestWinsSlot<TestDisposable>(
                action => { scheduled = action; return true; },
                item => { painted.Add(item); return true; },
                item => item.Dispose());

            TestDisposable a = new TestDisposable { Value = 1 };
            TestDisposable b = new TestDisposable { Value = 2 };
            TestDisposable c = new TestDisposable { Value = 3 };
            slot.Post(a);
            slot.Post(b);
            slot.Post(c);

            Check(a.Disposed && b.Disposed && !c.Disposed, "最新帧：只保留最新，旧帧释放");
            Check(slot.RetainedCount == 1, "最新帧：待绘制只驻留 1 张");

            Action pump = scheduled;
            scheduled = null;
            Check(pump != null, "最新帧：已调度一次重绘");
            pump();
            Check(painted.Count == 1 && ReferenceEquals(painted[0], c), "最新帧：绘制最新帧");
            Check(!c.Disposed && slot.RetainedCount == 1, "最新帧：绘制后保留 lastPainted");

            TestDisposable d = new TestDisposable { Value = 4 };
            slot.Post(d);
            Check(!c.Disposed, "最新帧：新帧未绘制前旧帧不释放");
            Action pump2 = scheduled;
            scheduled = null;
            pump2();
            Check(c.Disposed && !d.Disposed, "最新帧：新帧绘制成功后才释放旧帧");

            slot.Clear();
            Check(d.Disposed && slot.RetainedCount == 0, "最新帧：Clear 释放全部");

            // RequestClear：显示线程每 tick 调用也不能堆积闭包
            TestDisposable e = new TestDisposable { Value = 5 };
            slot.Post(e);
            Action paintE = scheduled;
            scheduled = null;
            paintE();
            Check(!e.Disposed && slot.RetainedCount == 1, "最新帧：RequestClear 前保留已绘制帧");

            slot.RequestClear();
            Action clearPump = scheduled;
            scheduled = null;
            Check(clearPump != null, "最新帧：RequestClear 调度一次清理");
            clearPump();
            Check(e.Disposed && slot.RetainedCount == 0, "最新帧：RequestClear 释放全部");

            slot.RequestClear();
            Check(scheduled == null, "最新帧：无驻留时 RequestClear 不调度");
        }

        private static void TestFaultPause()
        {
            FakeHost host = new FakeHost();
            MetalRunController run = new MetalRunController(host);

            string error;
            Check(run.StartFilmRoll("ROLL-FAULT", out error), "故障暂停：开始膜卷");
            Check(run.State == MetalRunState.Running, "故障暂停：初始 Running");

            bool accepted = run.RequestFaultPause(new FaultPauseRequest
            {
                Kind = "ConfigInvalid",
                ProcessId = 1,
                ProcessName = "左上",
                Reason = "棋盘格标定矩阵缺失",
            });
            Check(accepted, "故障暂停：请求被接受");

            long deadline = Environment.TickCount + 2000;
            while (host.PauseForFaultCalls == 0 && Environment.TickCount < deadline)
                Thread.Sleep(10);

            Check(host.PauseForFaultCalls == 1, "故障暂停：宿主收到一次暂停");
            Check(run.State == MetalRunState.Paused && run.IsFaultPaused, "故障暂停：状态为 Paused+Fault");
            Check(!run.GetButtons().CanStepPrev, "故障暂停：禁止单步");
            Check(!run.GetButtons().CanSwitchRoll, "故障暂停：禁止换卷");

            Check(run.Resume(out error), "故障暂停：可人工继续");
            Check(run.State == MetalRunState.Running && !run.IsFaultPaused, "故障暂停：继续后回到 Running");
            Check(host.ResetFailureCalls >= 1, "故障暂停：继续时重置失败计数");
        }

        private sealed class FakeHost : IMetalRunHost
        {
            public bool IsSimulation { get; set; }
            public bool RecipeOk = true;
            public bool RollOk = true;
            public bool PrepareOk = true;
            public bool ClearOk = true;
            public bool StartOk = true;
            public bool PauseOk = true;
            public bool PauseForFaultOk = true;
            public int PauseForFaultCalls = 0;
            public int ResetFailureCalls = 0;
            public bool ResumeOk = true;
            public bool WaitIdleOk = true;
            public bool StepOk = true;
            public bool StopOk = true;
            public bool StopDegraded = false;
            public bool QuiesceOk = true;
            public bool SettleClearsSize;
            public bool ClearMergeClears;
            public int SimInFlight = 0;
            public int InFlight = 0;
            public int StopFailures = 0;
            public int StopCalls = 0;
            public int PendingAcceptedSteps = 0;
            public bool LastStepDiscard;

            public SwitchRollResult SwitchResult = SwitchRollResult.Completed;
            public string SwitchReason;
            public bool StepBlocks;
            public readonly ManualResetEventSlim StepStarted = new ManualResetEventSlim(false);
            public readonly ManualResetEventSlim StepRelease = new ManualResetEventSlim(false);

            public bool Started;
            public bool Paused;
            public MetalRunPending Pending;
            public readonly List<string> Calls = new List<string>();

            public bool ValidateRecipe(out string reason) { Calls.Add("validateRecipe"); reason = null; return RecipeOk; }
            public bool ValidateFilmRoll(string name, out string reason) { Calls.Add("validateRoll"); reason = null; return RollOk; }
            public bool PrepareFilmRoll(string name, out string reason) { Calls.Add("prepare"); reason = null; return PrepareOk; }
            public bool ClearBeforeStart(out string reason) { Calls.Add("clear"); reason = null; return ClearOk; }
            public bool StartProduction(out string reason) { Calls.Add("start"); Started = true; reason = null; return StartOk; }
            public bool PauseProduction(out string reason) { Calls.Add("pause"); Paused = true; reason = null; return PauseOk; }
            public bool PauseProductionForFault(string faultReason, out string reason)
            {
                Calls.Add("pauseFault");
                PauseForFaultCalls++;
                Paused = true;
                reason = null;
                return PauseForFaultOk;
            }
            public void ResetFailureState() { Calls.Add("resetFailure"); ResetFailureCalls++; }
            public bool ResumeProduction(out string reason) { Calls.Add("resume"); Paused = false; reason = null; return ResumeOk; }
            public bool CloseFrameTrigger(out string reason) { Calls.Add("closeTrigger"); reason = null; return true; }
            public bool OpenFrameTrigger(bool paused, out string reason)
            {
                Calls.Add("openTrigger:" + (paused ? "paused" : "running"));
                reason = null;
                return true;
            }
            public bool BeginStopDrain(out string reason) { Calls.Add("beginDrain"); reason = null; return true; }
            public bool ResumeFlowThreadsForDrain(out string reason) { Calls.Add("resumeDrain"); reason = null; return true; }
            public bool QuiesceForStop(int timeoutMs, out string reason)
            {
                Calls.Add("quiesce");
                reason = QuiesceOk ? null : "流程仍在处理当前帧。";
                return QuiesceOk;
            }
            public void DiscardUnacceptedFrames() { Calls.Add("discardRaw"); }
            public void SettleOrphanSizeGroups()
            {
                Calls.Add("settleOrphanSize");
                if (SettleClearsSize && Pending != null) Pending.SizeGroupCount = 0;
            }
            public void ClearMergeQueueForStop()
            {
                Calls.Add("clearMerge");
                if (ClearMergeClears && Pending != null) Pending.MergeQueueCount = 0;
            }
            public int GetProcessQuiesceTimeoutMs() { return 1000; }
            public int GetStopDrainTimeoutMs() { return 3000; }
            public bool ClearSimInFlight(out string reason) { Calls.Add("clearInFlight"); reason = null; return true; }
            public bool WaitAllIdle(int timeoutMs) { Calls.Add("wait"); return WaitIdleOk; }
            public MetalRunPending InspectPending()
            {
                Calls.Add("inspect");
                MetalRunPending pending = Pending ?? new MetalRunPending();
                if (InFlight > 0) pending.InFlightProductCount = InFlight;
                if (PendingAcceptedSteps > 0 && pending.AcceptedFrameCount > 0)
                {
                    PendingAcceptedSteps--;
                    pending.AcceptedFrameCount--;
                    pending.FrameQueueCount = Math.Max(0, pending.FrameQueueCount - 1);
                }
                return pending;
            }
            public StopClearResult StopAndClear(out string reason)
            {
                Calls.Add("stop");
                StopCalls++;
                reason = null;

                if (StopFailures > 0)
                {
                    StopFailures--;
                    return StopClearResult.StopFailed;
                }

                Started = false;
                if (StopOk) return StopClearResult.Completed;
                return StopDegraded ? StopClearResult.DegradedToIdle : StopClearResult.StopFailed;
            }
            public SwitchRollResult SwitchFilmRoll(string name, out string reason)
            {
                Calls.Add("switch:" + name);
                reason = SwitchReason;
                return SwitchResult;
            }
            public int GetSimInFlightCount() { Calls.Add("inFlight"); return SimInFlight; }
            public int GetInFlightProductCount() { Calls.Add("inFlightAll"); return InFlight; }

            public bool StepSimulation(bool forward, bool discardInFlight, out string reason)
            {
                Calls.Add("step");
                LastStepDiscard = discardInFlight;
                reason = null;
                if (StepBlocks)
                {
                    StepStarted.Set();
                    StepRelease.Wait(3000);
                }
                return StepOk;
            }
            public void RollbackStart() { Calls.Add("rollback"); Started = false; }
        }
    }
}

namespace Frame_Core
{
    // 测试替身：RecipeSnapshot.cs 只依赖 CraftBase 与 Project 的快照发布接口
    public class CraftBase { }

    public class Project
    {
        public static readonly Project Instance = new Project();
        public RecipeSnapshot CurrentRecipeSnapshot = new RecipeSnapshot(0, new CraftBase());
        public CraftBase craftBase { get { return CurrentRecipeSnapshot.Craft; } }
    }
}
