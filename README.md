# Unity 6.5 2D 游戏框架

本仓库依据 [Unity 6.5 2D 游戏框架搭建指南](Docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md) 实施，固定编辑器为 Unity `6000.5.10f1`，Unity CLI 为 `1.0.0-beta.6`。阶段 1–9 的框架代码、生成器、测试程序集和构建入口已经落入仓库；最终状态仍以本轮全量生成、测试、四目标 IL2CPP 构建与对应冒烟证据为准，未执行的门禁不会被描述为通过。

## 已落地范围

- 稳定 AOT 层包含 Contracts、Foundation、显式 Composition Root、结构化日志、平台、存档、本地化、资源、TGF 网络与性能服务。
- HybridCLR 固定六个真实 HotUpdate 程序集：Entry、Gameplay、Activities、UI、NetworkHandlers、ConfigGenerated；AOT 不引用其具体类型。
- YooAsset 固定六包：Bootstrap、Code、Config、Localization、Content、Platform；包含下载、版本账本、原子切换、上一稳定版本回滚和 Lease 生命周期。
- Luban、uGUI/TMP、Input System、Cinemachine、2D Animation、MessagePack 存档迁移、伪本地化与 Noto Sans SC 资源均有确定性生成或静态门禁。
- DOTween Pro/Core 由持证开发机的一次性官方 Setup 配置包自动供给到新项目，只进入 Presentation AOT；公开仓库不含付费字节，缺少合法本机包时标准构建明确失败。
- TGF `v2.2.0` 契约可确定性同步；AOT HTTP/WebSocket、握手、鉴权、心跳、超时、取消、乱序、重连和 WebGL `.jslib` 传输已实现。Bootstrap 组合根会依据运行时 `BuildManifest.json` 创建真实 TGF 服务或明确的“未配置”服务，不再使用延后接入占位。
- Jobs/Burst 是默认性能实现；空间查询、Grid A* 与 FlowField 已落地。Entities 保持默认关闭，商业 A* Pro 通过显式不可用门禁与内置实现隔离。
- 阶段 9 提供六个 Build Profile、运行时发布身份、统一完整构建入口、Windows/Android/WebGL/iOS 冒烟入口、矩阵 CI、LFS 完整性检查和可追踪归档。
- 第三方 SDK 层提供登录、广告与产品埋点稳定门面；Apple、Play Games、Google Mobile Ads 与 Firebase 以独立可选 UPM 包接入，默认 `sdk-none` 不携带任何厂商依赖。

架构与专题说明：

- [TGF Framework 正式菜单与 Agent 开发约束](Docs/FRAMEWORK_MENU.md)
- [开发规划与完成定义](Docs/DEVELOPMENT_PLAN.md)
- [版本与兼容性矩阵](Docs/VERSION_MATRIX.md)
- [架构契约](ARCHITECTURE.md)
- [构建、签名与平台冒烟](BUILD.md)
- [资源管线](Docs/RESOURCE_PIPELINE.md)
- [热更新构建与回滚](Docs/HOT_UPDATE.md)
- [TGF 网络客户端](Docs/NETWORK_TGF.md)
- [AOT 性能采样与验收](Docs/PERFORMANCE_AOT.md)
- [结构化日志、遥测与运行证据](Docs/OBSERVABILITY.md)
- [第三方 SDK 接入与物理隔离](Docs/THIRD_PARTY_SDK.md)

## 本机入口

在 Unity Editor 中优先使用菜单 `TGF Framework/打开框架控制台`。它集中提供依赖初始化、
DOTween Pro 自动供给、代码与数据生成、HybridCLR/YooAsset 和 Player 正式构建，并把验证、Demo 与
性能证据隔离到单独分区。菜单架构和扩展规则见
[TGF Framework 正式菜单开发指南](Docs/FRAMEWORK_MENU.md)。

检查项目与锁定编辑器：

```powershell
unity projects info . --non-interactive --format json
unity modules list 6000.5.10f1 --non-interactive --format json
```

执行 Editor 编译和全部测试：

```powershell
unity run . --timeout 1800 --non-interactive --format json -- -nographics -accept-apiupdate
unity test . --mode EditMode --timeout 1800 --non-interactive --format json
unity test . --mode PlayMode --timeout 1800 --non-interactive --format json
```

从 HybridCLR、运行时清单和六包开始执行完整 Windows 构建：

```powershell
pwsh -NoProfile -File Tools/Build/Invoke-FrameworkBuild.ps1 `
  -ProfileId development-windows `
  -PackageVersion local-validation
```

干净工作区的整条 CI 门禁入口为：

```powershell
pwsh -NoProfile -File Tools/CI/Invoke-FrameworkCI.ps1 `
  -ProfileId development-windows `
  -PackageVersion local-validation
```

Unity CLI `1.0.0-beta.6` 仍是实验版本；自动化只接受该精确版本、显式项目路径并依赖结构化退出码，不兼容更早版本，也不解析人类可读进度文本。

## 尚未解除的外部门禁

- DOTween Pro/Core 与 A* Pathfinding Project Pro 必须由用户提供合法授权资产；公开仓库不会重新分发付费本体。DOTween 已建立[本机自动供给与 AOT 边界](Docs/DOTWEEN_PRO_LOCAL_SETUP.md)，Windows IL2CPP/AOT 与真实 Player smoke 已有本轮入口；Android、WebGL、iOS 仍须分别完成目标构建和平台冒烟。
- Android 最终设备冒烟需要一台显式选择且已授权的物理设备；模拟器不能替代。
- iOS 最终签名、Xcode 编译、设备冒烟和目标设备性能采样需要 macOS、完整 Xcode、签名身份与真实 iOS 设备；Windows 只能生成并静态校验 Xcode 工程。

测试数量、Player 构建结果和冒烟结果不在本文预填。请以本轮生成的 `Artifacts/TestResults/`、`Artifacts/BuildReports/`、`Artifacts/Archives/` 与 `Logs/` 为唯一运行证据。
