# DOTween Pro 本机安装与预检

## 1. 公开仓库边界

DOTween Pro 是按席位授权的 Unity Asset Store Extension Asset。每位参与本项目并使用该资产的
开发者都必须持有有效席位。公开仓库只保存版本、哈希、验证脚本和接入合同，不保存或重新分发
DOTween Pro、其附带的 DOTween Core、DemiLib、编辑器工具、源码、DLL 或 Unity 元数据。

冻结版本为：

- DOTween Pro `1.0.430`；
- DOTween Core `1.3.030`；
- Unity Asset Store product id `32416`。

官方来源：

- [DOTween Pro](https://dotween.demigiant.com/pro.php)
- [DOTween 下载与版本记录](https://dotween.demigiant.com/download.php)
- [DOTween 许可](https://dotween.demigiant.com/license.php)
- [Unity Asset Store 页面](https://assetstore.unity.com/packages/tools/visual-scripting/dotween-pro-32416)

## 2. 合法开发者本机安装

1. 在 Unity Package Manager 的 `My Assets` 中下载并导入完整 DOTween Pro `1.0.430`。
2. 保持供应商原始安装根 `Assets/Plugins/Demigiant`；该目录及根 `.meta` 已被 Git 精确忽略。
3. 按官方说明关闭并重新打开 Unity，再运行
   `Tools > Demigiant > DOTween Utility Panel > Setup DOTween...`。
4. 不得把 Setup 写入的 `DOTWEEN`、UniTask 桥接所需的
   `UNITASK_DOTWEEN_SUPPORT` 或项目最终门禁
   `TGF_DOTWEEN_LICENSED_VALIDATED` 提交到公开分支。
5. 同时传入 Asset Store 下载的原始包，执行本机包身份预检：

```powershell
pwsh -NoProfile -File Tools/Validation/Test-DOTweenProLocalPackage.ps1 `
  -UnityPackagePath '<DOTween Pro.unitypackage 的绝对路径>'
```

`-UnityPackagePath` 是强制参数；只检查已导入 DLL 而不验证完整原包不构成成功。预检成功必须
恰好包含 `[FRAMEWORK_DOTWEEN_LOCAL_PACKAGE_READY]`。锁定清单位于
`Tools/Validation/DOTweenProLocalPackage.lock.json`。

## 3. 预检证明范围

本机预检验证：

- 强制传入的原始 `.unitypackage` 的长度和 SHA-256；
- Pro AssetOrigin 的 product id、upload id 和 `1.0.430` 包版本；
- 完整原包、Core DLL 与冻结 SHA-256 对应 Core `1.3.030`；
- 安装根 `.meta` 及安装树全部 357 个文件的精确路径、长度和 SHA-256；
- 安装树中普通文件与 `.meta` 一一闭合，且没有清单外文件；
- 付费目录未被 Git 跟踪且受到精确忽略；
- Git index 中的公开 `ProjectSettings.asset` 不包含三个授权资产符号。本机 Setup 对工作副本的
  合法修改不会被误判，但仍不得暂存或提交到公开分支。

该结果只证明“合法包身份可在本机复核”。它不证明 DOTween Utility Panel Setup 已完成，不证明
asmdef 或 TextMeshPro 模块配置，不证明商业适配器的生命周期语义，也不替代 Windows、Android、
WebGL、iOS 四目标平台编译、Player 冒烟和最终完整质量门。

## 4. 商业适配器门禁

公开仓库继续使用 `BuiltInPresentationTweenService`。只有在具备完整授权的私有交付边界内完成
官方 Setup、程序集引用、模块配置、商业适配器实现、取消与 owner 生命周期测试，以及四目标
平台验证后，才能单独评审 `TGF_DOTWEEN_LICENSED_VALIDATED`。不得根据文件存在、反射探测或
本机包预检自动开启该符号。
