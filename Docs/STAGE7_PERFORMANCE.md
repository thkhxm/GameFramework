# 阶段 7/8：Jobs/Burst 性能层与 Entities 默认关闭治理

## 1. 交付结论

阶段 7 默认性能实现为 `JobsBurstPerformanceService`，在既有
`SimulationCommandBatch`、`SimulationSnapshot`、`IPerformanceService` 边界内完成命令处理、
快照构建和 `EntityId` 排序。HotUpdate 只交换普通托管 DTO，不持有 Job、原生容器或 Unity
数学类型。

阶段 8 只交付默认关闭的程序集治理边界，不安装 `com.unity.entities`，不包含 Entities
功能实现，也不表示项目已经满足启用条件。当前可运行路径始终是 Jobs/Burst，必要时可退回
现有 `ManagedPerformanceService`。

## 2. 已核对版本与官方资料

| 项目 | 项目实际版本 | 核对位置 | 结论 |
|---|---:|---|---|
| Unity | `6000.5.10f1` | `ProjectSettings/ProjectVersion.txt` | 阶段基线 |
| Burst | `1.8.30` | `Packages/packages-lock.json` 与官方包 `package.json` | 默认启用 |
| Collections | `6.5.0` | `Packages/packages-lock.json` 与 Unity 6.5 内置官方包 `package.json` | 提供 Native 容器 |
| Test Framework | `1.7.0` | `Packages/manifest.json` | EditMode/PlayMode |
| Memory Profiler | `1.1.12` | `Packages/packages-lock.json` 与包 `package.json` | Windows Player 三份真实 `.snap` 的采集与严格导入 |
| Profile Analyzer | `1.4.0` | `Packages/packages-lock.json` 与包 `package.json` | 从真实 `.raw` 生成 `.pdata` 并分析多帧 CPU/GC |
| A* Pathfinding Project Pro | 要求 `5.4.6`，资产缺失 | 框架指南与官方稳定版变更记录 | `availability=false` |
| Entities | 未安装、未解析 | `manifest.json` 与 `packages-lock.json` | 默认关闭 |

实施依据：

- [Burst 1.8 官方手册](https://docs.unity3d.com/Packages/com.unity.burst@1.8/manual/index.html)
- [Unity 6.5 C# Job System 手册](https://docs.unity3d.com/6000.5/Documentation/Manual/job-system.html)
- [Unity 6.5 Profiler 手册](https://docs.unity3d.com/6000.5/Documentation/Manual/Profiler.html)
- [Memory Profiler 1.1 官方手册](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/index.html)
- [Profile Analyzer 1.4.0 官方手册](https://docs.unity3d.com/Packages/com.unity.performance.profile-analyzer@1.4/manual/index.html)
- [A* Pathfinding Project 官方稳定版变更记录](https://arongranberg.com/astar/documentation/stable/changelog.html)

本仓库没有合法 A* Pro 文件，因此适配门禁不读取插件类型、不使用动态反射探测，也不会伪造
授权验证通过。

## 3. 程序集边界

| 程序集 | 职责 | 对外数据 |
|---|---|---|
| `TGF.Game.Performance.Contracts.AOT` | 网格、路径、流场、空间查询 DTO 与接口 | 纯 C# 数值、数组、UniTask、CancellationToken |
| `TGF.Game.Performance.Jobs.AOT` | Burst Job、Native 容器、调度与完成 | `SimulationSnapshot`、`SpatialQueryResult` |
| `TGF.Game.Performance.Pathfinding.AOT` | Grid A*、FlowField、商业插件门禁 | `PathResult`、`FlowFieldHandle`、`FlowFieldSample` |
| `TGF.Game.Performance.Entities.AOT` | 阶段 8 编译边界骨架 | 默认不参与编译 |

禁止从 Performance Contracts 的公共 API 暴露以下类型或命名空间：

- `Unity.Entities` 的 `Entity`、`World`、`EntityManager`；
- `Unity.Burst`、`Unity.Jobs`、`Unity.Collections`、`Unity.Mathematics`；
- `NativeArray`、`NativeList`、`NativeHashMap`、`NativeParallelHashMap`；
- `JobHandle`。

编辑器门禁同时检查源码、asmdef 依赖、已编译 DLL 引用和所有 AOT 公共签名。Cecil 扫描读取
真实 Player 程序集，源码别名或传递依赖不能绕过验证。

## 4. Jobs/Burst 默认服务

### 4.1 原生所有权

`JobsBurstPerformanceService.InitializeAsync` 创建三个 `Allocator.Persistent` 容器：

1. `NativeParallelHashMap<int, float2>`：实体位置；
2. `NativeList<NativeSimulationCommand>`：本帧命令；
3. `NativeList<NativeSimulationState>`：排序前后的连续快照。

所有容器均为私有字段，Job struct 也是私有嵌套类型。服务提供的
`JobsPerformanceDiagnostics` 只包含整数、布尔值和序列号，用于验证所有权，不泄漏原生对象。

### 4.2 调度与完成

```text
HotUpdate 普通命令
  -> Submit 克隆并排队
  -> Schedule 将命令复制到 Persistent NativeList
  -> ApplySimulationCommandsJob（Burst IJob）
  -> CopyHashMapToStatesJob（Burst IJobParallelFor）
  -> NativeSort 按 EntityId 排序
  -> Complete 后复制为 SimulationSnapshot
```

`Tick` 是 `Schedule + CompleteScheduledTick` 的同步门面；需要跨帧安排时，AOT 主循环可以显式
调用后两者。排序前必须完成命令 Job，发布前必须完成复制与排序 Job，因而上层永远读不到仍在
写入的 Native 内存。

### 4.3 Reset、取消与 Shutdown

- `Reset` 先完成已调度 Job，再丢弃其发布结果、清空队列和容器，并把序列恢复为零；
- `ShutdownAsync` 即使收到已取消令牌，也先完成并释放所有 Native 容器，再向调用方传播取消；
- `Dispose` 幂等，覆盖启动失败或调用方未执行正常 Shutdown 的释放路径；
- 空间查询把每次查询的 NativeArray 与 JobHandle 封装在内部操作对象中；调用方取消或服务释放时，
  必须先 `Complete`，再释放数组，最终移除活动操作记录。

Job System 不能中途强制终止已经进入工作线程的 Job。“取消”的正确含义是停止等待/停止发布，
同时仍完成底层 Job 以保证 Native 内存可安全释放，而不是遗留句柄或释放仍在使用的内存。

### 4.4 一万对象样例

固定工作负载使用种子 `20260827`，乱序提交至少 `10000` 个 `SetPosition` 命令：

- `X = EntityId % 100`；
- `Y = EntityId / 100`；
- 输出数量必须相等；
- 输出严格按 `EntityId` 递增；
- Jobs 快照 SHA-256 必须等于托管参考实现。

`BurstSpatialQueryService` 还对至少一万个点并行计算圆形半径候选，先按距离平方、再按
`EntityId` 排序，最后应用最大候选数量。相同输入必然得到相同顺序。

## 5. 寻路与流场

### 5.1 Grid A* 备选

- 代价 `0` 表示不可通行，其他字节值是进入单元格的相对代价；
- 四方向步长为 `10`，可选八方向对角步长为 `14`；
- 对角移动禁止穿过两个正交阻挡形成的墙角；
- 最小堆按总估价、启发值、网格索引依次打破平局，路径可重复；
- 每处理固定数量节点主动让出 PlayerLoop，并检查 `CancellationToken`；
- 取消抛出 `OperationCanceledException`，不会返回伪造的成功结果。

### 5.2 FlowField

FlowField 从共享目标反向计算积分代价，再为每个可达单元格选择使剩余代价下降的方向。一个
`FlowFieldHandle` 可供大量单位反复采样，业务层不复制整张场。

- 句柄在所有服务实例之间使用全局单调标识，避免把其他服务的句柄误认为本服务资源；
- `Release` 幂等，第一次返回 `true`，重复释放或跨服务句柄返回 `false`；
- 服务 `Dispose` 清空所有未释放场；
- 取消发生在句柄登记之前，不会增加 `ActiveFlowFieldCount`。

### 5.3 商业 A* 门禁

`AstarProAdapterGate` 固定报告：

- provider：`AstarPathfindingProjectPro`；
- requiredVersion：`5.4.6`；
- isAvailable：`false`；
- fallback：内置 Grid A* + FlowField。

后续只有在仓库外完成合法授权和对应版本兼容验证后，才能新增独立插件适配程序集。不得修改
当前门禁来掩盖插件缺失。

## 6. 阶段 8 默认关闭治理

`TGF.Game.Performance.Entities.AOT.asmdef` 仅受 `TGF_ENABLE_ENTITIES` define constraint 控制，
当前所有目标平台均不得配置该符号。骨架中的 `FunctionalImplementationAvailable=false` 明确说明
尚未实现功能。

启用 Entities 必须同时满足：

1. 用户提出明确业务需求；
2. Profiler 与阶段 7 报告证明 Jobs 优化后仍未达到预算；
3. 已确认 Unity 6.5 对应 Entities 官方包版本、平台兼容性和 HybridCLR 共存限制；
4. 已建立独立 ADR、专用 World 生命周期和目标平台 IL2CPP 测试；
5. HotUpdate 协议不变，Entities AOT 不进入 HybridCLR 程序集清单。

在满足前不得安装包、启用符号或声称 Entities 功能可用。关闭状态由以下证据共同保证：

- 包清单不存在 `com.unity.entities`；
- Standalone、Android、iOS、WebGL 均不存在 `TGF_ENABLE_ENTITIES`；
- Entities asmdef 具有唯一 define constraint；
- HotUpdate asmdef、源码和已编译 DLL 均不引用 Entities AOT；
- Jobs 默认服务与 `ManagedPerformanceService` 使用同一命令/快照协议并有一致性测试。

## 7. 基准、Profiler、Burst 与内存使用

### 7.1 可复现编辑器基准

菜单 `TGF Framework/示例与性能/运行一万对象基准` 或 CLI 方法
`TGF.Game.Editor.Stage7.Stage7BenchmarkRunner.RunForCli` 生成
`Logs/Stage7/benchmark-report.json`。报告包含固定种子、对象数、预热次数、每轮采样、两侧中位数、
快照哈希、包版本、Burst 开关和当前四十位 Git 修订号。生成报告前必须保持 Git 工作区干净；
最终目标 Player 指标必须与该基准来自同一修订号。

门禁不是硬编码“必须小于若干毫秒”的不稳定指标。它要求：

```text
Jobs 中位数 <= max(250 ms, 托管参考中位数 * 12)
```

该宽松门禁只捕获明显退化；最终帧预算必须由真实玩法、目标设备和 Development Player 数据决定。

### 7.2 Profiler 采样

1. 使用 Development Build，并启用 Autoconnect Profiler；正式数据不得只来自 Editor；
2. CPU Timeline 中确认 `ApplySimulationCommandsJob`、`CopyHashMapToStatesJob` 和排序 Job 出现在
   Worker Thread，检查主线程等待区间；
3. 比较固定对象数、固定帧数和相同设备的两次采样；
4. 用 Profile Analyzer 比较中位数、上四分位和最长帧，而不是只看单帧最小值；
5. 报告同时记录目标帧率、CPU 主线程/渲染线程预算、GC Alloc、最大对象数和查询数。

### 7.3 Burst 检查

- 静态门禁要求 Burst `1.8.30` 且 `BurstCompiler.IsEnabled=true`；
- 在 Burst Inspector 中确认两个 Job 的目标函数存在优化后本机代码；
- Development Player 同时保留安全检查样本，Release 性能样本再使用发布配置；
- 若 Job 只出现在主线程或没有 Burst 编译，先检查 asmdef 对 `Unity.Burst`、`Unity.Jobs`、
  `Unity.Collections` 的直接引用和 Console 的 Burst 编译错误。

### 7.4 内存与所有权

- Profiler Memory 模块观察 Native、GC Alloc 和峰值；
- 开发阶段启用 Native Leak Detection，退出 PlayMode 后不得出现 Persistent 分配泄漏；
- `Initialize` 后诊断容器数为 `3`，`Shutdown/Dispose` 后必须为 `0`；
- 取消空间查询后 `ActiveOperationCount` 必须为 `0`；
- 创建与释放 FlowField 前后 `ActiveFlowFieldCount` 必须回到原值；
- 已锁定 Unity 官方 Memory Profiler `1.1.12` 与 Profile Analyzer `1.4.0`；Windows 目标 Player
  验收必须归档真实 `.data/.raw`、`.pdata` 与名称、顺序均固定的三份 `.snap`，不得用 Editor、重复文件
  或占位文件替代；其他目标平台仍至少归档两份真实快照。

## 8. 指标记录模板

| 指标 | 场景输入 | 基线 | 目标设备结果 | 预算/结论 |
|---|---|---:|---:|---|
| 主线程 CPU 中位数 | 10000 实体，固定种子 | 待采样 | 待采样 | 项目预算决定 |
| Worker CPU 中位数 | 同上 | 待采样 | 待采样 | 项目预算决定 |
| 每帧 GC Alloc | 连续 300 帧 Tick | 待采样 | 待采样 | 稳态应接近 0 |
| Native 峰值 | 10000 实体 + 10000 点查询 | 待采样 | 待采样 | Shutdown 后归零 |
| A* 访问节点 | 固定网格、起终点 | 测试记录 | 待采样 | 确定性一致 |
| FlowField 创建耗时 | 固定网格、共享目标 | 待采样 | 待采样 | 按关卡预算 |

表中的“待采样”不是通过声明；只有目标设备报告补齐后才能用于 Entities 启用决策。

## 9. 自动验证入口

非 Unity 静态门禁：

```powershell
pwsh -File Tools/Stage7/Test-Stage7Static.ps1
```

Unity 静态门禁：

```text
TGF.Game.Editor.Stage7.Stage7StaticValidator.ValidateForCli
```

测试程序集：

- `TGF.Game.Tests.EditMode.Stage7`：所有权、Reset/Shutdown、10000 对象、托管 fallback、
  空间查询、A*、FlowField、取消、商业门禁、基准与 DLL 边界；
- `TGF.Game.Tests.PlayMode.Stage7`：跨帧调度、跨帧取消和大量单位共享 FlowField。

## 10. 失败诊断

| 现象 | 常见原因 | 处理 |
|---|---|---|
| Native 容器仍为 3 | 未执行 Shutdown/Dispose | 检查 Composition Root 退出路径和异常兜底 |
| Reset 后仍发布旧快照 | 未完成活动 Job 就清空 | 必须通过服务 Reset，不直接处理容器 |
| Job 安全检查报容器仍在使用 | 句柄未 Complete 即 Dispose | 检查异常与取消的 finally 释放链 |
| 快照哈希不一致 | 命令顺序或 EntityId 排序改变 | 对照托管参考和固定种子报告 |
| HotUpdate 门禁失败 | asmdef 传递引用或公共 DTO 泄漏原生类型 | 移回 AOT，实现普通 DTO 转换 |
| Burst 门禁失败 | Burst 被关闭、包版本漂移或 Job 编译错误 | 恢复锁定版本并查看 Burst Inspector/Console |
| A* 无路径 | 起终点阻挡、墙角或代价数据错误 | 检查 `GridMapData` 的零代价单元格和坐标范围 |
| FlowField 采样失败 | 句柄已释放、来自其他服务或坐标越界 | 重新创建并由拥有者统一释放 |
| Entities asmdef 参与编译 | 平台误加 `TGF_ENABLE_ENTITIES` | 移除符号；重新运行阶段7静态门禁 |

## 11. 验证证据

已形成以下可重复验收链：

- 非 Unity 静态门禁：`Tools/Stage7/Test-Stage7Static.ps1`；
- Unity 静态门禁：`Stage7StaticValidator.ValidateForCli`；
- Editor 一万对象基准：`Tools/Stage7/Invoke-Stage7EditorBenchmark.ps1`；
- 严格证据：`Artifacts/Stage7/Editor/performance-evidence.json`。

Editor 证据只用于确定性与明显退化门禁；Windows、Android、iOS 与 WebGL 的目标 Player 数据仍须
按 `Docs/PERFORMANCE_AOT.md` 归档真实原始文件，未取得时保持“未采样”而不声称通过。

### 11.1 Windows IL2CPP Player 采集闭环

Windows 的目标 Player 验收由 `Stage7PlayerCaptureController` 与
`Stage7PlayerEvidenceImporter` 组成。控制器只在 Windows Development Player 收到
`-tgfStage7Capture` 时创建，拒绝 Editor、其他平台、非 Development Build 或未声明
Autoconnect Profiler 的运行。它将：

1. 启动后先强制关闭并清空自动连接 Profiler 的日志目标，使预热和内存快照均不与二进制日志写入重叠；
2. 用真实 `JobsBurstPerformanceService` 连续执行固定一万对象工作负载，至少 300 帧预热后先采集
   稳态快照，再于下一帧启动 Profiler，并且只记录后续 300 个测量帧；
3. 对每个测量帧用 `Profiler.EmitFrameMetaData` 写入不可重复的采集身份与连续序号；导入端只接受
   同一身份的 `0..299` 原始帧索引连续区间，绝不以 `Time.frameCount` 推断 Profiler 帧；
4. 第 300 个测量帧完成后的下一帧停止二进制 Profiler 并清空日志目标；同时等待日志长度和最后写入
   时间至少跨五帧且持续一秒稳定，并固定其 SHA-256，之后才依次以 `.tmpsnap` 写入峰值、服务
   Shutdown 后的两份 `.snap`；Memory Profiler 完成回调只登记成功结果、回调 UTC 与当前 PlayerLoop
   序列，不在回调栈内晋升文件或切换阶段。主循环至少进入后续一个 PlayerLoop，才消费该结果、原子
   晋升 `.tmpsnap` 并完成阶段转换。峰值快照完成最终化后
   至少跨一个完整 PlayerLoop 才释放性能服务；Shutdown 完成后还必须同时跨至少 120 帧与 2.0 秒
   单调真实时间，才请求第三份快照。该防御性冷却不使用阻塞等待、强制 GC、删减 CaptureFlags 或拆分
   Player，避免 Unity 6000.5 原生 MemoryProfiler 在前一回调退场期间发生紧邻请求；请求前若 Player
   已连接 Editor 则直接失败，防止快照流向 Editor；
5. 为每份快照写入采集身份、构建配置、构建号和 Git 修订的 Memory Profiler 元数据；
6. Shutdown 后快照完成时重新核对二进制日志的长度与 SHA-256 均未漂移，把二者写入 Player 采集
   元数据；Player 完全退出后，进程外编排和 Unity 导入器还会各自重算一次，之后才写入实际设备、
   系统、Unity 版本、构建配置、Git 修订、帧范围和采集时间指标；
7. 成功时才写 `[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY]` 并退出。

每次进入 Unity 原生快照调用前，Player 都会把本轮 `captureId`、严格递增的 `sequence` 与开始时间
原子刷新到 `snapshot-progress.json`；回调成功只登记结果，至少到下一个 PlayerLoop 完成
`.tmpsnap` 原子晋升后才标记 `completed`。这与 Unity 官方 Memory Profiler 的异步完成回调范式保持
一致，并把回调处理限制为最小登记工作；它是证据链与生命周期隔离措施，不表示已经修复或规避
Unity 原生 Memory Profiler 的第三快照问题。

最终进度与 `capture-metadata.json` 均使用版本 4；两者共同记录峰值完成、服务关闭、第三次
请求的 UTC、Unity 帧、单调时间、配置阈值与实际沉降量。版本 4 继续固定记录采集模式、服务关闭次数、
关闭前后三个持久 Native 容器计数及 Dispose 完成时间，并新增三次回调接受数、三次主循环最终化数、
所有快照的最小最终化 PlayerLoop 延迟，以及最终快照的回调 UTC、回调序列、最终化序列和延迟差值。
正式采集必须是 `3/3`，每份快照的最终化至少延迟一个 PlayerLoop；最终进度必须与元数据中的最后一次
回调时间和序列完全一致。Unity 导入器和进程外门禁分别复算并拒绝缺失、逆序、延迟不足、计数不全、
容器未归零、诊断模式混入或两份文件不一致的证据。
进程外编排对单份快照执行 120 秒硬超时：总进程与首次观察后的快照时长均由单调秒表驱动，
`startedUtc` 只用于审计及首次观察时的已有耗时估算，系统时钟回拨不能延长门限。超时会终止 Player、保留部分文件并写入
`snapshot-timeout.json` 后失败；最终还必须证明序号 3、采集身份与完成元数据一致，绝不把部分
`.tmpsnap`、重复快照或其他轮次的文件当作性能证据。

看门狗通过兼容层读取进度 JSON：PowerShell 7.5 及以上显式保留 ISO 时间字符串，旧版 PowerShell 7
则直接识别自动转换后的 `DateTime`，避免把它再次转成本地显示文本后导致 `O` 格式校验失效并绕过
超时。非 Unity 门禁会启动父 PowerShell，再由父进程启动独立孙进程，并注入已超时的序号 3 进度；
它还用位于未来的 `startedUtc` 证明单调秒表仍会触发终止。测试要求在八秒内生成超时报告，随后
分别轮询确认父、孙 PID 都已退出，并在拒绝重解析点越界后清理
测试目录。只启动单一进程或仅检查根 PID 的静态字符串检查不能替代这项动态测试。

编辑器导入器严格锁定 `com.unity.memoryprofiler` `1.1.12` 与
`com.unity.performance.profile-analyzer` `1.4.0`。它反射调用固定版本的
`ProfilerDriver.LoadProfile`、`RawFrameDataView.GetFrameMetaData`、`ProfilerWindowInterface.PullFromProfiler`、
`ProfileData.Save`/`ProfileData.Load`、
`FileReader.Open`、`CachedSnapshot.PostProcess` 和 `AllMemorySummaryModelBuilder.Build`：任意方法、
字段、包版本、会话身份、线程数据、快照读取或帧范围不匹配都失败。Worker 指标只取 Job.Worker 中
`ApplySimulationCommandsJob` 与 `CopyHashMapToStatesJob` 两个必需 Stage7 Job 每帧耗时的最大值，
并在 JSON 中保留两个中位数分项；不会把整个 Job.Worker 根时间冒充工作负载时间。导入器绝不从文本日志、Editor 基准或
人工填写的数值推导目标 Player 指标。

本轮 Windows Development 工程验收基线在采样前固定如下。它只适用于本机 Windows 目标 Player，
不是其他平台的产品性能预算；执行入口允许以显式更严格参数覆盖，但禁止在结果失败后放宽。

| 指标 | 固定基线 |
|---|---:|
| 主线程中位数 | `<= 16.667 ms` |
| 渲染线程中位数 | `<= 16.667 ms` |
| Stage7 Worker 中位数 | `<= 4.0 ms` |
| 稳态 GC Alloc | `<= 1024 bytes/frame` |
| Native 峰值 | `<= 1500000000 bytes` |
| Shutdown 后 Native | `<= 1000000000 bytes` |

执行入口如下；未提供预算参数时使用上表基线：

```powershell
pwsh -File Tools/Stage7/Invoke-Stage7WindowsPlayerCapture.ps1 `
  -PlayerPath Builds/Development/Windows/TGFFramework.exe `
  -BuildProfile development-windows `
  -BuildReportPath Artifacts/BuildReports/development-windows.json
```

采集 Player 必须由构建入口在 `TGF_CONNECT_PROFILER=1` 时生成；该设置会让
`FrameworkBuildCommand` 添加 `BuildOptions.ConnectWithProfiler`。普通 Development Player 不满足
这一前置条件，不能把命令行参数本身当作已经连接 Profiler 的证明。编排会读取构建报告并严格要求
`profileId`、`connectWithProfiler=true`、`sourceRevision` 与当前 HEAD 相同，`buildNumber`、
`buildManifestSha256` 已存在，且报告中的
`actualOutputPath`（兼容现有 `outputPath`）精确等于传入 Player；字段缺失或任一身份不匹配即失败。

该编排不会传入 `-nographics`，以确保能分析真实 Render Thread；它只接受具备同名 `_Data` 目录的
Windows Player，采集文件必须新建于
`Artifacts/Stage7/Windows/<时间戳>/`，并生成 `.raw`、`.pdata`、三份 `.snap`、
`target-metrics.json`、`analysis-summary.json` 和最终 `performance-evidence.json`。没有由
实际 Player 生成的上述文件时，Windows 目标性能仍为“未采样”。

### 11.2 第三快照原生阻塞诊断矩阵

若正式 Windows Player 在第三份 `memory-after-shutdown.snap` 的 Unity 原生采集阶段无回调，必须先
用同一个干净修订构建出的 Player 执行隔离诊断：

```powershell
pwsh -File Tools/Stage7/Invoke-Stage7SnapshotDiagnosticMatrix.ps1 `
  -PlayerPath Builds/Development/Windows/TGFFramework.exe `
  -BuildReportPath Artifacts/BuildReports/development-windows.json
```

矩阵固定运行三个非正式模式；三个模式都会写诊断标记并被正式证据链拒绝：

- `production-baseline`：复现正式的“稳态、峰值、释放服务、关闭后”三快照组合，证明同一新 Player
  是否仍存在基线阻塞；
- `three-no-shutdown`：同进程、相同完整 CaptureFlags 连续采三份快照，但第三份前不释放阶段七性能服务；
- `single-after-shutdown`：同一工作负载和 Profiler 流程完成后先释放阶段七性能服务，只采关闭后一份快照。

脚本要求 Git 工作区干净，严格绑定当前提交、Windows64 IL2CPP BuildReport、Player 内嵌
BuildManifest 与 Profiler 构建标记，并在 `diagnostic-matrix.json` 记录启动程序、`UnityPlayer.dll`、
`GameAssembly.dll`、`global-metadata.dat`、内嵌清单、控制器源码和 BuildReport 的 SHA-256。三个模式
按轮次交错执行并各自固定重复三次，只有三次结果一致才允许分类；诊断成功只能写
`[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY]`；正式导入器、证据生成器与 Windows 编排均只接受
`captureMode=production`，因此诊断 `.snap`、原始 Profiler 或报告不能转成正式性能证据。

分类只用于定位后续修复方向：

- `baseline-not-reproduced`：新 Player 的基线没有复现，必须回到正式流程复验；
- `same-process-third-snapshot-stall`：基线阻塞，且不释放服务的连续第三次原生快照也阻塞；
- `shutdown-state-snapshot-stall`：释放性能服务后的快照阻塞；
- `combined-or-shared-snapshot-stall`：两条隔离路径均阻塞；
- `third-snapshot-shutdown-interaction-stall`：两个单因素隔离模式均完成，只有第三次调用与服务释放组合阻塞。

不得用提高超时、降低 CaptureFlags、删除第三份快照、复制旧快照或拆成多个 Player 进程来替代正式
同会话三快照契约。诊断矩阵本身也不是验收完成证据。
