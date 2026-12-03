# YooAsset 资源管线

## 事实源与固定版本

本项目固定使用 YooAsset `2.3.19`，资源主线只有 YooAsset；Localization 间接解析出的 Addressables 不得被业务代码、热更新内容或发布脚本直接使用。六个包名、顺序和内容目录由 `ResourcePackageCatalog` 与阶段三生成器共同维护：

| 包 | 内容 | 默认内置策略 |
| --- | --- | --- |
| `BootstrapPackage` | 启动必需资产与 `BuildManifest.json` | 全量内置 |
| `CodePackage` | 热更新 DLL、符号、AOT 补充元数据和描述 | 全量内置 |
| `ConfigPackage` | Luban 二进制配置与清单 | 全量内置 |
| `LocalizationPackage` | StringTable、目录和语言资源 | `locale.shared` 与 `locale.zh-CN` |
| `ContentPackage` | 普通玩法、美术、音频和场景内容 | 全量内置基线 |
| `PlatformPackage` | 平台差异资产 | 全量内置基线 |

SBP 内置复制采用替换语义：LocalizationPackage 使用 `ClearAndCopyByTags`，其余五包使用 `ClearAndCopyAll`。清理边界是各自的内置包目录；每包构建都先清除上一轮文件，避免旧 Manifest 或 bundle 留在物理目录中，而本轮 `BuildinCatalog` 已不再登记它们。

包目录固定为 `Assets/Game/Content/<PackageName>`。Collector、地址、标签和目录均由 `Stage3YooAssetProjectGenerator` 生成并校验，不能在发布前临时改名。

业务地址的源码事实源为 `Assets/Game/HotUpdate/ConfigGenerated/Generated/Resources/GameResourceIds.Generated.cs`。`Stage3ResourceIdGenerator` 按六包顺序和包内地址序生成 `GameAssetIds`、`GameSceneIds`，使新增业务资源标识随 HotUpdate DLL 一起发布；业务程序集只能引用其中的 `AssetId`/`SceneId` 字段，禁止复制字段值形成裸字符串。生成器执行以下门禁：

- 地址移除最后一个扩展名，与 `Stage3RelativeAddressRule` 完全一致；同包同类字段名冲突直接失败，不追加不透明序号。
- `PackageMarker.txt` 仅用于保证空包可构建，不生成业务 ID。
- CodePackage 的程序集、符号和 AOT 元数据由代码描述清单动态寻址，不生成随平台变化的业务 ID；只保留稳定的 `code:manifest/code-package`。
- `bootstrap:Build/BuildManifest` 即使在发布准备前尚未重建，也始终保留稳定字段。
- 生成源码采用固定 UTF-8 无 BOM、LF 换行和序号排序；构建门禁会逐字节语义校验，过期或手改都拒绝构建。

修改六包内容后先运行 Unity 菜单 `TGF Framework/代码与数据生成/生成强类型资源 ID`，或运行会调用同一生成器的六包设置生成入口。生成物进入 Git；它不是运行时下载产物，也不得加入忽略清单。

## 包版本与路径契约

`ResourcePackageVersionContract` 是运行时、Editor 构建门禁和 PowerShell 入口共用的版本语义。`PackageVersion` 必须满足：

- 长度为 1 至 128，首尾只能是 ASCII 字母或数字；
- 中间只能包含 ASCII 字母、数字、点、下划线和连字符；
- 禁止空白、换行、Unicode、路径分隔符、`.`、`..`，以及 `CON`、`PRN`、`AUX`、`NUL`、`COM1` 至 `COM9`、`LPT1` 至 `LPT9` 等 Windows 设备保留名；带扩展形式仍按点号前的名称判断；
- 值按原文使用，不执行 `Trim` 或大小写归一化。

该契约在生成路径、读取 BuildManifest、远端版本响应、下载计划、Manifest 激活、账本加载与提交之前执行。YooAsset 的 `<PackageName>.version` 和 `<PackageName>_<version>.hash` 必须是非空、无 BOM 的 ASCII 原文；版本文本与期望值逐字符一致，CRC32 文本与二进制 Manifest 的实际 CRC32 逐字符一致。末尾换行、前导空白或大小写漂移都会拒绝构建或激活，不能依赖读取端容错。

## 发布准备顺序

同一次发布必须使用一个 `PackageVersion`，并严格按以下顺序执行：

```text
HybridCLR Generate All
→ 生成 BuildManifest（resourceVersion/codeVersion 已确定）
→ 生成目标平台 CodePackage
→ 构建六个 YooAsset SBP 包
→ 交叉校验六包版本、CodePackage 与 BuildManifest
→ 构建 IL2CPP Player（只读已准备清单）
```

统一入口会完成整个流程：

```powershell
pwsh -File Tools/Build/Invoke-FrameworkBuild.ps1 `
  -ProfileId development-windows `
  -PackageVersion local-validation
```

CI 已经准备内容时才允许使用 `-UsePreparedContent`；该模式仍会执行 `FrameworkReleaseCompatibilityValidator`，不会跳过交叉校验。Player 构建阶段禁止重写 `BuildManifest.json`，否则 BootstrapPackage、StreamingAssets 与 Player 身份会失去原子性。

## 运行模式

- `EditorSimulate`：只在 Editor 使用，由固定桥接器解析本次构建目录；进入 PlayMode 前必须先生成六包。
- `OfflinePlayMode`：Development Windows/Android 的默认模式，只激活当前 Player 的内置六包基线；禁止下载、更新、回滚或激活持久化账本中的历史 Manifest。
- `HostPlayMode`：Release Windows/Android/iOS；`TGF_RESOURCE_PRIMARY_URL` 必填，可选 `TGF_RESOURCE_FALLBACK_URL`。地址只允许无用户信息、查询和片段的 HTTP/HTTPS 绝对 URI。
- `WebPlayMode`：WebGL/MiniGame 使用浏览器文件系统；未显式配置远端根时，从当前页面目录推导公开资源根。

远端目录必须以包名分层：

```text
<公开 CDN 根>/BootstrapPackage/
<公开 CDN 根>/CodePackage/
<公开 CDN 根>/ConfigPackage/
<公开 CDN 根>/LocalizationPackage/
<公开 CDN 根>/ContentPackage/
<公开 CDN 根>/PlatformPackage/
```

CDN URL 不得包含令牌、签名查询、用户信息或其他秘密。认证下载必须由平台安全适配器另行设计，不能把秘密写入 Build Profile、Git、构建清单或日志。

## 加载、所有权与释放

业务层只使用生成的 `GameAssetIds`、`GameSceneIds` 和 `IResourceService`。每次加载返回 `AssetLease<T>` 或 `SceneLease`；创建者必须在关闭、池化或场景退出时释放租约。业务不得持有 YooAsset Handle，也不得调用 Addressables、`Resources.Load` 或手写地址绕过包版本和引用计数。

资源服务关闭时会拒绝新工作，逆序释放在途租约、等待异步场景卸载，再销毁由本服务创建的包。EditMode 与 PlayMode 门禁会检查重复释放、关闭期间释放和未释放计数。

## 更新与回滚

远端更新先请求六包版本，再按包激活候选 Manifest、下载并由 YooAsset 校验。Host/Web 启动还要校验候选 CodePackage 的 Player 兼容性与所有文件摘要。只有整组全部成功后，`PackageVersionLedger` 才一次性提交当前版本；失败或取消按逆序恢复切换前 Manifest。

Host/Web 账本始终保留当前与上一稳定版本：

- 启动候选损坏或不兼容时，优先恢复账本中的当前六包，再尝试上一完整组合及内置六包。
- 启动回退同时切换代码和其余五包，HybridCLR 从本次校验的字节装载。
- 当前或上一稳定缓存受保留策略保护，清理任务不得删除。
- 版本身份提供器在完整提交后原子更新，后续结构化日志和崩溃元数据不会观察到半更新组合。

账本读取要求 schema 正确、恰好包含六个唯一包记录，且每个当前/上一版本都满足统一安全契约。Offline 初始化会先确认六包内置文件系统返回的版本与本轮 BuildManifest 完全一致，再使用 `ReplaceAuthoritative` 一次写入当前内置组合并清空全部 `previousStableVersion`。写盘成功后才替换内存快照，写盘失败时内存状态保持不变；因此旧 Player 遗留的远端或混合版本指针不能参与本轮离线启动或回滚。

语言切换只下载 `locale.shared` 与目标 `locale.<code>` 标签；共享表不得省略。普通资源和配置可以在不重建 Player 的情况下更新，但必须保持应用版本、资源版本、代码版本、配置版本和协议版本相容。

## 验证与产物

```powershell
# Editor/PlayMode 前的六包
pwsh -File Tools/YooAsset/Invoke-BuildPackages.ps1 `
  -Pipeline EditorSimulate -Target Windows -PackageVersion local-validation

# 目标平台发布六包
pwsh -File Tools/HybridCLR/Invoke-GenerateAll.ps1 -Target Windows
pwsh -File Tools/YooAsset/Invoke-BuildPackages.ps1 `
  -Pipeline SBP -Target Windows -PackageVersion local-validation
```

发布校验报告位于 `Artifacts/BuildReports/release-compatibility-<profile>.json`，记录六个包清单的 SHA-256、构建清单摘要和版本组合。相容校验通过 YooAsset 官方运行时反序列化入口分别读取 JSON 与 `.bytes` Manifest，并比较其规范化语义；包身份、输出样式、资源映射、Bundle 元数据、标签或依赖任一漂移都会失败。随后逐 Bundle 核对清单声明、文件集合、大小、MD5 与 SHA-256；版本目录必须是无子目录、无重解析点且没有额外 bundle 的严格平面闭包。

每个 Builtin 包还必须形成独立闭包：`BuildinCatalog.json` 与 `BuildinCatalog.bytes` 的文件版本、包身份和 wrapper 集合相同，wrapper 与目录中的 `.bundle` 一一对应，并与本轮 SBP 输出及内置复制规则一致。目录只允许两份 Catalog、本轮 `.version`、`.bytes`、`.hash`、预期 bundle 及相应 `.meta`，任何旧版本文件、残留 bundle、子目录或重解析点都会阻断 Player 构建。

CI 归档 Player、`Bundles/Stage3/SBP`、Builtin 内容、CodePackage 源、两份 BuildManifest、测试报告、构建报告和日志，并生成 `schemaVersion=2` 的 `archive-manifest.json`。清单使用统一的跨平台相对路径函数：先以 `Path.GetRelativePath` 计算，再规范成 `/`，拒绝绝对路径、根目录本身以及 `..` 越界；文件清单按区分大小写的路径比较，避免在 Windows 上生成会在 Linux/macOS 上碰撞的归档。归档必须显式包含六包共 12 份 `BuildinCatalog.json/.bytes`，并记录逐文件大小与 SHA-256。

Android Release 采用两段式证据绑定。首轮 AAB 构建完成后，把两份 BuildManifest、CodePackage 源、本轮 TGF 静态编译日志、Android 目标六包完整 SBP 版本目录及六个 Builtin 非 `.meta` 闭包保存为 `Artifacts/PreparedContent/<buildNumber>/release-android/prepared-content.json` 描述的 `schemaVersion=2` 快照。描述同时绑定 `release-android`、PackageVersion、`sbpTarget=Android`、六包数量、buildNumber、HEAD，并为每个文件记录跨平台相对路径、大小和 SHA-256。

外部 APKS/物理设备门禁完成后的 `-ArchiveExistingBuild` 会重新验证准备快照身份、完整文件清单、逐文件摘要、每包必需的 SBP/Builtin 文件及不存在未登记文件；最终归档的 SBP、Builtin、CodePackage 和两份 BuildManifest 只从该快照读取，不从已经恢复的工作区重新取样。当前 AAB、签名报告和设备证据仍单独复核并绑定同一构建身份。

Stage7 Windows 快照诊断的每次尝试都会在隔离状态根写入一份历史六包账本夹具，再要求 Offline Player 将其规范化为当前内置版本且清空所有上一稳定指针。进程是否完成或超时与 `evidenceValid/ledgerCanonical` 分开记录；账本未规范化的尝试不计入完成/超时归因，模式标记为 `invalid`，矩阵报告标记为 `inconclusive` 并在输出成功标记前失败。这样可以区分快照挂起与资源启动状态污染，避免用无效启动证据归因性能问题。

## 故障排查

| 现象 | 原因与处理 |
| --- | --- |
| Editor 提示模拟目录缺失 | 先构建当前目标的六个 EditorSimulate 包，禁止临时回退到 Resources |
| 远端版本请求失败 | 检查公开 CDN 根、包名子目录和版本文件；随后验证备用 CDN 或稳定缓存 |
| 包版本或 `.version/.hash` 被拒绝 | 使用满足安全段契约的原文版本；去除 BOM、换行、空白、路径字符和设备保留名，不要在读取端调用 `Trim` 掩盖生成错误 |
| 发布相容校验失败 | 重新使用同一 PackageVersion 完成 Generate All、清单和六包构建，不手改 JSON |
| Builtin 闭包失败 | 重新构建全部六包；确认每包使用清空复制策略，Catalog JSON/bytes、Manifest 与 bundle 都来自同一轮 SBP 输出 |
| Android 最终归档拒绝准备内容 | 使用首轮 AAB 的同一 buildNumber、HEAD 与 PackageVersion 完成设备门禁；不得从恢复后的工作区补文件或修改快照 |
| CodePackage 哈希失败 | 撤下候选版本并整体回滚，检查是否漏传 DLL、PDB、Metadata 或描述文件 |
| 语言表缺失 | 确认目标语言与 `locale.shared` 标签同时发布和下载 |
| 关闭后租约未归零 | 定位创建租约的调用方，补齐关闭/池化释放；禁止强制清空计数掩盖泄漏 |
| Host Player 启动失败 | 确认构建时提供公开 `TGF_RESOURCE_PRIMARY_URL`，且清单、BootstrapPackage 与 StreamingAssets 摘要一致 |
