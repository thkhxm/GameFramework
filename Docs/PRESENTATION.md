# 表现层与业务热更新边界

## 1. 目标

表现层框架负责提供可复用的 UI、输入、摄像机、动画、音频与 Tween 能力；具体游戏的界面、角色表现、
状态机和玩法逻辑位于 `TGF.Game.HotUpdate.*`。AOT 不引用业务类型，业务也不需要为新增 View、组件或
表现逻辑重新发布 Player。

```text
Player AOT
  ├─ PresentationCompositionRoot
  ├─ IUIService / UiPanelView 基类与资源工厂
  ├─ Input / Camera / Animation / Audio 通用服务
  ├─ IPresentationTweenService 与 DOTween Player 供给
  └─ Bootstrap → IHotUpdatePresentationFacade

HybridCLR HotUpdate
  ├─ 业务 View / Presenter / Controller
  ├─ 业务 MonoBehaviour 与角色表现
  ├─ 生成的业务资源 ID
  └─ 可直接使用 DOTween 或调用通用 Tween 服务
```

业务 Prefab 或场景中的 HotUpdate MonoBehaviour 必须在热更新 DLL 完成装载后才由 YooAsset 实例化。
框架 AOT 只能通过稳定接口和普通 DTO 向 HotUpdate 提供能力，不得反向引用业务程序集。

## 2. 正式资产

- 表现设置：`Assets/Game/Settings/Presentation/PresentationSettings.asset`
- 输入资产：`Assets/Game/Content/UI/Presentation/FrameworkInput.inputactions`
- UI 根：`Assets/Game/Content/UI/Presentation/PresentationUiRoot.prefab`
- 产品业务 UI、角色和场景：`Assets/Game/Content/ContentPackage/`

`PresentationSettings` 保存 InputActionAsset、UiRoot 和产品面板注册。框架不得硬编码某个业务或 Demo
面板 ID；空注册表也是合法的框架初始状态，业务生成流程负责增加自身条目。

## 3. 产品启动链

```text
BootstrapSceneRoot
  → 加载 HybridCLR CodePackage
  → 加载 Launcher
  → 初始化 PresentationCompositionRoot
  → 把 IHotUpdatePresentationFacade 交给热更新入口
  → 热更新入口打开当前产品的首个界面
```

Launcher 只保留真实运行所需的 `LauncherSceneRoot`、`PresentationCompositionRoot` 和主摄像机。
`FrameworkSmokeProbe`、`Stage4DemoPanel`、`AnimationLifecycleSample`、示例 Camera Rig 与固定 Demo 数据
不得进入产品启动场景。框架 Demo 必须由 Tests 或独立 Sample 显式启动。

框架热更新 Demo 的源码与 Prefab 位于 `Tools/HybridCLR/Demo`，只有 Demo 构建作用域会临时复制、注册
并打包，作用域退出后必须逐字恢复产品设置和资源目录。

摄像机、目标、边界和角色动画绑定按业务场景按需配置；空绑定集合合法，不能为了框架自测在产品
Launcher 中制造假对象。

## 4. UI 与资源生命周期

`UiRoot` 固定提供 Background、Normal、Fixed、Popup、Alert、Loading、Toast、Debug 八层 Canvas。
面板必须先在 `PresentationSettings` 注册，再经 `IUIService` 和 `IResourceService` 创建。资源租约与实例
租约同生共死；关闭、返回、取消、缓存重置和销毁都必须释放对应 owner。

业务 View 可以继承框架 `UiPanelView`，但 View、Presenter、Controller 与业务状态仍编译进 HotUpdate。
可见文案只保存 localization key；运行时通过 `ILocalizationService` 解析，Prefab 不固化固定语言文本。

## 5. DOTween

DOTween Core/Pro DLL 由持证开发机通过正式供给流程进入 Player AOT，供应商文件和本机配置不提交 Git，
也不复制到 CodePackage。业务 HotUpdate 有两种合法调用方式：

1. 通用、可统一抽象的过渡使用 `IPresentationTweenService`；
2. 个性化 UI 或角色表现可直接使用 DOTween、`UniTask.DOTween` 或运行时 Pro 模块。

无论哪种方式，都必须绑定 owner，处理同 owner 替换、取消、完成、对象停用/销毁和程序集关闭。
Tween 只驱动非权威表现，不得决定战斗结算、网络结果或存档正确性。`DemiLib` 与其他 Editor 内部实现
仍禁止被 HotUpdate 引用。

## 6. 输入、摄像机与动画

- HotUpdate 不直接读取 `Keyboard.current`、`Gamepad.current` 或触摸设备；输入由框架路由为普通命令。
- AOT 摄像机门面不向业务公开 Cinemachine 对象；业务只传递稳定 ID 和意图参数。
- 通用 Animator、SpriteSkin 和对象池生命周期由框架服务管理；个性化状态与表现编排位于 HotUpdate。
- 业务需要自定义 MonoBehaviour 时直接在现有 HotUpdate 程序集中新增，不得为每个功能创建业务 AOT。

## 7. 验证

相关修改至少验证：

- Editor 编译无错误；
- 架构扫描确认 AOT 不引用 HotUpdate，HotUpdate 不引用 Jobs/Burst/Entities/DemiLib；
- HotUpdate 对 DOTween 的真实编译引用能由 Player AOT 解析；
- UI 打开/关闭/取消与 Tween owner 释放；
- Prefab、Scene 无 Missing Script，且业务组件所属程序集为 HotUpdate；
- 产品 Launcher 不包含 Stage4 Demo、SmokeProbe 或 AnimationLifecycleSample；
- 本地化共享键、`zh-CN`、`en`、格式占位符、伪本地化与字体字符覆盖；
- HybridCLR Generate All、CodePackage 闭包与最终产品 PlayMode 主路径。
