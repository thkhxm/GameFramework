using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.Editor.Build
{
    /// <summary>
    /// 不依赖 BuildProfile 序列化细节的不可变构建定义。
    /// </summary>
    public sealed class FrameworkBuildDefinition
    {
        public FrameworkBuildDefinition(
            string profileId,
            string assetName,
            string displayName,
            FrameworkBuildTarget target,
            FrameworkResourceMode resourceMode,
            FrameworkServerEnvironment serverEnvironment,
            FrameworkBuildLogLevel logLevel,
            FrameworkSigningMode signingMode,
            string outputPath,
            string requiredModuleId,
            bool developmentBuild,
            bool androidAppBundle,
            bool playerSmokeSupported,
            string defaultSdkSelectionId,
            params string[] scriptingDefines)
        {
            ProfileId = profileId;
            AssetName = assetName;
            DisplayName = displayName;
            Target = target;
            ResourceMode = resourceMode;
            ServerEnvironment = serverEnvironment;
            LogLevel = logLevel;
            SigningMode = signingMode;
            OutputPath = outputPath;
            RequiredModuleId = requiredModuleId;
            DevelopmentBuild = developmentBuild;
            AndroidAppBundle = androidAppBundle;
            PlayerSmokeSupported = playerSmokeSupported;
            DefaultSdkSelectionId = string.IsNullOrWhiteSpace(defaultSdkSelectionId)
                ? throw new ArgumentException("默认 SDK 选择不能为空。", nameof(defaultSdkSelectionId))
                : defaultSdkSelectionId;
            ScriptingDefines = scriptingDefines ?? Array.Empty<string>();
        }

        public string ProfileId { get; }

        public string AssetName { get; }

        public string DisplayName { get; }

        public FrameworkBuildTarget Target { get; }

        public FrameworkResourceMode ResourceMode { get; }

        public FrameworkServerEnvironment ServerEnvironment { get; }

        public FrameworkBuildLogLevel LogLevel { get; }

        public FrameworkSigningMode SigningMode { get; }

        public string OutputPath { get; }

        public string RequiredModuleId { get; }

        public bool DevelopmentBuild { get; }

        public bool AndroidAppBundle { get; }

        public bool PlayerSmokeSupported { get; }

        public string DefaultSdkSelectionId { get; }

        public IReadOnlyList<string> ScriptingDefines { get; }
    }

    /// <summary>
    /// 构建 Profile 的唯一事实源；生成器、验证器和命令行构建共用该目录。
    /// </summary>
    public static class FrameworkBuildProfileCatalog
    {
        public const string BootstrapScenePath = "Assets/Game/Scenes/Bootstrap.unity";
        public const string LauncherScenePath = "Assets/Game/Scenes/Launcher.unity";

        private static readonly FrameworkBuildDefinition[] definitions =
        {
            new FrameworkBuildDefinition(
                "development-windows",
                "Development-Windows",
                "Development-Windows",
                FrameworkBuildTarget.Windows64,
                FrameworkResourceMode.OfflinePlayMode,
                FrameworkServerEnvironment.Development,
                FrameworkBuildLogLevel.Trace,
                FrameworkSigningMode.None,
                "Builds/Development/Windows/TGFFramework.exe",
                "windows-il2cpp",
                true,
                false,
                true,
                "sdk-none",
                "TGF_BUILD_DEVELOPMENT",
                "TGF_RESOURCE_OFFLINE",
                "TGF_LOG_TRACE",
                "TGF_SERVER_DEVELOPMENT"),
            new FrameworkBuildDefinition(
                DevelopmentHostProfile.Id,
                "Development-Windows-Host",
                "Development-Windows-Host",
                FrameworkBuildTarget.Windows64,
                FrameworkResourceMode.HostPlayMode,
                FrameworkServerEnvironment.Development,
                FrameworkBuildLogLevel.Trace,
                FrameworkSigningMode.None,
                "Builds/Development/WindowsHost/TGFFramework.exe",
                "windows-il2cpp",
                true,
                false,
                true,
                "sdk-none",
                "TGF_BUILD_DEVELOPMENT",
                "TGF_RESOURCE_HOST",
                "TGF_LOG_TRACE",
                "TGF_SERVER_DEVELOPMENT"),
            new FrameworkBuildDefinition(
                "release-windows",
                "Release-Windows",
                "Release-Windows",
                FrameworkBuildTarget.Windows64,
                FrameworkResourceMode.HostPlayMode,
                FrameworkServerEnvironment.Production,
                FrameworkBuildLogLevel.Information,
                FrameworkSigningMode.ExternalArtifact,
                "Builds/Release/Windows/TGFFramework.exe",
                "windows-il2cpp",
                false,
                false,
                true,
                "sdk-none",
                "TGF_BUILD_RELEASE",
                "TGF_RESOURCE_HOST",
                "TGF_LOG_INFORMATION",
                "TGF_SERVER_PRODUCTION"),
            new FrameworkBuildDefinition(
                "development-android",
                "Development-Android",
                "Development-Android",
                FrameworkBuildTarget.Android,
                FrameworkResourceMode.OfflinePlayMode,
                FrameworkServerEnvironment.Development,
                FrameworkBuildLogLevel.Trace,
                FrameworkSigningMode.None,
                "Builds/Development/Android/TGFFramework.apk",
                "android",
                true,
                false,
                false,
                "sdk-none",
                "TGF_BUILD_DEVELOPMENT",
                "TGF_RESOURCE_OFFLINE",
                "TGF_LOG_TRACE",
                "TGF_SERVER_DEVELOPMENT"),
            new FrameworkBuildDefinition(
                "release-android",
                "Release-Android",
                "Release-Android",
                FrameworkBuildTarget.Android,
                FrameworkResourceMode.HostPlayMode,
                FrameworkServerEnvironment.Production,
                FrameworkBuildLogLevel.Information,
                FrameworkSigningMode.AndroidEnvironment,
                "Builds/Release/Android/TGFFramework.aab",
                "android",
                false,
                true,
                false,
                "sdk-none",
                "TGF_BUILD_RELEASE",
                "TGF_RESOURCE_HOST",
                "TGF_LOG_INFORMATION",
                "TGF_SERVER_PRODUCTION"),
            new FrameworkBuildDefinition(
                "release-ios",
                "Release-iOS",
                "Release-iOS",
                FrameworkBuildTarget.Ios,
                FrameworkResourceMode.HostPlayMode,
                FrameworkServerEnvironment.Production,
                FrameworkBuildLogLevel.Information,
                FrameworkSigningMode.IosEnvironment,
                "Builds/Release/iOS",
                "ios",
                false,
                false,
                false,
                "sdk-none",
                "TGF_BUILD_RELEASE",
                "TGF_RESOURCE_HOST",
                "TGF_LOG_INFORMATION",
                "TGF_SERVER_PRODUCTION"),
            new FrameworkBuildDefinition(
                "webgl-minigame",
                "WebGL-MiniGame",
                "WebGL/MiniGame",
                FrameworkBuildTarget.WebGl,
                FrameworkResourceMode.WebPlayMode,
                FrameworkServerEnvironment.Production,
                FrameworkBuildLogLevel.Information,
                FrameworkSigningMode.None,
                "Builds/Release/WebGL",
                "webgl",
                false,
                false,
                false,
                "sdk-none",
                "TGF_BUILD_RELEASE",
                "TGF_RESOURCE_WEB",
                "TGF_LOG_INFORMATION",
                "TGF_SERVER_PRODUCTION",
                "TGF_PLATFORM_WEBGL"),
        };

        public static IReadOnlyList<FrameworkBuildDefinition> Definitions => definitions;

        public static FrameworkBuildDefinition GetRequired(string profileId)
        {
            if (string.IsNullOrWhiteSpace(profileId))
            {
                throw new ArgumentException("构建 Profile 标识不能为空。", nameof(profileId));
            }

            foreach (var definition in definitions)
            {
                if (string.Equals(definition.ProfileId, profileId, StringComparison.OrdinalIgnoreCase))
                {
                    return definition;
                }
            }

            throw new ArgumentException($"未知构建 Profile：{profileId}。", nameof(profileId));
        }
    }
}
