# Unity 项目设置基线

本文记录阶段一实际锁定的 Unity 项目设置、资源位置、原因和自动验证入口。编辑器版本与第三方包精确版本以 `Docs/VERSION_MATRIX.md` 为准。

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

## 输入、文本与渲染

- Active Input Handling 固定为 Input System Package，仅使用新输入后端。
- Project-wide Actions 固定为 `Assets/Settings/InputSystem_Actions.inputactions`。
- TextMeshPro Essential Resources 必须导入，设置资产为 `Assets/TextMesh Pro/Resources/TMP Settings.asset`，并要求默认字体资产有效。
- `Assets/Settings/UniversalRP.asset` 同时设置为默认和当前质量级别渲染管线；`Renderer2D.asset` 必须能按 `Renderer2DData` 加载。

## 永久启动场景

Build Settings 只允许以下两个启用场景，并固定顺序：

1. `Assets/Game/Scenes/Bootstrap.unity`
2. `Assets/Game/Scenes/Launcher.unity`

`Bootstrap.unity` 只能包含一个 `BootstrapRoot`，挂载 AOT `BootstrapSceneRoot`。它通过 `DontDestroyOnLoad` 驻留，并使用 `LoadSceneAsync` 进入 `Launcher`；场景缺失或加载请求被拒绝时抛出带失败枚举的 `BootstrapSceneException`。

`Launcher.unity` 只能包含 `LauncherRoot` 和带 `MainCamera` 标签的正交 `Main Camera`。`LauncherRoot` 挂载 AOT Presentation 中的 `LauncherSceneRoot` 与 `FrameworkSmokeProbe`。探针进入首帧时输出 `[FRAMEWORK_SMOKE_READY]`；仅在真实 Player 收到集中定义的 `-framework-smoke` 参数时，以退出码 0 安全结束进程，Editor 和测试环境不会自动退出。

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

## 阶段一验证记录

验证日期：2026-08-27，Unity `6000.5.10f1`。

- 生成器批处理完成并输出 `[FRAMEWORK_STAGE1_READY]`。
- 真实 Architecture Dependency Scan 通过，`ARCH001` 至 `ARCH008` 均无诊断；其中 HybridCLR 六个 HotUpdate asmdef 清单已由 `ARCH006` 核验。
- 完整 EditMode 回归通过 45/45。
- PlayMode 启动链路通过 1/1，实际日志出现 `[FRAMEWORK_SMOKE_READY]`。
- 所有 `Assets/Game` 目录与文件均存在对应 `.meta`，未发现项目运行时代码泄漏到 `Assembly-CSharp`。
