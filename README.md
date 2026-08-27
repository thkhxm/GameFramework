# Unity 6.5 2D 游戏框架

本仓库正在按照 [Unity 6.5 2D 游戏框架搭建指南](Docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md) 实施。固定编辑器基线为 Unity `6000.5.10f1`。阶段 1 项目骨架已经通过验收，阶段 0 的 Player/多平台门禁和阶段 2–9 正在继续实施。

## 当前进度

- 已制定 [开发规划与阶段目标](Docs/DEVELOPMENT_PLAN.md)。
- 已建立 [版本与兼容性矩阵](Docs/VERSION_MATRIX.md)。
- 已创建 Universal 2D 项目并锁定 Unity 官方包与全部开源依赖。
- 已完成 Bootstrap → Launcher、25 个 asmdef、URP 2D、Input System、TMP 与项目设置基线。
- 已实现 ARCH001–ARCH008 的 fail-closed 架构扫描。
- 已通过 Unity EditMode `45/45`、PlayMode `1/1` 与真实启动标记验证。
- 已通过 NuGet 清洁恢复、HybridCLR Installer、MessagePack 源生成与 Luban 确定性生成。
- 详细证据见 [阶段 0 验证记录](Docs/STAGE0_VALIDATION.md)。

阶段 0 尚未完成：HybridCLR Generate/All、YooAsset Builtin/SBP、真实 IL2CPP 与多平台 Player 仍需逐项实测。DOTween Pro 与 A* Pro 等授权资产必须由用户合法提供；iOS 最终构建必须在 macOS/Xcode 环境执行。不得将当前状态描述为完整框架或生产可用版本。

## 本机验证入口

检查项目与锁定编辑器：

```powershell
unity projects info 'E:\aiproject\UnityProject\Framework' --non-interactive --format json
```

执行无界面 Editor 编译：

```powershell
unity run 'E:\aiproject\UnityProject\Framework' --timeout 900 --non-interactive --format json -- -nographics -accept-apiupdate
```

执行 EditMode 测试：

```powershell
unity test 'E:\aiproject\UnityProject\Framework' --mode EditMode --timeout 900 --non-interactive --format json -- -nographics
```

Unity CLI `1.0.0-beta.5` 仍属于实验版本。自动化应固定版本、显式指定项目路径并解析 JSON/NDJSON，不应解析人类可读进度文本。
