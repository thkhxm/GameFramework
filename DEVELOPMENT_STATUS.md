# Unity 6.5 2D 游戏框架开发状态

更新时间：2026-08-28T18:31:40+08:00
任务结果：**实施检查点已验证，Stage 7 Windows 正式证据待本任务继续**

## 1. 项目目标与当前冻结任务

- 项目总目标保持不变：交付可打开、可维护、支持资源与代码热更新、跨平台构建、TGF 联网、测试和性能采样的 Unity `6000.5.10f1` 2D 框架。
- 项目总验收合同仍为 `A0`，来源为 `docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md` 的阶段 0–9、必交付文件和 25.1–25.5 验收清单；未通过项不得降低、替换或删除。
- 当前 `TaskKey`：`Framework + Stage 7 Windows 同进程三快照证据闭环 + A0 + Stage 7`。
- 当前唯一目标：保持 Player、schema 4、三快照顺序、CaptureFlags 和验收语义不变，消除 `snapshot-progress.json` 读取对原子替换的干扰，然后最多执行一次有效的 Windows 同进程三快照矩阵，形成正式结果或真实外部引擎阻塞结论。
- 当前非目标：Android、WebGL、iOS、四平台最终 CI、其他里程碑、新依赖、原生插件、公共 API、通用基础设施、状态机，以及替换或降低同进程三快照验收语义。

### A0 验收项

| 编号 | 状态 | 验收项与证据边界 |
| --- | --- | --- |
| `AC-1` | 已验证 | 从项目清单、锁文件、已安装官方包和官方资料核对 Unity `6000.5.10f1`、Memory Profiler `1.1.12` 及相关工具的准确版本、支持状态和 API 边界。 |
| `AC-2` | 已验证 | 只修改看门狗读取 `snapshot-progress.json` 时的文件共享标志为 `ReadWrite | Delete`，保留写端 `File.Replace`、Player/C#、schema 4 和采集合同；直接 PowerShell 合约与看门狗回归测试通过。 |
| `AC-3` | 待验证 | 形成中文实施提交后，只构建与该提交严格绑定的 Windows Development IL2CPP Profiler Player；BuildReport 必须证明 Unity 版本、源码 revision、`Development`、`Il2Cpp`、`ConnectWithProfiler` 和 0 error。 |
| `AC-4` | 待验证 | 最多执行一次有效的既定三模式、每模式三次矩阵；九轮均须通过严格身份、schema 4、快照进度和制品完整性核验，不能把跨进程单快照冒充同进程三快照。 |
| `AC-5` | 待验证 | 若正式支持路径下第三快照仍无回调，记录精确原生停滞边界和对照结果，认定当前固定 Unity 引擎外部阻塞并立即停止；若解除阻塞，再按原正式流程生成 Windows 性能证据。 |
| `AC-6` | 待验证 | 更新本文件为最终单一事实来源，只提交本 TaskKey 拥有的文件，并按长任务协议形成精简交接或唯一后继任务。 |

停止条件：这次有效验证仍不能解除第三快照阻塞时，不再增加 Player/C# 状态、等待帧、重试、替代流程或第二次矩阵；构建或矩阵未达到有效证据条件时如实记录，不制造通过结论。

## 2. Git、安全状态与文件归属

- 当前是独立 Codex worktree 的 detached HEAD；启动基线为 `f868b2eb09bd3579ad30c7930f7b309d52a9329b`。
- 必须保留 `c7d6e9ebb8223dd081af02eee19d2b2215418a8e` 的 schema 4 延迟最终化，不得回退。
- 上一次 Player 构建生成变化保存在可恢复 stash `294bdf7f67e2adaade9c606e388f9d257ce5d300`；本任务没有应用，后续也不得无明确必要地应用。
- 当前 TaskKey 的文件归属仅包括：
  - `Tools/Stage7/Stage7WindowsPlayerCaptureProcess.ps1`
  - `Tools/Stage7/Test-Stage7WindowsPlayerCaptureContract.ps1`
  - `Tools/Stage7/Test-Stage7WindowsPlayerCaptureWatchdog.ps1`
  - `DEVELOPMENT_STATUS.md`
- `Assets/TextMesh Pro/Fonts/LiberationSans.ttf` 是新 worktree 的 Git LFS 归一化假阳性，不属于本任务：工作区文件为 350200 字节，未经过滤哈希与 HEAD/index raw blob 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；只有 clean-filter 结果成为 131 字节 LFS 指针。不得提交、覆盖、还原或夹带该字体；提交前必须再次用 raw blob/hash 证明并按精确路径排除。
- 当前没有 Unity Editor、Player 构建、采集或矩阵原子动作在运行。

## 3. 固定版本与官方支持结论

| 项目 | 项目锁定版本 | 官方核验结论 |
| --- | --- | --- |
| Unity Editor | `6000.5.10f1` / `3bd4f66ad299` | 项目 `ProjectVersion.txt`、本机 Editor 和 Unity 官方发布页完全一致。 |
| Memory Profiler | `1.1.12` | `manifest.json` 与 `packages-lock.json` 一致；Unity 官方 Registry 将其列为稳定版，最低 Unity 为 `2022.3`，未发现弃用声明。 |
| Profile Analyzer | `1.4.0` | 项目锁定版本；处理 `.pdata`，不是运行时 `MemoryProfiler.TakeSnapshot` 的实现依赖。 |
| Burst / Collections | `1.8.30` / `6.5.0` | 与项目锁文件的实际解析版本一致。 |
| PowerShell | `7.6.4` | 精确官方源码显示 FileSystem `Get-Content` 读取共享为 `FileShare.ReadWrite`，不包含 `Delete`。 |

官方依据：

1. Unity `6000.5.10f1` 官方发布页与精确 changeset：<https://unity.com/releases/editor/whats-new/6000.5.10f1>。
2. Memory Profiler 官方 Registry 与精确 `1.1.12` 包：<https://packages.unity.com/com.unity.memoryprofiler>、<https://download.packages.unity.com/com.unity.memoryprofiler/-/com.unity.memoryprofiler-1.1.12.tgz>。
3. Unity 6000.5 `TakeSnapshot` 文档与 `6000.5.10f1` 精确绑定源码：<https://docs.unity3d.com/6000.5/Documentation/ScriptReference/Unity.Profiling.Memory.MemoryProfiler.TakeSnapshot.html>、<https://github.com/Unity-Technologies/UnityCsReference/blob/6000.5.10f1/Runtime/Profiler/ScriptBindings/MemoryProfiling.bindings.cs>。
4. PowerShell `7.6.4` FileSystemProvider 精确源码与 .NET `FileShare.Delete` 定义：<https://github.com/PowerShell/PowerShell/blob/v7.6.4/src/System.Management.Automation/namespaces/FileSystemProvider.cs>、<https://learn.microsoft.com/dotnet/api/system.io.fileshare>。

支持边界结论：`TakeSnapshot(path, finishCallback, captureFlags)` 是当前非弃用 API；官方要求上一张 `finishCallback` 触发后才能开始下一张，但没有规定回调后的额外帧冷却，也没有公开 `Cancel`、`Abort`、`Reset` 或挂起恢复接口。项目使用的 `ManagedObjects | NativeObjects | NativeAllocations` 与官方示例一致。未在当前固定版本文档、官方包 CHANGELOG、精确源码或 Issue Tracker 中找到“同一 Player 第三次快照必然挂起”的直接记录。

## 4. 最小根因假设与已实施范围

- 可证伪假设：上一矩阵最后一轮的 `File.Replace` 失败由看门狗并发 `Get-Content` 缺少共享删除权限直接造成；将这一个读取点改为 `FileShare.ReadWrite | FileShare.Delete` 后，读句柄保持打开时写端仍可原子替换旧路径，读者取得完整旧 JSON，路径的新读者取得完整新 JSON。
- 实施范围只有看门狗进度读取：新增局部 `Read-Stage7SnapshotProgressForWatchdog`，以 UTF-8 读取并复用既有 `ConvertFrom-Stage7Json`；原有容错、轮询、超时和进程树行为不变。
- 未修改 `Stage7PlayerCaptureController.cs`、快照完成闩锁、CaptureFlags、schema 4、进度写端 `File.Replace`、三模式矩阵或任何验收判断。
- 证伪边界：动态原子替换回归不通过，或下一次唯一矩阵仍出现进度文件替换异常，即否定本假设；不得以重试或非原子写绕过。
- 第三快照原生阻塞不是本次文件共享修复的宣称结果。Player 保持不变；下一次有效矩阵只负责在官方支持路径和无证据竞争条件下给出最终可重复结果。

## 5. 当前验证证据

| 状态 | 验证 | 结果 |
| --- | --- | --- |
| 已通过 | `Test-Stage7WindowsPlayerCaptureContract.ps1` | 输出 `[FRAMEWORK_STAGE7_WINDOWS_CAPTURE_CONTRACT_READY]`；锁定共享删除读取，并禁止该进度路径回退到 `Get-Content`。 |
| 已通过 | `Test-Stage7WindowsPlayerCaptureWatchdog.ps1` | 输出 `[FRAMEWORK_STAGE7_WATCHDOG_SELF_TEST_READY]`；真实验证共享读句柄打开期间的原子替换、新旧完整 JSON、ISO 时间、单调硬超时和父子进程树终止。 |
| 未执行 | Unity 构建与同进程三快照矩阵 | 按监督时间盒，在两项直接 PowerShell 验证通过前未启动；当前仍未启动。 |

看门狗测试第一次运行只暴露测试夹具的 PowerShell 重载绑定问题：`File.Replace` 的 `$null` 备份参数被绑定为空路径。夹具改用同目录显式备份路径后，最终测试通过；生产实现没有因该夹具问题发生扩展修改。

历史且未漂移的依据：`c7d6e9e` Windows Development IL2CPP Profiler Player 构建成功；此前有效运行中，同进程三快照均在第三次原生调用无回调，而关闭后单快照 3/3 完成。上一矩阵最后一轮的独立 `File.Replace` 竞争使整轮证据无效，因此这些历史结果不能替代本任务允许的唯一有效矩阵。

## 6. 治理账本与下一原子动作

- 任务等级：`C2`。
- 累计活跃执行：约 70 分钟；未到 4 小时边界。
- 上下文压缩：1/2；没有新增顶层目标。
- 直接子代理：3/3，均已完成且只读，未写入共享来源，也未派生子代理。
  - `official_unity_sources`：完成固定版本、API、支持状态和公开恢复边界核验。
  - `stage7_evidence_analysis`：完成历史证据与第三快照停滞边界只读分析。
  - `stage7_replace_review`：完成 `File.Replace` 并发竞争和最小读取侧修复审查。
- 下一原子动作：复跑最终状态的两项直接 PowerShell 验证，按 raw hash 排除字体，只提交上述四个归属文件；随后才允许构建一次与新提交绑定的 Windows Development IL2CPP Profiler Player。
- 构建有效后最多执行一次既定三模式矩阵；若第三快照仍无回调，立即记录外部 Unity 引擎阻塞并停止，不继续叠加补丁或重试。

## 7. 项目级未完成项

- Stage 7 Windows 正式性能证据仍待本任务闭合，当前局部检查点不得宣称整个 Framework 完成。
- 冻结 revision 的最终完整质量门仍待完成。
- Android、WebGL、iOS 基本构建、平台启动和四平台最终 CI 必须进入后续独立任务。
- iOS 真实构建仍受 macOS/Xcode、签名和真实设备约束；Android 发布验证仍需签名材料和授权真实设备。
- DOTween Pro、A* Pathfinding Project Pro、TGF 真实服务联调及真实 CI/发布环境仍缺少外部资产、服务、凭据或 runner，不能用 fallback、Mock 或本地脚本冒充正式通过。
