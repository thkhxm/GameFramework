# DOTween Pro 本机自动供给与 AOT 边界

## 1. 公开仓库边界

DOTween Pro 是按席位授权的 Unity Asset Store Extension Asset。每位使用该资产的开发者都必须
持有有效席位。公开仓库只保存版本、哈希、验证和供给工具、AOT 接口与适配器模板，不保存或
重新分发 DOTween Pro、其附带的 DOTween Core、DemiLib、编辑器工具、源码、DLL、Setup 设置或
本机激活文件。

冻结版本为：

- DOTween Pro `1.0.430`；
- DOTween Core `1.3.030`；
- Unity Asset Store product id `32416`；
- Unity `6000.5.10f1`。

官方来源：

- [DOTween Pro](https://dotween.demigiant.com/pro.php)
- [DOTween 下载与版本记录](https://dotween.demigiant.com/download.php)
- [DOTween 许可](https://dotween.demigiant.com/license.php)
- [Unity Asset Store 页面](https://assetstore.unity.com/packages/tools/visual-scripting/dotween-pro-32416)

## 2. 每台持证开发机只执行一次

以下步骤用于建立本机配置包，不需要在以后每个新项目中重复：

1. 在 Unity Package Manager 的 `My Assets` 中下载并导入完整 DOTween Pro `1.0.430`。
2. 在执行 Setup 前，用 Asset Store 原始 `.unitypackage` 完成精确身份预检：

```powershell
pwsh -NoProfile -File Tools/Validation/Test-DOTweenProLocalPackage.ps1 `
  -UnityPackagePath '<DOTween Pro.unitypackage 的绝对路径>'
```

3. 按官方说明关闭并重新打开 Unity，运行
   `Tools > Demigiant > DOTween Utility Panel > Setup DOTween...`。这一步必须使用官方 UI；工具不会
   调用未公开的 Setup API，也不会绕过许可或自动购买、下载资产。
4. Setup 完成后，从项目根目录捕获一次本机配置包：

```powershell
pwsh -NoProfile -File Tools/DOTween/Capture-DOTweenProConfiguredPackage.ps1
```

默认输出位于项目外：

```text
%LOCALAPPDATA%/TGF.Game.Framework/LicensedAssets/DOTweenPro/1.0.430/
  DOTweenPro-1.0.430-Unity-6000.5.10f1-configured.unitypackage
  DOTweenPro-1.0.430-Unity-6000.5.10f1-configured.unitypackage.receipt.json
```

捕获器要求 Core、Pro、Editor DLL 哈希精确匹配，要求 `DOTweenSettings.asset` 已生成、官方
`DOTweenSetupRequired()` 返回 false，且 UpgradeManager 已被官方 Setup 移除。输出和回执必须放在
项目外，不得提交、上传到公共制品库或共享给没有对应席位的人。更换电脑、Unity 精确版本或
DOTween 版本后，需要在该持证电脑重新执行本节。

## 3. 新项目自动供给

Unity Editor 中的正式入口为：

```text
TGF Framework/项目初始化/DOTween Pro/自动供给并验证
```

默认配置包不存在时，使用“选择配置包并自动供给”。菜单在当前 Editor 内完成导入和激活，并在脚本
重编译后自动验证，不会为同一项目启动第二个 Unity。CLI 与 CI 继续使用以下脚本入口。

完成一次本机捕获后，标准 HybridCLR 和 Player 构建入口会先自动供给 DOTween：

```powershell
pwsh -NoProfile -File Tools/HybridCLR/Invoke-GenerateAll.ps1 -Target Windows

pwsh -NoProfile -File Tools/Build/Invoke-FrameworkBuild.ps1 `
  -ProfileId development-windows `
  -PackageVersion local-validation
```

也可以单独运行供给门：

```powershell
pwsh -NoProfile -File Tools/DOTween/Invoke-DOTweenProProvisioning.ps1
```

配置包解析优先级为：显式 `-ConfiguredPackagePath`（构建入口使用
`-DOTweenProConfiguredPackagePath`）、环境变量 `TGF_DOTWEEN_PRO_CONFIGURED_PACKAGE`、上述默认
本机路径。脚本逐字节校验配置包和回执，然后：

1. 仅在项目没有 Demigiant 安装时静默导入配置包；不完整或混合安装直接失败。
2. 在被 Git 忽略的 `Assets/TGFLocalLicensed/DOTween` 生成同程序集 partial 适配器、asmref 和激活回执。
3. 在被 Git 忽略的 `Assets/csc.rsp` 写入本机
   `TGF_DOTWEEN_LICENSED_VALIDATED`；不修改已跟踪的 `ProjectSettings.asset`。
4. 复核版本、DLL、Setup 状态、模板摘要、程序集装配和实际工厂类型。

成功必须包含 `[FRAMEWORK_DOTWEEN_PROVISIONING_READY]`；缺少配置包、回执漂移、版本不符、Setup
未完成或本机实现没有进入 Presentation AOT 程序集都会 fail closed。公共无资产检出仍可编译和
测试 `BuiltInPresentationTweenService`，但标准 Generate All 和 Player 构建不会把该回退实现冒充
DOTween 交付。

## 4. Player AOT 与业务 HotUpdate 边界

DOTween 供应商 DLL 随 Player 进入 AOT，但业务代码可以位于 HybridCLR HotUpdate：

- 本机适配器只引用 `DG.Tweening` Core API，提供完成、取消、同 owner 替换、释放和异常清理语义；
- DOTween Core/Pro DLL 随 IL2CPP Player 进入 AOT 裁剪与链接，不列入 HybridCLR HotUpdate 清单；
- 每次 Generate All 结束前都要求裁剪目录中的 `DOTween.dll`、`DOTweenPro.dll` 和
  `TGF.Game.Presentation.AOT.dll` 三者存在且非空，任一缺失即构建失败；
- HotUpdate 仍使用受控的 `TGF.Game.HotUpdate.*` 程序集；业务可直接引用 DOTween、
  `UniTask.DOTween` 或运行时 Pro 模块，也可使用 `IPresentationTweenService` 统一常见生命周期；
- `DemiLib` 等 Editor/供应商内部程序集仍禁止进入 HotUpdate；所有 Tween 都必须绑定 owner，并覆盖取消、
  替换、完成和释放，禁止驱动权威玩法、网络或存档状态；
- CodePackage 不发布 DOTween、DemiLib、`UniTask.DOTween`、`TGF.Game.Presentation.AOT` 或承载本机
  商业实现的 `Assembly-CSharp-firstpass` 补充元数据；
- 授权 Player 收到 `-framework-smoke` 且表现层绑定成功后，通过当前表现服务执行一次 0.1 秒的
  Tween，核对终值并释放本次 owner。5 秒内未完成会触发冒烟失败。真实 Player 第一次完成 DOTween
  Tween 时由适配器写入唯一的 `[FRAMEWORK_DOTWEEN_AOT_READY]`，Windows smoke 在 BuildManifest
  身份之后、`FRAMEWORK_SMOKE_FULL_READY` 之前验证该标记。

不要手工修改 HybridCLR 生成目录、HotUpdate 清单、配置包回执、asmref 或本机激活文件。适配器
模板变化时，下一次标准供给会重新生成本机文件并再次验证。

## 5. 已证明范围与剩余门禁

本机包身份预检证明原始包、AssetOrigin、357 个安装文件和公开 Git 防泄漏边界。自动供给门进一步
证明官方 Setup 状态、配置包/回执、AOT partial 装配和工厂选择。Windows 目标还必须同时具备：

- `Invoke-GenerateAll.ps1` 成功；
- 裁剪后目录存在 `DOTween.dll`、`DOTweenPro.dll` 和 `TGF.Game.Presentation.AOT.dll`；
- HotUpdate 对 DOTween 的引用能够由 Player AOT 供应商程序集解析，且 CodePackage 不复制供应商 DLL；
- Stage3/Stage4 生命周期测试通过；
- Windows IL2CPP Player 构建成功，并以 `-RequireDotweenAot` 完成真实 smoke。

Windows 证据不能替代 Android 物理设备、WebGL 浏览器或 macOS/Xcode/iOS 设备验收。四目标全部
完成前，版本矩阵必须继续准确记录其他平台的剩余门禁。
