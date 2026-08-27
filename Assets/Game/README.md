# Assets/Game 目录约定

此目录承载游戏框架自有的运行时代码、编辑器工具、生成物、内容与测试。第三方 UPM 包继续由 `Packages` 管理；已授权的 Asset Store 资产只能放入 `Assets/ThirdParty/<Vendor>/<Package>`，不得散落到业务模块。

## 分层目录

- `AOT/Contracts`：AOT 与热更新共同使用的稳定合同，不依赖 UnityEngine。
- `AOT/Bootstrap`：永久启动根和后续启动状态机，仅依赖 AOT 服务。
- `AOT/Foundation`：生命周期、时间、状态机与显式装配基础。
- `AOT/Infrastructure`：资源、网络、存档、平台、本地化、音频、日志和遥测。
- `AOT/Presentation`：uGUI、TMP、输入、摄像机、动画和特效适配。
- `AOT/Performance`：公开合同、Jobs/Burst 内核与寻路；不向热更新层泄漏原生容器。
- `HotUpdate`：入口、玩法、界面控制器、活动、网络处理器与 Luban 配置生成代码。
- `Generated`：网络契约、资源标识和链接保留文件；只允许生成器写入。
- `Content`：由 YooAsset 管理的启动、界面、角色、关卡、音频、本地化和着色器内容。
- `Scenes`：正式构建入口固定为 `Bootstrap.unity` 与 `Launcher.unity`，开发场景放入 `Development`。
- `Settings`：框架自有设置资产；Unity 模板生成的 URP 资产保留在 `Assets/Settings`。
- `Editor`：只在编辑器编译的生成、构建与验证工具。
- `Tests`：EditMode、PlayMode 和集成测试。

## 程序集规则

所有项目程序集都关闭 `autoReferenced` 和不必要的 `unsafe`。AOT 不得引用任何 `TGF.Game.HotUpdate.*`；HotUpdate 不得引用 Entities、Burst、Jobs、Collections 或 `Performance.Entities.AOT`。可选 Entities 模块只有在性能证据和明确需求同时成立后才会创建。

尚未启用的扩展模块只保留稳定的 asmdef 边界和目录说明，不放置占位类。进入 HybridCLR 清单的 Gameplay、Activities 等程序集必须包含被真实入口或测试消费的业务实现；后续实现必须进入所属程序集，不得回落到 `Assembly-CSharp`。
