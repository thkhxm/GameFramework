using System;
using System.IO;
using System.Security.Cryptography;
using TGF.Game.Editor.ThirdPartySdk;
using TGF.Game.Contracts;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TGF.Game.Editor.Build
{
    /// <summary>
    /// 阶段九唯一 Player 构建入口；BuildProfile 决定平台与固定语义，凭据只从环境注入。
    /// </summary>
    public static class FrameworkBuildCommand
    {
        public const string ReadyMarker = "[FRAMEWORK_PLAYER_BUILD_SUCCEEDED]";

        public static void BuildFromCli()
        {
            Build(
                ReadCommandLineValue("-tgfBuildProfile", "development-windows"),
                ReadCommandLineValue("-tgfBuildOutput", string.Empty),
                ReadCommandLineValue(
                    "-stage3PackageVersion",
                    Environment.GetEnvironmentVariable("TGF_RESOURCE_VERSION")),
                false);
        }

        /// <summary>
        /// 使用已准备且通过相容性验证的内容，在当前 Editor 中执行正式 Player 构建。
        /// </summary>
        public static void Build(
            string profileId,
            string outputPath,
            string packageVersion,
            bool cleanOutput)
        {
            var definition = FrameworkBuildProfileCatalog.GetRequired(profileId);
            FrameworkBuildProfileGenerator.GenerateAll();
            FrameworkBuildStaticValidator.Validate();
            var profile = FrameworkBuildProfileGenerator.FindProfile(definition)
                ?? throw new InvalidOperationException($"缺少 BuildProfile：{definition.AssetName}。");
            var sdkWorkspace = SdkBuildIntegration.ValidateBeforeBuild(
                FrameworkBuildStaticValidator.GetBuildTarget(definition.Target));
            outputPath = ResolveOutputPath(
                string.IsNullOrWhiteSpace(outputPath) ? definition.OutputPath : outputPath);

            var preparedManifest = FrameworkBuildManifestGenerator.ReadAndValidate();
            ValidatePreparedManifest(definition, preparedManifest, sdkWorkspace);
            var requestedPackageVersion = FrameworkReleaseCompatibilityValidator
                .RequireSafePackageVersion(packageVersion);
            FrameworkReleaseCompatibilityValidator.ValidatePreparedContent(
                definition,
                requestedPackageVersion);
            if (cleanOutput)
            {
                DeleteOwnedBuildOutput(outputPath);
            }

            using (var scope = new PlayerSettingsScope(definition))
            {
                scope.ApplySigningFromEnvironment();
                var report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
                {
                    buildProfile = profile,
                    locationPathName = outputPath,
                    options = CreateBuildOptions(definition),
                });
                var reportDocument = WriteBuildReport(
                    report,
                    definition,
                    outputPath,
                    preparedManifest,
                    sdkWorkspace,
                    scope.UnitySigningConfigured);
                if (report.summary.result != BuildResult.Succeeded)
                {
                    throw new InvalidOperationException(
                        $"{definition.DisplayName} 构建失败：errors={report.summary.totalErrors} warnings={report.summary.totalWarnings}。");
                }

                if (!reportDocument.platformMatches
                    || !reportDocument.outputPathMatches
                    || reportDocument.connectWithProfiler !=
                       reportDocument.connectWithProfilerRequested)
                {
                    throw new InvalidOperationException(
                        $"{definition.DisplayName} 的 BuildReport 与请求不一致：" +
                        $"platform={reportDocument.actualPlatform}/{reportDocument.expectedPlatform}，" +
                        $"output={reportDocument.actualOutputPath}/{reportDocument.requestedOutputPath}，" +
                        $"connectWithProfiler={reportDocument.connectWithProfiler}/" +
                        $"{reportDocument.connectWithProfilerRequested}。");
                }

                Debug.Log(
                    $"{ReadyMarker} profile={definition.ProfileId} output={outputPath} size={report.summary.totalSize}。");
            }
        }

        private static void DeleteOwnedBuildOutput(string outputPath)
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var buildsRoot = Path.GetFullPath(Path.Combine(projectRoot, "Builds"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var resolvedOutput = Path.GetFullPath(outputPath);
            if (!resolvedOutput.StartsWith(
                    buildsRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"正式构建只允许清理 Builds 下的目标产物：{resolvedOutput}。");
            }

            string ownedRoot = Path.HasExtension(resolvedOutput)
                ? Path.GetDirectoryName(resolvedOutput)
                : resolvedOutput;
            if (Directory.Exists(ownedRoot))
            {
                Directory.Delete(ownedRoot, true);
            }
            else if (File.Exists(resolvedOutput))
            {
                File.Delete(resolvedOutput);
            }
        }

        private static void ValidatePreparedManifest(
            FrameworkBuildDefinition definition,
            TGF.Game.Contracts.BuildManifestDocument manifest,
            SdkWorkspaceSnapshot sdkWorkspace)
        {
            if (!string.Equals(definition.ProfileId, manifest.profileId, StringComparison.Ordinal)
                || !string.Equals(definition.Target.ToString(), manifest.target, StringComparison.Ordinal)
                || !string.Equals(
                    definition.ResourceMode.ToString(),
                    manifest.resourceMode,
                    StringComparison.Ordinal)
                || !string.Equals(
                    definition.ServerEnvironment.ToString(),
                    manifest.serverEnvironment,
                    StringComparison.Ordinal)
                || !string.Equals(
                    definition.LogLevel.ToString(),
                    manifest.logLevel,
                    StringComparison.Ordinal)
                || !string.Equals(
                    manifest.sdkSelectionId,
                    sdkWorkspace.SelectionId,
                    StringComparison.Ordinal)
                || !string.Equals(
                    manifest.sdkGraphSha256,
                    sdkWorkspace.SdkGraphSha256,
                    StringComparison.Ordinal)
                || !string.Equals(
                    manifest.packagesManifestSha256,
                    sdkWorkspace.ManifestSha256,
                    StringComparison.Ordinal)
                || !string.Equals(
                    manifest.packagesLockSha256,
                    sdkWorkspace.PackagesLockSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "已准备的 BuildManifest 与当前 Build Profile 不一致；禁止在 Player 构建阶段覆盖清单。");
            }
        }

        private static BuildOptions CreateBuildOptions(FrameworkBuildDefinition definition)
        {
            var options = BuildOptions.DetailedBuildReport;
            if (definition.DevelopmentBuild)
            {
                options |= BuildOptions.Development;
                options |= BuildOptions.AllowDebugging;
                if (string.Equals(
                        Environment.GetEnvironmentVariable("TGF_CONNECT_PROFILER"),
                        "1",
                        StringComparison.Ordinal))
                {
                    options |= BuildOptions.ConnectWithProfiler;
                }
            }
            else
            {
                options |= BuildOptions.CompressWithLz4HC;
            }

            return options;
        }

        private static string ResolveOutputPath(string configuredPath)
        {
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                throw new ArgumentException("Player 输出路径不能为空。", nameof(configuredPath));
            }

            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var output = Path.GetFullPath(Path.IsPathRooted(configuredPath)
                ? configuredPath
                : Path.Combine(projectRoot, configuredPath));
            if (string.Equals(output, projectRoot, StringComparison.OrdinalIgnoreCase)
                || output.StartsWith(
                    Path.Combine(projectRoot, "Assets") + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("Player 输出不得指向项目根目录或 Assets 目录。");
            }

            var directory = Path.HasExtension(output) ? Path.GetDirectoryName(output) : output;
            Directory.CreateDirectory(directory);
            return output;
        }

        private static FrameworkBuildReportDocument WriteBuildReport(
            BuildReport report,
            FrameworkBuildDefinition definition,
            string outputPath,
            TGF.Game.Contracts.BuildManifestDocument preparedManifest,
            SdkWorkspaceSnapshot sdkWorkspace,
            bool unitySigningConfigured)
        {
            if (report == null)
            {
                throw new ArgumentNullException(nameof(report));
            }

            var summary = report.summary;
            var expectedPlatform = FrameworkBuildStaticValidator.GetBuildTarget(definition.Target);
            var requestedOutputPath = NormalizeOutputPath(outputPath);
            var actualOutputPath = NormalizeOutputPath(summary.outputPath);
            var connectWithProfiler =
                (summary.options & BuildOptions.ConnectWithProfiler) != BuildOptions.None;
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var sdkAuditRelativePath = Path.Combine(
                    "Artifacts",
                    "SdkAudit",
                    definition.ProfileId,
                    sdkWorkspace.SelectionId,
                    preparedManifest.manifestSha256,
                    "sdk-audit.json")
                .Replace('\\', '/');
            var sdkAuditPath = Path.Combine(
                projectRoot,
                sdkAuditRelativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(sdkAuditPath))
            {
                throw new FileNotFoundException(
                    "Player 构建完成后缺少第三方 SDK 最终产物审计。",
                    sdkAuditPath);
            }

            var document = new FrameworkBuildReportDocument
            {
                schemaVersion = 2,
                profileId = definition.ProfileId,
                displayName = definition.DisplayName,
                target = definition.Target.ToString(),
                expectedPlatform = expectedPlatform.ToString(),
                actualPlatform = summary.platform.ToString(),
                actualPlatformGroup = summary.platformGroup.ToString(),
                platformMatches = summary.platform == expectedPlatform,
                unityVersion = Application.unityVersion,
                sourceRevision = preparedManifest.sourceRevision,
                buildNumber = preparedManifest.buildNumber,
                manifestSha256 = preparedManifest.manifestSha256,
                sdkSelectionId = sdkWorkspace.SelectionId,
                sdkGraphSha256 = sdkWorkspace.SdkGraphSha256,
                sdkLockSha256 = sdkWorkspace.LockSha256,
                sdkCatalogSha256 = sdkWorkspace.CatalogSha256,
                packagesManifestSha256 = sdkWorkspace.ManifestSha256,
                packagesLockSha256 = sdkWorkspace.PackagesLockSha256,
                sdkAuditPath = sdkAuditRelativePath,
                sdkAuditSha256 = ComputeFileSha256(sdkAuditPath),
                result = summary.result.ToString(),
                outputPath = actualOutputPath,
                requestedOutputPath = requestedOutputPath,
                actualOutputPath = actualOutputPath,
                outputPathMatches = PathsEqual(requestedOutputPath, actualOutputPath),
                connectWithProfiler = connectWithProfiler,
                connectWithProfilerRequested = string.Equals(
                    Environment.GetEnvironmentVariable("TGF_CONNECT_PROFILER"),
                    "1",
                    StringComparison.Ordinal),
                buildOptions = summary.options.ToString(),
                totalBytes = summary.totalSize.ToString(),
                totalSeconds = summary.totalTime.TotalSeconds,
                totalErrors = summary.totalErrors,
                totalWarnings = summary.totalWarnings,
                unitySigningConfigured = unitySigningConfigured,
                externalSigningRequired = definition.SigningMode == FrameworkSigningMode.ExternalArtifact,
            };
            var reportDirectory = Path.Combine(
                projectRoot,
                "Artifacts",
                "BuildReports",
                definition.ProfileId,
                sdkWorkspace.SelectionId,
                preparedManifest.manifestSha256);
            Directory.CreateDirectory(reportDirectory);
            var reportContent = JsonUtility.ToJson(document, true).Replace("\r\n", "\n") + "\n";
            var reportPath = Path.Combine(reportDirectory, "build-report.json");
            File.WriteAllText(reportPath, reportContent);
            var compatibilityReportDirectory = Path.Combine(projectRoot, "Artifacts", "BuildReports");
            Directory.CreateDirectory(compatibilityReportDirectory);
            File.WriteAllText(
                Path.Combine(compatibilityReportDirectory, $"{definition.ProfileId}.json"),
                reportContent);
            return document;
        }

        private static string ComputeFileSha256(string path)
        {
            using (var stream = File.OpenRead(path))
            using (var sha256 = SHA256.Create())
            {
                return BitConverter.ToString(sha256.ComputeHash(stream))
                    .Replace("-", string.Empty)
                    .ToLowerInvariant();
            }
        }

        private static string NormalizeOutputPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            return Path.GetFullPath(path).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
        }

        private static bool PathsEqual(string left, string right)
        {
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            {
                return false;
            }

            var comparison = Application.platform == RuntimePlatform.WindowsEditor
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            return string.Equals(left, right, comparison);
        }

        private static string ReadCommandLineValue(string name, string fallback)
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return fallback;
        }

        private sealed class PlayerSettingsScope : IDisposable
        {
            private readonly FrameworkBuildDefinition definition;
            private readonly NamedBuildTarget namedTarget;
            private readonly ScriptingImplementation previousBackend;
            private readonly ManagedStrippingLevel previousStripping;
            private readonly Il2CppCompilerConfiguration previousCompilerConfiguration;
            private readonly InsecureHttpOption previousHttpOption;
            private readonly bool previousBuildAppBundle;
            private readonly bool previousUseCustomKeystore;
            private readonly string previousKeystoreName;
            private readonly string previousKeystorePass;
            private readonly string previousKeyaliasName;
            private readonly string previousKeyaliasPass;
            private readonly string previousIosTeamId;
            private readonly bool previousIosAutomaticSigning;

            public PlayerSettingsScope(FrameworkBuildDefinition definition)
            {
                this.definition = definition;
                namedTarget = FrameworkBuildStaticValidator.GetNamedTarget(definition.Target);
                previousBackend = PlayerSettings.GetScriptingBackend(namedTarget);
                previousStripping = PlayerSettings.GetManagedStrippingLevel(namedTarget);
                previousCompilerConfiguration = PlayerSettings.GetIl2CppCompilerConfiguration(namedTarget);
                previousBuildAppBundle = EditorUserBuildSettings.buildAppBundle;
                previousHttpOption = PlayerSettings.insecureHttpOption;
                previousUseCustomKeystore = PlayerSettings.Android.useCustomKeystore;
                previousKeystoreName = PlayerSettings.Android.keystoreName;
                previousKeystorePass = PlayerSettings.Android.keystorePass;
                previousKeyaliasName = PlayerSettings.Android.keyaliasName;
                previousKeyaliasPass = PlayerSettings.Android.keyaliasPass;
                previousIosTeamId = PlayerSettings.iOS.appleDeveloperTeamID;
                previousIosAutomaticSigning = PlayerSettings.iOS.appleEnableAutomaticSigning;

                PlayerSettings.SetScriptingBackend(namedTarget, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetManagedStrippingLevel(namedTarget, ManagedStrippingLevel.Medium);
                PlayerSettings.SetIl2CppCompilerConfiguration(
                    namedTarget,
                    definition.DevelopmentBuild
                        ? Il2CppCompilerConfiguration.Debug
                        : Il2CppCompilerConfiguration.Release);
                EditorUserBuildSettings.buildAppBundle = definition.AndroidAppBundle;
                if (definition.ProfileId == DevelopmentHostProfile.Id)
                {
                    PlayerSettings.insecureHttpOption = InsecureHttpOption.DevelopmentOnly;
                }
            }

            public bool UnitySigningConfigured { get; private set; }

            public void ApplySigningFromEnvironment()
            {
                switch (definition.SigningMode)
                {
                    case FrameworkSigningMode.None:
                    case FrameworkSigningMode.ExternalArtifact:
                        UnitySigningConfigured = false;
                        return;
                    case FrameworkSigningMode.AndroidEnvironment:
                        ApplyAndroidSigning();
                        return;
                    case FrameworkSigningMode.IosEnvironment:
                        ApplyIosSigning();
                        return;
                    default:
                        throw new ArgumentOutOfRangeException();
                }
            }

            public void Dispose()
            {
                PlayerSettings.SetScriptingBackend(namedTarget, previousBackend);
                PlayerSettings.SetManagedStrippingLevel(namedTarget, previousStripping);
                PlayerSettings.SetIl2CppCompilerConfiguration(namedTarget, previousCompilerConfiguration);
                if (definition.ProfileId == DevelopmentHostProfile.Id)
                {
                    PlayerSettings.insecureHttpOption = previousHttpOption;
                }
                EditorUserBuildSettings.buildAppBundle = previousBuildAppBundle;
                PlayerSettings.Android.useCustomKeystore = previousUseCustomKeystore;
                PlayerSettings.Android.keystoreName = previousKeystoreName;
                PlayerSettings.Android.keystorePass = previousKeystorePass;
                PlayerSettings.Android.keyaliasName = previousKeyaliasName;
                PlayerSettings.Android.keyaliasPass = previousKeyaliasPass;
                PlayerSettings.iOS.appleDeveloperTeamID = previousIosTeamId;
                PlayerSettings.iOS.appleEnableAutomaticSigning = previousIosAutomaticSigning;
            }

            private void ApplyAndroidSigning()
            {
                var keystorePath = Environment.GetEnvironmentVariable("TGF_ANDROID_KEYSTORE_PATH");
                var keystorePass = Environment.GetEnvironmentVariable("TGF_ANDROID_KEYSTORE_PASS");
                var keyaliasName = Environment.GetEnvironmentVariable("TGF_ANDROID_KEYALIAS_NAME");
                var keyaliasPass = Environment.GetEnvironmentVariable("TGF_ANDROID_KEYALIAS_PASS");
                if (string.IsNullOrWhiteSpace(keystorePath)
                    || string.IsNullOrEmpty(keystorePass)
                    || string.IsNullOrWhiteSpace(keyaliasName)
                    || string.IsNullOrEmpty(keyaliasPass))
                {
                    RequireSigningOrWarn("Android 发布签名环境变量不完整，将生成未正式签名的本地产物。");
                    PlayerSettings.Android.useCustomKeystore = false;
                    UnitySigningConfigured = false;
                    return;
                }

                var fullPath = Path.GetFullPath(keystorePath);
                if (!File.Exists(fullPath))
                {
                    throw new FileNotFoundException("Android keystore 文件不存在。", fullPath);
                }

                PlayerSettings.Android.useCustomKeystore = true;
                PlayerSettings.Android.keystoreName = fullPath;
                PlayerSettings.Android.keystorePass = keystorePass;
                PlayerSettings.Android.keyaliasName = keyaliasName;
                PlayerSettings.Android.keyaliasPass = keyaliasPass;
                UnitySigningConfigured = true;
            }

            private void ApplyIosSigning()
            {
                var teamId = Environment.GetEnvironmentVariable("TGF_IOS_TEAM_ID");
                if (string.IsNullOrWhiteSpace(teamId))
                {
                    RequireSigningOrWarn("未提供 TGF_IOS_TEAM_ID，将只生成待 macOS/Xcode 签名的工程。");
                    UnitySigningConfigured = false;
                    return;
                }

                PlayerSettings.iOS.appleDeveloperTeamID = teamId.Trim();
                PlayerSettings.iOS.appleEnableAutomaticSigning = true;
                UnitySigningConfigured = true;
            }

            private static void RequireSigningOrWarn(string warning)
            {
                if (string.Equals(
                        Environment.GetEnvironmentVariable("TGF_REQUIRE_RELEASE_SIGNING"),
                        "1",
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(warning);
                }

                Debug.LogWarning($"[FRAMEWORK_RELEASE_SIGNING_SKIPPED] {warning}");
            }
        }
    }

    [Serializable]
    internal sealed class FrameworkBuildReportDocument
    {
        public int schemaVersion;
        public string profileId = string.Empty;
        public string displayName = string.Empty;
        public string target = string.Empty;
        public string expectedPlatform = string.Empty;
        public string actualPlatform = string.Empty;
        public string actualPlatformGroup = string.Empty;
        public bool platformMatches;
        public string unityVersion = string.Empty;
        public string sourceRevision = string.Empty;
        public string buildNumber = string.Empty;
        public string manifestSha256 = string.Empty;
        public string sdkSelectionId = string.Empty;
        public string sdkGraphSha256 = string.Empty;
        public string sdkLockSha256 = string.Empty;
        public string sdkCatalogSha256 = string.Empty;
        public string packagesManifestSha256 = string.Empty;
        public string packagesLockSha256 = string.Empty;
        public string sdkAuditPath = string.Empty;
        public string sdkAuditSha256 = string.Empty;
        public string result = string.Empty;
        public string outputPath = string.Empty;
        public string requestedOutputPath = string.Empty;
        public string actualOutputPath = string.Empty;
        public bool outputPathMatches;
        public bool connectWithProfiler;
        public bool connectWithProfilerRequested;
        public string buildOptions = string.Empty;
        public string totalBytes = string.Empty;
        public double totalSeconds;
        public int totalErrors;
        public int totalWarnings;
        public bool unitySigningConfigured;
        public bool externalSigningRequired;
    }
}
