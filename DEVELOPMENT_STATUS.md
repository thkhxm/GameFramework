# Unity 6.5 2D 游戏框架开发状态

更新时间：2026-08-28T20:53:35+08:00
任务结果：**Stage 9 Windows 发布链证据闭环未完成待续；A1 下 AC-1 至 AC-3 已验证，AC-4 在唯一 Player 构建后的 data-v2 准备阶段真实阻塞**

## 1. 当前任务与单一目标

- 项目总目标保持不变：交付可打开、可维护、支持资源与代码热更新、跨平台构建、TGF 联网、测试和性能采样的 Unity `6000.5.10f1` 2D 框架。
- 项目总验收合同当前为 `A1`，来源仍为 `Docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md` 的阶段 0–9、必交付文件和 25.1–25.5 验收清单；未通过项不得降低、替换或删除。
- 当前唯一 `TaskKey`：`Framework + Stage 9 Windows 发布链证据闭环 + A0 + Stage 9`。
- 当前任务等级为 `C2`；只闭合 Windows 所需的 Stage 9 发布链证据，不代表整个 Framework 完成。
- 启动基线为已验证提交 `6b502becee6ac3b03eac12caca9d5d07e2cd065e`。

## 2. 冻结验收合同 A1

| 编号 | 状态 | 验收项与证据边界 |
| --- | --- | --- |
| `AC-1` | 已验证 | 已从项目清单、锁文件和官方来源核对 Unity CLI `1.0.0-beta.5`、Unity `6000.5.10f1`、NuGetForUnity `4.5.0`、MessagePack `3.1.7`、HybridCLR `8.14.1` 与 YooAsset `2.3.19`；未调用本机不安全的 Git LFS `3.6.0`，仓库外便携 Git LFS `3.7.1` 的官方 ZIP 哈希、123/123 对象水合与 fsck 已通过，NuGet 精确恢复和 HybridCLR 本地 libil2cpp Installer 均一次通过。 |
| `AC-2` | 已验证 | Windows HybridCLR Generate All、六包 YooAsset SBP 和发布相容校验均通过；两次生成的 `BuildManifest.json` 字节一致，文件 SHA-256 为 `76ddf3de8e85da0857086547e8e4615d8427f5d0980656a67e150127dd75d0d1`，内部摘要为 `5a7ad78aee7edb54bdb9e8b0c684e88688552bad274fc136f4059e492dfebf7e`，并绑定 `development-windows`、`Windows64`、`stage9-windows-4c6a2a87` 与源码提交 `4c6a2a87d252a27828baf00881f1268bbdf1ae73`；事务恢复 118 个受跟踪变化后工作树干净，冻结字体未被写入。 |
| `AC-3` | 已验证 | `development-windows` 真实 IL2CPP Player 构建成功；schema 2 BuildReport 的实际平台、输出路径、内嵌清单、源码提交均匹配且为 0 error，Player SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`；本机启动严格得到身份、MessagePack AOT、完整就绪和安全关闭标记，未配置 TGF 端点只出现两次预期分支，进程正常退出。 |
| `AC-4` | 阻塞 | 唯一专用 Host IL2CPP Player 已构建一次，v1 与仅替换 CodePackage 的 v2 远端目录已生成；随后 data-v2 临时配置阶段被既有强类型资源 ID 过期门禁拒绝。ConfigPackage/ContentPackage 的 data-v2、三次同 EXE 运行、HTTP 请求、摘要、绑定和回滚正负门禁均未执行或未形成，不能宣称通过。重新构建会违反单 Player 合同，现有 `-SkipBuild` 又只接受完整产物；修复需要扩大到当前未获归属的 Stage3 构建器与可验证续建路径。 |
| `AC-5` | 阻塞 | 当前进程未配置 Production HTTPS 资源根、WSS TGF 服务、Windows 签名钩子、受信证书 SHA-256 或时间戳 URL，因此未执行 `release-windows` 构建、外部 Authenticode 与签名后冒烟；保留全部原验收项，不使用示例地址、Mock、fallback 或未签名 Player 冒充通过。 |
| `AC-6` | 阻塞 | Development 统一归档合同硬要求本轮 Stage 7 证据，而本任务明确禁止重跑 Stage 7 或从其他工作区复制产物；Release 归档同时受 `AC-5` 上游真实材料阻塞。未生成任何 Development/Release 正式归档，也未删除、替换或降级原归档与回滚验收项。 |
| `AC-7` | 待验证 | 只执行一次本 Windows 里程碑冻结的最终完整质量门；结果、真实阻塞、工件哈希、Git 状态和下一动作写回本文件。只有全部 A1 验收项有有效证据、最终门通过、阻塞清零且存在对应提交时才可报告本 TaskKey 完成。 |

### 完成条件

1. `AC-1` 至 `AC-7` 全部为“已验证”。
2. Development 与 Release Windows 的真实构建、启动、身份、归档和回滚证据均绑定本任务提交。
3. 顶层 Windows 质量门通过，受跟踪文件恢复后工作树符合交付约定。
4. 当前任务获授权变更已经使用中文主题和正文提交。

### 阻塞条件

- 官方来源无法确认锁定工具的准确版本、支持状态或既有接入方式，或便携 Git LFS `3.7.1` 的下载哈希不等于官方发布值。
- Production HTTPS/WSS 服务、Authenticode 签名钩子、受信证书或时间戳材料缺失。
- 仓库冻结合同仍要求本轮 Stage 7 产物才能归档，而用户明确禁止重跑或从其他工作区复制 Stage 7 产物。
- Unity、HybridCLR、YooAsset 或 IL2CPP 在本机真实执行中出现不能在当前范围内消除的外部失败。

## 3. 明确非目标

- 不进入 Android、WebGL、iOS、四平台最终汇总 CI 或其他顶层里程碑。
- 不重跑 Stage 7，不修改其 Player/C#、schema 4、CaptureFlags、矩阵、等待、重试或判定语义，不把单快照冒充同进程三快照。
- 不启用 Entities，不升级 Unity、包、CLI、仓库依赖或系统级工具，不重构架构。Git LFS `3.7.1` 仅作为经官方安全公告要求的仓库外任务级便携工具，不安装到系统、不修改仓库依赖或版本锁、不提交工具文件。
- 不接入新的服务、平台、原生代码、通用框架、安全边界或持久状态机。
- 不伪造真实 TGF 服务、Production 资源、授权资产、签名材料或外部设备证据。

## 4. 文件与环境归属

### 允许写入

- 单一状态源：`DEVELOPMENT_STATUS.md`。
- 仅在可复现的 Stage 9 Windows 直接缺陷需要修复时：`Tools/Build/`、`Tools/CI/`、`Assets/Game/Editor/Build/`、`Assets/Game/Tests/EditMode/Stage9/` 及对应 `BUILD.md`；任何实质范围变化必须先停止并变更合同。
- 本轮可重现、被 Git 忽略的工件：`Builds/`、`Bundles/`、`Artifacts/`、`Logs/`、`Assets/StreamingAssets/yoo/`。
- 构建期间变化的受跟踪生成物只能由既有事务机制临时拥有，并必须按原始字节与 SHA-256 恢复；不得作为本任务实现提交。

### 禁止触碰

- `Tools/Stage7/`、Stage 7 Player/C#、schema 4 与实施提交 `136cff4cc5ca4e87ee7f815df4184c547a0eb0fd` 的既有语义。
- `Assets/TextMesh Pro/Fonts/LiberationSans.ttf`：其工作区文件应保持 350200 字节，raw blob、HEAD 与 index 哈希应保持 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；不得提交、覆盖、还原或夹带。
- 三个历史 stash 不得应用：`9c4152bd7035a861ebbaaf045bf98cf4656a4862`、`7b90c95e63d60f2d7a420e95c2ff008bdeaab788`、`294bdf7f67e2adaade9c606e388f9d257ce5d300`。
- 不复制其他 worktree 的 Player、包、日志、报告或性能产物，不把同机其他任务进程和文件当作本轮证据。

### 仓库外任务级工具

- 只允许将官方 `git-lfs-windows-amd64-v3.7.1.zip` 下载到仓库外独立缓存；SHA-256 必须精确等于 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`。
- 只允许在本任务命令中通过绝对路径或进程级 `PATH` 调用其中的 `git-lfs.exe`；不得运行安装程序、`git lfs install`、全局配置修改或系统 Git 替换。
- 便携工具缓存不是项目工件，不得复制进仓库、不得提交，也不得改变 `Packages/manifest.json`、锁文件或任何依赖版本。

## 5. 验证预算与停止条件

- Git LFS 水合、NuGet 恢复和 HybridCLR 本地 libil2cpp 安装各执行一次正式环境准备；失败后只按新证据做受影响复验。
- Development 与 Release Windows 各最多执行一次正式完整生成/构建；局部失败修复后只重跑原失败项和直接受影响边界。
- 顶层 Windows 完整质量门只在变更冻结、证据准备收口时执行一次；Stage 7 历史证据直接沿用其已收口结论，不执行其采集、矩阵或 Player 流程。
- 同一根因只允许原始失败和两次有效修复复验；第三次仍失败即停止叠加修复并交接。
- 外部服务、凭据或授权资产经环境配置核对和一次确认性验证后仍不可用，立即记录真实阻塞，不构造更多替代机制。
- 单任务累计活跃执行上限 4 小时；每 90 分钟运行治理检查点；上下文压缩上限 2 次。
- 直接子代理预算 3/3，全部只读且不得派生；不再创建其他子代理。

## 6. 启动现场与已知事实

- 当前 worktree：`C:\Users\Administrator\.codex\worktrees\7845\Framework`，detached HEAD `05eb1ef07443bc43670a773b4f14c3cd6679fada`。
- 本接力启动时仅出现冻结字体的 LFS 归一化假阳性；其长度、working raw、原 HEAD、index 与目标提交 blob 均精确符合冻结值。进程级禁用 LFS filter 切换后，HEAD 与工作树闸门通过，字体原字节未改变。
- 当前进程对 `TGF_RESOURCE_PRIMARY_URL`、`TGF_RESOURCE_FALLBACK_URL`、`TGF_SERVER_ENDPOINT`、`TGF_WINDOWS_SIGN_HOOK_PATH`、`TGF_WINDOWS_CERTIFICATE_SHA256` 和 `TGF_WINDOWS_TIMESTAMP_URL` 的只读核对均为未配置；`AC-5` 和 Release 归档已记录真实阻塞。
- 统一 `development-windows` 完整 CI 会硬绑定本轮 Stage 7 采集和当前 Stage 7 归档工件。本任务不得调用该完整模式伪造成功，只使用仓库既有窄入口形成 Windows Stage 9 证据。

## 7. A1 安全勘误与官方核验

- A0 曾按任务输入把本机 Git LFS `3.6.0` 作为执行版本；官方安全公告确认 `3.0.0` 至 `3.7.0` 的 `checkout`/`pull` 存在越界写入风险，修复版本为 `3.7.1`，因此本任务未调用本机 `3.6.0`，也未开始水合。
- 用户已明确要求以仓库外便携 `3.7.1` 纠正执行事实。该变化只替换一次性任务工具，不改变 TaskKey、产品范围、仓库依赖、版本锁、验收项、完成条件或停止条件，故按长任务协议记为 `A1`，不属于产品范围扩张。
- Git LFS [v3.7.1 官方发布页](https://github.com/git-lfs/git-lfs/releases/tag/v3.7.1)确认 Windows amd64 ZIP 的 SHA-256 为 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`；[官方安全公告 GHSA-6pvw-g552-53c5](https://github.com/git-lfs/git-lfs/security/advisories/GHSA-6pvw-g552-53c5)要求升级到 `3.7.1`。
- Unity `6000.5.10f1`、Unity CLI `1.0.0-beta.5`、HybridCLR `8.14.1`、YooAsset `2.3.19`、NuGetForUnity `4.5.0` 和 MessagePack `3.1.7` 的准确版本、支持状态与既有接入方式均已从各自官方发布页、文档或官方仓库完成只读核验。Unity CLI 仍为 experimental beta；YooAsset `2.3.19` 与项目实际 SBP `2.6.1` 的组合必须由真实 Windows 构建验证，不冒充官方认证兼容。
- NuGet 清单恢复入口 `Tools/Validation/Test-NuGetCleanRestore.ps1 -RestoreOnly` 符合 NuGetForUnity `4.5.0` 官方首次打开 Unity 前的 CLI 恢复流程；本轮已使用 .NET SDK `10.0.400` 一次恢复成功，精确包集合见 AC-1 执行证据。
- HybridCLR 既有 Installer 使用本地 libil2cpp 安装模式，符合 `8.14.1` 官方入口；本轮安装一次通过，随后真实 Windows Generate All 和 IL2CPP 构建均通过。Stage 9 EditMode 测试使用完整测试名白名单 `^TGF\.Game\.Tests\.EditMode\.Stage9\.`，未执行任何 Stage 7 用例。

官方版本来源：

- Unity：[6000.5.10f1 发布说明](https://unity.com/cn/releases/editor/whats-new/6000.5.10f1)、[Unity CLI 发布说明](https://docs.unity.com/en-us/unity-cli/release-notes)与[使用指南](https://docs.unity.com/en-us/unity-cli/use-unity-cli)。
- HybridCLR：[v8.14.1 package.json](https://github.com/focus-creative-games/hybridclr_unity/blob/v8.14.1/package.json)、[版本映射](https://github.com/focus-creative-games/hybridclr_unity/blob/v8.14.1/Data~/hybridclr_version.json)与[安装说明](https://www.hybridclr.cn/en/docs/basic/install)。
- YooAsset：[2.3.19 发布页](https://github.com/tuyoogame/YooAsset/releases/tag/2.3.19)与[包清单](https://github.com/tuyoogame/YooAsset/blob/2.3.19/Assets/YooAsset/package.json)；SBP：[Unity 6000.5 官方包页](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.scriptablebuildpipeline.html)。
- NuGetForUnity：[v4.5.0 发布页](https://github.com/GlitchEnzo/NuGetForUnity/releases/tag/v4.5.0)与[首次检出恢复说明](https://github.com/GlitchEnzo/NuGetForUnity/blob/v4.5.0/README.md#restoring-packages-after-a-fresh-checkout)。
- MessagePack：[v3.1.7 发布页](https://github.com/MessagePack-CSharp/MessagePack-CSharp/releases/tag/v3.1.7)、[Unity 支持说明](https://github.com/MessagePack-CSharp/MessagePack-CSharp/blob/v3.1.7/README.md#unity-support)与[AOT 说明](https://github.com/MessagePack-CSharp/MessagePack-CSharp/blob/v3.1.7/README.md#aot-code-generation)。
- .NET：[SDK 10.0.400 官方下载页](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)与[运行时 Major roll-forward 说明](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet#options-for-running-an-application)。

### AC-1 执行证据

- 仓库外官方 ZIP：`C:\Users\Administrator\AppData\Local\CodexTaskTools\Framework-Stage9-A1\git-lfs-3.7.1\git-lfs-windows-amd64-v3.7.1.zip`，实测 SHA-256 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`；解压二进制自报 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`，未全局安装或配置。
- 当前 checkout 无 `origin`，但共享本地 LFS 对象库 `fsck --dry-run --objects HEAD` 通过；使用便携二进制对 `ls-files` 返回的 123 个精确路径执行 `checkout` 后，`HYDRATED_COUNT=123`、`NOT_HYDRATED_COUNT=0`，总写入约 33 MB。
- `Assets/TextMesh Pro/Fonts/LiberationSans.ttf` 未进入水合路径；前后均为 350200 字节，raw blob、HEAD 与 index 仍为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。
- .NET SDK `10.0.400` 下执行 `Tools/Validation/Test-NuGetCleanRestore.ps1 -RestoreOnly` 一次通过并输出 `[NUGET_CLEAN_RESTORE_READY]`；`Assets/Packages` 精确包含 Google.Protobuf `3.36.0`、MessagePack/Annotations/Analyzer `3.1.7` 与 Microsoft.NET.StringTools `17.11.4`。
- Unity CLI `1.0.0-beta.5` 使用项目 `6000.5.10f1` 调用既有 `Stage0DependencyInstaller.InstallHybridClr` 一次通过，日志 `Logs/Stage9/Environment/hybridclr-install.log` 含“HybridCLR 工具链安装完成，版本 8.14.1”；`HybridCLRData/LocalIl2CppData-WindowsEditor` 的本地 `libil2cpp/hybridclr` 文件存在。
- 首次 Unity 导入日志同时记录 4 个工作字节与 HEAD 完全一致的 TextMesh Pro ShaderGraph JSON 导入异常；它们不是本轮水合或 Installer 改写，须由 `AC-2`/`AC-3` 的真实 Stage 9 生成与构建判断影响，不把 Installer 成功冒充构建通过。Unity 自动产生的 `UniversalRenderPipelineGlobalSettings.asset` 序列化漂移已按原始 13 项列表恢复，工作树重新干净。

### AC-2 局部修复与受影响验证

- 既有 `FrameworkTrackedFileTransaction.ps1` 会快照并无条件覆盖全部受跟踪文件，与冻结字体“不得覆盖或还原”冲突。最小修复为事务接受精确排除路径：对排除项只保存长度/摘要并纳入漂移审计，恢复循环绝不写入；排除项发生变化时以“拒绝自动还原”fail closed。统一 CI 明确排除 `Assets/TextMesh Pro/Fonts/LiberationSans.ttf`。
- `Tools/CI/Test-FrameworkTrackedFileTransaction.ps1` 定向测试通过：普通受跟踪文件仍按原始字节恢复，排除路径漂移被精确识别、自动恢复失败且测试确认其修改字节未被覆盖；字体真实文件仍为 350200 字节和 raw blob `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。
- Unity CLI Stage 9 EditMode 白名单 `^TGF\.Game\.Tests\.EditMode\.Stage9\.` 报告 `Artifacts/TestResults/stage9-editmode.xml` 为 56/56 通过、0 失败、0 跳过；报告中 Stage 9 之外用例为 0，Stage 7 用例为 0。该结果是局部修复受影响验证，AC-2 完整生成证据见下一节；它不冒充最终 Windows 质量门。

### AC-2 与 AC-3 Windows Development 执行证据

- 在排除冻结字体的受跟踪文件事务内，Unity `6000.5.10f1` 完成 StandaloneWindows64 HybridCLR Generate All，`Logs/Stage9/Generation/hybridclr-Windows.log` 含 `[STAGE3_HYBRIDCLR_GENERATE_ALL_OK]`；六包 YooAsset SBP 构建完成，`Logs/Stage9/Generation/yooasset-Windows.log` 含 `[STAGE3_YOOASSET_SBP_OK]`。
- 两次确定性清单生成的文件字节一致，SHA-256 均为 `76ddf3de8e85da0857086547e8e4615d8427f5d0980656a67e150127dd75d0d1`；清单内部摘要为 `5a7ad78aee7edb54bdb9e8b0c684e88688552bad274fc136f4059e492dfebf7e`，身份为 `development-windows` / `Windows64` / `OfflinePlayMode` / `Development` / `stage9-windows-4c6a2a87` / `4c6a2a87d252a27828baf00881f1268bbdf1ae73`。发布相容报告 `Artifacts/BuildReports/release-compatibility-development-windows.json` 与日志标记 `[FRAMEWORK_RELEASE_COMPATIBILITY_READY]` 核对六包通过。
- `Artifacts/BuildReports/development-windows.json` 为 schema 2、`Succeeded`、实际 `StandaloneWindows64`、`platformMatches=true`、`outputPathMatches=true`、0 error、3 warning、总计 `2750024369` 字节和 `134.7041135` 秒；内嵌清单仍为上述文件摘要与内部摘要。`Builds/Development/Windows/TGFFramework.exe` SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`。
- 一次性外层编排在 Player 已成功构建后误读不存在的 `outputMatches` 字段而非报告真实字段 `outputPathMatches`，因此外层进程随后退出；本轮没有以该编排错误否定已落盘的成功 BuildReport，也没有重建 Player。对真实字段、实际路径、内嵌清单和 Player 哈希的只读复核全部通过。
- `Logs/PlayerSmoke/windows-player-20260828-120517-580-23192.log` 依序包含 `[FRAMEWORK_RUNTIME_BUILD_IDENTITY_READY]`、`[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]`、`[FRAMEWORK_SMOKE_FULL_READY]` 与 `[FRAMEWORK_SMOKE_SHUTDOWN_READY]`；既有冒烟脚本返回 `[FRAMEWORK_WINDOWS_PLAYER_SMOKE_READY]`，进程退出码为 0。TGF 未配置消息精确出现两次，分别对应配置来源检查和禁用初始化分支，没有连接 Mock 或 fallback。
- 事务最终恢复 118 个受跟踪变化；冻结字体前后均为 350200 字节、raw blob/HEAD/index 哈希 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`，工作树恢复干净。首次导入的 4 个 TextMesh Pro ShaderGraph JSON 异常未导致本轮真实 IL2CPP 构建错误。

### AC-4 后继执行前置

- 既有 `Tools/HybridCLR/Invoke-HotUpdateDemo.ps1` 是不调用 Stage 7 的窄入口，合同要求只构建一个专用 Host IL2CPP Player，并以同一可执行文件验证 v1/v2 代码和 data-v2 配置/普通资源切换。本接力已经执行唯一一次非 `-SkipBuild` 正式尝试；结果与阻塞见下节。
- 本机 `C:\Python313\python.exe` 自报 `3.13.7`；Python 3.13 分支仍处官方支持周期，但 `3.13.7` 已被当前补丁版本取代。后继任务必须先依据 [Python 3.13.7 官方发布页](https://www.python.org/downloads/release/python-3137/)、[版本支持表](https://devguide.python.org/versions/)和 [`http.server` 官方文档](https://docs.python.org/3.13/library/http.server.html)完成任务级安全决策，再使用仅绑定 `127.0.0.1` 的标准库本地夹具；不得把本地夹具冒充 Production 服务。

### AC-4 独立接力冻结合同与 Python 安全勘误

- 本接力继续使用唯一 `TaskKey`：`Framework + Stage 9 Windows 发布链证据闭环 + A0 + Stage 9`；单一可交付结果仅为 `AC-4`。完成边界是：同一专用 Windows64 IL2CPP Host Player 只构建一次，v1/v2 代码行为与 data-v2 配置/普通资源均由该同一 EXE 真实切换，三份绑定、内嵌清单、当前 EXE、构建记录和最终摘要的 SHA-256/HEAD 身份一致，本轮 loopback HTTP 请求日志覆盖 CodePackage 以及切换前后的 ConfigPackage/ContentPackage，既有资源回滚正负门禁通过。
- 明确非目标：不重建 Development 正式 Player，不运行或修改 Stage 7，不增加等待或重试，不进入 Release、签名、归档、最终 Windows 质量门、Android、WebGL、iOS、Entities、依赖升级或架构重构；本地 HTTP 夹具只证明 Development 演示合同，不解除 `AC-5`。
- 文件归属：只允许提交 `DEVELOPMENT_STATUS.md`；`Builds/Stage3HotUpdateDemo`、`Logs/Stage3Validation/HotUpdateDemo`、`Artifacts/CITransactions` 及 Unity 既有忽略目录仅作为本轮可重现证据。演示执行前必须建立受跟踪文件事务，并精确排除 `Assets/TextMesh Pro/Fonts/LiberationSans.ttf`；事务只能恢复非排除项的原始字节，字体只审计不写入。未出现可复现 AC-4 直接缺陷时不修改代码、测试、BUILD 或依赖文件。
- 验证预算：本 worktree 的便携 Git LFS 水合、NuGet `-RestoreOnly` 与 HybridCLR 本地 libil2cpp Installer 各一次；正式演示首次仅一次且禁止 `-SkipBuild`。若单个 Player 已成功构建后仅运行阶段失败，只能在同一 HEAD、同一端口、同一完整产物与新证据均成立时按文档用 `-SkipBuild` 做一次受影响复验，绝不再次构建 Player。完成后只运行事务自测、严格演示证据复核和与回滚直接相关的既有窄测试，不运行统一 CI 或顶层完整质量门。
- 停止条件：官方工具版本、下载摘要或接入方式无法核验；环境恢复任一正式尝试在新证据下仍无法闭环；字体长度/raw/HEAD/index 任一漂移；事务恢复失败或出现本任务归属外状态项；演示需要第二次 Player 构建、Stage 7、其他工作区产物、Production 替代证据、代码范围扩大或新增权限；同一根因达到原始失败加两次有效复验；累计活跃执行达到 4 小时、第二次上下文压缩或 90 分钟检查点无法安全继续。
- Python 安全勘误：官方 [Python 3.13.15 发布页](https://www.python.org/downloads/release/python-31315/)确认它是 2026-08-05 发布的当前 3.13 维护版本，官方[版本支持表](https://devguide.python.org/versions/)确认 3.13 仍处 bugfix 支持；64 位 Windows embeddable ZIP 的官方 SHA-256 为 `d1f04d990aee1253d8569e8e5104e30fa9f5fa830899f14843448872d936a2cf`。本接力只允许把该 ZIP 放入仓库外任务级目录并通过进程 `PATH` 暴露 `python.exe`，不全局安装、不修改系统 Python、仓库依赖或版本锁。官方 [`http.server`](https://docs.python.org/3.13/library/http.server.html) 接口支持 `-m http.server <port> --bind 127.0.0.1 --directory <dir>`，并明确不适合 Production；因此只用于脚本已冻结的 loopback 静态文件夹具。

### AC-4 正式尝试与阻塞证据

- 本 worktree 环境恢复均按冻结预算一次完成：便携 Git LFS `3.7.1` ZIP SHA-256 为 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`，123/123 精确路径水合与两次对象 fsck 通过且字体零命中；NuGet `-RestoreOnly` 输出 `[NUGET_CLEAN_RESTORE_READY]`；既有 Installer 日志 `Logs/Stage9/Environment/hybridclr-install-ac4.log` 输出 HybridCLR `8.14.1` 完成标记，本地 `libil2cpp/hybridclr` 含 81 个文件。
- 仓库外 Python `3.13.15` embeddable ZIP 实测 SHA-256 精确等于官方值 `d1f04d990aee1253d8569e8e5104e30fa9f5fa830899f14843448872d936a2cf`；`python.exe` 自报 `Python 3.13.15`，文件 SHA-256 为 `85b71d8c6ec1905935f74be0c9869aae198d00e98f39df699ec66f9c5a84cecd`，`http.server --help` 同时确认 `--bind` 与 `--directory`。它尚未进入 Player 运行阶段，不构成任何 HTTP 请求证据。
- 正式演示从 2026-08-28T12:34:29Z 开始，外层事务快照 1237 个受跟踪文件并精确排除冻结字体。Windows Generate All、资源 ID/六包设置、v1 CodePackage 与唯一 Player 构建均通过；构建日志中的 `[STAGE3_DEMO_PLAYER_BUILD_SUCCEEDED]` 恰好一次。当前 `Builds/Stage3HotUpdateDemo/Player/Framework.exe` 为 667648 字节，SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`；整个 Player 目录含 1078 个文件、2750265120 字节，按演示脚本同算法得到目录指纹 `bbe249f7787f4917cd1e978948a499f511a1d3f5b31fff3063ce7a2829ed7e99`。
- Player 内嵌 `Framework_Data/StreamingAssets/tgf/BuildManifest.json` 的文件 SHA-256 为 `1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117`，内部 `manifestSha256` 为 `5d57ff99359ee81a75ec85a77984aff6e0891cdbb0b93bfe7951bf6bf2452f6f`，并绑定 `stage3-hotupdate-demo`、`Windows64`、`HostPlayMode`、`http://127.0.0.1:28765` 与源码提交 `05eb1ef07443bc43670a773b4f14c3cd6679fada`。这些哈希仅证明唯一 Player 半成品身份，不等于 AC-4 运行证据。
- `Remote/v1` 六包均完整生成且版本均为 `stage3-demo-v1`；按脚本同算法，Bootstrap/Code/Config/Content/Localization/Platform 指纹依次为 `6fd144b37dc20d416abfb353f7bf37e20c0942c2039e8c1d1a9c4a9e1d3fbe17`、`0365bcfbf4749928ccfb3cc4e8f5298b610745876e8f0bb3b90672773e3fd678`、`5f729295ce57b257bf13a657921b96b3ac9babf325a9c376af91c92d9adfade2`、`1441e17689ecaa9ae93b1c3733018d828754ccf513805d43ed2f940a67992015`、`ac79d128968bb84ddcddb5ab3405b886cba5fc2842cfae65988d38978d5e5d94`、`fe00a9abc18844a750a9d3e659207aedfbe398a0bd79a08236cba23ce5bbe889`。`Remote/v2` 也有六包，仅 CodePackage 版本为 `stage3-demo-v2` 且指纹变为 `0546a4d8364429301a0a6461eb6c680c2c1b25dc4417708aa677df33c69fc08b`，其余五包与 v1 指纹一致。
- 进入 data-v2 临时配置后，`Assets/Game/Editor/Stage3/Stage3ResourceIdGenerator.cs:81` 经 `Stage3YooAssetBuildGate.cs:151` 拒绝 `GameResourceIds.Generated.cs` 过期，`Stage3HotUpdateDemoBuilder.cs:214` 抛出异常。`Remote/data-v2` 虽存在六包目录，但六个版本和指纹逐一与 v1 相同，只是尚未替换的复制基线；ConfigPackage/ContentPackage v2 未构建，不能视为完整 data-v2。
- 失败发生在 Unity 构建器内部、启动 Python 本地服务之前。`demo-build.txt`、`summary.txt`、`v1-binding.txt`、`v2-binding.txt`、`data-v2-binding.txt` 以及三份运行结果均不存在；`[STAGE3_DEMO_BUILD_READY]` 为 0 次。不得把唯一 Player、半成品 v1/v2 目录或本地工具就绪冒充同 Player 热更新通过。
- 外层事务在失败后恢复 107 个受跟踪变化，审计记录 `restored=true`；`Artifacts/Stage9/AC4/transaction-audit.json` SHA-256 为 `c6ec6abe4afa7b3c06e3f8fa9fd90a1626de7c7a8e0e2b53ede6732b38fa383b`。构建日志 SHA-256 为 `6a46fc5ce91eed48b560652f4eb44ef365403f8573bb1d0345df0fb5833fe7ec`，调用日志 SHA-256 为 `7e12546672e60b9aaa60b93bb6df36c691be10347bd24857e0db0f4bd88a0123`。冻结字体仍为 350200 字节且 raw/HEAD/index 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；端口 `28765` 无监听，本任务 Unity 进程为 0。
- 不能直接使用现有 `-SkipBuild`：它要求完整的 `demo-build.txt`、v1/v2/data-v2 与路径/摘要身份，而本轮缺少 data-v2 和构建记录。再次非 `-SkipBuild` 会重置演示根并产生第二个 Player，违反冻结验收与验证预算。根监督任务已确认在本检查点提交后创建唯一独立后继，并只授权 Stage3 直接构建器缺陷、对应窄测试和必要续建入口；当前任务不得先行修改、手工伪造记录或包。
- 受影响验证已经收口：`pwsh -NoProfile -File Tools/CI/Test-FrameworkTrackedFileTransaction.ps1` 输出 `[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY]`；只读导入既有 `Read-Stage3StrictEvidenceRecord` 与 `Assert-Stage3SamePlayerDemoEvidence` 后，当前调用日志因缺少且不可能恰好包含一次 `[STAGE3_SAME_PLAYER_CODE_SWAP_OK]` 被严格门禁拒绝，输出 `[AC4_PARTIAL_EVIDENCE_REJECTED]`；HEAD、唯一 Player SHA、一次构建标记、精确失败调用链、事务恢复 107 项、冻结字体及状态归属复核输出 `[AC4_BLOCKER_EVIDENCE_READY]`。由于运行阶段从未开始且当前 A0 禁止修复构建器，既有回滚正负门禁未运行，不能宣称 AC-4 通过。

## 8. 上一里程碑不可变结论

- Stage 7 唯一正式矩阵 9/9 轮有效，分类为 `same-process-third-snapshot-stall`。
- Unity `6000.5.10f1` 同进程第三次原生 MemoryCapture 外部阻塞已经正式记录；schema 4 和提交 `136cff4cc5ca4e87ee7f815df4184c547a0eb0fd` 必须保留。
- 本任务不得通过重跑、增加等待/重试、改变 Player/C# 或复制旧产物重新解释该结论。

## 9. 治理账本

- 前序安全检查点冻结时间：2026-08-28T20:07:44+08:00；前序任务累计约 41 分钟、上下文压缩 2/2、直接子代理 3/3，均已收口，不在本接力继续运行或修改来源。
- 本独立接力从完整读取全局规范与长任务协议后重新计时，启动时间约为 2026-08-28T20:09:00+08:00；当前累计活跃执行约 45 分钟，未到累计 90 分钟治理检查点。
- 本接力上下文压缩 0/2；直接子代理 0/3。剩余工作紧耦合于同一 worktree 与单一构建进程，本接力不创建子代理。
- 已完成并验证 `AC-1`、`AC-2` 和 `AC-3`；`AC-4` 在唯一 Player 构建后真实阻塞；`AC-5`、`AC-6` 继续保持真实阻塞，`AC-7` 未运行。
- 唯一下一动作：根监督任务从本检查点创建唯一独立后继任务，并在新的 A0 中只授权 `Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs` 的直接缺陷、对应窄测试与必要的 fail-closed 续建入口；下一任务必须复用并核对上述 HEAD/Player/清单/远端包指纹，在不重建 Player 的前提下完成 data-v2 后继续原 AC-4。当前任务不创建后继，也不得修改这些文件、重新构建 Player或伪造 data-v2/绑定证据。
