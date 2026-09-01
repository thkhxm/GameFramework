using System;
using System.Collections.Generic;

namespace TGF.Game.Editor.FrameworkTools
{
    /// <summary>
    /// 框架菜单路径的唯一事实源。项目内其他类不得直接声明 MenuItem。
    /// </summary>
    public static class FrameworkMenuPaths
    {
        public const string Root = "TGF Framework/";
        public const string OpenControlCenter = Root + "打开框架控制台";

        public const string InstallMessagePack = Root + "项目初始化/安装或修复 MessagePack";
        public const string InstallHybridClr = Root + "项目初始化/安装或修复 HybridCLR";
        public const string ProvisionDotween = Root + "项目初始化/DOTween Pro/自动供给并验证";
        public const string ChooseAndProvisionDotween =
            Root + "项目初始化/DOTween Pro/选择配置包并自动供给";
        public const string CaptureDotween =
            Root + "项目初始化/DOTween Pro/捕获已 Setup 的本机配置包";
        public const string GenerateProjectSkeleton = Root + "项目初始化/生成项目骨架与基础场景";
        public const string GenerateBuildProfiles = Root + "项目初始化/生成 Build Profiles";

        public const string GenerateResourceIds = Root + "代码与数据生成/生成强类型资源 ID";
        public const string GenerateLocalization = Root + "代码与数据生成/生成本地化语言表";
        public const string GenerateLuban = Root + "代码与数据生成/生成 Luban 代码与数据";
        public const string SyncTgfProtocol = Root + "代码与数据生成/生成并同步 TGF 网络协议";
        public const string GeneratePresentationAssets = Root + "代码与数据生成/生成表现层资产";
        public const string GenerateYooAssetSettings = Root + "代码与数据生成/生成 YooAsset 六包设置";

        public const string OpenResourceBuildPanel = Root + "资源构建/打开资源构建面板";
        public const string OpenPlayerBuildPanel = Root + "应用构建/打开应用构建面板";
        public const string GenerateAllWindows = Root + "应用构建/HybridCLR Generate All/Windows";
        public const string GenerateAllAndroid = Root + "应用构建/HybridCLR Generate All/Android";
        public const string GenerateAllIos = Root + "应用构建/HybridCLR Generate All/iOS";
        public const string GenerateAllWebGl = Root + "应用构建/HybridCLR Generate All/WebGL";

        public const string RunFullPreflight = Root + "验证与诊断/运行框架完整预检";
        public const string ValidateArchitecture = Root + "验证与诊断/架构依赖扫描";
        public const string ValidateMessagePack = Root + "验证与诊断/验证 MessagePack";
        public const string ValidateDotween = Root + "验证与诊断/验证 DOTween AOT";
        public const string ValidateHybridClr = Root + "验证与诊断/验证 HybridCLR";
        public const string ValidatePresentation = Root + "验证与诊断/验证表现层";
        public const string ValidateSaveAndLocalization = Root + "验证与诊断/验证存档与本地化";
        public const string ValidatePerformance = Root + "验证与诊断/验证性能层";

        public const string BuildHotUpdateDemo = Root + "示例与性能/构建代码热更演示";
        public const string RunBenchmark = Root + "示例与性能/运行一万对象基准";
        public const string ImportPlayerEvidence = Root + "示例与性能/导入 Player 性能证据";

        public static IReadOnlyList<string> All { get; } = Array.AsReadOnly(new[]
        {
            OpenControlCenter,
            InstallMessagePack,
            InstallHybridClr,
            ProvisionDotween,
            ChooseAndProvisionDotween,
            CaptureDotween,
            GenerateProjectSkeleton,
            GenerateBuildProfiles,
            GenerateResourceIds,
            GenerateLocalization,
            GenerateLuban,
            SyncTgfProtocol,
            GeneratePresentationAssets,
            GenerateYooAssetSettings,
            OpenResourceBuildPanel,
            OpenPlayerBuildPanel,
            GenerateAllWindows,
            GenerateAllAndroid,
            GenerateAllIos,
            GenerateAllWebGl,
            RunFullPreflight,
            ValidateArchitecture,
            ValidateMessagePack,
            ValidateDotween,
            ValidateHybridClr,
            ValidatePresentation,
            ValidateSaveAndLocalization,
            ValidatePerformance,
            BuildHotUpdateDemo,
            RunBenchmark,
            ImportPlayerEvidence,
        });
    }
}
