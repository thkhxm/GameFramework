# Unity TGF 网络客户端

## 1. 事实源与依赖锁

阶段六以 `Server/TGFReference/protocol` 为协议唯一事实源。Unity 端不得手写 protobuf DTO、路由字符串、稳定消息号、业务错误码或清单摘要。

| 项目 | 锁定值 | 用途 |
| --- | --- | --- |
| TGF | `github.com/thkhxm/tgf/v2 v2.2.0` | 服务端框架与 WebSocket 包络事实 |
| Google.Protobuf | `3.36.0` | Unity AOT protobuf 运行库 |
| NuGet 包 SHA-256 | `45fbc1de83dd1915ecb7e90b3b3236d52806cedf2bd1a4f1f3647ddbee127440` | 官方包完整性校验 |
| Unity 目标资产 | `lib/netstandard2.0/Google.Protobuf.dll` | 桌面、Android、WebGL 托管运行库 |
| 目标 DLL SHA-256 | `436c5df3c47ca325ae0f2d2f57bb924c224cd81977ccfe0141699c5b2000988e` | 从官方 nupkg 条目计算并与还原资产比较 |
| ProtocolManifest SHA-256 | `0636218a08a20b71f3c492e6e9b867458a986268a1bc04f30853fe1dda09113a` | 握手清单校验 |

`Tools/TGF/Sync-TGFUnityProtocol.ps1` 调用确定性导出器，并严格写入指南规定的 `Assets/Game/Generated/Network`：

```text
Assets/Game/Generated/Network/
├── Contracts/       # protobuf C# DTO、proto 源文件和 descriptor
├── MessageIds/      # 消息号、路由与类型化协议目录
├── ErrorCodes/      # 服务端业务码和 TGF 框架码
├── Codec/           # 协议事实、依赖锁和摘要索引
└── ProtocolManifest.json
```

目录根部的 `TGF.Game.Network.Contracts.AOT.asmref` 将全部 C# 生成物归入 AOT 网络契约程序集，禁止落入 `Assembly-CSharp`。每个 C# 生成文件均带有“请勿手工修改”声明；`-Check` 会逐字节比较所有目标文件，并校验精确目录拓扑、Unity `.meta`、Manifest SHA、Bundle 索引、依赖版本及旧目录是否残留，任一漂移都会失败。

```powershell
pwsh -NoProfile -File Tools/TGF/Sync-TGFUnityProtocol.ps1
pwsh -NoProfile -File Tools/TGF/Sync-TGFUnityProtocol.ps1 -Check
```

`TgfProtocolFacts.ProtocolBundleIndexSha256` 还绑定 `ProtocolBundle.sha256` 索引自身。稳定数字消息号只用于跨端目录与审计；TGF WebSocket 在线调用仍使用 `module.Method` 路由，不把数字号伪装成框架 wire 字段。

### 产品协议

产品 Go 模块在 `protocol/manifest.source.json` 的 `schema.files` 中依次列出会话与业务协议，沿用公共的三条会话路由。将框架 `framework_protocol.proto` 原样放入产品 `protocol/schema`，通过 `schema.goPackageMappings` 将它映射到产品模块内的 Go 包。例如：

```json
"goPackageMappings": {
  "framework_protocol.proto": "example.com/game/server/protocol/sessionpb;sessionpb"
}
```

`Generate-TGFProtocol.ps1`、`Export-TGFUnityProtocol.ps1`、`Sync-TGFUnityProtocol.ps1` 都支持 `-ServerRoot`、`-GoOutputDirectory` 和 `-GoManifestOutput`。Go 消息默认按模块内的导入路径落盘，`-GoOutputDirectory` 可指定主业务包的位置。清单常量文件使用 Go 包名 `api`。生成器复用框架的 `cmd/protocolgen` 与 protobuf 依赖锁。

```powershell
$options = @{
    ServerRoot = 'Server/Product'
    GoManifestOutput = 'Server/Product/protocol/api/protocol_manifest_gen.go'
    GeneratedRoot = 'Assets/Game/Generated/ProductNetwork'
    ContractsNamespace = 'Product.Network.Contracts'
}
./Tools/TGF/Sync-TGFUnityProtocol.ps1 @options
# Unity 首次导入生成目录后验证所有元数据与跨端产物。
./Tools/TGF/Sync-TGFUnityProtocol.ps1 @options -Check
```

独立的 Unity 生成目录包含产品 protobuf 类型、强类型路由、错误码、协议事实与 AOT 程序集引用。框架会话 DTO 复用原有 AOT 类型。一个 Player 选择一份产品协议，构建、发布校验、启动与握手均使用 `TgfCompiledProtocol.Current` 对应的清单版本和摘要。产品登录可在 Bootstrap 之后注册 `ITgfCredentialProvider`；实际认证和重连时依次检查当前注册租约和完整进程凭据，两者都缺失则认证失败。

业务拒绝响应使用正数信封错误码。响应消息若声明独立的 `int32` 或枚举 `code`，且值与信封一致，调用方可从 `TgfCallResult<T>.ErrorResponse` 取得完整错误参数，仍由 `Failure` 表示请求失败。

## 2. 程序集边界

| 程序集 | 职责 | 允许依赖 |
| --- | --- | --- |
| `TGF.Game.Network.Contracts.AOT` | protobuf 类型、协议目录、错误分类、凭据边界、脱敏、稳定接口 | AOT Contracts、Google.Protobuf |
| `TGF.Game.Network.Transport.AOT` | HTTP、WebSocket、TGF 包络、请求关联、状态机、运行时工厂 | Foundation、Network Contracts、UniTask、UnityWebRequest |
| `TGF.Game.HotUpdate.NetworkHandlers` | Echo 与 NotificationPush 业务处理 | 仅 Network Contracts |

HotUpdate 网络处理不引用 UnityEngine、原生互操作、Jobs、Burst、Collections 或 Entities。Bootstrap 组合根现在直接调用 `TgfRuntimeNetworkFactory`，网络服务已进入正式启动装配链。

## 3. 组合根运行时工厂

Bootstrap 在创建网络服务前已经从 StreamingAssets 校验 `BuildManifest.json` 并建立 `BuildIdentity`。运行时端点按以下优先级解析：

1. `-tgfServerEndpoint <ws/wss绝对地址>` 命令行覆盖；
2. 当前进程 `TGF_SERVER_ENDPOINT`；
3. `BuildManifest.serverEndpoint`。

合法端点会创建真实 `TgfNetworkService`，并使用构建身份、实际运行平台、固定超时/重连/帧长上限和 `EnvironmentTgfCredentialProvider`。端点只允许具有主机、无用户信息/片段的 `ws://` 或 `wss://` 地址；重复参数、缺值、非法协议或未知平台被分类为错误配置，Composition Root fail closed。

当 Development/Offline 构建没有任何端点时，工厂返回 `NotConfigured`，组合根注册 `TgfUnconfiguredNetworkService`。该服务允许其他离线服务完成初始化，但任何 `ConnectAsync` 都返回稳定的 `NetworkNotConfigured` 失败，不伪造连接成功。Production 的 BuildManifest 生成与运行时校验本身要求端点存在，因此正式 Profile 不能通过该离线分支绕过服务器配置。

当前环境凭据提供器用于本地、CI 和参考服联调：用户标识与令牌只从进程环境临时读取。正式产品接入平台身份系统时应实现同一个 `ITgfCredentialProvider` 边界并在受控发布配置中替换，禁止把令牌写入清单、仓库或命令行。

`InitializeAsync` 只建立服务生命周期；业务明确调用 `ConnectAsync` 后才执行 WebSocket 打开、握手和鉴权。网络服务同时以阶段二 `INetworkService` 存入 `GameContext`，阶段六类型化客户端仍由稳定网络契约约束。

## 4. 会话流程

1. WebSocket 打开后发送 `session.Handshake`，携带协议版本、构建标识、平台、清单 SHA-256 和随机 nonce。
2. 客户端校验 envelope code、负载 `Result.code`、协商/最低兼容版本、TGF 版本、清单摘要、nonce 回显和心跳参数。
3. 通过 `ITgfCredentialProvider` 临时取得用户标识与令牌，调用 `session.Authenticate`。凭据租约释放时覆盖内部字符缓冲；请求序列化后立即清空 protobuf 对象中的令牌。
4. 恢复令牌只保存在当前客户端内存。意外断线按上限指数退避，重新握手并携带恢复令牌鉴权；主动断开会清除恢复令牌。
5. 每个请求在发送前登记正整数 `reqId`。超时覆盖底层发送与响应等待完整周期；乱序响应按 `reqId` 精确归还。路由不匹配、坏 protobuf、坏包络或清单漂移均失败。
6. 应用层调用 `session.Heartbeat` 并校验序列；响应超时会关闭传输并进入重连流程。
7. `reqId=0` 或无待处理关联项的下行帧按清单路由进入类型化推送订阅，回调通过创建客户端时捕获的同步上下文分发。

TGF `v2.2.0` 的 `WSResponse.zip=true` 使用 GZip。客户端同时限制压缩前帧长与解压后长度，避免压缩炸弹。

## 5. 错误分类

| code | 分类 | 默认重试 |
| --- | --- | --- |
| `0` | 成功 | 否 |
| `-429` | 网关背压 `Backpressure` | 是，由上层退避 |
| `1001`、`1002` | 协议版本或清单不兼容 | 否 |
| `1003` | 参数错误 | 否 |
| `1101`、`1102` | 鉴权失败或未鉴权 | 否 |
| `1404` | 未找到 | 否 |
| `1500` | 服务端内部错误 | 是 |
| 其他负数 | 未知框架错误 | 是 |
| 其他正数 | 未知业务错误 | 否 |

取消与超时分别映射为 `Cancelled` 与 `Timeout`。非零 code 返回失败对象，不会因为 protobuf 可解码就标记成功。真实网关背压帧只有 `WSResponse.code=-429` 且业务 `data` 为空；客户端在业务解码前完成分类。

## 6. 平台传输

- Windows、macOS、Linux Editor/Player 与 Android 使用 `ClientWebSocketTransport`，发送真实二进制消息、聚合分片、限制帧长、串行发送并处理远端关闭。
- WebGL 使用 `WebGlWebSocketTransport` 与 `Assets/Plugins/WebGL/TgfWebSocket.jslib`，直接创建浏览器 WebSocket、发送 ArrayBuffer 并回传 open/message/error/close；创建或发送失败没有假成功回退。
- 浏览器不允许应用主动构造 WebSocket Ping 控制帧，因此各平台统一用协议应用心跳判定客户端存活。浏览器按规范自动处理服务端 Ping。
- `UnityWebRequestHttpTransport` 通过稳定的 `ITgfHttpClient` AOT 契约进入正式 `TgfNetworkService`，提供 protobuf POST，覆盖桌面、Android 与 WebGL，只接受 `http`/`https` 绝对 URI，并把调用方取消、固定超时和传输故障分开分类。当前服务端事实源仅声明 WebSocket 路由，因此 HTTP 端点必须由后续服务端契约或受控配置明确提供，客户端不得把现有 WebSocket 路由臆造为 HTTP API。

HTTPS 页面上的 WebGL 必须使用 `wss://`，否则浏览器会因 mixed content 拒绝。`ws://127.0.0.1:8082/ws` 只用于本地参考服，不代表生产 WSS、证书轮换或公网入口已完成。

## 7. 凭据与日志

- 本地联调令牌由 Go 小工具从已忽略的 `.env.dev` 签发，只写入 `Tools/TGF/.cache` 短期文件；PowerShell 在 `finally` 中删除文件并恢复环境。
- 令牌、Authorization、JWT 形态文本与网络端点进入日志前统一脱敏；端点显示为 `<网络端点已脱敏>`。
- `BuildIdentity` 的服务器环境、协议版本、源码修订和清单摘要进入结构化日志与崩溃元数据，但原始令牌绝不进入。
- `.env.dev`、登录/恢复令牌、签名密钥、联调临时文件与服务器日志不得加入 Git。

## 8. 验证入口

```powershell
pwsh -NoProfile -File Tools/Validation/Test-NuGetCleanRestore.ps1
pwsh -NoProfile -File Tools/TGF/Test-TGFUnityDependency.ps1
pwsh -NoProfile -File Tools/TGF/Sync-TGFUnityProtocol.ps1 -Check
pwsh -NoProfile -File Tools/TGF/Test-TGFUnityClientStatic.ps1
pwsh -NoProfile -File Tools/TGF/Test-TGFWebGLBridge.ps1
pwsh -NoProfile -File Tools/TGF/Test-TGFRuntimeFactoryRsp.ps1
pwsh -NoProfile -File Tools/TGF/Test-TGFUnityIntegration.ps1 -PrepareOnly
```

取得 Unity 独占时段后还必须运行阶段六 EditMode 测试和 `Test-TGFUnityIntegration.ps1`。EditMode 故障矩阵覆盖请求乱序与重复、发送/响应超时、调用方取消、鉴权拒绝、恢复重连、重连耗尽、心跳超时、清单/版本不兼容和网关背压；真实联调覆盖握手、鉴权、应用心跳、Echo、RequestPush 与 NotificationPush，脚本不会打印令牌。最终还要通过 Android IL2CPP、WebGL Player 链接和浏览器冒烟。

本文件不预填本轮测试数或联调结论。只有相应退出码、测试报告和日志成功标记存在时才能把门禁更新为通过。

## 9. 不外推的结论

- 本地环境凭据不等于已接入生产平台身份提供商。
- 本地 `ws://127.0.0.1` 不等于生产 WSS、证书、反向代理、限流集群或跨区容灾已验证。
- WebGL 应用心跳不等于浏览器能主动发送原生 WebSocket Ping。
- Editor 与静态编译结果不等于 Android/WebGL/iOS Player 网络链路已经通过。
