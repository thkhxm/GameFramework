using TGF.Game.Editor.Build;
using TGF.Game.Editor;
using TGF.Game.Editor.Stage0;
using TGF.Game.Editor.Stage3;
using TGF.Game.Editor.Stage4;
using TGF.Game.Editor.Stage5;
using TGF.Game.Editor.Stage7;
using TGF.Game.Editor.Validation.Architecture;
using UnityEditor;

namespace TGF.Game.Editor.FrameworkTools
{
    /// <summary>
    /// 项目中唯一允许声明 TGF Framework MenuItem 的类型。
    /// </summary>
    public static class FrameworkMenuCommands
    {
        [MenuItem(FrameworkMenuPaths.OpenControlCenter, false, 1)]
        public static void OpenControlCenter()
        {
            FrameworkControlCenterWindow.Open();
        }

        [MenuItem(FrameworkMenuPaths.InstallMessagePack)]
        public static void InstallMessagePack()
        {
            Run("安装或修复 MessagePack", Stage0DependencyInstaller.InstallMessagePack);
        }

        [MenuItem(FrameworkMenuPaths.InstallHybridClr)]
        public static void InstallHybridClr()
        {
            Run("安装或修复 HybridCLR", Stage0DependencyInstaller.InstallHybridClr);
        }

        [MenuItem(FrameworkMenuPaths.ProvisionDotween)]
        public static void ProvisionDotween()
        {
            Run(
                "DOTween Pro 自动供给",
                DotweenProProvisioner.ProvisionDefaultConfiguredPackageFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.ChooseAndProvisionDotween)]
        public static void ChooseAndProvisionDotween()
        {
            Run(
                "选择 DOTween Pro 配置包并自动供给",
                DotweenProProvisioner.ChooseAndProvisionConfiguredPackageFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.CaptureDotween)]
        public static void CaptureDotween()
        {
            Run(
                "捕获已 Setup 的 DOTween Pro 本机配置包",
                DotweenProProvisioner.CaptureConfiguredPackageFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.GenerateProjectSkeleton)]
        public static void GenerateProjectSkeleton()
        {
            Run("生成项目骨架与基础场景", Stage1ProjectGenerator.GenerateFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.GenerateBuildProfiles)]
        public static void GenerateBuildProfiles()
        {
            Run("生成 Build Profiles", FrameworkBuildProfileGenerator.GenerateFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.GenerateResourceIds)]
        public static void GenerateResourceIds()
        {
            Run("生成强类型资源 ID", Stage3ResourceIdGenerator.Generate);
        }

        [MenuItem(FrameworkMenuPaths.GenerateLocalization)]
        public static void GenerateLocalization()
        {
            Run("生成本地化语言表", Stage5LocalizationAssetGenerator.Generate);
        }

        [MenuItem(FrameworkMenuPaths.GenerateLuban)]
        public static void GenerateLuban()
        {
            Run("生成 Luban 代码与数据", FrameworkFormalOperations.RunLuban);
        }

        [MenuItem(FrameworkMenuPaths.SyncTgfProtocol)]
        public static void SyncTgfProtocol()
        {
            Run("生成并同步 TGF 网络协议", FrameworkFormalOperations.SyncTgfProtocol);
        }

        [MenuItem(FrameworkMenuPaths.GeneratePresentationAssets)]
        public static void GeneratePresentationAssets()
        {
            Run("生成表现层资产", Stage4AssetGenerator.Generate);
        }

        [MenuItem(FrameworkMenuPaths.GenerateYooAssetSettings)]
        public static void GenerateYooAssetSettings()
        {
            Run("生成 YooAsset 六包设置", Stage3YooAssetProjectGenerator.Generate);
        }

        [MenuItem(FrameworkMenuPaths.OpenResourceBuildPanel)]
        public static void OpenResourceBuildPanel()
        {
            FrameworkControlCenterWindow.Open();
        }

        [MenuItem(FrameworkMenuPaths.OpenPlayerBuildPanel)]
        public static void OpenPlayerBuildPanel()
        {
            FrameworkControlCenterWindow.Open();
        }

        [MenuItem(FrameworkMenuPaths.GenerateAllWindows)]
        public static void GenerateAllWindows()
        {
            Run("HybridCLR Generate All/Windows", () => FrameworkFormalOperations.GenerateAll("Windows"));
        }

        [MenuItem(FrameworkMenuPaths.GenerateAllAndroid)]
        public static void GenerateAllAndroid()
        {
            Run("HybridCLR Generate All/Android", () => FrameworkFormalOperations.GenerateAll("Android"));
        }

        [MenuItem(FrameworkMenuPaths.GenerateAllIos)]
        public static void GenerateAllIos()
        {
            Run("HybridCLR Generate All/iOS", () => FrameworkFormalOperations.GenerateAll("iOS"));
        }

        [MenuItem(FrameworkMenuPaths.GenerateAllWebGl)]
        public static void GenerateAllWebGl()
        {
            Run("HybridCLR Generate All/WebGL", () => FrameworkFormalOperations.GenerateAll("WebGL"));
        }

        [MenuItem(FrameworkMenuPaths.RunFullPreflight)]
        public static void RunFullPreflight()
        {
            Run("运行框架完整预检", () =>
            {
                MessagePackStage0Probe.Run();
                DotweenProProvisioner.ValidateConfigured();
                Stage3HybridClrGate.ValidateInstallation();
                ArchitectureDependencyScan.RunFromMenu();
                Stage4StaticValidator.Validate();
                Stage5StaticValidator.Validate();
                Stage7StaticValidator.Validate();
                FrameworkBuildStaticValidator.Validate();
            });
        }

        [MenuItem(FrameworkMenuPaths.ValidateArchitecture)]
        public static void ValidateArchitecture()
        {
            Run("架构依赖扫描", ArchitectureDependencyScan.RunFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.ValidateMessagePack)]
        public static void ValidateMessagePack()
        {
            Run("验证 MessagePack", MessagePackStage0Probe.Run);
        }

        [MenuItem(FrameworkMenuPaths.ValidateDotween)]
        public static void ValidateDotween()
        {
            Run("验证 DOTween AOT", DotweenProProvisioner.ValidateFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.ValidateHybridClr)]
        public static void ValidateHybridClr()
        {
            Run("验证 HybridCLR", Stage3HybridClrGate.ValidateInstallation);
        }

        [MenuItem(FrameworkMenuPaths.ValidatePresentation)]
        public static void ValidatePresentation()
        {
            Run("验证表现层", Stage4StaticValidator.Validate);
        }

        [MenuItem(FrameworkMenuPaths.ValidateSaveAndLocalization)]
        public static void ValidateSaveAndLocalization()
        {
            Run("验证存档与本地化", Stage5StaticValidator.Validate);
        }

        [MenuItem(FrameworkMenuPaths.ValidatePerformance)]
        public static void ValidatePerformance()
        {
            Run("验证性能层", Stage7StaticValidator.Validate);
        }

        [MenuItem(FrameworkMenuPaths.BuildHotUpdateDemo)]
        public static void BuildHotUpdateDemo()
        {
            Run("构建代码热更演示", Stage3HotUpdateDemoBuilder.BuildDemo);
        }

        [MenuItem(FrameworkMenuPaths.RunBenchmark)]
        public static void RunBenchmark()
        {
            Run("运行一万对象基准", Stage7BenchmarkRunner.RunFromMenu);
        }

        [MenuItem(FrameworkMenuPaths.ImportPlayerEvidence)]
        public static void ImportPlayerEvidence()
        {
            Run("导入 Player 性能证据", Stage7PlayerEvidenceImporter.ImportFromMenu);
        }

        private static void Run(string title, System.Action action)
        {
            FrameworkFormalOperations.RunInteractive(title, action);
        }
    }
}
