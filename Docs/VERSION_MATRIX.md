# 版本与兼容性矩阵

核验日期：2026-08-27

编辑器基线：Unity `6000.5.10f1`

矩阵状态：阶段 0 进行中

## 状态定义

| 状态 | 含义 |
|---|---|
| 已验证 | 已在当前仓库或本机执行相应检查并保存结果 |
| 官方确认 | 已从对应版本的官方资料确认，但尚未在当前项目完成全部运行验证 |
| 待实测 | 候选版本和官方来源已知，仍需在当前项目编译或构建 |
| 待核验 | 版本、来源或兼容信息尚未完整确认，禁止接入 |
| 受阻塞 | 缺少授权资产、平台环境或其他不可伪造的前置条件 |

## 工具与编辑器

| 组件 | 锁定/候选版本 | 当前状态 | 已确认事实 | 后续门禁 | 官方来源 |
|---|---:|---|---|---|---|
| Unity CLI | `1.0.0-beta.5` | 已验证 | 本机 `unity --version` 返回该版本；官方仍标记为实验性 | 自动化脚本使用本机 `--help` 与结构化输出；升级单独评估 | [Unity CLI 文档](https://docs.unity.com/en-us/unity-cli) |
| Unity Editor | `6000.5.10f1` | 已验证 | 本机安装路径和版本由 Unity CLI 列表确认 | 创建项目、Editor 编译、三平台基础构建 | [Unity 6000.5.10f1](https://unity.com/releases/editor/whats-new/6000.5.10f1) |
| Universal 2D 模板 | `6.1.5` | 已验证 | 本机模板状态为 READY，已预配置 URP 2D Renderer | 用模板创建项目并确认首轮导入无错误 | Unity Editor 随附模板 |
| Unity Pipeline package | `0.5.0-exp.1` 候选 | 官方确认 | 控制运行中 Editor 时才需要，非创建项目的前置；服务仅监听本机回环地址 | 项目建立且 Git 干净后单独安装、编译并验证连接；不得假设所有写操作都可撤销 | [Unity Pipeline 0.5 手册](https://docs.unity3d.com/Packages/com.unity.pipeline@0.5/manual/index.html) |

## 本机平台能力

| 平台 | 模块状态 | 阶段 0 目标 | 当前状态 |
|---|---|---|---|
| Windows | 已安装 | IL2CPP Player 构建与启动冒烟 | 待实测 |
| Android | 已安装 Editor 模块、SDK/NDK、OpenJDK | IL2CPP 构建与设备冒烟 | 待实测 |
| WebGL | 已安装 | 构建与浏览器冒烟 | 待实测 |
| iOS | 本机未安装，且最终签名/设备验证需要 macOS/Xcode | 在 macOS 执行环境完成最终构建与设备冒烟 | 受阻塞 |

## Unity 官方包

下表先记录本机 Universal 2D 模板携带的真实版本。创建项目后，以 `Packages/manifest.json` 和 `Packages/packages-lock.json` 为最终事实源；指南中的建议版本不得在未解析和未编译前直接覆盖。

| 包 | 模板实际版本 | 指南候选版本 | 当前状态 | 风险/动作 |
|---|---:|---:|---|---|
| `com.unity.render-pipelines.universal` | `17.6.0` | 随 Unity 6.5 锁定 | 官方确认 | 创建项目后锁定并验证 2D Renderer |
| `com.unity.inputsystem` | `1.19.0` | `1.20.0` | 待实测 | 存在版本差异；先核验 6000.5 registry 可解析版本 |
| `com.unity.2d.animation` | `10.1.4` | `15.1.0` | 待核验 | 差异较大，禁止静默升级 |
| `com.unity.test-framework` | `1.4.5` | 随 Unity 6.5 锁定 | 官方确认 | 创建项目后运行空测试集和首个 EditMode 测试 |
| `com.unity.ugui` | `2.0.0` | 随 Unity 6.5 锁定 | 官方确认 | 验证 TMP 与 uGUI 编译 |
| `com.unity.cinemachine` | 模板未包含 | `3.1.7` | 待核验 | 从 Unity registry 确认可用版本后接入 |
| `com.unity.localization` | 模板未包含 | `1.5.12` | 待核验 | 从 Unity registry 确认可用版本后接入 |
| `com.unity.burst` | 模板未直接列出 | `1.8.30` | 待核验 | 阶段 7 前固定；不得进入 HotUpdate |
| `com.unity.entities` | 默认不安装 | 未精确指定 | 待核验 | 只有阶段 8 获得授权后才能选版和接入 |

## 第三方开源依赖

| 组件 | 指南候选版本 | 当前状态 | 必须完成的验证 | 官方来源 |
|---|---:|---|---|---|
| HybridCLR | `8.14.1` | 官方确认 | `8.14.0` 首次支持 Unity `6000.5.x`，但存在安装器分支选择问题；`8.14.1` 已修复。必须固定 `v8.14.1`，再验证安装、Generate/All、补充元数据和 Windows IL2CPP 冒烟 | [官方发布记录](https://github.com/focus-creative-games/hybridclr_unity/blob/main/RELEASELOG.md#8141) |
| YooAsset | `2.3.19` | 待核验 | 官方 tag、UPM 安装、Editor 模拟、Windows/Android/WebGL 资源构建 | [官方仓库](https://github.com/tuyoogame/YooAsset) |
| UniTask | `2.5.11` | 待核验 | 官方 tag、固定依赖、Unity 6.5 编译和 IL2CPP | [官方仓库](https://github.com/Cysharp/UniTask) |
| Luban | `4.11.0` | 待核验 | 官方 release、生成器运行时、样例 schema 生成和 CI 可重复性 | [官方仓库](https://github.com/focus-creative-games/luban) |
| MessagePack-CSharp | `3.1.7` | 待核验 | 官方 release、Unity/IL2CPP 源生成路径、禁止 Typeless/Contractless | [官方仓库](https://github.com/MessagePack-CSharp/MessagePack-CSharp) |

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

## 阶段 0 验证记录

| 编号 | 验证项 | 结果 | 证据/说明 |
|---:|---|---|---|
| 0-01 | Unity CLI 可执行及版本 | 通过 | `unity --version` → `1.0.0-beta.5` |
| 0-02 | Unity Editor 精确版本 | 通过 | `unity editors --installed --format json` → `6000.5.10f1` |
| 0-03 | Universal 2D 模板可用 | 通过 | `unity templates list --editor 6000.5.10f1 --installed --format json` → `com.unity.template.universal-2d` `6.1.5`，状态 READY |
| 0-04 | Windows/Android/WebGL 模块存在 | 通过 | Unity CLI 已安装 Editor 列表返回对应模块 |
| 0-05 | 创建最小项目并完成首次导入 | 未执行 | 下一步执行 |
| 0-06 | 包清单与锁文件固定 | 未执行 | 项目创建后执行 |
| 0-07 | Editor 首次编译 | 未执行 | 项目创建后执行 |
| 0-08 | 开源依赖兼容性 | 未执行 | 官方核验完成后逐项接入 |
| 0-09 | 授权资产编译 | 阻塞 | 尚未确认本地合法资产 |
| 0-10 | 多平台基础构建 | 未执行 | 先 Windows，随后 Android、WebGL；iOS 需 macOS |
