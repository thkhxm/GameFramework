# 阶段 3：资源与热更新链路

## 目标与边界

阶段 3 将 YooAsset `2.3.19` 与 HybridCLR `8.14.1` 接入阶段 2 的稳定 AOT 接口，形成唯一资源与代码更新主线。AOT 只依赖 `IHotUpdateEntry`、固定程序集名和固定类型名，不引用任何 `TGF.Game.HotUpdate.*` 具体程序集；业务代码不得直接调用 Addressables、`Resources.Load` 或 YooAsset 句柄。

版本与官方来源已经在 `Packages/manifest.json`、`Packages/packages-lock.json` 和 `Docs/VERSION_MATRIX.md` 固定：

- YooAsset `2.3.19`：[官方发布页](https://github.com/tuyoogame/YooAsset/releases/tag/2.3.19)。
- HybridCLR `8.14.1`：[官方发布记录](https://github.com/focus-creative-games/hybridclr_unity/blob/main/RELEASELOG.md#8141)。
- Unity `6000.5.10f1`，YooAsset 实际解析的 Scriptable Build Pipeline 为 `2.6.1`。

## 六包清单与强类型路由

| 强类型包 | YooAsset 包名 | 地址前缀 | 收集目录 | Player 内置规则 |
|---|---|---|---|---|
| `Bootstrap` | `BootstrapPackage` | `bootstrap:` | `Assets/Game/Content/BootstrapPackage` | 全部内置，并在六包构建首包清理旧内置目录 |
| `Code` | `CodePackage` | `code:` | `Assets/Game/Content/CodePackage` | 全部内置，提供离线启动基线 |
| `Config` | `ConfigPackage` | `config:` | `Assets/Game/Content/ConfigPackage` | 全部内置 |
| `Localization` | `LocalizationPackage` | `localization:` | `Assets/Game/Content/LocalizationPackage` | 仅 `locale.shared;locale.zh-CN` 内置 |
| `Content` | `ContentPackage` | `content:` | `Assets/Game/Content/ContentPackage` | 全部内置 |
| `Platform` | `PlatformPackage` | `platform:` | `Assets/Game/Content/PlatformPackage` | 全部内置 |

YooAsset Builtin 构建会确定性生成 `Assets/StreamingAssets/yoo/`。该目录参与随后 Player 构建并由 CI 随构建证据归档，但属于可重现产物，不进入 Git；`.gitignore` 只忽略该子目录及其 meta，不忽略整个 `Assets/StreamingAssets`。

每个包采用先清空自身内置目录、再复制本轮文件的策略：LocalizationPackage 为 `ClearAndCopyByTags`，其余五包为 `ClearAndCopyAll`。这不是增量累加；旧版本 Manifest、Catalog 或 bundle 不能留在目录中等待运行时碰巧忽略。

`ResourcePackageCatalog` 是包名、前缀与目录的唯一来源。运行时地址必须使用 `包前缀:包内相对地址`，例如 `content:Scenes/Stage3LeaseTest`；裸地址、未知前缀和空地址会在进入 YooAsset 前转成分类错误。

业务代码不直接书写上述文本。`Stage3ResourceIdGenerator` 从六包目录确定性生成 `Assets/Game/HotUpdate/ConfigGenerated/Generated/Resources/GameResourceIds.Generated.cs`，由 `TGF.Game.HotUpdate.ConfigGenerated` 提供可随业务代码更新的 `GameAssetIds` 与 `GameSceneIds`。例如租约测试场景只能通过 `GameSceneIds.Content.Scenes_Stage3LeaseTest` 传入资源服务。六包设置生成入口会同步生成该源码，EditorSimulate 与 SBP 的直接构建入口还会再次验证源码未过期。

CodePackage 的 `assemblies/`、`symbols/`、`metadata/` 是按目标平台变化的描述清单载荷，不进入业务 ID；运行时只通过已校验的 `code:manifest/code-package` 解析它们。`PackageMarker.txt` 同样不是业务资产。其余 Bootstrap、Config、Localization、Content 与 Platform 内容按包序、地址序生成，字段冲突直接阻断生成，保证生成 API 可审查、可重复且不会静默改名。

`Stage3YooAssetProjectGenerator` 生成六包收集设置。普通包按目录收集；LocalizationPackage 按 `Tables/Shared`、`Tables/<locale>` 分组，每个语言形成确定性独立 Bundle：

生成器同时创建并校验固定设置资产 `Assets/Game/Settings/Stage3/Resources/YooAssetSettings.asset`：Builtin/缓存根目录名固定为 `yoo`，Manifest 前缀固定为空；缺失、重复或路径漂移都会让门禁失败。

- 共享表标签为 `locale.shared`，同时携带所有已发现的 `locale.<code>` 标签，以覆盖语言表依赖。
- 中文表标签为 `locale.zh-CN`，英文表标签为 `locale.en`，其他 `Tables/<code>` 自动得到 `locale.<code>`。
- `Tables/Shared`、`Tables/zh-CN`、`Tables/en` 是构建门禁；缺少任一目录直接失败。

阶段 5 下载语言包时只依赖稳定 `IResourceService`：

```csharp
var plan = ResourceDownloadPlan.ForTags(
    "LocalizationPackage",
    new[] { "locale.shared", $"locale.{localeCode}" });
await context.Resources.DownloadAsync(plan, progress, token);
```

`FileCount=0` 与 `TotalBytes=0` 表示由 YooAsset 下载器计算真实缺失量，不代表跳过下载。旧的四参数构造仍保持兼容。

## 四种运行模式

`YooAssetRuntimeSettings` 显式支持：

| 模式 | 文件系统 | 用途 |
|---|---|---|
| `EditorSimulate` | `DefaultEditorFileSystem` | 编辑器测试，根目录由阶段 3 Editor 桥提供 |
| `Offline` | `DefaultBuildinFileSystem` | 没有远端参数的 Player，使用内置六包基线 |
| `Host` | 内置文件系统 + 缓存文件系统 | Windows/Android 等远端更新模式 |
| `Web` | WebServer 文件系统 + WebRemote 文件系统 | WebGL 远端模式 |

Player 使用 `-stage3RemoteRoot <url>` 进入 Host 模式；WebGL 默认使用 `Application.absoluteURL`，也可传同名参数。`-stage3FallbackRemoteRoot <url>` 配置备用 CDN，`-stage3StateRoot <path>` 隔离版本账本和演示证据。

远端目录固定为：

```text
<remoteRoot>/BootstrapPackage/*
<remoteRoot>/CodePackage/*
<remoteRoot>/ConfigPackage/*
<remoteRoot>/LocalizationPackage/*
<remoteRoot>/ContentPackage/*
<remoteRoot>/PlatformPackage/*
```

## 严格包版本契约

包版本会同时进入 YooAsset 清单文件名、SBP 版本目录、缓存路径、远端请求和持久化账本，因此所有入口都必须调用 `ResourcePackageVersionContract`。合法值长度为 1 至 128，首尾为 ASCII 字母或数字，中间只允许 ASCII 字母、数字、点、下划线和连字符。空白、换行、Unicode、路径分隔符、`.`、`..` 和 Windows 设备保留名均无效；`con.txt` 之类带扩展形式也按点号前的设备名拒绝。

契约不做 `Trim`、大小写折叠或 Unicode 规范化。EditorSimulate、SBP、BuildManifest、远端版本响应、下载请求、Manifest 激活以及账本加载/提交观察到的必须是同一原文。`<PackageName>.version` 与 `<PackageName>_<version>.hash` 只能包含非空、无 BOM 的 ASCII 原文，版本和 CRC32 都按 `Ordinal` 精确比较；末尾换行不是合法格式。

## 租约与关闭

- `LoadAssetAsync<T>` 只返回 `AssetLease<T>`；租约释放后才释放 YooAsset `AssetHandle`。
- `LoadSceneAsync` 只返回 `SceneLease`；Additive 场景租约释放会真正等待 `UnloadAsync`。
- 资源服务分别公开活动资产租约数、活动场景租约数和待完成场景释放数，用于自动验收。
- `ShutdownAsync` 先释放遗留租约、等待所有已发起的场景清理，再销毁自身创建的六个包和 YooAssets 全局环境。
- 框架代码没有裸 YooAsset 句柄逃逸路径；取消中的场景句柄同样进入追踪清理。

## 清单更新、稳定指针与回滚

每包版本账本保存 `currentVersion` 和 `previousStableVersion`，采用临时文件写入后原子替换。加载时要求 schema 正确、恰好包含六个唯一包名，并对当前与上一版本执行统一安全契约；缺包、重复包或不安全版本均 fail closed。Host/Web 挂载内置清单时保留原账本。新增的 previousGroupVersion 字段记录上一次变更前六个包各自的活动版本。

六包远端启动流程为：

```text
请求每包最新版本
  → 逐包激活目标 Manifest
  → YooAsset 下载器校验文件
  → 校验活动 CodePackage 的 Player 兼容性及文件摘要
  → 全部成功后一次提交六包稳定指针
  → 任一失败按逆序恢复每包运行中真实基线
```

取消同样恢复已切换清单。单包显式版本下载只有在下载与校验成功后才提交稳定指针。远端候选的代码描述、应用版本、活动清单版本、文件长度或 SHA-256 校验失败时，在装载任何 AOT 元数据和 DLL 前拒绝整组六包，再验证可用的缓存组合。

Offline 与 Host/Web 的账本语义不同。Offline 文件系统只有本 Player 的内置内容：初始化先请求六包内置版本并要求它们与 BuildManifest 的 `resourceVersion` 精确相同，再激活该版本，最后通过 `ReplaceAuthoritative` 把六个 `currentVersion` 全部替换为内置版本并清空六个 `previousStableVersion`。写盘成功后才切换内存记录；写盘失败不会留下半更新内存。Offline 同时通过公开能力门禁拒绝下载、远端更新、回滚与历史 Manifest 激活，因而旧安装遗留账本不能把新 Player 引回旧内容。Host/Web 在代码校验完成后提交，以账本中的当前完整组合、上一次完整快照和内置六包为启动回退候选。

`PackageCacheRetentionPolicy` 是框架唯一允许的版本目录清理入口，当前与上一稳定版本永远不进入可删除集合。框架不调用会绕开保护的 YooAsset 全局缓存清理 API。

## SBP、Builtin 与写入边界

`FrameworkReleaseCompatibilityValidator` 对每包执行完整输出闭包，而不是只检查文件存在：

- 使用 YooAsset `ManifestTools.DeserializeFromJson` 与 `DeserializeFromBinary` 分别恢复 JSON、`.bytes` Manifest，再比较规范化运行时语义；包身份、输出命名样式、资源映射、Bundle 元数据、标签和依赖必须全部一致。
- JSON Manifest 声明的 Bundle 与版本目录实际文件必须一一对应；逐项核对声明大小、实际大小、MD5，并记录 SHA-256。版本目录必须是严格平面文件集，禁止额外 bundle、子目录、符号链接和其他重解析点。
- `BuildinCatalog.json` 与 `BuildinCatalog.bytes` 都是必需文件；二进制 Catalog 使用 YooAsset `CatalogTools.DeserializeFromBinary` 解析。两种格式的文件版本、包名、包版本和按序 wrapper 签名必须一致，GUID 与文件名不得为空或重复。
- Catalog wrapper 必须与内置目录实际 `.bundle` 完全闭合，并与本轮 SBP bundle 的文件名、MD5、SHA-256 和大小一致。Localization 只允许本轮带 `locale.shared` 或 `locale.zh-CN` 标签的闭包，其余包必须复制本轮全部 bundle。
- 每个内置包目录最终只允许两份 Catalog、本轮 Manifest `.bytes/.hash`、精确 `.version`、预期 bundle 及相应 `.meta`；旧版本文件、残留 bundle、空文件或子目录都会失败。

六包构建在 HybridCLR 校验、设置/强类型 ID 生成、CodePackage 重建和任何 YooAsset 清理之前，先对全部 SBP 输出根与 Builtin 包根执行写入边界预检；每个包真正构建前还会再次检查。目标必须是项目可信根的严格子目录，既有路径逐段不得是普通文件、符号链接、目录联接或其他重解析点；缺失目录逐段创建后，再对目标树进行不跟随重解析点的递归检查。读取发布产物时使用相同项目边界与递归检查，防止校验或清理越出工作区。

## HybridCLR 生成与装载顺序

`Stage3HybridClrGate` 验证：

1. 包版本、已安装本地 libil2cpp 版本均为 `8.14.1`。
2. 当前 Unity 与安装器兼容。
3. 固定入口程序集 `TGF.Game.HotUpdate.Entry` 位于热更新清单。
4. 所有 `.AOT` 程序集和 `TGF.Game.Performance.Entities.AOT` 均不在热更新清单。

Windows、Android、iOS、WebGL 包装命令分别调用 HybridCLR 官方 `PrebuildCommand.GenerateAll()`，并验证热更新 DLL 与裁剪后 AOT 程序集目录都真实生成。iOS 在 Windows 构建机上完成 Generate All、六包 SBP 和后续 Xcode 工程前置生成；证书签名、归档与上架仍必须在 macOS/Xcode 环境完成。

`Stage3CodePackageBuilder` 从目标平台产物重建 CodePackage：

- `assemblies/*.dll.bytes`：热更新 DLL；
- `symbols/*.pdb.bytes`：开发构建符号；
- `metadata/*.dll.bytes`：裁剪后 AOT 补充元数据；
- `manifest/code-package.json`：应用版本、代码版本、固定入口、文件长度、SHA-256 和程序集依赖拓扑。

运行时严格按下列顺序：先加载并校验全部文件，再加载全部 AOT 补充元数据，随后按确定性拓扑加载程序集，最后创建固定入口并调用 `InitializeAsync`、`EnterGameAsync`。错误哈希、未知依赖、重复依赖、循环依赖、错误文件类型或版本不一致都在入口执行前失败。

## Launcher 表现层衔接

Launcher 场景加载完成后，AOT `BootstrapSceneRoot` 直接查找场景中的 `PresentationCompositionRoot` 并调用 `Initialize(compositionRoot.Context)`。依赖方向是 `Bootstrap.AOT → Presentation.AOT → Foundation/Contracts`，不存在 Presentation 反向引用 Bootstrap，也没有反射扫描或服务定位器。阶段 3 热更新状态机不阻塞既有 `Bootstrap → Launcher` 切换。

## 自动测试与验收标记

EditMode 覆盖六包路由、强类型资源 ID 生成确定性与过期门禁、标签计划、当前/上一稳定指针、缓存保护、原子更新成功/失败、回滚、坏哈希、坏拓扑、元数据先于程序集、Localization 标签和 HybridCLR 安装门禁。

PlayMode 使用真实 EditorSimulate 六包覆盖资产租约、Additive 场景卸载、待释放句柄归零，以及默认 Bootstrap 启动真实 YooAsset 与固定热更新入口。

阶段 9 发布契约测试还覆盖危险 PackageVersion、`.version/.hash` 精确文本、JSON/二进制 Manifest 语义漂移、SBP/Builtin 残留与缺失文件、Catalog JSON/bytes 漂移、项目外读取、写入边界及跨平台相对路径。Android Release 首轮 Player 构建后保存 `schemaVersion=2` 的准备内容快照，完整包含 Android 六包 SBP 版本目录、六个 Builtin 非 `.meta` 闭包、CodePackage 源、双 BuildManifest 与静态编译日志，并以逐文件大小/SHA-256 绑定 buildNumber、HEAD 和 PackageVersion。设备门禁后的最终归档只从该快照读取上述资源，禁止从已恢复的工作区补取。

Stage7 快照诊断会先写入一份故意陈旧的六包账本，再要求 Offline Player 把它权威替换为当前内置版本且清空上一稳定指针。每次运行分别记录进程结果与 `evidenceValid/ledgerCanonical`；任何账本不规范的尝试使对应模式为 `invalid`、整个矩阵为 `inconclusive`，报告写出后立即失败且不输出成功标记。只有资源启动证据有效的完成或超时，才参与快照挂起分类。

关键标记：

- `[STAGE3_YOOASSET_SETTINGS_OK]`
- `[STAGE3_RESOURCE_IDS_OK]`
- `[STAGE3_YOOASSET_EDITOR_SIMULATE_OK]`
- `[STAGE3_YOOASSET_SBP_OK]`
- `[STAGE3_HYBRIDCLR_INSTALL_OK]`
- `[STAGE3_HYBRIDCLR_GENERATE_ALL_OK]`
- `[STAGE3_HYBRIDCLR_LOAD_OK]`
- `[STAGE3_REMOTE_ATOMIC_UPDATE_OK]`
- `[STAGE3_MANIFEST_FALLBACK]`
- `[STAGE3_CODE_HASH_ROLLBACK]`
- `[STAGE3_SAME_PLAYER_CODE_SWAP_OK]`
- `[FRAMEWORK_SMOKE_FULL_READY]`
- `[FRAMEWORK_SMOKE_SHUTDOWN_READY]`

Launcher 的 `FrameworkSmokeProbe` 只记录 `[FRAMEWORK_SMOKE_READY]`，不再负责退出。仅当 Bootstrap Composition Root 初始化成功、状态为 `Running`、热更新运行时与固定入口均就绪且代码版本非空时，Bootstrap 才在检测到 `-framework-smoke` 后记录 `[FRAMEWORK_SMOKE_FULL_READY]`。退出请求由统一生命周期边界接管：热更新先关闭并释放 UI/动画绑定，Presentation 随后释放，基础服务最后逆序关闭；全部成功才记录 `[FRAMEWORK_SMOKE_SHUTDOWN_READY]` 并以退出码 0 结束 Player。任一关闭失败都会记录 `[FRAMEWORK_SMOKE_FAILED] component=Shutdown`、保留结构化错误并改为非零退出。

## 本机验证状态

历史核验日期：2026-08-27，Unity `6000.5.10f1`，Unity CLI `1.0.0-beta.5`。

- 六包设置和强类型资源 ID 重新生成成功，分别记录 `[STAGE3_YOOASSET_SETTINGS_OK]` 与 `[STAGE3_RESOURCE_IDS_OK]`。
- Windows EditorSimulate 六包构建通过，记录 `[STAGE3_YOOASSET_EDITOR_SIMULATE_OK]`。
- 当时 Stage3 EditMode `49/49`、PlayMode `2/2` 通过，结果文件由严格 NUnit 报告门禁复核。
- Windows IL2CPP 同一 Player 换码演示通过：Player 只构建一次，随后仅把远端 `CodePackage` 从 `stage3-demo-v1` 切换到 `stage3-demo-v2`；行为从 `hotupdate-code-v1` 变为 `hotupdate-code-v2`，`rebuildBetweenRuns=false`、`playerBuildCount=1`。
- 该历史 Player SHA-256 为 `6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492`，脚本记录 `[STAGE3_SAME_PLAYER_CODE_SWAP_OK]`；不得把它作为当前源码证据。

当前 2026-08-28 关闭链源码冻结前的复验为 Stage3 EditMode `75/75`、Stage3 PlayMode `6/6`。新增用例覆盖入口初始化与回滚同时失败、取消后的无取消清理、平台退出失败、同步退出回调重入、退出码冻结、Launcher 完成回调被确定性延迟时的启动/关闭串行化，以及真实 `LoadSceneAsync` 被 `allowSceneActivation=false` 挂起后由关闭链恢复激活并等待终止。EditMode 证据位于 `Logs/Tests/ordered-shutdown-full-edit-current.xml`，PlayMode 证据位于 `Logs/Tests/ordered-shutdown-stage3-play.xml`，并各有同名日志；当前 Windows IL2CPP Player SHA 与完整冒烟必须由随后本轮 CI 重新生成，不能沿用上面的历史值。

正式日志位于 `Logs/Stage3Validation/`，测试结果位于 `TestResults/`；两者是本机可再生证据，不进入 Git。Android、WebGL 与 iOS 的 Generate All、六包 SBP、IL2CPP 和平台冒烟仍由阶段 9 逐目标执行；在对应日志与设备证据产生前不得写成通过。
