# Firebase Analytics 可选适配包

本包仅在 SDK selection 显式选中 `analytics.firebase` 后由根 `Packages/manifest.json`
以本地路径装入。它不修改默认 `sdk-none` 的 `Packages`、`Assets` 或 Build Profile。

## 固定依赖与平台边界

- 直接 UPM 依赖为 `com.google.firebase.app@13.16.0` 与
  `com.google.firebase.analytics@13.16.0`；两者必须保持同版本。
- Firebase App 上游还依赖 EDM4U。选择图必须将它与其他 Google/Firebase 能力归一为
  唯一的 `com.google.external-dependency-manager@1.2.189`，不能保留多个 resolver。
- 运行时程序集在 `Android`、`iOS` 与 Editor 中编译，使 Editor 能验证强类型 Composition 与官方 API；
  Editor 初始化始终返回平台不支持，不能构成 Firebase Analytics 真实送达证据。Windows、macOS、Linux
  和 WebGL Player 不装配本 sink。
- Firebase App 13.16.0 的 Android 引用固定为
  `firebase-common:22.2.0`、`firebase-analytics:23.2.0`、
  `play-services-base:18.10.1` 与 `firebase-app-unity:13.16.0`；Analytics
  再引用 `firebase-analytics-unity:13.16.0`。iOS 分别引用
  `Firebase/Core@12.18.0` 与 `Firebase/Analytics@12.18.0`（或同版本官方
  Swift Package 的 `FirebaseCore` 与 `FirebaseAnalytics`）。这些引用由官方
  Firebase UPM 包的 `AppDependencies.xml`、`AnalyticsDependencies.xml` 提供，
  适配器不复制或改写它。

## 装配与隐私门禁

Composition 必须调用 `FirebaseAnalyticsAdapterFactory.Create(policy)` 并把返回实例放在
Analytics Composite 之前初始化。框架初始化只注册许可变化，不触发 Firebase 全局初始化；获得许可后的
首次 Flush 才检查 `FirebaseApp.CheckAndFixDependenciesAsync()` 并读取 `FirebaseApp.DefaultInstance`。

`ISdkActivationPolicy` 是唯一运行时激活门禁。缺少明确许可时，初始化和发送均以
`SdkActivationNotAllowed` fail-closed，绝不回退为 Disabled 服务或伪造送达。成功返回
仅表示 Firebase API 已接收事件，不表示控制台或服务端已经观察到事件。

本包在 Firebase 初始化前强制关闭自动采集：Android library manifest 写入
`firebase_analytics_collection_enabled=false`；iOS 构建后处理在最终 SDK audit 前把 `Info.plist` 的
`FIREBASE_ANALYTICS_COLLECTION_ENABLED` 写为 `false`。获得激活许可后，adapter 才调用
`SetAnalyticsCollectionEnabled(true)`；撤回许可、关闭或回滚时重新设为 `false`，Composite 同时清空
未发送事件。缺少
`google-services.json` 或 `GoogleService-Info.plist` 时，默认 App 创建会归类为
`SdkProviderNotConfigured`，不能宣称可用。

## 参数映射

`AnalyticsParameter` 仅映射 String、Int64、Double、Boolean；Boolean 固定映射为 Int64
`1` 或 `0`，不使用 `object`、可变字典或反射。事件与参数名均在调用 Firebase 前按其
40 字符和保留前缀规则校验；字符串参数限制为 100 字符，单个事件限制为 25 个参数。
