# Unity 6.5 2D 游戏框架开发状态

更新时间：2026-08-29T00:09:38+08:00
任务结果：**Stage 9 Windows 发布链证据闭环未完成待续；当前 C2/A0 切片已建立 Development 归档回滚验证器和干净检查点 `1d4ac792ab012b8b90d90cfbd68fa3d031a41e6c`，但唯一一次正式链在 TGF Unity 协议原始字节同步前置失败。根因为 Windows 生成端写入 CRLF、仓库按 `.gitattributes` 强制 LF，而同步门逐字节比较；四项失败文件经 LF 归一化后内容完全一致。Player、Stage 7、BuildReport、正式归档与回滚冒烟均未启动，AC-6 Development 未闭合。事务恢复和冻结字体复核通过；AC-1 至 AC-4 冻结有效，AC-5 与 Release 归档继续受真实外部材料阻塞，AC-7、Stage 9 与 Framework A1 均未完成。**

## 1. 当前任务与单一目标

- 项目总目标保持不变：交付可打开、可维护、支持资源与代码热更新、跨平台构建、TGF 联网、测试和性能采样的 Unity `6000.5.10f1` 2D 框架。
- 项目总验收合同当前为 `A1`，来源仍为 `Docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md` 的阶段 0–9、必交付文件和 25.1–25.5 验收清单；未通过项不得降低、替换或删除。
- 当前唯一 `TaskKey`：`Framework + AC-6 Development 归档闭环 + A0 + Stage 9`。
- 当前任务等级为 `C2`；项目总合同仍为 `A1`，本任务只执行其中 AC-6 Development Windows 的 `A0` 编码切片，不代表 AC-6 Release、Stage 9 或 Framework 完成。
- 本切片唯一正式 cwd 为 `C:\Users\Administrator\.codex\worktrees\1758\Framework`，启动基线为 detached HEAD `f834190efd8e8980fe87e208780dff245cd7991b`；不得写入 `23ef` 或其他 worktree。
- AC-1 至 AC-4 作为冻结前置继续有效：AC-4 根因与收口提交分别为 `8135b5a9339b523418c686802603be3f6e6a0d0e`、`0400ecff257bce7ac4f24fce59179e908b8a30c9`，治理纠正提交为本切片起点；同一 Player 摘要 SHA-256 为 `60ff95f2add327c9af10458aa6a210a74e0a2251f4ddb59c623d97e2864423cf`，Player SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`。本切片不得重跑 AC-4、重建其 Player 或把旧 AC-4 工件迁入当前证据。

## 1.1 当前切片冻结验收合同 A0

### 单一结果

- 在当前 cwd 和当前 HEAD 上真实执行一次 `development-windows` 生成、测试、IL2CPP Player、平台冒烟、Stage 7 Editor/Windows Player 采集和正式归档链；取得可追溯的 Development 归档身份、内容闭包与隔离回滚证据后提交并停止。
- 该结果只把 `AC-6` 的 Development 部分改为“已验证”；Release 部分继续随 `AC-5` 阻塞，`AC-7` 不运行。

### 编号验收项

1. `AC6-D1`：迁移闸门保持成立。cwd、HEAD、Git 状态、冻结字体、Git LFS 3.7.1、三项环境缓存及相关进程均与 `MIGRATION_READY` 一致；旧 `Builds/`、`Bundles/`、`Artifacts/`、`Logs/`、`Library/`、Stage 7 和 AC-4 工件未迁入。
2. `AC6-D2`：归档工具阶段先形成干净中文检查点；同一正式链随后绑定执行时实际 HEAD（该提交必须以 `f834190efd8e8980fe87e208780dff245cd7991b` 为本切片起点）、Profile `development-windows`、BuildNumber/PackageVersion `stage9-ac6-dev-f834190` 的 Stage 7 Editor 与 Windows Player 证据。对应 BuildReport、实际 Player、内嵌 BuildManifest 和 Stage 7 证据身份必须一致。
3. `AC6-D3`：生成唯一正式归档 `Artifacts/Archives/stage9-ac6-dev-f834190/development-windows.zip`。归档内 `archive-manifest.json` 必须绑定相同 Profile、Target、BuildNumber、PackageVersion 和 sourceRevision；逐文件路径、大小、SHA-256 与 ZIP 内容闭合，无缺项、额外项、路径越界或重解析点，并包含 Player、六包 SBP/Builtin、双 BuildManifest、测试/构建报告、日志及本轮 Stage 7 Editor/Windows 证据。
4. `AC6-D4`：以该 ZIP 为唯一回滚输入，解压到当前仓库内隔离目录，重新验证清单闭包并从解包后的 `Player/TGFFramework.exe` 完成 Windows 完整启动冒烟；记录 ZIP、清单、解包 Player、冒烟日志及回滚验证报告 SHA-256，并证明原 ZIP 摘要不变。不得用原始 `Builds/` Player 冒充回滚启动。
5. `AC6-D5`：正式链结束后受跟踪文件事务恢复成功，冻结字体未被写入、覆盖、恢复或暂存；只提交本切片获授权的跟踪文件并使用中文提交信息。

### 正式执行预算与完成边界

- 唯一正式链固定使用 `TGF_CONNECT_PROFILER=1`、`TGF_SOURCE_REVISION=<正式执行前 git rev-parse HEAD 的 40 位小写提交>`、`TGF_BUILD_NUMBER/TGF_RESOURCE_VERSION/TGF_CODE_VERSION=stage9-ac6-dev-f834190`，并调用 `Tools/CI/Invoke-FrameworkCI.ps1 -ProfileId development-windows -PackageVersion stage9-ac6-dev-f834190 -RunStage7WindowsPlayerCapture`；只允许启动一次完整链，且不得通过脏工作树开关绕过阶段提交。
- 明确不传 `-RunStage3SamePlayerDemo` 与 `-RequireComplete`：前者会越界重跑 AC-4，后者会把 AC-4 未在本轮重跑导致的既有 `[FRAMEWORK_CI_PARTIAL_READY]` 当作当前 AC-6 失败。该部分标记不得冒充 AC-7 或完整 Framework 通过；本切片只以本合同 `AC6-D1` 至 `AC6-D5` 的独立证据判定。
- 若严格前置证明缺少 `HybridCLRData/LocalIl2CppData-WindowsEditor`，只允许通过项目既有 `TGF.Game.Editor.Stage0.Stage0DependencyInstaller.InstallHybridClr` 做一次环境准备并复核 HybridCLR `8.14.1`；不得升级版本或改变接入。
- 正式链开始后不得机械重跑。失败时只按受影响范围复验可与完整链解耦的失败项；若修复必须重新执行完整链、重建 Player、改变 Stage 7 判定语义或消费第二次正式归档预算，则保持未完成并停止交接。

## 2. 冻结验收合同 A1

| 编号 | 状态 | 验收项与证据边界 |
| --- | --- | --- |
| `AC-1` | 已验证 | 已从项目清单、锁文件和官方来源核对 Unity CLI `1.0.0-beta.5`、Unity `6000.5.10f1`、NuGetForUnity `4.5.0`、MessagePack `3.1.7`、HybridCLR `8.14.1` 与 YooAsset `2.3.19`；未调用本机不安全的 Git LFS `3.6.0`，仓库外便携 Git LFS `3.7.1` 的官方 ZIP 哈希、123/123 对象水合与 fsck 已通过，NuGet 精确恢复和 HybridCLR 本地 libil2cpp Installer 均一次通过。 |
| `AC-2` | 已验证 | Windows HybridCLR Generate All、六包 YooAsset SBP 和发布相容校验均通过；两次生成的 `BuildManifest.json` 字节一致，文件 SHA-256 为 `76ddf3de8e85da0857086547e8e4615d8427f5d0980656a67e150127dd75d0d1`，内部摘要为 `5a7ad78aee7edb54bdb9e8b0c684e88688552bad274fc136f4059e492dfebf7e`，并绑定 `development-windows`、`Windows64`、`stage9-windows-4c6a2a87` 与源码提交 `4c6a2a87d252a27828baf00881f1268bbdf1ae73`；事务恢复 118 个受跟踪变化后工作树干净，冻结字体未被写入。 |
| `AC-3` | 已验证 | `development-windows` 真实 IL2CPP Player 构建成功；schema 2 BuildReport 的实际平台、输出路径、内嵌清单、源码提交均匹配且为 0 error，Player SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`；本机启动严格得到身份、MessagePack AOT、完整就绪和安全关闭标记，未配置 TGF 端点只出现两次预期分支，进程正常退出。 |
| `AC-4` | 已验证 | Luban `4.11.0` 在 `.codex` worktree 下误过滤 sibling schema 目录的生产根因已通过精确 `game.xml` 与清单 LF 最小修复；正式输出为 8 个 C#、3 个 `.bytes`。迁移后续建只重建 data-v2 ConfigPackage/ContentPackage，ConfigPackage 清单列出 4 个资产、2 个 bundle 和三张运行时表；同一既有 EXE 已完成 v1/v2/data-v2 三轮运行，三份绑定、loopback HTTP 请求、正向摘要、live 恢复、缓存清理、端口与进程归零均通过，Player 未重建且 SHA-256 保持 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`。 |
| `AC-5` | 阻塞 | 当前进程未配置 Production HTTPS 资源根、WSS TGF 服务、Windows 签名钩子、受信证书 SHA-256 或时间戳 URL，因此未执行 `release-windows` 构建、外部 Authenticode 与签名后冒烟；保留全部原验收项，不使用示例地址、Mock、fallback 或未签名 Player 冒充通过。 |
| `AC-6` | 未完成（Development 正式链前置失败；Release 阻塞） | 当前切片已完成 `AC6-D1`、归档回滚验证器和干净检查点，但唯一正式链在 TGF Unity 协议同步前置失败；没有生成本轮 Player、Stage 7、BuildReport、ZIP 或回滚冒烟证据，故 `AC6-D2` 至 `AC6-D4` 未验证。事务恢复与字体复核有效，但不能替代完整 `AC6-D5`。Release 归档仍受 `AC-5` 上游真实材料阻塞。 |
| `AC-7` | 待验证 | 只执行一次本 Windows 里程碑冻结的最终完整质量门；结果、真实阻塞、工件哈希、Git 状态和下一动作写回本文件。只有全部 A1 验收项有有效证据、最终门通过、阻塞清零且存在对应提交时才可报告 Stage 9/A1 完成。 |

### 完成条件

1. `AC-1` 至 `AC-7` 全部为“已验证”。
2. Development 与 Release Windows 的真实构建、启动、身份、归档和回滚证据均绑定本任务提交。
3. 顶层 Windows 质量门通过，受跟踪文件恢复后工作树符合交付约定。
4. 当前任务获授权变更已经使用中文主题和正文提交。

### 阻塞条件

- 官方来源无法确认锁定工具的准确版本、支持状态或既有接入方式，或便携 Git LFS `3.7.1` 的下载哈希不等于官方发布值。
- Production HTTPS/WSS 服务、Authenticode 签名钩子、受信证书或时间戳材料缺失。
- Development 归档仍缺冻结合同要求的本轮 Stage 7 产物；已结束 AC-4 TaskKey 的“不重跑、不复制”范围限制只解释本任务为何未执行，不构成后继任务的外部阻塞。有权后继必须在自身明确范围和可追溯来源下满足原合同，不能以历史结论或其他工作区文件冒充本轮证据。
- Windows 上 `Tools/TGF/Sync-TGFUnityProtocol.ps1 -Check` 的原始字节门与仓库 LF 合同冲突：三份 C# 通过 `File.WriteAllLines`、`ProtocolBundle.sha256` 通过 `Export-TGFUnityProtocol.ps1` 的 `File.WriteAllLines` 生成 CRLF，而 `.gitattributes` 为文本强制 `eol=lf`；当前正式链因此无法越过 TGF 协议同步前置。
- Unity、HybridCLR、YooAsset 或 IL2CPP 在本机真实执行中出现不能在当前范围内消除的外部失败。

## 3. 明确非目标

- 不进入 Android、WebGL、iOS、四平台最终汇总 CI 或其他顶层里程碑。
- 已结束的 AC-4 TaskKey 不重跑 Stage 7；该运行禁令只属于本任务范围。有权后继可按新的明确 TaskKey 执行冻结的 Stage 7 合同，但仍不得修改其 Player/C#、schema 4、CaptureFlags、矩阵、等待、重试或判定语义，也不得把单快照冒充同进程三快照。
- 不启用 Entities，不升级 Unity、包、CLI、仓库依赖或系统级工具，不重构架构。Git LFS `3.7.1` 仅作为经官方安全公告要求的仓库外任务级便携工具，不安装到系统、不修改仓库依赖或版本锁、不提交工具文件。
- 不接入新的服务、平台、原生代码、通用框架、安全边界或持久状态机。
- 不伪造真实 TGF 服务、Production 资源、授权资产、签名材料或外部设备证据。

## 4. 文件与环境归属

### 允许写入

- 单一状态源：`DEVELOPMENT_STATUS.md`。
- 本切片只允许新增或修改 Development 归档回滚验证的窄工具 `Tools/Build/Test-DevelopmentWindowsArchiveRollback.ps1`、其直接静态合同测试 `Tools/Build/Test-ReleaseArchiveContracts.ps1`，以及本状态源。只有红测或正式链的可复现证据把首责点定位到 AC-6 归档编排时，才允许最小修改 `Tools/CI/Invoke-FrameworkCI.ps1`；其他跟踪文件不在归属内。
- 本轮可重现、被 Git 忽略的环境与工件：`Assets/Packages/`、`Tools/Luban/.cache/`、`Tools/Luban/.runtime/`、`HybridCLRData/`、`Library/`、`Builds/`、`Bundles/`、`Artifacts/`、`Logs/`、`Assets/StreamingAssets/yoo/`。
- 构建期间变化的受跟踪生成物只能由既有事务机制临时拥有，并必须按原始字节与 SHA-256 恢复；不得作为本任务实现提交。

### 禁止触碰

- `Tools/Stage7/`、`Assets/Game/AOT/Performance/Jobs/`、`Assets/Game/Editor/Stage7/` 及 Stage 7 Player/C#、schema 4、CaptureFlags、矩阵、等待、重试、判定语义与实施提交 `136cff4cc5ca4e87ee7f815df4184c547a0eb0fd` 的既有语义。
- `Assets/TextMesh Pro/Fonts/LiberationSans.ttf`：其工作区文件应保持 350200 字节，raw blob、HEAD 与 index 哈希应保持 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；不得提交、覆盖、还原或夹带。
- 三个历史 stash 不得应用：`9c4152bd7035a861ebbaaf045bf98cf4656a4862`、`7b90c95e63d60f2d7a420e95c2ff008bdeaab788`、`294bdf7f67e2adaade9c606e388f9d257ce5d300`。
- 不修改 Stage 7 Player/C#、schema 4、CaptureFlags、矩阵、等待、重试或判定语义；不启用 Entities，不升级 Unity、依赖或工具，不进入 Android/iOS/WebGL/MiniGame、真实 TGF 后续里程碑、AC-5、Release、签名或 AC-7 顶层最终质量门。
- 不读取或写入其他 worktree，不复制其他 worktree 的 Player、包、日志、报告、Stage 7 或 AC-4 运行工件，也不把同机其他任务进程和文件当作本轮证据。

### 仓库外任务级工具

- 只允许将官方 `git-lfs-windows-amd64-v3.7.1.zip` 下载到仓库外独立缓存；SHA-256 必须精确等于 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`。
- 只允许在本任务命令中通过绝对路径或进程级 `PATH` 调用其中的 `git-lfs.exe`；不得运行安装程序、`git lfs install`、全局配置修改或系统 Git 替换。
- 便携工具缓存不是项目工件，不得复制进仓库、不得提交，也不得改变 `Packages/manifest.json`、锁文件或任何依赖版本。

## 5. 验证预算与停止条件

- `development-windows` 正式完整链只允许一次，固定身份与命令见 `1.1`；不运行 `RunStage3SamePlayerDemo`、Release 或顶层完整质量门。
- 正式链前只运行能够阻止无效长链的最小充分前置：迁移/进程/字体复核、既有静态合同与回滚验证工具直接测试、HybridCLR 严格安装状态。NuGet 与 Luban 只复用逐文件哈希一致的迁移缓存，不重复执行已经冻结且未受影响的下载或恢复。
- 若 HybridCLR 本地 libil2cpp 缺失，只允许一次项目既有 Installer 环境准备；成功后只复核安装版本与目录，不把 Installer 成功冒充 Generate All、Player 或归档通过。
- 归档生成后允许对同一不可变 ZIP 重复执行受影响的纯验证命令，但不得重建 Player、六包或第二份正式归档；修复验证器时必须保留原 ZIP 与首次失败报告。
- 正式链失败后的局部修复只复验失败项和直接边界；需要第二次完整链时立即停止并交接，不得降低 `AC6-D1` 至 `AC6-D5`。
- 同一根因只允许原始失败和两次有效修复复验；第三次仍失败即停止叠加修复并交接。
- 外部服务、凭据或授权资产经环境配置核对和一次确认性验证后仍不可用，立即记录真实阻塞，不构造更多替代机制。
- 单任务累计活跃执行上限 4 小时；每 90 分钟运行治理检查点；上下文压缩上限 2 次。
- 本任务直接且不得派生的子代理已使用 2/3；二者均已结束，不再为失败收口增加子代理或顶层目标。
- 任一冻结字体身份漂移、Git 出现来源不明变更、相关进程/端口无法精确归属、需要写入禁止文件、需要从旧 worktree 取证、Stage 7 语义需要改变或累计预算触界，立即停止到安全状态并交接。

## 6. 启动现场与已知事实

- 当前唯一 worktree：`C:\Users\Administrator\.codex\worktrees\1758\Framework`，本切片启动时 detached HEAD 为 `f834190efd8e8980fe87e208780dff245cd7991b`；不得在 Codex 默认 cwd、`23ef` 或其他 worktree 读写、恢复、构建或测试。
- 2026-08-28T23:32:35+08:00 起的本任务只读复核确认 Git 干净、相关 Unity/Player/Python/dotnet 进程为 0；冻结字体长度 350200、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`，working raw、HEAD 与 index blob 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。
- 便携 Git LFS `3.7.1` 的 ZIP/EXE SHA-256 分别为 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`、`690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`，自报提交 `b84b3384`，本 cwd 的 `fsck --dry-run --objects HEAD` 通过；只允许进程级调用冻结绝对路径。
- 三项迁移缓存已在目标重新按逐文件相对路径、大小和 SHA-256 复核：`Assets/Packages` 为 58/2421533/`72ffdeba43df7ac3c5c09923d365c6dc97f1dd2d3366757a118f3a36f1f9215d`，`Tools/Luban/.cache` 为 2/2230588/`d3f314ae2387641bd4e4e728ba4e18f6bd44fa180eb5abce017025d03c13f4b7`，`Tools/Luban/.runtime` 为 155/6002879/`d090ab8318ffad67a1ff8c2094d71034b46fab01abba7bb78ae40a6de362498b`。
- `Builds/`、`Bundles/`、`Artifacts/`、`Logs/`、`Library/`、`Assets/StreamingAssets/yoo/` 和 `HybridCLRData/LocalIl2CppData-WindowsEditor` 均不存在；任何 Stage 7、Player、BuildReport、六包、归档与回滚证据必须由本 cwd 当前 HEAD 真实产生。
- 当前进程对 `TGF_RESOURCE_PRIMARY_URL`、`TGF_RESOURCE_FALLBACK_URL`、`TGF_SERVER_ENDPOINT`、`TGF_WINDOWS_SIGN_HOOK_PATH`、`TGF_WINDOWS_CERTIFICATE_SHA256` 和 `TGF_WINDOWS_TIMESTAMP_URL` 的只读核对均为未配置；`AC-5` 和 Release 归档已记录真实阻塞。
- 统一 `development-windows` 完整 CI 会硬绑定本轮 Stage 7 采集和当前 Stage 7 归档工件；已结束的 AC-4 TaskKey 未调用该完整模式，只使用仓库既有窄入口形成 AC-4 证据。这是可由有权后继按冻结合同推进的 Development 前置项，不是外部材料阻塞。

### 6.1 本切片正式执行结果

- 归档回滚工具阶段由中文提交 `1d4ac792ab012b8b90d90cfbd68fa3d031a41e6c` 收口，提交文件严格为 `DEVELOPMENT_STATUS.md`、`Tools/Build/Test-DevelopmentWindowsArchiveRollback.ps1` 和 `Tools/Build/Test-ReleaseArchiveContracts.ps1`；冻结起点 `f834190efd8e8980fe87e208780dff245cd7991b` 为其祖先，提交后工作树干净且两项直接合同复验通过。
- 唯一正式链以 `TGF_SOURCE_REVISION=1d4ac792ab012b8b90d90cfbd68fa3d031a41e6c`、Profile `development-windows`、BuildNumber/PackageVersion `stage9-ac6-dev-f834190` 和 `RunStage7WindowsPlayerCapture` 启动；没有传入 `RunStage3SamePlayerDemo`、`RequireComplete`、Release 或其他平台参数。
- 工作流门、1238 个文件的正式事务快照、包锁、参数绑定、归档合同、四平台冒烟合同、NuGet 恢复、Luban 负例/双生成/正式输出复核均先后通过。正式链随后在 `TGF 服务端与 Unity 契约同步` 退出码 1 停止，首个错误为 `MessageIds\TgfProtocolCatalog.Generated.cs` 原始字节漂移；Player 构建、Stage 7、六包正式输出、BuildReport、归档和回滚均未启动。
- 四项原始字节差异全部只来自换行：`TgfProtocolCatalog.Generated.cs` 为 2114/2143 字节、0/29 个 CRLF，SHA-256 `710eeb0fa95090c118c6019e28954b0336acdbdcbb83cd917d20a71cfda2658f`/`dd7b8eca589be113b439e14e11cf1d83f976345a17f102619f3b77d0213d0a84`；`TgfProtocolErrorCodes.Generated.cs` 为 681/698 字节、0/17 个 CRLF，SHA-256 `0eee4468599dc703da9b38ffd056d7bb90ecc5e130062f3226f1415d1450bdd9`/`b8f514a6330e40bf84c5b56b6753395ad2085ac2861b413639fae2da61b3428b`；`TgfProtocolFacts.Generated.cs` 为 1045/1063 字节、0/18 个 CRLF，SHA-256 `de97c9114e9abc6bc0267fb0350a2ffdf0d4282e99fbbd45319a6568b2186189`/`a199eba8e77c5de330e445f4741109d300e7a2965b3dc5c12fa94324a6fbe1fc`；`ProtocolBundle.sha256` 为 534/540 字节、0/6 个 CRLF，SHA-256 `9868b54b1c11d1037907a09e233095f8d76da415d6a9aa2f40ade20c2121ec93`/`96186c592bed97a395e0d34ff349df6bd1e6c2af462596cb234c858fa6f11579`。四项逐项 LF 归一化比较均为完全一致；其余六项协议同步文件原始字节一致。
- 事务审计 `Artifacts/BuildReports/tracked-file-transaction-development-windows.json` 为 1355 字节、SHA-256 `dd5e90782601fb4b63aa75a65541bf8edc211f635a738c2fcd9121580ad2559b`，记录 `workspaceInitiallyClean=true`、`changedFileCountBeforeRestore=0`、`restored=true` 和空的 `workspaceStatusAfterRestore`。结束后 BuildReport、Development Player、Stage 7 Editor/Windows 与正式 ZIP 路径均不存在，相关进程为 0；冻结字体仍为 350200 字节、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`，raw/HEAD/index blob 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。
- 失败首责在本切片未获授权的 `Tools/TGF/Sync-TGFUnityProtocol.ps1` 与 `Tools/TGF/Export-TGFUnityProtocol.ps1` 确定性换行合同，不在 AC-6 归档编排或回滚验证器。修复后必须重新启动完整链，当前切片的 1/1 预算已消费，因此按冻结停止条件不做越权修改、不做第二次正式链并安全交接。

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

- 本接力继续使用唯一 `TaskKey`：`Framework + AC-4 data-v2 清单生产根因 + A0 + Stage 9`；单一可交付结果仅为 `AC-4`。完成边界是：同一专用 Windows64 IL2CPP Host Player 只构建一次，v1/v2 代码行为与 data-v2 配置/普通资源均由该同一 EXE 真实切换，三份绑定、内嵌清单、当前 EXE、构建记录和最终摘要的 SHA-256/HEAD 身份一致，本轮 loopback HTTP 请求日志覆盖 CodePackage 以及切换前后的 ConfigPackage/ContentPackage，既有资源回滚正负门禁通过。
- 明确非目标：不重建 Development 正式 Player，不运行或修改 Stage 7，不增加等待或重试，不进入 Release、签名、归档、最终 Windows 质量门、Android、WebGL、iOS、Entities、依赖升级或架构重构；本地 HTTP 夹具只证明 Development 演示合同，不解除 `AC-5`。
- 文件归属：本接力只允许提交 `Tools/Luban/Config/luban.conf`、`Tools/Luban/Scripts/Invoke-Luban.ps1`、`Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs`、其直接 Stage3 EditMode 合同测试、必要的 `Tools/HybridCLR/Invoke-HotUpdateDemo.ps1` 与 `DEVELOPMENT_STATUS.md`；`Builds/Stage3HotUpdateDemo`、`Logs/Stage3Validation/HotUpdateDemo`、`Artifacts/Stage9` 及 Unity 既有忽略目录仅作为本轮证据。演示执行前必须建立受跟踪文件事务，并精确排除 `Assets/TextMesh Pro/Fonts/LiberationSans.ttf`；事务只能恢复非排除项的原始字节，字体只审计不写入。
- 验证预算：只使用既有 9 条 Stage3 fixture，执行一次只构建 ConfigPackage/ContentPackage 的 data-v2 续建；首次 `-SkipBuild` 三轮链在新发现的参数拆分缺陷处失败，保留失败证据并完成局部修复后只执行一次受影响复验。全部正式执行预算现已关闭；不得重建 Player、继续重跑、运行统一 CI 或顶层完整质量门。
- 停止条件：官方工具版本、下载摘要或接入方式无法核验；环境恢复任一正式尝试在新证据下仍无法闭环；字体长度/raw/HEAD/index 任一漂移；事务恢复失败或出现本任务归属外状态项；演示需要第二次 Player 构建、Stage 7、其他工作区产物、Production 替代证据、代码范围扩大或新增权限；同一根因达到原始失败加两次有效复验；累计活跃执行达到 4 小时、第二次上下文压缩或 90 分钟检查点无法安全继续。
- Python 安全勘误：官方 [Python 3.13.15 发布页](https://www.python.org/downloads/release/python-31315/)确认它是 2026-08-05 发布的当前 3.13 维护版本，官方[版本支持表](https://devguide.python.org/versions/)确认 3.13 仍处 bugfix 支持；64 位 Windows embeddable ZIP 的官方 SHA-256 为 `d1f04d990aee1253d8569e8e5104e30fa9f5fa830899f14843448872d936a2cf`。本接力只允许把该 ZIP 放入仓库外任务级目录并通过进程 `PATH` 暴露 `python.exe`，不全局安装、不修改系统 Python、仓库依赖或版本锁。官方 [`http.server`](https://docs.python.org/3.13/library/http.server.html) 接口支持 `-m http.server <port> --bind 127.0.0.1 --directory <dir>`，并明确不适合 Production；因此只用于脚本已冻结的 loopback 静态文件夹具。

### AC-4 首次正式尝试与原阻塞证据

- 本 worktree 环境恢复均按冻结预算一次完成：便携 Git LFS `3.7.1` ZIP SHA-256 为 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`，123/123 精确路径水合与两次对象 fsck 通过且字体零命中；NuGet `-RestoreOnly` 输出 `[NUGET_CLEAN_RESTORE_READY]`；既有 Installer 日志 `Logs/Stage9/Environment/hybridclr-install-ac4.log` 输出 HybridCLR `8.14.1` 完成标记，本地 `libil2cpp/hybridclr` 含 81 个文件。
- 仓库外 Python `3.13.15` embeddable ZIP 实测 SHA-256 精确等于官方值 `d1f04d990aee1253d8569e8e5104e30fa9f5fa830899f14843448872d936a2cf`；`python.exe` 自报 `Python 3.13.15`，文件 SHA-256 为 `85b71d8c6ec1905935f74be0c9869aae198d00e98f39df699ec66f9c5a84cecd`，`http.server --help` 同时确认 `--bind` 与 `--directory`。本接力随后只把它用于 `127.0.0.1:28765` 的静态文件夹具，实际 HTTP 请求证据见续建小节；它不构成 Production 服务证据。
- 正式演示从 2026-08-28T12:34:29Z 开始，外层事务快照 1237 个受跟踪文件并精确排除冻结字体。Windows Generate All、资源 ID/六包设置、v1 CodePackage 与唯一 Player 构建均通过；构建日志中的 `[STAGE3_DEMO_PLAYER_BUILD_SUCCEEDED]` 恰好一次。当前 `Builds/Stage3HotUpdateDemo/Player/Framework.exe` 为 667648 字节，SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`；整个 Player 目录含 1078 个文件、2750265120 字节，按演示脚本同算法得到目录指纹 `bbe249f7787f4917cd1e978948a499f511a1d3f5b31fff3063ce7a2829ed7e99`。
- Player 内嵌 `Framework_Data/StreamingAssets/tgf/BuildManifest.json` 的文件 SHA-256 为 `1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117`，内部 `manifestSha256` 为 `5d57ff99359ee81a75ec85a77984aff6e0891cdbb0b93bfe7951bf6bf2452f6f`，并绑定 `stage3-hotupdate-demo`、`Windows64`、`HostPlayMode`、`http://127.0.0.1:28765` 与源码提交 `05eb1ef07443bc43670a773b4f14c3cd6679fada`。这些哈希仅证明唯一 Player 半成品身份，不等于 AC-4 运行证据。
- `Remote/v1` 六包均完整生成且版本均为 `stage3-demo-v1`；按脚本同算法，Bootstrap/Code/Config/Content/Localization/Platform 指纹依次为 `6fd144b37dc20d416abfb353f7bf37e20c0942c2039e8c1d1a9c4a9e1d3fbe17`、`0365bcfbf4749928ccfb3cc4e8f5298b610745876e8f0bb3b90672773e3fd678`、`5f729295ce57b257bf13a657921b96b3ac9babf325a9c376af91c92d9adfade2`、`1441e17689ecaa9ae93b1c3733018d828754ccf513805d43ed2f940a67992015`、`ac79d128968bb84ddcddb5ab3405b886cba5fc2842cfae65988d38978d5e5d94`、`fe00a9abc18844a750a9d3e659207aedfbe398a0bd79a08236cba23ce5bbe889`。`Remote/v2` 也有六包，仅 CodePackage 版本为 `stage3-demo-v2` 且指纹变为 `0546a4d8364429301a0a6461eb6c680c2c1b25dc4417708aa677df33c69fc08b`，其余五包与 v1 指纹一致。
- 进入 data-v2 临时配置后，`Assets/Game/Editor/Stage3/Stage3ResourceIdGenerator.cs:81` 经 `Stage3YooAssetBuildGate.cs:151` 拒绝 `GameResourceIds.Generated.cs` 过期，`Stage3HotUpdateDemoBuilder.cs:214` 抛出异常。`Remote/data-v2` 虽存在六包目录，但六个版本和指纹逐一与 v1 相同，只是尚未替换的复制基线；ConfigPackage/ContentPackage v2 未构建，不能视为完整 data-v2。
- 该次失败发生在 Unity 构建器内部、启动 Python 本地服务之前；当时 `demo-build.txt`、`summary.txt`、三份 binding 与三份运行结果均不存在，`[STAGE3_DEMO_BUILD_READY]` 为 0 次。不得把当时的唯一 Player、半成品 v1/v2 目录或本地工具就绪冒充同 Player 热更新通过；后续续建结果见下一小节。
- 外层事务在失败后恢复 107 个受跟踪变化，审计记录 `restored=true`；`Artifacts/Stage9/AC4/transaction-audit.json` SHA-256 为 `c6ec6abe4afa7b3c06e3f8fa9fd90a1626de7c7a8e0e2b53ede6732b38fa383b`。构建日志 SHA-256 为 `6a46fc5ce91eed48b560652f4eb44ef365403f8573bb1d0345df0fb5833fe7ec`，调用日志 SHA-256 为 `7e12546672e60b9aaa60b93bb6df36c691be10347bd24857e0db0f4bd88a0123`。冻结字体仍为 350200 字节且 raw/HEAD/index 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；端口 `28765` 无监听，本任务 Unity 进程为 0。
- 当时不能直接使用 `-SkipBuild`：它要求完整的 `demo-build.txt`、v1/v2/data-v2 与路径/摘要身份，而该次尝试缺少 data-v2 和构建记录；再次非 `-SkipBuild` 又会产生第二个 Player。该结论触发了本独立接力对 Stage3 直接构建器缺陷、窄测试和 fail-closed 续建入口的精确授权，不代表当前仍停留在原失败点。
- 原受影响验证输出 `[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY]`、`[AC4_PARTIAL_EVIDENCE_REJECTED]` 与 `[AC4_BLOCKER_EVIDENCE_READY]`，证明当时运行阶段尚未开始、既有回滚门禁未运行。该历史结论已由下一小节的实际续建与三轮运行尝试推进，但 AC-4 仍须以正向 data-v2 绑定和摘要为准，不能宣称通过。

### AC-4 data-v2 续建、运行与新根因证据

- 本独立接力先以合同测试复现直接缺陷：8 条 Stage3 fixture 中既有 4 条通过、新增 4 条按预期失败。最小实现只在既有构建器加入 fail-closed `ResumeDataV2Build`，复用原验证、临时资源范围、SBP 与记录逻辑；`RemoteDataVariantAssetScope.Apply` 在临时资源生效和同步刷新后调用既有 `Stage3ResourceIdGenerator.Generate()`，再只构建 ConfigPackage/ContentPackage，退出范围时按原字节恢复生成文件并重新验证。续建入口不调用 `BuildPlayerOnce`、`GenerateAll` 或代码变体编译。
- PowerShell 只在一次性交接入口中核对固定 HEAD、Player/目录/内嵌清单/原日志/事务审计、v1/v2/data-v2 复制基线、受控工具差异、相关进程与端口，再明确调用续建入口；固定交接哈希没有进入产品公共 API。测试启动先后纠正重复 `-batchmode`、自动 `-quit` 与 GUI 未等待问题；PID `22952` 已自然退出并完成 XML/Git/字体核对，最终固定为已知 Unity Editor 的 `Start-Process -Wait`。最终报告 `Artifacts/TestResults/stage3-resume-cleanup-retest.xml` 为 8/8、0 失败、0 跳过，SHA-256 为 `08f0e1e33e7f446fe7ebccb9facce5a89d157a8a5f94101f43f01f973ede35e1`；没有把任何启动失败算作通过，也未运行统一 CI。
- 一次实际 data-v2 续建成功输出 `[STAGE3_DEMO_DATA_V2_RESUME_READY]`；`resume-build.log` 中 Player 构建标记为 0，原 `build.log` SHA-256 仍为 `6a46fc5ce91eed48b560652f4eb44ef365403f8573bb1d0345df0fb5833fe7ec` 且 Player 成功标记仍恰好一次。data-v2 的 Bootstrap/Code/Localization/Platform 四包与 v1 指纹相同；ConfigPackage、ContentPackage 版本均为 `stage3-demo-data-v2`，指纹分别为 `73d796f8164a142af6dfb0415503dd7c3a8527edd06c46149e609084aee15838`、`5d5c415af6065b84c94257a55855271cb60b25ee60b966d062d0b321a4a5be3f`。`demo-build.txt` SHA-256 为 `f00722d89c4e5829065323e0a50cf8ceda63ac1232292ccd39b6d14e9ae4ebae`，绑定原源码 `05eb1ef...`、续建检查点 `2e959f...` 与当时工具摘要 `7933a2c3dec071371ec8ec2bf266da272cdd231be5546ef86addb5bb619e2f59`。
- 唯一一次 `-SkipBuild` 使用同一个 `Framework.exe` 完成 v1 与 v2：`v1-result.txt`、`v2-result.txt` 分别以 `[STAGE3_CODE_SWAP_ACCEPTED]` 接受 `hotupdate-code-v1`、`hotupdate-code-v2`，SHA-256 分别为 `97fd5012441325a46d44d2e294463e294a96062ef5e3813f80059a76624e6a6e`、`011cf85924c33438d593e3bb44d02cc802819bf6c09e331d852e652a4b7dfbf9`，两份运行绑定均存在。HTTP 日志随后命中 `ConfigPackage_stage3-demo-data-v2.hash/bytes` 与 `ContentPackage_stage3-demo-data-v2.hash/bytes`，`server.stderr.log` SHA-256 为 `717bee30c16d2a393a31ffd4e3f7d332eccfc67ee85333ddc0ffb0862f86aa25`。
- data-v2 运行没有通过：`data-v2-result.txt` SHA-256 为 `5d14b3bdfe2d4baf56a1a071d900babd3b01f496b97cd5be7eb071079be44b3c`，标记为 `[STAGE3_REMOTE_CONFIG_CONTENT_UPDATE_REJECTED]`，直接原因是 `InvalidDataException: ConfigPackage 清单结构无效或清单版本不受支持`。运行日志随后明确记录 `ConfigContentTransactionRolledBack`，发布配置保持 `configVersion=1.0.0`、`configContentSha256=0d60097c6ec7117644aea1b9426f45fbc2bd3afa6b0e5747ea7f21a269c1fe66`；`data-v2-player.log` SHA-256 为 `fde24ae81a34c0ab5dba50c8157968991718c3ab29a20d83118716ce36955187`。这证明既有负门禁与事务回滚生效，但不证明 data-v2 正向发布通过。
- 失败后发现 Player 目录新增 `Framework_Data/yoo` 运行缓存且 `Remote/live` 仍是 data-v2；本接力先证明仅排除该缓存即可精确得到冻结目录指纹，再把失败缓存与 live 快照可恢复地移入 `Artifacts/Stage9/AC4Runtime`，并把 live 恢复为 v1。脚本的既有三轮运行段随后增加任务专用 `try/finally`，成功或失败均恢复 live 并清理本轮运行缓存，现有目录指纹门禁在清理后执行；该补丁仅做合同测试，未重跑三轮运行。
- 收口只读核对：唯一 EXE SHA-256 仍为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`，Player 目录指纹恢复为 `bbe249f7787f4917cd1e978948a499f511a1d3f5b31fff3063ce7a2829ed7e99`，内嵌清单文件/内部摘要/源码绑定仍为 `1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117`、`5d57ff99359ee81a75ec85a77984aff6e0891cdbb0b93bfe7951bf6bf2452f6f`、`05eb1ef07443bc43670a773b4f14c3cd6679fada`；live 与 v1 指纹相同，端口 `28765`、Unity/Framework/Python 进程均为 0。事务审计仍为 `c6ec6abe4afa7b3c06e3f8fa9fd90a1626de7c7a8e0e2b53ede6732b38fa383b`，冻结字体仍为 350200 字节且 working raw/HEAD/index 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。
- 首次 data-v2 失败收口当时，`data-v2-binding.txt` 与 `summary.txt` 均不存在，因此严格正向证据门禁当时正确拒绝 AC-4；失败后脚本清理补丁形成的三文件工具摘要 `eda42106834e90b9be83e9180c4361da911664f437ede10c5bcbc8729c79932d` 与当时 `demo-build.txt` 绑定摘要也不同。这一段只记录首次失败的历史事实，不是当前状态；后续根因修复和成功正向证据见下方两个收口小节，当前 AC-4 已验证。
- 该历史失败提出的下一动作是“定位并修复 data-v2 清单生产根因并完成 AC-4 三轮运行”；它已分别由提交 `8135b5a9339b523418c686802603be3f6e6a0d0e` 与 `0400ecff257bce7ac4f24fce59179e908b8a30c9` 完成。后继不得倒回该历史动作、重复 AC-4、重建第二个 Player 或再次消费本轮运行预算；应以 AC-1 至 AC-4 已验证及当前剩余验收项为新起点。

### AC-4 data-v2 清单生产根因修复阶段检查点

- 监督任务完成 `MIGRATION_READY` 后，本任务在唯一 cwd `C:\Users\Administrator\.codex\worktrees\23ef\Framework` 复核 HEAD `5f0af36ca74cbb28c1e1a9464dd48eb6a34547f4`、八个目录的文件数/总字节、红测 SHA-256 `828b720a3227ffabf0883ae2a22d2bb6affae78b3c439c2198b17f2f2b141227`、唯一 EXE、内嵌清单、`demo-build.txt` 与既有 8/8 XML，全部与冻结摘要一致；未读取或写入旧 worktree。
- 项目固定 Luban CLI `4.11.0`、提交 `c9f282c853502946852052cd1e145b1ea4825997` 与 Unity Runtime `1.2.0` 已再次从官方发布标签、官方仓库和 4.x 文档核验。官方调用合同仍是 `.NET 8+` 下使用 `dotnet Luban.dll --conf ... -t ... -c ... -d ...`，精确 XML 文件是受支持的 `schemaFiles` 输入，没有升级或替换第三方版本。
- 新增单条合同测试首次真实失败：`Artifacts/TestResults/stage3-data-v2-manifest-red.xml` 为 0/1，SHA-256 `eb053bd5b1cc2b5761c3840931e01fb5c57067ceec2bc333fcdfa8b7c399f7d4`；实际 `.bytes` 数量为 0，缺失 `game_tbconfigpackagemetadata.bytes`、`game_tbitemconfig.bytes`、`game_tbstarterloadout.bytes`。该结果排除了运行时误判，直接证明生产树为空。
- 根因由本地隔离复现、Luban `v4.11.0` 官方源码和两个独立只读核对共同确认：`Tools/Luban/Config/luban.conf` 原先以目录 `../Schema` 提供 sibling schema；`GlobalConfigLoader` 枚举后调用 `FileUtil.IsIgnoreFile`，因 sibling 不在配置目录前缀下而检查完整绝对路径，当前 worktree 的 `.codex` 路径段使唯一 `game.xml` 被当作隐藏路径过滤。Luban 因零 schema、零表而合法退出，`Invoke-Luban.ps1` 随后生成 `files: []` 与空树摘要。官方源码证据：[GlobalConfigLoader](https://github.com/focus-creative-games/luban/blob/v4.11.0/src/Luban.Core/GlobalConfigLoader.cs)、[FileUtil](https://github.com/focus-creative-games/luban/blob/v4.11.0/src/Luban.Core/Utils/FileUtil.cs)。
- 最小功能修复只把 schema 输入改为精确 `../Schema/game.xml`；该文件路径走 Luban 的精确文件分支，不进入目录忽略过滤，`dataDir=../Data` 保持不变。改工作目录、改 `-d bin`、绝对化仓库路径、修改运行时或复制三表合同到 Builder 均不是必要方案，未实施。
- 受影响正式输出检查首次证明 8 个 C# 与 3 个 `.bytes` 已逐文件一致，但清单在 Windows 下写出 28 个 CRLF、冻结正式清单为 29 个 LF。既有 `Test-LubanFormalOutputs.ps1` 对清单执行逐字节 SHA-256，故不能把该失败降级为语义相同；`Invoke-Luban.ps1` 已在既有 JSON 写入点固定为 LF、UTF-8 无 BOM。修复后的正式清单与现场清单 SHA-256 均为 `b1892d8e26ca00c61fef2d4c1232e9c44e0e4c34628836ad78dea2d8384a76fe`，脚本输出 `[FRAMEWORK_LUBAN_FORMAL_OUTPUTS_READY]`。
- 修复后单条合同测试 1/1 通过，报告 SHA-256 `79a027f5c76db5c2e8d7325f48f40b7a204f5a0198e41bd941f76fffe3fac4b9`；最终受影响 Stage3 fixture 为 9/9、0 失败、0 跳过，`Artifacts/TestResults/stage3-data-v2-root-fix.xml` SHA-256 `ab784f415327e47cf2de51b0d659fdeaa011c8b496f1f9d9cb633d0487ed1883`。独立只读审查无阻塞发现，未运行统一 CI 或顶层完整质量门。
- 本阶段没有调用 `BuildPlayerOnce`、`GenerateAll`、YooAsset 全六包构建或 Player；唯一 EXE SHA-256 仍为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`，内嵌清单 SHA-256 仍为 `1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117`。本根因阶段已由中文提交 `8135b5a9339b523418c686802603be3f6e6a0d0e` 收口，后续续建与三轮运行结果见下一小节。

### AC-4 修复后续建与三轮运行收口

- 迁移后续建门禁已改为锁定当前检查点 `8135b5a9339b523418c686802603be3f6e6a0d0e`、既有唯一 Player/目录/内嵌清单、事务审计、已迁移失败记录 SHA-256 `f00722d89c4e5829065323e0a50cf8ceda63ac1232292ccd39b6d14e9ae4ebae` 与失败 data-v2 六包指纹；不再伪造未迁移的原始 `build.log`。受控工具摘要同时纳入 Luban 配置与生成脚本。门禁修复后的 Stage3 fixture 为 9/9，`Artifacts/TestResults/stage3-data-v2-resume-gate.xml` SHA-256 为 `e2810953e4f0e05b91c66501172cbd32a52a5b459bf355a1b17a5071cd724c19`。
- 唯一一次修复后 data-v2 续建输出 `[STAGE3_DEMO_DATA_V2_RESUME_READY]`；`resume-build.log` SHA-256 为 `07c1141d19a7925713e03791e95593a998056040b2ca95d7c2a98bef91f55469`，成功标记 1 次、Player 构建标记 0 次。ConfigPackage/ContentPackage 版本均为 `stage3-demo-data-v2`，最终指纹分别为 `8ab6dbe08d0de70c3250d35c5fee3c9828a2051ab5b5aeefddb00f2899b1ec72`、`d50b6fc0014efadf5e0c79d418da06318b5a57085a9471d0b96a13f161bbbfac`；其余四包与 v1 精确一致。ConfigPackage 清单有 4 个资产、2 个 bundle，包含清单及三张 `.bytes`，运行时内容摘要为 `992c5c60d3b75c33b9dbfcf0e2f85af0c88097322680da1f5b7aba326affa9ac`。
- 首次三轮运行的 v1/v2 均通过，但 data-v2 以退出码 42 拒绝；保留的 `data-v2-content-marker-argument-red-result.txt`、Player 日志与 HTTP 日志 SHA-256 分别为 `b8a4bdf621fb90b480a85c92f1c60ff8e712106c2f1f605ee19df24cb9be9158`、`7c1eb0a6d7b5cf08f3125aeffc6a906952536c90e7962bec7ca8ac897fc78276`、`7f56a53c54eaa91af6673b2b951b2509a1ef13fe136348f759c1c3d44e0d0518`。包报告与 bundle 字节已证明 v2 标记存在，HTTP 也下载该 bundle；首责点是 `Start-Process -ArgumentList` 未给含空格的中文标记加引号，运行时只取得参数名后的首个词。修复只在该参数值外加引号并增加直接源码合同断言，未修改运行时、包结构或 Player；最终受影响测试仍为 9/9，`stage3-data-v2-runtime-argument-fix.xml` SHA-256 为 `06f6352bead87a54b014374b9dbd2ec72a91382c221d8f777c7f9fd0efa2bc3e`。
- 参数修复改变受控工具字节后，先把 Builder 原始记录完整保留为 `Artifacts/Stage9/AC4/demo-build-before-runtime-argument-fix.txt`，SHA-256 `ab83cf3b161378d80b2e2ffe9949dfdfa70117192732afc8b5a7e4c9ed3a175b`；随后只把当前 `demo-build.txt` 的 `resumeToolingSha256` 从 `d3969fcdd02fcca994b9bb6ecad539954fe14baf6943fabd73ada089527740e0` 重绑为当前五文件摘要 `8b666f8e274f77860ae5957783dd117ef30fee8a9af5c180a2a7dd2e873bbd3f`，其余记录字段逐行相同并保持 CRLF、UTF-8 无 BOM。最终记录 SHA-256 为 `affacbdceed19269d84adff0b799b4c4778fab40711d5d0c256828b506f4dd08`，不改写历史迁入记录或 Player/包结果。
- 受影响复验由同一 EXE 得到 `[STAGE3_SAME_PLAYER_CODE_SWAP_OK]` 与 `[STAGE3_SAME_PLAYER_CONFIG_CONTENT_SWAP_OK]`。`summary.txt`、v1/v2/data-v2 结果 SHA-256 分别为 `60ff95f2add327c9af10458aa6a210a74e0a2251f4ddb59c623d97e2864423cf`、`97fd5012441325a46d44d2e294463e294a96062ef5e3813f80059a76624e6a6e`、`011cf85924c33438d593e3bb44d02cc802819bf6c09e331d852e652a4b7dfbf9`、`84938f759bb7b2c230a6f41e269debd73ddd615a371bd0d5506dac3a058dc7a0`；三份 binding SHA-256 为 `7f6843425da697c008d3fd3f2d50311c22ee6904c57a3a3ffadc5e0134bcadf9`、`7e2cebab9a0961d7a0c2712fd8788db90274f43845986c3c4583d5c9418abc36`、`7f5e4564df0fb5d13e2b966d7f285d8dce39a372ee61565ddd9ff07d42572b9d`。HTTP 日志命中 CodePackage v2 及 ConfigPackage/ContentPackage data-v2 的 hash、bytes 与 bundle，`server.stderr.log` SHA-256 为 `4cb61b5192738307a9d1b063fe2b72f1c1c823e2feb7b18fa92d23db2a9b4fd0`。
- 最终只读门禁通过：唯一 EXE、Player 目录和内嵌清单文件仍分别为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`、`bbe249f7787f4917cd1e978948a499f511a1d3f5b31fff3063ce7a2829ed7e99`、`1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117`；live 六包与 v1 逐包一致，`Framework_Data/yoo` 不存在，端口 28765 和相关 Unity/Framework/Python 进程均为 0。冻结字体保持 350200 字节、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`，working raw/HEAD/index blob 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；`git diff --check` 通过。AC-4 因此改为已验证，但 AC-5 仍受真实外部材料阻塞，AC-6 的 Development 归档仍待后继推进且 Release 归档随 AC-5 受阻；这不代表 AC-7、Stage 9 或 Framework 完成。

## 8. 上一里程碑不可变结论

- Stage 7 唯一正式矩阵 9/9 轮有效，分类为 `same-process-third-snapshot-stall`。
- Unity `6000.5.10f1` 同进程第三次原生 MemoryCapture 外部阻塞已经正式记录；schema 4 和提交 `136cff4cc5ca4e87ee7f815df4184c547a0eb0fd` 必须保留。
- 本任务不得通过重跑、增加等待/重试、改变 Player/C# 或复制旧产物重新解释该结论。

## 9. 治理账本

- 当前 TaskKey 从 `MIGRATION_READY` 后首次任务动作 2026-08-28T23:32:35+08:00 起计；等待协调消息的时间不计入活跃执行。第一次 90 分钟治理检查点到累计活跃约 90 分钟时执行，4 小时为强制安全交接边界。
- 当前上下文压缩 1/2；第一次压缩后不再增加任何顶层目标，只继续已冻结的 AC-6 Development 归档闭环。直接且不得派生的子代理 2/3；`smoke_contract` 已完成 Windows 冒烟入口只读核对，`archive_review` 已完成归档工具只读审查，二者均未派生且已结束。审查发现的跟踪文件干净身份与 Stage 7 `buildProfile` 两项阻塞均已做窄修复。
- `AC-1` 至 `AC-4` 继续作为冻结有效前置；`AC-5` 阻塞；`AC-6` 的 Development 因正式链前置失败而未完成，Release 阻塞；`AC-7` 未运行。Stage 9 与 Framework A1 均不得宣称完成。
- 当前正式执行预算：HybridCLR Installer 1/1 已成功，日志 SHA-256 为 `060fade36e1ec40583f097a91f830f9287e75838defd9de0f6ecb0f729522978`，本地安装目录 7826 个文件且 `libil2cpp/hybridclr` 为 81 个文件；`development-windows` 完整链 1/1 已在 TGF 协议同步前置失败，Development 正式归档 0/1，隔离回滚启动 0/1。Installer 引起的单一 URP RuntimeSettings 序列化漂移已按原 13 项精确恢复，正式链事务恢复、冻结字体和相关进程复核通过。
- Development 归档回滚验证器已完成 ZIP 路径/大小写/重解析点拒绝、schema 2 身份、清单内容闭包、六包 SBP/Builtin、BuildReport/三份 BuildManifest、Stage 7 Editor/Windows 身份、隔离解包 Player 冒烟、前后摘要与进程归零合同；直接负例先红后绿。两项审查阻塞修复后，`Test-ReleaseArchiveContracts.ps1`、`Test-PlayerSmokeContracts.ps1` 与 `git diff --check` 均通过，冻结字体长度、SHA-256、raw/HEAD/index blob 和相关进程再次复核通过。
- 唯一下一动作：由长期协调任务创建新的获授权前置修复切片，在不改变协议内容的前提下使 `Tools/TGF/Sync-TGFUnityProtocol.ps1` 与 `Tools/TGF/Export-TGFUnityProtocol.ps1` 在 Windows 确定性写入仓库要求的 LF，并加入原始字节回归合同；形成干净中文提交后，再由新的 AC-6 Development 切片取得新的 1/1 正式链预算。本任务不得自行创建后继或继续运行。
- 本 TaskKey 已到达正式链失败后的强制安全交接边界；状态源完成中文提交后停止。不得把当前前置通过项、事务恢复或回滚验证器合同冒充 `AC6-D2` 至 `AC6-D5`、AC-7、Stage 9 或 Framework A1 完成。
