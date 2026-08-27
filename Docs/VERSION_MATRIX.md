# 版本与兼容性矩阵

核验日期：2026-08-27

编辑器基线：Unity `6000.5.10f1`

矩阵状态：阶段 0 进行中

## 状态定义

| 状态 | 含义 |
|---|---|
| 已验证 | 已在当前仓库或本机执行相应检查并保存结果 |
| 部分验证 | 一部分门禁已有当前仓库运行证据，其余明确列出的门禁仍未完成 |
| 官方确认 | 已从对应版本的官方资料确认，但尚未在当前项目完成全部运行验证 |
| 待实测 | 候选版本和官方来源已知，仍需在当前项目编译或构建 |
| 待核验 | 版本、来源或兼容信息尚未完整确认，禁止接入 |
| 受阻塞 | 缺少授权资产、平台环境或其他不可伪造的前置条件 |

## 工具与编辑器

| 组件 | 锁定/候选版本 | 当前状态 | 已确认事实 | 后续门禁 | 官方来源 |
|---|---:|---|---|---|---|
| Unity CLI | `1.0.0-beta.5` | 已验证 | 本机 `unity --version` 返回该版本；官方仍标记为实验性 | 自动化脚本使用本机 `--help` 与结构化输出；升级单独评估 | [Unity CLI 文档](https://docs.unity.com/en-us/unity-cli) |
| Unity Editor | `6000.5.10f1` | 已验证 | 本机安装路径和版本由 Unity CLI 列表确认 | 创建项目、Editor 编译、三平台基础构建 | [Unity 6000.5.10f1](https://unity.com/releases/editor/whats-new/6000.5.10f1) |
| Universal 2D 模板 | `6.1.5` | 已验证 | 本机模板状态为 READY；已创建项目并完成首次导入 | 仅作为种子；最终版本以项目 manifest/lock 为准 | Unity Editor 随附模板 |
| Unity Pipeline package | `0.5.0-exp.1` 候选 | 官方确认 | 控制运行中 Editor 时才需要，非创建项目的前置；服务仅监听本机回环地址 | 项目建立且 Git 干净后单独安装、编译并验证连接；不得假设所有写操作都可撤销 | [Unity Pipeline 0.5 手册](https://docs.unity3d.com/Packages/com.unity.pipeline@0.5/manual/index.html) |

## 本机平台能力

| 平台 | 模块状态 | 阶段 0 目标 | 当前状态 |
|---|---|---|---|
| Windows | 已安装 | IL2CPP Player 构建与启动冒烟 | 待实测 |
| Android | 已安装 Editor 模块、SDK/NDK、OpenJDK | IL2CPP 构建与设备冒烟 | 待实测 |
| WebGL | 已安装 | 构建与浏览器冒烟 | 待实测 |
| iOS | 本机未安装，且最终签名/设备验证需要 macOS/Xcode | 在 macOS 执行环境完成最终构建与设备冒烟 | 受阻塞 |

## Unity 官方包

下表以当前项目的 `Packages/manifest.json` 和 `Packages/packages-lock.json` 为事实源。模板原始元数据曾给出较旧的 Input System/2D Animation 版本，并错误请求 URP `17.6.0`；首次解析后已按 Unity 6000.5 官方版本修正和锁定。

| 包 | 模板实际版本 | 指南候选版本 | 当前状态 | 风险/动作 |
|---|---:|---:|---|---|
| `com.unity.render-pipelines.universal` | `17.5.0` | 随 Unity 6.5 锁定 | 已验证 | 6000.5 官方 core package 版本；manifest/lock 已一致，URP 2D 首次编译通过 |
| `com.unity.inputsystem` | `1.20.0` | `1.20.0` | 已验证 | manifest/lock 均为 depth 0，首次编译通过 |
| `com.unity.2d.animation` | `15.1.0` | `15.1.0` | 已验证 | manifest/lock 均为 depth 0，首次编译通过 |
| `com.unity.test-framework` | `1.7.0` | 随 Unity 6.5 锁定 | 已验证 | EditMode runner 退出 0；唯一用例来自 Addressables 文档程序集，当前尚无项目自有测试，不能据此声明业务覆盖 |
| `com.unity.ugui` | `2.5.0` | 随 Unity 6.5 锁定 | 已验证 | 作为内置包解析，首次编译通过 |
| `com.unity.cinemachine` | `3.1.7` | `3.1.7` | 已验证 | 已显式加入 manifest，lock 为 depth 0，编译通过 |
| `com.unity.localization` | `1.5.12` | `1.5.12` | 已验证 | 已显式加入 manifest，lock 为 depth 0，编译通过；Addressables `2.9.1` 仅为间接实现依赖 |
| `com.unity.burst` | `1.8.30` | `1.8.30` | 已验证 | 已从间接依赖提升为顶层显式锁定并编译通过；不得进入 HotUpdate |
| `com.unity.entities` | 默认不安装 | 未精确指定 | 待核验 | 只有阶段 8 获得授权后才能选版和接入 |

## 第三方开源依赖

| 组件 | 指南候选版本 | 当前状态 | 必须完成的验证 | 官方来源 |
|---|---:|---|---|---|
| HybridCLR | `8.14.1` | 部分验证 | 官方 Git tag 已锁定；Installer 已在 Unity `6000.5.10f1` 成功安装本地 il2cpp_plus，设置文件为 `8.14.1`，六个 HotUpdate asmdef 已配置。仍须逐目标执行 Generate/All、补充元数据和真实 IL2CPP 冒烟 | [官方发布记录](https://github.com/focus-creative-games/hybridclr_unity/blob/main/RELEASELOG.md#8141) |
| YooAsset | `2.3.19` | 部分验证 | 官方 Git tag/commit 已锁定并通过 Editor 编译；其声明的 SBP `1.21.25` 与项目已解析的 SBP `2.6.1` 共存。仍须验证 Built-in/SBP、URP 2D 与三平台资源构建 | [官方 2.3.19 发布](https://github.com/tuyoogame/YooAsset/releases/tag/2.3.19) |
| UniTask | `2.5.11` | 部分验证 | 官方 Git tag/commit 已锁定并通过 Editor 编译；仍须覆盖生命周期取消、WebGL 约束和 IL2CPP 冒烟 | [官方 2.5.11 发布](https://github.com/Cysharp/UniTask/releases/tag/2.5.11) |
| Luban | `4.11.0` | 已验证 | 官方发布物及 7-Zip 解压器均固定 URL、大小与 SHA-256；Windows 空缓存下载、版本帮助、真实 XML/JSON 生成、外键/范围负向校验和双生成 12 文件一致性已通过。Unity Runtime 固定 `1.2.0`，运行时加载仍随阶段 4 验证 | [官方 v4.11.0 发布](https://github.com/focus-creative-games/luban/releases/tag/v4.11.0) |
| MessagePack-CSharp | `3.1.7` | 部分验证 | NuGetForUnity `4.5.0` 清洁恢复通过；UnityClient Git tag 已锁定；源生成 Resolver、普通 DTO 与 Unity `Vector3` 在 Editor 中真实往返通过，禁止 Typeless。IL2CPP 裁剪路径仍须验证 | [官方 v3.1.7 发布](https://github.com/MessagePack-CSharp/MessagePack-CSharp/releases/tag/v3.1.7) |

## 授权资产

| 组件 | 指南候选版本 | 当前状态 | 解除阻塞条件 |
|---|---:|---|---|
| DOTween Pro / Core | Pro `1.0.430` / Core `1.3.030` | 受阻塞 | 用户提供合法资产并确认导入版本、许可归属和 Setup 结果 |
| A* Pathfinding Project Pro | `5.4.6` | 受阻塞 | 用户提供合法资产并确认导入版本与许可；未提供时只实现无插件依赖的接口和备选实现 |

## 已识别的版本风险

1. Unity CLI 是实验性工具，命令和文档可能变化；CI 必须固定已验证版本或在入口处校验版本。
2. Universal 2D 模板的 Input System 与 2D Animation 版本和指南候选值不同，必须以 Unity 6000.5 registry 与实际编译结果决策。
3. iOS 最终构建不能在当前 Windows 主机完成，不得将 Windows 上的代码检查宣称为 iOS 构建通过。
4. 任何 Git 依赖必须固定 tag 或 commit，不允许使用 `main`、`master` 或 `latest`。
5. HybridCLR、YooAsset、Luban 和序列化组合必须经过真实 IL2CPP 构建；仅在 Editor 编译成功不构成兼容性通过。
6. HybridCLR 只对 Unity `6000.5.x` 系列给出支持声明，未单独认证当前完整补丁号；`8.14.1 + 6000.5.10f1` 在本机 Player 冒烟前只能标记为“官方系列支持”。
7. HybridCLR 官方未给出 Unity 6.5 对应 Entities core package 的精确共存认证；Entities 必须保持关闭，不能从 Unity 系列支持推导 DOTS 组合已通过。
8. Localization `1.5.12` 会解析 Addressables `2.9.1` 作为间接实现依赖；允许该依赖存在，但业务资源、热更新内容和版本管线不得直接使用 Addressables，YooAsset 仍是唯一主资源系统。
9. YooAsset `2.3.19` 官方支持表未明确列出 Unity 6.5；版本存在不等于组合兼容，必须以当前项目的资源构建和 Player 冒烟为准。

## 阶段 0 验证记录

| 编号 | 验证项 | 结果 | 证据/说明 |
|---:|---|---|---|
| 0-01 | Unity CLI 可执行及版本 | 通过 | `unity --version` → `1.0.0-beta.5` |
| 0-02 | Unity Editor 精确版本 | 通过 | `unity editors --installed --format json` → `6000.5.10f1` |
| 0-03 | Universal 2D 模板可用 | 通过 | `unity templates list --editor 6000.5.10f1 --installed --format json` → `com.unity.template.universal-2d` `6.1.5`，状态 READY |
| 0-04 | Windows/Android/WebGL 模块存在 | 通过 | Unity CLI 已安装 Editor 列表返回对应模块 |
| 0-05 | 创建最小项目并完成首次导入 | 通过 | Universal 2D 种子由 CLI 创建并安全迁入当前仓库 |
| 0-06 | 包清单与锁文件固定 | 通过 | `Packages/manifest.json` 与 `Packages/packages-lock.json` 已生成；所有顶层直接依赖版本一致 |
| 0-07 | Editor 首次编译 | 通过 | `unity run` 无界面执行退出 0；未发现 C# 编译失败或致命错误 |
| 0-08 | 开源依赖兼容性 | 部分完成 | 六个 Git/工具依赖均已固定精确 tag 或版本；Editor 编译、HybridCLR Installer、NuGet 清洁恢复、MessagePack 源生成和 Luban 确定性生成已有实测，目标平台 IL2CPP 仍待执行 |
| 0-09 | 授权资产编译 | 阻塞 | 已审计项目、Unity 资产缓存和常用本机目录，未找到可合法接入的 DOTween Pro/Core 与 A* Pro；须由用户提供授权资产 |
| 0-10 | 多平台基础构建 | 未执行 | 先 Windows，随后 Android、WebGL；iOS 需 macOS |
| 0-11 | Unity 官方包解析与编译 | 通过 | URP `17.5.0`、Input `1.20.0`、2D Animation `15.1.0`、Cinemachine `3.1.7`、Localization `1.5.12`、Burst `1.8.30` 均已锁定并编译 |
| 0-12 | EditMode 测试运行器 | 通过但无项目覆盖 | 命令退出 0，报告 1 个 Addressables 文档用例通过；阶段 1 必须加入项目自有测试后重新验证 |
| 0-13 | 依赖锁与 NuGet 清洁恢复 | 通过 | 自动门禁验证所有精确 Git URL、lock hash/depth/source、官方包版本和 MessagePack NuGet 版本；移走本地缓存后的重新恢复通过 |
| 0-14 | HybridCLR Installer | 通过 | Unity 批处理执行官方 Installer 成功；本地工具链版本记录为 `8.14.1`，官方 `6000.5.x-8.14.0` il2cpp/libil2cpp 分支按安装器清单落盘 |
| 0-15 | MessagePack 源生成与 Unity 扩展 | 通过（Editor） | 自定义 Generated Resolver 已生成；显式 Key DTO 和 `Vector3` 使用 UntrustedData 安全选项真实序列化往返，日志输出 `[FRAMEWORK_MESSAGEPACK_READY]` |
| 0-16 | Luban 下载、校验与确定性生成 | 通过（Windows） | `4.11.0+c9f282c...` 帮助输出、8 个 C#、3 个二进制和配置包清单生成通过；负向校验退出 1；生成头中文化并清除行尾空白后的双生成总指纹 `87ec12ba127c3eb3ced24ffc23cd2ddf3111a2382eba5d5a116ba2b3b988c79a` |
