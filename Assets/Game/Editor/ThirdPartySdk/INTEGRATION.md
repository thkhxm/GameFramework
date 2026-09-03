# 第三方 SDK 共享文件集成建议

本目录不拥有现有 Build、Bootstrap、Contracts、Packages 或框架菜单文件。以下补丁由唯一集成负责人
落入共享文件；不得另建 Player 构建入口或菜单。

## 构建程序集与正式入口

1. 在 `Assets/Game/Editor/Build/TGF.Game.Build.Editor.asmdef` 的 `references` 增加
   `TGF.Game.SDK.Editor`。
2. 在 `FrameworkBuildCommand.Build` 完成 Build Profile 静态校验后、清理任何 `Builds/` 目标前调用：

   ```csharp
   var sdkWorkspace = SdkBuildIntegration.ValidateBeforeBuild(
       FrameworkBuildStaticValidator.GetBuildTarget(definition.Target));
   ```

   本目录的 `IPreprocessBuildWithReport` 仍会在所有 `BuildPipeline` 调用前重新验证，防止其他入口绕过；
   两次检查分别保护“清理前”与“实际构建前”的工作区状态。
3. `ValidatePreparedManifest` 必须把清单内 `sdkSelectionId`、`sdkGraphSha256`、
   `packagesManifestSha256`、`packagesLockSha256` 与 `sdkWorkspace` 逐项按 Ordinal 比较。
4. `FrameworkBuildReportDocument` 增加上述四个身份、SDK lock/catalog 摘要及 SDK audit 路径/摘要；
   报告路径改为 `Artifacts/BuildReports/<profile>/<selection>/<manifest-sha>/`，不得让同一 Profile
   覆盖另一选择的证据。

## BuildManifest 与 Profile

1. `BuildManifestDocument` 提升 schema，并增加 `sdkSelectionId`、`sdkGraphSha256`、
   `packagesManifestSha256`、`packagesLockSha256`、排序后的 capability/provider ID。
2. `FrameworkBuildManifestGenerator.Generate` 必须从同一次 `SdkWorkspaceSnapshot` 填充这些字段，
   再参与现有自摘要；Player 构建阶段只复核，不重生成清单。
3. `FrameworkBuildDefinition` 与 `FrameworkBuildProfileSettings` 增加 `DefaultSdkSelectionId`，六个现有
   Profile 均写 `sdk-none`。正式操作把用户选择解析成已经存在的 lock，并显式提供
   `TGF_SDK_LOCK_PATH`、`TGF_SDK_SELECTION_ID`、`TGF_SDK_GRAPH_SHA256`；不要把 SDK 能力编码成
   Scripting Define。

## Composition 与工作区同步

1. `sdk-none` 可调用 `SdkCompositionGenerator.WriteSdkNoneBaseline`，其 C# 与 asmdef 均能逐字节复现。
2. 非默认选择先调用 `CreateVerifiedPlan` 取得排序后的 `SdkCompositionProvider`；provider 集成代码按各自
   真实工厂签名生成强类型 C#，不得反射扫描或假设统一签名。生成 asmdef 后，为每个 provider 提供
   `SdkProviderMaterialization` 并调用 `WriteMaterializationReceipt`。配置文件、生成 C# 或摘要不匹配时，
   构建门禁会失败。
3. 原生插件库存发生变化时调用 `SdkRestartGate.MarkRequired`；只能在新的 Editor 进程复核相同选择、图和
   当前原生库存后调用 `AcknowledgeAfterRestart`。标记存在、损坏或身份漂移时不得构建。
4. Bootstrap 只引用 `TGF.Game.SDK.Composition.AOT`；不得直接引用 provider 或供应商程序集。

## 最小集成验证

- Editor 编译。
- `SdkEditorSelfTest.RunFromCli` 的 `sdk-none` 正向闭包与错误 graph 负向闭包。
- ThirdPartySdk 定向 EditMode/PlayMode 与架构扫描。
- 每个实际非默认选择的目标平台 IL2CPP 构建；构建成功后必须出现
  `Artifacts/SdkAudit/<profile>/<selection>/<manifest-sha>/sdk-audit.json`，且四个 provider 的双向
  指纹结论与选择一致。
