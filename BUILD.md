# 构建、签名与平台冒烟

本项目固定使用 Unity `6000.5.10f1`。正式 Player 构建与热更新演示支持 Unity CLI `1.0.0-beta.6` 和 `1.2.0` 两个精确版本。CI Runner 继续使用 `1.0.0-beta.6`。

Windows Runner 使用与 `beta.6` 对应的 MSIX 四段版本安装，并在执行任何项目脚本前核对 CLI 自报版本：

```powershell
winget install --id Unity.CLI --exact --version 1.0.0.20006 `
  --accept-package-agreements --accept-source-agreements
unity --version
```

第二条命令必须精确输出 `1.0.0-beta.6`。

## 1. 平台模块

当前 Windows 构建机已安装 Windows IL2CPP、Android、Android SDK/NDK、OpenJDK、WebGL 与 iOS Build Support。使用官方 CLI 核对：

```powershell
unity editors -i --non-interactive --format json
unity modules list 6000.5.10f1 --non-interactive --format json
```

iOS Build Support 允许在 Windows 生成 Xcode 工程，但最终签名、Xcode 编译和设备冒烟必须在 macOS 执行，不能以 Windows 导出结果替代。

## 2. 构建 Profile

`FrameworkBuildProfileCatalog` 是 Profile 的唯一事实源：

| 标识 | Unity 名称 | 目标与输出 | 资源模式 | 服务器/日志 | 签名入口 |
| --- | --- | --- | --- | --- | --- |
| `development-windows` | `Development-Windows` | Windows64；`Builds/Development/Windows/TGFFramework.exe` | `OfflinePlayMode` | Development / Trace | 无 |
| `development-windows-host` | `Development-Windows-Host` | Windows64，`Builds/Development/WindowsHost/TGFFramework.exe` | `HostPlayMode` | Development / Trace，本机回环 | 无 |
| `release-windows` | `Release-Windows` | Windows64；`Builds/Release/Windows/TGFFramework.exe` | `HostPlayMode` | Production / Information | 外部产物签名 |
| `development-android` | `Development-Android` | Android APK；`Builds/Development/Android/TGFFramework.apk` | `OfflinePlayMode` | Development / Trace | Unity 调试签名 |
| `release-android` | `Release-Android` | Android AAB；`Builds/Release/Android/TGFFramework.aab` | `HostPlayMode` | Production / Information | 环境变量 keystore |
| `release-ios` | `Release-iOS` | iOS Xcode 工程；`Builds/Release/iOS` | `HostPlayMode` | Production / Information | Team ID + Xcode |
| `webgl-minigame` | `WebGL/MiniGame` | WebGL；`Builds/Release/WebGL` | `WebPlayMode` | Production / Information | 无 |

所有 Profile 固定 Bootstrap、Launcher 两个场景，使用 IL2CPP、Medium Managed Stripping，并显式排除 `TGF_ENABLE_ENTITIES`。默认开发 Windows/Android 内置六包并离线启动；桌面/移动发布 Profile 从配置的 HTTP(S) 根使用 Host 模式；WebGL 使用 Web 模式，可使用清单地址或从页面根解析资源地址。

静态门禁不仅核对框架子资产，还直接读取 Unity BuildProfile 的真实 `m_BuildTarget`、`m_PlatformId` 与子目标，并与当前已安装平台模块逐项匹配。Player 构建后再次要求 `BuildReport.summary.platform` 等于目录目标、实际输出绝对路径等于请求路径；报告同时记录预期/实际平台、预期/实际输出、`sourceRevision`、`connectWithProfiler` 请求值与实际 BuildOptions。任一不一致都会在报告写出后 fail closed。

生成和校验 Profile：

```powershell
unity run . --timeout 900 --non-interactive --format json -- `
  -disable-assembly-updater `
  -executeMethod TGF.Game.Editor.Build.FrameworkBuildProfileGenerator.GenerateForCli `
  -logFile Logs/Build/profile-generation.log

unity run . --timeout 900 --non-interactive --format json -- `
  -disable-assembly-updater `
  -executeMethod TGF.Game.Editor.Build.FrameworkBuildStaticValidator.ValidateForCli `
  -logFile Logs/Build/profile-validation.log
```

### 在同一 Windows Player 验证产品热更

`development-windows-host` 使用当前项目的业务 Entry、协议、六包与 IL2CPP，构建时验证回环资源根和服务端点。`TGF_RESOURCE_FALLBACK_URL` 可省略，设置时也使用回环地址。开发 Player 的 HTTP 下载由构建作用域启用。

```powershell
$env:TGF_RESOURCE_PRIMARY_URL = 'http://127.0.0.1:18765/content'
$env:TGF_SERVER_ENDPOINT = 'ws://127.0.0.1:8082/ws'
pwsh -NoProfile -File Tools/Build/Invoke-FrameworkBuild.ps1 -ProfileId development-windows-host -PackageVersion local-v1
# 修改业务热更代码和资源后，从同一个正式入口生成候选包。
pwsh -NoProfile -File Tools/Build/Invoke-FrameworkBuild.ps1 -ProfileId development-windows-host -PackageVersion local-v2 -ContentOnly
```

`Artifacts/DevelopmentHost/<PackageVersion>` 是可直接挂在资源根路径上的 HTTP 目录，其下含六个包名目录。先挂载基线并运行 Player，再把同一地址切到候选目录，重启同一 EXE 验证。每个版本使用独立目录，已发布的版本再次导出时会核对内容。逐包摘要和清单身份保存在 `Artifacts/BuildReports/development-windows-host/<PackageVersion>.json`。`-ContentOnly` 仍运行 HybridCLR、清单生成、六包 SBP 与闭包校验，保留基线 Player 和 Player BuildReport。

## 3. 统一完整构建入口

普通开发和发布构建必须使用统一入口：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-FrameworkBuild.ps1 `
  -ProfileId development-windows `
  -PackageVersion local-validation
```

脚本按以下顺序执行，任一步失败都会停止：

```text
HybridCLR Generate All（精确目标）
→ 生成两份一致的 BuildManifest.json
→ 生成目标 CodePackage 并构建六个 YooAsset SBP 包
→ 交叉校验 Profile、清单、CodePackage 与六包版本/摘要
→ 使用已准备内容构建 IL2CPP Player
→ 写出构建报告
```

`-UsePreparedContent` 只供已经执行上述内容准备步骤的 CI 使用。它不会重新生成内容，但仍会执行发布相容校验；不得把它作为跳过 HybridCLR 或六包构建的普通发布入口。

CodePackage 的符号策略由 Profile 显式决定：`development-windows` 与 `development-android` 在 SBP 命令中传入 `-IncludeSymbols` 并逐程序集打包 PDB；四个发布 Profile 明确不传该开关。构建结果不得依赖编辑器上一次遗留的 Development 状态。

发布相容校验会按 YooAsset JSON 清单的输出命名样式解析每一个 Bundle，逐项核对文件存在、声明大小、实际大小、清单 `FileHash` 与实际 MD5，并额外记录实际 SHA-256；清单外的多余 Bundle 与清单中缺失的 Bundle 都会拒绝构建。

## 4. 构建身份与环境输入

`PackageVersion` 必须与 `TGF_RESOURCE_VERSION`、`TGF_CODE_VERSION` 完全一致。脚本会在未显式设置时从当前 Git 提交取得源码修订号，并生成本地构建号；正式 CI 应显式注入：

- `TGF_BUILD_NUMBER`
- `TGF_RESOURCE_VERSION`
- `TGF_CODE_VERSION`
- `TGF_SOURCE_REVISION`
- `SOURCE_DATE_EPOCH`，固定清单生成时间
- `TGF_CHANNEL`，未设置时使用 Profile 标识

远端与服务器配置：

- `TGF_RESOURCE_PRIMARY_URL`：`HostPlayMode` 与 Production `WebPlayMode` 均必填；正式环境必须是可访问本轮资源的 HTTPS 根。
- `TGF_RESOURCE_FALLBACK_URL`：可选 HTTP(S) 备用根。
- `TGF_SERVER_ENDPOINT`：Production Profile 必填的 `ws://` 或 `wss://` 端点。

清单生成器拒绝带用户信息、查询或片段的地址。生产配置必须使用真实受控端点；示例域名或空地址不能进入正式归档。

生成器把字节一致的清单写入：

- `Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json`
- `Assets/StreamingAssets/tgf/BuildManifest.json`

清单包含 app/build/Unity/Profile/target、资源模式与地址、服务器环境与端点、日志级别、channel、resource/code/config/protocol/source 版本及摘要，并对规范化内容计算 SHA-256。Player 创建日志服务前从 StreamingAssets 读取它，校验 schema、大小、摘要、Unity/应用/目标平台和必填字段，再与 `TGF_RESOURCE_*`、`TGF_SERVER_*`、`TGF_LOG_*` 编译符号交叉验证。身份会进入结构化日志和崩溃元数据；运行时资源与代码切换通过原子身份提供器更新版本快照，配置版本沿用本次受校验清单值。

## 5. 发布签名

Android 发布签名只从进程环境读取：

- `TGF_ANDROID_KEYSTORE_PATH`
- `TGF_ANDROID_KEYSTORE_PASS`
- `TGF_ANDROID_KEYALIAS_NAME`
- `TGF_ANDROID_KEYALIAS_PASS`
- `TGF_ANDROID_CERTIFICATE_SHA256`，不带分隔符或带冒号的 SHA-256 均可

设置 `TGF_REQUIRE_RELEASE_SIGNING=1` 后，Android 缺少任何 keystore 输入都会 fail closed。正式 CI 还会使用 Google 官方 [bundletool `1.18.3`](https://github.com/google/bundletool/releases/tag/1.18.3) 把本轮 AAB 转换为 APKS；下载的 `bundletool-all-1.18.3.jar` 必须匹配固定 SHA-256 `a099cfa1543f55593bc2ed16a70a7c67fe54b1747bb7301f37fdfd6d91028e29`。keystore 密码通过 `RUNNER_TEMP` 下的短期文件交给 bundletool，既不进入命令行也不写入归档，任务结束时强制删除。

iOS 工程配置读取 `TGF_IOS_TEAM_ID`。设置 `TGF_REQUIRE_RELEASE_SIGNING=1` 后，缺少 Team ID 会 fail closed；macOS 门禁继续校验 Xcode 构建、codesign Authority、Team Identifier、Bundle Identifier、Provisioning Profile 授权与有效期。

Windows 正式构建必须在 Player 冒烟和归档前完成外部 Authenticode 签名，缺少以下任一材料都会以 `[FRAMEWORK_WINDOWS_AUTHENTICODE_BLOCKED]` 明确阻塞：

- `TGF_WINDOWS_SIGN_HOOK_PATH`：仓库之外、Runner 受控目录中的绝对签名钩子路径；钩子不得是重解析点，不接收命令行秘密，从环境读取目标与其自有凭据。
- `TGF_WINDOWS_CERTIFICATE_SHA256`：受信发布证书的完整 SHA-256 摘要。
- `TGF_WINDOWS_TIMESTAMP_URL`：绝对 HTTPS 时间戳地址。

统一 CI 把待签名文件通过 `TGF_WINDOWS_UNSIGNED_PLAYER_PATH` 注入钩子。签名前后会对 EXE 之外的整个 Player/Data 文件集合逐项比较相对路径、大小与 SHA-256，钩子只能改变目标 EXE 的 Authenticode 区域；钩子成功后仍会独立复核内嵌身份、Authenticode 状态为 `Valid`、唯一签名证书摘要匹配、时间戳证书存在，并写出 `Artifacts/BuildReports/release-windows-authenticode.json`。最终归档前还会对当前 EXE 重新调用 `Get-AuthenticodeSignature`，重新计算非 EXE 布局聚合摘要，并把签名者、时间戳证书、BuildReport 与内嵌 BuildManifest 再次绑定；签名后的冒烟过程若改变 Player/Data，归档会 fail closed。证书、密码和令牌不得写入仓库、命令行、清单、日志或 `ProjectSettings`。

## 6. 四平台冒烟入口

Windows 会启动精确 Player。四个平台的普通 Player 冒烟与 WebGL 浏览器侧都拒绝任何 `[FRAMEWORK_SMOKE_FAILED]` 和 TGF 结构化 `Error/Fatal/Critical` 事件，并只接受“本轮内嵌 `BuildManifest.json` 完整身份日志 → 全部必需 AOT 标记 → `[FRAMEWORK_SMOKE_FULL_READY]` → `[FRAMEWORK_SMOKE_SHUTDOWN_READY]`”的严格边界；MessagePack AOT、完整就绪与安全关闭标记都必须恰好出现一次。持证 Windows 构建还要求 `[FRAMEWORK_DOTWEEN_AOT_READY]` 恰好一次，它与 MessagePack 标记的相对先后不固定，但二者都必须位于身份之后、完整就绪之前。最后一个标记只会在热更新解绑、表现层释放和基础服务逆序关闭全部成功后发出。Windows 还要求进程以 0 退出；Android 会继续采集到原 PID 消失并在稳定窗口后复扫最终日志；iOS 使用 `devicectl --console` 等待应用退出并复扫 stdout/stderr；WebGL 在标记后保留一秒页面异常与崩溃观察窗口。缺失、重复、倒序、身份不匹配、标记后错误或受支持平台退出失败都会 fail closed：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-WindowsPlayerSmoke.ps1 `
  -PlayerPath Builds/Development/Windows/TGFFramework.exe
```

Android 开发门禁只接受可安装的 APK，必须显式选择已授权物理设备。使用 `-CleanInstall` 时会先移除旧包和旧数据，日志只采集本轮目标进程：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-AndroidPlayerSmoke.ps1 `
  -ApkPath Builds/Development/Android/TGFFramework.apk `
  -DeviceSerial <adb-devices显示的精确序列号> `
  -RequireDeviceSmoke `
  -CleanInstall
```

Android 正式门禁不能把 AAB 静态检查冒充设备启动。它按顺序完成 AAB 内部结构、ARM64 IL2CPP、内嵌清单、JAR/CMS 与受信证书摘要校验，再用固定 bundletool 生成并安装 APKS，使用 Android SDK `apksigner` 复核 APKS 内 APK 的证书，最后对从同一 APKS 解出的 `universal.apk` 执行上述完整设备启动。最终归档会重新验证当前 `Builds` AAB，并要求它与 AAB 签名报告、APKS 设备证据中的 AAB 摘要完全相同；同时复核 APKS 内 `universal.apk` 与设备冒烟 APK 的摘要、发布证书、设备序列号、bundletool 版本/摘要，拒绝失败标记和结构化错误，并二次要求 BuildManifest 身份、MessagePack IL2CPP AOT、完整就绪、安全关闭四者严格有序。该组合入口在 CI 的 `android-release-aab-device` 任务中；任一步缺工具、凭据、设备或就绪标记都会失败。

提交前可独立执行 `Tools/Build/Test-PlayerSmokeContracts.ps1`。它用 PowerShell AST 只导入四个生产脚本的验证函数，验证断言可从生产主路径到达，并执行成功、缺失、乱序、重复、身份不匹配、晚到失败、结构化严重错误、Android ADB 异常和 WebGL Chromium 断连样例；Node 还会直接执行 WebGL 主模块调度、顺序与稳定窗终态函数。统一 CI 在任何 Player 构建前强制运行该门禁。

WebGL 先按锁文件恢复 Playwright/Chromium，再启动本地 HTTP 服务和真实 Chromium。仅检查 `index.html` 不构成通过：

```powershell
pwsh -NoProfile -File Tools/Build/Restore-WebGLSmokeTool.ps1
pwsh -NoProfile -File Tools/Build/Invoke-WebGLPlayerSmoke.ps1 `
  -BuildPath Builds/Release/WebGL
```

Windows 只能校验 iOS Xcode 工程结构，不能产生签名或设备证据：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-iOSPlayerSmoke.ps1 `
  -XcodeProjectPath Builds/Release/iOS
```

macOS 上必须执行真实 Xcode 门禁；物理设备冒烟还必须显式提供 Team ID 和 `devicectl` 设备标识：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-iOSPlayerSmoke.ps1 `
  -XcodeProjectPath Builds/Release/iOS `
  -BuildWithXcode `
  -RunOnDevice `
  -TeamId <Apple-Team-ID> `
  -DeviceId <devicectl设备标识>
```

Android 与 iOS 物理设备都是不可替代的外部硬门禁。没有对应设备日志及上述四段有序证据，或日志包含 `[FRAMEWORK_SMOKE_FAILED]`、TGF 结构化错误时，构建成功不能写成设备冒烟通过。

框架代码发起的退出必须调用 `FrameworkApplicationLifetime.RequestQuit`，由 Bootstrap 等待启动终止后按固定顺序清理。`Application.wantsToQuit` 的可取消返回值不适用于 iOS/iPadOS，也不保证 Editor 退出 Play Mode 或 WebGL 标签页关闭；这些原生终止不能冒充可等待的框架退出。未先经过统一边界就进入 `OnApplicationQuit` 时会记录 `Bootstrap / Shutdown.UnorderedNativeTermination` 错误；操作系统强杀进程本身没有可执行异步回调，发布集成必须在可控退出入口先请求框架关闭。限制依据为 [Unity 6 `Application.wantsToQuit` 官方说明](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/Application-wantsToQuit.html)。

## 7. CI 拓扑、外部契约与归档

`.github/workflows/framework-ci.yml` 在 `main` 推送和手动触发时启动六个独立任务，六个固定 Profile 全部进入门禁：

| CI 任务 | Profile | Runner 标签 | 不可替代的通过条件 |
| --- | --- | --- | --- |
| `windows-development` | `development-windows` | `self-hosted, Windows, X64, unity-6000.5.10f1, tgf-integration` | 清洁 NuGet 恢复、真实 TGF 联调、IL2CPP Player 完整启动、本轮 Editor 基准与 Windows Player 真采集、同一演示 Player 的代码/配置/普通资源远端切换 |
| `windows-release` | `release-windows` | `self-hosted, Windows, X64, unity-6000.5.10f1, windows-release-signing, production-fixture` | Production 清单、受信 Authenticode 与时间戳、远端资源/服务器夹具、IL2CPP Player 与完整启动 |
| `android-development-device` | `development-android` | `self-hosted, Windows, X64, unity-6000.5.10f1, android-device` | 已授权物理设备上的 APK 安装、进程隔离日志与完整启动 |
| `android-release-aab-device` | `release-android` | 上述 Android 标签另加 `android-release-signing, production-fixture` | 受信 AAB 签名、固定 bundletool APKS、`apksigner` 证书一致、物理设备完整启动 |
| `webgl-chromium` | `webgl-minigame` | `self-hosted, Windows, X64, unity-6000.5.10f1, chromium, production-fixture` | 锁文件恢复 Playwright/Chromium、真实 HTTP 页面和浏览器完整启动 |
| `ios-release-device` | `release-ios` | `self-hosted, macOS, ARM64, unity-6000.5.10f1, ios-device, ios-release-signing, production-fixture` | Xcode 编译、正式签名/Provisioning Profile、指定物理设备完整启动 |

这些任务没有平台条件跳过、`continue-on-error` 或允许失败的矩阵项。GitHub-hosted Runner 不能提供本项目的 Unity 许可证、常驻 TGF/资源夹具和绑定的 Android/iOS 物理设备，因此使用精确自托管标签。标签对应的 Runner 不存在时任务应保持排队并阻塞完整门禁，不能删除任务或把静态检查改名为设备通过。只有实际启用与分支策略匹配的事件触发后，才可把上表六个任务一起配置为 required status checks；当前工作流覆盖 `main` 推送与人工完整验收，不把尚未触发的任务宣称为合并前证据。

每个 Runner 都必须安装 `pwsh`、Git LFS、Node.js `20+`、Unity CLI `1.0.0-beta.6`、Unity `6000.5.10f1` 及对应平台模块，并为 Editor 准备可用许可证。工作流使用完整提交 SHA 锁定 GitHub 官方 `actions/checkout` `v7.0.1` 与 `actions/setup-node` `v7.0.0`；checkout 只允许 `persist-credentials: false`、`fetch-depth: 1`、`lfs: true` 三项输入，setup-node 统一配置 Node.js `24` 且关闭不需要的自动包缓存。自托管 GitHub Actions Runner 必须满足两个 Action 的 Node 24 运行时要求。官方资料见 [actions/checkout v7.0.1](https://github.com/actions/checkout/releases/tag/v7.0.1) 与 [actions/setup-node v7.0.0](https://github.com/actions/setup-node/tree/v7.0.0)。六个任务只能通过 `Tools/CI/Invoke-FrameworkWorkflowGate.ps1` 调用统一 CI：框架门禁 step 的 PowerShell AST 必须只有一条顶层命令，PowerShell 入口使用当前进程 `MainModule.FileName` 的绝对路径，包装器入口使用受保护的 `GITHUB_WORKSPACE` 与 `IO.Path.Combine` 生成绝对路径，不经过可被同名函数、别名或工作目录重定向劫持的命令解析。每次调用都把 `ExpectedSourceRevision` 绑定到不可由工作流覆盖的 `GITHUB_SHA`；包装器拒绝大小写变体的 Git 仓库/索引/对象/配置重定向环境变量，Windows 只使用 Program Files 下 Authenticode 有效且产品身份匹配的 Git for Windows，macOS 固定使用 `/usr/bin/git`，随后要求真实 HEAD 与事件 SHA 逐字一致并重置 `TGF_SOURCE_REVISION`。专用包装器立即捕获子进程退出码；完整链必须且只能输出一次同时匹配 ProfileId 与目标平台的 `[FRAMEWORK_CI_READY]` 且不得输出部分标记，Android 正式首轮必须且只能输出一次匹配 `release-android/Android` 的 `[FRAMEWORK_CI_PARTIAL_READY]` 且不得输出完整标记。Stage 9 同时通过临时复制的真实 CLI 与同名假 CI 动态执行参数转发、错误退出、标记身份、源码身份和 Git 重定向正负契约，并按规范 YAML 映射结构、PowerShell AST 与经 LF 规范化的工作流全文 SHA-256 复核全部 job、step 与参数；禁止用额外语句、动态退出、`trap`、输出覆写、工作目录、job 级 `if`、`needs`、`defaults`、`strategy`、重复键或 `continue-on-error` 伪造成功。`production-fixture` 与生产类移动/WebGL Runner 还必须提供 CI 隔离的 HTTPS 资源服务和 WSS TGF 服务：配置的资源根必须能在 Player 启动前暴露当前工作区本轮 `Bundles/Stage3/SBP` 包版本，设备必须能从局域网或受控网络访问它们。Production 凭据由运行环境中的受信凭据提供器注入；仓库和构建清单不保存凭据。

六个 GitHub Actions 任务每次调用统一 CI 都显式传入 `-RequiredNodeMajor 24`，在任何 Player 构建前动态要求 `node --version` 主版本精确为 `24`；未传入该参数的本地契约保留 Node `20+` 基线。

工作流使用以下 GitHub Environments 隔离变量、设备和审批边界：

| Environment | 必需变量或 Secret |
| --- | --- |
| `framework-development-windows` | 可选 Development 资源根、`TGF_DEVELOPMENT_SERVER_ENDPOINT`，以及真实 TGF 联调服务 |
| `framework-release-windows` | Production 主资源根和服务器端点、可选备用根、签名钩子路径、发布证书 SHA-256、HTTPS 时间戳地址，以及可访问本轮资源的 `production-fixture` |
| `framework-development-android-device` | Development 服务器端点、可选资源根、`TGF_ANDROID_DEVICE_SERIAL`、已授权在线物理设备 |
| `framework-release-android-device` | Production 主资源根和服务器端点、可选备用根、设备序列号、keystore 路径/别名/两个密码 Secret、证书 SHA-256、Unity SDK 内 `adb`/`apksigner` 路径和 Unity OpenJDK `java` 路径 |
| `framework-release-webgl` | Production HTTPS 主资源根、服务器端点、可选备用根、Node.js 与允许按锁文件恢复的 Chromium 环境 |
| `framework-release-ios-device` | Production 主资源根和服务器端点、可选备用根、`TGF_IOS_TEAM_ID`、`TGF_IOS_DEVICE_ID`，以及 Runner 钥匙串中的证书、匹配且未过期的 Provisioning Profile 和在线设备 |

所有任务固定 checkout 与 upload-artifact 的提交 SHA，启用 Git LFS 检出并执行 `git lfs fsck`；工作流全文基线变化会要求 Stage 9 显式更新规范哈希并重新完成安全审查。统一 CI 脚本依次执行包锁、Luban 负向/确定性/正式输出复核、TGF 契约同步与静态编译、阶段生成器和静态门禁、全量 EditMode/PlayMode、目标 HybridCLR、清单、六包 SBP、相容校验、Player、对应冒烟和归档。`development-android` 工作流强制使用 `CleanInstall`，先删除旧包与旧数据。

`release-android` 首轮只输出 `[FRAMEWORK_CI_PARTIAL_READY]` 且禁止归档；AAB 构建完成后、恢复仓库基线前，CI 会创建 `Artifacts/PreparedContent/<buildNumber>/release-android/prepared-content.json` 描述的 `schemaVersion=2` 准备快照。快照完整固化 Android 目标六包 SBP 版本目录、六个 Builtin 非 `.meta` 闭包、CodePackage 源、两份 BuildManifest 与本轮 TGF 静态编译日志，并以逐文件大小/SHA-256 绑定 `release-android`、PackageVersion、`sbpTarget=Android`、六包数量、buildNumber 和 HEAD。

随后 AAB 复核与 APKS 设备冒烟绑定同一准备清单。设备门禁完成后的第二轮 `-ArchiveExistingBuild` 会重新验证快照身份、逐文件摘要、必需六包闭包和不存在未登记文件；最终归档中的 SBP、Builtin、CodePackage 与两份 BuildManifest 只从该已哈希快照读取，不从已经恢复的工作区重新取样。最终归档还必须包含当前 AAB、APKS、universal APK、签名复核、设备日志和逐文件摘要，并把这些外部证据绑定到同一 buildNumber、HEAD、PackageVersion 与 BuildManifest 身份。

`development-windows` 工作流固定传入 `-RunStage3SamePlayerDemo`。统一 CI 只在标准 Windows Player 完整冒烟、Stage7 真采集和标准归档均已完成后、受跟踪文件事务恢复前运行 `Tools/HybridCLR/Invoke-HotUpdateDemo.ps1`，且禁止 `-SkipBuild`。它要求代码切换与配置/普通资源切换两个最终标记在本轮标准输出和摘要中各恰好一次，要求本轮构建日志只出现一次 Player 构建成功，并跨 `demo-build.txt`、三份运行绑定、`summary.txt` 与当前 EXE 比较同一个 SHA-256；`playerBuildCount=1` 与 `rebuildBetweenRuns=false` 不能脱离该摘要闭环单独作为通过证据。标准归档按契约先于演示生成，演示证据由工作流单独上传 `Logs/Stage3Validation/HotUpdateDemo`、完整 `Builds/Stage3HotUpdateDemo` 和 CI 日志，避免把后置演示产物伪装成标准归档内容，同时保留可重新计算 SHA-256 的演示 Player 与远端包。

每次完整内容准备前，CI 都会对全部 Git 受跟踪文件建立原始字节和 SHA-256 事务快照。构建与归档结束或任一步异常后，`finally` 会逐文件恢复并复核摘要，不调用 `git checkout`、`git reset` 等覆盖命令。事务报告会明确列出两份 BuildManifest、`Assets/HybridCLRGenerate`、CodePackage、Build Profiles 与 `ProjectSettings` 的本轮漂移；额外未跟踪文件不会被事务静默删除，而是由最终干净工作区门禁暴露并阻塞 `[FRAMEWORK_CI_READY]`。因此 Stage7 Player 采集发生在恢复前，只验证 BuildReport、内嵌清单、实际 Player 路径与 HEAD 身份；最终 CI 成功标记必须等事务恢复后再检查整个工作区。

`development-windows` 严格链在确定性生成后的干净工作区检查通过后立即运行本轮 Editor 基准，早于可能刷新受跟踪 CodePackage 元数据的静态 Unity 进程、EditorSimulate、全量测试以及 BuildManifest、Player 生成；固定预算为 `250 ms` Jobs 中位数和 `12.0` Jobs/Managed 比值，并要求原始报告和证据的 `sourceRevision` 都等于当前 HEAD，禁止复用 `Logs/Stage7/benchmark-report.json` 中的旧报告。随后在构建前固定 `TGF_CONNECT_PROFILER=1`，并把 Windows Player 真采集接入 CI。Player 预算在采样前固定为主线程中位数 `16.667 ms`、渲染线程中位数 `16.667 ms`、工作线程中位数 `4.0 ms`、每帧 GC 分配 `1024 B`、Native 峰值 `1500000000 B`、关闭后 Native `1000000000 B`；归档同时包含本轮 Editor 原始报告/证据，以及 raw Profiler、Profile Analyzer、三份 Memory Profiler 快照、Player 指标和预算报告。采集入口会核对 BuildReport 中 `connectWithProfiler=true`、实际 Player 路径和源码修订号，不能用 Editor 基准代替目标 Player 证据。

统一脚本只在“开始和结束时工作区干净、真实 Player 构建、该 Profile 的完整平台冒烟、最终归档，以及适用的 Stage7、同一 Player 演示与外部签名证据全部完成”时输出 `[FRAMEWORK_CI_READY]`。`development-windows` 未运行或未完整验证同一 Player 演示时只能输出 `[FRAMEWORK_CI_PARTIAL_READY]`；内容准备、跳过 Player、跳过归档、Android 正式设备门禁前等状态也只能输出部分标记。工作流使用 `-RequireComplete` 拒绝部分结果，Android 正式首轮构建是唯一有意保留的部分链。

归档位于 `Artifacts/Archives/<buildNumber>/<profileId>.zip`，强制包含：

- Player 或 Xcode 工程；
- `Bundles/Stage3/SBP` 六包远端输出；
- `Assets/StreamingAssets/yoo` 内置输出；
- CodePackage 源与两份 `BuildManifest.json`；
- 构建/相容报告、测试报告和完整日志；
- Windows 开发版的本轮 Stage7 Editor 基准、Player 真采集与预算证据；Windows 正式版的 Authenticode 复核报告；
- Android 正式版的 APKS、universal APK、`apksigner` 与物理设备完整启动证据；
- 逐文件大小与 SHA-256 的 `archive-manifest.json`。

`Builds/`、`Bundles/`、`Artifacts/`、`Logs/` 与 `Assets/StreamingAssets/yoo/` 都是可重现产物，不提交 Git。回滚必须成组选择相容的 Player、资源、代码、配置和协议版本，禁止只替换其中一个版本后绕过相容校验。

## 8. 故障排查

- Profile 缺失或语义漂移：重新运行 Profile 生成器和静态验证器。
- 清单摘要或双副本不一致：重新生成清单，禁止手工编辑。
- Host 构建拒绝生成：补齐合法 `TGF_RESOURCE_PRIMARY_URL`；Production 还必须补齐 `TGF_SERVER_ENDPOINT`。
- HybridCLR Generate All 失败：核对目标切换、安装门禁、六个 HotUpdate asmdef 和补充元数据列表。
- YooAsset 六包失败：核对同目标 Generate All、唯一 `PackageVersion`、collector 地址/标签和 Builtin 写入权限。
- 发布相容校验失败：重新按完整顺序生成，不混用其他目标或旧版本目录。
- IL2CPP 裁剪错误：保留 Medium 基线，修正 `link.xml`、MessagePack 源生成与 AOT 补充元数据；不得关闭裁剪掩盖问题。
- 签名缺失：只在安全 CI secret store 补齐环境变量，不把凭据加入脚本参数。
- Android/iOS 设备不可用：保持门禁阻塞，不以模拟器、静态工程检查或其他平台日志替代。
