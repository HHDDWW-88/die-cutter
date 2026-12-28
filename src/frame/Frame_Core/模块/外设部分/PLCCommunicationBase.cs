using HslCommunication.Core.Net;
using HslCommunication.Profinet.Omron;
using HslCommunication;
using LogTool;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using HslCommunication.Robot.EFORT;
//using NPOI.SS.Formula.Functions;
using HslCommunication.Profinet.Siemens;
using HslCommunication.ModBus;
using NPOI.SS.Formula.Functions;
using static log4net.Appender.RollingFileAppender;
using System.Threading;
using HslCommunication.Core.Device;
using Frame_Core.业务类;

namespace Frame_Core
{
    public class PLCCommunicationBase
    {
        public bool InitState = false;

        /// <summary>
        /// 仿真专用：true 时所有 PLC 写调用直接失败/跳过，模拟现场断链。
        /// 真机永远为 false；由仿真界面的“PLC断开连接/重新连接”按钮切换。
        /// </summary>
        public static volatile bool SimulationLinkDown = false;

        /// <summary>
        /// 本机型需要在符号型服务端（CIP）预注册的地址。
        /// 基类不猜：默认空，由持有地址表的子类覆写。
        /// 仿真侧据此注册符号，因此不需要认识任何具体机型。
        /// </summary>
        public virtual IEnumerable<string> GetRegisterSymbols()
        {
            return Enumerable.Empty<string>();
        }

        /// <summary>
        /// 本连接自己的 PLC 参数（IP/端口/协议/字节序）。
        /// 声明在基类是因为每个机型各连一台 PLC，参数必须各存一份：
        /// 五金是 CIP 符号寻址，激光是 Fins 的 D 寄存器，共用一份会互相改掉对方的协议与地址。
        /// </summary>
        public PLCDevParam m_pLCDevParam = null;

        /// <summary>
        /// 写入失败数量
        /// </summary>
        public int WriteFailNum = 2;
        /// <summary>
        /// 读取失败数量
        /// </summary>
        public int ReadFailNum = 2;
        /// <summary>
        /// 写入失败计数
        /// </summary>
        public int WriteFailCount = 0;
        /// <summary>
        /// 读取失败计数
        /// </summary>
        public int ReadFailCount = 0;

        DeviceTcpNet networkDeviceBase = null;

        /// <summary>连接重建与心跳/结果写互斥：热加载重连时不能写正在被释放的连接。</summary>
        private readonly object _connectionLock = new object();

        /// <summary>用户手动点"断开PLC"/退出关闭：自动重连不得把它连回去；写入统一在 _connectionLock 内。</summary>
        private volatile bool _manualDisconnected;
        /// <summary>已排定的自动重连时刻（单调毫秒）；0 = 未排期。用 Interlocked 访问，避免与连接锁嵌套。</summary>
        private long _reconnectDueMs;
        /// <summary>后台重连是否正在执行（0/1），防止重复发起连接尝试。</summary>
        private int _reconnectInFlight;
        /// <summary>
        /// 读取失败警告监控
        /// </summary>
        public void ReadDataAlarmMonitoring()
        {
            if (ReadFailCount > ReadFailNum)
            {
                Disconnect();
                TJBJInfo.AlarmWriteState(AlarmName.主设备连接失败, new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, describe = "读取数据失败次数过多" });

            }
        }

        /// <summary>
        /// 读取失败警告监控处理
        /// </summary>
        private void ReadDataAlarmMonitoringProcessing(bool isSuccess)
        {
            if (!isSuccess) ReadFailCount++;
            ReadDataAlarmMonitoring();
        }

        /// <summary>
        /// 发送失败警告监控
        /// </summary>
        public void SendDataAlarmMonitoring()
        {
            if (WriteFailCount > WriteFailNum)
            {
                Disconnect();
                TJBJInfo.AlarmWriteState(AlarmName.主设备连接失败, new StopAlarmMessage() { StopAlarmState = StopAlarmStateEnum.停机, describe = "发送数据失败次数过多" });

            }
        }

        /// <summary>
        /// 发送失败警告监控处理
        /// </summary>
        private void SendDataAlarmMonitoringProcessing(bool isSuccess)
        {
            if (!isSuccess) WriteFailCount++;
            SendDataAlarmMonitoring();
        }

        /// <summary>
        /// 连接PLC
        /// </summary>
        /// <param name="plcType"></param>
        /// <param name="ip"></param>
        /// <param name="port"></param>
        /// <returns></returns>
        public bool Connect(bool isConnect, PLCTypeEnum pLCTypeEnum, CommunicationProtocolEnum protocolEnum, string ip, int port,emDataFormat dataFormat=emDataFormat.ABCD,int resultWriteTimeoutMs=0)
        {
            if (!isConnect) return false;
            lock (_connectionLock)
            {
                // 只有显式连接（启动/界面按钮/参数保存）才解除人工断开；自动重连不经过这里
                _manualDisconnected = false;
                Interlocked.Exchange(ref _reconnectDueMs, 0);
                return ConnectCore(isConnect, pLCTypeEnum, protocolEnum, ip, port, dataFormat, resultWriteTimeoutMs);
            }
        }

        private bool ConnectCore(bool isConnect, PLCTypeEnum pLCTypeEnum, CommunicationProtocolEnum protocolEnum, string ip, int port, emDataFormat dataFormat, int resultWriteTimeoutMs)
        {
            try
            {
                if (!isConnect) return false;

                // 重建前先释放旧会话；仅原先确实已连接时等待 200ms 让端口释放，重试/首次连接不空等
                bool wasConnected = InitState;
                DisconnectCore();
                if (wasConnected) Thread.Sleep(200);

                if (true/*networkDeviceBase == null*/)
                {
                    switch (protocolEnum)
                    {
                        case CommunicationProtocolEnum.Fins:
                            networkDeviceBase = new OmronFinsNet();
                            networkDeviceBase.ByteTransform.DataFormat = (HslCommunication.Core.DataFormat)dataFormat;
                            break;
                        case CommunicationProtocolEnum.CIP:
                            networkDeviceBase = new OmronCipNet();
                            networkDeviceBase.ByteTransform.DataFormat = (HslCommunication.Core.DataFormat)dataFormat;
                            break;
                        case CommunicationProtocolEnum.S7:
                            if (pLCTypeEnum == PLCTypeEnum.Siemens1200)
                            {
                                networkDeviceBase = new SiemensS7Net(SiemensPLCS.S1200);
                                networkDeviceBase.ByteTransform.DataFormat = (HslCommunication.Core.DataFormat)dataFormat;
                            }
                            else if (pLCTypeEnum == PLCTypeEnum.Siemens1500)
                            {
                                networkDeviceBase = new SiemensS7Net(SiemensPLCS.S1500);
                                networkDeviceBase.ByteTransform.DataFormat = (HslCommunication.Core.DataFormat)dataFormat;
                            }

                            break;
                        case CommunicationProtocolEnum.ModbusTCP:
                            networkDeviceBase = new ModbusTcpNet();
                            networkDeviceBase.ByteTransform.DataFormat = (HslCommunication.Core.DataFormat)dataFormat;
                            break;
                        case CommunicationProtocolEnum.TCP:
                            break;
                        case CommunicationProtocolEnum.UDP:
                            break;
                        default:
                            break;
                    }
                }
                

                if (networkDeviceBase == null) return false;

                // 结果发布要求"单次写不阻塞超过 300ms"：一次 2000ms 的写会跨过两个心跳周期（1s），
                // "心跳优先"只在取下一个任务时生效，救不了正在阻塞的这次调用，PLC 必然判通讯断开。
                // 库默认 5000/10000，只能在实例上收紧。
                // 默认 0 = 不干预，激光等其它机型保持库默认行为。
                if (resultWriteTimeoutMs > 0)
                {
                    networkDeviceBase.ReceiveTimeOut = resultWriteTimeoutMs;
                    networkDeviceBase.ConnectTimeOut = System.Math.Max(resultWriteTimeoutMs, 1000);
                }

                networkDeviceBase.IpAddress = ip;
                networkDeviceBase.Port = port;
                networkDeviceBase.ByteTransform.DataFormat = (HslCommunication.Core.DataFormat)dataFormat;
                OperateResult connect = networkDeviceBase.ConnectServer();
                if (connect.IsSuccess)
                {
                    InitState = true;
                    TJBJInfo.AlarmClear(AlarmName.主设备连接失败);
                }
                else
                {
                    InitState = false;
                }

            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(ex);
            }
            return InitState;
        }

        /// <summary>
        /// 断开PLC（异常路径）：不设置人工断开标志，之后的自动重连可以接管。
        /// </summary>
        public void Disconnect()
        {
            lock (_connectionLock)
            {
                DisconnectCore();
            }
        }

        /// <summary>手动断开（按钮/取消启用/退出）：标记为人工断开，自动重连不会接管，直到下次手动/通道连接。</summary>
        public void DisconnectManual()
        {
            // 清掉未完成排期，再在连接锁内置人工标志并断开；与后台重连、显式连接串行
            Interlocked.Exchange(ref _reconnectDueMs, 0);
            lock (_connectionLock)
            {
                _manualDisconnected = true;
                DisconnectCore();
            }
        }

        private void DisconnectCore()
        {
            try
            {
                WriteFailCount = 0;
                ReadFailCount = 0;
                InitState = false;

                networkDeviceBase?.ConnectClose();
                networkDeviceBase?.Dispose();
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(ex);
            }
        }

        /// <summary>仅超时参数变化时更新连接超时基线，不重建连接。</summary>
        public void UpdateWriteTimeout(int resultWriteTimeoutMs)
        {
            if (resultWriteTimeoutMs <= 0) return;
            lock (_connectionLock)
            {
                if (!InitState || networkDeviceBase == null) return;
                networkDeviceBase.ReceiveTimeOut = resultWriteTimeoutMs;
                networkDeviceBase.ConnectTimeOut = System.Math.Max(resultWriteTimeoutMs, 1000);
            }
        }

        /// <summary>
        /// 自动重连看门狗：通讯线程周期调用，只做排期不阻塞。
        /// 满足“启用通讯 + 开启重连 + 未连接 + 非手动断开 + 非仿真断链”时按参数延时发起后台重连；
        /// 失败按完成时刻顺延一个周期再试，连接耗时留在后台线程，不拖住心跳/结果发布节拍。
        /// </summary>
        public void CheckAutoReconnect()
        {
            PLCDevParam p = m_pLCDevParam;
            if (p == null || !p.IsConnect || !p.AutoReconnect)
            {
                Interlocked.Exchange(ref _reconnectDueMs, 0);
                return;
            }
            if (InitState)
            {
                // 已连上：清掉排期；人工断开标志只由显式 Connect 清除，这里不能动
                Interlocked.Exchange(ref _reconnectDueMs, 0);
                return;
            }
            if (_manualDisconnected) return;
            if (SimulationLinkDown)
            {
                Interlocked.Exchange(ref _reconnectDueMs, 0);
                return;
            }
            if (Volatile.Read(ref _reconnectInFlight) != 0) return;

            long nowMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
            int delayMs = Math.Max(200, p.ReconnectDelayMs);
            long dueMs = Interlocked.Read(ref _reconnectDueMs);
            if (dueMs == 0)
            {
                Interlocked.CompareExchange(ref _reconnectDueMs, nowMs + delayMs, 0);
                return;
            }
            if (nowMs < dueMs) return;

            // 到期：占位防重入，再交给后台线程执行阻塞连接
            if (Interlocked.CompareExchange(ref _reconnectInFlight, 1, 0) != 0) return;
            Interlocked.Exchange(ref _reconnectDueMs, 0);
            Task.Run(() => RunAutoReconnect(delayMs));
        }

        /// <summary>后台执行一次自动重连，并在失败时按完成时刻重新排期。</summary>
        private void RunAutoReconnect(int delayMs)
        {
            bool ok = false;
            try
            {
                ok = ReconnectFromParam();
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(ex);
            }
            finally
            {
                if (!ok)
                {
                    PLCDevParam p = m_pLCDevParam;
                    bool shouldRetry = p != null && p.IsConnect && p.AutoReconnect
                        && !_manualDisconnected && !SimulationLinkDown && !InitState;
                    if (shouldRetry)
                    {
                        Interlocked.CompareExchange(ref _reconnectDueMs,
                            Frame_Core.业务参数类.MonotonicClock.NowMs() + delayMs, 0);
                    }
                }
                Interlocked.Exchange(ref _reconnectInFlight, 0);
            }
        }

        /// <summary>按当前参数重新建立连接；五金带端到端超时基线，激光保持库默认。</summary>
        private bool ReconnectFromParam()
        {
            PLCDevParam p = m_pLCDevParam;
            if (p == null) return false;
            PLCDevParam_五金 five = p as PLCDevParam_五金;
            int timeoutMs = five != null ? Math.Max(50, five.EndToEndTimeoutMs) : 0;
            lock (_connectionLock)
            {
                // 排期后用户可能已手动断开/取消启用；在连接锁内二次确认，避免把人工断开覆盖掉
                if (_manualDisconnected || !p.IsConnect || !p.AutoReconnect) return false;
                if (InitState) return true;
                return ConnectCore(p.IsConnect, p.GetPLCType(), (CommunicationProtocolEnum)p.ComType,
                    p.PLC_IP, p.DevPort, (emDataFormat)p.nByteTrans, timeoutMs);
            }
        }

        private void ReadResultProcessing<T>(CommunicationData<T> data, bool isSuccess, T value)
        {
            //保存旧值
            data.ReadDifferentStateFlag = false;
            if (isSuccess)
            {
                if (IsContentDifferent(value, data.Value))
                {
                    data.ReadDifferentStateFlag = true;
                    data.OldReadValue = data.Value;
                }
                data.Value = value;
            }
        }
        private bool IsContentDifferent<T>(T value1, T value2)
        {
            if (typeof(T).IsArray)
            {
                // 如果是数组类型，使用 SequenceEqual 方法比较内容
                Array array1 = value1 as Array;
                Array array2 = value2 as Array;
                return !array1.Cast<object>().SequenceEqual(array2.Cast<object>());
            }
            else
            {
                // 对于其他类型，使用 Equals 方法比较内容
                return !value1.Equals(value2);
            }
        }
        private void SaveWriteLog<T>(CommunicationData<T> data, OperateResult operateResult, log4net.ILog log)
        {
            //保存日志        
            string resultStr = "";
            string message = "";
            if (operateResult.IsSuccess) resultStr += "写入成功";
            else resultStr += "写入失败";
            message = $"{resultStr}-名称：{data.Name}-地址：[{data.Address}]-值：[{string.Join(",", data.Value)}]";

            log.Debug(message + "_" + operateResult.Message);
        }
        private void SaveReadLog<T>(CommunicationData<T> data, bool isSuccess, string resultMessage, log4net.ILog log)
        {
            //保存日志        
            string resultStr = "";
            string message = "";
            if (isSuccess) resultStr += "读取成功";
            else resultStr += "读取失败";
            message = $"{resultStr}-名称：{data.Name}-地址：[{data.Address}]-值：[{string.Join(",", data.Value)}]";

            log.Debug(message + "_" + resultMessage);
        }
        private void SaveReadLog<T>(CommunicationData<T>[] data, bool isSuccess, string resultMessage, log4net.ILog log)
        {
            //保存日志        
            string resultStr = "";
            string message = "";
            if (isSuccess) resultStr += "读取成功";
            else resultStr += "读取失败";
            message = $"{resultStr}-名称：{data[0].Name}-地址：[{data[0].Address}]-值：[{string.Join(",", data.Select(d => d.Value))}]";

            log.Debug(message + "_" + resultMessage);
        }
        private bool GetIsSaveReadLog(ReadLogSaveType readLogSaveType, bool isReadDifferentStateFlag)
        {
            bool isSaveLog = false;
            if (readLogSaveType == ReadLogSaveType.ReadDifferentState && isReadDifferentStateFlag) isSaveLog = true;
            else if (readLogSaveType == ReadLogSaveType.True) isSaveLog = true;
            return isSaveLog;
        }

        public bool Write(CommunicationData<bool> data, bool isSaveLog, log4net.ILog log)
        {
            lock (_connectionLock)
            {
                if (!InitState) return false;
                // 仿真断链：心跳/多次NG 静默失败，不累计停机报警，也不产生服务端收包。
                if (SimulationLinkDown) return false;
                string message = data.Name;
                try
                {
                    OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                    SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                    if (isSaveLog) SaveWriteLog(data, operateResult, log);
                    return operateResult.IsSuccess;
                }
                catch (Exception ex)
                {
                    Log4netRecord.ErrorLog.Debug(message, ex);
                    return false;
                }
            }
        }

        public void Write(CommunicationData<bool[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        /// <summary>short 写（心跳/多次NG/复位）返回是否成功，供心跳看门狗判断链路。</summary>
        public bool Write(CommunicationData<short> data, bool isSaveLog, log4net.ILog log)
        {
            lock (_connectionLock)
            {
                if (!InitState) return false;
                // 心跳/多次NG/复位都走 short 写；断链时静默跳过。
                if (SimulationLinkDown) return false;
                string message = data.Name;
                try
                {
                    OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                    SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                    if (isSaveLog) SaveWriteLog(data, operateResult, log);
                    return operateResult.IsSuccess;
                }
                catch (Exception ex)
                {
                    Log4netRecord.ErrorLog.Debug(message, ex);
                    return false;
                }
            }
        }

        /// <summary>结果写失败后的重连冷却：同一条故障链路每秒只尝试一次。</summary>
        private const int ResultWriteRetryCooldownMs = 1000;
        private volatile bool _resultWriteTimedOut;
        private long _resultWriteRetryAfterMs;

        /// <summary>
        /// 结果专用单次写入：返回真实成败，且不参与"写失败次数过多"停机报警。
        /// 必须在 PlcWriteLock 内调用；budgetMs 是本次写允许消耗的剩余端到端预算。
        ///
        /// 连接与收包各分一半预算，避免 HSL 的 ConnectTimeOut 与 ReceiveTimeOut
        /// 叠加后超过 PLC 截止时间；写完在 finally 恢复设备原超时。
        ///
        /// 失败后下次调用会先断开再显式重连：超时的那次写即使已返回，
        /// 底层连接也可能处于半死状态，继续在同一个 socket 上发下一条会让报文穿插。
        /// 重连每秒最多一次，其余结果直接丢弃，避免逐条等待 HSL 的连接超时。
        /// </summary>
        public bool TryWriteOnce(CommunicationData<short> data, int budgetMs, log4net.ILog log)
        {
            lock (_connectionLock)
            {
                return TryWriteOnceCore(data, budgetMs, log);
            }
        }

        private bool TryWriteOnceCore(CommunicationData<short> data, int budgetMs, log4net.ILog log)
        {
            if (!InitState || data == null || budgetMs <= 0) return false;
            // 仿真断链：结果写直接返回失败，发布器会丢弃当前结果并继续下一条。
            if (SimulationLinkDown) return false;

            long nowMs = Frame_Core.业务参数类.MonotonicClock.NowMs();
            if (_resultWriteTimedOut && nowMs < _resultWriteRetryAfterMs)
            {
                // 链路故障冷却期：同一条故障链路每秒只尝试一次重连，
                // 避免每条结果都等 HSL 的连接超时（实测会额外多出 300-500ms）。
                return false;
            }

            int oldReceiveTimeout = networkDeviceBase.ReceiveTimeOut;
            int oldConnectTimeout = networkDeviceBase.ConnectTimeOut;
            try
            {
                // 预算对半：连接阶段与收包阶段各占一半，单次写的总耗时不超过 budgetMs。
                int connectBudgetMs = Math.Max(1, budgetMs / 2);
                networkDeviceBase.ConnectTimeOut = connectBudgetMs;
                networkDeviceBase.ReceiveTimeOut = Math.Max(1, budgetMs - connectBudgetMs);

                if (_resultWriteTimedOut)
                {
                    // 上一次失败后连接可能半死：先断开并显式重连，
                    // 避免 Write 内部重连把连接与收包两段超时叠加到预算之外。
                    _resultWriteTimedOut = false;
                    try { networkDeviceBase.ConnectClose(); }
                    catch (Exception ex) { Log4netRecord.ErrorLog.Debug("结果写重连前断开失败", ex); }

                    OperateResult connect = networkDeviceBase.ConnectServer();
                    if (!connect.IsSuccess)
                    {
                        MarkResultWriteFailed();
                        Log4netRecord.ErrorLog.Debug($"结果写重连失败：{connect.Message}");
                        return false;
                    }
                }

                OperateResult result = networkDeviceBase.Write(data.Address, data.Value);
                if (!result.IsSuccess)
                {
                    MarkResultWriteFailed();
                    Log4netRecord.ErrorLog.Debug($"{data.Name} 写入失败：{result.Message}");
                }
                else
                {
                    _resultWriteTimedOut = false;
                    _resultWriteRetryAfterMs = 0;
                }
                return result.IsSuccess;
            }
            catch (Exception ex)
            {
                MarkResultWriteFailed();
                Log4netRecord.ErrorLog.Debug(data.Name, ex);
                return false;
            }
            finally
            {
                networkDeviceBase.ReceiveTimeOut = oldReceiveTimeout;
                networkDeviceBase.ConnectTimeOut = oldConnectTimeout;
            }
        }

        private void MarkResultWriteFailed()
        {
            _resultWriteTimedOut = true;
            _resultWriteRetryAfterMs = Frame_Core.业务参数类.MonotonicClock.NowMs() + ResultWriteRetryCooldownMs;
        }

        public void Write(CommunicationData<short[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<int> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<int[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<long> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<long[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<ushort> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<ushort[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<uint> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<uint[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<ulong> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<ulong[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<float> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<float[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<double> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }
        public void Write(CommunicationData<double[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<byte[]> data, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }

        public void Write(CommunicationData<string> data, int length, bool isSaveLog, log4net.ILog log)
        {
            if (!InitState) return;
            if (SimulationLinkDown) return;
            string message = data.Name;
            try
            {
                OperateResult operateResult = networkDeviceBase.Write(data.Address, data.Value, length);

                SendDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                if (isSaveLog) SaveWriteLog(data, operateResult, log);
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
        }



        public bool Read(CommunicationData<bool> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<bool> operateResult = networkDeviceBase.ReadBool(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<bool[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<bool[]> operateResult = networkDeviceBase.ReadBool(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<short> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<short> operateResult = networkDeviceBase.ReadInt16(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<short[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<short[]> operateResult = networkDeviceBase.ReadInt16(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<int> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<int> operateResult = networkDeviceBase.ReadInt32(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<int[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<int[]> operateResult = networkDeviceBase.ReadInt32(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<long> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<long> operateResult = networkDeviceBase.ReadInt64(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<long[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<long[]> operateResult = networkDeviceBase.ReadInt64(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<ushort> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<ushort> operateResult = networkDeviceBase.ReadUInt16(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<ushort[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<ushort[]> operateResult = networkDeviceBase.ReadUInt16(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<uint> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<uint> operateResult = networkDeviceBase.ReadUInt32(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<uint[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<uint[]> operateResult = networkDeviceBase.ReadUInt32(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<ulong> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<ulong> operateResult = networkDeviceBase.ReadUInt64(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<ulong[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<ulong[]> operateResult = networkDeviceBase.ReadUInt64(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<float> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<float> operateResult = networkDeviceBase.ReadFloat(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<float[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<float[]> operateResult = networkDeviceBase.ReadFloat(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<double> data, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<double> operateResult = networkDeviceBase.ReadDouble(data.Address);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<double[]> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<double[]> operateResult = networkDeviceBase.ReadDouble(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        public bool Read(CommunicationData<string> data, ushort length, ReadLogSaveType readLogSaveType, log4net.ILog log)
        {
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<string> operateResult = networkDeviceBase.ReadString(data.Address, length);

                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                operateResult.Content = operateResult.Content.Trim(new char[] { '\0' });
                operateResult.Content = operateResult.Content.Trim(new char[] { ' ' });

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

              

                if (GetIsSaveReadLog(readLogSaveType, data.ReadDifferentStateFlag))
                {
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }


        /// <summary>
        /// 读取非零值并写入零值
        /// </summary>
        /// <param name="data"></param>
        /// <param name="log"></param>
        /// <returns></returns>
        public bool ReadAndWriteZero(CommunicationData<short> data, log4net.ILog log, out short readValue)
        {
            readValue = 0;
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<short> operateResult = networkDeviceBase.ReadInt16(data.Address);
                readValue = operateResult.Content;
                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (operateResult.IsSuccess && operateResult.Content != 0)
                {
                    //保存日志
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);

                    // 写入零值
                    data.Value = 0;
                    Write(data, true, log);
                    data.Value = operateResult.Content;//返回读取到的原值
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }
        /// <summary>
        /// 读取非零值并写入零值
        /// </summary>
        /// <param name="data"></param>
        /// <param name="log"></param>
        /// <returns></returns>
        public bool ReadAndWriteZero(CommunicationData<short> data, log4net.ILog log, bool isSaveLog, out short readValue)
        {
            readValue = 0;
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<short> operateResult = networkDeviceBase.ReadInt16(data.Address);
                readValue = operateResult.Content;
                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if ((operateResult.IsSuccess && operateResult.Content != 0)||
                    operateResult.IsSuccess && isSaveLog)
                {
                    //保存日志
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);

                    // 写入零值
                    data.Value = 0;
                    Write(data, true, log);
                    data.Value = operateResult.Content;//返回读取到的原值
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        /// <summary>
        /// 读取非零值并写入零值
        /// </summary>
        /// <param name="data"></param>
        /// <param name="log"></param>
        /// <returns></returns>
        public bool ReadAndWriteZero(CommunicationData<float> data, log4net.ILog log, out float readValue)
        {
            readValue = 0;
            if (!InitState) return false;
            string message = data.Name;
            bool result = false;
            try
            {
                OperateResult<float> operateResult = networkDeviceBase.ReadFloat(data.Address);
                readValue = operateResult.Content;
                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                ReadResultProcessing(data, operateResult.IsSuccess, operateResult.Content);

                if (operateResult.IsSuccess && operateResult.Content != 0)
                {
                    //保存日志
                    SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);

                    // 写入零值
                    data.Value = 0;
                    Write(data, true, log);
                    data.Value = operateResult.Content;//返回读取到的原值
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }

        /// <summary>
        /// 读取非零值并写入零值
        /// </summary>
        /// <param name="data"></param>
        /// <param name="log"></param>
        /// <returns></returns>
        public bool ReadAndWriteZero(CommunicationData<short>[] data, log4net.ILog log, out short[] shorts)
        {
            shorts = new short[data.Length];
            if (!InitState) return false;
            string message = "";
            bool result = false;
            try
            {
                message = data[0].Name;
                OperateResult<short[]> operateResult = networkDeviceBase.ReadInt16(data[0].Address, (ushort)data.Length);
                shorts = operateResult.Content;
                ReadDataAlarmMonitoringProcessing(operateResult.IsSuccess);

                for (int i = 0; i < data.Length; i++)
                {
                    ReadResultProcessing(data[i], i == 0 ? operateResult.IsSuccess : true, operateResult.Content[i]);
                }

                if (operateResult.IsSuccess)
                {
                    if (data.Where(t => t.Value != 0).Count() > 0)
                    {
                        //保存日志
                        SaveReadLog(data, operateResult.IsSuccess, operateResult.Message, log);

                        // 写入零值
                        for (int i = 0; i < data.Length; i++)
                        {
                            if (data[i].Value != 0)
                            {
                                data[i].Value = 0;
                                Write(data[i], true, log);
                                data[i].Value = operateResult.Content[i];//返回读取到的原值
                            }
                        }
                    }
                }

                result = operateResult.IsSuccess;
            }
            catch (Exception ex)
            {
                Log4netRecord.ErrorLog.Debug(message, ex);
            }
            return result;
        }
    }
}
