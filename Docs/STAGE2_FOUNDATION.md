# 阶段 2：AOT 基础设施

## 目标

阶段 2 建立不依赖热更新程序集的长期稳定运行时边界：

- `IGameContext` 与 `GameContext` 仅保存显式构造注入的服务，不执行反射扫描或自动注册。
- `BootstrapCompositionRoot` 是唯一装配入口；静态访问仅存在于启动适配边界。
- Contracts 只包含托管 DTO、强类型标识和分类错误，不引用 UnityEngine、Jobs、Burst、Collections 或 Entities。
- Foundation 定义日志、时间、异步生命周期、轻量状态机以及稳定服务接口。
- Infrastructure 提供可启动、可关闭、行为真实且能力边界明确的阶段 2 实现；后续阶段通过相同接口替换资源、网络、存档和本地化实现。

## 依赖方向

```text
Contracts.AOT
    ↑
Foundation.AOT + UniTask
    ↑
Logging / Resource / Platform / Save / Localization / Audio / Telemetry AOT
    ↑
Bootstrap.AOT（唯一 Composition Root）
```

任何 AOT 程序集不得引用 `TGF.Game.HotUpdate.*`。稳定接口不得向 HotUpdate 暴露 `NativeArray`、`JobHandle`、`Entity`、`World` 或其他原生/DOTS 类型。

## 服务边界

| 服务 | 阶段 2 实现 | 能力边界 |
|---|---|---|
| Log | Unity 结构化日志适配器 | 输出 category、operation、构建身份、资源/代码版本和 correlationId；敏感字段脱敏 |
| Time | Unity 时间适配器 | 提供 UTC、实时、缩放和非缩放帧时间 |
| Resource | Bootstrap 资源适配器 | 支持显式注册的内置资产、构建场景加载和租约释放；远端下载明确返回分类错误，阶段 3 替换为 YooAsset |
| Config | 内存配置快照服务 | 支持启动前注入、复制读取和版本标识；阶段 4 接入 Luban 生成数据 |
| Network | 未配置网络适配器 | 仅实现可关闭的可选网络生命周期，不假设 TGF 消息、DTO 或认证；阶段 6 读取 `tgf-server-dev` skill 后替换 |
| Save | 会话内存存档服务 | 支持复制读写、存在检查和删除；阶段 5 替换为 MessagePack 版本信封与原子文件存储 |
| Platform | Unity 本地平台适配器 | 真实识别运行平台并提供会话访客登录；支付能力不伪造，返回“不支持”分类结果 |
| Localization | 可注入字典回退服务 | 默认语言随启动代码可用；缺失键输出告警并返回键名；阶段 5 接入 Unity Localization |
| Audio | Unity AudioSource 适配器 | 通过资源租约播放、四类 Bus 音量、句柄停止与关闭清理 |
| Performance | 托管确定性回退服务 | Entities 默认关闭；仅交换普通托管命令和快照；阶段 7 以 Jobs/Burst 实现替换 |
| Telemetry | 日志遥测适配器 | 结构化上报并统一脱敏，不上传到未配置的外部端点 |

## 异步与错误规则

- 所有可等待服务 API 使用 `UniTask`，所有长流程接收 `CancellationToken`。
- Unity 事件入口不使用 `async void`，只调用 `ForgetLogged`，取消与异常分别记录。
- 取消始终传播 `OperationCanceledException`；超时、业务失败和能力未配置使用 `FrameworkFailure` 分类。
- 启动流水线记录当前步骤、权重进度和分类失败，初始化失败后按逆序关闭已经启动的服务。
- 资产与场景通过租约持有；租约重复释放幂等，Composition Root 关闭时清理全部遗留租约。

## 启动与关闭顺序

```text
创建日志与 GameContext
  → 校验环境
  → 初始化平台
  → 初始化资源
  → 初始化配置
  → 初始化存档
  → 初始化本地化
  → 初始化音频
  → 初始化可选网络
  → 初始化性能回退

关闭时先停止热更新入口并解除表现层绑定，再释放后装配的 Presentation，最后严格逆序释放性能、网络、音频、本地化、存档、配置、资源、平台与遥测。单个关闭失败不会阻止其他边界继续释放，组合根仍会进入 `Shutdown` 后统一报告首个错误。
```

阶段 2 启动流水线不阻塞 Stage1 的 `Bootstrap → Launcher` 场景切换。场景根立即发起 Launcher 加载，同时由统一安全入口观察初始化任务；后续阶段在进入需资源/热更新的业务状态前等待完整启动结果。

## 自动验证

EditMode 覆盖：

- `GameContext` 构造注入与空依赖拒绝。
- 轻量状态机进入、切换、退出、取消与并发串行化。
- 分类错误保持 category/code/operation，不依赖异常文本。
- 资源租约、配置快照和内存存档均复制所有权且可重复关闭。
- 平台支付与未配置网络不伪造成功。
- 托管性能回退输出确定性快照，公共契约不泄漏原生/DOTS 类型。
- Composition Root 初始化顺序、失败回滚和逆序关闭。
- 唯一应用退出处理器、后台线程切回 PlayerLoop，以及热更新、Presentation、基础服务的失败仍保持固定关闭顺序与首错。

PlayMode 覆盖：

- `BootstrapSceneRoot` 只创建一个 Composition Root。
- Launcher 加载不被阶段 2 初始化阻塞。
- 销毁永久启动根会取消长流程并完整关闭服务。
- Unity 音频适配器能够播放测试 AudioClip、停止并释放资源租约。

验证结果必须由 Unity Test Framework 的实际报告确认后才能标记阶段完成。

## 2026-08-27 阶段提交历史验证结果

使用 Unity `6000.5.10f1` 完成以下质量门，稳定证据保存于 `Logs/Stage2Validation/`：

| 质量门 | 结果 | 证据 |
|---|---:|---|
| 全项目导入与脚本编译 | 返回码 0，无 C# 编译错误 | `compile.log` |
| 阶段 2 EditMode | 10/10 通过，0 失败、0 跳过、0 未决 | `editmode.xml`、`editmode.log` |
| 阶段 2 PlayMode | 2/2 通过，0 失败、0 跳过、0 未决 | `playmode.xml`、`playmode.log` |
| 架构依赖扫描 | ARCH001–ARCH008 全部通过 | `architecture-scan.log` |
| Stage1 Bootstrap 回归 | 1/1 通过 | `stage1-playmode-regression.xml`、`stage1-playmode-regression.log` |

以上数字绑定 2026-08-27 的阶段提交，只是历史基线，不代表当前源码。阶段 2 PlayMode 日志同时包含结构化 `Bootstrap/Ready state=Running` 和 `[FRAMEWORK_SMOKE_READY]`，证明当时服务初始化未阻塞 Bootstrap 到 Launcher 的永久场景链路。

## 2026-08-28 当前关闭链复验

Unity `6000.5.10f1` 当前全量 EditMode 报告包含阶段二 `16/16` 通过，0 失败、0 跳过；证据为 `Logs/Tests/ordered-shutdown-full-edit-current.xml` 与同名日志。当前用例新增验证唯一退出处理器不会泄漏、后台请求切回 Unity 主线程、关闭失败保持“热更新 → Presentation → 基础服务”顺序并保留首错。最终 Player 证据仍以本轮 CI 归档为准。
