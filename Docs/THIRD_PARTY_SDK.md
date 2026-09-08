# 第三方 SDK 接入与物理隔离

本文说明登录、广告与产品埋点的稳定接口、可选供应商包、选择图和构建门禁。架构决策见
[ADR-0007](ADR/0007-第三方SDK按能力物理隔离.md)，精确版本见
[版本矩阵](VERSION_MATRIX.md)。

## 当前范围

首期已经实现以下适配边界：

| 能力 | provider ID | 平台 | 实现 | 可选 UPM 包 |
| --- | --- | --- | --- | --- |
| 登录 | `apple` | iOS | Sign in with Apple / `AuthenticationServices` | `com.tgf.sdk.authentication.apple` |
| 登录 | `play-games` | Android | Google Play Games v2 | `com.tgf.sdk.authentication.play-games` |
| 广告 | `google-mobile-ads` | Android、iOS | Google Mobile Ads | `com.tgf.sdk.advertisements.google-mobile-ads` |
| 产品埋点 | `firebase` | Android、iOS | Firebase Analytics | `com.tgf.sdk.analytics.firebase` |

华为、鸿蒙、TapTap 与 Meta 尚未接入真实 SDK，也没有放入空壳供应商程序集。未来增加它们时应新增独立的
“能力 + 供应商”节点和本地包，不能把实现塞进现有 Google、Apple 包或稳定门面。

仓库默认选择始终是 `sdk-none`。默认 `Packages/manifest.json`、`packages-lock.json`、Composition
和 Player 都不包含上述真实供应商包。

## 分层与依赖方向

```text
HotUpdate / Gameplay
        ↓ 仅依赖稳定门面
IAuthenticationService / IAdvertisementService / IAnalyticsService
        ↓
TGF.Game.SDK.Runtime.AOT（Composite、Disabled、生命周期、激活策略）
        ↓ 由生成的强类型 Composition 显式装配
可选 com.tgf.sdk.<能力>.<供应商> 包
        ↓
官方 Unity SDK、Android 原生库或 iOS 系统框架
```

- `TGF.Game.Contracts.AOT` 只包含普通 DTO、句柄、结果和稳定错误，不暴露厂商对象。
- `TGF.Game.Foundation.AOT` 定义三种能力门面与供应商 SPI。
- `TGF.Game.SDK.Runtime.AOT` 不引用任何真实厂商 SDK。
- `BootstrapCompositionRoot` 只引用 `TGF.Game.SDK.Composition.AOT`；它不会扫描程序集，也不会按字符串反射创建实现。
- `GameContext.Authentication`、`GameContext.Advertisements` 与 `GameContext.Analytics` 是业务入口。

## 稳定运行语义

### 登录

`AuthenticationRequest` 通过 `SdkProviderId` 明确路由。一个 Composition 内可以同时存在多个登录
provider，但认证界面全局单飞。成功结果只返回平台主体 ID 与供后端验证的短生命周期凭据：

- Apple：identity token 与 authorization code；
- Play Games：server authorization code。

这些凭据不等于游戏会话。客户端必须把它们交给受信后端验签或交换，后端再签发游戏自己的 Session。
禁止在日志、异常、PlayerPrefs、遥测或构建产物中记录凭据正文。

### 广告

广告使用中立广告位、格式和一次性句柄。首期 Google Mobile Ads 适配器实现插屏与激励广告：

- 同一广告位与格式的加载单飞；
- 全屏展示全局单飞；
- 只有厂商奖励回调确认后 `RewardEarned` 才能为真；
- 原生展示已经提交后，调用方取消不会伪造成“广告未展示”。

App ID 和广告单元 ID 由产品配置显式提供。适配包不内置测试 ID，也不会在配置缺失时返回本地成功。

### 产品埋点

`AnalyticsEvent` 只接受不可变的 String、Int64、Double、Boolean 参数快照，不允许 `object` 或可变字典
跨越 AOT 边界。`Enqueue` 只表示进入本地有界队列；`FlushAsync` 只表示各 sink API 已接受事件，不代表
控制台或服务端已经观察到数据。

Firebase 适配器会在发送前执行官方命名、参数数量和长度限制。布尔值固定映射成 Int64 `0/1`。

### 生命周期与失败

基础服务先初始化，随后按 vendor、adapter、facade 的拓扑初始化 SDK，最后才启动 HotUpdate；关闭严格反序。
部分初始化失败时仍会关闭整个 SDK 图，阻止晚到回调重新完成业务请求。
未选择、配置缺失、平台不支持、激活未获准或供应商失败均返回 `ThirdPartySdk` 分类的稳定错误；不回退为
本地登录、假广告或假埋点成功。

广告和埋点默认使用 `DefaultDenySdkActivationPolicy`。框架初始化只建立不触发厂商 API 的 dormant 状态；
产品必须在用户同意、年龄、地区与隐私策略均满足后，通过自己的 `ISdkActivationPolicy` 显式放行，厂商
初始化才延迟发生。策略必须先更新查询结果，再从 Unity 主线程发布 `ActivationChanged`。撤回许可会立即清空
未发送埋点、失效已加载广告句柄并销毁 provider 持有的广告对象；Firebase 同时关闭采集。业务也可以调用
`DiscardPendingEvents` 主动清理队列。登录不受广告/埋点同意状态隐式控制。

## 选择、解析与锁定

事实源位于 `ThirdPartySdk/`：

- `catalog/sdk-catalog.json`：能力基数、节点、传递依赖、平台、冲突声明、官方工件与指纹；
- `selections/*.json`：一个目标平台直接选择的 provider 与逻辑配置引用；
- `locks/*.sdk-lock.json`：确定性解析结果、`requiredBy`、manifest 根、官方工件和 Composition 图。

已提交选择：

| selection | 目标 | 登录 | 广告 | 埋点 |
| --- | --- | --- | --- | --- |
| `sdk-none` | 任意 | 无 | 无 | 无 |
| `sdk-google-android` | Android | Play Games | Google Mobile Ads | Firebase |
| `sdk-apple-google-ios` | iOS | Apple | Google Mobile Ads | Firebase |

共享依赖按当前剩余能力重新计算。例如移除 Play Games 后，如果广告或 Firebase 仍需要 EDM4U，唯一的
EDM4U 根会保留；当最后一个引用者移除后才从 manifest 和 lock 中消失。Firebase App 只属于 Firebase
子图，不会因为其他 Google 功能存在而被保留。

## 受控切换流程

以下示例激活 Android 选择。建议每个 SDK 组合使用独立 Git worktree；不要让两个 Unity 进程同时处理同一项目。

1. 复算或验证选择锁：

   ```powershell
   pwsh -NoProfile -File Tools/SDK/Resolve-SdkSelection.ps1 `
     -SelectionPath ThirdPartySdk/selections/sdk-google-android.json `
     -VerifyLockPath ThirdPartySdk/locks/sdk-google-android.sdk-lock.json
   ```

2. 从 catalog 中的官方 HTTPS 地址恢复工件，并按长度与 SHA-256 复验：

   ```powershell
   pwsh -NoProfile -File Tools/SDK/Restore-SdkArtifacts.ps1 `
     -LockPath ThirdPartySdk/locks/sdk-google-android.sdk-lock.json
   ```

3. 先获取只读 Plan。保存结果中的 `apply.expectedManifestSha256`：

   ```powershell
   pwsh -NoProfile -File Tools/SDK/Sync-SdkManifest.ps1 `
     -LockPath ThirdPartySdk/locks/sdk-google-android.sdk-lock.json
   ```

4. 使用刚才的摘要执行 CAS 写入。摘要已漂移时工具拒绝覆盖：

   ```powershell
   pwsh -NoProfile -File Tools/SDK/Sync-SdkManifest.ps1 `
     -LockPath ThirdPartySdk/locks/sdk-google-android.sdk-lock.json `
     -Apply `
     -ExpectedManifestSha256 <上一步摘要>
   ```

5. 启动新的 Unity Editor 进程完成 UPM Resolve。同步器从不伪造或直接写
   `Packages/packages-lock.json`。再次运行 Plan，只有 `packagesLock.state=root-set-matches` 才能继续。

6. 由产品集成层按 `SdkCompositionGenerator.CreateVerifiedPlan` 返回的强类型 provider 顺序：

   - 写入与计划完全一致的 Composition asmdef；
   - 从项目配置创建真实 provider、Composite 和 Disabled 能力；
   - 把每个 `project-config:*` 引用绑定到项目内受控配置文件；
   - 调用 `WriteMaterializationReceipt` 记录配置路径与摘要；
   - 原生插件库存变化后，在新 Editor 进程确认重启门禁。

   生成的 C# 必须直接调用各 provider 的公开工厂。禁止反射、字符串服务定位器，禁止把令牌、私钥、
   OAuth client secret 或签名凭据写入配置和收据。配置不完整时应停止构建。

7. 构建进程显式提供同一锁的三项证明：

   ```powershell
   $env:TGF_SDK_LOCK_PATH = 'ThirdPartySdk/locks/sdk-google-android.sdk-lock.json'
   $env:TGF_SDK_SELECTION_ID = 'sdk-google-android'
   $env:TGF_SDK_GRAPH_SHA256 = '<lock 中的 sdkGraphSha256>'
   ```

   三项必须全部提供或全部省略。全部省略只允许 `sdk-none`；部分提供、目标不符或任意摘要漂移都会失败关闭。

返回默认状态时，对 `sdk-none.sdk-lock.json` 重复 Plan + CAS Apply，让 Unity 重新 Resolve，然后运行默认库存门禁。

## 平台配置要点

### Apple 登录

- 使用系统 `AuthenticationServices.framework`，最低版本和签名能力由项目发布策略决定；
- iOS 导出后处理器只在当前 selection 明确包含 `apple` 时加入 framework 与 Sign in with Apple entitlement；
- nonce、state、token 与 code 均采用有界协议，重复/未知关键字段和超长响应失败关闭；
- 最终验证必须在 macOS/Xcode、合法签名身份与真实设备上完成。

### Google Play Games

- 使用 v2 `PlayGamesPlatform` API，不使用旧 Google Sign-In 或 Games v1；
- 自动认证失败后才允许进入显式手动认证；
- 登录成功后请求 server authorization code，由游戏后端完成交换；
- Play Games 平台身份不等于游戏账户。

### Google Mobile Ads

- Android 和 iOS App ID、广告单元 ID 分开配置；
- App ID 的原生 manifest/Info.plist 设置仍由受控官方包同步流程负责；
- 框架初始化不调用厂商；通过产品激活策略后的首次 Load 才初始化 GMA。无填充、加载、展示和奖励未确认分别归一为稳定错误。

### Firebase Analytics

- Firebase App 与 Analytics 必须保持 `13.16.0` 同版本；
- 包内 Android library manifest 与 iOS 后处理会在原生启动前关闭自动采集，获得许可后的首次 Flush 才初始化并显式开启；
- Android 需要 `google-services.json`，iOS 需要 `GoogleService-Info.plist`；缺失时不得创建伪默认 App；
- 关闭和初始化回滚会重新禁用采集并释放默认 App 引用。

## 构建与审计

构建前门禁会同时验证 selection、graph、catalog、lock、manifest、packages-lock、Composition、物化收据、
目标平台和当前 Unity 插件库存。`BuildManifest.json` schema 2 记录：

- `sdkSelectionId`、`sdkGraphSha256`；
- 实际 `Packages/manifest.json` 与 `packages-lock.json` 摘要；
- 排序后的 capability/provider ID。

成功 Player 构建后，审计器在所有供应商后处理完成后扫描最终文件、压缩包条目和二进制文本指纹，验证已选择
provider 存在且未选择 provider 缺席。Windows 可分发闭包包含根目录 EXE/DLL/PDB 与 `<name>_Data/**`，
明确排除 `BackUpThisFolder_ButDontShipItWithYourGame` 和 `BurstDebugInformation_DoNotShip` 诊断目录，避免
把不可分发备份误判为正式包。结果写入：

```text
Artifacts/SdkAudit/<profile>/<selection>/<manifest-sha>/sdk-audit.json
Artifacts/BuildReports/<profile>/<selection>/<manifest-sha>/build-report.json
```

同一 Profile 的不同 SDK 图不会互相覆盖。BuildReport 同时记录 SDK lock/catalog/manifest/packages-lock 和
SDK audit 摘要。

受控 Build、CI、HybridCLR、YooAsset 与 DOTween Unity 入口会在日志落盘后、校验或发布前调用
`UnityEvidenceSecurity.psm1`，原子遮蔽 Unity CLI 的 access token、许可密码/序列号、Bearer header 等
命令行敏感值。脱敏即使在 Unity 失败时也位于 `finally` 路径；原始敏感日志不得上传、归档或作为验收证据。

## 最小验证

```powershell
pwsh -NoProfile -File Tools/SDK/Test-SdkTooling.ps1
pwsh -NoProfile -File Tools/SDK/Test-SdkDefaultInventory.ps1
pwsh -NoProfile -File Tools/Validation/Test-UnityEvidenceSecurity.ps1
unity run . --timeout 1800 --non-interactive --format json -- -nographics
unity test . --mode EditMode --filter TGF.Game.Tests.EditMode.ThirdPartySdk --timeout 1800 --non-interactive --format json
unity test . --mode PlayMode --filter TGF.Game.Tests.PlayMode.ThirdPartySdk --timeout 1800 --non-interactive --format json
```

每个非默认选择还必须完成目标平台 IL2CPP Player 构建、最终产物审计和真实设备回调。Android 的物理设备、
iOS 的 macOS/Xcode/签名/设备，以及真实 Apple/Google/Firebase 项目和账号均不可由 Editor 测试替代。

## 新增供应商检查表

1. 从官方文档确认当前版本、最低 OS、Unity/Gradle/Xcode 要求、弃用接口和许可证。
2. 为每个能力建立独立 catalog provider 节点；跨能力共享项只能建成显式传递节点。
3. 新建独立 `LocalPackages/com.tgf.sdk.<能力>.<供应商>`，并把厂商引用限制在该包的 asmdef。
4. 公共 DTO 不出现厂商类型、可变字典、原生句柄或秘密。
5. 补齐取消、晚到回调、重复回调、初始化回滚、关闭幂等、隐私激活和稳定失败映射。
6. 增加 inclusion 与 exclusion 两向产物指纹；仅验证“选中时存在”不够。
7. 生成 selection 与规范 lock，验证增量移除、共享依赖保留和归零卸载。
8. 完成 Editor、EditMode、PlayMode、架构扫描、目标 IL2CPP、最终包审计与设备验证，再提升版本矩阵状态。
