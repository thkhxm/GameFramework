using UnityEngine;

namespace TGF.Game.Editor.Build
{
    public enum FrameworkBuildTarget
    {
        Windows64 = 0,
        Android = 1,
        Ios = 2,
        WebGl = 3,
    }

    public enum FrameworkResourceMode
    {
        OfflinePlayMode = 0,
        HostPlayMode = 1,
        WebPlayMode = 2,
    }

    public enum FrameworkServerEnvironment
    {
        Development = 0,
        Production = 1,
    }

    public enum FrameworkBuildLogLevel
    {
        Trace = 0,
        Information = 1,
        Warning = 2,
    }

    public enum FrameworkSigningMode
    {
        None = 0,
        AndroidEnvironment = 1,
        IosEnvironment = 2,
        ExternalArtifact = 3,
    }

    /// <summary>
    /// 作为 Unity BuildProfile 子资产保存框架专用的确定性构建设置。
    /// </summary>
    public sealed class FrameworkBuildProfileSettings : ScriptableObject
    {
        [SerializeField]
        private string profileId = string.Empty;

        [SerializeField]
        private string displayName = string.Empty;

        [SerializeField]
        private FrameworkBuildTarget target;

        [SerializeField]
        private FrameworkResourceMode resourceMode;

        [SerializeField]
        private FrameworkServerEnvironment serverEnvironment;

        [SerializeField]
        private FrameworkBuildLogLevel logLevel;

        [SerializeField]
        private FrameworkSigningMode signingMode;

        [SerializeField]
        private string outputPath = string.Empty;

        [SerializeField]
        private string requiredModuleId = string.Empty;

        [SerializeField]
        private bool developmentBuild;

        [SerializeField]
        private bool androidAppBundle;

        [SerializeField]
        private bool playerSmokeSupported;

        [SerializeField]
        private string defaultSdkSelectionId = "sdk-none";

        public string ProfileId => profileId;

        public string DisplayName => displayName;

        public FrameworkBuildTarget Target => target;

        public FrameworkResourceMode ResourceMode => resourceMode;

        public FrameworkServerEnvironment ServerEnvironment => serverEnvironment;

        public FrameworkBuildLogLevel LogLevel => logLevel;

        public FrameworkSigningMode SigningMode => signingMode;

        public string OutputPath => outputPath;

        public string RequiredModuleId => requiredModuleId;

        public bool DevelopmentBuild => developmentBuild;

        public bool AndroidAppBundle => androidAppBundle;

        public bool PlayerSmokeSupported => playerSmokeSupported;

        public string DefaultSdkSelectionId => defaultSdkSelectionId;

        public void Configure(FrameworkBuildDefinition definition)
        {
            profileId = definition.ProfileId;
            displayName = definition.DisplayName;
            target = definition.Target;
            resourceMode = definition.ResourceMode;
            serverEnvironment = definition.ServerEnvironment;
            logLevel = definition.LogLevel;
            signingMode = definition.SigningMode;
            outputPath = definition.OutputPath;
            requiredModuleId = definition.RequiredModuleId;
            developmentBuild = definition.DevelopmentBuild;
            androidAppBundle = definition.AndroidAppBundle;
            playerSmokeSupported = definition.PlayerSmokeSupported;
            defaultSdkSelectionId = definition.DefaultSdkSelectionId;
        }
    }
}
