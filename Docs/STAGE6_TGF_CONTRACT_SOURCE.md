# 阶段 6：TGF 服务端协议事实源与验证

## 1. 结论

`Server/TGFReference` 是 Unity 客户端网络协议的服务端唯一事实源。项目由官方 `tgfctl v2.2.0` 原子生成，扩展代码没有添加本地 `replace`，也没有复制或改写 TGF 脚手架模板。

当前参考服覆盖：

- WebSocket 连接与标准 Ping/Pong 保活；
- 协议版本及 `ProtocolManifest` 摘要握手；
- TGF 默认 HMAC 登录令牌鉴权和断线续联令牌转发；
- 应用层心跳和时间对齐；
- 已鉴权请求响应；
- 已鉴权服务端主动推送；
- protobuf schema、错误码、稳定消息号和跨端清单的确定性生成。

## 2. 官方事实与固定版本

| 项目 | 固定版本 | 官方依据 | 本项目用法 |
| --- | --- | --- | --- |
| Go | `go1.26.4` | `go version` 与生成项目 `toolchain go1.26.4` | 构建、测试、vet、工具安装 |
| TGF | `v2.2.0` | [TGF v2.2.0 仓库](https://github.com/thkhxm/tgf/tree/v2.2.0) | `go.mod` 直接依赖，无 `replace` |
| tgfctl | `v2.2.0` | `github.com/thkhxm/tgf/v2/cmd/tgfctl@latest` 的公开模块解析结果 | 初始化与 verify 始终复用绝对路径 |
| protoc | `36.0` | [Protocol Buffers v36.0 发布](https://github.com/protocolbuffers/protobuf/releases/tag/v36.0) | 生成描述符和 Go/C# 类型 |
| protoc Win64 资产 | `protoc-36.0-win64.zip` | 官方发布资产摘要 `sha256:510fb2369a4720adb457783768c5e1481a0e1137d9e7694478dfe9b8fe445dc1` | 下载前固定 URL，下载后强制验摘要 |
| protoc-gen-go | `v1.36.11` | [官方 Go protobuf 模块](https://pkg.go.dev/google.golang.org/protobuf@v1.36.11/cmd/protoc-gen-go) | 与项目实际 protobuf 运行库一致 |
| Google.Protobuf C# 运行库 | `3.36.0` | [官方 NuGet 包](https://www.nuget.org/packages/Google.Protobuf/3.36.0) | Unity 生成代码运行库；已核对 `netstandard2.0` 资产 |

实现还逐项核对了 TGF v2.2.0 的公开源码：

- [WebSocket 上下行 envelope](https://github.com/thkhxm/tgf/blob/v2.2.0/rpc/ws.proto)：上行 `WSMessage`、下行 `WSResponse`，请求由 `module + serviceName` 路由，响应携带 `messageType + reqId + code`。
- [网关可达 Args/Reply 与协议常量](https://github.com/thkhxm/tgf/blob/v2.2.0/rpc/tcp.go)：业务 handler 使用 `rpc.Args[T]` / `rpc.Reply[T]`；框架繁忙码为 `-429`。
- [登录编排](https://github.com/thkhxm/tgf/blob/v2.2.0/rpc/gate.go)：`LoginReq` 包含 `Token`、`ResumeToken`，成功响应返回新的 `ResumeToken`。
- [登录令牌校验](https://github.com/thkhxm/tgf/blob/v2.2.0/rpc/login_check.go)：默认 fail-closed，业务必须预签发令牌；本项目没有调用 `WithoutLoginCheck()`。
- [主动推送入口](https://github.com/thkhxm/tgf/blob/v2.2.0/rpc/rpcserver.go)：服务端使用 `SendToGateSync` 把 protobuf 消息发给当前用户。
- [官方 WebSocket robot](https://github.com/thkhxm/tgf/blob/v2.2.0/robot/tcp_client.go)：WebSocket 使用 Ping 控制帧保活，业务请求和响应使用 protobuf envelope。

## 3. 原子生成参数

首次生成命令由 `Tools/TGF/Initialize-TGFReference.ps1` 固定；目标目录必须不存在，脚本不会覆盖现有项目。

| 参数 | 值 |
| --- | --- |
| module | `example.com/tgf/framework-server` |
| profile | `single` |
| data | `none` |
| protocol | `websocket` |
| deploy | `local` |
| security | `dev-generated` |
| tgf-version | `latest`，由工具解析并写成 `v2.2.0` |
| git-init | 未传入 |

生成清单位于 `Server/TGFReference/.tgf-scaffold.json`。本地开发密钥只在 `Server/TGFReference/.env.dev`，该文件已被项目 `.gitignore` 覆盖；脚本和测试均不读取或输出密钥内容。

## 4. 协议清单

TGF v2 的实际线协议以 `module.Method` 字符串路由。下表数字 ID 是跨端协议目录的稳定消息号，用于版本审计、生成和冲突检测，不替代或伪装成 TGF envelope 字段。

| 路由 | 方向 | 请求 ID | 响应/推送 ID | 鉴权 | 消息 |
| --- | --- | ---: | ---: | --- | --- |
| `session.Handshake` | 请求响应 | 1001 | 1002 | 否 | `HandshakeRequest` / `HandshakeResponse` |
| `session.Authenticate` | 请求响应 | 1011 | 1012 | 否 | `AuthenticateRequest` / `AuthenticateResponse` |
| `session.Heartbeat` | 请求响应 | 1021 | 1022 | 否 | `HeartbeatRequest` / `HeartbeatResponse` |
| `game.Echo` | 请求响应 | 2001 | 2002 | 是 | `EchoRequest` / `EchoResponse` |
| `game.RequestPush` | 请求响应 | 2011 | 2012 | 是 | `RequestPushRequest` / `RequestPushResponse` |
| `game.NotificationPush` | 服务端推送 | — | 3001 | 是 | `NotificationPush` |

握手、鉴权和应用心跳是唯一的登录前白名单；游戏路由由 TGF 网关登录态强制保护。

### 错误码分区

| 错误码 | 名称 | 语义 |
| ---: | --- | --- |
| 0 | `ERROR_CODE_OK` | 成功 |
| 1001 | `ERROR_CODE_PROTOCOL_VERSION_UNSUPPORTED` | 协议版本不兼容 |
| 1002 | `ERROR_CODE_MANIFEST_MISMATCH` | 清单摘要不一致 |
| 1003 | `ERROR_CODE_INVALID_ARGUMENT` | 请求参数不合法 |
| 1101 | `ERROR_CODE_AUTHENTICATION_FAILED` | 登录令牌无效或过期 |
| 1102 | `ERROR_CODE_UNAUTHENTICATED` | 当前连接尚未登录 |
| 1404 | `ERROR_CODE_NOT_FOUND` | 目标不存在 |
| 1500 | `ERROR_CODE_INTERNAL` | 安全摘要后的内部错误 |
| -429 | `TGF_GATE_BUSY` | TGF 网关过载，客户端应退避重试 |

业务错误码使用正数；TGF 框架系统错误码保留负数，避免碰撞。每个业务响应的 `Result.code` 必须与 `WSResponse.code` 相等，真实冒烟会验证这一约束。

## 5. 生成链

`Tools/TGF/Generate-TGFProtocol.ps1` 执行以下确定性步骤：

1. 检查 Go `1.26.4`，从官方模块安装并验证绝对路径 `tgfctl v2.2.0`。
2. 下载官方 `protoc 36.0` Win64 资产并校验固定 SHA-256。
3. 把 `protoc-gen-go v1.36.11` 安装到已忽略的 `Tools/TGF/.cache/toolchain`，调用时使用绝对路径；该位置不会被 Unity 清理 `Temp` 的流程干扰。
4. 从 `framework_protocol.proto` 生成 Go 类型和带 source info 的 descriptor set。
5. `cmd/protocolgen` 校验消息类型、路由格式、方向、消息号唯一性、版本和心跳参数。
6. 生成规范化 `ProtocolManifest.json`、摘要文件及 Go 常量。

`Tools/TGF/Test-TGFProtocolDeterminism.ps1` 连续生成两次，并逐文件比较 SHA-256。任何 schema、清单、descriptor 或生成代码漂移都会失败。

需要导出 Unity 客户端协议包时，显式提供输出目录：

```powershell
.\Tools\TGF\Export-TGFUnityProtocol.ps1 -OutputDirectory .\Temp\TGFProtocolCSharp
```

导出包同时包含 C# 类型、schema、descriptor、`ProtocolManifest`、清单摘要、`unity.dependencies.json` 和逐文件 `ProtocolBundle.sha256`。固定的 `Google.Protobuf 3.36.0` 官方包 SHA-256 为 `45fbc1de83dd1915ecb7e90b3b3236d52806cedf2bd1a4f1f3647ddbee127440`；包内已核对 `lib/netstandard2.0/Google.Protobuf.dll`。`Test-TGFUnityProtocolExport.ps1` 连续导出两次并比较全部文件摘要，同时拒绝生成代码中的未本地化英文注释。

当前阶段按职责边界没有写入 `Assets/Game`；Unity 客户端接入阶段应从同一 schema/manifest 生成并校验，而不是手写重复契约。

## 6. 验证命令与证据

完整门禁：

```powershell
.\Tools\TGF\Test-TGFReference.ps1
```

门禁依次执行：

- 脚手架参数和 `.env.dev` Git 忽略检查；
- 双次协议生成确定性检查；
- Unity `Google.Protobuf 3.36.0` 官方 NuGet 包摘要和 `netstandard2.0` 资产检查；
- 双次 Unity 协议包导出确定性检查；
- `go mod tidy`；
- `go test ./...`；
- `go build ./...`；
- `go vet ./...`；
- `go list -m -json github.com/thkhxm/tgf/v2` 来源检查；
- 同一绝对路径的 `tgfctl verify --dir Server/TGFReference`；
- 独立服务器进程与客户端进程的真实 WebSocket 冒烟。

真实冒烟覆盖：

1. `ws://127.0.0.1:8082/ws` 可连接；
2. WebSocket Ping/Pong 控制帧往返；
3. 协议版本和 manifest SHA-256 握手；
4. 错误 manifest 摘要被明确拒绝为 1002；
5. 由本地 `.env.dev` 密钥在冒烟客户端进程内签发 5 分钟短期登录令牌；
6. 无效令牌被明确拒绝为 1101，随后有效令牌通过 TGF `gate.Login` 完成连接身份绑定；
7. 应用心跳往返；
8. 已鉴权 Echo 请求响应；
9. `SendToGateSync` 主动推送及推送序号确认。

通过标记：

- `[TGF_PROTOCOL_DETERMINISTIC]`
- `[TGF_UNITY_DEPENDENCY_READY]`
- `[TGF_UNITY_PROTOCOL_EXPORT_DETERMINISTIC]`
- `[TGF_PROTOCOL_SMOKE_READY]`
- `[TGF_PROTOCOL_PROCESS_SMOKE_READY]`
- `[TGF_REFERENCE_READY]`

## 7. 安全与未验证边界

- `.env.dev` 仅用于本地开发，不能进入 Git、日志、聊天内容或部署镜像。
- 参考服没有伪造真实公网账号系统；生产登录令牌必须由真实身份服务在验证账号后签发。
- 当前本地冒烟使用明文 `ws://`；生产部署必须配置 WSS 证书、域名和密钥管理后再做端到端验收。
- `data=none` 不依赖 Redis/MySQL；本阶段没有宣称 Redis、MySQL、Consul 或分布式集成通过。
- 没有外部平台凭据，未做任何真实平台 SDK 或公网环境集成。
