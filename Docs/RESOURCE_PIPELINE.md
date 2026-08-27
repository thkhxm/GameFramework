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

包目录固定为 `Assets/Game/Content/<PackageName>`。Collector、地址、标签和目录均由 `Stage3YooAssetProjectGenerator` 生成并校验，不能在发布前临时改名。

业务地址的源码事实源为 `Assets/Game/Generated/Resources/GameResourceIds.Generated.cs`。`Stage3ResourceIdGenerator` 按六包顺序和包内地址序生成 `GameAssetIds`、`GameSceneIds`，业务程序集只能引用其中的 `AssetId`/`SceneId` 字段，禁止复制字段值形成裸字符串。生成器执行以下门禁：

- 地址移除最后一个扩展名，与 `Stage3RelativeAddressRule` 完全一致；同包同类字段名冲突直接失败，不追加不透明序号。
- `PackageMarker.txt` 仅用于保证空包可构建，不生成业务 ID。
- CodePackage 的程序集、符号和 AOT 元数据由代码描述清单动态寻址，不生成随平台变化的业务 ID；只保留稳定的 `code:manifest/code-package`。
- `bootstrap:Build/BuildManifest` 即使在发布准备前尚未重建，也始终保留稳定字段。
- 生成源码采用固定 UTF-8 无 BOM、LF 换行和序号排序；构建门禁会逐字节语义校验，过期或手改都拒绝构建。

修改六包内容后先运行 Unity 菜单 `TGF/阶段三/生成强类型资源 ID`，或运行会调用同一生成器的六包设置生成入口。生成物进入 Git；它不是运行时下载产物，也不得加入忽略清单。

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
- `OfflinePlayMode`：Development Windows/Android 的默认模式，只读取随包内容和已验证缓存。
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

远端更新先请求六包版本，再按包激活候选 Manifest、下载并由 YooAsset 校验。只有整组全部成功后，`PackageVersionLedger` 才一次性提交当前版本；失败或取消按逆序恢复切换前 Manifest。

账本始终保留当前与上一稳定版本：

- 当前候选损坏时，优先恢复上一稳定版本。
- CodePackage 的 DLL、PDB、AOT Metadata 和描述文件必须整体回滚。
- 当前或上一稳定缓存受保留策略保护，清理任务不得删除。
- 版本身份提供器在完整提交后原子更新，后续结构化日志和崩溃元数据不会观察到半更新组合。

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

发布校验报告位于 `Artifacts/BuildReports/release-compatibility-<profile>.json`，记录六个包清单的 SHA-256、构建清单摘要和版本组合。CI 归档 Player、`Bundles/Stage3/SBP`、Builtin 内容、CodePackage 源、两份 BuildManifest、测试报告、构建报告和日志，并额外生成逐文件 SHA-256 的 `archive-manifest.json`。

## 故障排查

| 现象 | 原因与处理 |
| --- | --- |
| Editor 提示模拟目录缺失 | 先构建当前目标的六个 EditorSimulate 包，禁止临时回退到 Resources |
| 远端版本请求失败 | 检查公开 CDN 根、包名子目录和版本文件；随后验证备用 CDN 或稳定缓存 |
| 发布相容校验失败 | 重新使用同一 PackageVersion 完成 Generate All、清单和六包构建，不手改 JSON |
| CodePackage 哈希失败 | 撤下候选版本并整体回滚，检查是否漏传 DLL、PDB、Metadata 或描述文件 |
| 语言表缺失 | 确认目标语言与 `locale.shared` 标签同时发布和下载 |
| 关闭后租约未归零 | 定位创建租约的调用方，补齐关闭/池化释放；禁止强制清空计数掩盖泄漏 |
| Host Player 启动失败 | 确认构建时提供公开 `TGF_RESOURCE_PRIMARY_URL`，且清单、BootstrapPackage 与 StreamingAssets 摘要一致 |
