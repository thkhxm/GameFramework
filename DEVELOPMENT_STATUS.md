# Unity 6.5 2D 游戏框架开发状态

更新时间：2026-08-28T17:31:25+08:00
任务结果：**未完成待续**

## 1. 项目目标与当前冻结任务

- 项目总目标保持不变：交付可打开、可维护、支持资源与代码热更新、跨平台构建、TGF 联网、测试和性能采样的 Unity `6000.5.10f1` 2D 框架。
- 项目总验收合同仍为 `A0`，来源为 `docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md` 的阶段 0–9、必交付文件和 25.1–25.5 验收清单；未通过项不得降低或删除。
- 当前 `TaskKey`：`Framework + Stage 7 schema 4 延迟最终化保留或回退 + A0 + Stage 7`。
- 当前唯一结果：处理 `9eafa31` 后未提交的 17 文件 Stage 7 schema 4 diff，给出保留或回退结论，并在保留时只执行一次对应 Windows Development IL2CPP Profiler Player 构建和一次既定三模式矩阵。
- 当前非目标：Android、WebGL、iOS、四平台、最终 CI、Entities 启用、第三方依赖变更、公共架构重构，以及新增 managed 状态、看门狗、冷却、诊断模式或矩阵。

### A0 验收项

| 编号 | 状态 | 验收项与证据边界 |
| --- | --- | --- |
| `AC-1` | 已验证 | 当前脏文件与上一任务交接逐字节一致，无用户或其他任务来源文件；完成只读最小性审查并给出保留或回退结论。 |
| `AC-2` | 待验证 | 若保留，只提交当前任务拥有的 17 个 schema 4 文件和本状态文件；提交必须明确真实 Player 待验证。 |
| `AC-3` | 待验证 | 只运行一次 `TGF_CONNECT_PROFILER=1` 的 `development-windows` IL2CPP Player 构建；BuildReport 必须绑定该提交、Unity `6000.5.10f1`、`Development`、`Il2Cpp`、`ConnectWithProfiler` 且 0 error。 |
| `AC-4` | 待验证 | 只运行一次 `Invoke-Stage7SnapshotDiagnosticMatrix.ps1` 默认三模式矩阵；记录三种模式及分类，不把诊断结果冒充正式性能证据。 |
| `AC-5` | 待验证 | 更新本文件为最终单一事实来源并形成可审计提交；若第三快照仍阻塞，登记 Unity 原生外部阻塞后立即收口。 |

停止条件：现有 diff 不适合采用时保留原状并请求用户决定；第三快照仍阻塞时不得继续增加内部机制或重复 IL2CPP 构建；任何新平台或新里程碑必须进入后续新任务。

## 2. Git、安全状态与保留结论

- 分支：`main`；直接使用主工作区，未创建或切换 worktree。
- 审查基线与安全回滚点：`9eafa314bf8174d66e787d86e16af9f421770fda`（`强化资源版本与发布制品闭包`）。
- 审查时工作树只有 13 个受跟踪 Stage 7 修改、4 个未跟踪代码/`.meta` 文件和本状态文件；没有额外脏文件。
- 13 个受跟踪文件的二进制 diff blob 为 `6dbc855843b2c27180d183f11cc9f5397b5d5daa`，与上一任务交接完全一致。
- 4 个未跟踪文件的 SHA-256 与交接完全一致：
  - `AssemblyInfo.cs`：`66C4B5CBB51A8DD3875E23FBF58EF80DD58FA4558DFE30018735D39FBE8600E0`
  - `AssemblyInfo.cs.meta`：`4A9429A953DFFC53EADE390CF4E48461ACC50F25A1C873F3796EFF58935EC333`
  - `Stage7SnapshotCompletionLatch.cs`：`73AEE67DA5378D13521EF73A1DB188D8D948BBCA95F9AA90A7DC852AA77FAE7B`
  - `Stage7SnapshotCompletionLatch.cs.meta`：`C8EBE8EC06E395A4628AD3459AE18C39A1AD421F627A7646A76FA62CCE70D0EF`
- 保留结论：**采用现有 17 文件 diff 作为直接对应 `same-process-third-snapshot-stall` 的最小诊断修复候选**。它不证明真实 Player 已修复，真实 Player 状态仍为待验证。

保留依据：

1. `OnSnapshotCompleted` 只通过线程安全闩锁登记不可变结果；文件校验、`.tmpsnap` 晋升、进度写入、阶段推进和退出均转移到后续 PlayerLoop。
2. 闩锁只接受首个当前请求回调，拒绝重复、过期和关闭后回调；完成结果至少跨一个 PlayerLoop 才可取得，退出与失败路径会幂等关闭并清理未最终化临时文件。
3. schema 4 的运行时字段、导入器、进程编排、证据生成器、看门狗、诊断矩阵和文档保持一致；schema 3 明确 fail-closed，旧证据不能冒充新证据。
4. 严格 Git、BuildReport、Player 内嵌 BuildManifest 和源码哈希绑定未削弱；三模式、每模式三次、CaptureFlags、冷却、看门狗和 CI 范围均未扩张。
5. 新增类型保持 `internal`，只向准确测试程序集开放；没有新增依赖、公共 API、配置、平台或持久状态机。
6. 项目锁定的 Memory Profiler 仍为 `1.1.12`；本地官方包实现同样在完成回调中只登记结果，并在后续协程帧处理快照文件，支持本次生命周期隔离方向。

## 3. 采用的 17 个文件

- `Assets/Game/AOT/Performance/Jobs/AssemblyInfo.cs`
- `Assets/Game/AOT/Performance/Jobs/AssemblyInfo.cs.meta`
- `Assets/Game/AOT/Performance/Jobs/Stage7PlayerCaptureController.cs`
- `Assets/Game/AOT/Performance/Jobs/Stage7SnapshotCompletionLatch.cs`
- `Assets/Game/AOT/Performance/Jobs/Stage7SnapshotCompletionLatch.cs.meta`
- `Assets/Game/Editor/Stage7/Stage7PlayerEvidenceImporter.cs`
- `Assets/Game/Tests/EditMode/Stage7/Stage7PerformanceEditModeTests.cs`
- `Docs/PERFORMANCE_AOT.md`
- `Docs/STAGE7_PERFORMANCE.md`
- `Tools/Stage7/Invoke-Stage7SnapshotDiagnosticMatrix.ps1`
- `Tools/Stage7/Invoke-Stage7WindowsPlayerCapture.ps1`
- `Tools/Stage7/New-Stage7PerformanceEvidence.ps1`
- `Tools/Stage7/Stage7Json.ps1`
- `Tools/Stage7/Stage7WindowsPlayerCaptureProcess.ps1`
- `Tools/Stage7/Test-Stage7CaptureCooldownEvidence.ps1`
- `Tools/Stage7/Test-Stage7WindowsPlayerCaptureContract.ps1`
- `Tools/Stage7/Test-Stage7WindowsPlayerCaptureWatchdog.ps1`

## 4. 复用的未漂移验证证据

| 状态 | 范围 | 证据与复用依据 |
| --- | --- | --- |
| 已验证 | schema 4 受影响 EditMode | `Artifacts/TestResults/stage7-schema4-editmode.xml`：22/22 通过，0 失败；日志为 `Logs/stage7-schema4-editmode.log`。所有 C# 输入均早于该证据且当前 diff/新文件哈希与交接一致。 |
| 已验证 | Stage 7 非 Unity 门禁 | `Test-Stage7Static.ps1`、Windows capture contract、watchdog、cooldown、resource state 均通过；当前 17 文件与交接逐字节一致。 |
| 已验证 | PowerShell 语法与 diff 格式 | `Tools` 下 56 个 PowerShell 文件语法解析通过；`git diff --check` 通过。 |
| 已验证 | 版本和官方接入基线 | Unity `6000.5.10f1`、Memory Profiler `1.1.12`、Burst `1.8.30`、Collections `6.5.0` 仍与项目清单、锁文件和已核验官方资料一致；本 diff 未改依赖或配置。 |
| 已验证 | `9eafa31` 原生故障复现 | 既有矩阵九轮均有效：`production-baseline` 0/3、`three-no-shutdown` 0/3、`single-after-shutdown` 3/3，分类 `same-process-third-snapshot-stall`。该证据只证明基线故障，不证明 schema 4 结果。 |

依据分层验证规则，上述代码、依赖、配置和脚本输入未变化的证据继续有效，本任务没有重复运行这些测试。真实 IL2CPP Player 与新矩阵不能复用，仍须各执行一次。

## 5. 当前待验证与项目级保留项

| 状态 | 项目 | 真实状态 |
| --- | --- | --- |
| 待验证 | schema 4 Windows Development IL2CPP Profiler Player | 只有静态和 EditMode 证据；必须从采用提交构建一次后才可验证。 |
| 阻塞 | Stage 7 正式 Windows 三快照性能证据 | `9eafa31` 上同一进程第三次完整 Memory Profiler 快照稳定无回调；Unity 公开 API 没有取消或清理挂起原生快照的接口。schema 4 是否改变该结果待新矩阵。 |
| 待验证 | 冻结 revision 的最终完整质量门 | 当前任务不实施；Stage 7 真实结果和其他项目级外部验收尚未闭包。 |
| 待验证 | Android、WebGL、iOS 基本构建与平台启动 | 必须进入后续新任务，本任务不实施。 |
| 阻塞 | iOS 最终构建与启动 | 当前 Windows 主机没有 macOS/Xcode、签名和真实 iOS 设备。 |
| 阻塞 | Android 发布签名与物理设备启动 | 缺少发布签名材料和已授权真实设备。 |
| 阻塞 | DOTween Pro、A* Pathfinding Project Pro | 授权资产未提供；现有 gate/fallback 不能冒充 Pro 资产编译与运行通过。 |
| 阻塞 | TGF 真实服务联调 | 缺少生产 HTTPS/WSS 地址、凭据和可用服务。 |
| 阻塞 | 真实 CI/发布环境 | 缺少 Git 远端 runner、发布 secrets、商店凭据及目标设备。 |

## 6. 治理账本与唯一下一动作

- 任务等级：`C2`。
- 累计活跃执行：约 15 分钟；未到 90 分钟检查点或 4 小时边界。
- 上下文压缩：0/2。
- 直接子代理：2/3，均已完成且只读，未写入共享来源。
  - `stage7_csharp_review`：已完成；结论保留，无阻塞问题。
  - `stage7_tools_review`：已完成；结论保留，无阻塞问题。
- 当前没有 Unity Editor、Player 构建或采集原子动作在运行。
- 唯一下一动作：精确暂存上述 17 个文件和本状态文件，核对无夹带后用中文提交，并明确真实 Player 待验证；随后只启动一次约定的 Player 构建。
