# 阶段 0 验证记录

核验日期：2026-08-27

> 本文记录的是当时使用 Unity CLI `1.0.0-beta.5` 取得的历史证据，不代表继续兼容该版本；当前正式
> 工具基线仅为 `1.0.0-beta.6`，以 `Docs/VERSION_MATRIX.md` 和实际脚本门禁为准。

## 1. 验证范围

本记录证明阶段 0 已经启动，并完成 Unity 工具链、Universal 2D 项目种子、官方包解析、全部开源依赖锁定以及 Editor 路径的首轮验证。它不代表完整阶段 0 已通过；YooAsset 双构建管线、HybridCLR Generate/All、真实 IL2CPP Player 和目标平台 Player 仍需后续实测。

## 2. 环境事实

| 项目 | 结果 |
|---|---|
| 操作系统 | Windows |
| Unity CLI | `1.0.0-beta.5` |
| Unity Editor | `6000.5.10f1 (3bd4f66ad299)` |
| 项目模板 | `com.unity.template.universal-2d`，模板版本 `6.1.5` |
| 已安装目标模块 | Windows、Android、WebGL |
| Git LFS | `3.6.0`，已为当前仓库初始化 |

## 3. 已执行验证

### 3.1 项目创建与迁移

Unity CLI 在仓库旁创建全新的 Universal 2D 种子项目，成功退出后只将 `Assets`、`Packages`、`ProjectSettings` 和 `.vsconfig` 迁入现有文档仓库。没有在非空仓库上直接运行创建命令。种子完成迁移后已从 Unity 项目列表移除并移到系统回收站。

结果：通过。

### 3.2 包版本解析

模板原始声明与稳定编辑器解析结果存在差异。当前项目最终显式锁定：

| 包 | 锁定版本 | 结果 |
|---|---:|---|
| URP | `17.5.0` | manifest/lock 一致 |
| Input System | `1.20.0` | manifest/lock 一致 |
| 2D Animation | `15.1.0` | manifest/lock 一致 |
| Cinemachine | `3.1.7` | manifest/lock 一致 |
| Localization | `1.5.12` | manifest/lock 一致 |
| Burst | `1.8.30` | manifest/lock 一致 |

Localization 间接解析 Addressables `2.9.1`。该包只作为 Localization 的实现依赖存在；业务不得将其作为第二套资源主线。

结果：通过。

### 3.3 Editor 首次编译

通过 Unity CLI 以无界面批处理方式打开当前项目并等待 Editor 正常退出。命令退出码为 `0`，独立日志以 `Exiting batchmode successfully` 结束，未发现 `error CS`、脚本编译失败、未处理异常或致命错误。

结果：通过。

### 3.4 官方包追加编译

显式加入 Cinemachine、Localization 和 Burst，并将 URP 从模板错误声明 `17.6.0` 修正为 Unity 6000.5 官方内置版本 `17.5.0` 后，再次执行无界面编译。命令退出码为 `0`，所有目标包在 lock 中为 depth `0`。

结果：通过。

### 3.5 EditMode 测试运行器

Unity CLI 的 EditMode 测试命令退出码为 `0`，NUnit 报告结果为 Passed。报告中的唯一用例是 Addressables 文档程序集提供的 `RequiredTest`，当前项目尚未添加自有测试。该结果只证明测试运行器和已解析官方包可以启动，不证明任何框架行为已被覆盖。

结果：运行器通过，测试覆盖尚未建立。

### 3.6 精确依赖锁与清洁恢复

开源依赖已固定到官方 Git tag 或工具版本，自动门禁同时核对 manifest URL、lock source/depth/hash、NuGet 包版本和 Unity 官方包版本。NuGetForUnity 的本地包目录被安全移出后，从精确 `packages.config` 重新恢复 MessagePack `3.1.7` 及其依赖成功。

结果：通过。

### 3.7 HybridCLR Installer

Unity 批处理调用项目内 Installer 适配器成功。`ProjectSettings/HybridCLRSettings.asset` 记录 HybridCLR `8.14.1`，安装器按官方清单取得 Unity `6000.5.x-8.14.0` 的 il2cpp_plus/libil2cpp 分支。六个受控 HotUpdate asmdef 已写入热更新清单，Entities AOT 未进入清单。

结果：安装与配置通过；Generate/All 和 IL2CPP 加载仍待阶段 3 实测。

### 3.8 MessagePack 源生成

NuGetForUnity `4.5.0` 与 MessagePack UnityClient `3.1.7` 已编译。自定义 Generated Resolver、显式整数 Key DTO 和 Unity `Vector3` 使用 UntrustedData 安全选项完成真实序列化往返，日志输出 `[FRAMEWORK_MESSAGEPACK_READY]`。

结果：Editor 路径通过；IL2CPP 裁剪路径仍待 Player 冒烟。

### 3.9 Luban 确定性生成

Luban `4.11.0`、官方发布归档、7-Zip 解压器、大小和 SHA-256 均已固定。Windows 空缓存下载与解压、版本帮助、真实 XML/JSON schema、8 个 C#、3 个二进制和配置清单生成均通过。不存在的外键和越界数值会以退出码 `1` 拒绝；生成头中文化并清除行尾空白后的两轮 12 文件输出一致，总指纹为 `87ec12ba127c3eb3ced24ffc23cd2ddf3111a2382eba5d5a116ba2b3b988c79a`。

结果：Windows 工具链通过；macOS/Linux 固定资产待对应 CI 主机实跑。

### 3.10 阶段 1 回归基线

在同一依赖组合上生成 Bootstrap/Launcher、25 个 asmdef 和项目设置后，Unity EditMode `45/45`、PlayMode `1/1`、`[FRAMEWORK_SMOKE_READY]` 以及 ARCH001–ARCH008 真实扫描全部通过。这证明当前 Editor 编译基线已由项目自有测试覆盖。

结果：通过。

## 4. 当前项目设置证据

模板已提供下列指南基线：

- Asset Serialization：Force Text。
- Version Control Mode：Visible Meta Files。
- Color Space：Linear。
- Incremental GC：开启。
- Active Input Handling：Input System Package。
- Android Scripting Backend：IL2CPP。

Standalone IL2CPP、Managed Stripping Level、产品标识和各 Build Profile 尚未完成，因此不能宣称目标平台构建已通过。

## 5. 未完成门禁

1. 执行 HybridCLR `8.14.1` Generate/All、补充元数据和真实 IL2CPP 启动冒烟。
2. 实测 YooAsset `2.3.19` 的 Editor、Builtin/SBP、Windows、Android 和 WebGL 资源构建。
3. 在 IL2CPP Player 中复验 UniTask 生命周期取消、Luban Runtime 与 MessagePack 源生成/Resolver。
4. 用户提供合法 DOTween Pro 和 A* Pathfinding Project Pro 资产后验证指定版本。
5. 完成 Windows、Android、WebGL 基础 Player 构建；在 macOS/Xcode 环境完成 iOS 验证。
6. 阶段 1 添加真实 EditMode/PlayMode 测试和架构依赖负向测试。

在上述门禁完成前，`Docs/VERSION_MATRIX.md` 必须保持“阶段 0 进行中”。
