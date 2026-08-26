# Unity 6.5 2D 游戏框架开发规划

## 1. 项目目标

本项目以 Unity `6000.5.10f1` 为固定编辑器基线，构建一套面向中小型至中大型 2D 游戏的长期维护框架。最终结果必须同时满足以下目标：

1. 以 IL2CPP 和稳定 AOT 层承载启动、资源、平台、网络传输、存档、日志与性能内核。
2. 以 HybridCLR 提供可控的业务代码热更新，以 YooAsset 提供独立的资源、配置和代码包更新。
3. 以 GameObject/MonoBehaviour 和纯 C# 作为默认开发主线，只在性能证据支持时迁移计算到 Jobs/Burst。
4. 保持 HotUpdate 到 AOT 的单向依赖，禁止 AOT 引用 HotUpdate 具体类型。
5. Entities 默认关闭；只有明确需求和性能报告同时成立时，才建立独立 AOT World。
6. 所有阶段均提供可运行结果、自动验证、中文文档和可追踪的 Git 提交。

## 2. 当前已确认基线

核验日期：2026-08-27。

| 项目 | 当前结果 | 规划影响 |
|---|---|---|
| Unity CLI | `1.0.0-beta.5`，本机可执行 | 官方仍标记为实验性；脚本必须以本机 `--help` 和结构化输出为准 |
| Unity Editor | `6000.5.10f1`，路径已确认 | 与指南评估基线一致，作为首个锁定版本 |
| 已安装平台模块 | Windows、Android、WebGL | 先在本机完成这三个目标的基础验证；iOS 保留为跨平台门禁 |
| 项目模板 | Universal 2D `6.1.5` | 作为 URP 2D 项目种子，避免手工拼装渲染基线 |
| 当前仓库 | 已生成 Universal 2D 最小项目并完成首次无界面编译 | 继续完成阶段 0 依赖与目标平台验证，再进入大规模框架代码生成 |

完整依赖状态见 [VERSION_MATRIX.md](VERSION_MATRIX.md)。

## 3. 不可降级的架构门禁

- AOT 程序集不得引用 `TGF.Game.HotUpdate.*`。
- HotUpdate 程序集不得引用 `Unity.Entities`、`Unity.Entities.Graphics`、`Unity.Burst`、`Unity.Jobs`、`Unity.Collections` 或 `TGF.Game.Performance.Entities.AOT`。
- HotUpdate 与性能层之间只交换普通命令、DTO 和只读快照，不暴露 `Entity`、`World`、原生容器或 `JobHandle`。
- 不引入第三方 DI 容器；所有服务只在 Composition Root 中显式装配。
- YooAsset 是唯一主资源系统，不并行引入 Addressables。
- 新框架异步 API 统一使用 UniTask，并要求取消、错误分类和生命周期收口。
- 所有第三方依赖在接入前必须确认准确版本、官方来源、安装方式与兼容限制。
- 付费资产未提供时只能记录合法接入步骤和阻塞状态，不得伪造、替代或重新分发。

## 4. 阶段规划与完成定义

### 阶段 0：兼容性矩阵

目标：在生成框架代码前，证明固定版本组合可安装、可编译、可生成、可构建。

交付物：

- `Docs/VERSION_MATRIX.md`。
- Universal 2D 最小项目及固定的 `Packages/manifest.json`、`Packages/packages-lock.json`。
- Unity、CLI、官方包和第三方依赖的官方来源记录。
- Windows、Android、WebGL 的基础构建记录；iOS 的 macOS 构建门禁和执行环境说明。
- HybridCLR Generate/All、YooAsset Editor/Player、IL2CPP 冒烟验证记录。
- DOTween Pro 与 A* Pro 的授权资产可用性记录。

退出条件：所有必选项均为“通过”；任何失败项都有可复现证据、替代版本建议和明确决策，不得静默换版。

### 阶段 1：项目骨架

目标：建立可打开、可编译、可从 Bootstrap 进入 Launcher 的最小框架。

交付物：目录、命名空间、asmdef、URP 2D、Input System、TMP、项目设置、Git/LFS、Bootstrap/Launcher 场景、架构依赖扫描器和 `ProjectSettingsBaseline.md`。

退出条件：Editor 无编译错误；Bootstrap 能进入 Launcher；运行时代码全部位于 asmdef；依赖扫描负向测试通过。

### 阶段 2：AOT 基础设施

目标：完成 Contracts、Foundation、GameContext、日志、时间、轻量状态机和显式 Composition Root。

退出条件：核心服务可在无 HotUpdate 具体程序集引用的情况下启动、关闭并由 EditMode 测试覆盖。

### 阶段 3：资源与热更新链路

目标：打通 YooAsset 包管理与 HybridCLR 代码加载、补充元数据、版本校验、下载、重试和回滚。

退出条件：真实 IL2CPP Player 在不重建 Player 的前提下加载更新后的 CodePackage；错误版本组合会被拒绝；所有 Handle/Lease 有可验证释放路径。

### 阶段 4：配置、UI 和表现

目标：接入 Luban、uGUI/TMP Panel、Input、Cinemachine、2D Animation 和合法提供的 DOTween Pro。

退出条件：配置可重复生成且工作区干净；Panel 生命周期、输入命令化、摄像机适配和动画释放均有测试。

### 阶段 5：存档与本地化

目标：实现 MessagePack AOT 安全存档、schema 迁移、原子写入、Localization 表与伪本地化。

退出条件：至少两版 schema 往返迁移通过；损坏存档可恢复；默认语言离线可用；伪本地化检查可执行。

### 阶段 6：TGF 网络集成

目标：基于服务端真实契约生成 DTO、消息号、错误码和协议清单，并实现 AOT HTTP/WebSocket 与 HotUpdate handler 分层。

退出条件：握手、鉴权、心跳、超时、取消、乱序、重连、非法帧和版本不兼容测试通过。

### 阶段 7：Jobs/Burst 性能层

目标：建立 Performance Contracts/Facade，并实现一个真实可测的批量计算样例。

退出条件：性能基线报告可复现；HotUpdate DLL 依赖扫描确认不包含 Burst、Jobs、Collections 或 Entities。

### 阶段 8：可选 Entities AOT

目标：仅在用户明确需求与阶段 7 性能证据同时成立时，增加可关闭、可替换的独立 Entities World。

退出条件：关闭 Entities 后无需修改 HotUpdate 协议即可编译运行；启用与关闭两种路径均通过测试。

### 阶段 9：CI、文档与总验收

目标：完成干净环境中的生成、测试、IL2CPP、资源构建、产物归档、发布与故障排查链路。

退出条件：指南全部验收项通过，交付清单完整，关键架构决策都有 ADR，CI 产物可追踪且可回滚。

## 5. 目标平台策略

- Windows：本机首个完整 IL2CPP 冒烟与开发主线。
- Android：本机完成开发/发布 Profile、IL2CPP 构建和设备冒烟。
- WebGL：本机完成构建，并单独验证线程、文件系统、包体和热更新限制。
- iOS：保持最终验收范围不变；在 macOS/Xcode 执行环境完成最终构建与设备验证，Windows 只负责可共享的代码和配置检查。

## 6. 提交与质量策略

每个阶段只在满足退出条件后标记完成并创建中文 Git 提交。阶段内允许提交可独立复核的基础设施或验证证据，但不得用“临时实现”“演示占位”代替阶段交付。每次阶段提交前至少执行：

1. Unity Editor 编译检查。
2. 与变更相关的 EditMode/PlayMode 测试。
3. 架构依赖扫描。
4. 包锁定与生成物一致性检查。
5. 目标平台风险对应的构建或冒烟验证。

## 7. 当前执行顺序

1. 完成 Unity CLI、Editor、模板和全部依赖的官方来源核验。
2. 通过 Universal 2D 模板创建最小 Unity 项目，并提交包清单与锁文件。
3. 运行首次 Editor 编译，记录模板实际包版本与指南建议版本的差异。
4. 逐项接入并验证阶段 0 的必选依赖，先开源依赖，后处理需授权资产。
5. 阶段 0 门禁通过并提交后，再开始阶段 1 目录、asmdef 和场景骨架。
