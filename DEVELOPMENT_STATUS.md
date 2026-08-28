# Unity 6.5 2D 游戏框架开发状态

更新时间：2026-08-28T19:16:23+08:00
任务结果：**Stage 7 Windows 正式性能验收被当前固定 Unity 引擎外部阻塞；本任务已按停止条件收口**

## 1. 项目目标与本任务结论

- 项目总目标保持不变：交付可打开、可维护、支持资源与代码热更新、跨平台构建、TGF 联网、测试和性能采样的 Unity `6000.5.10f1` 2D 框架。
- 项目总验收合同仍为 `A0`，来源为 `docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md` 的阶段 0–9、必交付文件和 25.1–25.5 验收清单；未通过项不得降低、替换或删除。
- 当前 `TaskKey`：`Framework + Stage 7 Windows 同进程三快照证据闭环 + A0 + Stage 7`。
- 本任务只处理 Windows Stage 7 同进程三快照证据，没有进入 Android、WebGL、iOS、四平台最终 CI 或其他里程碑。
- 最终结论：进度文件共享竞争已用最小读取侧修复消除；唯一正式矩阵的 9 轮证据全部有效，但 6 个同进程三快照运行均在第三张 Unity 原生 MemoryCapture 内无回调，3 个关闭后单快照对照全部完成。当前固定 Unity `6000.5.10f1` 没有公开取消、重置或恢复挂起快照的 API，因此 Stage 7 Windows 正式性能验收保持真实外部阻塞，不得冒充通过。

### A0 验收项

| 编号 | 状态 | 验收项与证据边界 |
| --- | --- | --- |
| `AC-1` | 已验证 | 从项目清单、锁文件、已安装官方包和官方资料核对 Unity `6000.5.10f1`、Memory Profiler `1.1.12`、PowerShell `7.6.4` 及环境恢复工具的准确版本、支持状态和 API 边界。 |
| `AC-2` | 已验证 | 只把看门狗读取 `snapshot-progress.json` 的共享标志改为 `ReadWrite | Delete`；Player/C#、schema 4、写端 `File.Replace`、CaptureFlags 和验收语义未变。直接合约与看门狗原子替换回归通过。 |
| `AC-3` | 已验证 | 唯一正式 Windows Development IL2CPP Profiler Player 构建成功并绑定实施提交 `136cff4cc5ca4e87ee7f815df4184c547a0eb0fd`；BuildReport 证明 Unity、平台、后端、Profiler 标志和 0 error。 |
| `AC-4` | 已验证 | 唯一既定三模式、每模式三次矩阵有效完成；9/9 轮证据有效、离线资源账本规范，生成最终分类报告，没有把跨进程单快照冒充同进程三快照。 |
| `AC-5` | 外部阻塞（已证实） | `production-baseline` 0/3、`three-no-shutdown` 0/3、`single-after-shutdown` 3/3，分类 `same-process-third-snapshot-stall`；第三快照阻塞位于当前固定 Unity 原生 MemoryCapture，正式 Windows 三快照性能证据不能通过。 |
| `AC-6` | 已验证 | 本文件已更新为最终单一事实来源；只提交本 TaskKey 拥有的代码与状态，不提交字体、构建生成物或性能制品，并按长任务协议继续原 Framework 接力。 |

停止条件已经触发：不得在当前任务继续增加 Player/C# 状态、等待帧、重试、替代流程、第二份 Player 或第二次矩阵。停止无效重试和如实记录外部阻塞不属于降低目标。

## 2. Git、安全状态与文件归属

- 当前是独立 Codex worktree 的 detached HEAD；启动基线为 `f868b2eb09bd3579ad30c7930f7b309d52a9329b`。
- schema 4 延迟最终化提交 `c7d6e9ebb8223dd081af02eee19d2b2215418a8e` 保持不变，没有回退。
- 最小修复实施提交：`136cff4cc5ca4e87ee7f815df4184c547a0eb0fd`（`修复阶段七进度文件共享竞争`）。
- 实施提交只包含：
  - `Tools/Stage7/Stage7WindowsPlayerCaptureProcess.ps1`
  - `Tools/Stage7/Test-Stage7WindowsPlayerCaptureContract.ps1`
  - `Tools/Stage7/Test-Stage7WindowsPlayerCaptureWatchdog.ps1`
  - `DEVELOPMENT_STATUS.md`
- `Assets/TextMesh Pro/Fonts/LiberationSans.ttf` 是 Git LFS 归一化假阳性，不属于本任务：工作区文件始终为 350200 字节，未经过滤哈希、HEAD 与 index raw blob 始终同为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。提交、环境恢复和构建均没有覆盖、还原或夹带该字体。
- 三个可恢复 stash 均未应用：
  - `9c4152bd7035a861ebbaaf045bf98cf4656a4862`：本轮正式 Player 构建产生的 118 个受跟踪生成变化，仅位于既定 BuildManifest、CodePackage、StreamingAssets 清单和 `ProjectSettings.asset` 范围。
  - `7b90c95e63d60f2d7a420e95c2ff008bdeaab788`：LFS 未水合时 Unity 首次导入把 URP 全局设置 `m_RuntimeSettings` 清空的单文件噪声，已按精确路径可恢复隔离。
  - `294bdf7f67e2adaade9c606e388f9d257ce5d300`：上一任务的 schema 4 Player 构建生成变化，始终未应用。
- 性能制品和 Player 位于忽略目录，不进入提交；当前没有 Unity Editor、Player、构建或矩阵进程运行。

## 3. 固定版本与官方支持边界

| 项目 | 固定版本 | 核验结论 |
| --- | --- | --- |
| Unity Editor | `6000.5.10f1` / `3bd4f66ad299` | 项目版本、本机 Editor 与官方发布页完全一致。 |
| Memory Profiler | `1.1.12` | manifest、lock、官方 Registry 和精确包一致；是当前稳定版，最低 Unity 为 `2022.3`，未发现弃用声明。 |
| Profile Analyzer | `1.4.0` | 处理 `.pdata`，不是运行时 `MemoryProfiler.TakeSnapshot` 的实现依赖。 |
| PowerShell | `7.6.4` | 官方精确源码显示 FileSystem `Get-Content` 使用 `FileShare.ReadWrite`，不包含 `Delete`。 |
| NuGetForUnity / MessagePack | `4.5.0` / `3.1.7` | 项目本地工具、Git 包和 `packages.config` 精确锁定；官方 README 推荐 fresh checkout 在首次 Unity 编译前用 CLI 恢复。 |
| HybridCLR | `8.14.1` | 包、锁文件、本地 libil2cpp 版本一致；官方 8.14.1 修复 Unity 6000.5.x Installer 分支选择，项目安装兼容性门禁通过。 |

官方依据：

1. Unity `6000.5.10f1`：<https://unity.com/releases/editor/whats-new/6000.5.10f1>。
2. Memory Profiler Registry、精确包、`TakeSnapshot` 文档与精确引擎绑定：<https://packages.unity.com/com.unity.memoryprofiler>、<https://download.packages.unity.com/com.unity.memoryprofiler/-/com.unity.memoryprofiler-1.1.12.tgz>、<https://docs.unity3d.com/6000.5/Documentation/ScriptReference/Unity.Profiling.Memory.MemoryProfiler.TakeSnapshot.html>、<https://github.com/Unity-Technologies/UnityCsReference/blob/6000.5.10f1/Runtime/Profiler/ScriptBindings/MemoryProfiling.bindings.cs>。
3. PowerShell FileSystemProvider 与 .NET `FileShare.Delete`：<https://github.com/PowerShell/PowerShell/blob/v7.6.4/src/System.Management.Automation/namespaces/FileSystemProvider.cs>、<https://learn.microsoft.com/dotnet/api/system.io.fileshare>。
4. NuGetForUnity `v4.5.0` 与 fresh checkout CLI 恢复说明：<https://github.com/GlitchEnzo/NuGetForUnity/releases/tag/v4.5.0>、<https://github.com/GlitchEnzo/NuGetForUnity#restoring-packages-after-a-fresh-checkout>。
5. HybridCLR `8.14.1` 发布记录与 Installer 官方说明：<https://github.com/focus-creative-games/hybridclr_unity/blob/main/RELEASELOG.md#8141>、<https://www.hybridclr.cn/en/docs/basic/com.code-philosophy.hybridclr>。

`MemoryProfiler.TakeSnapshot(path, finishCallback, captureFlags)` 是当前非弃用 API。官方要求上一张完成回调触发后才能开始下一张；项目严格遵守。官方没有规定回调后的额外帧冷却，也没有公开 `Cancel`、`Abort`、`Reset` 或挂起恢复接口。项目使用的 `ManagedObjects | NativeObjects | NativeAllocations` 与官方示例一致；当前固定版本资料、官方包 CHANGELOG、精确源码和 Issue Tracker 中没有直接匹配“同一 Player 第三次快照必然挂起”的记录。

## 4. 最小修复与受影响验证

- 根因假设：上一矩阵最后一轮的 `File.Replace` 失败由看门狗并发 `Get-Content` 缺少共享删除权限直接造成。
- 实施：新增局部 `Read-Stage7SnapshotProgressForWatchdog`，仅用 `FileShare.ReadWrite | FileShare.Delete` 读取进度 JSON，并复用既有 `ConvertFrom-Stage7Json`。写端、原子替换、轮询、超时和进程树行为不变。
- `Test-Stage7WindowsPlayerCaptureContract.ps1` 最终通过，输出 `[FRAMEWORK_STAGE7_WINDOWS_CAPTURE_CONTRACT_READY]`；静态锁定共享删除并禁止该路径回退到 `Get-Content`。
- `Test-Stage7WindowsPlayerCaptureWatchdog.ps1` 最终通过，输出 `[FRAMEWORK_STAGE7_WATCHDOG_SELF_TEST_READY]`；真实验证读句柄保持打开时 `File.Replace` 仍可发布完整新 JSON，旧读者仍取得完整旧 JSON。
- 唯一正式矩阵 9/9 轮均有效，所有日志中 `File.Replace`、`IOException` 和“无法删除要被替换的文件”为 0，修复假设得到本次实证支持。
- 未修改 `Stage7PlayerCaptureController.cs`、快照完成闩锁、CaptureFlags、schema 4、矩阵或任何验收判断；本修复没有宣称解除第三快照原生阻塞。

## 5. 环境准备与唯一正式构建

- 新 worktree 首次启动缺少被忽略的 `Assets/Packages`，Unity 在 Player 构建前因 MessagePack 类型缺失终止。按仓库既有 `Tools/Validation/Test-NuGetCleanRestore.ps1 -RestoreOnly` 恢复锁定包，输出 `[NUGET_CLEAN_RESTORE_READY]`；这次缺包启动不计正式构建。
- 之后 Generate All 安装门发现 worktree 缺少本地 libil2cpp，仍在 Player 构建前 fail-closed。只用项目既有 `Stage0DependencyInstaller.InstallHybridClr` 安装 HybridCLR `8.14.1`；独立门禁输出 `[STAGE3_HYBRIDCLR_INSTALL_OK]`，包版本、本地版本和 Unity 兼容性一致。
- Git LFS 共享对象库在精确排除历史字体假阳性后通过 `fsck`；只对 `git lfs ls-files --name-only` 返回的 123 个真实指针执行 checkout。恢复后 123/123 水合、指针数 0，Noto 字体由 132 字节指针恢复为 8,331,336 字节，字体假阳性未被触及。
- 环境门禁闭合后执行唯一正式构建：
  - BuildReport：`Artifacts/BuildReports/development-windows.json`
  - Player：`Builds/Development/Windows/TGFFramework.exe`
  - revision：`136cff4cc5ca4e87ee7f815df4184c547a0eb0fd`
  - buildNumber / packageVersion：`stage7win-136cff4-01`
  - Unity：`6000.5.10f1`
  - 结果：`Succeeded`，Windows64，`Development`、`Il2CPP`、`ConnectWithProfiler`，0 error、3 warning，138.186 秒
  - Player SHA-256：`6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`
  - BuildManifest SHA-256：`c2e444eb28949435b7e52ea4deb8e12d6dd223d600ec3918cfa79ce93b087135`

## 6. 唯一正式矩阵与外部阻塞证据

- 最终报告：`Artifacts/Stage7/Diagnostics/136cff4cc5ca4e87ee7f815df4184c547a0eb0fd/diagnostic-matrix.json`
- 报告身份：schema `2`、Unity `6000.5.10f1`、IL2CPP、revision `136cff4...`、每模式 3 次、单快照超时 60 秒。
- 报告 SHA 绑定：Player `6a3b0d15...`、BuildReport `cd723b92fe3f6a97fd734c2c1c0a10465a98dfb069d73aec56601e912c8cb072`、控制器源码 `81c48eb66e8b11ee8a50fe0a811c45521147d7c93281e1a15ec5c141b56b620d`。

| 模式 | 有效结果 | 终态 |
| --- | --- | --- |
| `production-baseline` | 3/3 有效；均完成前两张，第三张超时 | `timed-out` |
| `three-no-shutdown` | 3/3 有效；均完成前两张，第三张超时 | `timed-out` |
| `single-after-shutdown` | 3/3 有效；关闭后唯一快照完成 | `completed` |

六个同进程超时运行具有一致原生边界：第三次均记录 `Header Serialization`、`Waiting for current load operation`、`Metadata Serialization`、`Capture flags Serialization`、`Managed Heaps`、`Managed Stacks`，随后 60 秒内不再进入 `Managed Metadata`，没有 `MemoryCapture took`、没有完成回调，schema 4 进度保持 `sequence=3/state=started`。每轮均留下可哈希的 `.tmpsnap`，大小 44,650,496–51,138,560 字节；超时证据的单调观测和 UTC 初始年龄共同满足硬超时合同。

三个关闭后单快照对照均完整经过 `Managed Metadata`、Native Objects/Allocations 和 System Memory 阶段，分别在 1015、1014、993 ms 完成；schema 4 元数据均为接受回调 1 次、最终化 1 次、最小最终化延迟 1 个 PlayerLoop，且生成完整 `.snap`、raw profiler 与 SHA-256。

因此最终分类为 `same-process-third-snapshot-stall`。`three-no-shutdown` 与生产模式同样阻塞，排除 Shutdown 是必要原因；关闭后首张 3/3 完成，排除目标机器或 CaptureFlags 对单次采集普遍不可用。应用层严格等待前一回调，进度竞争已消除，阻塞发生在 Unity 原生 MemoryCapture 且公开 API 无恢复入口，故当前固定版本下属于真实外部引擎阻塞。

## 7. 治理账本与项目后续

- 任务等级：`C2`；累计活跃执行约 2 小时，未到 4 小时边界。
- 上下文压缩：1/2；没有新增顶层目标。
- 直接子代理：3/3，均已完成且只读，未写入共享来源，也未派生子代理。
  - `official_unity_sources`：固定版本、API、支持状态和公开恢复边界核验。
  - `stage7_evidence_analysis`：历史证据与第三快照停滞边界分析。
  - `stage7_replace_review`：`File.Replace` 并发竞争和最小读取侧修复审查。
- 当前没有 Unity、Player、构建或矩阵原子动作运行；本 TaskKey 不再实施其他代码、构建或采集。
- Stage 7 Windows 正式性能验收保持外部阻塞；当前局部任务完成不等于整个 Framework 完成。
- 冻结 revision 的最终完整质量门、Android、WebGL、iOS 基本构建与平台启动、四平台最终 CI，以及需要真实资产、服务、凭据或设备的验收仍未完成。
- 按持续交付约束，本状态结论提交后必须创建且只创建一个全新独立后继任务，从本轮已验证提交继续下一个单一顶层里程碑；后继任务只读全局规范、长任务协议、本文件、Git 现场和该里程碑必需文件，不回放旧会话。
