# 五金模切 帧队列与 PLC 结果发布 — 当前实现说明

> 文档性质：**对当前代码实现的描述**，所有行为以代码现状为准。
> 适用范围：**仅五金模切**（`MaterialCrafEnum.五金模切`）。激光模切走 `DieCutProDevice` / `Server_DieCuttingCut`，
> 两条链路不共用序号器、结果队列与点位表，本文所述行为不适用于激光。

> **2026-11-27 运行控制重构**：运行态改为 Idle / Running / Paused / Stopping / Faulted 五态，开始/结束膜卷是总开关，
> 暂停不再走硬停（不清队列、不写 0、不停发布器）。本文 §2.5、§5.8、§7.4、§8.1 已同步；
> 完整运行控制说明见 `docs/五金模切_运行控制设计.md`。

> **2026-11-28 结果三态化**：外观结论新增“待检”（人工复检）。PLC 值 3 的语义从“流程 Pending（结论未出）”
> 改为“人工复检”，并且只在结算出结果时写入；帧号分配阶段不再投递任何结果。
> 优先级 `NG > 待检 > OK`。**2026-12-01 起尺寸结论也支持待检**：接口表 `Size` 点位本来就定义了 3，
> 外观待检由“待检缺陷”公式决定，尺寸待检由“待检标准值±公差”决定（2026-12-02 已改为逐项勾选）。
> **2026-12-02 尺寸待检改勾选**：尺寸待检不再使用公差区间，改为在“尺寸测量”表逐项勾选“待检”；
> 超标准且勾选的项判待检，未勾选仍判 NG，计算失败始终 NG。尺寸连续/累计待检计数与右侧三个尺寸待检事件行已删除，
> 缺陷待检逻辑与右侧三个缺陷待检事件行不变。本文 §5.6 已同步。

## 0. 一句话模型

视觉侧按"帧"处理并产出结论；PLC 侧按"帧序"发布结论。
两侧通过**帧号**关联、通过**结果队列**解耦：视觉入队即结束，不等 PLC；PLC 位点是标量，只保存当前值。

## 1. 术语

| 术语 | 含义 | 代码对应 |
|---|---|---|
| 帧 | 一台相机一次触发产生的一张图 | — |
| 帧号 FrameId | 产品在该工位的序号，从 1 开始 | `ImageInfo.image_ID` |
| 工位 | 线扫工位（上线扫 + 下线扫）、尺寸工位（尺寸1/2/3） | `FrameStation` |
| 帧队列 | 某台相机"已触发、未开始处理"的图，FIFO | `alreadyDealGrabImage` |
| 结果队列 | 某工位"已判定、未发布"的结论，FIFO | `PlcResultChannel` |
| 判定 | 视觉流程得出 OK / NG / 待检 的过程 | `ProcessEaImage` / `ProcessSizeStation` |
| 发布 | 把结论写入 PLC 结果点位 | `PlcResultPublisher` |
| 待检 | 结果点位的值 3，表示“需要人工复检”；只在出结果时写入 | `PlcResult.Review` |

## 2. 帧号

### 2.1 分配点与去抖

帧号在**图像入队时刻**分配，不在触发时刻分配：

```text
相机出图 → QueueGrabImage → CallBackImgDataDeal（回调线程）
    ├─ 无流程在跑（Project.GetStates()==false）→ 直接 Dispose，不入队
    └─ 出队 → TryAssignFrameId()
            ├─ 返回 false（无效图 / 去抖拒绝）→ 调用方 Dispose，不入队、不占号
            └─ 返回 true → 写 image_ID → Register(帧号) → 入 alreadyDealGrabImage → Release 信号量
```

- 五金覆写的是 `TryAssignFrameId`，不是 `CallBackImgDataDeal`；基类 `BaseProParam` 只多了一个虚方法，激光仍走基类的"每相机自增"实现。
- 去抖是每个五金 Param 内部一个 `FrameTriggerGate`（阈值 50ms），判在 `TryAssignFrameId` 内。同一相机 50ms 内的第二次触发被丢弃图、不占号、不提示。
- 时钟用 `Stopwatch` 毫秒（`MonotonicClock`）：`DateTime` 的 15.6ms 取整会把 60ms 判成 46ms。
- 帧号与"触发"没有关系：PLC 触发与图像回调是两条路径，用触发侧的预测值当帧号会在丢图时永久错位。

### 2.2 唯一来源

- 五金不使用基类的 `nCurProImgId`：覆写后该字段不再参与。
- 线扫与尺寸各一套序号器：`五金模切帧序号.LineScan`、`五金模切帧序号.Size`，二者互不读取、互不联动。
- `nEAId` 仍在裁图流程里自增，只用于显示（`m_nProductID`、EA 图描述），不参与任何配对或发布。

### 2.3 工位内共享

| 工位 | 共享方式 |
|---|---|
| 线扫 | 上线与下线共用一个 `LineScanFrameSequencer`，但各自独立自增、互不校验（见 3.2） |
| 尺寸 | 三路共用一个 `SizeFrameSequencer`，按组窗口取号（见 4.2），同一组必然同号 |

### 2.4 不变式

```text
上线帧号、下线帧号各自从 1 独立自增，互不约束
尺寸帧号：同组三路相等；不同组不相等
```

- 上下线是两台独立相机，设备一运行就可能同时触发；产品未进入视野时得到全黑图，由视觉流程判 NG。
  因此不再用"下线帧号 ≤ 上线最新帧号"制造先后关系，也不丢帧/钳位。
- 两路帧号可能相同，也可能相差任意值，取决于各自的触发次数；只有 `(工位, 帧号)` 才能唯一标识一帧。
- 帧有效集 `_liveFrames` 与 `FrameSettlement` 都按 `(工位, 帧号)` 记账，同号跨工位互不影响。

### 2.5 暂停、开始与结束膜卷

| 事件 | 序号 | 代际 | 帧有效集 |
|---|---|---|---|
| 暂停（`Pause`） | **不动**：恢复后接着原来的片序跑 | **不动** | 保留 |
| 继续（`Resume`） | 不动 | 不动 | 保留 |
| 结束膜卷 | 下一次开始从 1 重新数 | +1（由 `INIProduct` 的 `帧序号.Reset` 完成） | 清空 |
| 开始膜卷 | 归 1 | +1 | 清空 |

- 暂停只挂起流程线程，不调用 `StopRun`、不写 PLC、不 bump 代际、不停发布器、不清队列；
  自动模式帧继续入队（按每相机 `MaxPendingMegabytes` 预算换算上限；尺寸三路按最小值共享组预算），仿真模式冻结触发。
- `五金模切帧序号.Stop()` 仍是低层硬停的一部分，只由结束膜卷/回滚调用；界面不再提供“停止”按钮。
- 结束膜卷先暂停→等当前帧→检查未处理项→确认→停流程/发布器/写 0/清场；取消保持暂停。

### 2.5.1 帧缓冲内存预算与速率告警

- 每相机 `MaxPendingMegabytes`（0=未配置，范围 64~1024，建议线扫 512、尺寸 256）；相机队列有效预算合计 ≤3GB（总盘子 4GB，预留 1GB 给 EA/显示/拼接副本）。
- 线扫按预算换算帧数；尺寸三路取最小值共享，按三路队列合计字节判断；达到上限丢新帧（不分配帧号、不产生 Pending），并弹一次“帧缓冲已满”。
- 速率告警判据是“触发帧率 ÷ 视觉完成帧率”（30 秒窗口、每 5 秒评估、阈值 1.05、连续 2 次；回落 0.95），不是缓冲占比；暂停或心跳断链时抑制，改用“帧触发未停止”非模态提示。
- 仿真产能上限 1000 片/分；仿真顶部“停止/继续帧触发”只控制触发，不是进程暂停。
- 耗时图两条折线：端到端（入队→结算）与处理（视觉线程取图→结算），差值即 `alreadyDealGrabImage` 排队等待；三工位“单站能力”均按处理平均耗时计算，端到端含排队、不能折算能力。

### 2.6 帧号 0 的含义

0 表示"该工位尚未有产品"，不是合法帧号。发布与配对都以 `frameId > 0` 为前提：
`Abandon` 对 `<=0` 直接返回，`IsLive(工位, 帧号)` 里也不会出现 0（除非上层把 0 登记进来，见 §4.2 的现状说明）。

## 3. 线扫工位

### 3.1 帧队列

- 上线扫、下线扫各一条帧队列（各自的 `alreadyDealGrabImage`），队列本身带锁（`QueuePackage`）。
- 流程线程先 `semaphoreSlimCam.Wait(50)` 再检查队列非空、取队首（`Dequeue`）。信号量只作节拍提示，队列非空才是出队依据。
- 出队发生在处理开始时刻；出队之后即"已进入流程"，停机或异常都不回滚该帧，只能丢弃或判 NG。
- 队列长度 = 待处理积压量，不表示"处理中/已完成"。

### 3.2 上下线独立计数

上线、下线是两个完全独立的工位：各自维护自己的帧号，互不读取、互不校验。

```text
上线帧号 = 上一次上线帧号 + 1
下线帧号 = 上一次下线帧号 + 1
```

- 不再有"下线超前"判断，也不再有丢帧/钳位/`启动预热`/`单步恢复`/`线扫帧号错位` 告警。
- 产品还没进入视野时相机也可能先触发；这一帧照常分配帧号、进入流程，由 EA 流程按全黑图判 NG。
- 两路帧号可以相同：显示与排查必须用 `(工位, 帧号)`，不能只看帧号。
- 下线接受一帧后仍通过 `DownFrameAssigned` 给尺寸工位送产品令牌；这是尺寸与下线之间唯一的传递，
  与上线无关。

**换卷 / 复位**

- `Reset()` 把两个号各自归零，下一次触发都从 1 重新开始。
- 停机→启动不重置序号，因此这一段只在换卷、复位后生效。

### 3.3 处理与结果入队

```text
取队首(出队) → 裁图 → 极片EA → 缺陷判定 → OK/NG/待检
                                        │
                                        └─→ 对应结果队列：{FrameId, OK/NG/待检}
```

- 上线结论入 `UpResultChannel`，下线结论入 `DownResultChannel`，由 `EnqueueAppearanceResult(isUp, frameId, isNG)` 决定。
- 入队前两道闸门：`Project.Is_Run` 为真、`五金模切帧序号.IsLive(frameId, station)` 为真；任一不满足直接丢弃（停机已把点位写 0，旧代际的迟到结论不能覆盖它）。
- 入队完成即视觉侧结束，不等待 PLC。

**EA 图携带帧号（2026-11-27 修复）**

裁图流程创建 EA 图时写入 `image_ID = InfoImgInfo.image_ID`（当前裁图帧）。因此：

- 外观结论的帧号等于该片裁图帧号，`EnqueueAppearanceResult` 的代际校验通过；
  合片按到达顺序配对，统计键取上线帧号；
- 之前“EA 图 `image_ID=-1`、外观结果点位停在 3、合片 `-1==-1` 任意配对”的现象已消除；
- “首片NG”等异常分支同样带帧号，不再产生无结论的帧。

### 3.4 帧结算

结算口径是一帧一条结论，由 `FrameSettlement` 状态机保证：

- 帧号分配（`Register`）时 `Begin` 登记为 Open；每个 `(工位, 帧号)` 在每个代际内只能从 Open 迁移一次。
- 所有结论（正常 OK/NG/待检、异常补 NG、放弃补 NG）都走 `Server.SettleAndEnqueue`：先 `TryClaim`，成功才入队；
  后到的结论、异常、补值一律拒绝并记日志。
- 入队失败（结果队列满）时 `Reopen` 把认领回滚成 Open，避免守卫认为已结算、PLC 永远等不到结果。
- 代际随 `BumpGeneration` 一起清空，停机/换卷后的旧帧结算会被拒绝。
- 只有该工位的顺序结算线程可以写终态：线扫上下线 = EA 流程线程；尺寸 = 第一路（`occurrence == 0`）流程线程。
  其他线程只报告失败，不直接入队。

| 位置 | 结算方式 |
|---|---|
| EA 流程正常分支 | `ProductCallBackCraft` → `Server.ProcessEaImage` → `EnqueueAppearanceResult`；`ForceNg` 或判定 NG 都算 NG |
| EA 检测模块失败 | 流程层置 `Product极片EA.ForceNg`，照常回调，由 Server 统一按 NG 结算（不再回调空结果被当 OK） |
| EA 流程抛异常 | `catch` 释放未交付的 EA 图后调 `Abandon`，`OnFrameAbandoned` 认领 NG |
| Server 侧判定抛异常 | `SafeProcessEaImage` 用 `product.FrameId` 认领 NG，不再扫队列判重 |
| 裁图流程抛异常 | 不直接写结论：若尚未产出 EA 图，补一张 `NgType=1` 的 EA 标记，由 EA 线程按序判 NG |
| 尺寸流程抛异常 | 第一路直接 `Abandon`；另外两路只记日志，由第一路等齐超时统一补 NG（保证顺序） |
| 尺寸工位异常/早返回 | `ProcessSizeStation` 的 `catch` 与早返回由第一路认领 NG |
| `Abandon` 的落点 | `OnFrameAbandoned` → `SettleAndEnqueue(NG)`，认领失败说明已有结论，不再补 |

`Abandon` 只在顺序结算线程上调用，`station` 由 `CameraID == 0 ? 上线扫 : 下线扫` 判定（当前流程清单里 0/1 就是上线/下线）。
尺寸组的 TTL 清扫也由第一路入口执行，把第一路从未到齐的残留组按 NG 结算。

**EA 抓边失败（无料/全黑图）**

- 左侧、右侧、AT 三处涂层抓边以插件 `ExecuteObj()` 的原始返回值为准；`DetectEdgeValueAssign` 的返回值恒为 false，不能作判据。
- 任一处抓边失败：置 `Product极片EA.ForceNg`/`ForceNgReason`，关闭图像计时，回调 Server 后立即 `return`，
  不再执行涂布/边缘破损/AT漏金属检测（抓边失败后 ROI 与位置跟随都已不可信）。
- 这是“产品未进入视野”的正常相位，不调用 `AddStopAlarm`；`ForceNgReason` 会在 EA 窗口以红字显示。
- 该帧 PLC 回 NG、良率 NG 计数；在未新增缺陷类的前提下，缺陷分布/Pareto/累计 NG 类名/多次 NG 脉冲不增加。
  若运营需要在缺陷统计里看到“无料”，需另行新增 `DieCutDefectCatalog` 类名与工艺规则。

### 3.5 合片（只服务统计）

`thd_DataProcess` 每 70ms 调一次 `MergeOnce`，一个节拍最多合 5 片。**按到达顺序配对，不看帧号**：

| 条件 | 动作 |
|---|---|
| A 队首、B 队首都有 | 两张一起出队，合成一片，`DataStatistical` 记一片，缺陷分布取 A/B 中优先级最高的一项 |
| 任一队列为空 | 本轮结束 |

- 为什么不再按帧号配对：上下线是两个独立工位（§3.2），各自计数，帧号互不相关。
  按帧号相等配对会把不同片配成一对，且没有任何信号能发现。
- 代价：合片失去自检能力。只要两边各有一张就配对，配错了看不出来。因此把**两队列深度差**作为唯一
  的健康指标（状态板显示；差值持续扩大说明有一条线在丢帧）。
- `FrontSideCount/BackSideCount` 仍被 `StartRun` 读取，只在两者都为 0 时写一条提示日志，不参与配对。
- PLC 结果按线别各自发布，不依赖合片；合片只影响统计与界面。

### 3.6 运行态与代际

- `Generation` 只增：停机、换卷、复位各 +1，同时清空帧有效集，并调用 `FrameSettlement.NewGeneration()` 清空结算表。
- 写结果前校验 `Is_Run` 与 `IsLive(frameId, station)`，用来拦住"停机瞬间已出队、随后才判完"的迟到结果。
- `IsLive` 的语义是"本代际在该工位分配过该帧号"，不是"该帧尚未结算"；同号跨工位互不影响。
  结算状态由 `FrameSettlement` 单独维护：
  终态一旦写入就不再变回 Open，同一帧第二次结论会被拒绝。状态不随结果队列出队而丢失，
  因此"结论发布后再补一条"这条错位路径已被关闭。

### 3.7 两条线独立

上线与下线各有帧号、帧队列、结果队列、PLC 点位与发布通道，判定/发布异常不跨线传播。
两者之间没有任何帧号依赖；下线接受后通过 `DownFrameAssigned` 给尺寸送产品令牌，是尺寸与下线之间
唯一的传递。

## 4. 尺寸工位

### 4.1 没有帧队列

三台尺寸相机不建帧队列：触发经 50ms 去抖、按"组的相机集合"取号后直接进入各自流程，
合并槽承担三路缓冲与帧号校验两个职责。每台相机只判"本路尺寸项 + 缺陷"，不判工位 OK/NG。

### 4.2 按相机归组取号

```text
SizeFrameSequencer.Acquire(cameraKey)
  ├─ 从旧到新找第一个还缺这一路的组 → 并入并复用组帧号
  │     └─ 可选静默保护：组成员静默超过 MaxJoinIdleMilliseconds
  │           → 旧组按缺路封组，继续往新组找
  ├─ 没有可并入的组 → 开新组
  │     ├─ 真机：序号 +1
  │     └─ 仿真：NextFrameIdProvider()（产品令牌，空则返回 0）
  ├─ 组满 3 路立即封组
  └─ 取到的号 <= 0 → 返回 0，不开组
```

- 组的最大存活时间 `WindowMilliseconds` 启动时取配方 `SizeStationTimeout`，与合并槽等待同源（4.5）。
- 每路每片只占一个位置；同一路不会在同一组里出现两次。
- `LastWindowMissing` / `OpenGroupCount` 只用于界面/仿真显示，不发告警。
- `Acquire()` 返回 0 表示"没有可用产品号"；`五金模切SizeParam.TryAssignFrameId` 判 0 后直接丢弃这一帧
  （不写 `image_ID`、不登记、不写结果）。
- 已知边界：序号器只靠"相机名 + 到达顺序"归组，拿不到片身份。某一路整片丢帧（漏触发/无效图）时，
  该路下一片的帧会被当成迟到帧回填旧组，两片被拼成一组且帧号相同，下游无法发现。
  根治需要采集时间戳/触发序号/下线令牌；在此之前可用配方变量 `SizeGroupMaxJoinIdleMs`（0=关闭）做静默保护。

### 4.3 合并槽

```text
_sizePendingGroups: 帧号 → SizeStationGroup {
    FrameId        // 帧号（序列器已按组分配，这里作为组的键）
    Products       // 相机下标 → 单路产品，最多 3 个
    IsDefectNG     // 任一路检出缺陷
    CreatedAt      // 建组时刻
}
```

- 每个帧号各自成组，允许同时存在多个未凑齐的组；等待路晚到时，另外两路下一片的帧照常入组，不会被丢。
- 同一组内同一路再次到图：保留先入组的数据，并发 `尺寸重复帧` 告警。
- 三路齐时 Set `_sizeAllReadyEvent`；等待方（第一路）被唤醒。
- 组 10s 未凑齐时，在下一次入组时被 `RemoveStaleSizeGroups` 清掉并打 5s 废弃标记（等待方按配方超时后先结算）。

### 4.4 帧号与错配

- 序列器保证同一片三路同号；合并槽按帧号成组，不再以"同时只能有一组"为由拒收不同帧号的帧。
- 若出现同号但并非同一片的错配（整片丢帧回填），当前代码无法识别，见 4.2 的已知边界。
- 已按超时/异常结案的帧号会打废弃标记，迟到帧不再重新建组。
- 第一路从未到齐的残留组由第一路入口的 TTL 清扫按 NG 结算，不会留下没有结论的帧。
- 没有多数表决：错帧不参与合成，避免把不同产品的数据拼成同一片的结论。

### 4.5 等齐与结果入队

- 只有第一路（`occurrence == 0`）等齐，另两路只入组。三路都等时，同一个到齐信号只能唤醒一个等待者，另两路必然超时。
- `WaitForSizeGroup` 用"查是否到齐 → 等信号 → 再查"的循环，超时取配方 `SizeStationTimeout`（默认 1500ms）。
- 成功：`JudgeStationSize` 合算跨相机项、按名取回单路项，得出本片 `NG/待检/OK` → `EnqueueSizeResult(帧号, verdict)` → 写发送日志 → 记统计与片分布。
  组内任一路 `ForceNg`（流程层并行检测失败）也会判 NG；认领失败（已被别的路径结案）时不再重复记统计。
- 超时 / 组异常：本路标 NG、`AbandonSizeGroup`（移除残留组 + 打废弃标记）、入队一条 NG、补一行全 `-999` 的结果面板行、统计归入
  "等齐超时/组异常"。`AbandonSizeGroup` 之后由第一路统一认领，三路不会各补一条。
- 每路在 `finally` 里各自出图与写检测耗时，不依赖其它两路。
- 非等待路在组结论出来前就出图：单路项命中待检时本路截图进“待检”；跨相机项的待检标记由第一路（等待路）汇总，另两路截图可能仍在普通目录。这是既有出图时序限制，人工复检以第一路为准。
- 并行检测分支（`Parallel.Invoke`）失败时不再提前 `ProductCallBack`：只置失败标记，主流程末尾统一回调一次，
  由 `ForceNg` 判 NG。提前回调会把还没合并 `ngDefectResults` 的不完整数据判成结论，并在同一帧再回调一次。
- `ProcessSizeStation` 自身的 `catch`：第一路认领 NG；另外两路只记日志，由第一路等齐超时统一补 NG。

## 5. PLC 结果发布

### 5.1 点位与值

五金只有一台 PLC（`Server_五金模切PLC`，CIP 符号寻址），一张自己的点位表 `PLCAddress_五金模切`：

| 点位符号 | 含义 |
|---|---|
| `CCD_DATA_RD.LineScan_Up` | 上线扫结果 |
| `CCD_DATA_RD.LineScan_Down` | 下线扫结果 |
| `CCD_DATA_RD.Size` | 尺寸结果（三路共用） |
| `CCD_DATA_RD.CcdRunning` | 心跳 |
| `CCD_DATA_RD.LineScan_Up_NG_OverTimes` | 上线连续多次 NG |
| `CCD_DATA_RD.LineScan_Down_NG_OverTimes` | 下线连续多次 NG |
| `CCD_DATA_RD.Size_NG_OverTimes` | 尺寸连续多次 NG |

结果点位的值：`0 = 停止中`、`1 = OK`、`2 = NG`、`3 = 待检（人工复检）`。多次NG 与心跳是 0/1。

### 5.2 三条结果通道

| 通道 | 生产者 | 消费点位 |
|---|---|---|
| `UpResultChannel` | 上线外观流程（OK/NG/待检） | `LineScan_Up` |
| `DownResultChannel` | 下线外观流程（OK/NG/待检） | `LineScan_Down` |
| `SizeResultChannel` | 尺寸三路合并（OK/NG/待检） | `Size` |

- 每条通道一个独立队列与独立状态机，不是各开一条 socket：三条通道共用同一个 PLC 实例与同一条连接。
- 队列只取队首、写成功才移除；后一帧不能越过前一帧尚未发出的结论，否则 PLC 会把两片的结论错位。
- 队列满了拒绝新入队（不丢最老的一条，丢最老等于静默丢结论），并升 `PLC结果队列溢出_<通道名>` 告警。

### 5.3 发布器

`PlcResultPublisher` 是一个后台线程（`五金PLC结果发布`），20ms 轮询一次，`EnqueueResult` 后 `Notify` 可提前唤醒。

| 项 | 取值 |
|---|---|
| 单次判定上限 `MaxAttempts` | 3 |
| 失败后重试间隔 `RetryIntervalMs` | 300ms |
| 通道轮转 | 每轮把起点后移一位（`_cursor`），避免总某条通道抢先 |
| 3 次失败 | 该通道 `Pause()`，队首保留，升 `PLC发布暂停_<通道名>` 告警 |
| 恢复 | 告警窗的「重试」按钮 → `Resume()`，队首尝试次数归零，从队首继续 |

- 暂停只影响这一条通道，另外两条继续发。
- 最坏耗时：3 次写 × 300ms + 2 次间隔 × 300ms ≈ 1.5s。默认产能下会跨拍积压，
  这是通讯异常时的预期现象；恢复后发布器按队首顺序继续发送。
- 发布器不重放历史：失败只重试队首这一条。
- **结束排空模式**：`EnterDrainMode()` 先解除所有通道暂停；写失败不再 `RecordFailure/Pause/Alert`，
  首次失败即置 `_plcUnavailable`，后续快速丢弃队首（不再逐条等 300ms），保证 PLC 掉线时队列能归零。
  正常运行时仍保持上面的 3 次失败暂停与重试窗。
- 移除队首使用 `Complete(expectedItem)` 引用相等校验；即使期间通道被清空并换了新队首，也不会误删新项。
- `Stop()` 返回线程是否退出；停止超时后禁止启动第二条发布线程。

### 5.4 单次写入与超时

- 结果写走 `TryWriteWithoutAlarm`：返回真实成败，**不计入** `WriteFailCount`。停机报警的口径是"通讯链路坏了"，
  结果重试是业务策略，两者不共用计数。
- 失败后下一次写之前先 `ConnectClose()` 再写，让本次写在干净连接上发生（库会在写入时自动重连）。
- 连接时通过 `Connect(..., resultWriteTimeoutMs: 300)` 收紧两个库属性：

```text
ReceiveTimeOut = 300ms
ConnectTimeOut = max(300, 1000) = 1000ms
```

- 写入在 `PlcWriteLock` 内执行，与心跳、多次NG、复位写共用同一把锁，因此同一条连接上的报文不会交错。
- 一次结果写阻塞时，心跳最多被推迟这一次写的时长；心跳周期 1s，300ms 的写不会跨过两个心跳周期。
  但失败后的重连可能占锁约 1s（`ConnectTimeOut`），这一刻心跳会被推迟一拍。

### 5.5 "发送成功"的定义

PLC 协议没有消费回执。"成功"仅表示写入调用成功返回；"超时"表示写入在 300ms 内未返回。
"写入成功"不等于"PLC 已使用该结果"。

### 5.6 待检值 3（人工复检）

- 3 只表示“人工复检”，与 OK/NG 在**同一时机**写入：`SettleAndEnqueue` 认领成功后入队。
- 帧号分配阶段不再写 3：`FrameAssigned` 事件只用于登记结算守卫，不产生结果队列项。
- 结果出来前，点位保持上一片的结论；PLC 按帧触发使用结果，不依赖“等待中”状态。
- 外观工位判定顺序：先看是否命中缺陷检测公式（条件2~4/有无检测）；命中就跳过待检，是否 NG 只由剔片决定；不命中且待检规则已启用并命中待检公式时判待检；都不命中判 OK。配方里没有该分类的仍按 NG 兜底；条件1（缺陷数量）只影响最终 NG，不参与待检判断。待检按上下线扫分别计数/发脉冲，合片后按类名去重累计。
- “待检缺陷”页的行集始终跟随“缺陷检测”：加载及缺陷项增删/排序时同步补齐、移除；补行只复制名称/描述，待检公式留空、默认不启用，由工艺配置互补区间；待检判定不使用条件1（膜区数量）。
- 尺寸工位判定顺序：先看测量值是否落在标准范围（标准值±上下公差）内，在范围内判 OK；超出标准范围时，若该尺寸项在“尺寸测量”表中勾选“待检”则判待检，未勾选判 NG；计算失败没有有效测量值，即使勾选也判 NG。等齐超时/异常/放弃同样补 NG。剔片开关不参与尺寸判定。
- 待检不打断连续NG：外观与尺寸的待检帧都不增不清该项的连续NG计数，连续NG可以跨过待检帧继续累计。
- 同一帧每个工位仍只有一条终态：`TryClaim` 先到者赢，待检同样不可被后到的 OK/NG 覆盖。
- 统计：尺寸工位是最后一道、产品必经，生产总片数由尺寸结算出口显式累计（每片一次，总数 = OK + NG + 待检，良率分母为 `OK + NG`）；异常/超时/清扫/排空补 NG 全部计入 NG。缺陷工位统计仍按外观自己的口径。右侧不再显示片级“待检数”；缺陷工位保留三个待检事件行（缺陷待检数/连续缺陷待检数/累计缺陷待检数，口径是命中/触发次数，占比显示“—”），尺寸工位不再统计、显示待检事件行。
- 保存前校验：待检缺陷公式必须能覆盖到缺陷公式之外（完全相同或被完全覆盖会拦截保存），冲突时列出具体行；尺寸待检不再做区间校验。
- NG 抑制：整片 NG 时该片待检不计数、不走连续阈值、不发多次NG脉冲；缺陷连续待检在 NG/OK 片清零，缺陷累计待检不变。补 NG 的异常/早退路径同样重置缺陷连续待检。
- 待检不计连续 NG、累计 NG 与缺陷分布；待检图存到“待检”子目录且始终保存。缺陷连续待检的报警/停机勾选生效；缺陷累计待检与累计NG一致，两个勾选都未选时该项不监视（不计数、不写日志）；连续NG的报警/停机勾选在五金仍只发脉冲（已知差异）。尺寸待检不再有连续/累计阈值与报警。
- 软件不记录人工复检结果，也不做复检回写。

### 5.7 队列深度

- PLC 侧是标量点位，只能读当前值，队列不能无限增长。
- 容量是常量 64；`RejectedCount` 记录因满被拒的条数，持续增长说明发布吞吐跟不上视觉产出。
- 界面读 `Count/Capacity`、`IsPaused`、`RejectedCount`、队首帧号/值/尝试次数、最近完成帧号。

### 5.8 开始、暂停、继续、结束膜卷

| 动作 | 顺序 |
|---|---|
| 开始膜卷 | 校验配方/膜卷 → 建路径 → 清场（`Data.Init`/`INIProduct`/清结果/尺寸/写 0/统计快照） → 启动发布器 + 7 条流程 → 校验全部线程 |
| 暂停 | 仿真冻结编排器 → 打开帧准入上限 → `Suspend` 全部流程；**不清队列、不写 0、不停发布器、不 bump 代际** |
| 继续 | 解除帧准入上限 → `Resume` 全部流程 → 仿真恢复并顺延在途送达 |
| 结束膜卷 | 自动暂停 → 关闭帧触发 → 在途确认 → `Stopping` 后台排空（恢复流程 → 静默复检 → 发布器排空模式） → 停流程/停发布器/写 0 → `INIProduct` → 清结果/尺寸/合片 → 排空 `DataSave` → `Is_MojuanStart=false` |
| 全部中断 | `Stopping` 下置取消位，后台循环退出后直接 `StopAndClear`，剩余队列随清场丢弃 |
| 低层 `StopRun` | 停流程 → 停发布器 → 写 0 → `INIProduct` → 清结果队列/尺寸组；只由结束膜卷/回滚调用 |

- 暂停期间发布器继续工作：队列里的结论按 FIFO 发出，PLC 不需要知道视觉已暂停。
- 结束膜卷先关帧入口，再排空；排空阶段发布器切到排空模式，PLC 掉线也不会卡住结束。
- 结束膜卷先停发布器再写 0；未发布结论清空，避免 0 之后补出旧值。
- 心跳不随暂停/结束停止：它只表达"通讯是活的"。
- **开始/结束都会清空三条结果队列**（与旧版换卷不清结果队列不同），这是总开关语义的要求。

### 5.9 心跳与多次NG

| 信号 | 触发 | 值 | 复位 |
|---|---|---|---|
| 心跳 | 通讯线程每 1s 翻转 | 0/1 | — |
| 上线多次NG | 某缺陷项连续 NG 达工艺阈值 | 1 | 2s 后置 0 |
| 下线多次NG | 同上，与上线各自计数 | 1 | 2s 后置 0 |
| 尺寸多次NG | 尺寸项连续 NG 达阈值 | 1 | 2s 后置 0 |

- 心跳只在 `InitState` 为真时翻转，断线期间相位不空转。
- `ResetOnConnectEdge`：PLC 从"未连接"变"已连接"的瞬间把三路结果写 0（软件重启后 PLC 里可能留着上一片的 1/2/3）。
- 心跳与多次NG 走 `Write`（会计入 `WriteFailCount`），与结果写的计数口径不同。

### 5.10 与视觉的时序关系

- 硬约束只有一条：`发布(帧N)` 必然晚于 `判定结束(帧N)`。
- 实际时延 = 该结论在队列里的排队时间，由"视觉产出速率 vs 发布速率"决定。
- 稳态下发布只是一次短整型写入，通常远小于一个产品节拍；观感上"落后一拍"，但不是固定值。
- 真正的约束是**顺序**和**不覆盖**，不是固定延迟。

## 6. 状态归属与并发

| 数据 | 写者 | 读者 | 同步方式 |
|---|---|---|---|
| 帧队列 | 相机回调线程 | 流程线程 | `QueuePackage` 内锁；单消费者 |
| 尺寸合并槽 | 三路流程 | 第一路（等待方） | `SizeSyncLock` 一把锁 |
| 结果队列 | 视觉线程（OK/NG/待检）、异常/放弃路径（补 NG） | 发布器 | `PlcResultChannel` 内锁，FIFO |
| 代际号 / 帧有效集 | 停机/换卷/复位（+1）、帧号分配（登记） | 全链路 | `_genSync` 一把锁 |
| PLC 点位 | 结果=发布器线程；心跳/多次NG/复位=通讯线程 | PLC | `PlcWriteLock` 一把锁 |
| 帧号 | 相机回调线程（分配） | 全链路 | 序号器内锁 |

三条实际约束：

1. **相机回调线程与视觉线程上不出现 PLC 写**：它们只入队，写动作在发布器线程或通讯线程上发生。
2. **同一条连接上的写串行**：结果写由单个发布线程发起，心跳/多次NG/复位由通讯线程发起，两类线程共用一把 `PlcWriteLock`。
   不按点位拆锁——串行即天然互斥。
3. **结果写不吃停机报警计数**：走 `TryWriteWithoutAlarm`；心跳/多次NG/复位仍走 `Write` 并计入 `WriteFailCount`（与激光一致的既有口径）。

## 7. 仿真

### 7.1 触发编排

- 参数在 `SimulationConfig`（`ZSystemConfigurationFile/SimulationParam.json`，缺省值时用内置默认）。
- 产能 `CapacityPerMinute`（默认 `SimulationConfig.DefaultCapacityPerMinute`）决定节拍：
  `interval = 60000 / 产能`，非法值回退 200ms。
- 界面点击“应用”后 `SimulationRuntime.SetCapacity` 立即生效并写回 `SimulationParam.json`；
  下次启动由 `SimulationConfig.Load` 读回。保存失败只记告警，内存中的新产能仍然生效。
- 触发偏移 `TriggerOffsetMs` 按**相机名**配置（不按相机 ID：实测 ID 是 1/2/8/9/10，顺序不等于工位）：

| 相机 | 偏移 |
|---|---|
| 上线扫 | 0 |
| 下线扫 | 0 |
| 左上 / 左下 / 右下（尺寸三路） | 10000ms |

- 上下线扫是两个独立工位，默认同拍触发；偏移只表达相位差，不再用来制造先后顺序。
- 旧配置文件里恰好等于历史默认 500 的下线扫偏移会在仿真启动时归一化为 0 并记录提示；
  自定义非 0 值保留，允许现场有意测试不同触发相位。
- 未配置偏移的相机按 0 放行并写一条 Warning 记录（静默 0 会让"漏配"表现成"所有工位同刻出图"）。
- 非尺寸相机按共同纪元排定时：`epoch + k*interval + offset`，到期即 `Set` 该路信号，再自排下一拍（偏移可大于节拍）。
- 尺寸三路**不排周期定时器**：排了会按节拍空转，产生没有产品的空帧。

### 7.2 产品令牌

```text
下线接受一帧(frameId)
    → Orchestrator.EnqueueDownProduct(frameId)
    → 登记"在途"：DueAt = now + 尺寸偏移(10000ms)
    → 到期 OnDelivery：令牌入队，并逐个 Set 三路尺寸信号
    → 尺寸第一路触发时 TakeSizeFrameId() 取走令牌当组帧号
```

- 因此仿真里尺寸帧号取自"更早下线的那一片"，落后片数 = 尺寸延时 / 节拍；
  与上线帧号没有任何比较关系（上下线独立）。
- 令牌空时 `TakeSizeFrameId` 返回 0（下线还没有可送达的令牌），见 §4.2 的现状说明。
- 换卷/复位时 `OnProductsCleared` → `ClearProducts()` 丢弃在途产品，避免换卷前那几片被当成新片送进尺寸。

### 7.3 状态上报

仿真界面读 `Runtime.StationStateProvider`（`SimBootstrap.Build五金StationStates`）：三行 = 上线扫 / 下线扫 / 尺寸工位，
每行给帧号、上下线各自帧队列的当前排队数（alreadyDealGrabImage；尺寸工位无帧队列显示“—”）、
阶段说明（上下线各自自增 / 上组缺帧）、结果队列深度与容量、队列状态（空闲/发送中/已暂停）、
队首帧号与尝试次数、最近完成帧号。只读快照，不做处置。

仿真界面另读 `Runtime.TimingProvider`（`SimBootstrap.Build五金TimingStates`）：同样三行顺序，
给每工位最近 100 帧的视觉耗时（帧号 + 毫秒、当前/平均/最大/样本数、产能片/秒）。计时起点是
`五金模切帧序号.Register`，终点是 `SettleAndEnqueue` 认领成功，不含结果入队与 PLC 发送。
真机 `五金模切帧计时.Enabled=false`，不采样。

仿真窗体布局：左列三行依次是上线扫 / 下线扫 / 尺寸工位的耗时折线图；右列同样三行，
每行一个工位及其 PLC 发送队列（工位在左、PLC 在右），与左列逐行对应；底部保留运行记录状态行。
产能显示按“产品片数/秒”展示：“实际吞吐”是最近 10 秒滚动窗口内的
`完成帧数 / 窗口时长`；启动阶段按已统计时长折算，暂停、停触发、故障等没有完成帧的空洞
在窗口滑过后自然排除，恢复后最多一个窗口即回到真实节拍，不会永久压低数值；不是单片耗时，
也不是仿真配置产能。三工位同时展示“单站能力”= `1000 / 处理平均耗时`
（处理耗时从视觉线程取图到结算，不含帧队列排队），表示工位自身能力上限，
与受上游供料节拍限制的“实际吞吐”并列显示，两者数值不同属正常。
折线图 X 轴为帧序号、Y 轴为耗时(ms)；每个点按该帧结论着色：OK 绿、NG 红、待检黄。

### 7.4 启停

- 仿真产图条件：`Project.Is_Run && !SimulationRuntime.TriggerPaused`（激光仍只有 `Is_Run`）。
- 五金自动模式**不再在 `Shown` 自动开跑**：进入主界面为 Idle，操作员必须先点【开始膜卷】。
- 暂停冻结仿真编排器（不读本地图片、不送达在途产品）；继续时顺延在途送达并重排节拍。
- 顶部“PLC断开连接”切换 `PLCCommunicationBase.SimulationLinkDown`：断开后心跳点立即置灰、
  服务端不再收到客户端报文；结果写连续 3 次失败，发布器暂停通道，结果队列只增不减。
  再次点击“重新连接”清除断链位、恢复结果通道并唤醒发布器、关闭暂停告警。
  开始膜卷、换卷在运行宿主入口显式恢复仿真 PLC 链路（回滚沿用换卷入口的恢复），
  不依赖结果发布器是否重启；只有暂停/继续不会自动恢复。
  断链位只在仿真中由按钮设置，真机始终为 false。
- 激光保持原有启停逻辑。

## 8. 界面

### 8.1 主界面（`UC_五金模切`）

- 左侧相机页签「线扫」（模切主/从 × 大图/EA，2×2）与「尺寸」（尺寸1/2/3，2×2 第四格留空）。
- 工具栏：五金启动键改文字“继续/暂停”且始终显示；开始/结束膜卷为总开关；上一片/下一片仅仿真暂停可用；
  CCD 软件复位、清除纠偏数据在五金隐藏（激光保留）。
- 底部状态栏：五金显示 空闲 / 暂停 / 运行 / 停止中 / 故障 五态 chip（图标+状态色+Tooltip，停止中带进度动画），状态来自 `MetalRunController.State`。
- 右侧数据区可折叠，六个页签：良率统计 / 缺陷过程数据 / 极片过程数据 / 曲线图 / 缺陷图片 / 日志。
- 日志页是 `UC_Message`（消费 `MessageNotify` 队列，折叠或不在该页时暂停刷新）。
- 刷新有闸门：数据区展开且页签为当前页才写界面，其余情况只排空队列。

### 8.2 告警窗（`Form_五金告警`）

- 非模态、不置顶，同一 key 同时只开一个窗；重复触发把已有窗口提到前面。
  不置顶是为了让告警不挡住主界面的“结束膜卷”等操作。
- 「知道了」只是关闭；只有「重试」会执行恢复动作（发布通道的 `Resume()`），两者语义不同。
  按钮用流式布局，DPI 缩放或窗口变窄时不会被裁掉。
- 结果队列溢出按通道只提示一次，成功入队、换卷、结束排空、重新连接时清除并关闭窗口，
  避免队列满时每帧弹窗刷屏。
- 开始膜卷、换卷、结束膜卷会调用 `Form_五金告警.CloseAll()` 关闭所有告警窗。
- 告警点分布在相机回调线程、视觉线程、发布器线程，统一由 `OnAlertRaised` 转投到 UI 线程。

## 9. 时序图

### 9.1 线扫正常帧

```mermaid
sequenceDiagram
    autonumber
    participant PLC as PLC
    participant Cam as 线扫相机
    participant CB as 图像回调
    participant Q as 帧队列
    participant V as 视觉流程
    participant R as 结果队列
    participant P as 发布器

    PLC->>Cam: 硬触发
    Cam->>CB: 图像入 QueueGrabImage
    CB->>CB: 去抖 + 取号 + Register
    Note over CB: 帧号在此分配（不是触发时刻）；只登记结算守卫，不写结果
    CB->>Q: 入队(帧号 N)
    Q->>V: 取队首(出队)
    Note over V: 出队即进入流程，不可回滚
    V->>V: 裁图 → EA → 缺陷判定
    V->>R: Result(N, OK/NG/待检)
    P->>R: 取队首(不移除)
    P->>PLC: 写点位(≤300ms)
    alt 写成功
        P->>R: 移除队首
    else 失败
        P->>P: 300ms 后重试(最多 3 次)
    end
```

### 9.2 上下线独立触发

```mermaid
sequenceDiagram
    autonumber
    participant U as 上线扫相机
    participant D as 下线扫相机
    participant Seq as LineScanFrameSequencer

    Note over Seq: 上线已发 130，下线已发 126；两个计数器互不读取
    U->>Seq: NextUp → 131
    D->>Seq: NextDown → 127
    Note over Seq: 同拍或不同拍都可以；两路帧号可以相同，不是错误
    Note over Seq: 下线号不再与上线号比较，也不丢帧/钳位
```

### 9.3 下线黑图帧（正常 NG）

```mermaid
sequenceDiagram
    autonumber
    participant Cam as 下线扫相机
    participant Seq as LineScanFrameSequencer
    participant V as 下线视觉流程
    participant R as 结果队列

    Cam->>Seq: NextDown → 127
    Seq-->>V: 帧号 127 入队
    Note over V: 产品未进入视野，全黑图
    V->>V: 左右涂层抓边 ExecuteObj() 失败 → ForceNg
    V->>R: Result(127, NG)
    Note over V: 短路，不跑涂布/破损/AT漏金属；不触发停机报警
```

### 9.4 尺寸组窗口与合并

```mermaid
sequenceDiagram
    autonumber
    participant C1 as 尺寸1（等待方）
    participant C2 as 尺寸2
    participant C3 as 尺寸3
    participant W as 组窗口/合并槽
    participant R as 尺寸结果队列
    participant P as 发布器
    participant PLC as PLC

    C1->>W: Acquire → 开窗取号 X
    Note over C1,R: 帧号分配只登记结算守卫，三路都不写结果
    C2->>W: 同窗口 → 帧号 X
    C3->>W: 同窗口 → 帧号 X
    C1->>W: 单路判定后入组
    C2->>W: 单路判定后入组
    C3->>W: 单路判定后入组（三路齐，Set 到齐信号）
    alt 三路齐
        C1->>C1: WaitForSizeGroup 成功 → 合算跨相机项 → NG/待检/OK
        C1->>R: Result(X, OK/NG/待检)
    else 超时/组异常
        C1->>W: AbandonSizeGroup(X)（打 5s 废弃标记）
        C1->>R: Result(X, NG)
    end
    P->>R: 取队首
    P->>PLC: 写 Size 点位
```

### 9.5 发布重试与暂停

```mermaid
sequenceDiagram
    autonumber
    participant V as 视觉流程
    participant Q as 结果队列
    participant S as 发布器线程
    participant PLC as PLC
    participant UI as 告警窗

    V->>Q: 入队{帧号, 值}
    loop 第 1..3 次
        S->>Q: TryPeek(不移除)
        S->>PLC: 写入(≤300ms)
        alt 成功
            S->>Q: Complete() 移除队首
        else 失败
            S->>Q: RecordFailure()
            Note over S: 等 300ms 再试
        end
    end
    S->>Q: 第 3 次失败 → Pause()（队首保留）
    S->>UI: 非模态告警（带「重试」）
    Note over V,Q: 视觉继续入队，另外两条通道继续发
    UI->>Q: 点「重试」→ Resume()，尝试次数归零
```

### 9.6 仿真节拍

默认产能见 `SimulationConfig.DefaultCapacityPerMinute`（节拍 = 60000 / 该值）、
上下线同拍触发（偏移 0，两个独立工位）、尺寸延时 10000ms：

```mermaid
gantt
    title 单产品仿真时序（默认参数）
    dateFormat X
    axisFormat %L ms
    section 线扫
    上线扫触发         :a1, 0, 120
    下线扫触发         :a2, 0, 120
    线扫判定（两路各自）:c1, 120, 1400
    section 输送
    下线接受→登记在途   :b1, 120, 170
    在途输送 10000ms    :b2, 170, 10170
    section 尺寸
    尺寸1/2/3 触发      :b3, 10170, 10290
    尺寸判定与合并       :c2, 10290, 11070
```

## 10. 关键实现位置

| 内容 | 位置 |
|---|---|
| 图像回调与帧队列 | `src/frame/Frame_Core/流程汇总文件/业务参数类/BaseProParam.cs` |
| 线扫/尺寸序号器、去抖、代际、Abandon | `src/frame/Frame_Core/流程汇总文件/业务参数类/五金模切帧序号.cs`、`五金模切帧序号_线扫.cs` |
| 三工位视觉耗时统计 | `src/frame/Frame_Core/流程汇总文件/业务参数类/五金模切帧计时.cs` |
| 仿真耗时折线图 | `src/frame/Frame_Simulation/View/SimTimingChart.cs`、`Form_Simulation.cs` |
| EA 抓边失败置 NG | `src/frame/Frame_Core/流程汇总文件/业务类/五金模切ProDevice.流程内容.cs`（`RunEaProcess`） |
| 五金相机参数（取号入口） | `src/frame/Frame_Core/流程汇总文件/业务参数类/五金模切参数.cs` |
| 五金流程（裁图 / EA / 尺寸） | `src/frame/Frame_Core/流程汇总文件/业务类/五金模切ProDevice.流程内容.cs` |
| 运行状态机、宿主端口、按钮矩阵、结果通道/发布器 | `src/frame/Frame_MetalRun/` |
| 运行宿主（开始/暂停/继续/结束/单步） | `src/frame/Mef_VisionFrame/项目五金模切/Server/Server_五金模切.运行宿主.cs` |
| 五态状态栏 chip（含停止进度） | `src/frame/Mef_VisionFrame/项目工厂/View/RunStateChip.cs`、`UC_StateView.cs`、`Form_Main.cs` |
| 暂停/单步原语 | `src/frame/Frame_Core/Process/ProcessServices.cs`、`src/frame/Frame_Simulation/Capture/SimCamera.cs` |
| 帧准入/暂停上限 | `src/frame/Frame_Core/流程汇总文件/业务参数类/五金模切帧序号.cs`（`五金模切帧门控`）、`BaseProParam.cs` |
| 结果队列与三条通道 | `src/frame/Frame_MetalRun/PlcResultChannel.cs`；`Server_五金模切.结果队列.cs` 保留三通道实例 |
| 发布器 | `src/frame/Frame_MetalRun/PlcResultPublisher.cs`；`Server_五金模切.结果发布.cs` 负责接线 |
| 待检、放弃补值、告警转投 | `src/frame/Mef_VisionFrame/项目五金模切/Server/Server_五金模切.PLC结果.cs` |
| 结果值、心跳、多次NG、写锁 | `src/frame/Mef_VisionFrame/项目五金模切/Server/Server_五金模切.工位信号.cs` |
| 尺寸工位合并与判定 | `src/frame/Mef_VisionFrame/项目五金模切/Server/Server_五金模切.尺寸工位.cs` |
| 合片与统计 | `src/frame/Mef_VisionFrame/项目五金模切/Server/Server_五金模切.cs` |
| PLC 连接、写入、超时 | `src/frame/Frame_Core/模块/外设部分/PLCCommunicationBase.cs`、`PlcChannel.cs` |
| 五金点位表 | `src/frame/Frame_Core/模块/外设部分/五金模切/Model/PLCAddress_五金模切.cs` |
| 仿真编排、令牌、配置 | `src/frame/Frame_Simulation/Capture/SimTriggerOrchestrator.cs`、`Config/SimulationConfig.cs` |
| 仿真接入与状态上报 | `src/frame/Mef_VisionFrame/Simulation/SimBootstrap.cs` |
| 界面与告警窗 | `src/frame/Mef_VisionFrame/项目五金模切/View/UC_五金模切.cs`、`Form_五金告警.cs` |
