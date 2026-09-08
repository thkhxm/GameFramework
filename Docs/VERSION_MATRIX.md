# 版本与兼容性矩阵

核验日期：2026-09-04

编辑器基线：Unity `6000.5.10f1`

矩阵状态：阶段 1–9 实现已落地，最终多平台运行门禁进行中

## 状态定义

| 状态 | 含义 |
| --- | --- |
| 已验证 | 已在当前仓库或本机执行对应检查并留有证据 |
| 部分验证 | 实现和部分门禁有证据，仍有明确列出的目标构建、设备或运行门禁 |
| 清单锁定 | 已写入 `Packages/manifest.json`，仍须由本轮 Unity 解析确认 lock 与编译 |
| 官方确认 | 已从对应版本官方资料确认，尚未完成本项目全部运行验证 |
| 待本轮实测 | 入口已存在，但本轮最终结果尚未写入证据目录 |
| 受阻塞 | 缺少授权资产、设备或不可伪造的平台环境 |

## 工具、编辑器与模块

| 组件 | 锁定版本 | 当前状态 | 已确认事实 | 剩余门禁 | 官方来源 |
| --- | ---: | --- | --- | --- | --- |
| Unity CLI | `1.0.0-beta.6` | 部分验证 | 本机版本、项目元数据查询和所需命令参数已确认；官方仍标记实验性 | 完整 CI 与 Unity 测试需按新基线复验 | [Unity Local Tools CLI](https://docs.unity.com/en-us/unity-production-pipeline/local-tools-cli) |
| Unity Editor | `6000.5.10f1` | 已验证 | 项目和本机安装路径均固定完整补丁版本 | 四目标 IL2CPP 最终构建 | [Unity 6000.5.10f1](https://unity.com/releases/editor/whats-new/6000.5.10f1) |
| Universal 2D 模板 | `6.1.5` | 已验证 | 已用于创建 URP 2D 种子并完成导入 | 不作为运行时依赖 | Unity Editor 随附模板 |
| 平台模块 | Windows、Android、WebGL、iOS | 已验证安装 | Android SDK/NDK/JDK 与 iOS Build Support 均存在 | Android 物理设备；macOS/Xcode/iOS 设备 | [使用 Unity CLI](https://docs.unity.com/en-us/unity-cli/use-unity-cli) |
| Node.js / setup-node | Node `20+`；CI `24`；Action `v7.0.0` | 已验证工具契约 | 四平台动态冒烟门禁统一要求 Node 20+；工作流以完整 SHA 固定官方 Action 并显式配置 Node 24 | 六个自托管 Runner 均须满足 Action 运行时要求 | [actions/setup-node v7.0.0](https://github.com/actions/setup-node/releases/tag/v7.0.0) |
| GitHub checkout | Action `v7.0.1` | 已验证工具契约 | 官方提交 SHA `3d3c42e5aac5ba805825da76410c181273ba90b1`；Node 24；六任务仅允许无持久凭据、单提交深度和 LFS 三项输入 | Runner 的 Git 路径与签名必须满足统一包装器信任门禁 | [actions/checkout v7.0.1](https://github.com/actions/checkout/releases/tag/v7.0.1) |

## Unity 官方包

`Packages/manifest.json` 是直接依赖声明，`Packages/packages-lock.json` 是实际解析事实源。新增或升级包只有在二者一致且 Editor 编译通过后才能从“清单锁定”提升为“已验证”。

| 包 | 锁定版本 | 当前状态 | 作用与约束 |
| --- | ---: | --- | --- |
| `com.unity.render-pipelines.universal` | `17.5.0` | 已验证 | Unity 6000.5 官方 core package；使用 2D Renderer |
| `com.unity.inputsystem` | `1.20.0` | 已验证 | 唯一输入后端；动作转为普通业务命令 |
| `com.unity.2d.animation` | `15.1.0` | 已验证 | 2D Animation 表现层 |
| `com.unity.ugui` | `2.5.0` | 已验证 | AOT View/Panel 层 |
| `com.unity.cinemachine` | `3.1.7` | 已验证 | AOT 摄像机适配 |
| `com.unity.localization` | `1.5.12` | 已验证 | StringTable；Addressables `2.9.1` 仅是间接实现依赖 |
| `com.unity.burst` | `1.8.30` | 已验证 | Jobs AOT；禁止进入 HotUpdate |
| `com.unity.collections` | `6.5.0` | 已解析的内置依赖 | Native 容器仅属于 AOT 性能层 |
| `com.unity.test-framework` | `1.7.0` | 已验证 | 阶段 1–9 项目自有 EditMode/PlayMode 测试程序集已建立 |
| `com.unity.memoryprofiler` | `1.1.12` | 部分验证 | manifest/lock 已解析为 depth 0；本轮仍须确认 Editor 导入、窗口与目标快照 |
| `com.unity.performance.profile-analyzer` | `1.4.0` | 部分验证 | manifest/lock 已解析为 depth 0；本轮仍须确认 Editor 导入与 `.pdata` 工作流 |
| `com.unity.entities` | 不安装 | 按设计关闭 | 仅在明确需求、阶段 7 证据、官方版本核验和 ADR 同时成立后评估 |

性能工具官方来源：

- [Memory Profiler Registry](https://packages.unity.com/com.unity.memoryprofiler)
- [Memory Profiler 1.1 手册](https://docs.unity3d.com/Packages/com.unity.memoryprofiler@1.1/manual/index.html)
- [Profile Analyzer Registry](https://packages.unity.com/com.unity.performance.profile-analyzer)
- [Profile Analyzer 1.4 手册](https://docs.unity3d.com/Packages/com.unity.performance.profile-analyzer@1.4/manual/index.html)

## 第三方开源依赖

| 组件 | 锁定版本 | 当前状态 | 已落地事实与剩余门禁 | 官方来源 |
| --- | ---: | --- | --- | --- |
| HybridCLR | `8.14.1` | 部分验证 | Git tag、Installer 和六个真实 HotUpdate asmdef 已固定；四目标 Generate All、AOT 元数据和 Player 冒烟须在本轮完成 | [官方发布记录](https://github.com/focus-creative-games/hybridclr_unity/blob/main/RELEASELOG.md#8141) |
| YooAsset | `2.3.19` | 部分验证 | Git tag、六包 collector、EditorSim/SBP 入口、版本账本与回滚已落地；四目标六包构建和 Player 须完成 | [官方 2.3.19 发布](https://github.com/tuyoogame/YooAsset/releases/tag/2.3.19) |
| UniTask | `2.5.11` | 部分验证 | Git tag 已锁定并用于 AOT/HotUpdate 生命周期；仍以四目标 IL2CPP 为最终兼容证据 | [官方 2.5.11 发布](https://github.com/Cysharp/UniTask/releases/tag/2.5.11) |
| Luban CLI / Unity Runtime | `4.11.0` / `1.2.0` | 已验证 | 下载大小/SHA、负向校验、确定性生成与正式输出逐文件复核入口已建立 | [官方 v4.11.0](https://github.com/focus-creative-games/luban/releases/tag/v4.11.0) |
| MessagePack-CSharp | `3.1.7` | 部分验证 | 源生成 Resolver、显式 Key、UntrustedData、存档迁移与恢复已落地；最终 IL2CPP 裁剪仍须验证 | [官方 v3.1.7](https://github.com/MessagePack-CSharp/MessagePack-CSharp/releases/tag/v3.1.7) |
| NuGetForUnity | `4.5.0` | 已验证 | 清洁恢复与包摘要门禁已建立 | [官方 v4.5.0](https://github.com/GlitchEnzo/NuGetForUnity/releases/tag/v4.5.0) |
| TGF | `v2.2.0` | 部分验证 | 服务端契约事实源、Unity 生成物、运行时真实工厂与参考服联调入口已落地；目标 Player 网络链接仍须完成 | [官方仓库](https://github.com/thkhxm/tgf) |
| Google.Protobuf | `3.36.0` | 已验证依赖 | 官方 nupkg 和 `netstandard2.0` DLL 摘要由门禁校验 | [官方 NuGet 包](https://www.nuget.org/packages/Google.Protobuf/3.36.0) |
| Noto Sans CJK | `Sans2.004` | 已验证资源 | 字体、提交、Git blob、大小、SHA-256 与 OFL 1.1 均固定 | [官方仓库](https://github.com/notofonts/noto-cjk) |

## 可选第三方 SDK

默认 `sdk-none` 不把下列包写入根 manifest 或 packages-lock。2026-09-04 已在隔离切换中分别完成
`sdk-google-android` 与 `sdk-apple-google-ios` 的官方工件摘要复验、Unity Package Manager 实际解析、
根依赖闭包匹配及其 PGS/GMA/Firebase/Apple 适配程序集的 Editor API 编译，并受控切回无厂商依赖的默认图。
产品配置、目标 IL2CPP、后端、账号和设备门禁仍须逐项目完成。

| 能力 / 组件 | 锁定版本 | 当前状态 | 已落地事实与剩余门禁 | 官方来源 |
| --- | ---: | --- | --- | --- |
| Sign in with Apple | iOS 系统 `AuthenticationServices` | 部分验证 | 独立 iOS 包、受控协议、原生桥与 Xcode 后处理已落地；静态包门禁通过；macOS/Xcode/签名/真机回调待验证 | [Apple Authentication Services](https://developer.apple.com/documentation/authenticationservices) |
| Google Play Games Unity plugin | `2.2.1` / `050198623594baf4d333ab99095ae41244f64335` | 部分验证 | 官方 release 字节与提交已锁定；Android 选择 UPM 解析闭包通过；项目 OAuth、目标 IL2CPP、后端换码与真机待验证 | [PGS Unity 概览](https://developer.android.com/games/pgs/unity/overview) |
| Google Mobile Ads Unity plugin | `11.4.0` / `fa80d8ef9dd9eca506aa39fff19e28a2d926929c` | 部分验证 | Android/iOS 独立广告适配包、选择图和官方工件已锁定；双选择 UPM 解析通过；App ID、广告位、目标 IL2CPP 与设备回调待验证 | [官方快速入门](https://developers.google.com/admob/unity/quick-start) |
| Firebase Unity SDK App + Analytics | `13.16.0` / `7df5dfd91754dc3d35de40c388c03a432ecd554b` | 部分验证 | 官方 tgz 长度/SHA 与双平台选择 UPM 解析通过；默认拒绝采集、强类型参数映射已落地；项目配置、同意策略、目标 IL2CPP 与控制台观测待验证 | [Firebase Unity 设置](https://firebase.google.com/docs/unity/setup) |
| External Dependency Manager for Unity | `1.2.189` / `1a9384872d6b8b954a8c0115fdcdf146c995062a` | 部分验证 | 官方 tgz 长度/SHA 已锁定；PGS/GMA/Firebase 合并图只保留一个 Editor/构建期根并完成双选择 Resolve；Android Maven 与 iOS CocoaPods 最终导出待验证 | [EDM4U 官方仓库](https://github.com/googlesamples/unity-jar-resolver) |

PGS、GMA 和 Firebase 不构成一个共享 Google 运行时；共享的只有 EDM4U 构建期节点。Apple token/code 与
PGS server authorization code 均必须由受信后端验证或交换。完整接入流程见
[第三方 SDK 接入与物理隔离](THIRD_PARTY_SDK.md)。

## 授权资产

| 组件 | 要求版本 | 当前状态 | 解除阻塞条件 |
| --- | ---: | --- | --- |
| DOTween Pro / Core | Pro `1.0.430` / Core `1.3.030` | 部分验证 | 本机一次性官方 Setup 配置包、自动供给、Presentation AOT 适配器、生命周期测试、Windows Generate All/IL2CPP/Player smoke 已落地；Android、WebGL、iOS 目标证据仍须完成 |
| A* Pathfinding Project Pro | `5.4.6` | 受阻塞 | 用户提供合法资产，确认许可和精确版本；当前门禁固定 `isAvailable=false` |

DOTween Pro 的公开锁定清单、适配器模板和自动供给工具不包含付费文件。本机配置包、Setup 设置、激活源码与编译符号全部位于 Git 忽略边界；公共回退 Tween 不会被写成 DOTween 已接入。Windows 结果也不替代其余三个目标平台证据。

## Build Profile 与运行时语义

| Profile | 目标 | 资源模式 | 服务器环境 | 日志 | 本轮构建/冒烟状态 |
| --- | --- | --- | --- | --- | --- |
| `development-windows` | Windows64 | Offline | Development | Trace | 2026-09-04 `sdk-none` IL2CPP、Player smoke 与最终 SDK 缺席审计通过 |
| `release-windows` | Windows64 | Host | Production | Information | 入口已配置；发布需要资源与服务器端点 |
| `development-android` | Android APK | Offline | Development | Trace | 构建待本轮实测；物理设备受阻塞 |
| `release-android` | Android AAB | Host | Production | Information | 入口已配置；AAB 不替代 APK 设备冒烟 |
| `release-ios` | iOS Xcode 工程 | Host | Production | Information | Windows 工程门禁待本轮；macOS/Xcode/设备受阻塞 |
| `webgl-minigame` | WebGL | Web | Production | Information | 构建与真实浏览器冒烟待本轮实测 |

运行时 `BuildManifest.json` 会把上述语义与 app/build/Unity/resource/code/config/protocol/source 版本及摘要绑定。Player 会校验清单与平台、编译符号的一致性；Production 缺少 TGF 端点、Host 缺少资源主地址或摘要漂移都会 fail closed。

## 阶段实现兼容状态

| 阶段 | 仓库实现 | 仍需最终运行证据 |
| --- | --- | --- |
| 1–2 | 项目骨架、架构扫描、AOT 基础与 Composition Root | 全量测试与 Player 启动 |
| 3 | 六 HotUpdate、六包、CodePackage、版本/回滚 | 四目标 Generate All/SBP、同一 Player v1/v2 |
| 4 | Luban、UI、输入、摄像机、动画、表现边界 | DOTween 授权资产；最终回归 |
| 5 | MessagePack 存档迁移、原子恢复、本地化/伪本地化 | IL2CPP 裁剪与 Player 回归 |
| 6 | TGF 契约、AOT 传输、WebGL 桥、真实运行时工厂 | 参考服联调与目标 Player |
| 7–8 | Jobs/Burst、空间查询、A*/FlowField、Entities 默认关闭 | Editor 基准、目标采样；A* Pro 授权资产 |
| 9 | 六 Profile、双清单、完整构建、冒烟、CI/归档 | 执行四目标并保存证据 |

## 当前平台门禁

| 平台 | 已有能力 | 不可替代的最终门禁 |
| --- | --- | --- |
| Windows | 模块、Profile、`sdk-none` IL2CPP Player、完整就绪冒烟与 SDK 缺席审计 | 性能证据仍按阶段 7 专项门禁维护 |
| Android | 模块、SDK/NDK/JDK、APK/AAB Profile、ADB 冒烟脚本 | 已授权物理设备上的 APK 冒烟与性能证据 |
| WebGL | 模块、Web 模式、`.jslib`、HTTP/Playwright 冒烟脚本 | 本轮真实浏览器 Player 冒烟与 WebGL 专属性能证据 |
| iOS | Build Support、Xcode 工程 Profile、结构门禁与 macOS 脚本 | macOS、完整 Xcode、签名身份、真实设备上的构建/冒烟/性能证据 |

## 证据位置

本轮最终执行完成前不预填测试数或构建结论。证据唯一位置为：

- 测试：`Artifacts/TestResults/`
- 构建与发布相容报告：`Artifacts/BuildReports/`
- 阶段 7 性能证据：`Artifacts/Stage7/`
- 可追踪归档：`Artifacts/Archives/<buildNumber>/<profileId>.zip`
- 生成、构建、联调和 Player 冒烟日志：`Logs/`

任何表格状态升级都必须能够指向本轮文件、退出码和成功标记；旧报告、其他平台结果或估算值不能替代。

## 已识别风险

1. Unity CLI 是实验性工具，升级必须重新核验命令和结构化输出。
2. HybridCLR `8.14.1` 对 Unity `6000.5.x` 的系列支持不能替代 `6000.5.10f1` 四目标实测。
3. YooAsset `2.3.19` 的版本存在不等于 Unity 6.5 组合已通过，最终依据是当前六包和 Player。
4. Localization 间接解析 Addressables 不改变 YooAsset 唯一主资源系统约束。
5. Entities 没有 Unity 6.5 + HybridCLR 的本项目实测证据，因此继续默认关闭。
6. Windows iOS 工程导出不能宣称为 Xcode 签名构建或设备通过。
7. Android 模拟器、静态 APK 检查和其他平台性能数据不能替代物理设备证据。
