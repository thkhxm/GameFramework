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
  → 内置表现 Tween

摄像机意图
  → ICameraService
  → Cinemachine 3.1.7

动画意图
  → ICharacterAnimationService
  → Animator + 2D Animation 15.1.0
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
| DOTween Core / Pro | 未安装 | [官方版本与下载页](https://dotween.demigiant.com/download.php) |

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

## 5. 零商业插件依赖的完整表现后端

当前主机和项目没有合法 DOTween Core `1.3.030` / DOTween Pro `1.0.430` 资产，不能伪造
插件编译或目标平台验证。公共能力保持完整，由零插件依赖的
`BuiltInPresentationTweenService` 实现取消、缓动、按 owner 终止和释放；UI 打开/关闭使用
同一能力。`CommercialTweenAdapterGate` 明确记录要求版本和外部授权门禁。

未来只有在合法资产导入、官方 Setup 完成、程序集引用固定、四目标平台编译和生命周期测试
全部通过后，才能增加商业适配器并定义 `TGF_DOTWEEN_LICENSED_VALIDATED`。这不会改变现有
业务接口，也不能把未验证的反射探测当作插件接入。

## 6. Input、摄像机与 2D 动画

- Input Asset 固定包含 `Gameplay`、`UI`、`Menu`、`Debug` 四个 Action Map。
- Gameplay 产生 `MoveCommand`、`AimCommand`、`UseSkillCommand`；菜单与调试同样产生普通命令。
- `Debug` Map 只有 `Debug.isDebugBuild` 为真时启用。
- 重绑定覆盖保存到独立 PlayerPrefs 键，可恢复、清除和恢复默认；交互重绑定支持取消并释放操作。
- `ICameraService` 只接受摄像机、目标和边界的稳定标识及意图值；Cinemachine 组件只存在于 AOT 适配器。
- 摄像机服务统一管理跟随、LookAt、优先级、Brain Blend、Impulse 震屏和 Confiner2D 边界缓存失效。
- 角色动画服务按稳定角色标识驱动 Animator；对象停用或回池时取消等待、关闭 Animator 与 SpriteSkin，并在复用时恢复。

## 7. 验收与证据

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
- HotUpdate 源码不引用设备 API、Cinemachine、DOTween、Jobs/Burst/Collections/Entities。

测试证据将在 Unity 唯一 Editor 时段完成后写入本节；未运行前不得标记为通过。
