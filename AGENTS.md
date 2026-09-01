# 项目级开发约束

## 框架菜单

- 修改 Unity 框架菜单、生成器、构建入口或编辑器工具前，必须先阅读
  `Docs/FRAMEWORK_MENU.md`。
- 项目内所有 `TGF Framework/...` 的 `MenuItem` 只能声明在
  `Assets/Game/Editor/FrameworkTools/FrameworkMenuCommands.cs`；阶段实现类只提供可复用方法，
  不得重新声明分散菜单。
- 菜单路径以 `FrameworkMenuPaths.cs` 为唯一事实源；参数化正式操作放入
  `FrameworkControlCenterWindow.cs`，跨步骤编排放入 `FrameworkFormalOperations.cs`。
- 正式菜单必须复用现有生成器、构建器、验证器和 `Tools/` 脚本，不得复制一份较弱逻辑或绕过
  fail-closed 门禁。
- 不得从已打开的 Unity 项目中盲目启动第二个 Unity 进程处理同一项目。Unity 内操作优先调用共享
  C# 服务；纯外部代码生成脚本才允许通过受控 `pwsh` 子进程执行。

## 授权资产

- `Assets/Plugins/Demigiant/`、`Assets/TGFLocalLicensed/`、`Assets/csc.rsp` 与
  `DOTweenSettings.asset` 属于持证开发机本地状态，不得加入 Git。
- 菜单、文档和测试只能验证授权边界与正式供给流程，不得重新分发 DOTween Pro 或其他付费资产。

## 最小验证

- 菜单变更至少执行 Editor 编译，以及
  `TGF.Game.Tests.EditMode.Stage9.FrameworkMenuContractTests`。
- 改动正式构建编排时，再执行直接受影响的 Build Profile、HybridCLR 或 YooAsset 定向测试；不得仅因
  菜单改动运行无关全量测试。
