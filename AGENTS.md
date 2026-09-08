# 项目级开发约束

## Git 仓库边界

- 执行任何暂存、提交或推送前，必须先阅读 `Docs/GIT_REPOSITORY_BOUNDARIES.md`，并逐项确认当前
  Git 根目录、远端地址和改动归属。
- 框架仓库的固定身份是 `https://github.com/thkhxm/GameFramework.git`；识别仓库时以规范化后的
  仓库身份为准，不依赖 `origin`、`AGame` 等远端名称。
- 业务仓库地址不是固定配置。必须从当次业务项目的实际 Git 根目录和远端读取；无法唯一识别时先向
  用户确认，不得把某个历史业务仓库地址写入项目规范或当作默认值。
- 框架相关修改在实施前必须获得用户确认；用户在当前请求中已经明确要求的框架修改视为已确认，
  不重复询问。框架改动通过验证后，分别提交到框架仓库和当次业务仓库；业务改动只提交到业务仓库，
  严禁进入框架仓库。
- 框架与业务改动混合时，必须按归属拆分暂存、验证和提交，不得用一个混合提交同时覆盖两个边界，
  不得使用 `git add .` 代替逐路径复核。

## 前后端会话隔离

- 同一需求同时涉及服务器与 Unity 客户端开发时，必须拆分到两个不同的 session thread：服务器
  session thread 只负责服务端实现，Unity session thread 只负责客户端实现；不得在同一个 session
  thread 中混合实施两端代码。
- 开发开始前，两个 session thread 必须明确各自的仓库、文件和验证责任边界。接口变更应先同步接口契约、
  数据结构、错误语义和兼容性要求，再由两端分别实施。
- 两端的进度、阻塞、接口决策、交付物引用和验证结果必须通过 session thread 之间的通信持续同步；
  最终验收必须汇总两个 session thread 的结果，并完成前后端联调或等价的契约验证。

## 编码质量与基础能力复用

- 面向用户的文本必须纳入 Unity Localization 和项目既有本地化服务统一管理；Unity 代码、Prefab 和
  配置不得散落可见文案，也不得用字符串拼接替代带占位符的完整本地化语句。服务端应返回稳定错误码和
  结构化参数并由客户端映射 localization key，不得把固定语言文案作为客户端展示契约。正式语言表必须经
  既有 `IResourceService` 与 YooAsset 租约加载，Luban 业务数据只保存 localization key。新增或修改文案时，
  必须同步共享键、`zh-CN`、`en`、格式占位符和字体字符覆盖；新增语言时还必须补齐对应语言表、
  YooAsset 标签、回退策略和定向验证。
- 减少散落在业务代码中的魔法数字、字符串、路径、资源地址、事件名和协议标识。稳定的编译期语义使用
  就近命名常量、枚举或强类型标识；可调业务参数和数值平衡进入 Luban；资源地址、本地化键和协议标识
  由项目现有的生成代码或集中式 catalog 提供；环境差异进入受控配置。不得建立无边界的全局常量类，
  也无需把 `0`、`1`、`null` 等语义清晰的局部值机械抽取为常量。
- 结构化业务配置必须优先使用项目既有 Luban 流程，以 `Tools/Luban/Schema` 和 `Tools/Luban/Data`
  为事实源；生成的 C#、二进制数据和清单不得手工修改。Schema 或数据变更后，必须运行正式生成、
  数据校验和确定性检查，并同步受影响的服务端/Unity 契约。
- Unity PlayerLoop、资源加载、界面和生命周期相关异步流程优先使用 UniTask。异步 API 必须向下传递
  `CancellationToken`，并将取消范围绑定到服务、场景、界面或对象生命周期；除框架事件适配边界外
  不得使用 `async void`。确需 fire-and-forget 时，必须使用项目的安全扩展或显式异常回调，禁止吞掉异常。
- 补间动画和时序表现优先复用项目既有 `IPresentationTweenService`；业务 HotUpdate 程序集也可以在
  个性化表现确有需要时直接使用 DOTween、`UniTask.DOTween` 或 Pro 模块。两种方式都必须统一处理
  owner、同 owner 替换、取消、完成和释放，不得把核心业务状态、网络结果或存档正确性依赖在 Tween
  回调上。DOTween 供应商 DLL 仍由 Player AOT 与本机授权流程提供，不得复制进 CodePackage 或提交到 Git。
- DOTween、Luban、UniTask 等能力只在问题语义匹配时使用，并优先复用现有封装，不得为了缩短代码而
  引入隐藏状态、额外分配或难以取消的控制流。新增、升级或绕过现有第三方依赖与架构边界前，必须先
  说明收益、影响和验证成本并获得用户确认。
- 修改上述能力时必须执行直接受影响的定向检查：本地化检查键、翻译、占位符、字体、语言切换和
  伪本地化；Luban 检查无效数据拒绝、正式输出与确定性；UniTask 和 DOTween 检查取消、异常、owner
  生命周期、资源释放及程序集依赖边界。不得以单纯编译通过替代相应行为验证。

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

## 业务 Editor 菜单

- 业务功能默认不得新增 `MenuItem`。一次性资源生成、预览开关、自动点击、验收触发，以及对既有框架
  生成或构建入口的简单包装，应实现为可复用方法、自动化测试或既有控制台能力，不得长期占用菜单栏。
- 只有确实需要开发者反复手动执行、无法由既有 `TGF Framework` 控制台或测试替代的业务操作，才可在
  用户确认后增加菜单；实施前必须说明使用频率、负责人、不可替代原因、修改范围和验证成本。
- 获准的业务菜单必须具备明确命名、重复执行语义、覆盖或破坏性提示、失败闭环和配套文档；不得使用
  固定测试账号、隐式点击或绕过正式门禁。业务菜单不允许复制框架构建、资源生成与验证逻辑。

## 授权资产

- `Assets/Plugins/Demigiant/`、`Assets/TGFLocalLicensed/`、`Assets/csc.rsp` 与
  `DOTweenSettings.asset` 属于持证开发机本地状态，不得加入 Git。
- 菜单、文档和测试只能验证授权边界与正式供给流程，不得重新分发 DOTween Pro 或其他付费资产。

## 最小验证

- 菜单变更至少执行 Editor 编译，以及
  `TGF.Game.Tests.EditMode.Stage9.FrameworkMenuContractTests`。
- 改动正式构建编排时，再执行直接受影响的 Build Profile、HybridCLR 或 YooAsset 定向测试；不得仅因
  菜单改动运行无关全量测试。
