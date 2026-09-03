# Google Play Games 认证适配包

本包只在选择图包含 `sdk.authentication.play-games` 时，与官方 Google Play Games Unity plugin `2.2.1`
一同进入工作区。默认 `sdk-none` 不引用本包或上游插件。

- 只使用 Play Games v2 `PlayGamesPlatform` API，不兼容或回退到旧 Google Sign-In/Games v1。
- 成功结果包含平台主体 ID 和一次性 server authorization code；游戏后端必须完成交换并签发自己的 Session。
- 自动认证失败后才进入显式手动认证；进程级认证界面全局单飞，取消后的晚到回调不能完成新请求。
- 运行时程序集在 Android 与 Editor 中编译，以验证官方 API 和强类型 Composition；Editor 初始化始终返回平台不支持，不构成真实登录证据。
- 包内不包含 OAuth client secret、账号配置或本地成功替代。

PGS v2 没有受支持的原生登录取消 API。若取消或关闭后系统永久不返回回调，进程级单飞门保持关闭，避免重叠
打开第二个原生登录界面；应用进程重启后状态自然清零。该保守策略会牺牲同进程再次登录能力，必须在真机故障
注入中持续观察。

最终验收必须使用已配置 Play Games Services、OAuth Web client、受信后端和已授权 Android 真机完成。
