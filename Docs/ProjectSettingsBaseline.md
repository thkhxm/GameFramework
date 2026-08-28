# Unity 项目设置基线

本文记录阶段一锁定且由后续 Build Profile、运行时清单和 CI 继续执行的 Unity 项目设置基线。编辑器版本与第三方包精确版本以 [VERSION_MATRIX.md](VERSION_MATRIX.md) 为准，发布语义以 [BUILD.md](../BUILD.md) 为准。

## 引擎与序列化

| 设置 | 基线值 | 理由与验证 |
|---|---|---|
| Unity Editor | `6000.5.10f1` | `ProjectSettings/ProjectVersion.txt` 固定完整补丁版本。 |
| 项目模板 | Universal 2D | `Assets/Settings/UniversalRP.asset` 使用 `Assets/Settings/Renderer2D.asset`；启动场景摄像机为正交摄像机。 |
| Asset Serialization | Force Text | 保证场景、Prefab 与设置可审查、可合并。 |
| Version Control Mode | Visible Meta Files | 所有 Unity 资源 GUID 都能进入版本控制。 |
| 根命名空间 | `TGF.Game` | 新脚本默认进入统一命名空间；每个模块仍使用更具体的 `rootNamespace`。 |
| Color Space | Linear | 作为 URP 2D 的跨平台渲染基线；例外必须新增 ADR。 |
| Incremental GC | 开启 | 降低长帧风险，最终性能仍以目标设备报告为准。 |
| Enter Play Mode Options | `None` | 不勾选跳过 Domain Reload 或 Scene Reload，先保证静态状态和生命周期确定性；Unity 6.5 会保留设置面板总开关。 |

## 脚本与构建目标

| 设置 | Standalone | Android | iOS | WebGL |
|---|---:|---:|---:|---:|
| Scripting Backend | IL2CPP | IL2CPP | IL2CPP | IL2CPP |
| Managed Stripping Level | Medium | Medium | Medium | Medium |
| API Compatibility Level | .NET Framework (`NET_Unity_4_8`) | 同左 | 同左 | 同左 |

- 应用标识在 Standalone、Android 与 iOS 上统一为 `com.tgf.framework`。
- Android 阶段一架构固定为 ARM64；签名、商店渠道和设备矩阵由构建配置阶段补齐。
- API Compatibility Level 的任何修改都要求重新生成并回归验证 HybridCLR 产物。
- 所有项目运行时代码都必须位于 asmdef；项目 asmdef 默认 `autoReferenced=false`、`allowUnsafeCode=false`，只有 Jobs/Burst 内核允许 `unsafe`。
- Tests asmdef 受 `UNITY_INCLUDE_TESTS` 和 TestAssemblies 控制；Editor asmdef 只包含 Editor 平台，二者都不会进入普通 Player 运行程序集。
- HybridCLR 的 `hotUpdateAssemblyDefinitions` 由阶段一生成器固定为 Entry、Gameplay、Activities、UI、NetworkHandlers 和 ConfigGenerated 六个 HotUpdate asmdef；字符串程序集清单保持为空，避免重复来源。

### Build Profile 运行语义

六个 Build Profile 共用上述 IL2CPP、Medium 裁剪和两个永久场景，但资源、服务器与日志语义不同：

| Profile | 资源模式 | 服务器环境 | 日志级别 | 编译符号摘要 |
| --- | --- | --- | --- | --- |
| `development-windows` | Offline | Development | Trace | `TGF_BUILD_DEVELOPMENT`、`TGF_RESOURCE_OFFLINE` |
| `release-windows` | Host | Production | Information | `TGF_BUILD_RELEASE`、`TGF_RESOURCE_HOST` |
| `development-android` | Offline | Development | Trace | `TGF_BUILD_DEVELOPMENT`、`TGF_RESOURCE_OFFLINE` |
| `release-android` | Host | Production | Information | `TGF_BUILD_RELEASE`、`TGF_RESOURCE_HOST` |
| `release-ios` | Host | Production | Information | `TGF_BUILD_RELEASE`、`TGF_RESOURCE_HOST` |
| `webgl-minigame` | Web | Production | Information | `TGF_BUILD_RELEASE`、`TGF_RESOURCE_WEB`、`TGF_PLATFORM_WEBGL` |

每个 Profile 还带唯一 `TGF_SERVER_*` 与 `TGF_LOG_*` 符号，并显式排除 `TGF_ENABLE_ENTITIES`。Player 启动会把这些编译符号与 `Assets/StreamingAssets/tgf/BuildManifest.json` 交叉校验；资源模式、服务器环境或日志级别漂移都会 fail closed。

## 输入、文本与渲染

- Active Input Handling 固定为 Input System Package，仅使用新输入后端。
- Project-wide Actions 固定为 `Assets/Settings/InputSystem_Actions.inputactions`。
- TextMeshPro Essential Resources 必须导入，设置资产为 `Assets/TextMesh Pro/Resources/TMP Settings.asset`，并要求默认字体资产有效。
- `Assets/Settings/UniversalRP.asset` 同时设置为默认和当前质量级别渲染管线；`Renderer2D.asset` 必须能按 `Renderer2DData` 加载。

## 永久启动场景

Build Settings 只允许以下两个启用场景，并固定顺序：

1. `Assets/Game/Scenes/Bootstrap.unity`
2. `Assets/Game/Scenes/Launcher.unity`

`Bootstrap.unity` 只能包含一个 `BootstrapRoot`，挂载 AOT `BootstrapSceneRoot`。它先从 StreamingAssets 读取并校验运行时 `BuildManifest.json`，再创建结构化日志、YooAsset、版本化存档、本地化、Jobs/Burst 与 TGF 网络服务。合法 TGF 端点创建真实客户端；Development/Offline 未配置端点时注册明确的 `TgfUnconfiguredNetworkService`，连接请求返回稳定失败，不伪造成功。完成 Composition Root 初始化后，Bootstrap 通过 `DontDestroyOnLoad` 驻留并使用 `LoadSceneAsync` 进入 `Launcher`；清单、场景或初始化失败都会记录 `[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]`，不会误报就绪。

`Launcher.unity` 只能包含 `LauncherRoot` 和带 `MainCamera` 标签的正交 `Main Camera`。`LauncherRoot` 挂载 AOT Presentation 中的 `LauncherSceneRoot` 与 `FrameworkSmokeProbe`。探针进入首帧时只输出 `[FRAMEWORK_SMOKE_READY]`，不负责退出；真实 Player 收到集中定义的 `-framework-smoke` 参数后，仍必须等待 Bootstrap Composition Root、YooAsset 与 HybridCLR 热更新入口全部就绪。Bootstrap 先输出 `[FRAMEWORK_SMOKE_FULL_READY]`，再等待“启动任务终止 → 热更新解绑 → Presentation 逐项释放 → 基础服务逆序关闭”，确认组合根进入 `Shutdown` 后输出唯一的 `[FRAMEWORK_SMOKE_SHUTDOWN_READY]`，最后才请求平台退出。Editor、测试环境与任一失败路径都不会自动退出或误报安全关闭；未经过 `FrameworkApplicationLifetime.RequestQuit` 的不可取消原生终止只记录明确错误，不宣称异步清理已完成。

## 2D 内容导入规则

- 同一美术体系统一 Pixels Per Unit，例外必须在对应内容目录说明。
- 像素资源默认使用 Point Filter，关闭不需要的 Mipmap 与压缩；非像素资源按平台压缩配置。
- Sprite Atlas 按场景、生命周期与更新频率拆分，不建立超大公共图集。
- Tilemap 按逻辑、碰撞和装饰职责拆分。
- 动画 Clip、Controller、Mask 与 Sprite Library 使用统一命名。
- 平台 Override 通过 Preset 或 Editor 批量工具配置，禁止依赖逐资源手工设置。

## 生成与验证

- 菜单入口：`TGF/Game Framework/阶段 1/生成项目骨架与场景`。
- 批处理入口：`TGF.Game.Editor.Stage1ProjectGenerator.GenerateForCommandLine`。
- 生成器在批处理模式发现未保存场景会立即失败；生成完成后会重新打开两个场景并验证根对象、组件与摄像机。
- EditMode 测试验证项目设置、URP 2D、Input System、TMP、Build Settings 和场景结构。
- PlayMode 测试真实加载 Bootstrap，验证进入 Launcher 后只保留一个 `DontDestroyOnLoad` 启动根。

## 阶段一历史验证记录

验证日期：2026-08-27，Unity `6000.5.10f1`。

- 生成器批处理完成并输出 `[FRAMEWORK_STAGE1_READY]`。
- 真实 Architecture Dependency Scan 通过，`ARCH001` 至 `ARCH008` 均无诊断；其中 HybridCLR 六个 HotUpdate asmdef 清单已由 `ARCH006` 核验。
- 当时的阶段一 EditMode 回归为 45/45，PlayMode 启动链路为 1/1，并出现 `[FRAMEWORK_SMOKE_READY]`。
- 所有 `Assets/Game` 目录与文件均存在对应 `.meta`，未发现项目运行时代码泄漏到 `Assembly-CSharp`。

这些数字只证明阶段一提交时的历史基线，不代表当前阶段 1–9 全量结果。最新测试、Player 构建与完整启动冒烟必须读取本轮 `Artifacts/TestResults/`、`Artifacts/BuildReports/` 和 `Logs/PlayerSmoke/`；本文不预填尚未执行的最终数字。
