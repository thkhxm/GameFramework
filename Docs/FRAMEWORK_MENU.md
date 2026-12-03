# TGF Framework 正式菜单开发指南

## 1. 文档目的

`TGF Framework` 是框架使用者在 Unity Editor 内执行正式初始化、生成和构建操作的唯一菜单。
旧的 `TGF/阶段...` 菜单已移除；阶段类继续保留可复用实现，但不再直接暴露菜单。

主入口：

```text
TGF Framework/打开框架控制台
```

框架控制台把正式操作与验证、Demo、性能证据分区展示，避免把测试门禁误当作生产入口。

## 2. 菜单结构

```text
TGF Framework
├─ 打开框架控制台
├─ 项目初始化
│  ├─ 安装或修复 MessagePack
│  ├─ 安装或修复 HybridCLR
│  ├─ DOTween Pro
│  │  ├─ 自动供给并验证
│  │  ├─ 选择配置包并自动供给
│  │  └─ 捕获已 Setup 的本机配置包
│  ├─ 生成项目骨架与基础场景
│  └─ 生成 Build Profiles
├─ 代码与数据生成
│  ├─ 生成强类型资源 ID
│  ├─ 生成本地化语言表
│  ├─ 生成 Luban 代码与数据
│  ├─ 生成并同步 TGF 网络协议
│  ├─ 生成表现层资产
│  └─ 生成 YooAsset 六包设置
├─ 资源构建
│  └─ 打开资源构建面板
├─ 应用构建
│  ├─ 打开应用构建面板
│  └─ HybridCLR Generate All/{Windows,Android,iOS,WebGL}
├─ 验证与诊断
│  ├─ 运行框架完整预检
│  └─ 各模块定向验证
└─ 示例与性能
   ├─ 构建代码热更演示
   ├─ 运行一万对象基准
   └─ 导入 Player 性能证据
```

资源版本、目标平台、Build Profile 和符号选项统一在框架控制台中选择，不为每种组合创建大量菜单。

## 3. 代码职责

| 文件 | 唯一职责 |
| --- | --- |
| `Assets/Game/Editor/FrameworkTools/FrameworkMenuPaths.cs` | 菜单路径唯一事实源 |
| `Assets/Game/Editor/FrameworkTools/FrameworkMenuCommands.cs` | 唯一允许声明 `MenuItem` 的类型；无参数入口 |
| `Assets/Game/Editor/FrameworkTools/FrameworkControlCenterWindow.cs` | UI Toolkit 控制台和参数输入 |
| `Assets/Game/Editor/FrameworkTools/FrameworkFormalOperations.cs` | 跨步骤正式编排、环境预检与安全脚本调用 |
| `Assets/Game/Editor/Stage*/` | 阶段实现；不得再次声明框架菜单 |

新增菜单时必须同时：

1. 在 `FrameworkMenuPaths` 增加常量并加入 `All`；
2. 在 `FrameworkMenuCommands` 增加唯一 `MenuItem`；
3. 参数化操作在控制台增加字段和按钮；
4. 复用已有阶段方法或正式脚本，不复制较弱实现；
5. 更新本文件和 `FrameworkMenuContractTests` 的数量或契约；
6. 完成 Editor 编译及定向 EditMode 测试。

## 4. 正式入口映射

| 正式能力 | Editor 编排 | 自动化入口 |
| --- | --- | --- |
| DOTween Pro 自动供给 | `DotweenProProvisioner.ProvisionConfiguredPackage` | `Tools/DOTween/Invoke-DOTweenProProvisioning.ps1` |
| HybridCLR Generate All | `Stage3HybridClrGate.GenerateAll` | `Tools/HybridCLR/Invoke-GenerateAll.ps1` |
| YooAsset 六包构建 | `Stage3YooAssetBuildGate` | `Tools/YooAsset/Invoke-BuildPackages.ps1` |
| Player 正式构建 | `FrameworkFormalOperations.BuildPlayer` | `Tools/Build/Invoke-FrameworkBuild.ps1` |
| Luban 生成 | 受控 `pwsh` 子进程 | `Tools/Luban/Scripts/Invoke-Luban.ps1` |
| TGF 协议同步 | 受控 `pwsh` 子进程 | `Tools/TGF/Sync-TGFUnityProtocol.ps1` |

菜单和 CLI 必须收敛到同一批生成器、构建器与验证器。不得为了菜单可用而跳过版本、摘要、授权资产、
HybridCLR AOT、YooAsset 包闭包或 BuildManifest 相容性检查。

## 5. DOTween Pro 正式流程

`项目初始化/DOTween Pro/自动供给并验证` 使用默认配置包：

```text
%LOCALAPPDATA%/TGF.Game.Framework/LicensedAssets/DOTweenPro/1.0.430/
  DOTweenPro-1.0.430-Unity-6000.5.10f1-configured.unitypackage
```

菜单会依次完成：

1. 验证项目外配置包及 `.receipt.json` 的版本、长度和 SHA-256；
2. 仅在本机没有 Demigiant 安装时静默导入；不完整或混合安装直接失败；
3. 保持已跟踪的 `ProjectSettings/ProjectSettings.asset` 字节不变；
4. 生成被 Git 忽略的 AOT partial、asmref、激活回执和 `Assets/csc.rsp`；
5. 请求脚本重编译，并在 Domain Reload 后自动验证实际工厂与版本。

菜单不会下载、购买、绕过官方 Setup 或重新分发 DOTween Pro。首次建立配置包仍须由持证开发者在
Demigiant Utility Panel 完成官方 Setup，随后使用“捕获已 Setup 的本机配置包”。

## 6. Player 正式构建

框架控制台的 Player 构建与 `Invoke-FrameworkBuild.ps1` 保持相同顺序：

```text
DOTween 本机状态预检
→ HybridCLR Generate All
→ 生成 BuildManifest
→ 生成 CodePackage 与六包 YooAsset SBP
→ 校验版本和摘要闭包
→ 清理当前 Profile 的 Builds 目标目录
→ IL2CPP Player 构建
```

Development Profile 默认可使用 `local-dev`。Release Profile 必须由进程环境提供真实
`TGF_RESOURCE_PRIMARY_URL` 和 `TGF_SERVER_ENDPOINT`；签名仍遵循现有环境变量门禁。菜单不会用占位
URL、模拟签名或降级构建替代缺失前提。

本机的产品热更验证可在应用构建面板选择 `Development-Windows-Host`。设置回环资源和服务端地址后，正式构建会同步导出可托管的六包目录。后续候选通过 `Invoke-FrameworkBuild.ps1 -ProfileId development-windows-host -ContentOnly` 生成。用法见 `BUILD.md`。

## 7. 进程与安全边界

- 已打开的项目不得通过菜单再执行会 `unity run` 同一项目的 PowerShell 包装器，否则可能触发项目锁。
- Unity 原生生成、导入和构建使用共享 C# 实现。
- 只有不启动第二个 Unity 的纯外部生成脚本允许由 `FrameworkFormalOperations` 调用 `pwsh`。
- 外部脚本路径必须位于项目内且由代码常量固定；成功后强制刷新 AssetDatabase。
- 长操作运行期间禁止 Play Mode、脚本编译或资产刷新并发进入。
- Player 构建清理只能发生在当前 Profile 对应的 `Builds/` 子目录。

## 8. 测试与验收

菜单契约测试：

```text
Assets/Game/Tests/EditMode/Stage9/FrameworkMenuContractTests.cs
```

它验证：

- 全部菜单路径唯一且位于 `TGF Framework/`；
- 项目内没有其他类型重新声明 `TGF` 菜单；
- 控制台包含六个必需分区和正式操作按钮；
- 正式脚本和本开发文档存在。

最小验证命令：

```powershell
unity run . --timeout 1800 --non-interactive --format json -- -nographics -accept-apiupdate
unity test . --mode EditMode --filter TGF.Game.Tests.EditMode.Stage9.FrameworkMenuContractTests `
  --timeout 1800 --non-interactive --format json
```

只有实际改动了 HybridCLR、YooAsset、Build Profile 或 Player 构建语义时，才追加对应的定向测试和目标
构建；普通菜单文案或布局变更不得自动扩大到项目全量测试。

## 9. 业务 Editor 菜单约束

- 业务代码默认不得声明 `MenuItem`，尤其不得为一次性资源生成、预览开关、固定账号自动点击、验收触发
  或现有框架构建入口的简单包装长期占用菜单栏。
- 一次性或可自动化操作应保留为无菜单的可复用 Editor 方法，并通过 Test Runner、Pipeline 或现有
  `TGF Framework` 控制台调用；验收行为必须进入自动化测试。
- 只有无法由现有入口替代且需要开发者反复手动执行的业务操作，才可在用户确认后增加菜单，并必须同时
  给出负责人、重复执行语义、覆盖提示、失败闭环、文档和定向测试。
- `FrameworkMenuContractTests` 会拒绝任何项目程序集在 `FrameworkMenuCommands` 之外声明
  `MenuItem`，防止一次性业务辅助项换一个菜单根后回流。
