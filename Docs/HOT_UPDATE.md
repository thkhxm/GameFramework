# 热更新构建、发布与回滚

## 1. 固定边界

工具链固定为 Unity `6000.5.10f1`、HybridCLR `8.14.1`、YooAsset `2.3.19`。一次发布必须使用唯一 `PackageVersion`，且 `TGF_RESOURCE_VERSION`、`TGF_CODE_VERSION` 与该值完全一致。禁止把其他版本、其他平台或旧目录生成物混入同一次发布。

六个 HotUpdate 程序集为：

1. `TGF.Game.HotUpdate.Entry`
2. `TGF.Game.HotUpdate.Gameplay`
3. `TGF.Game.HotUpdate.Activities`
4. `TGF.Game.HotUpdate.UI`
5. `TGF.Game.HotUpdate.NetworkHandlers`
6. `TGF.Game.HotUpdate.ConfigGenerated`

Gameplay 与 Activities 均包含真实业务生命周期；Entry 是唯一反射创建入口。AOT 只依赖稳定接口，不引用上述具体程序集。CodePackage 由目标平台真实 HybridCLR DLL、PDB 与 AOT 补充元数据生成，不允许手改描述、文件顺序、依赖拓扑、长度或 SHA-256。

## 2. 首选完整入口

普通 Player 构建使用：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-FrameworkBuild.ps1 `
  -ProfileId development-windows `
  -PackageVersion local-validation
```

该入口按精确顺序执行：

```text
目标 HybridCLR Generate All
→ 生成 BuildManifest 双副本
→ 生成目标 CodePackage 并构建六个 YooAsset SBP 包
→ 校验 Profile、BuildManifest、CodePackage 与六包版本/摘要
→ 使用已准备内容构建 IL2CPP Player
```

清单必须在 SBP 之前生成，因为 BootstrapPackage 要把本次清单收进包；Player 构建只读取已经通过交叉校验的清单，不能在 SBP 后静默重写它。`-UsePreparedContent` 只供已完成相同步骤的 CI 使用，且仍执行发布相容校验。

Profile 与目标映射：

| Profile | HybridCLR/YooAsset 目标 | 资源模式 |
| --- | --- | --- |
| `development-windows`、`release-windows` | Windows | Offline / Host |
| `development-android`、`release-android` | Android | Offline / Host |
| `release-ios` | iOS | Host |
| `webgl-minigame` | WebGL | Web |

## 3. 分步生成与诊断

需要定位阶段三问题时，可从项目根目录分步执行。先构建供 Editor 测试使用的六包：

```powershell
pwsh -NoProfile -File Tools/YooAsset/Invoke-BuildPackages.ps1 `
  -Pipeline EditorSimulate `
  -Target Windows `
  -PackageVersion stage3-editor
```

目标 SBP 必须在同目标 Generate All 之后执行。例如 Windows：

```powershell
$env:TGF_RESOURCE_VERSION = 'stage3-windows'
$env:TGF_CODE_VERSION = 'stage3-windows'
$env:TGF_BUILD_NUMBER = 'local-stage3-windows'
$env:TGF_SOURCE_REVISION = (git rev-parse HEAD).Trim()

pwsh -NoProfile -File Tools/HybridCLR/Invoke-GenerateAll.ps1 -Target Windows

unity run . --timeout 900 --non-interactive --format json -- `
  -executeMethod TGF.Game.Editor.Build.FrameworkBuildManifestGenerator.GenerateForCli `
  -tgfBuildProfile development-windows `
  -logFile Logs/Stage3Validation/manifest-windows.log

pwsh -NoProfile -File Tools/YooAsset/Invoke-BuildPackages.ps1 `
  -Pipeline SBP `
  -Target Windows `
  -PackageVersion stage3-windows

unity run . --timeout 900 --non-interactive --format json -- `
  -executeMethod TGF.Game.Editor.Build.FrameworkReleaseCompatibilityValidator.ValidateForCli `
  -tgfBuildProfile development-windows `
  -stage3PackageVersion stage3-windows `
  -logFile Logs/Stage3Validation/compatibility-windows.log
```

Android、iOS 与 WebGL 分别替换 `Target` 和 Profile。每个包装器会显式切换活动构建目标；不得复用另一目标的 HybridCLR、CodePackage、SBP 或 Builtin 目录。发布 Profile 还必须按 [构建文档](../BUILD.md) 注入资源和 TGF 端点。

iOS Build Support 已纳入目标映射。Windows 可生成 HybridCLR 产物、六包 SBP 与 Xcode 工程；最终证书签名、Archive、设备冒烟和性能采样只能在 macOS/Xcode 完成。

## 4. BuildManifest 与运行时模式

同一内容的清单位于：

- `Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json`
- `Assets/StreamingAssets/tgf/BuildManifest.json`

Player 启动时先读取 StreamingAssets 副本，校验 schema、摘要、Unity/应用版本、目标平台、资源/服务器/日志语义，再创建 Composition Root。三种资源模式为：

- `OfflinePlayMode`：Development Windows/Android，从 Builtin 内容离线启动。
- `HostPlayMode`：Release Windows/Android/iOS，必须提供 HTTP(S) 主资源根。
- `WebPlayMode`：WebGL，使用清单主资源根；未配置时从页面 URL 根解析。

Production Profile 必须在清单中携带合法 `ws://` 或 `wss://` TGF 端点。编译符号与清单值不一致、Host 缺地址、Production 缺端点、摘要损坏或目标错误都会在执行 HotUpdate 之前失败。

结构化日志和崩溃元数据携带 app/build/profile/target/resource/code/config/protocol/source/manifest/channel 组合。六包和 CodePackage 成功切换后，`AtomicBuildIdentityProvider` 原子更新资源与代码版本；配置版本沿用本次受校验 BuildManifest 值，日志读取者不会观察到半更新身份。

## 5. 六包发布目录

将 YooAsset 每包输出目录原样发布到：

```text
<CDN 根>/BootstrapPackage/
<CDN 根>/CodePackage/
<CDN 根>/ConfigPackage/
<CDN 根>/LocalizationPackage/
<CDN 根>/ContentPackage/
<CDN 根>/PlatformPackage/
```

不能只上传 Bundle 而遗漏 `.version`、Manifest、hash 或 JSON。上传先进入不可公开的候选根，在 Host 模式完成下载和校验后再原子切换 CDN 指针。当前稳定版与上一稳定版的完整远端目录和本地缓存必须保留。

`Bundles/Stage3/SBP` 保存远端包输出，`Assets/StreamingAssets/yoo` 保存 Builtin 内容；两者都是可重现产物，不提交 Git，但必须和 Player、双份 BuildManifest、CodePackage 源、相容报告和日志一起归档。

## 6. 同一 Player 代码替换验收

执行：

```powershell
pwsh -NoProfile -File Tools/HybridCLR/Invoke-HotUpdateDemo.ps1
```

该入口固定使用 Unity CLI `1.0.0-beta.5`，不接受硬编码的 `Unity.exe`。可用 `-UnityCommand` 指向已安装的 CLI 命令，`-Port` 必须与本轮嵌入 Player 的本地 HTTP 根一致；`-SkipBuild` 只允许复跑同一端口、同一 Git HEAD 生成的完整产物。

演示不新建第七个全局 Build Profile。构建器先生成并静态校验六个正式 Profile，再在 `development-windows` 的 `BuildPlayerWithProfileOptions` 调用范围内，临时应用以下 Host 开发语义，且无论构建成功或失败都会恢复原 Profile、IL2CPP、裁剪和编译器设置：

| 字段 | 演示固定值 |
| --- | --- |
| `profileId` | `stage3-hotupdate-demo` |
| 目标 | `Windows64` / IL2CPP / Medium stripping |
| 资源模式 | `HostPlayMode` |
| 服务环境与日志 | `Development` / `Trace` |
| 编译符号 | `TGF_BUILD_DEVELOPMENT`、`TGF_RESOURCE_HOST`、`TGF_LOG_TRACE`、`TGF_SERVER_DEVELOPMENT` |

脚本在调用 Unity CLI 前，以进程环境显式注入以下 v1 身份，并在退出时恢复原环境变量：

```text
TGF_RESOURCE_PRIMARY_URL=http://127.0.0.1:<Port>
TGF_RESOURCE_VERSION=stage3-demo-v1
TGF_CODE_VERSION=stage3-demo-v1
TGF_SOURCE_REVISION=<当前 git HEAD>
TGF_BUILD_NUMBER=stage3-demo-<UTC 时间戳>
```

本地 HTTP 地址只用于 Development 演示；构建器拒绝非 loopback 地址、备用资源根、TGF 服务器端点、缺少版本或 sourceRevision 与 HEAD 不一致的输入。

完整闭环要求：

1. Windows Generate All 后编译两个真实 Entry DLL，行为分别为 `hotupdate-code-v1` 与 `hotupdate-code-v2`。
2. 在构建 v1 的 BootstrapPackage 前生成双份 BuildManifest；其 `resourceVersion` 与 `codeVersion` 都是 `stage3-demo-v1`，并且 BootstrapPackage 构建索引必须引用该清单。
3. 构建 v1 六包、执行 `FrameworkReleaseCompatibilityValidator`，确认六包、CodePackage、清单与摘要一致后，只构建一次 `Builds/Stage3HotUpdateDemo/Player/Framework.exe`。
4. 校验 Player 内嵌 StreamingAssets 清单与构建前副本逐字节相同，记录 Player SHA-256、清单摘要和 sourceRevision。
5. 远端 `v1` 含六包；复制为远端 `v2` 后只替换 `CodePackage`，并逐包指纹验证其余五包完全不变。
6. 第一次运行同一 Player 从本轮本地 HTTP 根加载 v1；第二次不重建 Player，仅替换 live 根的 CodePackage 后加载 v2。两次日志都必须绑定同一内嵌 BuildManifest，且本地服务器日志必须实际记录 `CodePackage` 请求。
7. 替换前后 Player SHA-256 完全一致。

只有 `Logs/Stage3Validation/HotUpdateDemo/summary.txt` 同时出现以下内容，并且 `v1-binding.txt`、`v2-binding.txt` 均存在，才能宣称通过：

```text
[STAGE3_SAME_PLAYER_CODE_SWAP_OK]
profile=stage3-hotupdate-demo
manifestSha256=<64 位摘要>
behaviorBefore=hotupdate-code-v1
behaviorAfter=hotupdate-code-v2
codeVersionBefore=stage3-demo-v1
codeVersionAfter=stage3-demo-v2
rebuildBetweenRuns=false
playerBuildCount=1
```

本文件不预填本轮运行结果；缺少该文件、退出码、内嵌清单绑定、远端请求或任一行为标记时，验收保持未完成。

## 7. 运行时版本与回滚

每包账本保存当前和上一稳定版本。六个远端 Manifest、所需文件下载与 YooAsset 校验全部成功后才整体提交；失败或取消会按逆序恢复切换前的真实活动 Manifest。

CodePackage 额外校验：

- `descriptor.appVersion == Application.version`；
- `descriptor.codeVersion == CodePackage 当前稳定清单版本`；
- 固定程序集、入口类型和依赖拓扑一致；
- DLL、PDB、AOT Metadata 的类型、长度与 SHA-256 一致；
- 依赖只指向本代码包，无重复、无缺失、无循环。

任何一项失败都不会执行 Entry。存在上一稳定 CodePackage 时会激活、下载、验证并交换稳定指针；不存在可回滚版本时启动明确失败，坏包不会被标记为稳定。

回滚单位是 Player + 六包 + BuildManifest + config/protocol 组合，不允许只替换一个版本后绕过 `FrameworkReleaseCompatibilityValidator`。

## 8. 语言包按标签下载

默认 Player 内置共享表与 `zh-CN`。切换其他语言前：

```csharp
var plan = ResourceDownloadPlan.ForTags(
    "LocalizationPackage",
    new[] { "locale.shared", $"locale.{localeCode}" });
await gameContext.Resources.DownloadAsync(plan, progress, token);
await gameContext.Localization.SetLocaleAsync(localeCode, token);
```

`locale.shared` 必须与目标语言标签同时请求。该计划只补齐匹配标签的缺失 Bundle，不连带下载其他语言。

## 9. 故障排查与红线

| 现象 | 检查项 | 处置 |
| --- | --- | --- |
| HybridCLR 安装门禁失败 | 包版本、Installer、本地 libil2cpp | 恢复锁定版本并重新安装，禁止绕过 |
| EditorSimulate 目录不存在 | 是否先生成六包 EditorSimulate | 运行对应包装器 |
| 清单与包版本不一致 | 生成顺序与三处版本值 | 删除本次候选产物，按完整顺序重建 |
| Host 版本请求失败 | CDN 是否包含包名子目录及全部版本文件 | 修正候选根，保留备用根 |
| DLL 长度/SHA 不一致 | 是否部分上传或缓存混版 | 撤下候选版本，恢复上一完整目录后重传 |
| 拓扑失败 | 新 asmdef 依赖是否进入 HybridCLR 清单 | 修正清单并重新 Generate All |
| 场景关闭后仍有句柄 | 活动 Lease 与场景释放链 | 修正所有权，禁止直接持有裸 YooAsset Handle |
| v2 仍执行 v1 | live CodePackage、版本缓存、Player SHA | 确认只替换 CodePackage 且远端返回 v2 |

禁止业务直接使用 Addressables、`Resources.Load` 或裸 YooAsset Handle；禁止只更新 DLL 而遗漏 PDB、AOT Metadata、Manifest 和摘要；禁止清理当前与上一稳定缓存；禁止在同一 Player 代码替换证据缺失时宣称热更新完成。
