# Unity 2D Framework 的 TGF 参考服务器

本项目由公开的 `tgfctl v2.2.0` 原子生成，再扩展为 Unity 客户端协议的服务端唯一事实源。

- Go：`1.26.0`，工具链 `1.26.4`
- TGF：`github.com/thkhxm/tgf/v2 v2.2.0`
- 形态：`single`、`data=none`、`protocol=websocket`、`deploy=local`
- 网关：`ws://127.0.0.1:8082/ws`
- 内部 rpcx：`ServicePort=8081`
- 鉴权：默认开启；本地开发密钥只存在于已忽略的 `.env.dev`

## 协议事实源

- `protocol/schema/framework_protocol.proto`：跨端消息结构与业务错误码。
- `protocol/manifest.source.json`：路由、方向、稳定消息号、鉴权要求和传输参数。
- `protocol/ProtocolManifest.json`：规范化生成清单。
- `protocol/ProtocolManifest.sha256`：客户端握手比对的清单摘要。
- `protocol/generated/framework_protocol.pb`：确定性 protobuf 描述符。

## 运行

```powershell
go run .
```

TGF 统一处理 `SIGINT/SIGTERM`，业务 `main` 只等待 `Run()` 返回。

## 生成与验证

从仓库根目录运行：

```powershell
.\Tools\TGF\Generate-TGFProtocol.ps1
.\Tools\TGF\Test-TGFReference.ps1
```

完整来源、协议表、安全边界与验收证据见 `Docs/STAGE6_TGF_CONTRACT_SOURCE.md`。
