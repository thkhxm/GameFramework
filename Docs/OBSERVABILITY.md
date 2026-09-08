# 结构化日志、遥测与运行证据

框架把运行事件先收口到 AOT 稳定边界，再由 `UnityStructuredLogService` 统一附加 `BuildIdentity`、严重级别、分类、操作、关联号和异常信息。未配置外部遥测端点时，`StructuredTelemetryService` 仍会把事件写入同一结构化日志；这不等同于已经接入生产日志平台，正式环境必须另行提供采集、保留和告警策略。

## 必备事件目录

| 事件 | 分类 / 操作 | 触发与证据 |
| --- | --- | --- |
| 未处理崩溃 | `Crash / UnhandledException`、`Crash / UnityUnhandledException` | AppDomain 与 Unity 异常回调；原生崩溃元数据同时携带完整发布身份 |
| 资源下载取消/失败 | `Resource.Update / DownloadCancelled`、`DownloadFailed` | YooAsset 下载外层边界，包含包名/版本或关联包名，不吞掉原异常 |
| 原子更新回滚 | `Resource.Update / AtomicUpdateRolledBack`、`AtomicUpdateFallbackActivated` | 六包事务回滚或完整回退组合被激活 |
| 显式回滚 | `Resource.Update / RollbackSucceeded`、`RollbackFailed` | 包级回滚完成或失败，记录包与活动版本 |
| 热更新加载失败 | `HotUpdate / LoadFailed`、`LoadCancelled` | 描述、SHA、版本、程序集、入口或业务初始化任一阶段失败 |
| 代码包回滚 | `HotUpdate / CodePackageRollbackSucceeded` | 当前代码包校验失败且上一稳定版本已被重新校验并激活 |
| 协议错误 | `Network.TGF` 下的响应解码、推送路由、握手或自动重连操作 | AOT 网络日志门面统一脱敏，坏包络/坏负载/不兼容/重连耗尽均为结构化事件 |
| 性能告警 | Stage 7 `performance-evidence.json` 的 `budgetChecks` 与 `passed=false` | 原始 Profiler、Profile Analyzer、Memory Profiler 和固定预算共同形成可追溯事件；门禁失败时仍先写完整 JSON 再返回失败 |
| MessagePack AOT 探针 | `[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]` | IL2CPP Player 对框架真实消息类型完成序列化、反序列化与字段一致性复核后发出 |
| 完整冒烟失败 | `[FRAMEWORK_SMOKE_FAILED]` | 任一完整冒烟步骤失败时发出；所有平台脚本和 WebGL 浏览器侧都必须优先拒绝，不能被后续或旧的成功标记覆盖 |
| 完整启动 | `Bootstrap / Ready` 与 `[FRAMEWORK_SMOKE_FULL_READY]` | 仅在 Launcher、表现层、HotUpdate 绑定和完整冒烟条件同时满足后发出 |
| 有序关闭完成 | `[FRAMEWORK_SMOKE_SHUTDOWN_READY]` | 仅在热更新先解绑表现层、表现层随后释放、基础服务最终逆序关闭且组合根进入 `Shutdown` 后发出 |
| 未经边界的原生终止 | `Bootstrap / Shutdown.UnorderedNativeTermination` | Unity 已进入不可取消的退出阶段但框架有序关闭尚未完成；该事件必须作为失败处理，不能由 `OnDestroy` 的异步兜底洗成成功 |

## 安全边界

- 令牌、JWT、Authorization、用户信息端点和敏感遥测字段在写日志前脱敏。
- 日志不得记录签名密码、证书私钥、恢复令牌、支付票据或真实玩家数据。
- 受控 Build、CI、HybridCLR、YooAsset 与 DOTween 入口必须在成功或失败的 `finally` 中调用
  `Tools/Validation/UnityEvidenceSecurity.psm1`，在校验、上传或归档前遮蔽 Unity CLI access token、
  许可密码/序列号和 Bearer 值；原始日志不能直接作为证据。
- `BuildIdentity` 只记录版本、目标、渠道、提交、清单摘要和协议版本，不记录凭据。
- 事件写入失败不得让业务伪造成功；崩溃、下载、热更新、网络和性能门禁仍按原失败语义退出。

## 验证

EditMode 故障测试覆盖下载失败/取消/回滚、代码包摘要与版本拒绝、协议不兼容/鉴权/超时/取消/重连耗尽；Windows Stage 7 采集验证性能事件的真实二进制证据。最终 Player 冒烟拒绝任何 `[FRAMEWORK_SMOKE_FAILED]` 与 TGF 结构化 `Error/Fatal/Critical`，并严格要求本轮 BuildManifest 身份、MessagePack IL2CPP AOT、完整启动、有序关闭四段标记依次出现且三个成功标记各一次。Android/iOS 必须等目标应用退出后复扫最终日志，WebGL 必须通过标记后的页面错误稳定窗口；动态正负契约由 `Tools/Build/Test-PlayerSmokeContracts.ps1` 执行，Unity 命令行日志脱敏契约由 `Tools/Validation/Test-UnityEvidenceSecurity.ps1` 执行。
