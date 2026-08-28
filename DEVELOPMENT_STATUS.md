# Unity 6.5 2D 游戏框架开发状态

更新时间：2026-08-29T07:04:38+08:00
任务结果：**当前 `A0/C2`“AC-6 Development 正式归档闭环”接力已完整通过 `AC6-D1`：四缓存源/目标 239 个文件逐项一致且全部受 Git 忽略；冻结 Git/LFS 身份、transport 自测、122 个共享对象、123/123 index-preserving 水合、6204162 helper 后置状态、Unity `6000.5.10f1` 冷导入、HybridCLR `8.14.1` 本地 libil2cpp 与四入口 20 项工程闭包均已验证。唯一正式链 `1/1` 随后在受跟踪事务建立前以退出码 1 fail closed，首错为进程环境未显式设置 `TGF_CONNECT_PROFILER=1`；没有启动 Unity、Player、Stage 7、六包、BuildReport、归档或回滚，也没有产生 Builds/Bundles/Artifacts/正式 ZIP。失败后 helper、真实 index/config/18 hooks、进程与 8081/8082 均保持清洁，临时脚本/repo/staging 已按 GUID 边界清零。`AC6-D2` 至 `AC6-D5` 未通过，AC-6 Development 继续未完成；Release 继续受 AC-5 真实 Production HTTPS/WSS、签名、证书与可信时间戳材料阻塞，AC-7、Stage 9 与完整 Framework A1 均未完成。**

## 1. 当前任务与单一目标

- 项目总目标保持不变：交付可打开、可维护、支持资源与代码热更新、跨平台构建、TGF 联网、测试和性能采样的 Unity `6000.5.10f1` 2D 框架。
- 项目总验收合同当前为 `A1`，来源仍为 `Docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md` 的阶段 0–9、必交付文件和 25.1–25.5 验收清单；未通过项不得降低、替换或删除。
- 当前唯一 `TaskKey`：`Framework + AC-6 Development 正式归档闭环 + A0 + Stage 9`。
- 当前验收版本/等级为 `A0/C2`；项目总合同仍为 `A1`。本任务只验收 `AC6-D1` 至 `AC6-D5` 的 Development 正式链、正式 ZIP 与隔离回滚，不进入 AC-5、Release、AC-7、Stage 9 顶层最终门、其他平台或完整 Framework A1 收口。
- 本切片唯一正式 cwd 为 `C:\Users\Administrator\.codex\worktrees\0a92\Framework`，启动基线为 detached HEAD `6204162606f94603abd1866107255314a9dec410`，唯一父提交为 `3a6fa5f7aa38c7113b3e75c2396a9db654855038`。`MIGRATION_READY` 闸门确认 cwd、提交拓扑、分支、相关进程、8081/8082 与共享 helper 状态全部成立；本切片只从正式项目目录迁移四份锁定缓存，没有读取、重建或取证已删除的 `0bea` Worktree。
- AC-1 至 AC-4 作为冻结前置继续有效：AC-4 根因与收口提交分别为 `8135b5a9339b523418c686802603be3f6e6a0d0e`、`0400ecff257bce7ac4f24fce59179e908b8a30c9`；`f834190efd8e8980fe87e208780dff245cd7991b` 只是历史治理祖先，上一正式归档切片真实起点为 `486297b83e31007a3d8fb909602fe61a4fe3c930`。上一脚本修复切片真实起点为 `90edc04225f1dcb3367b97ddc620a0b889593097`，父提交为 `486297b83e31007a3d8fb909602fe61a4fe3c930`。同一 Player 摘要 SHA-256 为 `60ff95f2add327c9af10458aa6a210a74e0a2251f4ddb59c623d97e2864423cf`，Player SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`。本切片不得重跑 AC-4、重建其 Player 或把旧 AC-4 工件迁入当前证据。

## 1.1 上一 `c25f` Worktree 冷导入与 PrepareOnly 环境验证切片冻结验收合同 A0

- 本小节保留上一环境验证切片的既有测试事实；其中“当前 Worktree”均指当时的 `c25f` Worktree。该切片没有从其他 `.codex\worktrees` 取证或复制，只从正式项目目录 `E:\aiproject\UnityProject\Framework` 复制了两份经授权且逐文件身份一致的缓存；本勘误不改变其 Unity、`dev-generated` 或 `PrepareOnly` 验证结论。

### 单一结果

- 只迁移逐文件身份一致的 `Assets/Packages` 与 `Tools/TGF/.cache/toolchain`，仅用仓库外便携 Git LFS `3.7.1` 水合当前 checkout；不迁移其他 Worktree 工程文件、Library、秘密或运行工件。
- 锁定 Unity `6000.5.10f1` 只启动一次，以当前 Worktree 为 `-projectPath` 完成真实冷导入并自然退出；工程文件与 Library 只能由本次导入生成。
- 使用项目已锁定且已从官方来源核验的 `tgfctl v2.2.0`，按冻结清单与初始化脚本参数，在当前被 Git 忽略的缓存目录内原子生成并验证 `security=dev-generated` 临时参考项目；秘密只做路径级复制和 Git 忽略检查。
- 只运行一次既有 `pwsh -NoProfile -File .\Tools\TGF\Test-TGFUnityIntegration.ps1 -PrepareOnly`，取得静态编译、参考服、鉴权、协议冒烟和最终准备标记；随后确认进程、端口与短期凭据清零。
- 该结果只闭合 AC-6 Development 的 Worktree 工程环境、本地凭据与 `PrepareOnly` 前置，不运行或替代 AC-6 正式链、Player、Stage 7、BuildReport、归档、Release、AC-7 或其他平台。

### 编号验收项

1. `ENV-1`：独立复核 cwd、detached 起始提交、冻结字体隔离、迁移前无 `.csproj`/Library/`.env.dev`、Unity 与 8081/8082 清洁；两份锁定缓存源/目标逐文件长度与 SHA-256 一致。
2. `ENV-2`：便携 Git LFS `3.7.1` 本地对象 fsck 与 123/123 水合通过；唯一一次 Unity `6000.5.10f1` 冷导入退出码为 0，完整工程闭包无其他 Worktree 路径且静态依赖均存在。
3. `ENV-3`：从冻结清单和初始化脚本取得唯一生成参数；同一已核验绝对路径的 `tgfctl v2.2.0` 原子生成临时项目并通过同路径 `verify`，临时 `.tgf-scaffold.json` 八项非秘密身份逐项一致；`.env.dev` 只做路径级复制与 Git 忽略检查。
4. `ENV-4`：既有 `Test-TGFUnityIntegration.ps1 -PrepareOnly` 不加跳过参数且只运行一次，退出码为 0，静态编译、参考服、鉴权、协议冒烟、`[TGF_PROTOCOL_SMOKE_READY]` 和 `[TGF_UNITY_INTEGRATION_PREPARED]` 均有真实标记。
5. `ENV-5`：验证后 Unity、Player、参考服、协议冒烟与短期令牌签发进程、端口 8081/8082 和 `credential.tmp` 全部清零；受跟踪文件只允许本状态源，使用中文提交信息收口。

### 执行预算与完成边界

- Unity 启动预算固定为 1/1，`PrepareOnly` 为 1/1；不得启动第二次 Unity、Player 或上游 `development-windows` 正式链。
- 只允许写入当前 Worktree 自行生成且被忽略的 Library/工程文件、两份锁定缓存、LFS 工作区实体、TGF 临时脚手架与测试日志、`Server/TGFReference/.env.dev` 和本状态源；不修改功能代码、脚本、包清单、锁文件或冻结生成内容。
- 首个真实失败项即为本切片停止扩张点；不应用 stash，不升级或替换 Unity、TGF、Go、protobuf、NuGetForUnity 或其他依赖，不修改冻结字体、协议内容、Stage 7 语义或其他里程碑文件。

## 1.2 上一 AC-6 Development 正式归档切片冻结验收合同 A0

### 单一结果与非目标

- 唯一目标仍是由同一条 `development-windows` 正式链生成绑定执行前 HEAD、Profile、BuildNumber 与 PackageVersion 的 Stage 7 Editor/Windows、Development IL2CPP Player、平台冒烟、schema 2 BuildReport、六包、正式 ZIP 与逐文件归档闭包，再以该 ZIP 为唯一输入完成隔离回滚 Player 冒烟。
- 不处理 WechatPlatform，不回放 AC-4，不进入 AC-5、Release、AC-7、Stage 9 顶层最终门或完整 Framework A1 收口；不修改功能代码、Stage 7 Player/C#、schema 4、CaptureFlags、矩阵、等待、重试或判定语义。

### 编号验收项

1. `AC6-D1`：迁移闸门保持成立。cwd、HEAD、Git 状态、冻结字体、Git LFS `3.7.1`、四份环境缓存及相关进程均与 `MIGRATION_READY` 一致；`.csproj`、`Library`、`.env.dev`、HybridCLRData、Builds、Bundles、Artifacts、Logs、Stage 7、AC-4 运行工件和秘密均不得迁入。
2. `AC6-D2`：同一正式链绑定 HEAD `486297b83e31007a3d8fb909602fe61a4fe3c930`、Profile `development-windows`、BuildNumber/PackageVersion `stage9-ac6-dev-486297b8`，生成身份一致的 Stage 7 Editor/Windows Player、Development IL2CPP Player、平台冒烟和 schema 2 BuildReport。
3. `AC6-D3`：生成唯一正式归档 `Artifacts/Archives/stage9-ac6-dev-486297b8/development-windows.zip`；归档清单绑定相同 Profile、Target、BuildNumber、PackageVersion 与 sourceRevision，逐文件路径、大小、SHA-256 与 ZIP 内容闭合，并包含 Player、六包、BuildManifest、报告、日志及本轮 Stage 7 证据。
4. `AC6-D4`：以该 ZIP 为唯一回滚输入，在仓库内隔离目录重新验证清单闭包并从解包后的 `Player/TGFFramework.exe` 完成 Windows 冒烟；记录 ZIP、清单、解包 Player、日志与回滚报告身份并证明 ZIP 摘要不变，不得使用原始 Player 冒充回滚。
5. `AC6-D5`：正式链结束后受跟踪文件事务恢复成功，冻结字体未被读取、哈希、写入、覆盖、恢复或暂存；只提交本切片获授权的 `DEVELOPMENT_STATUS.md` 并使用中文提交信息。

### 执行预算与历史结果

- 唯一正式链预算保持 0/1 已用；HybridCLR Installer/Unity 环境准备 0/1，归档回滚验证 0/1。`tgfctl init`、`tgfctl verify`、`Test-TGFUnityIntegration.ps1 -PrepareOnly` 与 `-RunNetworkIntegration` 在本切片均为 0。
- 四缓存与 LFS 水合提供了 `AC6-D1` 的部分环境证据，但真实 index 内部身份变化及既有脚本不支持冻结字体隔离，使完整正式链前置阻塞；`AC6-D1` 不宣称完整通过，`AC6-D2` 至 `AC6-D5` 均未开始。
- 首个真实阻塞即为停止扩张点。本切片不运行 Installer、Unity、Player、测试、构建、正式链或回滚，不修改脚本，不恢复、重建或刷新冻结字体的 index 条目，也不创建后继任务。LFS 水合后的后续 index 变化只允许来自对 `DEVELOPMENT_STATUS.md` 的显式暂存和提交。

## 1.3 当前冻结字体 no-read Git 隔离合同修复 A0

- 共享合同：`FrameworkPathContracts.ps1` 返回唯一冻结相对路径，并以 `ProcessStartInfo.ArgumentList` 调用 Git status；参数固定包含 `--`、`.` 与 `:(top,literal,exclude)<relative>`，子进程环境先移除全部继承 `GIT_*`，再只设置 `GIT_OPTIONAL_LOCKS=0`，父进程环境保持不变。
- 消费者：CI 的初始/最终默认未跟踪语义、中段与事务审计的 `--untracked-files=all`、Development 回滚的 `--untracked-files=no`，以及 Stage 7 Editor/诊断两个 `all` 状态门均复用同一共享函数和冻结清单；`FrameworkWorkflowGate.ps1` 未修改，原 Git 环境拒绝合同保持。
- 事务：排除判断发生在任何文件状态、存在性、属性、内容或摘要访问前；排除记录只含 `path` 与 `excluded=true`，baseline 只保留排除数量与路径，变更审计和恢复仅遍历普通 entries。
- 红测：生产实现修改前，`pwsh -NoProfile -File .\Tools\CI\Test-FrameworkTrackedFileTransaction.ps1` 以退出码 1 失败，首错为缺少 `Get-FrameworkFrozenGitStatusExcludedRelativePaths`。
- 绿测：同一直接合同最终通过；Windows `FileShare.None` 独占锁期间，共享状态、事务建立、变更查询与恢复均未读取冻结夹具，非排除跟踪变化和额外未跟踪文件按 `all`/`normal`/`no` 原语义暴露或隐藏。临时真实 index 在全部关键节点保持长度 `1417`、UTC mtime `2026-08-28T19:19:22.4727546Z`、SHA-256 `fe79dd6dcb5a90d8ae9ee9ce82a9782692d75369b9d261c429fcd8e039aad33c` 完全一致。
- 受影响合同：`Test-ReleaseArchiveContracts.ps1` 输出 `[FRAMEWORK_RELEASE_ARCHIVE_CONTRACT_READY]`；既有 ZIP 父目录越界负例、身份、闭包、解包 Player 与冒烟静态合同保持。`Test-Stage7WindowsPlayerCaptureContract.ps1` 输出 `[FRAMEWORK_STAGE7_WINDOWS_CAPTURE_CONTRACT_READY]`，没有运行 Stage 7 或 Player。
- 上一 `e730fedf6be9fe1e123e9e501595a7406620d6ee` 脚本修复切片的静态质量门：9 个修改 PowerShell 文件 AST 解析通过；允许路径 `git diff --check` 通过。该历史切片的正式字体身份只沿用协调闸门外部记录，没有读取内容、重新哈希、写入、恢复、刷新其 index 条目、暂存或提交。
- 正式链仍为 0/1，Installer、Unity、Player、Stage 7、BuildReport、正式 ZIP 与回滚正向冒烟均为 0。下一正式 Worktree 必须另行使用便携 Git LFS `3.7.1` 的 index-preserving `smudge` 环境方案，先证明 123/123 水合且真实 index 的长度、mtime、SHA-256 身份不变；禁止再用 `git-lfs checkout`。本任务不执行该方案。

## 1.4 上一 `f8af` AC-6 Development 正式归档闭环首错收口 A0

- `MIGRATION_READY` 后，四份迁移目标均在复制前不存在。源/目标逐文件清单完全一致：`Assets/Packages` 为 58 文件、2421533 字节、manifest `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；`Tools/TGF/.cache/toolchain` 为 24 文件、27833420 字节、manifest `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`；`Tools/Luban/.cache` 为 2 文件、2230588 字节、manifest `20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`；`Tools/Luban/.runtime` 为 155 文件、6002879 字节、manifest `5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`。239/239 个目标文件均受 Git 忽略。
- 便携 `git-lfs.exe` SHA-256 为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`，自报 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`。HEAD 小 blob/pointer 扫描得到 123 条路径、122 个唯一 OID、33187108 期望实体字节、冻结字体 0 命中；122 个共享 LFS 对象均逐一通过期望长度与 OID/SHA-256 验证。以上仅为水合前置证据，不是 123/123 工作文件水合证据。
- 首个真实失败仅发生在新增的冗余取证：`git check-attr --source=HEAD --stdin filter` 命令自身退出码为 0，但筛选得到 0 条 LFS 路径、冻结字体 0 命中，随后合同断言因期望 123 条而以退出码 1 停止。协调 Worktree 随后独立只读复现且没有在 `f8af` 重跑：PowerShell 将字符串管道以 CRLF 送入 native stdin，Git 把末尾 `\r` 当作路径字符，实际返回形如 `"...asset\r": filter: unspecified`，因此筛选结果为 0。这不是 HEAD 属性或 LFS 对象缺失，也不归因于产品代码或冻结字体。
- 本任务没有重跑、改参数、切换枚举方案或绕过首错。后继只能沿用已经验证的 HEAD 小 blob/pointer 扫描合同并删除该冗余门，或在新的权威任务中另行采用真正的 NUL 二进制输入；两种方案均不得在本任务尝试。
- `git-lfs smudge` 调用为 0，工作文件替换为 0/123，一次性系统临时 Git 仓库与实体暂存目录均未创建，只读共享 index 锁窗口尚未进入。失败收口前真实 index 仍为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework7\index`，长度 161034、UTC mtime `2026-08-28T19:38:33.6935597Z`、SHA-256 `5ec7eff06fb20afd2e76fc823253666025ef9bf3ffbdd20c383def4e105e8c47`，与水合前完全一致且无 `index.lock`。
- 失败收口共享排除状态为 0；本 Worktree 绑定的 Unity、Player、TGF、协议冒烟、令牌签发、Git LFS 与 Python 相关进程为 0，端口 8081/8082 监听为 0，任务前缀 LFS 临时目录为 0。收口时一次未排除冻结路径的宽泛 `git diff --name-only --` 输出了字体路径和状态源；本任务未显式打开、哈希、写入、恢复或暂存字体，但 Git 可能为判断变更调用属性或 filter，是否发生 Git 内部读取不可证明，no-read 证据已经失效。未观察到字体写入，外部字体身份不在本任务重验；该命令列为收口治理失败，之后不再运行任何宽泛状态或差异查询。
- 受影响门为 `AC6-D1`：四缓存迁移和 LFS 对象前置取证已验证，但工作文件水合、index-preserving 完整证明和环境闭包未完成，因此 `AC6-D1` 仍未通过。`AC6-D2` 至 `AC6-D5`、Installer/冷导入、Stage 7 Editor/Windows、Development IL2CPP Player、schema 2 BuildReport、六包、正式 ZIP、解包 Player 回滚冒烟与顶层最终门均未开始，也没有可登记的本轮正式归档工件。
- 预算保持：Installer/冷导入 0/1，AC-6 Development 正式链 0/1，正式 ZIP 回滚 0/1，`tgfctl`、dev-generated、`PrepareOnly`、网络集成、Player、Release、AC-7 与其他平台均为 0。AC-6 Development 仍未完成；Release 继续受 AC-5 的 Production HTTPS/WSS、签名和证书材料阻塞；AC-7 待验证，Stage 9 与完整 Framework A1 未完成。

## 1.5 当前 `09d4` AC-6 Development 正式归档闭环首错收口 A0

- `MIGRATION_READY` 后复核唯一 cwd `C:\Users\Administrator\.codex\worktrees\09d4\Framework`、detached HEAD `d5cf02bcf7efcc7d46278841179f100f6d38061f`、唯一父提交 `e730fedf6be9fe1e123e9e501595a7406620d6ee` 与共享排除状态 0。四份迁移目标复制前均不存在；源/目标身份精确为：`Assets/Packages` 58 文件、2421533 字节、manifest `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；`Tools/TGF/.cache/toolchain` 24 文件、27833420 字节、manifest `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`；`Tools/Luban/.cache` 2 文件、2230588 字节、manifest `20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`；`Tools/Luban/.runtime` 155 文件、6002879 字节、manifest `5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`。239/239 个目标文件逐项受 Git 忽略。
- 便携 Git LFS exe/ZIP SHA-256 分别为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`、`8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`，版本为 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`。HEAD tree 枚举先精确跳过冻结字体，再只对不超过 512 字节的 blob 以二进制 stdout 读取并严格匹配三行 pointer，结果为 123 条路径、122 个唯一 OID、33187108 期望实体字节、冻结字体 0 命中；不得把该结果冒充 123/123 工作文件水合。
- 首个真实失败属于本任务临时水合脚本。已从本轮补丁/命令记录确认，已删除脚本的原表达式为 `$objectPath = Join-Path $sharedStorage (Join-Path $oid.Substring(0, 2) (Join-Path $oid.Substring(2, 2) $oid))`；它直接把 `<oid[0..2]>\<oid[2..4]>\<oid>` 接到 storage 根，遗漏正确布局 `<storage>\objects\<oid[0..2]>\<oid[2..4]>\<oid>` 中固定的 `objects` 段。该表达式生成的实际错误查找路径为 `E:\aiproject\UnityProject\Framework\.git\lfs\00\3e\003ec4d285ffec02f4408824b73b46b7c704bdeedd506d9fd385c8aa239e8d42`。外部协调独立只读核验正确路径 `E:\aiproject\UnityProject\Framework\.git\lfs\objects\00\3e\003ec4d285ffec02f4408824b73b46b7c704bdeedd506d9fd385c8aa239e8d42` 存在，长度 20992，SHA-256 为 `003ec4d285ffec02f4408824b73b46b7c704bdeedd506d9fd385c8aa239e8d42`；因此准确归因是对象路径构造/查找假阴性，不是共享对象缺失、产品代码失败或冻结字体失败。
- 两次过长内联载荷均在宿主创建 PowerShell 进程前被拒绝，没有执行 Git/LFS 命令或消费水合动作。随后只在系统临时目录创建一次任务脚本并实际运行一次；它在创建临时 Git 仓库、获取真实 index 只读共享锁、调用 `git-lfs smudge`、生成临时实体或替换工作文件之前首错退出。脚本已删除，任务前缀临时目录为 0；`git-lfs smudge` 0，临时实体 0/123，工作文件替换 0/123。
- 失败后没有重跑、修改参数、修复脚本或绕过首错。收口只使用共享隔离 helper 与 `DEVELOPMENT_STATUS.md` 精确 pathspec，不运行普通 status、raw/wide Git 状态或宽泛 diff。冻结字体的工作内容与 HEAD blob 均未读取，未哈希、写入、恢复、刷新 index、暂存、覆盖或提交，no-read 可证明。
- 收口前共享排除 helper 返回 0；真实 index 为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework8\index`，长度 161034、UTC mtime `2026-08-28T20:01:15.0224931Z`、SHA-256 `7ab7b4c8a2d034fbf55ea63665468ce30bd5840c4416cbca77b28141092599fd`，无 `index.lock`。本任务没有执行真实仓库 Git LFS 安装、配置或 hook 写入；端口 8081/8082 监听为 0，没有遗留任务临时环境。
- 受影响门为 `AC6-D1`：四缓存迁移与 HEAD pointer 清单已验证，但 122 个正确共享对象路径的完整逐项验证、index-preserving 123/123 水合、工程环境闭包均未完成，因此 `AC6-D1` 仍未通过。`AC6-D2` 至 `AC6-D5`、Installer/冷导入、Stage 7 Editor/Windows、Development IL2CPP Player、schema 2 BuildReport、六包、正式 ZIP、解包 Player 回滚冒烟与顶层最终门均未开始，没有本轮正式归档工件。
- 预算保持：Installer/冷导入 0/1，AC-6 Development 正式链 0/1，正式 ZIP 回滚 0/1；`tgfctl`、dev-generated、`PrepareOnly`、网络集成、Player、Release、AC-7 与其他平台均为 0。AC-6 Development 仍未完成；Release 继续受 AC-5 的 Production HTTPS/WSS、签名和证书材料阻塞；AC-7 待验证，Stage 9 与完整 Framework A1 未完成。

## 1.6 当前 `5d3b` AC-6 Development 正式归档闭环首错收口 A0

- `MIGRATION_READY` 后复核唯一 cwd `C:\Users\Administrator\.codex\worktrees\5d3b\Framework`、detached HEAD `cd943a97c41750584dce0b1e3f01e6f7d6f70901`、唯一父提交 `d5cf02bcf7efcc7d46278841179f100f6d38061f` 与共享排除状态 0。四份迁移目标复制前均不存在；源/目标逐文件身份精确为：`Assets/Packages` 58 文件、2421533 字节、manifest `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；`Tools/TGF/.cache/toolchain` 24 文件、27833420 字节、manifest `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`；`Tools/Luban/.cache` 2 文件、2230588 字节、manifest `20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`；`Tools/Luban/.runtime` 155 文件、6002879 字节、manifest `5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`。239/239 个目标文件逐项受 Git 忽略。
- 便携 Git LFS exe/ZIP SHA-256 分别为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`、`8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`，版本为 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`。独立只读核验哨兵对象正确路径 `E:\aiproject\UnityProject\Framework\.git\lfs\objects\00\3e\003ec4d285ffec02f4408824b73b46b7c704bdeedd506d9fd385c8aa239e8d42` 存在、长度 20992、SHA-256 精确等于 OID。
- 唯一临时脚本在实际执行前由主任务和一个只读且未派生的审查代理完成静态复核。审查先发现并修复 `ProcessStartInfo.Environment.Remove` 的 Boolean 成功流污染；修复后 AST 为 0 错误，对象路径赋值唯一且精确为 `[IO.Path]::Combine($sharedStorage,'objects',$oid.Substring(0,2),$oid.Substring(2,2),$oid)`，`check-attr`、checkout、普通 status、diff、`update-index`、alternate index 与 `git add` 均为 0，脚本 SHA-256 为 `c7328861f285d02664238ba0b608c081df4d0122c0ee28f17f3b6416e91a77d5`，宿主 PowerShell 为 `7.6.4`。
- 唯一实际执行 1/1 在约 1.2 秒后以退出码 1 结束，错误为 `The property 'ExitCode' cannot be found on this object`。精确根因已由本任务纯内存诊断和外部协调不接触项目文件的最小 Process 包装分别复现：PowerShell `7.6.4` 下，第 112 行 `$stdoutTask.GetAwaiter().GetResult()` 会向成功流输出 `System.Threading.Tasks.VoidTaskResult`，随后第 122 行的 PSCustomObject 成为第二个输出，`Invoke-TaskProcessBytes` 因而返回二元素数组；StrictMode 在第 138 行读取 `$result.ExitCode` 时首错。未来正确修复点为第 112 行普通 stdout 复制和第 172 行 smudge-to-file stdout 复制，二者都必须改为 `$null = $stdoutTask.GetAwaiter().GetResult()`；本任务不得据此修改、重跑或绕过。
- 失败发生在第一个 `git rev-parse --verify HEAD` 只读子进程已经返回、包装结果尚未通过时；脚本尚未运行 HEAD tree/pointer 枚举、122 个共享对象完整验证、当前真实 index 身份记录或共享锁、一次性 Git 仓库初始化、local `lfs.storage` 配置、`git-lfs smudge`、临时实体生成或工作文件替换。当前脚本执行的 pointer 清单 0、对象完整验证 0/122、smudge 0/123、临时实体 0/123、工作文件替换 0/123，不得复用上一 `09d4` 的 123/122/33187108 扫描事实冒充本轮水合证据。
- 失败收口共享排除 helper 返回 0；真实 index 为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework9\index`，长度 161034、UTC mtime `2026-08-28T20:23:48.1419141Z`、SHA-256 `fbd063fd3836b4ebe37f8893fde89ebcc77df5023d20a58185de83b1f4974364`，无 `index.lock`。失败路径未到达脚本内的前后身份记录，故这里只登记收口身份而不伪报脚本已经证明前后不变。
- 真实 common config 收口身份为 `E:\aiproject\UnityProject\Framework\.git\config`、327 字节、UTC mtime `2026-08-28T10:10:44.1184094Z`、SHA-256 `5abcaa2d35f58ac8dc49372dcbdbb091635d03f6c53f59c7943758abe2eedd52`；真实 hooks 为 18 文件、27247 字节、manifest `3138f0e93f1c131a855c1654828f0022bfe3c4727def4f03464fd52242a0dd52`。失败路径未执行任何真实仓库配置或 hook 写命令；一次性仓库和 staging 从未创建。最终临时脚本和任务前缀目录均已删除，任务进程与 8081/8082 监听为 0。
- 受影响门仍为 `AC6-D1`：本轮四缓存迁移与正确哨兵对象已验证，但本轮 HEAD pointer 清单、122 对象完整验证、index-preserving 123/123 水合与工程环境闭包均未完成，因此 `AC6-D1` 未通过。`AC6-D2` 至 `AC6-D5`、Installer/冷导入、Stage 7 Editor/Windows、Development IL2CPP Player、schema 2 BuildReport、六包、正式 ZIP、解包 Player 回滚冒烟与顶层最终门均未开始，没有本轮正式归档工件。
- 预算最终为：LFS 水合脚本实际执行 1/1 且失败，Installer/冷导入 0/1，AC-6 Development 正式链 0/1，正式 ZIP 回滚 0/1；`tgfctl`、dev-generated、`PrepareOnly`、网络集成、Player、Release、AC-7 与其他平台均为 0。AC-6 Development、AC-7、Stage 9 与完整 Framework A1 未完成；Release 继续受 AC-5 的真实 Production 材料阻塞。

## 1.7 当前 `9b7d` AC-6 Development transport 自测首错收口 A0

- `MIGRATION_READY` 后复核唯一 cwd `C:\Users\Administrator\.codex\worktrees\9b7d\Framework`、detached HEAD `c78d809d45d5a64d02146cc2462d231d577f7d54`、唯一父提交 `cd943a97c41750584dce0b1e3f01e6f7d6f70901` 与共享排除状态 0。四份迁移目标复制前均不存在；源/目标逐文件身份精确为：`Assets/Packages` 58 文件、2421533 字节、manifest `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；`Tools/TGF/.cache/toolchain` 24 文件、27833420 字节、manifest `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`；`Tools/Luban/.cache` 2 文件、2230588 字节、manifest `20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`；`Tools/Luban/.runtime` 155 文件、6002879 字节、manifest `5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`。239/239 个目标文件逐项受 Git 忽略。
- 本任务只在系统临时目录建立同一份 `ProcessTransport.ps1`、一个只读自测和一个水合器；自测与水合器共同 dot-source 该 helper，没有复制旧 `09d4` 或 `5d3b` 脚本。helper 顶层仅含函数定义；bytes 包装把内部成功流收集并 fail-closed 断言精确单个 `PSCustomObject` 与 `ExitCode/Stdout/Stderr` 三字段，to-file 包装断言内部成功流为 0；两处 stdout `CopyToAsync(...).GetAwaiter().GetResult()` 均显式赋给 `$null`，两处 stderr `GetResult()` 均赋给变量，`ProcessStartInfo.Environment.Remove()` 返回值显式赋给 `$null`，to-file 自测和水合调用点均显式 `$null =`。
- 三脚本 AST 错误均为 0；`check-attr`、checkout、普通 status、diff、`update-index`、`git add`、`GIT_INDEX_FILE`、alternate index 与 PowerShell 字符串管道到 native stdin 命中均为 0。水合器对象路径唯一且精确为 `[IO.Path]::Combine($sharedStorage,'objects',$oid.Substring(0,2),$oid.Substring(2,2),$oid)`；真实 index 的 length/mtime/SHA、common config 与 hooks 最终身份断言均位于 `[IO.FileStream]` 只读共享锁释放前；HEAD 小 blob 和最终小实体的严格 UTF-8 解码均把 `DecoderFallbackException` 视为非 pointer。独立只读审查代理只读取三个临时脚本、未执行或修改、未派生；终审确认九项静态合同成立，但没有执行自测或解析主机 Git 候选，因此未提前发现后述多值 `.Source` 失败。
- transport 自测前的三脚本 SHA-256 依次为 helper `c7361ffe25127d08309cf4d5178b3e3ca5002355eb01f46e27c8fd9bdf71c1a0`、自测 `699e64e6c6887f5d8524a649b4e221faded6019098077fbc652c827e26f8bcdd`、水合器 `705ac33ca239bdc0152ebf701557ac2096502322505f44c5f709d0a5c247afe0`。唯一自测 1/1 退出码 1，失败发生在第一次 `git --version` 的 `Process.Start()`：`Get-Command git.exe -CommandType Application` 返回多个 ApplicationInfo，`$gitCommand.Source` 形成多值，传给 `[IO.Path]::GetFullPath` 后合成为包含两个路径的无效 `FileName`，系统报告找不到指定文件。没有 Git 子进程实际启动；bytes 包装运行时单对象合同尚未取得通过证据，to-file 自测调用为 0，当前任务没有修改、重跑、切换解析方式或绕过。
- 协调任务在本任务停止后提供的外部只读候选身份仅用于后继合同：PATH 首项 `C:\Program Files\Git\cmd\git.exe` 为 46968 字节、SHA-256 `f668c4ba88417ecdf29470b3af92d576a701cc0f76dd083b13d032f4b3f1f247`、版本 `git version 2.47.1.windows.1`；另一项 `C:\Users\Administrator\.cache\codex-runtimes\codex-primary-runtime\dependencies\native\git\cmd\git.exe` 为 46464 字节、SHA-256 `c53279919fdea03474bb23b465b3a82287157491f1bd69a5eb82dd9831582333`、版本 `git version 2.53.0.windows.3`；两者外部核验退出码均为 0。本任务未自行复验这些候选。后继必须禁止 `Get-Command` 多值解析，直接冻结一个完整路径，并在新的自测预算前核验文件存在、长度、SHA-256 与 `--version`；协调建议使用 PATH 首项且与既有命令解析一致的 `C:\Program Files\Git\cmd\git.exe`，但仍须由后继按冻结合同验证。
- 失败发生在本轮便携 Git LFS exe/ZIP/版本复核、哨兵对象、HEAD tree/pointer 清单、122 对象完整验证、真实 index 身份前置与共享锁、临时 Git 仓库、local `lfs.storage`、`git-lfs smudge`、临时实体和工作文件替换之前。本轮 pointer 清单 0、对象验证 0/122、smudge 0/123、临时实体 0/123、工作文件替换 0/123；LFS 水合器实际执行 0/1，不能复用上一任务的 123/122/33187108 结果冒充当前 checkout 水合证据。
- 自测脚本在失败前已计算 helper 的 before SHA，但未到达脚本内 after 断言；失败后外部只读复核的 helper SHA-256 仍为同一 `c7361ffe25127d08309cf4d5178b3e3ca5002355eb01f46e27c8fd9bdf71c1a0`，并重新记录三脚本身份。三个脚本是任务临时前缀下仅有的三个条目，随后已精确删除，临时前缀不存在且不可恢复；没有临时 Git 仓库或 staging。收口共享排除状态为 0，真实 index 为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework1\index`、161034 字节、UTC mtime `2026-08-28T20:51:59.8385025Z`、SHA-256 `c334db46481ca13ab30b030ee5aabab0aa6251962410ba4b87a3210ab55702a6`，无 `index.lock`；任务临时进程与端口 8081/8082 监听均为 0。
- 受影响门仍为 `AC6-D1`：四缓存迁移已验证，但 transport 自测未通过，index-preserving 123/123 水合与工程环境闭包未开始，因此 `AC6-D1` 未通过。`AC6-D2` 至 `AC6-D5`、Installer/冷导入、Stage 7 Editor/Windows、Development IL2CPP Player、schema 2 BuildReport、六包、正式 ZIP、解包 Player 回滚冒烟与顶层最终门均未开始，没有本轮正式归档工件。预算最终为：transport 自测 1/1 且失败、LFS 水合器 0/1、Installer/冷导入 0/1、AC-6 Development 正式链 0/1、正式 ZIP 回滚 0/1；`tgfctl`、dev-generated、`PrepareOnly`、网络集成、Player、Release、AC-7 与其他平台均为 0。AC-6 Development、AC-7、Stage 9 与完整 Framework A1 未完成；Release 继续受 AC-5 的真实 Production 材料阻塞。

## 1.8 上一 `c94c` AC-6 Development 四缓存迁移首错收口 A0

- `MIGRATION_READY` 后复核唯一 cwd `C:\Users\Administrator\.codex\worktrees\c94c\Framework` 位于系统 `.codex\worktrees`，detached HEAD 为 `673f51b819bb392ed57da4b849ece3ee78d91a8f`，唯一父提交为 `c78d809d45d5a64d02146cc2462d231d577f7d54`，共享 helper 精确排除冻结字体后其他状态为 0。
- 迁移器先确认四个目标均不存在，再只读取正式项目 `E:\aiproject\UnityProject\Framework` 的四个精确源。四源均按 FullName 排序、`relative/with/slash|length|lower_sha256\n`、UTF-8 无 BOM 的冻结算法通过身份断言：`Assets/Packages` 58 文件、2421533 字节、manifest `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；`Tools/TGF/.cache/toolchain` 24 文件、27833420 字节、manifest `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`；`Tools/Luban/.cache` 2 文件、2230588 字节、manifest `20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`；`Tools/Luban/.runtime` 155 文件、6002879 字节、manifest `5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`。
- 首个真实失败发生在第一次 `Copy-Item` 前：父目录解析表达式 `Split-Path -LiteralPath $target -Parent` 在当前 PowerShell 中报“Parameter set cannot be resolved using the specified named parameters”，迁移进程退出码为 1。失败路径尚未执行 `New-Item`、`Copy-Item` 或 `git check-ignore`；收口逐项确认四个目标仍全部不存在。因此四缓存迁移为未通过，目标逐文件一致为 0/239，Git ignore 验证为 0/239，不得用四源身份通过冒充迁移通过。
- 本任务按首错合同停止，未修订或重跑。未来新的权威接力只允许把目标父目录解析改为 `[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($target))`，或使用行为等价且无参数集歧义的 `.NET` API；不得复制本次有缺陷的解析表达式。
- 失败发生在冻结 Git `C:\Program Files\Git\cmd\git.exe` 的 length/SHA/version 身份门之前。临时 `ProcessTransport.ps1`、transport 自测、水合器、脚本 SHA、哨兵对象、HEAD pointer 清单、122 对象验证、真实 index 共享锁、一次性仓库、`git-lfs smudge`、临时实体与工作文件替换均为 0；没有创建任何任务临时前缀。
- 失败收口共享排除状态为 0，端口 8081/8082 监听为 0；真实 index 为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework8\index`，长度 161034、UTC mtime `2026-08-28T21:24:18.7046778Z`、SHA-256 `e95cf139566327bf06a85143e299ee430fe5de2e21efb0b64ec54eb13d0aeb6e`，无 `index.lock`。本任务没有启动 Unity、Player、TGF、Git LFS 或网络进程，无需执行进程或临时环境清理。
- 冻结字体只沿用协调外部记录：长度 350200、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`、working raw blob `0d896af609761b41a0a6519d8b7056f66d2b1d2c`、index/HEAD blob `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。本接力没有读取其工作内容或 HEAD blob，也未哈希、写入、恢复、刷新 index、暂存、覆盖或提交，no-read 可证明。
- 本接力最终预算为：四缓存复制未开始、目标/ignore 0/239、Git 身份门 0/1、transport 自测 0/1、LFS 水合器 0/1、`git-lfs smudge` 0、Installer/冷导入 0/1、Unity 0、AC-6 Development 正式链 0/1、Stage 7 0、BuildReport 0、Development ZIP 0、回滚正向冒烟 0/1、AC-5/Release 0、AC-7 0、其他平台 0。`AC6-D1` 至 `AC6-D5` 均未通过；AC-6 Development、AC-7、Stage 9 与完整 Framework A1 未完成，Release 继续受 AC-5 真实 Production 材料阻塞。

## 1.9 上一 `0bea` AC-6 Development LFS 水合后共享状态门首错收口 A0

- `MIGRATION_READY` 后复核唯一 cwd `C:\Users\Administrator\.codex\worktrees\0bea\Framework` 位于系统 `.codex\worktrees`，detached HEAD 为 `bc4f921f2434a76ce0fb9a02d09ccf030743b942`，唯一父提交为 `673f51b819bb392ed57da4b849ece3ee78d91a8f`；启动共享 helper 精确排除冻结字体后其他状态为 0。
- 四缓存目标在复制前均不存在；父目录只以 `[IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($target))` 与 `[IO.Directory]::CreateDirectory(...)` 处理。源/目标逐文件身份精确为：`Assets/Packages` 58/2421533/`4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`，`Tools/TGF/.cache/toolchain` 24/27833420/`d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`，`Tools/Luban/.cache` 2/2230588/`20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`，`Tools/Luban/.runtime` 155/6002879/`5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`；239/239 个目标文件逐项受 Git 忽略，迁移后共享排除状态仍为 0。
- 冻结 Git `C:\Program Files\Git\cmd\git.exe` 为 46968 字节、SHA-256 `f668c4ba88417ecdf29470b3af92d576a701cc0f76dd083b13d032f4b3f1f247`、版本 `git version 2.47.1.windows.1`。便携 Git LFS exe/ZIP SHA-256 分别为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`、`8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`，版本为 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`；未使用 `Get-Command`、where 或 PATH 搜索解析 Git。
- 系统临时目录内三脚本 AST 与禁令检查通过；SHA-256 分别为 helper `98e007190ce2d5a5e464bb1ab5e9e88f310ca047ce07bee2b2f7f3cf131a37d9`、自测 `9fce5be8964bcfd7f1abbac4b8822d7a74282f2ecca471c837e080c671b44c25`、水合器 `009f2538ed403b6a4ebcfa2832a09a1e646f1db655ae6fddf8d01451884a6035`；一个只读且未派生的静态审查代理报告无阻塞发现。transport 自测唯一 1/1 通过：memory/to-file 原始字节一致，bytes 成功流为单一 `PSCustomObject` 且字段精确为 `ExitCode`/`Stdout`/`Stderr`，无 `VoidTaskResult`，to-file 成功流为 0，三 SHA 前后不变。
- 水合器唯一 1/1 先独立验证哨兵对象 20992 字节且 SHA/OID 一致；pointer 清单仅来自 `git ls-tree -r -l --full-tree -z HEAD`，先跳过冻结字体，再对不超过 512 字节的 HEAD blob 做二进制 `cat-file` 与严格三行识别，得到 123 路径、122 OID、33187108 字节、字体 0。122 个共享对象逐一通过长度与 SHA/OID；临时 Git 仓库只设置 local `lfs.storage`，123 次 `git-lfs smudge -- <path>` 均以二进制 stdin/stdout 生成并验证实体，全部暂存实体验证完成后才替换 123 个工作文件；最终为 123/123 实体、0 pointer、0 缺失、33187108 字节。
- 从临时 repo/staging 建立前至工作文件替换、最终实体复核和身份断言完成，真实 index 持续由 `[IO.FileStream]` 以只读 `FileShare.Read` 锁定。index 前后均为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework1\index`、161034 字节、UTC mtime `2026-08-28T21:37:03.3462685Z`、SHA-256 `5dbaae215d3604b456ff125231c37955e7f6fc1b71322e4b599590dce5002f42`；common config 前后均为 327 字节、SHA-256 `5abcaa2d35f58ac8dc49372dcbdbb091635d03f6c53f59c7943758abe2eedd52`；hooks 前后均为 18 文件、27247 字节、manifest `3138f0e93f1c131a855c1654828f0022bfe3c4727def4f03464fd52242a0dd52`，无 `index.lock`。
- 首个真实失败发生在水合器成功后的共享状态后置门：`Get-FrameworkGitStatus` 精确排除冻结字体后返回 123 条 ` M`，协调用同一 helper 独立复核总数与分类均为 123/123；路径精确为上述已水合 LFS 清单，例如 `NotoSansSC-Regular.otf` 与 CodePackage `dll.bytes`。准确归因是共享 helper 当前只实现冻结字体排除，在真实仓库未安装/配置 LFS filter 时不具备 hydrated entity 到 HEAD pointer 的无写入 clean 语义；LFS 对象、实体字节、水合器 index/config/hooks 闭包和产品代码均未失败。
- 本任务按首错停止，没有刷新或重建 index、安装 Git LFS、修改真实 config/hooks、恢复 pointer、修改 helper、重跑水合、启动 Installer/Unity 或进入正式链。一次递归清理请求在创建 PowerShell 进程前被宿主策略拒绝且未触及文件；最终仅对已验证位于系统临时目录且精确含三份冻结脚本的本任务前缀使用 `.NET` 目录删除，临时 repo/staging 与三脚本前缀均不存在。
- 冻结字体只沿用协调外部记录：长度 350200、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`、working raw blob `0d896af609761b41a0a6519d8b7056f66d2b1d2c`、index/HEAD blob `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。本接力没有读取其工作内容或 HEAD blob，也未哈希、写入、恢复、刷新 index、暂存、覆盖或提交，no-read 可证明。
- 最终预算为：四缓存迁移 1/1 通过、transport 自测 1/1 通过、LFS 水合器 1/1 内部通过但共享 helper 后置门失败、`git-lfs smudge` 123、Installer/冷导入 0/1、Unity 0、AC-6 Development 正式链 0/1、Stage 7 0、BuildReport 0、Development ZIP 0、回滚正向冒烟 0/1、`tgfctl`/dev-generated/`PrepareOnly`/网络集成/AC-5/Release/AC-7/其他平台均为 0。`AC6-D1` 未通过，`AC6-D2` 至 `AC6-D5` 未开始；AC-6、AC-7、Stage 9 与完整 Framework A1 未完成。
- 该收口当时冻结的下一动作是新的独立 `Framework + 共享 Git 状态 helper 的 LFS clean no-write 合同修复 + A0 + Stage 9` 切片：先以测试复现 hydrated 后 123 条 ` M`，再以等价无状态实现使共享 helper 在不修改真实 index/config/hooks、继续精确排除且不读取冻结字体的前提下返回 0。该动作已由下方 1.10 完成；后续必须从本修复提交创建新的正式链 Worktree，不得倒回 `0bea` 重跑或消费下游预算。

## 1.10 当前 `9eae` 共享 Git 状态 helper LFS clean no-write 合同修复 A0

- `MIGRATION_READY` 只读闸门确认 cwd 位于系统 `.codex\worktrees`，detached HEAD 为 `3a6fa5f7aa38c7113b3e75c2396a9db654855038`，唯一父提交为 `bc4f921f2434a76ce0fb9a02d09ccf030743b942`；共享 helper 通过 `Get-FrameworkFrozenGitStatusExcludedRelativePaths` 排除唯一冻结字体后状态为 0。未运行普通、raw/wide Git status 或宽泛 diff，未读取、哈希、刷新索引或改动冻结字体。
- 生产实现修改前，扩展后的 `pwsh -NoProfile -File .\Tools\CI\Test-FrameworkTrackedFileTransaction.ps1` 以退出码 1 精确红测：临时仓库 `.gitattributes` 将 Unicode/空格路径标记为 `filter=lfs diff=lfs merge=lfs -text`，HEAD/index 均提交严格三行 LFS v1 pointer，工作树替换为 OID 与 size 匹配的二进制实体；raw Git 基线只有精确未暂存 ` M` 且因 Unicode 使用引号路径，现有 helper 仍返回该项。该临时仓库不依赖或调用 `git-lfs`。
- 最小实现只修改 `Tools/CI/FrameworkPathContracts.ps1`：Git status 改为 `--porcelain=v1 -z`，以 NUL 二进制解析 XY、空格、引号、Unicode 与 rename/copy 双路径；返回值继续是逐项字符串。只有状态精确等于 ` M`、路径不在排除集合且工作树目标是非 reparse 的普通文件时，才先以只读 `cat-file -s` 限制 HEAD blob 不超过 512 字节，再读取 blob 并接受严格三行 pointer，最后流式计算工作实体 SHA-256；size 与 OID 同时匹配才抑制。任何解析、文件、Git 或竞态不确定性均 fail closed 保留原状态。
- 主合同绿测最终输出 `[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY]`。新增矩阵逐项证明：匹配实体抑制为 0；错误 SHA、错误长度、staged `M`、`MM`、非 LFS、删除、未跟踪与 Unicode 重命名均保留；已有冻结路径 `FileShare.None` 独占锁 no-read 合同继续通过。临时 LFS pointer blob 为 `f69eced190e388f7eb5dc091e23e64bf0460319b`，实体为 10 字节、SHA-256 `0eed088283d1cb464ca74c2dcb5a78c3da74f64282fcb4103f8081990ecf6670`，raw 状态码为精确 `' M'`。
- 每次 helper 调用前后均断言临时仓库控制身份不变；最终记录的 LFS 临时 index 为 633 字节、UTC mtime `2026-08-28T22:18:28.3771935Z`、SHA-256 `1689a75da832e7b998b14a229283bf457f768c8377a2adc9438e04479a385b55`，config 为 330 字节、UTC mtime `2026-08-28T22:18:28.1691951Z`、SHA-256 `b115d76b6391280aca4bb9e85cd09b9964f78a7be1289879123aa3661b4c966d`，hooks 为 14 文件、25827 字节、manifest `3da069cf997d525bf35d622de02d8f62fc2d36ac2477582b78a648630eac132c`。实现后首次绿测的空 `byte[0]` 经 PowerShell 成功流成为 `$null`，第一次最小修复后又被参数绑定拒绝空集合；二者属于同一空输出表示实现缺陷，第二次最小修复加入强类型赋值与 `AllowEmptyCollection` 后主合同通过，没有扩大范围或机械重跑。
- e730 冻结的两个 caller 门均通过：`Tools/Build/Test-ReleaseArchiveContracts.ps1` 输出 `[FRAMEWORK_RELEASE_ARCHIVE_CONTRACT_READY]`，覆盖 CI 与 Development 回滚对共享 helper 的复用；`Tools/Stage7/Test-Stage7WindowsPlayerCaptureContract.ps1` 输出 `[FRAMEWORK_STAGE7_WINDOWS_CAPTURE_CONTRACT_READY]`，只做静态合同验证，没有运行 Stage 7 或 Player。caller 文件未受影响，未修改。
- 真实仓库只读副作用门输出 `FRAMEWORK_GIT_STATUS_REAL_REPOSITORY_NO_WRITE_READY`；调用 helper 前后 index 均为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework8\index`、161034 字节、UTC mtime `2026-08-28T22:06:30.4838872Z`、SHA-256 `400e952e1faccc22354ede3bd62a7bed7d9830d2fe806ff8cacb51b7dd3f875c`，common config 均为 327 字节、SHA-256 `5abcaa2d35f58ac8dc49372dcbdbb091635d03f6c53f59c7943758abe2eedd52`，hooks 均为 18 文件、27247 字节、manifest `3138f0e93f1c131a855c1654828f0022bfe3c4727def4f03464fd52242a0dd52`。冻结排除后只准确返回本切片两个脚本修改；真实 config/hooks/index 未发生 helper 写副作用。
- 受影响门为上述主合同与两个 caller 合同，已全部通过；本切片不是 AC-6、Stage 9 或 A1 顶层阶段，最终完整质量门明确未运行且不得在此切片运行。实现与测试脚本 SHA-256 分别为 `557c3a9262d60eafd1012113c13d73a4b4ee4045e3a826b1fa35dbab8b174105`、`0f98a973b919f12f624ea95078771a80e2a2b80ff6c7739fedb742784a30e898`。下一独立正式链 Worktree 必须从本修复提交开始，重新取得自身环境与正式链证据；不得复用本切片局部测试冒充 AC-6 通过。

## 1.11 当前 `0a92` AC-6 Development 正式链事务前首错收口 A0

- `MIGRATION_READY` 后复核唯一 cwd `C:\Users\Administrator\.codex\worktrees\0a92\Framework` 位于系统 `.codex\worktrees`，detached HEAD 为 `6204162606f94603abd1866107255314a9dec410`，唯一父提交为 `3a6fa5f7aa38c7113b3e75c2396a9db654855038`；共享 helper 精确排除冻结字体后状态为 0，相关进程与 8081/8082 监听均为 0。没有运行普通、raw/wide Git status 或宽泛 diff。
- 迁移前根 `.csproj`、Library、`.env.dev`、`credential.tmp`、HybridCLRData、Builds、Bundles、Artifacts 与 Logs 均不存在。只从 `E:\aiproject\UnityProject\Framework` 读取四个精确源；源/目标逐文件身份分别为：`Assets/Packages` 58/2421533/`4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`，`Tools/TGF/.cache/toolchain` 24/27833420/`d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`，`Tools/Luban/.cache` 2/2230588/`20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`，`Tools/Luban/.runtime` 155/6002879/`5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`；239/239 个目标文件逐项受 Git 忽略，迁移后 helper 状态为 0。
- 冻结 Git `C:\Program Files\Git\cmd\git.exe` 为 46968 字节、SHA-256 `f668c4ba88417ecdf29470b3af92d576a701cc0f76dd083b13d032f4b3f1f247`、版本 `git version 2.47.1.windows.1`。便携 Git LFS exe/ZIP SHA-256 分别为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`、`8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`，版本为 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`；未使用 `Get-Command`、where 或 PATH 搜索解析 Git，也未安装 Git LFS、修改真实 filter/config/hooks/index。
- 本任务在系统临时 GUID 根中重新生成 `ProcessTransport.ps1`、自测与水合器，三份 SHA-256 依次为 `23e448e950042546a6e02a466718041179d2166ddee2af5548cb64502e7abf99`、`2cc0d57754b1513f4716fb21617974cb23b9c9a8bdf27c564adab3fe3a6422d3`、`40349e92ca7273c99567dc88ea0dfbe9fa2ce7fa2f7cca551d9f06ef967f5442`。AST/禁令静态门通过；transport 自测唯一 1/1 通过，memory 成功流为单一 `PSCustomObject` 且字段精确为 `ExitCode`/`Stdout`/`Stderr`，to-file 成功流为 0，`VoidTaskResult` 为 0，memory/to-file 的 29 个原始字节一致且 SHA-256 为 `60e6d57d8553cad2655355a3e227d9951d9a2b1fa38eeea6e49344904cfd3c19`，三脚本摘要前后不变。
- 水合器唯一 1/1 先验证哨兵对象 20992 字节且 SHA/OID 一致；pointer 清单只来自 `git ls-tree -r -l --full-tree -z HEAD`，在任何 blob/工作文件内容访问前跳过冻结字体，再只读取不超过 512 字节的 HEAD blob，得到 123 条路径、122 个 OID、33187108 字节。122 个共享对象逐一通过长度与 SHA/OID；临时 repo 只设置 local `lfs.storage`，123 次便携 `git-lfs smudge -- <path>` 的二进制 stdin/stdout 全部在 staging 验证后才替换工作文件，最终为 123/123 实体、0 pointer、0 缺失、33187108 字节，6204162 helper 前后均为 0。
- 水合替换和最终复核期间真实 index 持续由只读 `FileShare.Read` 锁定。index 前后均为 `E:\aiproject\UnityProject\Framework\.git\worktrees\Framework1\index`、161034 字节、UTC mtime `2026-08-28T22:32:55.2945519Z`、SHA-256 `4ff83c719df0977eb798ce47cf4b6842195c2e6e355880e7b8ea48c2558605da`；common config 前后均为 327 字节、SHA-256 `5abcaa2d35f58ac8dc49372dcbdbb091635d03f6c53f59c7943758abe2eedd52`；hooks 前后均为 18 文件、27247 字节、manifest `3138f0e93f1c131a855c1654828f0022bfe3c4727def4f03464fd52242a0dd52`，无 `index.lock`。
- Unity CLI `1.0.0-beta.5` 与项目 `6000.5.10f1` 的前置门通过；唯一 Installer/冷导入 1/1 从 `2026-08-28T22:50:52.2254533Z` 运行至 `2026-08-28T22:55:26.2634177Z`，耗时 274.038 秒、退出码 0。日志 `Logs/Stage9/Environment/hybridclr-install.log` 为 3735716 字节、SHA-256 `0fed15dc093ebee99dfbd1c4e46d18cf3ee1e0242690dbc656ad476bee607e7b`，HybridCLR `8.14.1` 完成标记和 batchmode 成功退出标记各恰好一次；20 份 Unity/AssetImportWorker/shader compiler/UPM 日志的创建与写入时间均在该唯一执行窗口内，不是迁移或旧输出。
- 冷导入生成 48 个根工程；四入口递归闭包精确为 20 个、1527291 字节、工程清单 SHA-256 `143be6f42742ad79158c1b1b1bccfe5c06c2e995d01ee5ff7908ca479d87de8b`。6065 个静态依赖全部存在，其中当前 Worktree 693、Unity `6000.5.10f1` 工具链 5352、Visual Studio Unity analyzer 20；其他 Worktree、意外外部路径和冻结字体内容访问均为 0。锁文件 URL 精确为 `https://github.com/focus-creative-games/hybridclr_unity.git#v8.14.1`，包内版本为 `8.14.1`，包清单 SHA-256 `5d16365559c93e1f9923490628a03c18e638c3cbf1be6f13f4bcf79378345b62`，本地 `HybridCLRData/LocalIl2CppData-WindowsEditor/il2cpp/libil2cpp/hybridclr` 存在。
- 冷导入后的唯一非冻结状态为 `Assets/Settings/UniversalRenderPipelineGlobalSettings.asset` 序列化漂移；本任务只把该精确路径按 HEAD blob `aadd86ef6e3c55f0992799544ee477df18eea469` 原始字节恢复，并在真实 index 只读锁下证明工作 blob 与 HEAD 一致、helper 回到 0、index 长度/mtime/SHA-256 均未变化。没有恢复、刷新或暂存冻结字体，也没有恢复任何 LFS pointer。
- 正式链前完整核验 SourceRevision `6204162606f94603abd1866107255314a9dec410`、Profile `development-windows`、BuildNumber/PackageVersion `stage9-ac6-dev-62041626`、helper=0、进程/8081/8082=0；Builds/Bundles/Artifacts 均不存在，20 份 Logs 全部属于本轮冷导入且无 Stage 7/AC-4 混入。唯一命令原样执行为 `pwsh -NoProfile -File .\Tools\CI\Invoke-FrameworkCI.ps1 -ProfileId development-windows -PackageVersion stage9-ac6-dev-62041626 -RunStage7WindowsPlayerCapture`，没有 wrapper 或附加跳过、Release、其他平台与网络集成参数。
- 唯一正式链 1/1 在约 0.76 秒后以退出码 1 停止；首错来自 `Tools/CI/Invoke-FrameworkCI.ps1:1838-1839`：`-RunStage7WindowsPlayerCapture 要求在 Player 构建前显式设置 TGF_CONNECT_PROFILER=1。` 调用进程的 `TGF_CONNECT_PROFILER`、`TGF_SOURCE_REVISION` 与 `TGF_BUILD_NUMBER` 均未设置。失败发生在项目解析、日志/工件创建、受跟踪事务建立和任何 Unity/Player/Stage 7 动作之前；这是正式调用环境合同未满足，不归因于产品代码、LFS 实体、Installer 或 Stage 7 实现。本任务按首错停止，不补设环境重跑、不修改代码、不运行回滚。
- 失败收口确认受跟踪事务未进入且没有事务审计；Builds、Bundles、Artifacts、正式 ZIP 均不存在，既有 20 份日志仍仅为本轮环境准备日志。helper 状态为 0；真实 index 仍为上述水合基线，common config 与 18 hooks 身份不变且无 `index.lock`；Unity、Player、参考服、协议冒烟、短期令牌与 Git LFS 相关进程及 8081/8082 监听均为 0。系统临时 GUID 根中的 repo/staging 和三份脚本均已在精确边界内删除且不可恢复，没有其他 Worktree、分支、提交、工件或用户数据被清理。
- 最终预算为：四缓存迁移 1 次通过、transport 自测 1/1 通过、水合器 1/1 通过、`git-lfs smudge` 123、Installer/冷导入 1/1 通过、AC-6 Development 正式链 1/1 失败；Stage 7 Editor/Windows 0、Development Player 0、平台冒烟 0、BuildReport 0、六包正式输出 0、Development ZIP 0、回滚正向冒烟 0/1。`tgfctl init/verify`、`.env.dev`、dev-generated、`PrepareOnly`、`RunNetworkIntegration`、AC-5/Release、AC-7 与其他平台均为 0。`AC6-D1` 已验证；`AC6-D2` 至 `AC6-D5` 未通过，AC-6 Development 继续未完成。
- 冻结字体只沿用协调外部记录：长度 350200、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`、working raw blob `0d896af609761b41a0a6519d8b7056f66d2b1d2c`、index/HEAD blob `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。本任务在所有清单、blob、工作文件、状态、事务与提交动作前精确排除该路径，没有读取内容、重新哈希、写入、恢复、刷新 index、暂存、覆盖或提交，no-read 可证明。

## 2. 冻结验收合同 A1

| 编号 | 状态 | 验收项与证据边界 |
| --- | --- | --- |
| `AC-1` | 已验证 | 已从项目清单、锁文件和官方来源核对 Unity CLI `1.0.0-beta.5`、Unity `6000.5.10f1`、NuGetForUnity `4.5.0`、MessagePack `3.1.7`、HybridCLR `8.14.1` 与 YooAsset `2.3.19`；未调用本机不安全的 Git LFS `3.6.0`，仓库外便携 Git LFS `3.7.1` 的官方 ZIP 哈希、123/123 对象水合与 fsck 已通过，NuGet 精确恢复和 HybridCLR 本地 libil2cpp Installer 均一次通过。 |
| `AC-2` | 已验证 | Windows HybridCLR Generate All、六包 YooAsset SBP 和发布相容校验均通过；两次生成的 `BuildManifest.json` 字节一致，文件 SHA-256 为 `76ddf3de8e85da0857086547e8e4615d8427f5d0980656a67e150127dd75d0d1`，内部摘要为 `5a7ad78aee7edb54bdb9e8b0c684e88688552bad274fc136f4059e492dfebf7e`，并绑定 `development-windows`、`Windows64`、`stage9-windows-4c6a2a87` 与源码提交 `4c6a2a87d252a27828baf00881f1268bbdf1ae73`；事务恢复 118 个受跟踪变化后工作树干净，冻结字体未被写入。 |
| `AC-3` | 已验证 | `development-windows` 真实 IL2CPP Player 构建成功；schema 2 BuildReport 的实际平台、输出路径、内嵌清单、源码提交均匹配且为 0 error，Player SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`；本机启动严格得到身份、MessagePack AOT、完整就绪和安全关闭标记，未配置 TGF 端点只出现两次预期分支，进程正常退出。 |
| `AC-4` | 已验证 | Luban `4.11.0` 在 `.codex` worktree 下误过滤 sibling schema 目录的生产根因已通过精确 `game.xml` 与清单 LF 最小修复；正式输出为 8 个 C#、3 个 `.bytes`。迁移后续建只重建 data-v2 ConfigPackage/ContentPackage，ConfigPackage 清单列出 4 个资产、2 个 bundle 和三张运行时表；同一既有 EXE 已完成 v1/v2/data-v2 三轮运行，三份绑定、loopback HTTP 请求、正向摘要、live 恢复、缓存清理、端口与进程归零均通过，Player 未重建且 SHA-256 保持 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`。 |
| `AC-5` | 阻塞 | 当前进程未配置 Production HTTPS 资源根、WSS TGF 服务、Windows 签名钩子、受信证书 SHA-256 或时间戳 URL，因此未执行 `release-windows` 构建、外部 Authenticode 与签名后冒烟；保留全部原验收项，不使用示例地址、Mock、fallback 或未签名 Player 冒充通过。 |
| `AC-6` | 阻塞（Development 正式链 1/1 在事务前首错；Release 受 AC-5 阻塞） | `0a92` 接力已完成四缓存、冻结工具、transport、123/123 index-preserving 水合、6204162 helper 后置门及 Unity/HybridCLR 工程环境闭包，故 `AC6-D1` 已验证。唯一 Development 正式链随后因调用进程未显式设置 `TGF_CONNECT_PROFILER=1` 在事务建立前 fail closed；没有生成本轮 Stage 7、Player、BuildReport、六包、正式 ZIP 或回滚证据，`AC6-D2` 至 `AC6-D5` 未通过且本任务禁止重跑。Release 归档继续受 `AC-5` 上游真实材料阻塞，故 AC-6 仍未完成。 |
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
- 本地 `dev-generated` 凭据、上一 `c25f` Worktree 自有工程和 `PrepareOnly` 前置已经真实验证，不再构成 AC-6 Development 前置阻塞；但 AC-6 Development 正式链尚未开始，必须由后继独立 Worktree 以新的 1/1 预算取得 Player、Stage 7、BuildReport、归档与回滚证据，不能把本前置切片冒充正式链通过。
- Unity、HybridCLR、YooAsset 或 IL2CPP 在本机真实执行中出现不能在当前范围内消除的外部失败。
- 冻结字体 no-read Git 隔离合同与 hydrated LFS entity 的 clean/no-write 合同均已验证，不再是脚本阻塞。Development 正式链仍必须在新的独立 Worktree 重新执行四缓存、冻结工具、transport、水合、Installer/冷导入、正式链与回滚的原合同；不得把本 helper 切片的局部测试当作下游环境或正式链证据。
- 本 `9eae` helper 真实只读调用前后 index/config/hooks 身份见 1.10，均未变化；本切片之后只允许对三个归属文件执行显式暂存与中文提交。提交造成的 index 变化是授权的版本控制动作，不得与 helper 的 no-write 证明混淆。

## 3. 明确非目标

- 不进入 Android、WebGL、iOS、四平台最终汇总 CI 或其他顶层里程碑。
- 已结束的 AC-4 TaskKey 不重跑 Stage 7；该运行禁令只属于本任务范围。有权后继可按新的明确 TaskKey 执行冻结的 Stage 7 合同，但仍不得修改其 Player/C#、schema 4、CaptureFlags、矩阵、等待、重试或判定语义，也不得把单快照冒充同进程三快照。
- 不启用 Entities，不升级 Unity、包、CLI、仓库依赖或系统级工具，不重构架构。Git LFS `3.7.1` 仅作为经官方安全公告要求的仓库外任务级便携工具，不安装到系统、不修改仓库依赖或版本锁、不提交工具文件。
- 不接入新的服务、平台、原生代码、通用框架、安全边界或持久状态机。
- 不伪造真实 TGF 服务、Production 资源、授权资产、签名材料或外部设备证据。

## 4. 文件与环境归属

### 允许写入

- 当前 `9eae` 切片只允许修改并提交 `Tools/CI/FrameworkPathContracts.ps1`、`Tools/CI/Test-FrameworkTrackedFileTransaction.ps1` 与 `DEVELOPMENT_STATUS.md`。实现只属于共享 Git 状态 helper 与其直接主合同，不修改产品功能、依赖、包清单、锁文件、冻结生成内容或 caller。
- 本切片只在系统临时根下创建按 GUID 隔离的合同仓库并由受控 `finally` 精确清理；没有创建或迁移缓存、`.csproj`、Library、`.env.dev`、HybridCLRData、Builds、Bundles、Artifacts、Logs、Player 或报告，也未从其他 Worktree 复制内容。
- e730 no-read 脚本修复切片的 caller 归属已经由提交 `e730fedf6be9fe1e123e9e501595a7406620d6ee` 收口；本切片只运行其冻结合同测试，不修改 CI、归档、回滚或 Stage 7 caller 文件。

### 禁止触碰

- 上一 `e730fedf6be9fe1e123e9e501595a7406620d6ee` 脚本修复切片曾仅对 `Tools/Stage7/Invoke-Stage7EditorBenchmark.ps1`、`Tools/Stage7/Invoke-Stage7SnapshotDiagnosticMatrix.ps1` 与 `Tools/Stage7/Test-Stage7WindowsPlayerCaptureContract.ps1` 三个状态门脚本授予窄修改权；该例外不延续到当前 `9eae`。当前切片对整个 `Tools/Stage7/`、`Assets/Game/AOT/Performance/Jobs/`、`Assets/Game/Editor/Stage7/` 及 Stage 7 Player/C#、schema 4、CaptureFlags、矩阵行为、等待、重试、判定语义均禁止写入，实施提交 `136cff4cc5ca4e87ee7f815df4184c547a0eb0fd` 的既有语义继续冻结。
- `Assets/TextMesh Pro/Fonts/LiberationSans.ttf`：协调闸门外部记录其工作区长度为 350200 字节、SHA-256 为 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`、工作文件 blob 为 `0d896af609761b41a0a6519d8b7056f66d2b1d2c`、index/HEAD blob 为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`；本切片不得读取内容、重新哈希、恢复、刷新索引、暂存、覆盖、提交或夹带。
- 三个历史 stash 不得应用：`9c4152bd7035a861ebbaaf045bf98cf4656a4862`、`7b90c95e63d60f2d7a420e95c2ff008bdeaab788`、`294bdf7f67e2adaade9c606e388f9d257ce5d300`。
- 当前 `9eae` 只完成 helper LFS clean/no-write 合同修复；Unity、Installer、Player、AC-6 正式链、Stage 7、BuildReport、Development 归档与回滚正向冒烟调用均为 0。不得在本任务水合真实仓库、运行 AC-5、Release、签名、AC-7 或其他平台验收，也不得升级依赖或工具。
- 不读取或写入其他 worktree，不复制其他 worktree 的 `.csproj`、Player、包、日志、报告或运行工件，也不把同机其他任务进程和文件当作本轮证据。

### 上一 `c25f` 环境验证切片迁移身份（历史事实）

- 上一 `c25f` 环境验证切片的锁定 NuGet 源/目标均为 58 个文件、2421533 字节，精确清单 SHA-256 为 `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；TGF 工具缓存源/目标均为 24 个文件、27833420 字节，精确清单 SHA-256 为 `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`。该历史切片只迁移这两个目录，没有读取或复制相邻文件。
- 上一 `c25f` checkout 使用的仓库外 Git LFS `3.7.1` exe/官方 ZIP SHA-256 分别为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`、`8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`；当时本地对象 fsck 通过，123/123 路径水合后为 0 指针、0 缺失、33187108 字节，清单 SHA-256 为 `e4f227defa184a69510b89f4ca4c8e0e251960d99121a74cb0ae7c01174eca54`，冻结字体零命中。该事实不是 `1506` 当前 checkout 的水合证据。
- 上一 `c25f` Worktree 的唯一一次 Unity 冷导入生成 48 个根目录工程；四个冻结入口的递归闭包精确为 20 个、1527291 字节，工程清单 SHA-256 为 `12e82b4d53aff9d1f5becbdc366e065708ea6cafa83c8791275aa118eb905a96`。闭包含 40 处且仅指向当时 `c25f` Worktree 的绝对引用，6065 个静态依赖全部存在，非预期外部路径与其他 Worktree 引用均为 0。
- 上一 `c25f` Worktree 四个入口 SHA-256 为 Contracts `4f2cfacd2c0ff4cc7f6bdd894ed4a047c5d4c534b4f4f292f0a0881d4d35419b`、Transport `8da2df48ea0dadba899e2d504e91b653fdbbccb18107dba42d34cda2267a8237`、NetworkHandlers `4ed97ceff6fd29a34b96321bcf407f65e82439c38d1de2c0f81aecb02da5504e`、Stage5 Tests `8928e2996c2b5ae2752b2295b5a636b390d1fee08f751d34e6e37741e8d142fe`；相关工程、Library 与日志均由当时 Worktree 生成或验证且不得提交。
- 以上均为上一 `c25f` 历史环境工件与证据，不属于 `1506` 当前状态；当前任务不得复制、迁移、提交或用其解除任何门禁。

## 5. 上一 `c25f` 环境验证切片预算与停止条件（历史事实）

- Unity 启动预算固定为 1/1，实际调用 1/1、退出码 0；不得启动第二次 Unity、Player 或借用同机其他任务进程。
- `tgfctl v2.2.0` 临时项目原子生成与来源验证各执行一次并通过；不升级、替换或切换工具来源。
- `pwsh -NoProfile -File .\Tools\TGF\Test-TGFUnityIntegration.ps1 -PrepareOnly` 预算为 1/1，实际调用 1/1、退出码 0；不得新增跳过参数或再次运行。
- `PrepareOnly` 已通过既有同步检查、冻结原始字节断言、静态编译、本地参考服、鉴权和协议冒烟；本切片到此停止，不运行正式链，也不在本切片扩张环境或代码。
- 上游 `development-windows` 正式链在本切片调用为 0；不得重建 Player、Stage 7、BuildReport、归档或运行 AC-7。
- 同一根因只允许原始失败和两次有效修复复验；第三次仍失败即停止叠加修复并交接。
- 单任务累计活跃执行上限 4 小时；每 90 分钟运行治理检查点；上下文压缩上限 2 次；直接且不得派生的子代理上限 3 个。
- 任一冻结字体身份漂移、Git 出现来源不明的受跟踪变更、需要写入禁止文件、需要第二次 Unity 启动、需要从其他 worktree 取证或累计预算触界，立即停止到安全状态并交接。

## 6. 历史切片启动现场与已知事实

- 上一 `c25f` 环境验证切片的唯一 Worktree 为 `C:\Users\Administrator\.codex\worktrees\c25f\Framework`，该切片启动时 detached HEAD 为 `c47e4dd0baa2064957669592cae8ca578b9b1d64`；收到当时的 `MIGRATION_READY` 后独立复核初始 Git 状态只有预存 ` M "Assets/TextMesh Pro/Fonts/LiberationSans.ttf"`，根目录 `.csproj` 为 0、Library 与 `.env.dev` 不存在，Unity 与 8081/8082 均为 0。
- 冻结字体身份仅采用协调闸门提供的外部只读记录；本切片没有读取内容、重新哈希、恢复、刷新索引、暂存、覆盖或提交该文件，收口时继续作为唯一预存修改隔离。
- 上一 `c25f` 切片的两份锁定缓存目标预先不存在；迁移前后按协调补充的精确 `Sort-Object FullName`、小写文件 SHA-256、末尾 LF、UTF-8 无 BOM 算法逐文件复核一致。当时的 LFS 对象、工程文件、Library、TGF 临时项目、凭据路径和日志均来自上一 `c25f` Worktree，不使用旧 `a771` 或其他 Worktree 工件。
- Go 自报 `go1.26.4`；同一绝对路径 `C:\Users\Administrator\go\bin\tgfctl.exe` 自报 `tgfctl v2.2.0`，文件 SHA-256 为 `ce37766e9e11462d5a604033c81a7b301697ca9f6415e49d6647d10e5818bc85`。冻结清单与初始化脚本的 module/profile/data/protocol/deploy/security 逐项一致，脚本输入 `latest` 解析后必须得到冻结 `v2.2.0`。

### 6.1 历史 AC-6 正式链首次失败结果

- 归档回滚工具阶段由中文提交 `1d4ac792ab012b8b90d90cfbd68fa3d031a41e6c` 收口，提交文件严格为 `DEVELOPMENT_STATUS.md`、`Tools/Build/Test-DevelopmentWindowsArchiveRollback.ps1` 和 `Tools/Build/Test-ReleaseArchiveContracts.ps1`；`f834190efd8e8980fe87e208780dff245cd7991b` 只是该提交的更早祖先锚点，不是上一切片起点，提交后工作树干净且两项直接合同复验通过。
- 唯一正式链以 `TGF_SOURCE_REVISION=1d4ac792ab012b8b90d90cfbd68fa3d031a41e6c`、Profile `development-windows`、BuildNumber/PackageVersion `stage9-ac6-dev-f834190` 和 `RunStage7WindowsPlayerCapture` 启动；没有传入 `RunStage3SamePlayerDemo`、`RequireComplete`、Release 或其他平台参数。
- 工作流门、1238 个文件的正式事务快照、包锁、参数绑定、归档合同、四平台冒烟合同、NuGet 恢复、Luban 负例/双生成/正式输出复核均先后通过。正式链随后在 `TGF 服务端与 Unity 契约同步` 退出码 1 停止，首个错误为 `MessageIds\TgfProtocolCatalog.Generated.cs` 原始字节漂移；Player 构建、Stage 7、六包正式输出、BuildReport、归档和回滚均未启动。
- 四项原始字节差异全部只来自换行：`TgfProtocolCatalog.Generated.cs` 为 2114/2143 字节、0/29 个 CRLF，SHA-256 `710eeb0fa95090c118c6019e28954b0336acdbdcbb83cd917d20a71cfda2658f`/`dd7b8eca589be113b439e14e11cf1d83f976345a17f102619f3b77d0213d0a84`；`TgfProtocolErrorCodes.Generated.cs` 为 681/698 字节、0/17 个 CRLF，SHA-256 `0eee4468599dc703da9b38ffd056d7bb90ecc5e130062f3226f1415d1450bdd9`/`b8f514a6330e40bf84c5b56b6753395ad2085ac2861b413639fae2da61b3428b`；`TgfProtocolFacts.Generated.cs` 为 1045/1063 字节、0/18 个 CRLF，SHA-256 `de97c9114e9abc6bc0267fb0350a2ffdf0d4282e99fbbd45319a6568b2186189`/`a199eba8e77c5de330e445f4741109d300e7a2965b3dc5c12fa94324a6fbe1fc`；`ProtocolBundle.sha256` 为 534/540 字节、0/6 个 CRLF，SHA-256 `9868b54b1c11d1037907a09e233095f8d76da415d6a9aa2f40ade20c2121ec93`/`96186c592bed97a395e0d34ff349df6bd1e6c2af462596cb234c858fa6f11579`。四项逐项 LF 归一化比较均为完全一致；其余六项协议同步文件原始字节一致。
- 事务审计 `Artifacts/BuildReports/tracked-file-transaction-development-windows.json` 为 1355 字节、SHA-256 `dd5e90782601fb4b63aa75a65541bf8edc211f635a738c2fcd9121580ad2559b`，记录 `workspaceInitiallyClean=true`、`changedFileCountBeforeRestore=0`、`restored=true` 和空的 `workspaceStatusAfterRestore`。结束后 BuildReport、Development Player、Stage 7 Editor/Windows 与正式 ZIP 路径均不存在，相关进程为 0；冻结字体仍为 350200 字节、SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`，raw/HEAD/index blob 均为 `626dd9364f12c6036ec8eae38c4fc73735b9ed23`。
- 失败首责在本切片未获授权的 `Tools/TGF/Sync-TGFUnityProtocol.ps1` 与 `Tools/TGF/Export-TGFUnityProtocol.ps1` 确定性换行合同，不在 AC-6 归档编排或回滚验证器。修复后必须重新启动完整链，当前切片的 1/1 预算已消费，因此按冻结停止条件不做越权修改、不做第二次正式链并安全交接。

### 6.2 TGF Unity 协议 LF 确定性修复结果

- 红测先于生产修复完成：强化后的 `Test-TGFUnityProtocolExport.ps1` 以退出码 1 精确拒绝 `ProtocolBundle.sha256` 中的 CR 字节；`Sync-TGFUnityProtocol.ps1 -Check` 以退出码 1 精确拒绝 `MessageIds\TgfProtocolCatalog.Generated.cs` 原始字节漂移。
- 最小实现只修改四个既有写入点：导出索引和三份同步生成 C# 均改为 `WriteAllText`、UTF-8 无 BOM、显式 LF 和末尾 LF。`TgfProtocolFacts.Generated.cs` 的冻结常量继续按历史 CRLF 规范化索引字节计算，避免仅因输出换行修复改变协议内容；十项冻结生成目标均未发生字节变化。
- `Test-TGFUnityProtocolExport.ps1` 通过并输出 `[TGF_UNITY_PROTOCOL_EXPORT_DETERMINISTIC]`；它连续导出两次，逐文件比较七项 SHA-256，并对六项文本输出验证合法 UTF-8、无 BOM、无 CR 且以 LF 结尾。`Sync-TGFUnityProtocol.ps1 -Check` 通过并输出 `[TGF_UNITY_PROTOCOL_SYNC_VERIFIED]`。
- 两次实际同步均输出 `[TGF_UNITY_PROTOCOL_SYNCED]`；十项目标在生成前、第一次和第二次生成后的 SHA-256 完全一致，且 `git hash-object --no-filters` 与各自 HEAD 对象逐项相同。四个受影响冻结工件证据为：Catalog `2114` 字节、29 LF、SHA-256 `710eeb0fa95090c118c6019e28954b0336acdbdcbb83cd917d20a71cfda2658f`；ErrorCodes `681` 字节、17 LF、SHA-256 `0eee4468599dc703da9b38ffd056d7bb90ecc5e130062f3226f1415d1450bdd9`；Facts `1045` 字节、18 LF、SHA-256 `de97c9114e9abc6bc0267fb0350a2ffdf0d4282e99fbbd45319a6568b2186189`；Bundle `534` 字节、6 LF、SHA-256 `9868b54b1c11d1037907a09e233095f8d76da415d6a9aa2f40ade20c2121ec93`。四项均为 UTF-8 无 BOM、0 CR。
- LF 修复切片中的 `Test-TGFUnityIntegration.ps1 -PrepareOnly` 首次在静态前置缺少 `Google.Protobuf 3.36.0` DLL 处失败；项目既有 `Test-NuGetCleanRestore.ps1 -RestoreOnly` 随后严格恢复 `packages.config` 锁定的五个包并输出 `[NUGET_CLEAN_RESTORE_READY]`，未升级依赖。该切片受影响复验已通过同步检查和新增冻结原始字节断言，但在四个 Unity 生成 `.csproj` 缺失处停止，当时尚未进入静态编译、参考服启动或协议冒烟。
- LF 修复切片的失败收口复核确认端口 `8082` 无监听、相关 Unity/Player/参考服/协议冒烟/令牌签发进程为 0；该切片未启动 Unity，未运行 AC-6 正式链、Player、Stage 7、BuildReport、归档、Release 或 AC-7，`TGF-LF-4` 当时保持待验证。其后继真实验证结果见 6.3，两个切片均不得标记为 AC-6 或项目完成。

### 6.3 TGF Unity 静态/集成门真实验证结果

- Unity 绝对路径为 `E:\unity\Editor\6000.5.10f1\Editor\Unity.exe`，产品版本 `6000.5.10f1_3bd4f66ad299`、文件 SHA-256 `1766dfb9e4c7ae7c62f0cd155530a6f7efcb6ce820b648758d744a9f93558f4f`。唯一一次命令为 `"E:\unity\Editor\6000.5.10f1\Editor\Unity.exe" -batchmode -nographics -quit -disable-assembly-updater -projectPath C:\Users\Administrator\.codex\worktrees\260f\Framework -logFile C:\Users\Administrator\.codex\worktrees\260f\Framework\Logs\TGFUnityValidation\unity-project-generation.log`；运行时间为 `2026-08-29T01:13:43.0243424+08:00` 至 `2026-08-29T01:17:30.5479255+08:00`，PID `8532` 自然退出，退出码 0。日志为 3570030 字节、SHA-256 `8c5a558bc99d579aa4fd2459a831b1e44d3d0e2e32829d2ecd4deb65ac26f806`，包含 `Exiting batchmode successfully now!`。
- 四个工程文件均在 Unity 启动后、退出前由当前项目生成，`AssemblyName` 与文件名一致，生成器均为 Visual Studio Editor `2.0.26`，且全部未被 Git 跟踪并受 `*.csproj` 忽略：`TGF.Game.Network.Contracts.AOT.csproj` 为 44012 字节、SHA-256 `61683bb9bb444ea15cf2ba1599eae69bace38b8a1d024170cbbf71916a6d8e00`、ProjectGuid `{3E743FDD-83E6-3392-89C8-D28F10809689}`；`TGF.Game.Network.Transport.AOT.csproj` 为 79722 字节、SHA-256 `a3d7e0bd5c5d30a5488532c291eb4f2fc3d400cf4d5e40038a7720c53c3b2875`、ProjectGuid `{487F0AB8-574F-322D-3468-848F3F60C752}`；`TGF.Game.HotUpdate.NetworkHandlers.csproj` 为 43447 字节、SHA-256 `51613e2a8040c464f7162886fc829102c3a476e66b770dd6cbf6c875beb10ee9`、ProjectGuid `{514843D2-FFBD-5F64-BB94-9AB152C065B7}`；`TGF.Game.Tests.EditMode.Stage5.csproj` 为 80490 字节、SHA-256 `4cca4e7f1b0e24f7412618075c9ceabf65f12999e193eabe941d0fcd23d35eb4`、ProjectGuid `{DD967925-C977-0260-ADC6-4A9CE19BD823}`。
- 唯一一次集成命令为 `pwsh -NoProfile -File .\Tools\TGF\Test-TGFUnityIntegration.ps1 -PrepareOnly`；运行时间为 `2026-08-29T01:20:25.5133628+08:00` 至 `2026-08-29T01:21:42.7983525+08:00`，退出码 1。失败前两轮协议生成、导出和同步检查均通过并分别输出 `[TGF_PROTOCOL_GENERATED]`、`[TGF_UNITY_PROTOCOL_EXPORTED]` 与 `[TGF_UNITY_PROTOCOL_SYNC_VERIFIED]`，随后输出 `[TGF_UNITY_CLIENT_STATIC_READY]`；五份静态编译日志均已产生且无新增跳过参数。
- `Logs/CI/TGF/static-compile/` 下五份静态编译日志身份分别为：`Stage6Tests.log` 2726373 字节、SHA-256 `4c97fb3c1b0f04dc1ecefc269e53651aa8f93444a4fff4dc535ff1fb553409ad`；`TGF.Game.HotUpdate.NetworkHandlers.csproj.log` 80782 字节、SHA-256 `f8ed6d4a2558efb405c84901e407935e5881c249600da16dd69e7dae30f625cc`；`TGF.Game.Network.Contracts.AOT.csproj.log` 57082 字节、SHA-256 `ab031ee191e728f0b9e603dd3ac25e33a629f0252da642a81cdad6367bd2f8e1`；`TGF.Game.Network.Transport.AOT.csproj.log` 372271 字节、SHA-256 `c59beb5dfc842d53dd929dcc50daa2e43a15b807ee74280ca4b528379c9c1fb3`；`TGF.Game.Network.Transport.AOT.WebGL.csproj.log` 374447 字节、SHA-256 `fb560e636f118f928c87c4e25fd7808a7759e279bbe6fd74ede9767dd67a5c66`。
- 本地参考服已真实监听 `0.0.0.0:8082/ws`，协议冒烟完成无效握手拒绝、有效握手与心跳后，在签发本地短期登录令牌处首次失败：`TGF WebSocket 协议冒烟失败： 签发本地短期登录令牌失败: tgf/rpc: login token secret 未配置`，外层在 `Tools/TGF/Test-TGFUnityIntegration.ps1:190` 抛出“服务端协议冒烟失败，退出码 1”。`Logs/CI/TGF/stage6-tgf-protocol-smoke.log` 为 2596 字节、SHA-256 `1340b79f7ea1ce487cb135b8bb638a7cc45bbc93431b3321d7e3011f51350b50`；参考服 stdout/stderr 日志 SHA-256 分别为 `3483ef02997128cceb4515905ba7c1655f1b02262c908061265aebfd42bd8a81` 与 `7fc6f8d6d81b773063f6a4b25afd0a606378e0e9e9a59844affb3e379e23a950`。未输出 `[TGF_PROTOCOL_SMOKE_READY]` 或 `[TGF_UNITY_INTEGRATION_PREPARED]`。
- `finally` 清理后 Unity、UnityCrashHandler64、UnityShaderCompiler、bee_backend、TGFFramework、framework-server、protocol-smoke 与 local-token-issuer 相关进程均为 0，端口 8081/8082 无监听，`credential.tmp` 不存在，当前进程没有 `TGF_STAGE6_*` 环境变量。Unity 导入产生的 `UniversalRenderPipelineGlobalSettings.asset` 序列化漂移已恢复为起始提交对象 `aadd86ef6e3c55f0992799544ee477df18eea469`；冻结字体与协议生成内容均未进入变更，受跟踪变更只剩本状态源。
- 该失败是缺少当前范围未获授权创建的本地验证配置，而不是工程文件或静态编译失败。本切片按首个失败项停止，不创建 `.env.dev`、不注入密钥、不修改代码或脚本、不第二次启动 Unity、不重跑 `-PrepareOnly`，并保留完整协议冒烟验收。

### 6.4 上一 `c25f` Worktree 自有 Unity 冷导入、dev-generated 与 PrepareOnly 结果

- 唯一一次 Unity 冷导入使用 `E:\unity\Editor\6000.5.10f1\Editor\Unity.exe`，产品版本 `6000.5.10f1_3bd4f66ad299`、文件 SHA-256 `1766dfb9e4c7ae7c62f0cd155530a6f7efcb6ce820b648758d744a9f93558f4f`；从 `2026-08-29T02:07:18.0558662+08:00` 至 `2026-08-29T02:10:58.1973785+08:00` 以上一 `c25f` Worktree 为 `-projectPath` 运行，PID `31512` 自然退出、退出码 0。日志 `Logs/TGFUnityValidation/unity-project-generation.log` 为 3518833 字节、SHA-256 `6d42785091380252e1dd9dc3deeb4fbb5c5638754fed43bb27cf14457fccea9a`，成功退出标记恰好一次。
- 冷导入前根目录 `.csproj` 为 0 且 Library 不存在；退出后生成 48 个根工程，全部写入时间位于该次导入窗口，Library 创建于 `2026-08-29T02:07:19.4612083+08:00`。四入口 20 项闭包的 6065 个静态依赖全部存在，其中 693 个属于上一 `c25f` Worktree、5352 个属于锁定 Unity 工具链、20 个属于已安装 Visual Studio Unity analyzer；非预期外部路径、缺失依赖和其他 Worktree 引用均为 0。
- 临时目标 `Tools/TGF/.cache/dev-generated-reference-a0-c47e4dd0` 在生成前不存在且受 `Tools/TGF/.gitignore:1` 的 `/.cache/` 覆盖。同一绝对路径 `C:\Users\Administrator\go\bin\tgfctl.exe` 按冻结参数各执行一次原子 `init` 与 `verify`，两者退出码均为 0；没有使用 `--force`、`--skip-checks` 或 `--git-init`。
- 临时 `.tgf-scaffold.json` 的 generator/module/profile/data/protocol/deploy/security/tgfVersion 依次为 `v2.2.0`、`example.com/tgf/framework-server`、`single`、`none`、`websocket`、`local`、`dev-generated`、`v2.2.0`，清单 SHA-256 为 `bc125dd91c27ff351790f73715435a8c91c5aad9ac4a5b4232b3828a5ee88e6f`。临时和目标 `.env.dev` 只做路径级存在、复制、Git 忽略与未跟踪检查；内容未读取、回显、哈希或记录。
- 唯一一次 `pwsh -NoProfile -File .\Tools\TGF\Test-TGFUnityIntegration.ps1 -PrepareOnly` 从 `2026-08-29T02:17:51.6671012+08:00` 运行至 `2026-08-29T02:18:49.3847611+08:00`，退出码 0；取得两轮协议生成/导出/同步验证、`[TGF_UNITY_CLIENT_STATIC_READY]`、真实参考服鉴权、`[TGF_PROTOCOL_SMOKE_READY]` 与 `[TGF_UNITY_INTEGRATION_PREPARED]`。上一 `c25f` 证据目录含 10 份日志、3625263 字节，清单 SHA-256 为 `c59f1bf9e99efe6f72b9d4d9f1ef7d7aefa4a8649726bcaff0904a3b1e175381`；协议冒烟日志 SHA-256 为 `93a4693a609fff300b257af6591be80bd8a176c3504521f3ff20e86cdf4d4278`，成功标记恰好一次。
- 收口复核确认上一 `c25f` Worktree 绑定进程、Unity 及其子进程、参考服、协议冒烟和令牌签发进程均为 0，端口 8081/8082 无监听，`credential.tmp` 不存在，当时执行进程无 `TGF_STAGE6_*` 环境变量；没有按全局进程名清理，也没有启动 Player 或第二次 Unity。冷导入产生的 `UniversalRenderPipelineGlobalSettings.asset` 序列化漂移已从对象 `20309a77499b5416c4a62c57bcec6cfef6cb363b` 精确恢复为起始 HEAD 对象 `aadd86ef6e3c55f0992799544ee477df18eea469`，未恢复或暂存冻结字体。

### 6.5 上一 `9f9a` AC-6 Development 正式归档切片首个环境阻塞

- `MIGRATION_READY` 后在唯一 cwd `C:\Users\Administrator\.codex\worktrees\9f9a\Framework` 复核 detached HEAD `486297b83e31007a3d8fb909602fe61a4fe3c930`、父提交 `c47e4dd0baa2064957669592cae8ca578b9b1d64`、相关进程 0、8081/8082 监听 0、根 `.csproj` 0，以及七个冻结初始目标均不存在。真实 Git 状态只有预存 ` M "Assets/TextMesh Pro/Fonts/LiberationSans.ttf"`。
- 只从获授权的正式项目目录 `E:\aiproject\UnityProject\Framework` 读取四个精确源目录并迁移到相同相对路径。源/目标身份逐项一致：`Assets/Packages` 为 58 文件、2421533 字节、清单 `4264d1cedf8d32901a2401089fbe7bdca86e1d37ffd658b118ea0191ae4a3571`；`Tools/TGF/.cache/toolchain` 为 24 文件、27833420 字节、清单 `d560cfb540f35fc12192541c38b4fa6c899a17019749367065aca5ff901b9c0a`；`Tools/Luban/.cache` 为 2 文件、2230588 字节、清单 `20faae83ae65e71694ac51d884c7594adf040de57c0bb3a5f61ff8f3e4f99a8f`；`Tools/Luban/.runtime` 为 155 文件、6002879 字节、清单 `5f1a31231c3702a6f2b7958ca642d1ee2c4b1886982eb60ac8946232ff1fa6e2`。统一清单均按相对路径、长度、小写 SHA-256、末尾 LF 和 UTF-8 无 BOM生成，239/239 目标文件受 Git 忽略。
- 仓库外 `git-lfs.exe` 文件 SHA-256 为 `690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a`，自报 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`；官方 Windows amd64 ZIP SHA-256 为 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`。水合前后对象 `fsck --dry-run --objects HEAD` 均通过；123 项精确路径由 0 水合/123 指针变为 123 水合/0 指针/0 缺失，冻结字体命中 0，总计 33187108 字节，清单 SHA-256 为 `e4f227defa184a69510b89f4ca4c8e0e251960d99121a74cb0ae7c01174eca54`。
- 四缓存迁移前后真实 index 身份均为 161034 字节、mtime `2026-08-28T18:36:32.9300238Z`、SHA-256 `3ac1f2b9d81a107257ee752d08c6989c67518e67b95e17eb116ac1e662485a16`。LFS 水合窗口中唯一写命令为对上述 123 个精确路径执行的便携 `git-lfs checkout`；随后真实 index 变为 160748 字节、mtime `2026-08-28T18:47:11.3898375Z`、SHA-256 `0bd12e0e19350502163221580021dacc7ae863902957616a93fd79da6efd6397`。本切片没有尝试恢复、重建或覆盖真实 index；预期 LFS 工作文件已水合，但通过 Git 过滤器仍为清洁，水合后唯一可见的受跟踪状态继续是冻结字体的未暂存 `M`，没有暂存或其他路径变化。
- 本切片从未读取字体内容，从未对字体调用 `Get-FileHash`、`git hash-object` 或等价哈希，也未写入、覆盖、恢复或暂存该路径。字体长度 350200、工作文件 SHA-256 `e5b0af421ea2bfbc1ac8d251d647268087ae82786234c57f757d1f0b90fa8b49`、工作文件 blob `0d896af609761b41a0a6519d8b7056f66d2b1d2c`、index/HEAD blob `626dd9364f12c6036ec8eae38c4fc73735b9ed23` 均只继续采用协调闸门的外部冻结记录，没有在本轮重新验证。水合前后 `git status` 均显示首列为空、第二列 `M`，因此 Git 可见状态仍为 index 与 HEAD 一致、仅工作文件预存修改。
- 正式链前只读合同审查确认首责一：`Tools/CI/FrameworkWorkflowGate.ps1:176-188` 只允许 `GIT_PAGER` 与 `GIT_TERMINAL_PROMPT`，并拒绝其他全部 `GIT_*` 环境变量；正式 CI 在 `Tools/CI/Invoke-FrameworkCI.ps1:2091-2175` 建立事务前执行该动态合同。因此精确的 `GIT_INDEX_FILE` 与 `GIT_OPTIONAL_LOCKS=0` 会被现有门禁拒绝，不能作为获支持的隔离方案。
- 首责二：CI 虽在 `Tools/CI/Invoke-FrameworkCI.ps1:2189-2192` 把冻结字体传入事务排除列表，但 `Tools/CI/FrameworkTrackedFileTransaction.ps1:171-189` 先对 `git ls-files --cached` 返回的每个路径调用 `Get-FrameworkTransactionFileState`，之后才判断是否排除；该函数在 `93-102` 行对存在文件执行 SHA-256。`skip-worktree` 不会把字体从 cached 列表移除，故正式链仍会在排除生效前读取并重新哈希冻结字体。清除 alternate index 后，回滚脚本的真实状态门还会在 `Tools/Build/Test-DevelopmentWindowsArchiveRollback.ps1:601-608` 拒绝预存字体 `M`。
- 上述冲突满足“现有 Git/脚本合同不支持严格隔离”的冻结停止条件。alternate index 未创建，`GIT_INDEX_FILE`/`GIT_OPTIONAL_LOCKS` 子进程环境未设置；HybridCLR Installer 0/1、Unity 0、Player 0、正式链 0/1、Stage 7 0、BuildReport 0、正式 ZIP 0、回滚 0/1，`tgfctl init/verify`、`PrepareOnly` 与网络集成也均为 0。本任务没有修改任何功能代码或脚本。
- 上一 `9f9a` 切片安全收口复核为：该 Worktree 绑定进程 0，8081/8082 监听 0，`.env.dev`、`credential.tmp`、Library、`HybridCLRData/LocalIl2CppData-WindowsEditor` 和 alternate index 均不存在，当时执行进程不存在 `TGF_*`、`GIT_INDEX_FILE` 或 `GIT_OPTIONAL_LOCKS` 临时环境。四缓存和 123 个 LFS 水合文件仅作为上一 `9f9a` Worktree 被忽略/过滤的历史环境状态保留，未提交。

## 7. A1 安全勘误与官方核验

- A0 曾按任务输入把本机 Git LFS `3.6.0` 作为执行版本；官方安全公告确认 `3.0.0` 至 `3.7.0` 的 `checkout`/`pull` 存在越界写入风险，修复版本为 `3.7.1`，因此本任务未调用本机 `3.6.0`，也未开始水合。
- 用户已明确要求以仓库外便携 `3.7.1` 纠正执行事实。该变化只替换一次性任务工具，不改变 TaskKey、产品范围、仓库依赖、版本锁、验收项、完成条件或停止条件，故按长任务协议记为 `A1`，不属于产品范围扩张。
- Git LFS [v3.7.1 官方发布页](https://github.com/git-lfs/git-lfs/releases/tag/v3.7.1)确认 Windows amd64 ZIP 的 SHA-256 为 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`；[官方安全公告 GHSA-6pvw-g552-53c5](https://github.com/git-lfs/git-lfs/security/advisories/GHSA-6pvw-g552-53c5)要求升级到 `3.7.1`。
- Unity `6000.5.10f1`、Unity CLI `1.0.0-beta.5`、HybridCLR `8.14.1`、YooAsset `2.3.19`、NuGetForUnity `4.5.0` 和 MessagePack `3.1.7` 的准确版本、支持状态与既有接入方式均已从各自官方发布页、文档或官方仓库完成只读核验。Unity CLI 仍为 experimental beta；YooAsset `2.3.19` 与项目实际 SBP `2.6.1` 的组合必须由真实 Windows 构建验证，不冒充官方认证兼容。
- NuGet 清单恢复入口 `Tools/Validation/Test-NuGetCleanRestore.ps1 -RestoreOnly` 符合 NuGetForUnity `4.5.0` 官方首次打开 Unity 前的 CLI 恢复流程；本轮已使用 .NET SDK `10.0.400` 一次恢复成功，精确包集合见 AC-1 执行证据。
- HybridCLR 既有 Installer 使用本地 libil2cpp 安装模式，符合 `8.14.1` 官方入口；本轮安装一次通过，随后真实 Windows Generate All 和 IL2CPP 构建均通过。Stage 9 EditMode 测试使用完整测试名白名单 `^TGF\.Game\.Tests\.EditMode\.Stage9\.`，未执行任何 Stage 7 用例。

官方版本来源：

- Unity：[6000.5.10f1 发布说明](https://unity.com/cn/releases/editor/whats-new/6000.5.10f1)、[Unity 6000.5 Editor 命令行参数](https://docs.unity3d.com/6000.5/Documentation/Manual/EditorCommandLineArguments.html)、[Unity CLI 发布说明](https://docs.unity.com/en-us/unity-cli/release-notes)与[使用指南](https://docs.unity.com/en-us/unity-cli/use-unity-cli)。
- HybridCLR：[v8.14.1 package.json](https://github.com/focus-creative-games/hybridclr_unity/blob/v8.14.1/package.json)、[版本映射](https://github.com/focus-creative-games/hybridclr_unity/blob/v8.14.1/Data~/hybridclr_version.json)与[安装说明](https://www.hybridclr.cn/en/docs/basic/install)。
- YooAsset：[2.3.19 发布页](https://github.com/tuyoogame/YooAsset/releases/tag/2.3.19)与[包清单](https://github.com/tuyoogame/YooAsset/blob/2.3.19/Assets/YooAsset/package.json)；SBP：[Unity 6000.5 官方包页](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.scriptablebuildpipeline.html)。
- NuGetForUnity：[v4.5.0 发布页](https://github.com/GlitchEnzo/NuGetForUnity/releases/tag/v4.5.0)与[首次检出恢复说明](https://github.com/GlitchEnzo/NuGetForUnity/blob/v4.5.0/README.md#restoring-packages-after-a-fresh-checkout)。
- MessagePack：[v3.1.7 发布页](https://github.com/MessagePack-CSharp/MessagePack-CSharp/releases/tag/v3.1.7)、[Unity 支持说明](https://github.com/MessagePack-CSharp/MessagePack-CSharp/blob/v3.1.7/README.md#unity-support)与[AOT 说明](https://github.com/MessagePack-CSharp/MessagePack-CSharp/blob/v3.1.7/README.md#aot-code-generation)。
- .NET：[SDK 10.0.400 官方下载页](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)与[运行时 Major roll-forward 说明](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet#options-for-running-an-application)。
- TGF 与协议工具：[tgf v2.2.0 发布页](https://github.com/thkhxm/tgf/releases/tag/v2.2.0)、[Go 发布历史](https://go.dev/doc/devel/release)、[protobuf v36.0 发布页](https://github.com/protocolbuffers/protobuf/releases/tag/v36.0)与[protobuf-go v1.36.11 发布页](https://github.com/protocolbuffers/protobuf-go/releases/tag/v1.36.11)；本轮实际版本分别为 `tgfctl v2.2.0`、`go1.26.4`、`protoc 36.0` 与 `protoc-gen-go v1.36.11`，均未升级。

### AC-1 执行证据

- 仓库外官方 ZIP：`C:\Users\Administrator\AppData\Local\CodexTaskTools\Framework-Stage9-A1\git-lfs-3.7.1\git-lfs-windows-amd64-v3.7.1.zip`，实测 SHA-256 `8683cdc3d6c029b49393dcebbaa6265bd6efd9abdcf837be855b4cd42e5e80b6`；解压二进制自报 `git-lfs/3.7.1 (GitHub; windows amd64; go 1.25.1; git b84b3384)`，未全局安装或配置。
- 当时 AC-1 checkout 无 `origin`，但共享本地 LFS 对象库 `fsck --dry-run --objects HEAD` 通过；使用便携二进制对 `ls-files` 返回的 123 个精确路径执行 `checkout` 后，`HYDRATED_COUNT=123`、`NOT_HYDRATED_COUNT=0`，总写入约 33 MB。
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

- 当前 TaskKey 在本 `0a92` Worktree 完成 `MIGRATION_READY` 后开始计时，累计活跃执行未达 90 分钟检查点，4 小时强制边界未触达；本任务上下文压缩 0/2，新增顶层子目标已冻结。
- 用户明确禁止派生子代理；本任务直接子代理为 0，未创建、运行或遗留任何子代理。除获授权的正式项目四缓存与共享 LFS 对象外，没有读取、复制或取证其他 Worktree；已删除的 `0bea` 未使用或重建。
- `AC6-D1` 的四缓存、冻结工具、transport、自测、水合、helper、Installer/冷导入与工程闭包全部为已验证。唯一正式链 1/1 在事务前因缺少 `TGF_CONNECT_PROFILER=1` 首错退出；本任务严格停止，没有补设环境重跑、修改代码或运行回滚，`AC6-D2` 至 `AC6-D5` 保持未通过。
- 本接力没有运行普通 status、raw/wide Git 状态或宽泛 diff；Git 状态只使用共享排除 helper，提交对象与 index/config/hooks 只做精确只读身份核对。冻结字体内容与 HEAD blob 均未读取，未哈希、写入、恢复、刷新 index、暂存、覆盖或提交，no-read 可证明。
- 本任务实际预算为 transport 自测 1/1、水合器 1/1、Installer/冷导入 1/1、正式链 1/1、回滚 0/1；`git-lfs smudge` 123 次。`tgfctl`、dev-generated、`.env.dev`、`PrepareOnly`、网络集成、Player、Stage 7、BuildReport、六包正式输出、Development ZIP、AC-5/Release、AC-7 与其他平台均为 0。
- 提交边界固定为仅 `DEVELOPMENT_STATUS.md`，使用中文提交信息收口。下一动作属于新的独立 AC-6 Development 正式链任务；必须重新冻结新的 SourceRevision、完整环境前置与预算，并在正式命令前显式满足脚本要求的 `TGF_CONNECT_PROFILER=1`，不得在本 TaskKey 重跑或消费回滚预算。
