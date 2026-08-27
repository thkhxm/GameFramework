# ADR-0004：Entities 默认关闭，Jobs/Burst 为首选性能层

- 状态：已接受
- 日期：2026-08-27

## 背景

框架面向 2D 游戏，性能热点通常可以通过批量数据布局和 Jobs/Burst 解决。过早引入 Entities 会扩大版本、烘焙、调试和 HybridCLR 共存风险。

## 决策

先实现并基准测试 `TGF.Game.Performance.Jobs.AOT`。Entities 模块只保留默认关闭、可替换的 AOT 骨架；只有用户明确需求和阶段 7 Profiler 证据同时成立时才安装包并启用 `TGF_ENABLE_ENTITIES`。

## 后果

HotUpdate 永远不引用 DOTS 类型。性能接口只交换普通命令和快照。关闭 Entities 时无需修改玩法协议即可切换到 Jobs 或普通实现。
