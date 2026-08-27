# 阶段六网络客户端验收

## 已实现目标

- 服务端唯一事实源到 Unity 的确定性同步与逐文件 SHA-256 校验。
- 所有客户端生成物位于 `Assets/Game/Generated/Network/{Contracts,MessageIds,ErrorCodes,Codec}` 与根清单，借助 `asmref` 明确归属 AOT 网络契约程序集，禁止手改或泄漏到 `Assembly-CSharp`。
- `Google.Protobuf 3.36.0` 精确依赖锁、官方包摘要校验和 `netstandard2.0` 资产检查。
- AOT TGF protobuf 包络、GZip、防超长帧、请求关联、乱序响应、超时、取消、业务码与 `-429` 背压分类。
- 清单握手、随机 nonce 回显、临时凭据边界、鉴权、内存恢复令牌、应用心跳、指数退避重连和类型化推送。
- 桌面/Android `ClientWebSocket`、通过 `ITgfHttpClient` 正式门面接入的跨平台 `UnityWebRequest` HTTP、WebGL 浏览器 WebSocket `.jslib` 真桥接；HTTP 取消、超时与传输故障独立分类。
- HotUpdate Echo 与 NotificationPush 示例，程序集只依赖 AOT 稳定网络契约。
- `FrameworkHotUpdateEntry` 只在 `IGameContext.Network is ITgfNetworkClient` 时显式创建
  `EchoNetworkHandler` 与 `NotificationPushHandler`；未配置网络会记录
  `[STAGE4_NETWORK_NOT_CONFIGURED]` 后继续离线启动，绝不伪造已连接状态。
- EditMode 单元测试与 PlayMode 真实参考服联调入口。
- 令牌、JWT 和端点的统一日志脱敏。

## 验收矩阵

| 验收项 | 自动化入口 | 通过标准 |
| --- | --- | --- |
| 协议导出确定性 | `Sync-TGFUnityProtocol.ps1 -Check` | 指南目录拓扑、文件字节、Unity 元数据、Manifest SHA、Bundle 索引、依赖锁全部一致，旧目录不存在 |
| NuGet 干净恢复 | `Test-NuGetCleanRestore.ps1` | 全依赖从清单恢复，Google.Protobuf 目录存在 |
| 依赖来源 | `Test-TGFUnityDependency.ps1` | 官方 nupkg SHA 和 netstandard2.0 DLL 一致 |
| 非 Unity 静态门禁 | `Test-TGFUnityClientStatic.ps1` | 无占位成功、无敏感字面量、HotUpdate 无禁止引用，桌面与 WebGL 条件源码均为零编译错误 |
| WebGL 桥接静态链接 | `Test-TGFWebGLBridge.ps1` | Unity 随附 Emscripten 能解析 `.jslib` 符号、宏和回调签名 |
| 非 Unity 参考服准备 | `Test-TGFUnityIntegration.ps1 -PrepareOnly` | 服务端进程冒烟、短期凭据文件边界和清理通过 |
| EditMode | `TGF.Game.Tests.EditMode.Stage6` | 编解码、错误码、乱序、重复响应、HTTP 取消分类、超时、调用方取消、恢复重连、重连耗尽、鉴权拒绝、心跳超时、推送、坏清单和脱敏全部通过 |
| PlayMode 真实联调 | `Test-TGFUnityIntegration.ps1` | 握手、鉴权、心跳、Echo、RequestPush、Push 全部通过 |
| WebGL 平台编译 | Unity WebGL 脚本编译/Player 构建 | C# P/Invoke 与 jslib 符号解析，无假成功回退 |

## Unity 独占时段待执行

在其他代理完全退出 Unity 后执行：

```powershell
& 'E:\unity\Editor\6000.5.10f1\Editor\Unity.exe' `
  -batchmode -nographics -projectPath 'E:\aiproject\UnityProject\Framework' `
  -runTests -testPlatform EditMode `
  -assemblyNames TGF.Game.Tests.EditMode.Stage6 `
  -testResults 'E:\aiproject\UnityProject\Framework\Temp\stage6-editmode.xml' `
  -logFile 'E:\aiproject\UnityProject\Framework\Temp\stage6-editmode.log'

& Tools/TGF/Test-TGFUnityIntegration.ps1
```

随后应至少执行一次 WebGL 脚本编译或 Player 构建，以验证 `.jslib` 链接；Android 应执行 IL2CPP 脚本编译或最小 Player 构建，确认 `ClientWebSocket` 与 Google.Protobuf 的 AOT 保留。若本机缺少对应 Build Support，应如实记录为环境阻塞，不能把 Editor 编译替代为平台已通过。

## 明确未宣称完成

- 未接入真实外部身份提供商；参考服只使用 dev-generated 本地短期凭据。
- 未部署生产公网 WSS、证书、反向代理、限流集群或跨区容灾。
- 未声明浏览器可主动发送 WebSocket Ping；WebGL 客户端存活检测使用应用心跳。
- 未把本地 `ws://127.0.0.1` 结果外推为生产网络质量结论。
