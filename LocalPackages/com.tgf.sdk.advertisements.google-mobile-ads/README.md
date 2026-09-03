# Google Mobile Ads provider 包

本包只包含 TGF 的中立广告 SPI 适配代码，不包含 Google Mobile Ads 二进制、原生库、EDM4U、App ID 或广告位配置。

只有 SDK selection 明确选中本包，并由受控同步流程同时提供官方 `com.google.ads.mobile` `11.4.0` 工件后，才允许把本包加入当前 Unity 工作区。不要直接把本包或上游 `.unitypackage` 常驻写入默认 `Packages/manifest.json`。

`GoogleMobileAdsAdapterFactory` 需要显式传入：

- 当前目标的 Google Mobile Ads App ID 与广告位映射；
- 允许广告激活的 `ISdkActivationPolicy`。

框架初始化只验证产品配置，不调用 `MobileAds.Initialize`；通过激活策略后的首次 Load 才延迟初始化厂商。
撤回许可会使既有句柄失效、销毁已加载对象，并以代际阻止撤回前的晚到 Load 在重新放行后复活。配置缺失、
未允许激活、非 Android/iOS 目标、加载取消或晚到回调都会 fail-closed；包内不会提供测试广告位或本地成功替代。
原生 present 提交后，普通调用方取消不会伪造终态；服务关闭则会把丢失回调收敛为结果未知并释放对象，避免
Bootstrap 永久等待。
运行时程序集会在 Editor 中参与 Composition 与 API 编译验证，但 Editor 永远不被视为真实移动端平台。
