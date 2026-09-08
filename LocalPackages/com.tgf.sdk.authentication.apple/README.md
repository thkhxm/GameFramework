# TGF Apple 登录适配包

这是一个仅在明确选择 `sdk.authentication.apple` 的 iOS 工作区中加载的本地 UPM 包。

- 运行时 adapter 只实现中立的 `IAuthenticationProviderAdapter`，成功结果仅包含供后端立即验签的 Apple identity token 与 authorization code；它不会创建或伪造游戏 Session。
- adapter 在 Editor 中参与 Composition 与协议编译验证，但原生桥不可用时初始化明确失败；Editor 结果不代表 iOS 能力可用。
- 调用方必须提供后端签发的一次性 `nonce` 和 `state`。原生桥与 C# 两侧都会校验请求 ID、state、长度、白名单 JSON 和一次终态；取消后保留事务直到原生终态或有界收口。
- Xcode 后处理器只接受 `TGF_SDK_LOCK_PATH`、`TGF_SDK_SELECTION_ID` 和 `TGF_SDK_GRAPH_SHA256` 的一致证明。锁必须声明 `target=ios` 且唯一包含 `sdk.authentication.apple`，否则构建失败。
- 后处理器向 `UnityFramework` 加入 `TGFAppleSignInBridge.mm` 与 `AuthenticationServices.framework`，并向主目标配置 `com.apple.developer.applesignin = [Default]`。未安装该包时后处理器物理不存在。

可执行本包的静态自验证：

```powershell
pwsh -NoProfile -File LocalPackages/com.tgf.sdk.authentication.apple/Tools/Test-AppleAuthenticationPackage.ps1
```

该验证不替代 macOS/Xcode 编译、codesign、Apple Developer capability/provisioning profile、后端 JWS/nonce/state 验签或 iOS 真机认证验收。
