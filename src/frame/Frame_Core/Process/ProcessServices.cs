using FrameCommunity.Data;
using LogTool;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Frame_Core
{
    public delegate void DelegateINIProcess(Process process);
    public delegate void DelegateRUNProcess(Process process);

    public class ProcessServices : IFrameOutcomeSource
    {
        /// <summary>
        /// 当前流程服务持有的流程对象，里面包含模块列表、流程信息和模块输出缓存。
        /// </summary>
        public Process process { get; set; }

        /// <summary>失败策略用：流程 ID。未装配完整时返回 -1，不让兜底路径再抛。</summary>
        public int ProcessId
        {
            get
            {
                try { return process != null && process.processInfo != null ? process.processInfo.ProcessID : -1; }
                catch { return -1; }
            }
        }

        /// <summary>失败策略用：流程名。未装配完整时返回空串。</summary>
        public string ProcessName
        {
            get
            {
                try { return process != null && process.processInfo != null ? process.processInfo.ProcessName : ""; }
                catch { return ""; }
            }
        }

        /// <summary>
        /// 流程后台线程。一个 ProcessServices 只允许存在一条流程线程。
        /// </summary>
        private Thread m_Thread;

        /// <summary>
        /// 流程运行状态标志。
        /// true 表示线程被唤醒后会执行流程；false 表示线程进入等待状态。
        /// </summary>
        private volatile bool m_ThreadStatus = false;

        /// <summary>
        /// 线程创建和关闭锁，防止 OpeningThread 与 CloseThread 同时操作线程对象。
        /// </summary>
        private readonly object m_ThreadLock = new object();

        /// <summary>
        /// 线程退出标志。
        /// CloseThread 设置为 true 后，Workflow_Manual 会跳出循环并自然结束。
        /// </summary>
        private volatile bool m_ExitThread = false;

        /// <summary>流程视觉挂起。true 时线程仍存活，但跳过 ExecuteProcess；StepOnce 可放行一次。</summary>
        private volatile bool m_Suspended = false;

        /// <summary>当前是否正在执行 ExecuteProcess。结束膜卷等待它变 false。</summary>
        private volatile bool m_Executing = false;

        /// <summary>连续执行失败次数；成功一次清零。达到阈值后流程停泊，避免最高优先级线程空转刷日志。</summary>
        private int m_ConsecutiveExecutionFailures;

        /// <summary>累计失败计数：StepOnce 用它判断本次单步是否实际失败。</summary>
        private int m_LastExecutionFailureCount;

        /// <summary>最近一帧是否有应熔断失败：1=有，0=无。由 NotifyOutcome 更新。</summary>
        private int m_LastOutcomeFailure;

        /// <summary>
        /// 每帧结果接收者。五金流程设置后才启用带外结果；激光为 null，行为与开销不变。
        /// </summary>
        public IFrameOutcomeSink OutcomeSink { get; set; }

        /// <summary>
        /// 停泊信号：线程处于“不执行任何流程”的等待状态时为 true，即将执行前清除。
        /// WaitIdle 用它消除“已判定不挂起、尚未置 m_Executing”之间的竞态窗口。
        /// </summary>
        private readonly ManualResetEventSlim m_Parked = new ManualResetEventSlim(true);

        /// <summary>单步令牌：挂起状态下允许执行的次数。由 StepOnce 投放。</summary>
        private readonly object m_StepSync = new object();
        private int m_StepPending = 0;
        private readonly ManualResetEvent m_StepDone = new ManualResetEvent(false);

        /// <summary>
        /// 输入图像原
        /// </summary>
        public ImageInfo ImageSource { get; set; } = new ImageInfo();






        /// <summary>
        /// 当前运行模式：None 停止、RunOnce 单次、RunCycle 连续。
        /// </summary>
        public RunMode RunMode { set; get; } = RunMode.None;

        /// <summary>
        /// 流程线程等待/唤醒信号。
        /// Start 或 CloseThread 会 Set，避免线程长期阻塞在 WaitOne。
        /// </summary>
        private AutoResetEvent m_AutoResetEvent = new AutoResetEvent(false);//控制流程

        /// <summary>
        /// 创建流程服务时同步创建一个空 Process，后续由 BuildProcessServiceList 设置流程名、绑定事件并初始化模块。
        /// </summary>
        public ProcessServices()
        {
            process = new Process();
        }
        //public ProcessServices(Process _Process)
        //{
        //    Process = _Process;
        //}
        public event DelegateINIProcess m_eventINIProcess;
        public event DelegateRUNProcess m_eventRUNProcess;

        /// <summary>
        /// 打开流程后台线程。
        /// 如果线程已经存在并存活，则直接返回，防止重复调用 OpeningThread 时创建多条流程线程。
        /// </summary>
        public void OpeningThread()
        {
            lock (m_ThreadLock)
            {
                if (m_Thread != null && m_Thread.IsAlive)
                {
                    return;
                }

                m_ExitThread = false;
                m_Thread = new Thread(Workflow_Manual);
                m_Thread.Name = process.processInfo.ProcessName + " : ProduceThread";
               // m_Thread.Priority = ThreadPriority.Normal;
                m_Thread.IsBackground = true;
                m_Thread.Priority = ThreadPriority.Highest;
                m_Thread.Start();
            }
        }
        /// <summary>
        /// 启动或唤醒流程运行。
        /// 该方法只改变运行状态并唤醒线程，具体连续/单次由 RunMode 决定。
        /// </summary>
        public void Start()
        {
            // 重新启动意味着退出暂停态；否则上一轮暂停会把新一轮启动卡住
            m_Suspended = false;
            m_ThreadStatus = true;
            // 人工重新开始后允许重新累计失败，避免上一轮停泊阈值把下一轮一上来就压死
            m_ConsecutiveExecutionFailures = 0;
            System.Threading.Interlocked.Exchange(ref m_LastOutcomeFailure, 0);
            m_AutoResetEvent.Set();
        }

        /// <summary>暂停视觉执行：线程保持存活（GetStates 仍为 true），但跳过 ExecuteProcess。</summary>
        public void Suspend()
        {
            m_Suspended = true;
        }

        /// <summary>恢复视觉执行。</summary>
        public void Resume()
        {
            m_Suspended = false;
            System.Threading.Interlocked.Exchange(ref m_LastOutcomeFailure, 0);
            m_AutoResetEvent.Set();
        }

        public bool IsSuspended { get { return m_Suspended; } }
        public bool IsExecuting { get { return m_Executing; } }

        /// <summary>
        /// 挂起状态下放行一次 ExecuteProcess，并等待本次执行完成。
        /// 返回 false 表示正在执行或等待超时。
        /// </summary>
        public bool StepOnce(int timeoutMs)
        {
            if (!m_Suspended) return false;

            lock (m_StepSync)
            {
                if (m_Executing) return false;
                m_StepPending++;
                m_StepDone.Reset();
            }

            int failuresBefore = System.Threading.Volatile.Read(ref m_LastExecutionFailureCount);
            // 单步只看本次结果：上一次的失败不能污染本次返回值。
            System.Threading.Interlocked.Exchange(ref m_LastOutcomeFailure, 0);
            m_AutoResetEvent.Set();
            bool ok = m_StepDone.WaitOne(timeoutMs <= 0 ? 5000 : timeoutMs);

            if (!ok)
            {
                lock (m_StepSync)
                {
                    if (m_StepPending > 0) m_StepPending--;
                }
                return false;
            }

            // 执行入口已吃掉异常并记录失败；业务失败也通过 m_LastOutcomeFailure 反映。
            return System.Threading.Volatile.Read(ref m_LastExecutionFailureCount) == failuresBefore
                && System.Threading.Volatile.Read(ref m_LastOutcomeFailure) == 0;
        }

        /// <summary>等待当前 ExecuteProcess 结束。用于结束膜卷/回滚前确认没有在途帧。</summary>
        public bool WaitIdle(int timeoutMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            // 必须同时满足“没有在执行”和“已进入停泊/空闲”：
            // 只看 m_Executing 会把“已判定不挂起、尚未置执行标志”的瞬间误判为空闲。
            while (true)
            {
                if (!m_Executing && m_Parked.IsSet) return true;
                if (sw.ElapsedMilliseconds >= timeoutMs) return false;
                Thread.Sleep(1);
            }
        }

        private bool TakeStep()
        {
            lock (m_StepSync)
            {
                if (m_StepPending <= 0) return false;
                m_StepPending--;
                return true;
            }
        }
        /// <summary>
        /// 停止流程执行。
        /// 注意：这里只把运行状态置为 false，不关闭线程；线程会等待下一次 Start。
        /// </summary>
        public void Stop()
        {
            // 停止必须同时退出暂停态，否则下一条流程启动后会继承挂起标志
            m_Suspended = false;
            m_ThreadStatus = false;
        }
        /// <summary>
        /// 获取当前流程运行状态。
        /// </summary>
        /// <returns>true 表示流程处于运行状态；false 表示已停止或等待。</returns>
        public bool GetThreadStatus()
        {
            return m_ThreadStatus;
        }

        /// <summary>
        /// 安全关闭流程线程。
        /// 通过退出标志和 AutoResetEvent 唤醒阻塞线程，让 Workflow_Manual 自然退出，避免使用 Thread.Suspend/Abort 带来的死锁和资源破坏。
        /// </summary>
        /// <returns>线程已退出或原本不存在返回 true；超时仍未退出返回 false。</returns>
        public bool CloseThread()
        {
            Thread thread = null;

            lock (m_ThreadLock)
            {
                m_ThreadStatus = false;
                m_Suspended = false;
                RunMode = RunMode.None;
                m_ExitThread = true;
                m_Parked.Set();          // 线程即将退出，避免 WaitIdle 因残留的 Reset 一直等不到
                m_AutoResetEvent.Set();
                thread = m_Thread;
            }

            if (thread != null && thread.IsAlive)
            {
                try
                {
                    thread.Join(1000);
                }
                catch (Exception ex)
                {
                    Log4netRecord.ErrorLog.Error("流程线程关闭异常:" + ex);
                }
            }

            lock (m_ThreadLock)
            {
                // 只有线程确认退出后才清空引用；如果 Join 超时仍在运行，则保留引用，防止 OpeningThread 再开出第二条流程线程。
                if (m_Thread != null && !m_Thread.IsAlive)
                {
                    m_Thread = null;
                }

                if (m_Thread != null && m_Thread.IsAlive)
                {
                    Log4netRecord.ErrorLog.Error("流程线程关闭超时，已请求退出但线程仍在运行:" + m_Thread.Name);
                    return false;
                }
            }

            return true;
        }


        private int m_nMode = 0;

        /// <summary>
        /// 流程后台线程主循环。
        /// 线程空闲时阻塞等待 Start 唤醒；运行时触发 m_eventRUNProcess，由业务类执行具体流程逻辑。
        /// CloseThread 设置退出标志后，本循环会在下一次检查时退出。
        /// </summary>
        private void Workflow_Manual()
        {

            // 创建一个Stopwatch实例
            Stopwatch stopwatch = new Stopwatch();
            // 获取经过的时间（以毫秒为单位）
            TimeSpan ts = stopwatch.Elapsed;
            while (!m_ExitThread)
            {
                if (m_ThreadStatus == false && m_nMode == 0)
                {
                    m_nMode = 0;
                    m_Parked.Set();          // 线程空闲：WaitIdle 可以判定为空闲
    
                    m_AutoResetEvent.WaitOne();//阻塞等待
                    if (m_ExitThread) break;
                }
                else
                {
                    // 先声明“不在停泊”，再判断挂起：
                    // Suspend 恰好落在这两步之间时，WaitIdle 不会把即将执行的一帧误判为空闲。
                    m_Parked.Reset();
                    // 先判线程状态、再判挂起：挂起时 Stop 仍能生效；
                    // 单步令牌优先于挂起，允许 StepOnce 放行一次。
                    bool isStep = false;
                    if (m_Suspended)
                    {
                        if (!TakeStep())
                        {
                            m_Parked.Set();
                            m_AutoResetEvent.WaitOne(5);
                            continue;
                        }
                        isStep = true;
                    }

                    m_Executing = true;
                    try
                    {
                        ExecuteProcess(isStep);
                    }
                    finally
                    {
                        m_Executing = false;
                        if (isStep) m_StepDone.Set();
                    }

                    if (RunMode == RunMode.RunCycle) { Thread.Sleep(5); };//连续运行设置延时时间,以免速度过快

                    if (RunMode == RunMode.RunOnce)
                    {
                        RunMode = RunMode.None;
                        Stop();

                    }

                    //Thread.Sleep(300);
                }
            }
        }

        /// <summary>
        /// 触发流程初始化事件。
        /// BuildProcessServiceList 绑定的 m_eventINIProcess 会在这里执行，用于向流程中添加标准模块。
        /// </summary>
        public void InitProcess()
        {
            if (m_eventINIProcess != null)
            {
                m_eventINIProcess(process);
            }
        }

        /// <summary>
        /// 触发流程运行事件。
        /// 业务类在 m_eventRUNProcess 中执行相机取图、算法模块运行、结果输出等具体逻辑。
        /// </summary>
        public void ExecuteProcess()
        {
            ExecuteProcess(false);
        }

        private void ExecuteProcess(bool isStep)
        {
            DelegateRUNProcess handler = m_eventRUNProcess;
            if (handler == null) return;

            bool track = OutcomeSink != null;
            if (track) FrameOutcomeScope.Begin(isStep);
            RecipeContext.BeginFrame(Project.Instance != null ? Project.Instance.CurrentRecipeSnapshot : null);

            try
            {
                handler(process);
                m_ConsecutiveExecutionFailures = 0;
            }
            catch (OutOfMemoryException ex)
            {
                // 内存已不可信：记录后交给进程看门狗重启，不在坏状态下继续跑
                if (track) FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, "OutOfMemory");
                Log4netRecord.ErrorLog.Error("流程执行内存不足，准备由外部看门狗重启：" + ex);
                throw;
            }
            catch (Exception ex)
            {
                int failures = ++m_ConsecutiveExecutionFailures;
                System.Threading.Interlocked.Increment(ref m_LastExecutionFailureCount);
                if (track) FrameOutcomeScope.MarkFailure(FrameFailureKind.FlowException, ex.Message);

                // 限流：连续异常时最高优先级线程每 5ms 就会回来一次，不能每次都写完整堆栈
                if (failures <= 3 || failures == 20)
                {
                    Log4netRecord.ErrorLog.Error(
                        string.Format("流程 {0} 执行异常（连续第 {1} 次）：", ProcessNameSafe()), ex);
                }

                if (failures >= 20)
                {
                    // 停泊而不是 Thread.Abort：保留线程对象、可诊断，结束膜卷仍能走正常清场流程
                    m_ThreadStatus = false;
                    RunMode = RunMode.None;
                    Log4netRecord.ErrorLog.Error(
                        string.Format("流程 {0} 连续异常 {1} 次，已停泊，请结束膜卷或重启软件。",
                            ProcessNameSafe(), failures));
                }
            }
            finally
            {
                try
                {
                    if (track) NotifyOutcome(FrameOutcomeScope.End());
                }
                finally
                {
                    RecipeContext.EndFrame();
                }
            }
        }

        private void NotifyOutcome(FrameOutcome outcome)
        {
            if (outcome.IsFailure)
            {
                System.Threading.Volatile.Write(ref m_LastOutcomeFailure, 1);
            }
            else if (!outcome.IsNoWork)
            {
                System.Threading.Volatile.Write(ref m_LastOutcomeFailure, 0);
            }

            IFrameOutcomeSink sink = OutcomeSink;
            if (sink == null) return;
            try
            {
                sink.OnFrameOutcome(this, outcome);
            }
            catch (Exception ex)
            {
                // 结果接收者异常不能反向打断流程线程
                Log4netRecord.ErrorLog.Debug("帧结果接收者异常：" + ex.Message);
            }
        }

        /// <summary>日志用流程名；process 未装配完整时也不能让兜底路径再抛。</summary>
        private string ProcessNameSafe()
        {
            try
            {
                return process != null && process.processInfo != null
                    ? process.processInfo.ProcessName
                    : "(未知流程)";
            }
            catch
            {
                return "(未知流程)";
            }
        }



        #region 指定线程到不同内核

        //得到当前线程的handler
        [DllImport("kernel32.dll")]
        static extern IntPtr GetCurrentThread();

        [DllImport("kernel32.dll")]
        static extern UIntPtr SetThreadAffinityMask(IntPtr hThread,
        UIntPtr dwThreadAffinityMask);

        /// <summary>
        /// 将当前线程绑定到指定 CPU 核心。
        /// 当前流程线程未启用该能力，保留旧扩展方法。
        /// </summary>
        /// <param name="obj">CPU 核心编号。</param>
        private void ThreadBindCPU(object obj)
        {
            int core = (int)obj;

            int len = 10000000;
            uint[] data = new uint[len];

            //将当前线程绑定到指定的cpu核心上
            SetThreadAffinityMask(GetCurrentThread(), new UIntPtr(SetCpuID(core)));
        }

        /// <summary>
        /// 根据 CPU 核心编号生成线程亲和性掩码。
        /// </summary>
        /// <param name="id">CPU 核心编号。</param>
        /// <returns>线程亲和性掩码。</returns>
        static ulong SetCpuID(int id)
        {
            ulong cpuid = 0;
            if (id < 0 || id >= System.Environment.ProcessorCount)
            {
                id = 0;
            }
            cpuid |= 1UL << id;

            return cpuid;
        }
        #endregion
    }
}
