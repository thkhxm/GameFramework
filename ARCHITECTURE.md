# Unity 6.5 2D 游戏框架架构约束

本文是仓库级架构契约。实现、测试、生成器和 CI 必须共同执行这些约束；不能以开发便利为由绕过。

## 1. 分层与依赖方向

运行时分为三条边界明确的主线：

```text
Bootstrap / Infrastructure AOT
                ↑
        Contracts / Facade AOT
                ↑
          HotUpdate 业务层

Performance Jobs/Burst AOT 仅通过普通 DTO 与 Facade 被 HotUpdate 调用。
Entities AOT 默认关闭，且不属于热更新程序集。
```

- AOT 程序集不得直接或传递引用 `TGF.Game.HotUpdate.*`。
- HotUpdate 程序集不得引用 `Unity.Entities`、`Unity.Entities.Graphics`、`Unity.Burst`、`Unity.Jobs`、`Unity.Collections`、`Unity.Mathematics` 或 `TGF.Game.Performance.Entities.AOT`。
- 暴露给 HotUpdate 的公共 API 不得出现 `Entity`、`World`、`EntityManager`、任何原生容器、`JobHandle` 或 `BlobAssetReference<T>`。
- `Assets/Game` 下的运行时代码必须处于显式 asmdef 中，不允许落入 `Assembly-CSharp`。
- 业务 asmdef 不得直接引用 Addressables；Localization 的间接依赖不改变 YooAsset 作为唯一主资源系统的事实。

`Assets/Game/Editor/Validation/Architecture` 中的扫描器在 Editor 与 CI 中执行上述规则。任何无法读取的 asmdef、编译产物或 HybridCLR 配置均按失败处理。

## 2. 程序集职责

### 稳定 AOT

- `TGF.Game.Contracts.AOT`：跨边界普通 DTO、稳定接口和错误分类。
- `TGF.Game.Foundation.AOT`：时间、状态机、生命周期与异步安全基础设施。
- `TGF.Game.Bootstrap.AOT`：Bootstrap 场景、唯一 Composition Root、启动状态机和热更新边界适配器。
- `TGF.Game.Resource.AOT`：YooAsset 包、版本、下载、Lease 与回滚。
- `TGF.Game.Network.Contracts.AOT`：由 TGF 服务端契约派生的网络 DTO 与协议清单接口。
- `TGF.Game.Network.Transport.AOT`：HTTP/WebSocket、握手、鉴权、心跳、请求相关性、超时、取消与重连。
- 其余 Infrastructure AOT：平台、存档、本地化、音频、日志和遥测实现。

### HotUpdate

- `TGF.Game.HotUpdate.Entry`：唯一热更新入口实现。
- `TGF.Game.HotUpdate.Gameplay`：可更新的玩法规则和领域编排。
- `TGF.Game.HotUpdate.ConfigGenerated`：Luban 强类型生成物及加载入口。
- `TGF.Game.HotUpdate.UI`：Presenter/Controller，不持有底层插件生命周期。
- `TGF.Game.HotUpdate.Activities`、`TGF.Game.HotUpdate.NetworkHandlers`：活动与业务消息处理。

### 性能 AOT

- `TGF.Game.Performance.Contracts.AOT`：只含普通命令批次和托管快照。
- `TGF.Game.Performance.Jobs.AOT`：Jobs/Burst、原生容器所有权和调度。
- `TGF.Game.Performance.Pathfinding.AOT`：寻路抽象实现与合法插件适配器。
- `TGF.Game.Performance.Entities.AOT`：可选、默认关闭；只有明确需求和性能证据同时成立时才启用。

## 3. 显式装配与生命周期

项目不使用第三方 DI 容器，也不通过反射扫描服务。`BootstrapCompositionRoot` 按固定顺序创建服务并构造唯一 `GameContext`。领域对象通过构造函数取得所需最小接口；全局上下文只允许存在于启动适配边界。

所有有状态服务都遵循可重复关闭原则：

1. 创建时不启动隐式长任务。
2. 初始化方法接收 `CancellationToken`。
3. 关闭先取消新工作，再等待在途工作收口，最后释放句柄、订阅和原生资源。
4. 部分初始化失败时仍可安全关闭。

禁止普通业务方法使用 `async void`。Unity 生命周期入口必须立即转入 `UniTask`，并通过统一的异常记录扩展收口。

## 4. 启动状态机

Player 永远从场景索引 0 的 `Bootstrap` 启动。该场景只有最小 AOT 根对象；Launcher 和玩法不得成为初始化前置。

```text
ColdStart
→ ValidateEnvironment
→ InitializeLogging
→ InitializePlatform
→ InitializePresentationEffects
→ InitializeYooAsset
→ CheckAppAndResourceVersion
→ UpdatePackageManifests
→ DownloadCodeAndMetadata
→ LoadAOTMetadata
→ LoadHotUpdateAssemblies
→ CreateHotUpdateEntry
→ LoadConfigAndLocalization
→ InitializeNetworkOptional
→ EnterLauncher
→ EnterGame
```

每一步返回稳定错误类别，不能依赖异常文本决定业务分支。CodePackage 与 AOT Metadata 成组版本化；版本、哈希或协议不匹配时必须在执行 DLL 前拒绝。资源和代码更新都保留当前版本及上一个已验证版本。

## 5. 资源与生成物所有权

- YooAsset 包固定为 `BootstrapPackage`、`CodePackage`、`ConfigPackage`、`LocalizationPackage`、`ContentPackage` 和 `PlatformPackage`。
- 业务只使用生成的 `AssetId`/`SceneId`；每次加载都返回显式 Lease，创建者负责释放。
- Luban 是结构化游戏配置的唯一生成入口；生成代码和二进制禁止手改。
- TGF 服务端契约是协议、DTO、消息号和错误码的唯一事实源；客户端生成物禁止手改。
- MessagePack 正式数据使用显式整数 Key 和源生成 Resolver；禁止 Typeless、Contractless 与 BinaryFormatter。

## 6. UI、输入与表现

View 位于 AOT，只维护 Unity 引用、渲染和输入转发；Presenter/Controller 位于 HotUpdate。UI 统一由 `IUIService` 管理层级、打开、覆盖、返回、缓存和关闭。

输入通过 `Gameplay`、`UI`、`Menu`、`Debug` Action Map 转换为普通业务命令；HotUpdate 不读取设备单例。摄像机通过 `ICameraService` 接收意图。DOTween 只允许在持证本机配置包通过门禁后进入 `TGF.Game.Presentation.AOT`，经稳定工厂驱动非权威表现，并在 View 关闭或池化前取消和清理；HotUpdate、CodePackage 和公共 Git 不承载其实现。

## 7. 网络边界

AOT 拥有 HTTP/WebSocket 连接、TLS/Header、握手、认证、心跳、超时、取消、重连、帧大小限制、请求相关性和主线程派发。HotUpdate 只构建强类型请求、处理响应和将推送转换为领域事件。

所有协议生成前必须先验证公开 `tgfctl` 与 `github.com/thkhxm/tgf/v2` 的精确来源。真实服务器凭据不进入聊天、命令行、仓库或日志。

## 8. 第三方 SDK 边界

登录、广告与产品埋点使用稳定能力门面和中立 provider SPI。真实 Apple、Google 或未来供应商实现必须位于
独立的可选本地 UPM 包；未选择的包不得出现在根 manifest、解析 lock、Composition、Linker 图或最终 Player。

SDK 组合以 catalog、selection 和规范 lock 为事实源，通过生成的强类型 Composition 显式构造，不使用宏作为
包隔离手段，不使用反射、字符串服务定位器或全量常驻后再依赖 IL2CPP 裁剪。默认选择是 `sdk-none`。

框架基础服务先初始化，随后按 vendor/adapter/facade 拓扑初始化 SDK，最后启动 HotUpdate；关闭严格反序。
广告和产品埋点先进入不调用厂商 API 的 dormant 状态，在产品激活策略明确允许后才延迟初始化；撤回许可必须
发布主线程变化事件并清理队列、句柄和厂商采集状态。第三方认证凭据只能交给后端验证，不能成为客户端自行签发
游戏 Session 的依据，也不能进入日志、遥测、存档或构建证据。详细流程见
`Docs/THIRD_PARTY_SDK.md` 与 `Docs/ADR/0007-第三方SDK按能力物理隔离.md`。

## 9. 性能演进原则

先建立可复现预算和 Profiler 基线，再将批量计算迁移到 Jobs/Burst。只有普通实现和 Jobs/Burst 均无法达到明确目标，且存在大规模同构数据时，才评估 Entities。Entities 开关不得改变 HotUpdate 对外协议，关闭后必须由普通/Jobs 实现无缝接替。

## 10. 变更门禁

任何跨边界变更至少需要：

1. 更新相关 ADR 和版本矩阵。
2. 运行 EditMode、PlayMode 与架构扫描。
3. 对生成物运行确定性与工作区一致性检查。
4. 对受影响目标执行真实构建；涉及热更新、裁剪或序列化时必须执行 IL2CPP 冒烟。
5. 依赖升级从官方来源重新确认版本、兼容性和弃用状态，禁止浮动分支。
