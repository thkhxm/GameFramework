# Unity 6.5 2D 游戏框架

本仓库正在按照 [Unity 6.5 2D 游戏框架搭建指南](Docs/Unity_6.5_2D_Game_Framework_Codex_Guide.md) 实施。固定编辑器基线为 Unity `6000.5.10f1`，当前处于阶段 0“兼容性矩阵”，尚未进入业务框架大规模生成。

## 当前进度

- 已制定 [开发规划与阶段目标](Docs/DEVELOPMENT_PLAN.md)。
- 已建立 [版本与兼容性矩阵](Docs/VERSION_MATRIX.md)。
- 已创建 Universal 2D 项目并锁定 Unity 官方包。
- 已通过首次无界面 Editor 编译和 EditMode 测试运行器验证。
- 详细证据见 [阶段 0 验证记录](Docs/STAGE0_VALIDATION.md)。

阶段 0 尚未完成：HybridCLR、YooAsset、UniTask、Luban、MessagePack、授权资产和多平台 Player 构建仍需逐项实测。不得将当前状态描述为完整框架或生产可用版本。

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
