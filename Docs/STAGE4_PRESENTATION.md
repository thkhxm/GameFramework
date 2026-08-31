# 阶段 4：配置、UI 与表现层

## 1. 交付边界

阶段 4 建立以下稳定链路：

```text
Luban 原始数据
  → 确定性生成 C# 与二进制
  → HotUpdate.ConfigGenerated / ConfigPackage
  → 只读 GameConfigCatalog

Input System 设备事件
  → AOT InputCommandRouter
  → 普通命令值
  → HotUpdate Presenter / Gameplay

HotUpdate Presenter
  → IUIService / IUiPanel
  → uGUI + TMP View
  → PresentationTweenServiceFactory
  → 本机 DOTween AOT / 公共编译回退

摄像机意图
  → ICameraService
  → Cinemachine 3.1.7

动画意图
  → ICharacterAnimationService
  → Animator + 2D Animation 15.1.0

音频播放意图
  → IAudioService / 不可变 AudioPlayRequest
  → Master 根 + Music/SFX/Voice/UI 四类播放总线 + 有界 AudioSource 池
  → 资源租约、优先级淘汰、淡入淡出与音量持久化
```

HotUpdate 代码不得读取 `Keyboard.current`、`Gamepad.current`、触摸 API 或
`InputAction`。摄像机意图不得暴露 Cinemachine 类型。Tween 只能驱动 UI、镜头和装饰表现，
不得决定权威玩法、网络或存档状态。

## 2. 固定版本与官方依据

| 能力 | 项目实装版本 | 官方依据 |
|---|---:|---|
| Luban 生成器 | `4.11.0` | [Luban v4.11.0](https://github.com/focus-creative-games/luban/releases/tag/v4.11.0) |
| Luban Unity Runtime | `1.2.0` | [官方 Unity Runtime 仓库](https://github.com/focus-creative-games/luban_unity/tree/v1.2.0) |
| Input System | `1.20.0` | [Input System 1.20 手册](https://docs.unity3d.com/Packages/com.unity.inputsystem@1.20/manual/index.html) |
| Cinemachine | `3.1.7` | [Cinemachine 3.1 手册](https://docs.unity3d.com/Packages/com.unity.cinemachine@3.1/manual/index.html) |
| 2D Animation | `15.1.0` | [2D Animation 15.1 手册](https://docs.unity3d.com/Packages/com.unity.2d.animation@15.1/manual/index.html) |
| uGUI | `2.5.0` | [Unity UI 包手册](https://docs.unity3d.com/Packages/com.unity.ugui@2.5/manual/index.html) |
| DOTween Core / Pro | Core `1.3.030` / Pro `1.0.430`；持证本机自动供给，付费本体不入公开仓库 | [本机自动供给与 AOT 边界](DOTWEEN_PRO_LOCAL_SETUP.md) |

本地锁文件和包内 `package.json` 已确认上述 Unity 包版本。Input System 1.20 官方 API 提供
`SaveBindingOverridesAsJson`、`LoadBindingOverridesFromJson` 与
`PerformInteractiveRebinding`，实现不依赖旧 Input Manager。Cinemachine 3 使用
`CinemachineCamera`、`CinemachineBrain`、`CinemachineConfiner2D` 和
`CinemachineImpulseSource`，不使用 2.x 的已弃用 Virtual Camera 主路径。

## 3. Luban 与 ConfigPackage

正式生成命令：

```powershell
pwsh -NoLogo -NoProfile -File Tools/Luban/Scripts/Invoke-Luban.ps1 `
  -OutputCodeDirectory Assets/Game/HotUpdate/ConfigGenerated/Generated `
  -OutputDataDirectory Assets/Game/Content/ConfigPackage/Data `
  -ManifestPath Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json
```

生成脚本固定下载地址、提交、压缩包大小与 SHA-256，传入
`--validationFailAsError`，每次先安全清空专用输出目录，并在生成链路中确定性写入中文
自动生成头。正式输出包含：

- 8 个强类型 C# 文件；
- 3 个 `.bytes` 二进制表；
- 配置包版本、逐文件 SHA-256 与总内容哈希清单；
- 业务只读入口 `GameConfigCatalog`，不向调用方发布 Luban 可变外键字段或原始字节数组。

YooAsset 的 `ConfigPackage` Collector 必须收集
`Assets/Game/Content/ConfigPackage`。配置服务返回的数据版本必须与 Luban 元数据一致，否则
加载器 fail-closed。

## 4. UI 运行时

`UiRoot` 固定创建以下八层 Canvas，排序步长为 100：

1. `Background`
2. `Normal`
3. `Fixed`
4. `Popup`
5. `Alert`
6. `Loading`
7. `Toast`
8. `Debug`

`IUIService` 对所有生命周期操作串行化。面板必须先注册，再经资源服务创建；资源租约与
实例租约同生共死。打开新面板时可以覆盖当前面板，关闭或返回时按配对关系恢复。缓存面板
执行 `ResetForCache` 并停止交互；非缓存面板执行 `Release`、销毁实例并释放资源租约。
打开、关闭、重绑定和动画均接收 `CancellationToken`。

长列表样例固定复用可见 item 池；滚动和刷新只重新绑定数据，不逐项销毁重建。

## 5. DOTween AOT 与公共回退

公开仓库刻意不包含 DOTween Core `1.3.030` / DOTween Pro `1.0.430` 付费本体，也不提交
`DOTWEEN`、`UNITASK_DOTWEEN_SUPPORT`、`TGF_DOTWEEN_LICENSED_VALIDATED`、Setup 设置或本机生成源码。
每台持证开发机只需一次官方 Utility Panel Setup 和项目外配置包捕获；以后标准 Generate All、
HotUpdate 演示和 Player 构建会先运行自动供给门。

稳定 `IPresentationTweenService` 与业务调用不引用 DOTween。公共无资产检出由
`BuiltInPresentationTweenService` 保持可编译、可测试的回退路径；标准构建缺少合法配置包则明确
失败。供给成功时，同程序集 partial 工厂选择本机 `DotweenPresentationTweenService`，其实现只用
DOTween Core AOT API，并覆盖完成终值、取消、同 owner 替换、释放、异常清理和幂等 Dispose。
`CommercialTweenAdapterGate` 只在实际 partial 提供者精确报告 Core/Pro 版本时可用，不根据文件
存在或反射猜测开启。

HotUpdate 仍只调用稳定接口，不引用 DOTween、Pro、DemiLib 或 UniTask bridge。CodePackage 过滤
本机商业元数据，真实 Player 第一次完成 Tween 后发出一次 `FRAMEWORK_DOTWEEN_AOT_READY`。完整
Windows IL2CPP smoke 要求该标记位于 BuildManifest 身份之后、完整就绪之前；其余平台仍分别验收。

## 6. Input、摄像机与 2D 动画

- Input Asset 固定包含 `Gameplay`、`UI`、`Menu`、`Debug` 四个 Action Map。
- Gameplay 产生 `MoveCommand`、`AimCommand`、`UseSkillCommand`；菜单与调试同样产生普通命令。
- `Debug` Map 只有 `Debug.isDebugBuild` 为真时启用。
- 重绑定覆盖保存到独立 PlayerPrefs 键，可恢复、清除和恢复默认；交互重绑定支持取消并释放操作。
- `ICameraService` 只接受摄像机、目标和边界的稳定标识及意图值；Cinemachine 组件只存在于 AOT 适配器。
- 摄像机服务统一管理跟随、LookAt、优先级、Brain Blend、Impulse 震屏和 Confiner2D 边界缓存失效。
- 角色动画服务按稳定角色标识驱动 Animator；对象停用或回池时取消等待、关闭 Animator 与 SpriteSkin，并在复用时恢复。

## 7. AudioMixer 与播放生命周期

阶段 4 的音频事实源固定为
`Assets/Game/Content/ContentPackage/Audio/FrameworkAudioMixer.mixer`，YooAsset 地址固定为
`content:Audio/FrameworkAudioMixer`。生成器通过 Unity 6.5 内建 AudioMixer 控制器创建资产，连续执行时只补齐缺失结构，不删除或重建有效资产。静态门禁必须逐项证明：

- 资产且只能包含 `Master`、`Music`、`SFX`、`Voice`、`UI` 五个总线；
- `Music`、`SFX`、`Voice`、`UI` 是 `Master` 的唯一直属子总线；
- 每个总线只有内建 `Attenuation` 效果；
- 唯一默认快照为 `Snapshot`；
- 五个总线音量分别暴露为 `MasterVolume`、`MusicVolume`、`SFXVolume`、`VoiceVolume`、`UIVolume`；
- Mixer 地址已进入阶段 3 强类型资源 ID，运行时缺失资产、总线或暴露参数时直接初始化失败，禁止回退到裸 `AudioSource` 音量模拟。

`UnityAudioService` 默认预热 8 个 `AudioSource`，最多创建 32 个声部；Master/Music/SFX/Voice/UI
默认并发上限分别为 4/2/24/8/8。池满时先限制同总线，再限制全局；每个播放请求还可配置同一 AudioClip 的独立实例上限。Voice 拥有独立路由、音量与并发上限，不得映射到 SFX。只允许新请求淘汰优先级不高于自己的最旧声音，低优先级请求必须明确失败。停止、自然结束、淘汰、取消和服务关闭都必须释放资源租约并把声部恢复到无 Clip、无 Mixer 输出的池化状态。

总线音量使用稳定 `PlayerPrefs` 键持久化，线性音量在 Mixer 边界转换为分贝，零音量固定为
`-80 dB`。播放请求可独立声明优先级、淡入和淡出时长；淡入淡出使用不受 `timeScale`
影响的 PlayerLoop。音频根对象和所有池化声部进入 `DontDestroyOnLoad`，循环音乐在活动场景切换时保留同一句柄、Clip 与 AudioSource，不重新加载资源。

受信任测试程序集可以显式注入纯测试 Mixer 路由，以隔离验证租约和池行为；生产默认构造始终从 YooAsset 加载真实 Mixer 并 fail-closed，该测试边界不得进入生产装配。

## 8. 验收与证据

最终阶段门必须全部通过：

- Luban 无效数据拒绝、连续两次生成一致、正式生成物与再次生成一致；
- Editor 编译无错误；
- Stage4 EditMode 测试通过；
- Stage4 PlayMode 测试通过；
- UI 覆盖/返回/缓存/销毁/取消时资源租约计数归零；
- 复用列表多次刷新后 item 实例数不增长；
- Input 四图存在，Debug 门、命令转换、重绑定保存/恢复/默认恢复通过；
- Cinemachine 跟随、优先级、Blend、震屏和边界意图测试通过；
- Animator 与 SpriteSkin 启停/取消/回池生命周期测试通过；
- AudioMixer 五总线、层级、Attenuation、Snapshot、暴露参数和强类型地址门禁通过；
- Master 与 Music/SFX/Voice/UI 音量跨服务实例持久化，池化声部数量有界且停止后资源租约归零；
- 并发满载时低优先级请求拒绝、高优先级请求确定性淘汰最旧低优先级声音；
- Voice 独立路由与并发门禁通过，同一音效实例上限在总线未满时仍单独生效；
- 淡入淡出达到目标音量并最终回池，循环音乐跨活动场景切换保持同一播放记录；
- HotUpdate 源码不引用设备 API、Cinemachine、DOTween、Jobs/Burst/Collections/Entities。

2026-08-28 当前关闭链复验中，Stage4 EditMode `18/18` 通过，真实 Stage3 PlayMode 集成 `6/6` 通过；EditMode 证据为 `Logs/Tests/ordered-shutdown-full-edit-current.xml`，PlayMode 证据为 `Logs/Tests/ordered-shutdown-stage3-play.xml`，并各有同名日志。`PresentationCompositionRoot.Dispose()` 对 HotUpdate 门面、动画、相机、输入、UI、Tween 与自有 Unity 对象逐项兜底并聚合异常，故障注入用例证明 UI 释放失败后仍清空后续对象且重复释放幂等。最终 Player 结果仍以本轮统一 CI 归档为准。

## 9. 实际 Player 组合根与完整冒烟

Launcher 场景的 `LauncherSceneRoot` 在序列化字段中显式持有
`PresentationCompositionRoot`，并向驻留的 `BootstrapSceneRoot` 登记自身；运行时不再通过
`FindAnyObjectByType`、`FindObjectsByType`、`Camera.main` 或服务定位器寻找表现依赖。场景生成器
将 Cinemachine Rig、目标、边界和动画 View 写入 `PresentationCompositionRoot` 的显式绑定集合；
缺少任一绑定即失败关闭。

表现层向热更新只提供 Foundation 中定义的 `IHotUpdatePresentationFacade`。该门面包含 UI、Input、
Camera、Animation 四个受控子门面及普通列表 DTO，不暴露 Unity 对象、`IUIService`、Input System
对象或场景检索能力。AOT 不引用任何 HotUpdate 具体类型；热更新入口在完成业务初始化后接收该门面，
显式切换输入、设置镜头、取得动画对象，并打开 `ui.stage4.demo`。

演示面板的 Prefab 保持在 `Assets/Game/Content/UI/Stage4`，但由 ContentPackage 的
`Presentation.Stage4` Collector 收集，稳定资源地址固定为
`content:UI/Stage4/Stage4DemoPanel`。这使 EditorSimulate、正常 Player 和完整冒烟使用同一
YooAsset 加载路径；不得以直接 Instantiate 或测试假工厂替代实际 Player 证据。

ContentPackage 内的预制体不得直接序列化引用 BootstrapPackage、LocalizationPackage 或其他
独立包资源。Stage4 演示面板因此清空 TMP 字体与材质覆写，实例化时使用 TMP Settings 中由
BootstrapPackage 保证的默认字体。阶段 4 静态门禁会枚举 ContentPackage 的全部预制体及其
直接依赖，发现跨包引用即 fail-closed，避免 SBP 隐式复制依赖或生成不可控的包间耦合。

Content-only AssetBundle 中使用的 `Unity.TextMeshPro` 具体组件由
`Assets/Game/AOT/Presentation/link.xml` 显式保留。阶段 4 静态门禁拒绝缺失或被弱化的
声明，避免 IL2CPP Player 将只存在于包内预制体上的 `TextMeshProUGUI` 脚本裁掉。

`[FRAMEWORK_SMOKE_FULL_READY]` 只有在以下条件全部满足后才允许写入：Bootstrap 为 `Running`、
Launcher 已加载并登记、PresentationCompositionRoot 初始化成功、四个 AOT 门面均就绪、
热更新入口确认已绑定且阶段4面板打开成功。任一缺失或异常都会关闭启动链且不写完整就绪标记。
框架主动退出不依赖 Unity 对象的未定义销毁顺序：Bootstrap 先等待启动任务终止，再让热更新入口关闭面板并解除绑定，
随后调用逐项兜底且幂等的 `PresentationCompositionRoot.Dispose()`，最后释放 YooAsset 等基础服务；只有完整冒烟退出的整条链成功
才写入 `[FRAMEWORK_SMOKE_SHUTDOWN_READY]`。iOS、Editor 和 WebGL 的不可取消原生终止不被描述为可等待退出；业务与测试入口必须先调用统一生命周期边界。
