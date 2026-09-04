---
title: "Unity 6.5 2D 游戏框架搭建指南"
subtitle: "面向 Codex 的工程实施规范：HybridCLR + YooAsset + Jobs/Burst + 独立 Entities AOT 性能层"
date: "2026-08-27"
lang: zh-CN
---

# 目录

| 章节 | 内容 |
|---:|---|
| 0 | 文档定位 |
| 1 | 总体目标与非目标 |
| 2 | 不可违背的架构原则 |
| 3 | 总体架构 |
| 4 | 完整技术栈与选型目的 |
| 5 | Unity 项目基础设置 |
| 6 | 目录结构 |
| 7 | 程序集划分与依赖规则 |
| 8 | 不使用 DI 的显式装配方案 |
| 9 | 启动状态机 |
| 10 | HybridCLR 规范 |
| 11 | YooAsset 资源框架 |
| 12 | UniTask 异步规范 |
| 13 | Luban 配置体系 |
| 14 | 运行时 UI、动画与摄像机 |
| 15 | 本地化、存档、音频与日志 |
| 16 | 联网层与 TGF Server 协同 |
| 17 | 状态机与事件通信 |
| 18 | 寻路模块 |
| 19 | 游戏逻辑高性能 AOT 层 |
| 20 | 平台适配层 |
| 21 | 构建、版本与 CI |
| 22 | 测试与性能门禁 |
| 23 | Codex 实施阶段 |
| 24 | Codex 必须交付的文件 |
| 25 | 验收清单 |
| 26 | 明确禁止事项 |
| 27 | 给 Codex 的最终实施指令 |
| 28 | 参考资料 |

# 0. 文档定位

本文档用于指导 Codex 从空项目产出一套可用于中小型至中大型 2D 游戏的 Unity 工程框架。框架以长期维护、代码与资源热更新、跨平台发布、联网扩展、可测试性和按需性能扩展为目标。

本文档既是架构设计说明，也是 Codex 的实施约束。除标记为“可选模块”的部分外，Codex 应按照本文档完成目录、程序集、基础接口、启动流程、构建脚本、测试和工程文档，不得用临时占位方案替代核心链路。

> **重要版本说明**：本项目按用户要求采用 Unity 6.5。Unity 官方将 Unity 6.5 归类为 **Supported Update release**，并非 LTS；当前 LTS 分支是 Unity 6.3。本文仍以 Unity 6.5 为技术基线，但要求锁定精确补丁版本、完整提交 `Packages/manifest.json` 与 `Packages/packages-lock.json`，并禁止未经兼容性验证的自动升级。

## 文档基线

| 项目 | 规定 |
|---|---|
| Unity 发布线 | Unity 6.5，官方分类为 Supported |
| Editor 评估基线 | `6000.5.10f1`；正式项目应在兼容性验证后锁定精确补丁号 |
| 游戏类型 | 2D 为主，允许 2.5D 或局部 3D 表现 |
| 主体架构 | GameObject / MonoBehaviour + 纯 C# 领域逻辑 |
| 发布后端 | IL2CPP |
| 代码热更新 | HybridCLR |
| 资源系统 | YooAsset，禁止并行引入 Addressables 作为第二主资源系统 |
| 高性能技术 | Jobs + Burst 常备；Entities 仅按性能证据启用 |
| 依赖注入 | 不使用第三方 DI 框架 |
| 联网协作 | 网络协议与服务端实现协同 Codex 中的 `tgf-server` skill 及其 TGF 服务器框架 |

# 1. 总体目标与非目标

## 1.1 框架目标

1. **稳定 AOT 底座**：启动、资源、平台、网络传输、日志、存档、性能内核等基础能力必须稳定、可测试、可裁剪。
2. **可控热更新**：玩法规则、技能、Buff、任务、活动和 UI 业务控制器可以通过 HybridCLR 更新。
3. **资源独立更新**：通过 YooAsset 管理原生资源、远程资源、版本清单、下载、缓存、回滚和分包。
4. **2D 生产友好**：默认集成 URP 2D、Sprite、Tilemap、2D Animation、uGUI、TextMeshPro、Cinemachine 和 DOTween Pro。
5. **联网可扩展**：客户端网络基础设施与 TGF 服务端契约对齐，协议生成、消息分发和重连策略有明确边界。
6. **性能按证据扩展**：先使用 GameObject 和普通 C#，通过 Profiler 证明确有瓶颈后，再将计算移入 Jobs/Burst；只有海量同构对象场景才启用 Entities。
7. **Codex 可执行**：模块边界、程序集、文件结构、接口、命名、构建步骤和验收条件必须明确，减少自动生成时的自由发挥。

## 1.2 非目标

- 不构建一个包含所有可能功能的“万能框架”。
- 不在首版中实现完整 MMO、帧同步或大型分布式后端。
- 不使用全量 ECS 重写 UI、摄像机、音频和普通角色表现。
- 不为了形式上的解耦引入 DI 容器、复杂反射扫描或大型全局事件总线。
- 不承诺代码热更新可以绕过应用商店规则；是否允许远程代码变化必须遵守目标商店政策。

# 2. 不可违背的架构原则

以下规则属于框架的硬约束。Codex 必须将其写入根目录 `ARCHITECTURE.md`，并通过编辑器测试或 CI 脚本尽可能自动验证。

## 2.1 AOT 与 HotUpdate 单向依赖

```text
HotUpdate  ───────►  AOT Contracts / AOT Services
AOT Runtime  ──X──►  HotUpdate 具体程序集或具体类型
```

- AOT 层不得直接引用任何 HotUpdate 具体程序集。
- AOT 层只能通过稳定接口、DTO、命令、快照和事件与 HotUpdate 协作。
- HotUpdate 可以引用经批准的 AOT 合同与服务接口。
- AOT 启动器通过反射或统一入口接口创建热更新入口，反射代码必须集中在一个适配器内。

## 2.2 Entities、Jobs、Burst 必须属于 AOT 性能层

> **最重要的规则**：`Unity.Entities`、ECS Component、System、Aspect、Baker、World，以及所有要求真实性能的 Jobs/Burst 内核，全部放入独立的 **游戏逻辑高性能 AOT 层**。它们不属于热更新层，不参与热更，不由 HotUpdate 程序集声明或注册。

HotUpdate 程序集禁止引用：

```text
Unity.Entities
Unity.Entities.Graphics
Unity.Burst
Unity.Jobs
Unity.Collections
Unity.Mathematics（原则上也不直接引用；需要时通过 AOT DTO 转换）
```

自动化检查必须扫描所有 HotUpdate DLL 的 Assembly Reference；发现上述依赖时构建失败。

## 2.3 “规则可热更，算法内核不热更”

示例：

| 可放 HotUpdate | 必须放 AOT 性能层 |
|---|---|
| 技能触发条件、伤害倍率、Buff 编排 | 批量空间查询、碰撞候选筛选 |
| 敌人状态机和行为选择 | 群体移动、流场计算、邻域搜索 |
| 活动、任务、商店规则 | 大规模 Buff 数值批处理 |
| UI Controller、页面流程 | 海量子弹轨迹、并行目标搜索 |
| 关卡脚本与配置解释 | Entities Component/System/Baker |

HotUpdate 通过参数、策略 ID、命令批次和只读快照调用 AOT 性能服务，不直接持有 `Entity`、`NativeArray`、`NativeList` 或其他原生容器。

## 2.4 单一职责与单一技术主线

- 资源只由 YooAsset 统一管理，不再引入 Addressables 作为并行主系统。
- 异步流程统一使用 UniTask；不得在同一模块混用多套异步抽象。
- 网络二进制序列化默认使用 MessagePack；JSON 只用于调试、诊断、兼容性配置和必要的服务接口。
- 运行时 UI 以 uGUI + TextMeshPro 为主；UI Toolkit 主要用于编辑器工具，除非具体项目验证其运行时适用性。
- 不使用第三方 DI；由 Composition Root 显式装配依赖。

## 2.5 版本必须固定

- Unity Editor 固定到完整版本，例如 `6000.5.10f1`。
- UPM 包在 `manifest.json` 和 `packages-lock.json` 中固定。
- Git 依赖必须固定 tag 或 commit，不允许 `main`、`master`、`latest`。
- Asset Store 插件记录版本、购买账号归属、许可和导入步骤。
- 任一依赖升级必须建立 ADR，并完成目标平台回归测试。

# 3. 总体架构

## 3.1 分层视图

```text
┌─────────────────────────────────────────────────────────────┐
│                    Presentation / Content                   │
│ uGUI、TMP、Sprite、Tilemap、Animator、Cinemachine、DOTween  │
└──────────────────────────────┬──────────────────────────────┘
                               │ View Commands / View Models
┌──────────────────────────────▼──────────────────────────────┐
│                        HotUpdate Layer                      │
│ Gameplay、UI Controllers、Activities、Tasks、Skills、Buffs │
│ 只依赖 AOT Contracts，不引用 Entities / Burst / Jobs       │
└──────────────────────────────┬──────────────────────────────┘
                               │ Stable Interfaces / DTOs
┌──────────────────────────────▼──────────────────────────────┐
│                         AOT Runtime                         │
│ Bootstrap、Resource、Network Transport、Save、Platform、   │
│ Localization、Audio、Logging、Telemetry、Contracts         │
└──────────────────────────────┬──────────────────────────────┘
                               │ Commands / Snapshots
┌──────────────────────────────▼──────────────────────────────┐
│                 Game Performance AOT Layer                 │
│ Jobs、Burst、Native Collections、可选 Entities World       │
│ 独立、可关闭、不可热更、不向上泄漏原生类型                  │
└─────────────────────────────────────────────────────────────┘
```

## 3.2 运行时职责

| 层 | 核心职责 | 是否热更 |
|---|---|---:|
| Bootstrap AOT | 启动状态机、版本检查、资源与热更程序集加载、错误恢复 | 否 |
| Foundation AOT | 基础接口、时间、日志、事件最小内核、生命周期 | 否 |
| Infrastructure AOT | 资源、网络传输、存档、平台、音频、本地化、遥测 | 否 |
| Performance AOT | Jobs/Burst、路径计算、空间索引、可选 Entities | 否 |
| HotUpdate Gameplay | 玩法、技能、Buff、敌人规则、任务、活动 | 是 |
| HotUpdate UI | Presenter/Controller、页面流程、数据绑定 | 是 |
| Presentation | Prefab、Sprite、Animator、UI View、摄像机、特效 | 资源可更新；代码按程序集边界处理 |
| Generated | Luban 数据代码、网络契约、资源 ID、链接保留文件 | 重新生成，不手改 |

# 4. 完整技术栈与选型目的

以下版本是本文档编写时的建议基线。Codex 必须先运行兼容性验证，再写入项目的实际版本矩阵。

| 类别 | 技术与建议版本 | 放置层 | 选取目的与规范 |
|---|---|---|---|
| 引擎 | Unity 6.5，评估基线 `6000.5.10f1` | 全局 | 使用最新 Supported 功能；必须锁定完整补丁，不宣称为 LTS |
| 渲染 | URP 2D Renderer（随 Unity 6.5 锁定） | Presentation | 2D Light、Shadow、Shader Graph、跨平台可伸缩渲染 |
| 发布后端 | IL2CPP | Build | 移动端与正式发布主线，也是 HybridCLR 的运行基础 |
| 代码热更新 | HybridCLR `8.14.x`，最低使用明确支持 `6000.5.x` 的版本 | Bootstrap/AOT + HotUpdate | 动态加载 C# 程序集；安装器、元数据、裁剪与构建必须自动化 |
| 资源系统 | YooAsset `2.3.19` | Resource AOT | 远程资源、Manifest、缓存、下载、分包和回滚；禁止并行使用 Addressables |
| 异步 | UniTask `2.5.11` | AOT + HotUpdate | 低分配异步工作流、取消和 Unity 生命周期集成 |
| 配置 | Luban `4.11.0` | Tooling + Generated | 强类型配置、校验、代码与数据生成；生成物不得手改 |
| UI | uGUI + TextMeshPro | Presentation/AOT + HotUpdate Controller | 成熟运行时 UI；View 与业务控制器分离 |
| 编辑器 UI | UI Toolkit | Editor | 自定义工具、构建面板、配置检查器；不作为默认运行时 UI |
| Tween | DOTween Pro `1.0.430` / DOTween Core `1.3.030` | Presentation AOT | UI、镜头、特效和非权威表现动画；禁止承载核心玩法规则 |
| 输入 | Input System `1.20.0` | Input AOT | 多设备输入、Action Map、重绑定；玩法只接收归一化命令 |
| 摄像机 | Cinemachine `3.1.7` | Presentation AOT | 跟随、构图、震动、切换；通过摄像机服务封装 |
| 2D 动画 | 2D Animation `15.1.0` + Animator | Presentation | Sprite 骨骼动画和普通状态动画 |
| 2D 资源 | Sprite、Sprite Atlas、Tilemap、Tile Palette | Content | 2D 核心资源与地图工作流 |
| 本地化 | Localization `1.5.12` | Localization AOT + Content | 字符串、资源本地化和伪本地化 |
| 序列化 | MessagePack `3.1.7` + System.Text.Json/受控 JSON | Save/Network AOT | 二进制传输与存档；JSON 用于诊断和迁移，不使用 BinaryFormatter |
| 网络传输 | HTTP + WebSocket，接口化封装 | Network AOT | 请求响应、推送、重连、超时、心跳；协同 `tgf-server` skill |
| 状态机 | 小型自研状态机 | Foundation AOT + HotUpdate | 启动、网络、UI、玩法状态；避免大型通用框架 |
| 寻路 | A* Pathfinding Project Pro `5.4.6` 适配器 + 自研 Grid/FlowField 备选 | Performance AOT | 统一 `IPathfindingService`，业务不绑定商业插件 |
| 高性能 | C# Job System + Burst `1.8.30` + Native Collections | Performance AOT | 数据密集计算；不得放入 HotUpdate |
| ECS | Entities（Unity 6.5 core package） | **可选 Performance.Entities.AOT** | 仅海量同构对象；独立 World、独立程序集、不可热更 |
| 测试 | Unity Test Framework（随 6.5 锁定） | Tests | EditMode、PlayMode、构建与集成测试 |
| 性能分析 | Unity Profiler、Memory Profiler、Profile Analyzer | Tooling | 性能决策必须以数据为依据 |
| 版本控制 | Git + Git LFS | Repository | 文本资产、二进制美术、版本锁定和可追踪变更 |
| 构建 | Build Profiles + 命令行 CI | Editor/CI | 多平台一致构建、自动生成、测试、打包和产物归档 |

## 4.1 工具之间的关系

```text
Luban ──生成──► 强类型配置代码 + 配置二进制 ──打入──► YooAsset ConfigPackage

HybridCLR ──生成──► HotUpdate DLL + AOT Metadata ──打入──► YooAsset CodePackage

YooAsset ──加载──► 代码包 / 配置包 / 本地化包 / 内容包
       └─由 UniTask 包装异步初始化、下载和加载流程

Input System ─► Input Adapter ─► HotUpdate Gameplay Commands

HotUpdate Gameplay ─► AOT Service Interfaces
                  ├─► Network AOT ─► TGF Server
                  └─► Performance Facade ─► Jobs/Burst/可选 Entities AOT

HotUpdate UI Controller ─► AOT UI View / uGUI / TMP / DOTween Pro

Profiler / Tests / CI ─► 验证整个链路
```

# 5. Unity 项目基础设置

Codex 创建项目后必须生成 `Docs/ProjectSettingsBaseline.md`，记录实际设置和理由。

## 5.1 必须设置

- **Template**：2D URP 或在空项目中建立 URP 2D Renderer Data。
- **Asset Serialization**：Force Text。
- **Version Control Mode**：Visible Meta Files。
- **Active Input Handling**：Input System Package（New）。
- **Scripting Backend**：正式目标平台使用 IL2CPP。
- **API Compatibility Level**：按 HybridCLR 当前官方建议和目标平台验证后固定；变更必须重新生成 HybridCLR 产物。
- **Incremental GC**：默认开启，并在目标设备验证。
- **Color Space**：默认 Linear；像素项目或特殊平台可通过 ADR 修改。
- **Managed Stripping Level**：先以 Medium 建立稳定基线，再评估 High；不得在无回归测试时提高。
- **Script Compilation**：每个业务模块使用 asmdef，禁止所有代码落在 Assembly-CSharp。
- **Enter Play Mode Options**：初期保持默认域重载；仅在完成静态状态清理测试后优化。

## 5.2 2D 导入规范

- 同一美术体系统一 Pixels Per Unit；例外必须在目录 README 中说明。
- 像素美术默认 Point Filter、关闭不需要的压缩与 Mipmap；非像素资源按平台压缩配置。
- Sprite Atlas 按加载场景、生命周期和更新频率划分，避免一个超大公共图集。
- Tilemap 按逻辑层、碰撞层、装饰层拆分，禁止单个 Tilemap 承载所有职责。
- 动画 Clip、Controller、Mask 和 Sprite Library 采用统一命名。
- 平台 Override 必须通过 Preset 或 Editor 工具批量配置，不依赖人工逐个设置。

# 6. 目录结构

```text
Assets/
└── Game/
    ├── AOT/
    │   ├── Contracts/
    │   ├── Bootstrap/
    │   ├── Foundation/
    │   ├── Infrastructure/
    │   │   ├── Resource/
    │   │   ├── Network/
    │   │   ├── Save/
    │   │   ├── Platform/
    │   │   ├── Localization/
    │   │   ├── Audio/
    │   │   ├── Logging/
    │   │   └── Telemetry/
    │   ├── Presentation/
    │   │   ├── UI/
    │   │   ├── Camera/
    │   │   ├── Animation/
    │   │   └── Effects/
    │   └── Performance/
    │       ├── Contracts/
    │       ├── Jobs/
    │       ├── Pathfinding/
    │       └── Entities/          # 可选；受 TGF_ENABLE_ENTITIES 控制
    ├── HotUpdate/
    │   ├── Entry/
    │   ├── Gameplay/
    │   │   ├── Combat/
    │   │   ├── Skills/
    │   │   ├── Buffs/
    │   │   ├── AI/
    │   │   ├── Levels/
    │   │   └── StateMachines/
    │   ├── UI/
    │   ├── Activities/
    │   ├── NetworkHandlers/
    │   └── ConfigGenerated/
    ├── Generated/
    │   ├── Network/               # tgf-server 契约生成物
    │   ├── Resources/             # 资源 ID/地址生成物
    │   └── Linker/                # link.xml 等生成物
    ├── Content/
    │   ├── Bootstrap/
    │   ├── UI/
    │   ├── Characters/
    │   ├── Levels/
    │   ├── Audio/
    │   ├── Localization/
    │   └── Shaders/
    ├── Scenes/
    │   ├── Bootstrap.unity
    │   ├── Launcher.unity
    │   └── Development/
    ├── Settings/
    ├── Editor/
    └── Tests/
        ├── EditMode/
        ├── PlayMode/
        └── Integration/

Tools/
├── Luban/
│   ├── Data/
│   ├── Schema/
│   ├── Config/
│   └── Scripts/
├── NetworkContract/
├── CI/
└── Validation/

Docs/
├── ARCHITECTURE.md
├── BUILD.md
├── HOT_UPDATE.md
├── RESOURCE_PIPELINE.md
├── NETWORK_TGF.md
├── PERFORMANCE_AOT.md
├── VERSION_MATRIX.md
└── ADR/
```

## 6.1 第三方资产目录规范

- UPM 包优先通过 `Packages/manifest.json` 安装。
- 允许公开再分发的 Asset Store 插件统一放入 `Assets/ThirdParty/<Vendor>/<Package>`，不要散落到业务目录。
- 按席位授权且禁止公开再分发的插件保留供应商安装路径，本体必须受精确 Git 忽略；公开仓库只提交版本/哈希锁定、只读预检和接入说明。
- DOTween Pro 由持证开发者在每台开发机执行一次官方 Setup 并捕获到项目外本机配置包；以后新项目由标准构建入口自动导入和激活。公开分支不得提交供应商文件、Setup 设置、本机 asmref/partial、编译宏或配置包。业务 HotUpdate 可以引用 Player AOT 已提供的 DOTween API，但 CodePackage 不得再次发布供应商 DLL 或商业实现。
- A* Pathfinding Project Pro 属于授权资产；Codex 只能生成适配层和安装说明，不得伪造或重新分发付费文件。
- 第三方插件不得直接被 HotUpdate 的领域模型广泛引用，必须经过项目适配器。

# 7. 程序集划分与依赖规则

## 7.1 建议 asmdef

| 程序集 | 类型 | 允许依赖 | 禁止依赖 |
|---|---|---|---|
| `TGF.Game.Contracts.AOT` | AOT | Unity 最小基础 API | HotUpdate、第三方具体实现 |
| `TGF.Game.Foundation.AOT` | AOT | Contracts | HotUpdate、Entities |
| `TGF.Game.Bootstrap.AOT` | AOT | Foundation、Resource、Platform、HybridCLR adapter | HotUpdate 具体类型 |
| `TGF.Game.Resource.AOT` | AOT | Foundation、YooAsset、UniTask | HotUpdate |
| `TGF.Game.Network.Contracts.AOT` | AOT | Contracts、生成 DTO | HotUpdate handler |
| `TGF.Game.Network.Transport.AOT` | AOT | Network Contracts、MessagePack、UniTask | Gameplay |
| `TGF.Game.Save.AOT` | AOT | Foundation、MessagePack | HotUpdate 具体存档对象 |
| `TGF.Game.Platform.AOT` | AOT | Foundation | Gameplay |
| `TGF.Game.Localization.AOT` | AOT | Foundation、Localization | Gameplay |
| `TGF.Game.Presentation.AOT` | AOT | Foundation、uGUI、TMP、DOTween、Cinemachine | Gameplay 规则 |
| `TGF.Game.Performance.Contracts.AOT` | AOT | Contracts | Unity.Collections 类型不得出现在公开接口 |
| `TGF.Game.Performance.Jobs.AOT` | AOT | Performance Contracts、Burst、Jobs、Collections | HotUpdate |
| `TGF.Game.Performance.Entities.AOT` | 可选 AOT | Performance Contracts、Entities | **所有 HotUpdate** |
| `TGF.Game.HotUpdate.Entry` | HotUpdate | AOT Contracts/Services | Entities、Burst、Jobs、Collections |
| `TGF.Game.HotUpdate.Gameplay` | HotUpdate | HotUpdate Entry、AOT Contracts | Entities、具体平台 SDK |
| `TGF.Game.HotUpdate.UI` | HotUpdate | HotUpdate Gameplay、Presentation Contracts | 平台 SDK、Entities |
| `TGF.Game.HotUpdate.Activities` | HotUpdate | HotUpdate Gameplay、Network Contracts | Entities |
| `TGF.Game.Editor` | Editor | 所需 Runtime、UnityEditor | Player 构建程序集 |
| `TGF.Game.Tests.*` | Tests | 被测程序集 | 不受控生产依赖 |

## 7.2 自动依赖检查

Codex 必须实现 Editor/CI 检查器：

1. 查找 HybridCLR 设置中的所有 HotUpdate assembly。
2. 读取编译后的 DLL Assembly References。
3. 如果发现以下任一引用，立即失败：

```text
Unity.Entities
Unity.Entities.Graphics
Unity.Burst
Unity.Jobs
Unity.Collections
TGF.Game.Performance.Entities.AOT
```

4. 检查任何 AOT asmdef 是否引用 `TGF.Game.HotUpdate.*`；发现即失败。
5. 检查 `Performance.Entities.AOT` 是否被加入 HybridCLR HotUpdate Assemblies；发现即失败。

# 8. 不使用 DI 的显式装配方案

框架不引入 VContainer、Zenject 或其他 DI 容器。依赖在唯一 Composition Root 中显式创建，通过构造函数或上下文接口传递。

## 8.1 核心上下文

```csharp
public interface IGameContext
{
    ILogService Log { get; }
    ITimeService Time { get; }
    IResourceService Resources { get; }
    IConfigService Config { get; }
    INetworkService Network { get; }
    ISaveService Save { get; }
    IPlatformService Platform { get; }
    ILocalizationService Localization { get; }
    IAudioService Audio { get; }
    IPerformanceService Performance { get; }
}
```

```csharp
public sealed class GameContext : IGameContext
{
    public ILogService Log { get; }
    public ITimeService Time { get; }
    public IResourceService Resources { get; }
    public IConfigService Config { get; }
    public INetworkService Network { get; }
    public ISaveService Save { get; }
    public IPlatformService Platform { get; }
    public ILocalizationService Localization { get; }
    public IAudioService Audio { get; }
    public IPerformanceService Performance { get; }

    public GameContext(
        ILogService log,
        ITimeService time,
        IResourceService resources,
        IConfigService config,
        INetworkService network,
        ISaveService save,
        IPlatformService platform,
        ILocalizationService localization,
        IAudioService audio,
        IPerformanceService performance)
    {
        Log = log;
        Time = time;
        Resources = resources;
        Config = config;
        Network = network;
        Save = save;
        Platform = platform;
        Localization = localization;
        Audio = audio;
        Performance = performance;
    }
}
```

## 8.2 约束

- `GameContext` 由 `BootstrapCompositionRoot` 创建一次。
- 领域对象优先通过构造函数获取所需的最小接口，不应在任何位置随意访问全局 `GameContext.Current`。
- 允许 Unity View 在创建时接收一个受限的 `IViewContext`，但不得把所有服务暴露给每个组件。
- 服务定位器只允许存在于启动适配边界，不能成为日常业务调用方式。
- 不通过反射扫描自动注册服务。

# 9. 启动状态机

启动必须由 AOT `Bootstrap` 场景完成，且该场景只包含最少对象。主流程不得依赖热更新脚本已经存在。

## 9.1 启动阶段

```text
ColdStart
  → ValidateEnvironment
  → InitializeLogging
  → InitializePlatform
  → InitializeDOTween
  → InitializeYooAsset
  → CheckAppAndResourceVersion
  → UpdatePackageManifests
  → DownloadCodeAndMetadata
  → LoadAOTMetadata
  → LoadHotUpdateAssemblies
  → CreateHotUpdateEntry
  → LoadConfigAndLocalization
  → InitializeNetworkOptional
  → EnterLauncher
  → EnterGame
```

## 9.2 启动状态接口

```csharp
public interface IBootstrapStep
{
    string Name { get; }
    float Weight { get; }
    UniTask ExecuteAsync(BootstrapContext context, CancellationToken token);
}
```

## 9.3 错误处理

- 每一步都要返回可分类错误，不通过异常字符串判断业务逻辑。
- 资源清单失败时，优先回退到最后一个已验证版本。
- 代码包与 AOT 元数据必须成组版本化，禁止交叉组合。
- 下载失败提供重试、切换 CDN、离线模式或退出路径；具体策略由平台配置决定。
- 启动日志必须包含 Editor、平台、资源版本、代码版本、渠道和构建号。
- 发布包中不得显示敏感 URL、令牌或内部堆栈给普通用户。

# 10. HybridCLR 规范

## 10.1 目的

HybridCLR 只负责更新高频变化的 C# 业务逻辑。它不替代资源系统，也不承担底层平台 SDK、原生插件和性能内核的更新。

## 10.2 热更新程序集范围

建议纳入：

```text
TGF.Game.HotUpdate.Entry
TGF.Game.HotUpdate.Gameplay
TGF.Game.HotUpdate.UI
TGF.Game.HotUpdate.Activities
TGF.Game.HotUpdate.NetworkHandlers
TGF.Game.HotUpdate.ConfigGenerated（若生成代码确需热更）
```

明确排除：

```text
TGF.Game.Bootstrap.AOT
TGF.Game.Resource.AOT
TGF.Game.Network.Transport.AOT
TGF.Game.Platform.AOT
TGF.Game.Performance.Jobs.AOT
TGF.Game.Performance.Entities.AOT
所有第三方原生 SDK 适配程序集
```

## 10.3 热更新入口

```csharp
public interface IHotUpdateEntry
{
    UniTask InitializeAsync(IGameContext context, CancellationToken token);
    UniTask EnterGameAsync(CancellationToken token);
    void Tick(float deltaTime);
    void LateTick(float deltaTime);
    UniTask ShutdownAsync(CancellationToken token);
}
```

AOT 通过程序集名称与固定类型名加载入口；固定字符串集中在 `HotUpdateEntryDescriptor`，不得散落。

## 10.4 构建规范

- 每个目标平台执行 HybridCLR 安装器状态检查。
- 构建前运行官方推荐的 Generate/All 或等价自动化流程。
- 自动生成 AOT 泛型引用、桥接函数、裁剪保留和补充元数据列表。
- 热更新 DLL 改名为 `.bytes` 后进入 YooAsset `CodePackage`。
- DLL、PDB（开发构建）、补充元数据和版本描述文件必须生成 SHA-256。
- 运行时加载顺序必须按依赖拓扑排序。
- 禁止手工维护一份长期失真的 AOT 元数据清单。
- Development 与 Release 的符号和热更 DLL 必须匹配对应 Player。
- CI 必须在真实 IL2CPP 构建后执行启动冒烟测试，不能只在 Editor 中验证。

## 10.5 热更新代码限制

- P/Invoke、原生 SDK 回调、平台生命周期必须位于 AOT。
- 反射热点必须缓存；不允许每帧反射创建对象。
- 泛型、序列化和裁剪场景必须有 IL2CPP 测试。
- 不在 HotUpdate 中编写期望 Burst 加速的代码。
- 不在 HotUpdate 中声明 Entities 类型。
- 热更新 MonoBehaviour 只允许挂在通过 YooAsset 加载、且在热更新程序集加载之后实例化的资源上；Bootstrap 场景不得挂热更新脚本。

# 11. YooAsset 资源框架

## 11.1 包划分

| Package | 内容 | 更新策略 |
|---|---|---|
| `BootstrapPackage` | 启动必要 UI、默认字体、错误页、最小配置 | 随包，极少更新 |
| `CodePackage` | HotUpdate DLL、PDB、AOT Metadata、代码版本描述 | 原子更新、严格校验 |
| `ConfigPackage` | Luban 二进制表、活动配置、平衡配置 | 高频更新 |
| `LocalizationPackage` | 字符串表、字体、语言资源 | 按语言分组更新 |
| `ContentPackage` | Prefab、Sprite、Atlas、Audio、Level、Shader 变体 | 常规资源更新 |
| `PlatformPackage` | 渠道差异资源，可选 | 按渠道构建 |

## 11.2 资源服务接口

```csharp
public interface IResourceService
{
    UniTask InitializeAsync(CancellationToken token);
    UniTask<T> LoadAssetAsync<T>(AssetId id, CancellationToken token)
        where T : UnityEngine.Object;
    UniTask<SceneHandle> LoadSceneAsync(SceneId id, LoadSceneMode mode, CancellationToken token);
    UniTask DownloadAsync(ResourceDownloadPlan plan, IProgress<float> progress, CancellationToken token);
    void Release(AssetLease lease);
}
```

## 11.3 规范

- 业务层使用生成的 `AssetId`/`SceneId`，禁止散落裸地址字符串。
- 每个加载返回显式 Lease/Handle，所有权清晰，可追踪释放。
- UI Panel、角色、特效和音频分别建立对象池策略。
- 不允许框架业务代码使用 `Resources.Load`；仅启动灾备资源可在 ADR 后例外。
- Manifest 更新、资源下载和代码下载统一走启动状态机。
- 缓存清理不删除当前版本和上一个稳定版本。
- 代码包更新必须先完整下载并校验，再原子切换版本指针。
- YooAsset 2.3.x 升到 3.x 视为架构迁移，必须单独评估，不自动升级。

# 12. UniTask 异步规范

- 所有可等待 API 返回 `UniTask`/`UniTask<T>`。
- 禁止普通业务方法使用 `async void`；Unity 事件入口只能立即转到 `UniTask`，并统一记录异常。
- 所有长流程必须接收 `CancellationToken`。
- View 生命周期使用与 GameObject/Panel 绑定的取消令牌。
- Fire-and-forget 必须调用统一扩展并写入日志，不允许裸 `.Forget()` 吞异常。
- 不在线程池直接访问 UnityEngine 对象。
- 下载、网络和资源流程必须区分取消、超时与业务错误。
- 不以协程作为新框架 API；旧插件协程由适配器转换。

示例：

```csharp
public static class UniTaskSafetyExtensions
{
    public static void ForgetLogged(this UniTask task, ILogService log, string operation)
    {
        task.Forget(ex => log.Error(ex, operation));
    }
}
```

# 13. Luban 配置体系

## 13.1 目的

Luban 是项目唯一的结构化游戏配置生成入口。它负责 schema、数据校验、强类型 C# 代码和运行时数据，不负责本地化资源本身。

## 13.2 数据流

```text
Excel / CSV / JSON Sources
        ↓ Luban validate + generate
Generated C# Types ──► HotUpdate.ConfigGenerated
Generated Binary Data ──► YooAsset ConfigPackage
Validation Report ──► CI Artifact
```

## 13.3 规范

- 原始数据位于 `Tools/Luban/Data`，schema 位于 `Tools/Luban/Schema`。
- 生成脚本必须支持 Windows/macOS/Linux 或通过容器统一运行。
- CI 先生成，再检查 Git 工作区；生成物不一致则失败。
- 所有 ID、外键、枚举、范围、唯一性和资源引用尽可能在生成阶段验证。
- 游戏文本配置保存 localization key，不重复保存多语言正文。
- 配置包包含 `schemaVersion`、`dataVersion`、内容 Hash 和最低客户端版本。
- 引导服务器地址等启动前配置不依赖 HotUpdate，可使用受控小型 JSON 放在 BootstrapPackage。
- 生成目录标记为“DO NOT EDIT”；人工修改在下一次生成时覆盖。

# 14. 运行时 UI、动画与摄像机

## 14.1 UI 架构

```text
HotUpdate UI Controller / Presenter
            ↓ IView / ViewModel
AOT UI View Components
            ↓
uGUI + TextMeshPro + DOTween Pro
```

UI 层级建议：

```text
Background
SceneUI
HUD
Window
Popup
Guide
Loading
System
Debug（仅开发构建）
```

规范：

- View 只负责引用、显示和输入转发，不保存玩法权威状态。
- Controller/Presenter 位于 HotUpdate，负责页面流程和业务编排。
- Panel 由统一 `IUIService` 打开、关闭、覆盖和返回。
- 长列表必须虚拟化或复用 item；禁止每次刷新全量销毁重建。
- UI 地址、层级、默认动画、遮罩和缓存策略由配置或注册表生成。
- TMP 字体 fallback、动态字体体积和多语言字符集必须在构建前检查。

## 14.2 DOTween Pro 规范

DOTween Pro 仅用于表现层：

- UI 打开/关闭、按钮反馈、数值滚动。
- 摄像机或场景非权威过渡。
- 特效、提示、引导和装饰路径。

禁止：

- 用 Tween 结果作为服务器权威玩法状态。
- 用 Tween 驱动确定性战斗、物理判定或网络同步时间。
- Panel 关闭后留下无目标 Tween。

启动时显式初始化并预设容量：

```csharp
DOTween.Init(recycleAllByDefault: true, useSafeMode: true)
       .SetCapacity(tweenersCapacity: 2000, sequencesCapacity: 300);
```

容量必须通过 Profiler 调整，而不是长期照抄示例。所有 Tween 应设置 Target/Link；View 关闭或池化前必须 Kill/Rewind。DOTween Pro Visual Editor 可以用于 UI 和过场表现，但生成的表现逻辑仍需遵守生命周期规范。

## 14.3 Input System

- 建立 `Gameplay`、`UI`、`Menu`、`Debug` Action Map。
- `Debug` Map 只在 Development Build 启用。
- 输入层把设备输入转成 `MoveCommand`、`AimCommand`、`UseSkillCommand` 等业务命令。
- HotUpdate 玩法不得直接调用 `Keyboard.current`、`Gamepad.current` 或触摸 API。
- 重绑定保存到独立用户配置，并支持恢复默认。
- UI 与 Gameplay Map 切换由 App/UI 状态机统一管理。

## 14.4 Cinemachine

- 通过 `ICameraService` 隔离具体 Cinemachine API。
- 摄像机配置属于资源，可由 YooAsset 更新。
- 震屏、跟随、边界、优先级和 Blend 由统一服务控制。
- 玩法只发出摄像机意图，不直接操作 Virtual Camera 组件。

# 15. 本地化、存档、音频与日志

## 15.1 Localization

- Unity Localization 管理字符串表和本地化资产。
- Luban 中的业务表只存 localization key。
- 上线前必须运行伪本地化，检查文本溢出、RTL 需求和字体缺字。
- 语言包可由 YooAsset 独立下载；默认语言必须随包可用。

## 15.2 Save

存档采用版本化信封：

```csharp
[MessagePackObject]
public sealed partial class SaveEnvelope
{
    [Key(0)] public int SchemaVersion { get; init; }
    [Key(1)] public long SavedAtUnixMs { get; init; }
    [Key(2)] public byte[] Payload { get; init; } = Array.Empty<byte>();
    [Key(3)] public uint Checksum { get; init; }
}
```

规范：

- 默认 MessagePack；JSON 仅用于开发导出、诊断或迁移。
- 使用显式 `[Key(index)]`，禁止 Contractless/Typeless 作为正式存档格式。
- v3 使用源生成/AOT 安全路径，禁止依赖运行时动态发射。
- 原子写入：临时文件 → 校验 → 替换；保留至少一个备份。
- 每个 schema 变化提供迁移器并有测试。
- 密钥、签名和防篡改属于平台安全策略，不把硬编码密钥视为安全方案。
- 禁止 BinaryFormatter。

## 15.3 Audio

- 通过 `IAudioService` 管理 Music、SFX、Voice、UI 四类 Mixer Bus。
- AudioClip 经 YooAsset 加载；短音效池化 AudioSource。
- 音量设置存用户配置，不依赖热更业务。
- 同一音效同时播放数量、优先级和淡入淡出可配置。

## 15.4 Logging/Telemetry

- AOT 日志服务在任何热更新加载前可用。
- 日志包含 category、operation、build、resourceVersion、codeVersion 和 correlationId。
- Release 默认降低日志量，敏感字段脱敏。
- 崩溃、下载失败、热更加载失败、协议错误和性能告警必须有结构化事件。

# 16. 联网层与 TGF Server 协同

## 16.1 强制前置条件

> Codex 在生成任何联网代码前，必须读取并遵循其环境中的 `tgf-server` skill。TGF 服务端框架及该 skill 生成/定义的协议、消息号、DTO、错误码、认证流程和版本规则，是客户端网络契约的唯一事实来源。

若 `tgf-server` skill 不可用或未提供协议输出，Codex 只能生成传输层骨架和待接入接口，不得自行假设具体消息格式。

## 16.2 网络分层

```text
HotUpdate Gameplay / Network Handlers
        │  Typed Request / Response / Push DTO
        ▼
AOT Network Facade
        │  correlation / timeout / retry / cancellation
        ▼
AOT Codec + Protocol Registry
        │  MessagePack default; JSON diagnostics
        ▼
AOT Transport
        ├── HTTP
        └── WebSocket
        ▼
TGF Server Framework（由 tgf-server skill 定义）
```

## 16.3 AOT 网络层职责

- HTTP/WebSocket 连接与生命周期。
- TLS、Header、Token 注入和渠道信息。
- 握手、认证、心跳、超时、取消和断线重连基础机制。
- requestId/correlationId 与等待队列。
- 消息帧、压缩、加密适配和大小限制。
- 主线程消息派发。
- MessagePack 编解码和生成 Resolver 初始化。
- 网络时间、延迟、错误率和重连遥测。
- 协议版本与最低客户端版本检查。

## 16.4 HotUpdate 网络职责

- 登录后的业务消息处理。
- 请求参数构建和响应业务判断。
- 推送消息转为领域事件或状态变更。
- 活动、任务、背包、战斗等业务编排。
- 可热更新的错误提示和降级策略。

## 16.5 生成物规范

`tgf-server` skill 输出或协同生成的客户端文件统一放置：

```text
Assets/Game/Generated/Network/
├── Contracts/
├── MessageIds/
├── ErrorCodes/
├── Codec/
└── ProtocolManifest.json
```

- 生成文件不得手改。
- CI 校验生成物与服务端 schema/commit/version 一致。
- 客户端业务代码不得硬编码消息号。
- DTO 的字段编号和兼容性由服务端契约决定。
- 未知字段应按协议规则兼容；破坏性变更需要提升协议主版本。

## 16.6 必须覆盖的联调测试

- 握手与协议版本协商。
- 登录/鉴权成功、失效和刷新。
- 心跳正常、超时和网络切换。
- HTTP 请求响应、WebSocket 推送。
- 请求取消、超时、重复响应和乱序响应。
- 断线重连、会话恢复和无法恢复。
- 服务端错误码到客户端领域错误的映射。
- 非法帧、超大包、损坏数据和未知消息。
- 客户端/服务端版本不兼容。
- 后台切前台和弱网场景。

# 17. 状态机与事件通信

## 17.1 状态机

框架只实现轻量状态机接口：

```csharp
public interface IState<TContext>
{
    UniTask EnterAsync(TContext context, CancellationToken token);
    void Tick(TContext context, float deltaTime);
    UniTask ExitAsync(TContext context, CancellationToken token);
}
```

建议使用范围：

- App 启动与登录状态。
- 网络连接状态。
- UI 页面流程。
- 角色或敌人的局部玩法状态。

不建立一个跨越所有系统的超级状态机。

## 17.2 事件规范

- 模块内部优先直接调用或局部事件。
- 跨模块使用强类型领域事件。
- 全局 EventBus 只能承载少量真正跨域事件，并记录订阅生命周期。
- 高频数据流不走反射事件总线。
- 性能层使用批量命令与快照，不按 Entity 每帧发大量托管事件。

# 18. 寻路模块

## 18.1 抽象

```csharp
public interface IPathfindingService
{
    UniTask<PathResult> FindPathAsync(PathRequest request, CancellationToken token);
    FlowFieldHandle CreateFlowField(FlowFieldRequest request);
    void Release(FlowFieldHandle handle);
}
```

## 18.2 实现

- `AstarPathfindingAdapter`：接入已授权的 A* Pathfinding Project Pro。
- `GridPathfindingService`：简单网格 A* 备选。
- `FlowFieldPathfindingService`：大量单位共享目标时使用，位于 Performance AOT。

玩法只引用接口和项目 DTO，不引用插件节点类型。商业插件缺失时，项目仍能以简单实现编译和运行测试。

# 19. 游戏逻辑高性能 AOT 层

这是本框架区别于“把 DOTS 放入热更新”的核心设计。

## 19.1 程序集

```text
TGF.Game.Performance.Contracts.AOT
TGF.Game.Performance.Jobs.AOT
TGF.Game.Performance.Pathfinding.AOT
TGF.Game.Performance.Entities.AOT    # 可选
```

## 19.2 公共门面

```csharp
public interface IPerformanceService
{
    bool EntitiesEnabled { get; }
    void Submit(in SimulationCommandBatch commands);
    void Tick(float deltaTime);
    SimulationSnapshot GetLatestSnapshot();
    void Reset();
}
```

接口中的 DTO 必须是普通可序列化 struct/class，不得暴露：

```text
Entity
World
EntityManager
NativeArray<T>
NativeList<T>
NativeHashMap<TKey,TValue>
JobHandle
BlobAssetReference<T>
```

## 19.3 Jobs + Burst 默认策略

优先将以下计算移入 Jobs/Burst，而不是立即引入 Entities：

- 距离与方向批量计算。
- 目标筛选和空间哈希。
- 子弹轨迹与候选碰撞。
- 流场、寻路和视野。
- 批量伤害/Buff 数值计算。
- 群体移动和邻域查询。

所有 Job struct、Burst 函数、Native 容器所有权和调度代码在 AOT。HotUpdate 只提交普通命令并读取普通快照。

## 19.4 Entities 启用门槛

只有满足以下条件才启用：

1. Profiler 证明 GameObject/Jobs 优化后仍不达标。
2. 存在成千上万个同构对象或大规模数据模拟。
3. 逻辑可批处理，且能与 UI/动画/音频隔离。
4. 团队接受 Entities 版本与工作流维护成本。
5. 已完成目标平台和 HybridCLR 共存验证。

## 19.5 Entities 独立模块规则

- 默认不安装或通过 `TGF_ENABLE_ENTITIES` Define Constraint 控制。
- `TGF.Game.Performance.Entities.AOT` 永远不进入 HybridCLR 热更新程序集列表。
- HotUpdate 不引用 `Unity.Entities`，也不声明 Component/System/Aspect/Baker。
- 不依赖热更新程序集的 DOTS 类型注册。
- 建议使用专用 World，在首次需要时由 AOT `EntitiesSimulationHost` 创建。
- World 初始化、更新和销毁完全由 AOT 管理。
- 不把 SubScene 作为热更新内容核心机制；动态内容通过 AOT 工厂、Blob/配置或普通资源适配。
- Entities 模块必须可以在不修改 HotUpdate 玩法接口的情况下替换成 Jobs 或普通实现。
- Entities 升级必须单独 ADR；Unity 6.5 的 core package 变化不能视为普通小包升级。

## 19.6 推荐交互模式

```text
HotUpdate
  └─产生 SimulationCommandBatch
        ↓
Performance Facade AOT
  ├─Jobs/Burst Implementation
  └─Optional Entities World
        ↓
  生成 SimulationSnapshot / Domain Events
        ↓
HotUpdate + Presentation 消费
```

性能层不得每帧为每个 Entity 创建 GameObject。表现同步采用可见对象池、批量 Transform 数据或重要对象代理。

# 20. 平台适配层

建立统一接口：

```csharp
public interface IPlatformService
{
    RuntimePlatformId Platform { get; }
    string Channel { get; }
    UniTask InitializeAsync(CancellationToken token);
    UniTask<LoginResult> LoginAsync(CancellationToken token);
    UniTask<PaymentResult> PayAsync(PaymentRequest request, CancellationToken token);
    void ReportEvent(AnalyticsEvent evt);
}
```

- Steam、Android、iOS、小游戏和其他渠道分别建立 Adapter assembly。
- 平台 SDK 宏只存在于 Adapter 中。
- HotUpdate 通过抽象接口调用，不包含 Android/iOS/Steam 条件编译。
- 支付、广告、登录属于 AOT 稳定层；活动和展示策略可在 HotUpdate。
- WebGL/小游戏必须重新评估线程、文件系统、包体和 HybridCLR 支持矩阵。

# 21. 构建、版本与 CI

## 21.1 版本模型

建议同时维护：

```text
appVersion       商店/安装包版本
buildNumber      CI 单调递增编号
resourceVersion  YooAsset 清单版本
codeVersion      HybridCLR 代码包版本
configVersion    Luban 配置版本
protocolVersion  TGF 网络协议版本
```

版本组合写入 `BuildManifest.json`，运行时日志和崩溃报告必须携带。

## 21.2 CI 流程

```text
Checkout
  → Validate Unity Version / Package Lock
  → Restore Licensed Dependencies Instructions
  → Run Luban Generation
  → Run TGF Network Contract Generation/Sync
  → Verify Generated Files Clean
  → Compile Editor
  → Run EditMode Tests
  → Run PlayMode Tests
  → Run Architecture Dependency Scan
  → HybridCLR Generate All for Target
  → Build YooAsset Packages
  → Validate Hash/Manifest/Version Compatibility
  → Build IL2CPP Player
  → Run Platform Smoke Test
  → Upload Player + Resource + Code + Reports
```

## 21.3 Build Profiles

至少建立：

- `Development-Windows`
- `Release-Windows`
- `Development-Android`
- `Release-Android`
- `Release-iOS`
- `WebGL/MiniGame`（仅目标需要时）

每个 Profile 固定：平台、Scripting Define、资源模式、日志级别、服务器环境、签名入口和输出目录。

## 21.4 Git/LFS

- `.meta` 必须提交。
- `Library`、`Temp`、`Logs`、本地构建目录不提交。
- PSD、PSB、音频、视频、大型二进制、付费插件包按团队策略使用 LFS。
- 不将 CDN 密钥、签名密码、证书私钥提交仓库。
- 第三方许可证和 NOTICE 保留。

# 22. 测试与性能门禁

## 22.1 测试层级

| 类型 | 内容 |
|---|---|
| EditMode | 领域规则、配置校验、存档迁移、序列化、协议映射、状态机 |
| PlayMode | 启动流程、YooAsset 加载、UI 生命周期、Input、场景切换 |
| IL2CPP Smoke | HybridCLR 加载、AOT 元数据、裁剪、MessagePack、平台 SDK |
| Network Integration | 与 TGF Server 的握手、认证、请求、推送、重连 |
| Performance | 最大敌人/子弹、UI 压力、资源切换、长时间内存 |
| Upgrade | 资源回滚、代码包回滚、存档迁移、旧协议兼容 |

## 22.2 性能指标

Codex 先建立可配置预算，不擅自假设最终数字：

- 目标帧率和 CPU/GPU frame budget。
- 每帧 GC Alloc 预算。
- 常驻内存、场景峰值和资源缓存预算。
- 启动、首场景、热更下载和切场时间。
- 最大同时实体、子弹、特效和 UI item 数量。
- 网络包大小、频率、超时和重连次数。

只有性能报告表明普通实现失败时，才能新建 Entities 迁移任务。

# 23. Codex 实施阶段

## 阶段 0：兼容性矩阵

产出 `Docs/VERSION_MATRIX.md`，至少验证：

- Unity `6000.5.10f1` 或实际锁定版本。
- HybridCLR 对 6000.5.x 的安装、生成与 IL2CPP 构建。
- YooAsset 2.3.19 在 Unity 6.5 的 Editor/目标平台冒烟测试。
- DOTween Pro、A* Pro、MessagePack、UniTask、Luban 和官方包编译。
- 目标 Android/iOS/WebGL/PC 平台基本构建。

不通过的依赖需记录替代版本和原因，不能静默修改。

## 阶段 1：项目骨架

- 建立目录、命名空间和 asmdef。
- 配置 URP 2D、输入、文本、Git、LFS 和 Project Settings。
- 建立 Architecture Dependency Scan。
- 建立 Bootstrap/Launcher 场景。

## 阶段 2：AOT 基础设施

- Contracts、Foundation、GameContext、日志、时间和状态机。
- Resource、Platform、Save、Localization、Audio 基础接口。
- 不使用 DI 容器。

## 阶段 3：资源与热更新链路

- YooAsset 包划分和本地模拟模式。
- HybridCLR 安装、生成、DLL 打包、补充元数据和入口加载。
- 完成“修改 HotUpdate 代码而不重建 Player”的演示测试。
- 完成资源版本更新与回滚测试。

## 阶段 4：配置、UI 和表现

- Luban 生成脚本、样例表和 CI 校验。
- uGUI/TMP UI Service、层级、Panel 生命周期。
- DOTween Pro、Input System、Cinemachine 和 2D 动画适配。

## 阶段 5：存档与本地化

- MessagePack AOT 安全配置、版本化存档、迁移测试。
- Localization 表、伪本地化和 YooAsset 语言包。

## 阶段 6：TGF 网络集成

- 先调用/读取 `tgf-server` skill。
- 生成/同步契约和协议清单。
- 实现 AOT HTTP/WebSocket、codec、请求路由、心跳、重连。
- 实现 HotUpdate handler 示例与服务端联调测试。

## 阶段 7：Jobs/Burst 性能层

- 建立 Performance Contracts 与 Facade。
- 提供一个可测试的批量计算样例，例如空间查询或子弹更新。
- 验证 HotUpdate DLL 无 Burst/Jobs/Collections 引用。

## 阶段 8：可选 Entities AOT 模块

只有收到明确需求且阶段 7 性能报告支持时执行：

- 安装 Unity 6.5 对应 Entities core package。
- 建立 `TGF_ENABLE_ENTITIES`。
- 创建独立 AOT World 和系统。
- 不修改 HotUpdate 对外协议。
- 不加入 HybridCLR hot update assembly。
- 增加关闭 Entities 后的 fallback 测试。

## 阶段 9：CI、文档与验收

- 自动生成、测试、IL2CPP、资源包和产物归档。
- 完成 BUILD/HOT_UPDATE/NETWORK/PERFORMANCE 文档。
- 通过本文全部验收项。

# 24. Codex 必须交付的文件

1. 可打开的 Unity 6.5 项目。
2. 完整目录和 asmdef。
3. `Packages/manifest.json`、`packages-lock.json` 和版本矩阵。
4. AOT Bootstrap 与 Composition Root。
5. `IGameContext`、核心服务接口和最小可运行实现。
6. HybridCLR 加载器、生成脚本和 CodePackage 构建流程。
7. YooAsset 初始化、更新、下载、加载、释放和回滚示例。
8. Luban 样例 schema、数据、生成脚本和配置加载器。
9. uGUI/TMP Panel 框架、DOTween Pro 动画生命周期样例。
10. Input、Cinemachine、Localization、Audio 和 Save 适配。
11. TGF 网络层骨架与 `tgf-server` 契约同步说明。
12. Jobs/Burst AOT 性能服务样例。
13. 可选但默认关闭的 Entities AOT 模块骨架。
14. Architecture Dependency Scan。
15. EditMode、PlayMode、IL2CPP Smoke 和网络集成测试样例。
16. Build Profiles、命令行构建入口和 CI 脚本。
17. `README.md`、`ARCHITECTURE.md`、`BUILD.md`、`HOT_UPDATE.md`、`NETWORK_TGF.md`、`PERFORMANCE_AOT.md`。
18. 关键决策 ADR。

# 25. 验收清单

## 25.1 基础运行

- [ ] 项目使用锁定的 Unity 6.5 完整补丁版本打开且无编译错误。
- [ ] 从 Bootstrap 场景能够进入 Launcher/Main 场景。
- [ ] Project Settings、URP 2D、Input System 和 TMP 初始化完成。
- [ ] 所有运行时代码均位于 asmdef，不依赖 Assembly-CSharp。

## 25.2 热更新和资源

- [ ] 修改 HotUpdate 玩法代码，仅更新 CodePackage 后即可观察到变化。
- [ ] Player 不重建时可更新配置和普通资源。
- [ ] DLL、元数据、Manifest 的版本不匹配会被拒绝。
- [ ] 下载中断后可重试；错误版本可回滚。
- [ ] 所有 YooAsset handle/lease 有可验证的释放路径。

## 25.3 Entities/AOT 红线

- [ ] `TGF.Game.Performance.Entities.AOT` 不在 HybridCLR HotUpdate Assemblies 中。
- [ ] 所有 HotUpdate DLL 均不引用 `Unity.Entities`。
- [ ] 所有 HotUpdate DLL 均不引用 `Unity.Burst`、`Unity.Jobs`、`Unity.Collections`。
- [ ] HotUpdate 公共接口不暴露 Entity/World/NativeContainer/JobHandle。
- [ ] Entities 模块关闭时，项目仍可编译并以 fallback 运行。
- [ ] Entities World 由 AOT 创建、更新和销毁。

## 25.4 网络

- [ ] 网络代码生成前已读取 `tgf-server` skill。
- [ ] 协议、DTO、消息号和错误码来自 TGF 服务端契约。
- [ ] AOT 传输层与 HotUpdate handler 分离。
- [ ] 心跳、超时、取消、重连和版本不兼容均有测试。
- [ ] 网络 DTO 生成物不可手改且 CI 可验证同步状态。

## 25.5 质量

- [ ] EditMode 与 PlayMode 测试通过。
- [ ] 至少一个真实 IL2CPP 目标平台启动冒烟通过。
- [ ] 存档 schema 迁移、配置校验和序列化有测试。
- [ ] Profiler、Memory Profiler 和 Profile Analyzer 能用于基线采样。
- [ ] CI 可在干净环境完成生成、测试、资源构建和 Player 构建。
- [ ] 文档包含安装、开发、构建、发布、热更、回滚和故障排查步骤。

# 26. 明确禁止事项

- 禁止将 Entities、System、Component、Aspect、Baker 放入 HotUpdate。
- 禁止将高性能 Burst Job 放入 HotUpdate 并期待 Burst 性能。
- 禁止 AOT 程序集直接引用 HotUpdate 具体类型。
- 禁止业务层直接调用平台 SDK。
- 禁止引入 DI 容器。
- 禁止同时把 YooAsset 和 Addressables 作为主资源系统。
- 禁止使用 `async void` 编写普通业务流程。
- 禁止无 CancellationToken 的长生命周期异步流程。
- 禁止散落资源地址、消息号和错误码魔法数字。
- 禁止手工修改 Luban/TGF/资源 ID 生成文件。
- 禁止用 DOTween 驱动权威战斗或网络状态。
- 禁止用巨大全局 EventBus 代替模块接口。
- 禁止正式存档使用 BinaryFormatter、Typeless 或无版本的 Contractless 格式。
- 禁止依赖浮动 Git 分支和自动升级包。
- 禁止未经目标平台 IL2CPP 测试就宣称热更链路完成。

# 27. 给 Codex 的最终实施指令

Codex 应将本文档视为约束规范，而不是参考建议。实施时遵守以下顺序：

1. 先创建并提交兼容性矩阵，不在版本未知时大规模生成代码。
2. 先建立 AOT/HotUpdate/Performance 的 asmdef 边界和自动扫描，再写业务样例。
3. 先打通最小可运行启动链路，再逐步接入资源、热更、配置、UI 和网络。
4. 网络代码生成前必须读取 `tgf-server` skill；服务端契约优先于客户端假设。
5. 默认只实现 Jobs/Burst 性能层；Entities 模块保留为关闭状态。
6. 只有性能报告与明确需求同时成立时，才启用独立 `Performance.Entities.AOT`。
7. 任何时候都不得让 Entities 进入热更新层。
8. 每个阶段提供可运行示例、自动测试、README 和失败时的明确诊断。
9. 发现 Unity 6.5 与第三方依赖不兼容时，记录事实、复现步骤和建议版本，不要偷偷降级或绕过验证。
10. 核心链路不得留下无实现的 `TODO`；付费资产本体、证书和真实服务器凭证除外。

# 28. 参考资料

以下链接用于版本与能力核验。项目落地时应再次确认目标日期的最新兼容状态。

- [Unity 6 release support](https://unity.com/releases/unity-6/support)
- [Unity 6.5 User Manual](https://docs.unity3d.com/6000.5/Documentation/Manual/UnityManual.html)
- [Unity 6000.5.10f1 release](https://unity.com/releases/editor/whats-new/6000.5.10f1)
- [Unity 6.5 Burst package](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.burst.html)
- [Unity 6.5 Input System package](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.inputsystem.html)
- [Unity 6.5 Cinemachine package](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.cinemachine.html)
- [Unity 6.5 Entities package](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.entities.html)
- [Unity 6.5 Localization package](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.localization.html)
- [Unity 6.5 2D Animation package](https://docs.unity3d.com/6000.5/Documentation/Manual/com.unity.2d.animation.html)
- [HybridCLR installation and supported versions](https://www.hybridclr.cn/en/docs/basic/install)
- [HybridCLR DOTS support and limitations](https://www.hybridclr.cn/en/docs/basic/dots)
- [HybridCLR Unity package repository](https://github.com/focus-creative-games/hybridclr_unity)
- [YooAsset releases](https://github.com/tuyoogame/YooAsset/releases)
- [UniTask releases](https://github.com/Cysharp/UniTask/releases)
- [Luban releases](https://github.com/focus-creative-games/luban/releases)
- [DOTween downloads](https://dotween.demigiant.com/download.php)
- [DOTween Pro](https://dotween.demigiant.com/pro.php)
- [A* Pathfinding Project changelog](https://arongranberg.com/astar/documentation/stable/changelog.html)
- [MessagePack for C#](https://github.com/MessagePack-CSharp/MessagePack-CSharp)
