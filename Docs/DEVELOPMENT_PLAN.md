# Unity 6.5 2D 游戏框架开发规划

## 1. 项目目标

本项目以 Unity `6000.5.10f1` 为固定编辑器基线，构建一套面向中小型至中大型 2D 游戏的长期维护框架。最终结果必须同时满足：

1. 以 IL2CPP 和稳定 AOT 层承载启动、资源、平台、网络传输、存档、日志与性能内核。
2. 以 HybridCLR 提供可控的业务代码热更新，以 YooAsset 提供独立的资源、配置和代码包更新。
3. 以 GameObject/MonoBehaviour 和纯 C# 为默认开发主线，只在性能证据支持时把批量计算迁移到 Jobs/Burst。
4. 保持 HotUpdate 到 AOT 的单向依赖，禁止 AOT 引用 HotUpdate 具体类型。
5. Entities 默认关闭；只有明确需求、性能证据、官方版本核验和专用 ADR 同时成立时，才建立独立 AOT World。
6. 所有阶段提供可运行结果、自动验证、中文文档、可追踪提交和可回滚产物。

目标不会因授权资产、设备或平台环境缺失而缩小。外部条件不足时保留完整验收项并明确阻塞，不以替代品冒充通过。

## 2. 已确认基线

核验日期：2026-08-27。

| 项目 | 当前结果 | 约束 |
| --- | --- | --- |
| Unity CLI | `1.0.0-beta.6`，本机可执行 | 官方仍标记为实验性；入口只接受该精确版本并使用结构化退出码 |
| Unity Editor | `6000.5.10f1` | 所有 Profile、包和生成物以该完整补丁版本为基线 |
| 平台模块 | Windows IL2CPP、Android + SDK/NDK/JDK、WebGL、iOS Build Support | Windows 可构建四个 Unity 目标；iOS 最终签名/设备门禁必须转入 macOS/Xcode |
| 项目模板 | Universal 2D `6.1.5` | 仅作为 URP 2D 种子；实际包版本以 manifest/lock 为准 |
| 性能工具 | Memory Profiler `1.1.12`、Profile Analyzer `1.4.0` | manifest/lock 已精确一致；Editor 导入、目标采样和证据仍须分别核验 |

完整依赖状态见 [VERSION_MATRIX.md](VERSION_MATRIX.md)。

## 3. 不可降级的架构门禁

- AOT 程序集不得引用 `TGF.Game.HotUpdate.*`。
- HotUpdate 程序集不得引用 Entities、Burst、Jobs、Collections、Mathematics 或性能实现程序集。
- HotUpdate 与性能层只交换普通命令、DTO 和只读快照，不暴露 `Entity`、`World`、原生容器或 `JobHandle`。
- 不引入第三方 DI 容器；所有服务只在 `BootstrapCompositionRoot` 显式装配。
- YooAsset 是唯一主资源系统；Localization 的间接 Addressables 依赖不授权业务直接使用 Addressables。
- 新框架异步 API 使用 UniTask，并覆盖取消、错误分类和生命周期收口。
- Build Profile 编译符号、运行时 `BuildManifest.json` 和实际平台必须三方一致；任何漂移都 fail closed。
- 所有第三方依赖先确认准确版本、官方来源、安装方式与兼容限制。
- 付费资产未提供时只保留合法接入门禁和阻塞状态，不伪造、替换或重新分发。

## 4. 阶段目标与当前实现

下表的“已落地”只描述仓库实现，不替代本轮最终运行证据。测试数量、Player 构建和冒烟结论必须从 `Artifacts/` 与 `Logs/` 读取。

| 阶段 | 完成定义 | 当前实现 | 尚需本轮或外部证据 |
| --- | --- | --- | --- |
| 0 兼容矩阵 | 固定版本可安装、编译、生成、构建 | Editor/CLI/模块、包清单、锁定脚本和官方来源记录已建立 | 四目标 IL2CPP 与平台冒烟；授权资产门禁 |
| 1 项目骨架 | Bootstrap → Launcher、asmdef、项目设置、架构扫描 | URP 2D、Input、TMP、两个永久场景、架构 fail-closed 扫描已落地 | 纳入最终全量回归 |
| 2 AOT 基础 | Contracts、Foundation、GameContext、日志、状态机、组合根 | 服务生命周期、错误分类、结构化身份和显式装配已落地 | 纳入最终全量回归与 Player 启动 |
| 3 资源/热更新 | 六包、Generate All、元数据、下载、版本、回滚 | 六个真实 HotUpdate 程序集、六个 YooAsset 包、CodePackage、账本和回滚已落地 | 四目标 Generate All/SBP；同一 Player v1/v2 代码替换 |
| 4 配置/表现 | Luban、UI、输入、摄像机、动画、Tween 边界 | Luban、UI/Input/Cinemachine/2D Animation、内置回退，以及 DOTween 一次性官方 Setup 配置包、自动供给、Presentation AOT 适配器、生命周期和 Windows Player smoke 已落地 | DOTween Android、WebGL、iOS 目标构建与平台冒烟仍待完成 |
| 5 存档/本地化 | AOT 安全存档、迁移、原子写入、语言表、伪本地化 | MessagePack 源生成、CRC、临时文件/备份恢复、两版迁移、YooAsset StringTable 与 Noto Sans SC 门禁已落地 | 纳入最终全量回归与 IL2CPP 裁剪验证 |
| 6 TGF 网络 | 契约生成、AOT HTTP/WebSocket、HotUpdate handler | TGF `v2.2.0` 契约、Google.Protobuf、桌面/Android/WebGL 传输、真实运行时工厂和明确未配置分支已落地 | 真实参考服联调和各 Player 平台链接验证 |
| 7 Jobs/Burst | 性能 Facade、真实批量样例、可复现报告 | 默认 Jobs/Burst 服务、空间查询、确定性快照和严格性能证据脚本已落地 | Editor 基准与真实目标设备 Profiler/Memory/Profile Analyzer 数据 |
| 8 可选 Entities | 默认关闭且不改变 HotUpdate 协议 | 独立受 define 约束的 AOT 边界和关闭门禁已落地；内置 Grid A*/FlowField 提供默认寻路 | A* Pro 合法资产受阻塞；Entities 未满足启用前提，按设计不安装 |
| 9 CI/发布 | 干净生成、测试、构建、冒烟、归档、回滚 | 六 Profile、双清单、完整构建入口、四平台冒烟脚本、矩阵 CI、LFS 和逐文件哈希归档已落地 | 执行全部目标并保存最终证据；外部设备门禁按平台完成 |

## 5. 发布准备与运行时身份

一次发布使用唯一 `PackageVersion`，顺序固定为：

```text
HybridCLR Generate All
→ 生成 BuildManifest
→ 生成 CodePackage 与六包 YooAsset SBP
→ 交叉校验版本/摘要
→ 构建 IL2CPP Player
→ 执行平台冒烟
→ 归档 Player、包、清单、报告和日志
```

`BuildManifest.json` 同时进入 BootstrapPackage 与 StreamingAssets。Player 在创建日志服务前读取并校验清单，再按 Profile 选择 Offline、Host 或 Web 资源模式，按 Development/Production 选择服务器环境，并把构建、资源、代码、配置和协议组合写入日志与崩溃身份。TGF 端点解析优先级为命令行、进程环境、BuildManifest；合法端点创建真实客户端，缺失端点只允许得到明确的未配置网络服务。

详细流程见 [BUILD.md](../BUILD.md)、[RESOURCE_PIPELINE.md](RESOURCE_PIPELINE.md) 与 [HOT_UPDATE.md](HOT_UPDATE.md)。

## 6. 目标平台策略

- Windows：首个完整 IL2CPP、同一 Player 代码替换和本机启动冒烟主线。
- Android：生成 Development APK 与 Release AAB；最终冒烟必须在显式选择的已授权物理设备执行。
- WebGL：独立 Web 资源模式、浏览器 WebSocket `.jslib`、本地 HTTP 和 Playwright/Chromium 冒烟。
- iOS：Windows 生成并静态校验 Xcode 工程；macOS/Xcode 完成签名编译、真实设备冒烟和性能采样。

## 7. 提交与质量策略

每个可核验阶段在相关编译、测试、生成物和目标门禁通过后创建中文 Git 提交，再继续下一阶段。阶段内允许提交独立可复核的基础设施，但不得用占位、模拟成功或降低阈值代替交付。

阶段提交前至少执行：

1. Unity Editor 编译检查。
2. 相关 EditMode/PlayMode 和架构依赖扫描。
3. 包锁、NuGet、Luban、TGF 等受影响生成物的一致性检查。
4. 受影响目标的 HybridCLR/YooAsset/IL2CPP 构建。
5. 平台对应冒烟或明确的外部阻塞证据。
6. 文档、清单、日志和归档路径复核。

## 8. 当前收口顺序

1. 核验新增性能包的 manifest/lock、Editor 导入和无界面编译。
2. 重新生成阶段 3–5 资产、六个 Build Profile 和双份运行时清单，确认工作区无未预期漂移。
3. 执行包锁、NuGet、Luban 正式输出、TGF 契约/静态编译、架构扫描及全部 EditMode/PlayMode。
4. 按 Windows、Android、WebGL、iOS 目标分别执行 HybridCLR Generate All、六包 SBP、发布相容校验和 IL2CPP 构建。
5. 执行 Windows 与 WebGL 本机冒烟、Android 物理设备冒烟、iOS 工程结构门禁；macOS/Xcode/iOS 设备部分在可用环境继续，目标保持不变。
6. 执行 Jobs/Burst 基准并保存真实目标性能证据；没有设备数据的平台保持未采样。
7. 归档完整产物并按阶段创建中文提交；只依据实际日志和报告更新最终验收结论。

## 9. 当前外部阻塞

- DOTween Pro `1.0.430` / Core `1.3.030` 的 Android、WebGL、iOS 目标验收环境；每台构建机仍须具备合法席位和本机配置包。
- A* Pathfinding Project Pro `5.4.6` 合法授权资产。
- Android 已授权物理设备。
- macOS、完整 Xcode、Apple 签名身份和真实 iOS 设备。

这些项目仍属于原规划验收范围；阻塞记录不是范围删减或通过声明。
