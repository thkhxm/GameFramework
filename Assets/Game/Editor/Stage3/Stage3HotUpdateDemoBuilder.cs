using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Editor.Build;
using TGF.Game.Foundation;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Presentation.UI;
using TGF.Game.Resource;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace TGF.Game.Editor.Stage3
{
    /// <summary>
    /// 同一 Player 热更新演示的固定身份。该对象避免测试或脚本把演示退化为 OfflinePlayer。
    /// </summary>
    public sealed class Stage3HotUpdateDemoRequirements
    {
        public Stage3HotUpdateDemoRequirements(
            string profileId,
            string profileAssetName,
            BuildTarget target,
            string resourceMode,
            string serverEnvironment,
            string logLevel,
            string resourceVersionV1,
            string codeVersionV2,
            IEnumerable<string> scriptingDefines)
        {
            ProfileId = profileId ?? throw new ArgumentNullException(nameof(profileId));
            ProfileAssetName = profileAssetName ?? throw new ArgumentNullException(nameof(profileAssetName));
            Target = target;
            ResourceMode = resourceMode ?? throw new ArgumentNullException(nameof(resourceMode));
            ServerEnvironment = serverEnvironment ?? throw new ArgumentNullException(nameof(serverEnvironment));
            LogLevel = logLevel ?? throw new ArgumentNullException(nameof(logLevel));
            ResourceVersionV1 = resourceVersionV1 ?? throw new ArgumentNullException(nameof(resourceVersionV1));
            CodeVersionV2 = codeVersionV2 ?? throw new ArgumentNullException(nameof(codeVersionV2));
            ScriptingDefines = (scriptingDefines ?? throw new ArgumentNullException(nameof(scriptingDefines)))
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
        }

        public string ProfileId { get; }

        public string ProfileAssetName { get; }

        public BuildTarget Target { get; }

        public string ResourceMode { get; }

        public string ServerEnvironment { get; }

        public string LogLevel { get; }

        public string ResourceVersionV1 { get; }

        public string CodeVersionV2 { get; }

        public IReadOnlyList<string> ScriptingDefines { get; }
    }

    /// <summary>
    /// 构建一次 HostPlayMode Windows IL2CPP Player，并生成独立的换码与配置加普通资源远端变体。
    /// </summary>
    public static class Stage3HotUpdateDemoBuilder
    {
        public const string DemoRoot = "Builds/Stage3HotUpdateDemo";
        public const string PlayerRelativePath = DemoRoot + "/Player/Framework.exe";
        public const string RemoteV1RelativePath = DemoRoot + "/Remote/v1";
        public const string RemoteV2RelativePath = DemoRoot + "/Remote/v2";
        public const string RemoteDataV2RelativePath = DemoRoot + "/Remote/data-v2";
        public const string DemoProfileId = "stage3-hotupdate-demo";
        public const string DemoVersionV1 = "stage3-demo-v1";
        public const string DemoVersionV2 = "stage3-demo-v2";
        public const string DemoDataPackageVersionV2 = "stage3-demo-data-v2";
        public const string DemoConfigDataVersionV2 = "1.0.1";
        public const string DemoConfigMinimumClientVersionV2 = "1.0.0";
        public const int DemoStarterItemCountV2 = 20;
        public const string DemoContentMarkerV2 = "阶段三 ContentPackage 远端更新标记 v2。";
        public const string ReadyMarker = "[STAGE3_DEMO_BUILD_READY]";
        public const string PlayerBuildMarker = "[STAGE3_DEMO_PLAYER_BUILD_SUCCEEDED]";
        public const string ResumeReadyMarker = "[STAGE3_DEMO_DATA_V2_RESUME_READY]";

        private const string BaselineProfileId = "development-windows";
        private const string BuildManifestAssetAddress =
            "Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json";
        private const string DemoPanelSourcePath =
            "Tools/HybridCLR/Demo/Assets/Stage4DemoPanel.prefab";
        private const string DemoPanelAssetPath =
            "Assets/Game/Content/UI/Presentation/Stage4DemoPanel.prefab";
        private const string PresentationSettingsAssetPath =
            "Assets/Game/Settings/Presentation/PresentationSettings.asset";
        private const string DemoPanelId = "ui.stage4.demo";
        private const string DemoPanelContentAddress =
            "content:UI/Presentation/Stage4DemoPanel";

        public static void BuildDemo()
        {
            using (new DemoManifestScope())
            {
            var requirements = CreateRequirements();
            var projectRoot = GetProjectRoot();
            var sourceRevision = ResolveGitHead(projectRoot);
            ValidateDemoEnvironment(requirements, sourceRevision);
            EnsureSupportedBuildTarget(requirements.Target);

            Stage3HybridClrGate.GenerateAll(requirements.Target);
            EnsureActiveBuildTarget(requirements.Target);
            Stage3YooAssetProjectGenerator.Generate();
            FrameworkBuildProfileGenerator.GenerateAll();
            FrameworkBuildStaticValidator.Validate();

            var demoRoot = ToAbsolute(DemoRoot);
            var buildsRoot = ToAbsolute("Builds");
            ResetDirectory(demoRoot, buildsRoot);
            var variantV1 = CompileVariant("v1");
            var variantV2 = CompileVariant("v2");
            var demoDefinition = CreateDemoBuildDefinition(requirements);
            var manifest = FrameworkBuildManifestGenerator.Generate(demoDefinition);
            ValidateDemoManifest(requirements, manifest, sourceRevision);
            ValidateManifestCopies(requirements, sourceRevision);

            var remoteV1 = ToAbsolute(RemoteV1RelativePath);
            var remoteV2 = ToAbsolute(RemoteV2RelativePath);
            Directory.CreateDirectory(remoteV1);
            Directory.CreateDirectory(remoteV2);

            var v1Overrides = CreateEntryOverride(variantV1);
            var v1Symbols = CreateEntrySymbolOverride(variantV1);
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                if (id == ResourcePackageId.Code)
                {
                    Stage3CodePackageBuilder.Prepare(
                        requirements.Target,
                        requirements.ResourceVersionV1,
                        true,
                        true,
                        v1Overrides,
                        v1Symbols);
                }

                var packageRoot = Stage3YooAssetBuildGate.BuildSbpPackage(
                    id,
                    requirements.ResourceVersionV1);
                if (id == ResourcePackageId.Bootstrap)
                {
                    ValidateBootstrapPackageManifestReference(packageRoot);
                }

                CopyPackageToRemote(id, packageRoot, remoteV1);
            }

            var compatibility = FrameworkReleaseCompatibilityValidator.ValidatePreparedContent(
                demoDefinition,
                requirements.ResourceVersionV1);
            if (compatibility.packageCount != ResourcePackageCatalog.OrderedIds.Count)
            {
                throw new BuildFailedException(
                    $"阶段三演示 v1 相容报告包数不正确：{compatibility.packageCount}。" );
            }

            ValidateRemoteLayout(remoteV1, false, requirements);
            var playerPath = ToAbsolute(PlayerRelativePath);
            BuildPlayerOnce(playerPath, requirements, demoDefinition);
            ValidateEmbeddedManifest(playerPath, requirements, sourceRevision);
            var playerHashBeforeCodeV2 = Sha256Utility.ComputeFile(playerPath);

            CopyDirectory(remoteV1, remoteV2);
            var v2Descriptor = Stage3CodePackageBuilder.Prepare(
                requirements.Target,
                requirements.CodeVersionV2,
                true,
                true,
                CreateEntryOverride(variantV2),
                CreateEntrySymbolOverride(variantV2));
            if (!string.Equals(
                    v2Descriptor.codeVersion,
                    requirements.CodeVersionV2,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException("CodePackage v2 描述版本与演示要求不一致。" );
            }

            var v2CodePackage = Stage3YooAssetBuildGate.BuildSbpPackage(
                ResourcePackageId.Code,
                requirements.CodeVersionV2);
            CopyPackageToRemote(
                ResourcePackageId.Code,
                v2CodePackage,
                remoteV2,
                true);
            ValidateRemoteLayout(remoteV2, true, requirements);
            ValidateOnlyCodePackageChanged(remoteV1, remoteV2);

            var playerHashAfterCodeV2 = Sha256Utility.ComputeFile(playerPath);
            if (!string.Equals(
                    playerHashBeforeCodeV2,
                    playerHashAfterCodeV2,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException("生成 CodePackage v2 时 Player 二进制发生变化。" );
            }

            var remoteDataV2 = ToAbsolute(RemoteDataV2RelativePath);
            var dataVariant = BuildRemoteDataVariant(
                projectRoot,
                demoRoot,
                remoteV1,
                remoteDataV2,
                true);
            var output = WriteDemoBuildEvidence(
                projectRoot,
                demoRoot,
                playerPath,
                playerHashBeforeCodeV2,
                requirements,
                manifest,
                sourceRevision,
                compatibility.packageCount,
                remoteV1,
                remoteV2,
                remoteDataV2,
                dataVariant,
                string.Empty,
                string.Empty);
            Debug.Log(output);
            }
        }

        /// <summary>
        /// 只续建交接现场缺失的 data-v2，不重新生成代码包或构建 Player。
        /// </summary>
        public static void ResumeDataV2Build()
        {
            var requirements = CreateRequirements();
            var projectRoot = GetProjectRoot();
            var demoRoot = ToAbsolute(DemoRoot);
            var playerPath = ToAbsolute(PlayerRelativePath);
            var remoteV1 = ToAbsolute(RemoteV1RelativePath);
            var remoteV2 = ToAbsolute(RemoteV2RelativePath);
            var remoteDataV2 = ToAbsolute(RemoteDataV2RelativePath);
            var sourceRevision = RequireEnvironment("TGF_STAGE3_RESUME_SOURCE_REVISION");
            var resumeRevision = ResolveGitHead(projectRoot);
            RequireExactEnvironment("TGF_STAGE3_RESUME_HEAD", resumeRevision);
            ValidateDemoEnvironment(requirements, sourceRevision);
            EnsureSupportedBuildTarget(requirements.Target);
            EnsureActiveBuildTarget(requirements.Target);

            var manifest = ValidateResumePrerequisites(
                requirements,
                sourceRevision,
                playerPath,
                remoteV1,
                remoteV2,
                remoteDataV2,
                demoRoot);
            var playerHash = Sha256Utility.ComputeFile(playerPath);
            var dataVariant = BuildRemoteDataVariant(
                projectRoot,
                demoRoot,
                remoteV1,
                remoteDataV2,
                false);
            if (!string.Equals(
                    playerHash,
                    Sha256Utility.ComputeFile(playerPath),
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    "data-v2 续建期间 Player SHA-256 发生变化。" );
            }

            var output = WriteDemoBuildEvidence(
                projectRoot,
                demoRoot,
                playerPath,
                playerHash,
                requirements,
                manifest,
                sourceRevision,
                ResourcePackageCatalog.OrderedIds.Count,
                remoteV1,
                remoteV2,
                remoteDataV2,
                dataVariant,
                resumeRevision,
                RequireEnvironment("TGF_STAGE3_RESUME_TOOLING_SHA256"));
            Debug.Log(output + ResumeReadyMarker);
        }

        /// <summary>
        /// 提供纯逻辑测试使用的固定演示语义，避免演示配置重新退化为 OfflinePlayMode。
        /// </summary>
        public static Stage3HotUpdateDemoRequirements CreateRequirements()
        {
            return new Stage3HotUpdateDemoRequirements(
                DemoProfileId,
                "Development-Windows",
                BuildTarget.StandaloneWindows64,
                "HostPlayMode",
                "Development",
                "Trace",
                DemoVersionV1,
                DemoVersionV2,
                new[]
                {
                    "TGF_BUILD_DEVELOPMENT",
                    "TGF_LOG_TRACE",
                    "TGF_RESOURCE_HOST",
                    "TGF_SERVER_DEVELOPMENT",
                });
        }

        /// <summary>
        /// 返回远端目录中指定包应使用的版本；v2 只允许替换 CodePackage。
        /// </summary>
        public static string GetExpectedRemotePackageVersion(
            ResourcePackageId packageId,
            bool codePackageV2)
        {
            return codePackageV2 && packageId == ResourcePackageId.Code
                ? DemoVersionV2
                : DemoVersionV1;
        }

        private static FrameworkBuildDefinition CreateDemoBuildDefinition(
            Stage3HotUpdateDemoRequirements requirements)
        {
            return new FrameworkBuildDefinition(
                requirements.ProfileId,
                "Stage3-HotUpdate-Demo",
                "Stage3 HotUpdate Demo",
                FrameworkBuildTarget.Windows64,
                FrameworkResourceMode.HostPlayMode,
                FrameworkServerEnvironment.Development,
                FrameworkBuildLogLevel.Trace,
                FrameworkSigningMode.None,
                PlayerRelativePath,
                "windows-il2cpp",
                true,
                false,
                true,
                "sdk-none",
                requirements.ScriptingDefines.ToArray());
        }

        private static VariantOutput CompileVariant(string variant)
        {
            var projectRoot = GetProjectRoot();
            var source = Path.Combine(
                projectRoot,
                "Tools",
                "HybridCLR",
                "Demo",
                variant,
                "FrameworkHotUpdateEntry.cs");
            if (!File.Exists(source))
            {
                throw new FileNotFoundException("热更新演示源码不存在。", source);
            }

            var outputDirectory = Path.Combine(
                ToAbsolute(DemoRoot),
                "Variants",
                variant);
            Directory.CreateDirectory(outputDirectory);
            var dll = Path.Combine(outputDirectory, HotUpdateEntryDescriptor.AssemblyName + ".dll");
            var pdb = Path.Combine(outputDirectory, HotUpdateEntryDescriptor.AssemblyName + ".pdb");
            var rsp = Path.Combine(outputDirectory, "compile.rsp");

            var entryAssembly = CompilationPipeline
                .GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .Single(assembly => string.Equals(
                    assembly.name,
                    HotUpdateEntryDescriptor.AssemblyName,
                    StringComparison.Ordinal));
            var references = entryAssembly.compiledAssemblyReferences
                .Concat(entryAssembly.assemblyReferences.Select(reference => reference.outputPath))
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var response = new List<string>
            {
                "/noconfig",
                "/nostdlib+",
                "/target:library",
                "/optimize+",
                "/deterministic+",
                "/debug:portable",
                "/langversion:latest",
                $"/pathmap:{Quote(projectRoot)}=/project",
                $"/out:{Quote(dll)}",
                $"/pdb:{Quote(pdb)}",
            };
            response.AddRange(references.Select(path => $"/reference:{Quote(path)}"));
            var commonSourceRoot = Path.Combine(
                projectRoot,
                "Tools",
                "HybridCLR",
                "Demo",
                "Common");
            string[] sources = Directory.GetFiles(
                    commonSourceRoot,
                    "*.cs",
                    SearchOption.TopDirectoryOnly)
                .Append(source)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            response.AddRange(sources.Select(Quote));
            File.WriteAllLines(rsp, response, new UTF8Encoding(false));

            var unityContents = EditorApplication.applicationContentsPath;
            var dotnet = Path.Combine(unityContents, "DotNetSdk", "dotnet.exe");
            var csc = Path.Combine(
                unityContents,
                "DotNetSdk",
                "sdk",
                "8.0.318",
                "Roslyn",
                "bincore",
                "csc.dll");
            if (!File.Exists(dotnet) || !File.Exists(csc))
            {
                throw new BuildFailedException(
                    $"Unity 内置确定性 C# 编译器不存在：{dotnet}；{csc}。" );
            }

            var startInfo = new ProcessStartInfo
            {
                FileName = dotnet,
                Arguments = $"exec {Quote(csc)} @{Quote(rsp)}",
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new BuildFailedException("无法启动 Unity 内置 C# 编译器。" );
                }

                var standardOutput = process.StandardOutput.ReadToEnd();
                var errorOutput = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || !File.Exists(dll))
                {
                    throw new BuildFailedException(
                        $"热更新演示 {variant} 编译失败。{Environment.NewLine}{standardOutput}{Environment.NewLine}{errorOutput}" );
                }
            }

            return new VariantOutput(dll, File.Exists(pdb) ? pdb : string.Empty);
        }

        private static void BuildPlayerOnce(
            string playerPath,
            Stage3HotUpdateDemoRequirements requirements,
            FrameworkBuildDefinition demoDefinition)
        {
            var baselineDefinition = FrameworkBuildProfileCatalog.GetRequired(BaselineProfileId);
            var profile = FrameworkBuildProfileGenerator.FindProfile(baselineDefinition)
                ?? throw new BuildFailedException(
                    $"缺少阶段三演示所需 BuildProfile：{baselineDefinition.AssetName}。" );
            var playerDirectory = Path.GetDirectoryName(playerPath);
            if (string.IsNullOrWhiteSpace(playerDirectory))
            {
                throw new BuildFailedException("阶段三演示 Player 输出路径缺少父目录。" );
            }

            ResetDirectory(playerDirectory, ToAbsolute(DemoRoot));
            using (new DemoBuildProfileScope(
                       profile,
                       baselineDefinition,
                       demoDefinition,
                       requirements))
            {
                var options = BuildOptions.DetailedBuildReport
                    | BuildOptions.Development
                    | BuildOptions.AllowDebugging;
                if (string.Equals(
                        Environment.GetEnvironmentVariable("TGF_CONNECT_PROFILER"),
                        "1",
                        StringComparison.Ordinal))
                {
                    options |= BuildOptions.ConnectWithProfiler;
                }

                var report = BuildPipeline.BuildPlayer(new BuildPlayerWithProfileOptions
                {
                    buildProfile = profile,
                    locationPathName = playerPath,
                    options = options,
                });
                if (report.summary.result != BuildResult.Succeeded
                    || report.summary.totalErrors > 0
                    || !File.Exists(playerPath))
                {
                    throw new BuildFailedException(
                        $"阶段三 HostPlayMode IL2CPP 演示 Player 构建失败：{report.summary.result}，错误 {report.summary.totalErrors}。" );
                }

                Debug.Log(
                    $"{PlayerBuildMarker} profile={requirements.ProfileId} output={playerPath} size={report.summary.totalSize}。" );
            }

            FrameworkBuildStaticValidator.Validate();
        }

        private static void ValidateDemoEnvironment(
            Stage3HotUpdateDemoRequirements requirements,
            string sourceRevision)
        {
            var primaryResourceUrl = RequireEnvironment("TGF_RESOURCE_PRIMARY_URL");
            if (!Uri.TryCreate(primaryResourceUrl, UriKind.Absolute, out var resourceUri)
                || !string.Equals(resourceUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || !IsLoopbackHost(resourceUri.Host)
                || !string.IsNullOrEmpty(resourceUri.UserInfo)
                || !string.IsNullOrEmpty(resourceUri.Query)
                || !string.IsNullOrEmpty(resourceUri.Fragment))
            {
                throw new BuildFailedException(
                    "阶段三同一 Player 演示必须把 TGF_RESOURCE_PRIMARY_URL 设为无用户信息、查询或片段的本地 http 地址。" );
            }

            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TGF_RESOURCE_FALLBACK_URL")))
            {
                throw new BuildFailedException(
                    "阶段三同一 Player 演示不允许设置 TGF_RESOURCE_FALLBACK_URL，以免 v1/v2 取到非本轮远端内容。" );
            }

            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TGF_SERVER_ENDPOINT")))
            {
                throw new BuildFailedException(
                    "阶段三同一 Player 演示不得连接 TGF_SERVER_ENDPOINT；该演示只验收资源与代码热更新。" );
            }

            RequireExactEnvironment(
                "TGF_RESOURCE_VERSION",
                requirements.ResourceVersionV1);
            RequireExactEnvironment(
                "TGF_CODE_VERSION",
                requirements.ResourceVersionV1);
            RequireExactEnvironment("TGF_SOURCE_REVISION", sourceRevision);
            RequireSafeEnvironment("TGF_BUILD_NUMBER");
        }

        private static void ValidateManifestCopies(
            Stage3HotUpdateDemoRequirements requirements,
            string sourceRevision)
        {
            var manifest = FrameworkBuildManifestGenerator.ReadAndValidate();
            ValidateDemoManifest(requirements, manifest, sourceRevision);
            var bootstrapBytes = File.ReadAllBytes(
                ToAbsolute(FrameworkBuildManifestGenerator.ManifestAssetPath));
            var streamingBytes = File.ReadAllBytes(
                ToAbsolute(FrameworkBuildManifestGenerator.StreamingManifestAssetPath));
            if (!bootstrapBytes.SequenceEqual(streamingBytes))
            {
                throw new BuildFailedException(
                    "阶段三演示 BootstrapPackage 与 StreamingAssets 的 BuildManifest 字节不一致。" );
            }
        }

        private static void ValidateDemoManifest(
            Stage3HotUpdateDemoRequirements requirements,
            BuildManifestDocument manifest,
            string sourceRevision)
        {
            if (manifest == null)
            {
                throw new BuildFailedException("阶段三演示 BuildManifest 未生成。" );
            }

            RuntimeBuildManifestLoader.ValidateManifest(manifest);
            var mismatches = new List<string>();
            AddMismatch(mismatches, "profileId", requirements.ProfileId, manifest.profileId);
            AddMismatch(mismatches, "target", "Windows64", manifest.target);
            AddMismatch(mismatches, "resourceMode", requirements.ResourceMode, manifest.resourceMode);
            AddMismatch(
                mismatches,
                "serverEnvironment",
                requirements.ServerEnvironment,
                manifest.serverEnvironment);
            AddMismatch(mismatches, "logLevel", requirements.LogLevel, manifest.logLevel);
            AddMismatch(
                mismatches,
                "resourceVersion",
                requirements.ResourceVersionV1,
                manifest.resourceVersion);
            AddMismatch(
                mismatches,
                "codeVersion",
                requirements.ResourceVersionV1,
                manifest.codeVersion);
            AddMismatch(mismatches, "sourceRevision", sourceRevision, manifest.sourceRevision);
            if (!Uri.TryCreate(manifest.primaryResourceUrl, UriKind.Absolute, out var uri)
                || !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || !IsLoopbackHost(uri.Host))
            {
                mismatches.Add("primaryResourceUrl 不是本地 http HostPlayMode 地址");
            }

            if (!string.IsNullOrWhiteSpace(manifest.fallbackResourceUrl)
                || !string.IsNullOrWhiteSpace(manifest.serverEndpoint))
            {
                mismatches.Add("演示 BuildManifest 不应包含备用资源地址或 TGF 端点");
            }

            if (mismatches.Count > 0)
            {
                throw new BuildFailedException(
                    "阶段三演示 BuildManifest 与固定 HostPlayMode 身份不一致："
                    + string.Join("；", mismatches) + "。" );
            }
        }

        private static void ValidateBootstrapPackageManifestReference(string packageRoot)
        {
            var reports = Directory.GetFiles(
                packageRoot,
                ResourcePackageCatalog.BootstrapPackageName + "_*.report",
                SearchOption.TopDirectoryOnly);
            if (reports.Length != 1)
            {
                throw new BuildFailedException(
                    $"BootstrapPackage 必须且只能包含一份 YooAsset 构建报告：{packageRoot}。" );
            }

            var probe = JsonUtility.FromJson<YooAssetBuildReportProbe>(
                File.ReadAllText(reports[0], Encoding.UTF8));
            if (probe?.AssetInfos == null
                || !probe.AssetInfos.Any(item => item != null
                    && string.Equals(
                        item.AssetPath,
                        BuildManifestAssetAddress,
                        StringComparison.Ordinal)))
            {
                throw new BuildFailedException(
                    "BootstrapPackage 构建索引未包含本轮 BuildManifest，禁止构建 Player。" );
            }
        }

        private static BuildManifestDocument ValidateEmbeddedManifest(
            string playerPath,
            Stage3HotUpdateDemoRequirements requirements,
            string sourceRevision,
            bool requireCurrentStreamingCopy = true)
        {
            var embeddedPath = GetEmbeddedManifestPath(playerPath);
            if (!File.Exists(embeddedPath))
            {
                throw new BuildFailedException(
                    $"阶段三演示 Player 未嵌入 StreamingAssets BuildManifest：{embeddedPath}。" );
            }

            var embeddedBytes = File.ReadAllBytes(embeddedPath);
            if (requireCurrentStreamingCopy)
            {
                var sourcePath = ToAbsolute(
                    FrameworkBuildManifestGenerator.StreamingManifestAssetPath);
                var sourceBytes = File.ReadAllBytes(sourcePath);
                if (!embeddedBytes.SequenceEqual(sourceBytes))
                {
                    throw new BuildFailedException(
                        "阶段三演示 Player 内嵌 BuildManifest 与 Player 构建前 StreamingAssets 副本不一致。" );
                }
            }

            var embedded = JsonUtility.FromJson<BuildManifestDocument>(
                Encoding.UTF8.GetString(embeddedBytes));
            ValidateDemoManifest(requirements, embedded, sourceRevision);
            return embedded;
        }

        private static BuildManifestDocument ValidateResumePrerequisites(
            Stage3HotUpdateDemoRequirements requirements,
            string sourceRevision,
            string playerPath,
            string remoteV1,
            string remoteV2,
            string remoteDataV2,
            string demoRoot)
        {
            var finalEvidencePath = Path.Combine(demoRoot, "demo-build.txt");
            RequireExactEnvironment(
                "TGF_STAGE3_RESUME_DEMO_BUILD_SHA256",
                Sha256Utility.ComputeFile(finalEvidencePath));

            var playerHash = Sha256Utility.ComputeFile(playerPath);
            RequireExactEnvironment("TGF_STAGE3_RESUME_PLAYER_SHA256", playerHash);
            var embeddedPath = GetEmbeddedManifestPath(playerPath);
            RequireExactEnvironment(
                "TGF_STAGE3_RESUME_MANIFEST_FILE_SHA256",
                Sha256Utility.ComputeFile(embeddedPath));
            var embedded = ValidateEmbeddedManifest(
                playerPath,
                requirements,
                sourceRevision,
                false);
            RequireExactEnvironment(
                "TGF_STAGE3_RESUME_MANIFEST_SHA256",
                embedded.manifestSha256);

            ValidateRemoteLayout(remoteV1, false, requirements);
            ValidateRemoteLayout(remoteV2, true, requirements);
            ValidateOnlyCodePackageChanged(remoteV1, remoteV2);
            ValidateRemoteLayout(remoteDataV2, false, requirements, true);
            foreach (var id in ResourcePackageCatalog.OrderedIds)
            {
                var packageName = ResourcePackageCatalog.GetPackageName(id);
                var baseline = ComputeDirectoryFingerprint(Path.Combine(remoteV1, packageName));
                var pending = ComputeDirectoryFingerprint(Path.Combine(remoteDataV2, packageName));
                var equals = string.Equals(baseline, pending, StringComparison.Ordinal);
                var mustDiffer = id == ResourcePackageId.Config
                                 || id == ResourcePackageId.Content;
                if ((mustDiffer && equals) || (!mustDiffer && !equals))
                {
                    throw new BuildFailedException(
                        $"已迁移的失败 data-v2 包指纹关系不正确：{packageName}。" );
                }
            }

            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            return embedded;
        }

        private static string GetEmbeddedManifestPath(string playerPath)
        {
            var playerDirectory = Path.GetDirectoryName(playerPath);
            var playerName = Path.GetFileNameWithoutExtension(playerPath);
            if (string.IsNullOrWhiteSpace(playerDirectory)
                || string.IsNullOrWhiteSpace(playerName))
            {
                throw new BuildFailedException("阶段三演示 Player 路径不完整。" );
            }

            return Path.Combine(
                playerDirectory,
                playerName + "_Data",
                "StreamingAssets",
                "tgf",
                "BuildManifest.json");
        }

        private static void ValidateRemoteLayout(
            string remoteRoot,
            bool codePackageV2,
            Stage3HotUpdateDemoRequirements requirements,
            bool dataPackagesV2 = false)
        {
            if (codePackageV2 && dataPackagesV2)
            {
                throw new BuildFailedException(
                    "远端布局不能同时声明 CodePackage v2 与数据包 v2。" );
            }

            if (!Directory.Exists(remoteRoot))
            {
                throw new DirectoryNotFoundException($"热更新演示远端目录不存在：{remoteRoot}。" );
            }

            var expectedPackages = new HashSet<string>(
                ResourcePackageCatalog.OrderedIds.Select(ResourcePackageCatalog.GetPackageName),
                StringComparer.Ordinal);
            var actualPackages = new HashSet<string>(
                Directory.GetDirectories(remoteRoot, "*", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileName),
                StringComparer.Ordinal);
            if (!actualPackages.SetEquals(expectedPackages)
                || Directory.GetFiles(remoteRoot, "*", SearchOption.TopDirectoryOnly).Length != 0)
            {
                throw new BuildFailedException(
                    $"热更新演示远端目录必须且只能包含六个包：{remoteRoot}。" );
            }

            foreach (var id in ResourcePackageCatalog.OrderedIds)
            {
                var packageName = ResourcePackageCatalog.GetPackageName(id);
                var versionPath = Path.Combine(remoteRoot, packageName, packageName + ".version");
                if (!File.Exists(versionPath))
                {
                    throw new FileNotFoundException("热更新演示远端包缺少版本文件。", versionPath);
                }

                var expectedVersion = dataPackagesV2
                                      && (id == ResourcePackageId.Config
                                          || id == ResourcePackageId.Content)
                    ? DemoDataPackageVersionV2
                    : GetExpectedRemotePackageVersion(id, codePackageV2);
                var actualVersion = File.ReadAllText(versionPath, Encoding.UTF8).Trim();
                if (!string.Equals(expectedVersion, actualVersion, StringComparison.Ordinal))
                {
                    throw new BuildFailedException(
                        $"热更新演示远端包 {packageName} 版本不正确：期望 {expectedVersion}，实际 {actualVersion}。" );
                }
            }

            if (!string.Equals(
                    requirements.ResourceVersionV1,
                    DemoVersionV1,
                    StringComparison.Ordinal)
                || !string.Equals(
                    requirements.CodeVersionV2,
                    DemoVersionV2,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException("阶段三演示固定版本常量被意外改写。" );
            }
        }

        private static void ValidateOnlyCodePackageChanged(string remoteV1, string remoteV2)
        {
            foreach (var id in ResourcePackageCatalog.OrderedIds)
            {
                var packageName = ResourcePackageCatalog.GetPackageName(id);
                var v1Fingerprint = ComputeDirectoryFingerprint(Path.Combine(remoteV1, packageName));
                var v2Fingerprint = ComputeDirectoryFingerprint(Path.Combine(remoteV2, packageName));
                var equals = string.Equals(v1Fingerprint, v2Fingerprint, StringComparison.Ordinal);
                if (id == ResourcePackageId.Code && equals)
                {
                    throw new BuildFailedException("CodePackage v2 与 v1 完全相同，未形成可验证的代码替换。" );
                }

                if (id != ResourcePackageId.Code && !equals)
                {
                    throw new BuildFailedException(
                        $"v1 到 v2 的远端演示不允许修改 {packageName}。" );
                }
            }
        }

        private static RemoteDataVariantEvidence BuildRemoteDataVariant(
            string projectRoot,
            string demoRoot,
            string remoteV1,
            string remoteDataV2,
            bool initializeFromV1)
        {
            if (initializeFromV1)
            {
                CopyDirectory(remoteV1, remoteDataV2);
            }

            RemoteDataVariantEvidence dataVariant;
            using (var scope = new RemoteDataVariantAssetScope(projectRoot, demoRoot))
            {
                scope.Apply();
                dataVariant = ReadRemoteDataVariantEvidence();

                var configPackage = Stage3YooAssetBuildGate.BuildSbpPackage(
                    ResourcePackageId.Config,
                    DemoDataPackageVersionV2);
                CopyPackageToRemote(
                    ResourcePackageId.Config,
                    configPackage,
                    remoteDataV2,
                    true);

                var contentPackage = Stage3YooAssetBuildGate.BuildSbpPackage(
                    ResourcePackageId.Content,
                    DemoDataPackageVersionV2);
                CopyPackageToRemote(
                    ResourcePackageId.Content,
                    contentPackage,
                    remoteDataV2,
                    true);

                ValidateRemoteDataVariant(remoteV1, remoteDataV2, dataVariant);
            }

            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            return dataVariant;
        }

        private static string WriteDemoBuildEvidence(
            string projectRoot,
            string demoRoot,
            string playerPath,
            string playerHash,
            Stage3HotUpdateDemoRequirements requirements,
            BuildManifestDocument manifest,
            string sourceRevision,
            int compatibilityPackageCount,
            string remoteV1,
            string remoteV2,
            string remoteDataV2,
            RemoteDataVariantEvidence dataVariant,
            string resumeRevision,
            string resumeToolingSha256)
        {
            var embeddedManifestPath = GetEmbeddedManifestPath(playerPath);
            var output =
                $"{ReadyMarker}{Environment.NewLine}"+
                $"player={playerPath}{Environment.NewLine}"+
                $"playerSha256={playerHash}{Environment.NewLine}"+
                $"playerBuildCount=1{Environment.NewLine}"+
                $"profile={requirements.ProfileId}{Environment.NewLine}"+
                $"resourceMode={requirements.ResourceMode}{Environment.NewLine}"+
                $"serverEnvironment={requirements.ServerEnvironment}{Environment.NewLine}"+
                $"resourceVersionV1={requirements.ResourceVersionV1}{Environment.NewLine}"+
                $"codeVersionV1={requirements.ResourceVersionV1}{Environment.NewLine}"+
                $"codeVersionV2={requirements.CodeVersionV2}{Environment.NewLine}"+
                $"dataPackageVersionV2={DemoDataPackageVersionV2}{Environment.NewLine}"+
                $"dataConfigVersionV2={dataVariant.ConfigDataVersion}{Environment.NewLine}"+
                $"dataConfigContentSha256V2={dataVariant.ConfigContentSha256}{Environment.NewLine}"+
                $"dataMinimumClientVersionV2={dataVariant.MinimumClientVersion}{Environment.NewLine}"+
                $"dataStarterItemCountV2={dataVariant.StarterItemCount}{Environment.NewLine}"+
                $"dataContentMarkerV2={dataVariant.ContentMarker}{Environment.NewLine}"+
                $"embeddedManifest={embeddedManifestPath}{Environment.NewLine}"+
                $"embeddedManifestSha256={manifest.manifestSha256}{Environment.NewLine}"+
                $"sourceRevision={sourceRevision}{Environment.NewLine}"+
                $"compatibilityPackageCount={compatibilityPackageCount}{Environment.NewLine}"+
                $"remoteV1={remoteV1}{Environment.NewLine}"+
                $"remoteV2={remoteV2}{Environment.NewLine}"+
                $"remoteDataV2={remoteDataV2}{Environment.NewLine}"+
                $"project={projectRoot}{Environment.NewLine}";
            if (!string.IsNullOrWhiteSpace(resumeRevision))
            {
                output +=
                    $"resumeRevision={resumeRevision}{Environment.NewLine}"+
                    $"resumeToolingSha256={resumeToolingSha256}{Environment.NewLine}";
            }

            File.WriteAllText(
                Path.Combine(demoRoot, "demo-build.txt"),
                output,
                new UTF8Encoding(false));
            return output;
        }

        private static RemoteDataVariantEvidence ReadRemoteDataVariantEvidence()
        {
            var manifestPath = ToAbsolute(
                "Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json");
            var manifest = JsonUtility.FromJson<RemoteConfigManifestProbe>(
                File.ReadAllText(manifestPath, Encoding.UTF8));
            if (manifest == null
                || !string.Equals(
                    manifest.dataVersion,
                    DemoConfigDataVersionV2,
                    StringComparison.Ordinal)
                || !string.Equals(
                    manifest.minimumClientVersion,
                    DemoConfigMinimumClientVersionV2,
                    StringComparison.Ordinal)
                || !Sha256Utility.IsValidHex(manifest.contentHash))
            {
                throw new BuildFailedException(
                    "远端 ConfigPackage 变体未生成预期的数据版本、最低客户端版本或内容哈希。");
            }

            var starterLoadoutPath = ToAbsolute("Tools/Luban/Data/starter_loadout.json");
            var starterLoadout = JsonUtility.FromJson<RemoteStarterLoadoutProbe>(
                File.ReadAllText(starterLoadoutPath, Encoding.UTF8));
            if (starterLoadout == null
                || starterLoadout.starterItemCount != DemoStarterItemCountV2)
            {
                throw new BuildFailedException("远端 ConfigPackage 变体未生成预期的初始道具数量。");
            }

            var markerPath = ToAbsolute("Assets/Game/Content/ContentPackage/PackageMarker.txt");
            var marker = File.ReadAllText(markerPath, Encoding.UTF8).Trim();
            if (!string.Equals(marker, DemoContentMarkerV2, StringComparison.Ordinal))
            {
                throw new BuildFailedException("远端 ContentPackage 变体未生成预期普通资源标记。");
            }

            return new RemoteDataVariantEvidence(
                manifest.dataVersion,
                manifest.contentHash,
                manifest.minimumClientVersion,
                starterLoadout.starterItemCount,
                marker);
        }

        private static void ValidateRemoteDataVariant(
            string remoteV1,
            string remoteDataV2,
            RemoteDataVariantEvidence evidence)
        {
            foreach (var id in ResourcePackageCatalog.OrderedIds)
            {
                var packageName = ResourcePackageCatalog.GetPackageName(id);
                var versionPath = Path.Combine(
                    remoteDataV2,
                    packageName,
                    packageName + ".version");
                if (!File.Exists(versionPath))
                {
                    throw new FileNotFoundException("远端数据变体缺少包版本文件。", versionPath);
                }

                var expectedVersion = id == ResourcePackageId.Config
                                      || id == ResourcePackageId.Content
                    ? DemoDataPackageVersionV2
                    : DemoVersionV1;
                var actualVersion = File.ReadAllText(versionPath, Encoding.UTF8).Trim();
                if (!string.Equals(actualVersion, expectedVersion, StringComparison.Ordinal))
                {
                    throw new BuildFailedException(
                        $"远端数据变体包 {packageName} 版本不正确：期望 {expectedVersion}，实际 {actualVersion}。");
                }

                var baseline = ComputeDirectoryFingerprint(Path.Combine(remoteV1, packageName));
                var variant = ComputeDirectoryFingerprint(Path.Combine(remoteDataV2, packageName));
                var mustChange = id == ResourcePackageId.Config || id == ResourcePackageId.Content;
                if (mustChange && string.Equals(baseline, variant, StringComparison.Ordinal))
                {
                    throw new BuildFailedException(
                        $"远端数据变体未实际替换 {packageName}。");
                }

                if (!mustChange && !string.Equals(baseline, variant, StringComparison.Ordinal))
                {
                    throw new BuildFailedException(
                        $"远端数据变体不允许修改 {packageName}。");
                }
            }

            if (!string.Equals(
                    evidence.ConfigDataVersion,
                    DemoConfigDataVersionV2,
                    StringComparison.Ordinal)
                || !Sha256Utility.IsValidHex(evidence.ConfigContentSha256)
                || evidence.StarterItemCount != DemoStarterItemCountV2
                || !string.Equals(
                    evidence.ContentMarker,
                    DemoContentMarkerV2,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException("远端数据变体证据不完整。");
            }
        }

        private static void ExecuteLubanRemoteVariant(
            string projectRoot,
            string demoRoot)
        {
            var script = Path.Combine(
                projectRoot,
                "Tools",
                "Luban",
                "Scripts",
                "Invoke-Luban.ps1");
            if (!File.Exists(script))
            {
                throw new FileNotFoundException("远端数据变体缺少 Luban 生成脚本。", script);
            }

            var temporaryCodeOutput = Path.Combine(
                demoRoot,
                "RemoteDataVariant",
                "LubanCode");
            EnsureChildPath(temporaryCodeOutput, demoRoot);
            ResetDirectory(temporaryCodeOutput, demoRoot);

            var outputData = Path.Combine(
                projectRoot,
                "Assets",
                "Game",
                "Content",
                "ConfigPackage",
                "Data");
            var manifestPath = Path.Combine(
                projectRoot,
                "Assets",
                "Game",
                "Content",
                "ConfigPackage",
                "ConfigPackageManifest.json");
            var startInfo = new ProcessStartInfo
            {
                FileName = "pwsh",
                Arguments =
                    "-NoProfile -File " + Quote(script)
                    + " -OutputCodeDirectory " + Quote(temporaryCodeOutput)
                    + " -OutputDataDirectory " + Quote(outputData)
                    + " -ManifestPath " + Quote(manifestPath),
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new BuildFailedException("无法启动远端数据变体所需的 Luban 脚本。");
                }

                var standardOutput = process.StandardOutput.ReadToEnd();
                var errorOutput = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0)
                {
                    throw new BuildFailedException(
                        "远端数据变体 Luban 生成失败。"
                        + Environment.NewLine
                        + standardOutput
                        + Environment.NewLine
                        + errorOutput);
                }
            }
        }

        private sealed class RemoteDataVariantAssetScope : IDisposable
        {
            private static readonly string[] MutatedRelativePaths =
            {
                "Tools/Luban/Config/package.json",
                "Tools/Luban/Data/package_metadata.json",
                "Tools/Luban/Data/starter_loadout.json",
                "Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json",
                "Assets/Game/Content/ConfigPackage/Data/game_tbconfigpackagemetadata.bytes",
                "Assets/Game/Content/ConfigPackage/Data/game_tbitemconfig.bytes",
                "Assets/Game/Content/ConfigPackage/Data/game_tbstarterloadout.bytes",
                "Assets/Game/Content/ContentPackage/PackageMarker.txt",
                Stage3ResourceIdGenerator.OutputFilePath,
            };

            private readonly string projectRoot;
            private readonly string demoRoot;
            private readonly FileSnapshot[] snapshots;
            private bool disposed;

            public RemoteDataVariantAssetScope(string projectRoot, string demoRoot)
            {
                this.projectRoot = projectRoot ?? throw new ArgumentNullException(nameof(projectRoot));
                this.demoRoot = demoRoot ?? throw new ArgumentNullException(nameof(demoRoot));
                snapshots = MutatedRelativePaths
                    .Select(path => FileSnapshot.Capture(Path.Combine(this.projectRoot, path)))
                    .ToArray();
            }

            public void Apply()
            {
                ReplaceExactlyOnce(
                    Path.Combine(projectRoot, "Tools", "Luban", "Config", "package.json"),
                    "\"dataVersion\": \"1.0.0\"",
                    "\"dataVersion\": \"" + DemoConfigDataVersionV2 + "\"");
                ReplaceExactlyOnce(
                    Path.Combine(projectRoot, "Tools", "Luban", "Config", "package.json"),
                    "\"minimumClientVersion\": \"0.1.0\"",
                    "\"minimumClientVersion\": \"" + DemoConfigMinimumClientVersionV2 + "\"");
                ReplaceExactlyOnce(
                    Path.Combine(projectRoot, "Tools", "Luban", "Data", "package_metadata.json"),
                    "\"dataVersion\": \"1.0.0\"",
                    "\"dataVersion\": \"" + DemoConfigDataVersionV2 + "\"");
                ReplaceExactlyOnce(
                    Path.Combine(projectRoot, "Tools", "Luban", "Data", "package_metadata.json"),
                    "\"minimumClientVersion\": \"0.1.0\"",
                    "\"minimumClientVersion\": \"" + DemoConfigMinimumClientVersionV2 + "\"");
                ReplaceExactlyOnce(
                    Path.Combine(projectRoot, "Tools", "Luban", "Data", "starter_loadout.json"),
                    "\"starterItemCount\": 10",
                    "\"starterItemCount\": " + DemoStarterItemCountV2);
                File.WriteAllText(
                    Path.Combine(
                        projectRoot,
                        "Assets",
                        "Game",
                        "Content",
                        "ContentPackage",
                        "PackageMarker.txt"),
                    DemoContentMarkerV2 + Environment.NewLine,
                    new UTF8Encoding(false));

                ExecuteLubanRemoteVariant(projectRoot, demoRoot);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Stage3ResourceIdGenerator.Generate();
            }

            public void Dispose()
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                Exception restoreFailure = null;
                try
                {
                    for (var index = 0; index < snapshots.Length; index++)
                    {
                        snapshots[index].Restore();
                    }

                    var temporaryCodeOutput = Path.Combine(
                        demoRoot,
                        "RemoteDataVariant");
                    EnsureChildPath(temporaryCodeOutput, demoRoot);
                    if (Directory.Exists(temporaryCodeOutput))
                    {
                        Directory.Delete(temporaryCodeOutput, true);
                    }

                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    Stage3ResourceIdGenerator.ValidateGeneratedSource();
                }
                catch (Exception exception)
                {
                    restoreFailure = exception;
                }

                if (restoreFailure != null)
                {
                    throw new BuildFailedException(
                        "远端数据变体已结束，但无法恢复用户原有配置或普通资源文件："
                        + restoreFailure);
                }
            }

            private static void ReplaceExactlyOnce(string path, string source, string replacement)
            {
                var text = File.ReadAllText(path, Encoding.UTF8);
                var first = text.IndexOf(source, StringComparison.Ordinal);
                if (first < 0 || text.IndexOf(source, first + source.Length, StringComparison.Ordinal) >= 0)
                {
                    throw new BuildFailedException(
                        $"远端数据变体拒绝修改非预期源文件内容：{path}。");
                }

                File.WriteAllText(
                    path,
                    text.Substring(0, first) + replacement + text.Substring(first + source.Length),
                    new UTF8Encoding(false));
            }
        }

        private sealed class FileSnapshot
        {
            private FileSnapshot(string path, bool existed, byte[] content)
            {
                Path = path;
                Existed = existed;
                Content = content;
            }

            public string Path { get; }

            public bool Existed { get; }

            public byte[] Content { get; }

            public static FileSnapshot Capture(string path)
            {
                var absolute = System.IO.Path.GetFullPath(path);
                return File.Exists(absolute)
                    ? new FileSnapshot(absolute, true, File.ReadAllBytes(absolute))
                    : new FileSnapshot(absolute, false, Array.Empty<byte>());
            }

            public void Restore()
            {
                if (Existed)
                {
                    var directory = System.IO.Path.GetDirectoryName(Path);
                    if (string.IsNullOrWhiteSpace(directory))
                    {
                        throw new InvalidOperationException("恢复文件缺少父目录。");
                    }

                    Directory.CreateDirectory(directory);
                    File.WriteAllBytes(Path, Content);
                    return;
                }

                if (File.Exists(Path))
                {
                    File.Delete(Path);
                }
            }
        }

        private sealed class RemoteDataVariantEvidence
        {
            public RemoteDataVariantEvidence(
                string configDataVersion,
                string configContentSha256,
                string minimumClientVersion,
                int starterItemCount,
                string contentMarker)
            {
                ConfigDataVersion = configDataVersion ?? string.Empty;
                ConfigContentSha256 = configContentSha256 ?? string.Empty;
                MinimumClientVersion = minimumClientVersion ?? string.Empty;
                StarterItemCount = starterItemCount;
                ContentMarker = contentMarker ?? string.Empty;
            }

            public string ConfigDataVersion { get; }

            public string ConfigContentSha256 { get; }

            public string MinimumClientVersion { get; }

            public int StarterItemCount { get; }

            public string ContentMarker { get; }
        }

        [Serializable]
        private sealed class RemoteConfigManifestProbe
        {
            public string dataVersion;
            public string minimumClientVersion;
            public string contentHash;
        }

        [Serializable]
        private sealed class RemoteStarterLoadoutProbe
        {
            public int starterItemCount;
        }

        private static IReadOnlyDictionary<string, string> CreateEntryOverride(VariantOutput output)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { HotUpdateEntryDescriptor.AssemblyName, output.DllPath },
            };
        }

        private static IReadOnlyDictionary<string, string> CreateEntrySymbolOverride(
            VariantOutput output)
        {
            return string.IsNullOrWhiteSpace(output.PdbPath)
                ? null
                : new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { HotUpdateEntryDescriptor.AssemblyName, output.PdbPath },
                };
        }

        private static void CopyPackageToRemote(
            ResourcePackageId id,
            string packageRoot,
            string remoteRoot,
            bool replace = false)
        {
            var target = Path.Combine(remoteRoot, ResourcePackageCatalog.GetPackageName(id));
            if (replace && Directory.Exists(target))
            {
                ResetDirectory(target, remoteRoot);
            }
            else
            {
                Directory.CreateDirectory(target);
            }

            CopyDirectory(packageRoot, target);
        }

        private static void CopyDirectory(string source, string target)
        {
            var resolvedSource = Path.GetFullPath(source);
            var resolvedTarget = Path.GetFullPath(target);
            if (!Directory.Exists(resolvedSource))
            {
                throw new DirectoryNotFoundException($"复制源目录不存在：{resolvedSource}。" );
            }

            if (string.Equals(resolvedSource, resolvedTarget, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("复制源目录和目标目录不能相同。" );
            }

            Directory.CreateDirectory(resolvedTarget);
            foreach (var directory in Directory.GetDirectories(
                         resolvedSource,
                         "*",
                         SearchOption.AllDirectories))
            {
                var destination = Path.Combine(resolvedTarget, GetRelativeChildPath(directory, resolvedSource));
                EnsureChildPath(destination, resolvedTarget);
                Directory.CreateDirectory(destination);
            }

            foreach (var file in Directory.GetFiles(resolvedSource, "*", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(resolvedTarget, GetRelativeChildPath(file, resolvedSource));
                EnsureChildPath(destination, resolvedTarget);
                var directory = Path.GetDirectoryName(destination);
                if (string.IsNullOrWhiteSpace(directory))
                {
                    throw new InvalidOperationException("复制目标缺少父目录。" );
                }

                Directory.CreateDirectory(directory);
                File.Copy(file, destination, true);
            }
        }

        private static string ComputeDirectoryFingerprint(string directory)
        {
            var resolvedDirectory = Path.GetFullPath(directory);
            if (!Directory.Exists(resolvedDirectory))
            {
                throw new DirectoryNotFoundException($"待比较目录不存在：{resolvedDirectory}。" );
            }

            var builder = new StringBuilder();
            foreach (var file in Directory.GetFiles(resolvedDirectory, "*", SearchOption.AllDirectories)
                         .OrderBy(path => GetRelativeChildPath(path, resolvedDirectory), StringComparer.Ordinal))
            {
                var info = new FileInfo(file);
                builder.Append(GetRelativeChildPath(file, resolvedDirectory).Replace('\\', '/'))
                    .Append('|')
                    .Append(info.Length)
                    .Append('|')
                    .Append(Sha256Utility.ComputeFile(file))
                    .Append('\n');
            }

            return Sha256Utility.Compute(Encoding.UTF8.GetBytes(builder.ToString()));
        }

        private static void EnsureSupportedBuildTarget(BuildTarget target)
        {
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                throw new BuildFailedException($"阶段三演示不支持或未安装目标平台：{target}。" );
            }
        }

        private static void EnsureActiveBuildTarget(BuildTarget target)
        {
            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                throw new BuildFailedException(
                    $"HybridCLR Generate All 后活动构建目标错误：期望 {target}，实际 {EditorUserBuildSettings.activeBuildTarget}。" );
            }
        }

        private static string ResolveGitHead(string projectRoot)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = "rev-parse HEAD",
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var process = Process.Start(startInfo))
            {
                if (process == null)
                {
                    throw new BuildFailedException("无法启动 Git，阶段三演示无法绑定 sourceRevision。" );
                }

                var output = process.StandardOutput.ReadToEnd().Trim();
                var error = process.StandardError.ReadToEnd().Trim();
                process.WaitForExit();
                if (process.ExitCode != 0 || !IsGitRevision(output))
                {
                    throw new BuildFailedException(
                        $"无法取得当前 Git HEAD，阶段三演示拒绝构建。{error}" );
                }

                return output;
            }
        }

        private static bool IsGitRevision(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 40)
            {
                return false;
            }

            for (var index = 0; index < value.Length; index++)
            {
                if (!Uri.IsHexDigit(value[index]))
                {
                    return false;
                }
            }

            return true;
        }

        private static int CountOccurrences(string value, string marker)
        {
            var count = 0;
            var offset = 0;
            while ((offset = value.IndexOf(marker, offset, StringComparison.Ordinal)) >= 0)
            {
                count++;
                offset += marker.Length;
            }

            return count;
        }

        private static bool IsLoopbackHost(string host)
        {
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
        }

        private static string RequireEnvironment(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new BuildFailedException($"阶段三演示必须显式设置环境变量 {name}。" );
            }

            return value.Trim();
        }

        private static void RequireExactEnvironment(string name, string expected)
        {
            var actual = RequireEnvironment(name);
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    $"阶段三演示环境变量 {name} 必须为 {expected}，实际为 {actual}。" );
            }
        }

        private static void RequireSafeEnvironment(string name)
        {
            var value = RequireEnvironment(name);
            if (value.Length > 128 || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new BuildFailedException($"阶段三演示环境变量 {name} 不合法。" );
            }
        }

        private static void AddMismatch(
            ICollection<string> mismatches,
            string field,
            string expected,
            string actual)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                mismatches.Add($"{field} 期望 {expected}，实际 {actual}");
            }
        }

        private static void ResetDirectory(string target, string allowedRoot)
        {
            EnsureChildPath(target, allowedRoot);
            if (Directory.Exists(target))
            {
                Directory.Delete(target, true);
            }

            Directory.CreateDirectory(target);
        }

        private static void EnsureChildPath(string path, string allowedRoot)
        {
            var resolvedPath = Path.GetFullPath(path);
            var resolvedRoot = Path.GetFullPath(allowedRoot);
            var rootPath = Path.GetPathRoot(resolvedRoot);
            if (string.Equals(resolvedRoot, rootPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"拒绝把文件系统根目录作为允许根目录：{resolvedRoot}。" );
            }

            resolvedRoot = resolvedRoot.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            if (string.Equals(resolvedPath, resolvedRoot, StringComparison.OrdinalIgnoreCase)
                || !resolvedPath.StartsWith(
                    resolvedRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"拒绝操作允许根目录之外的路径：{resolvedPath}。" );
            }
        }

        private static string GetRelativeChildPath(string path, string root)
        {
            var resolvedPath = Path.GetFullPath(path);
            var resolvedRoot = Path.GetFullPath(root).TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            EnsureChildPath(resolvedPath, resolvedRoot);
            return resolvedPath.Substring(resolvedRoot.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static string Quote(string value) => $"\"{value.Replace("\"", "\\\"")}\"";

        private static string GetProjectRoot() =>
            Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        private static string ToAbsolute(string relativePath) =>
            Path.GetFullPath(Path.Combine(GetProjectRoot(), relativePath));

        /// <summary>
        /// 演示 Player 需要临时 Host 清单，但项目退出构建后必须恢复原构建身份。
        /// </summary>
        private sealed class DemoManifestScope : IDisposable
        {
            private readonly ManifestSnapshot[] snapshots;
            private bool disposed;

            public DemoManifestScope()
            {
                snapshots = new[]
                {
                    Capture(FrameworkBuildManifestGenerator.ManifestAssetPath),
                    Capture(FrameworkBuildManifestGenerator.StreamingManifestAssetPath),
                    Capture(PresentationSettingsAssetPath),
                    Capture(DemoPanelAssetPath),
                };
                try
                {
                    PrepareDemoPresentation();
                }
                catch
                {
                    RestoreAll();
                    throw;
                }
            }

            public void Dispose()
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                RestoreAll();
            }

            private void RestoreAll()
            {
                for (var index = 0; index < snapshots.Length; index++)
                {
                    Restore(snapshots[index]);
                }

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Stage3ResourceIdGenerator.Generate();
            }

            private static void PrepareDemoPresentation()
            {
                string source = ToAbsolute(DemoPanelSourcePath);
                string sourceMeta = source + ".meta";
                if (!File.Exists(source) || !File.Exists(sourceMeta))
                {
                    throw new FileNotFoundException(
                        "热更新 Demo 表现资产不存在。",
                        source);
                }

                string target = ToAbsolute(DemoPanelAssetPath);
                Directory.CreateDirectory(Path.GetDirectoryName(target)
                    ?? throw new InvalidOperationException("Demo Panel 目标目录无效。"));
                File.Copy(source, target, true);
                File.Copy(sourceMeta, target + ".meta", true);
                AssetDatabase.ImportAsset(
                    DemoPanelAssetPath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

                PresentationSettings settings =
                    AssetDatabase.LoadAssetAtPath<PresentationSettings>(
                        PresentationSettingsAssetPath)
                    ?? throw new InvalidOperationException("热更新 Demo 缺少表现层设置资产。");
                var entries = settings.Panels
                    .Where(entry => entry != null)
                    .Where(entry => !string.Equals(
                        entry.CreateRegistration().Id.Value,
                        DemoPanelId,
                        StringComparison.Ordinal))
                    .ToList();
                var demoEntry = new UiPanelAssetEntry();
                demoEntry.Configure(
                    DemoPanelId,
                    DemoPanelContentAddress,
                    UiLayer.Popup,
                    UiCachePolicy.RetainInstance,
                    true,
                    true,
                    true);
                entries.Add(demoEntry);
                settings.Configure(
                    settings.InputActions,
                    settings.UiRootPrefab,
                    entries.ToArray());
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
            }

            private static ManifestSnapshot Capture(string assetPath)
            {
                var absolutePath = ToAbsolute(assetPath);
                return File.Exists(absolutePath)
                    ? new ManifestSnapshot(assetPath, File.ReadAllBytes(absolutePath), true)
                    : new ManifestSnapshot(assetPath, Array.Empty<byte>(), false);
            }

            private static void Restore(ManifestSnapshot snapshot)
            {
                var absolutePath = ToAbsolute(snapshot.AssetPath);
                if (!snapshot.Existed)
                {
                    if (!AssetDatabase.DeleteAsset(snapshot.AssetPath) && File.Exists(absolutePath))
                    {
                        File.Delete(absolutePath);
                    }

                    return;
                }

                var directory = Path.GetDirectoryName(absolutePath);
                if (string.IsNullOrWhiteSpace(directory))
                {
                    throw new BuildFailedException(
                        $"演示清单恢复路径缺少父目录：{absolutePath}。" );
                }

                Directory.CreateDirectory(directory);
                File.WriteAllBytes(absolutePath, snapshot.Bytes);
                AssetDatabase.ImportAsset(
                    snapshot.AssetPath,
                    ImportAssetOptions.ForceSynchronousImport);
            }
        }

        private readonly struct ManifestSnapshot
        {
            public ManifestSnapshot(string assetPath, byte[] bytes, bool existed)
            {
                AssetPath = assetPath;
                Bytes = bytes;
                Existed = existed;
            }

            public string AssetPath { get; }

            public byte[] Bytes { get; }

            public bool Existed { get; }
        }

        [Serializable]
        private sealed class YooAssetBuildReportProbe
        {
            public YooAssetBuildReportAssetProbe[] AssetInfos =
                Array.Empty<YooAssetBuildReportAssetProbe>();
        }

        [Serializable]
        private sealed class YooAssetBuildReportAssetProbe
        {
            public string AssetPath = string.Empty;
        }

        private readonly struct VariantOutput
        {
            public VariantOutput(string dllPath, string pdbPath)
            {
                DllPath = dllPath;
                PdbPath = pdbPath;
            }

            public string DllPath { get; }

            public string PdbPath { get; }
        }

        /// <summary>
        /// 在唯一已有 Windows BuildProfile 上临时应用 HostPlayMode 演示身份，并在任何结果后恢复。
        /// </summary>
        private sealed class DemoBuildProfileScope : IDisposable
        {
            private readonly BuildProfile profile;
            private readonly string profileAssetPath;
            private readonly FrameworkBuildDefinition baselineDefinition;
            private readonly FrameworkBuildProfileSettings profileSettings;
            private readonly string[] previousDefines;
            private readonly ScriptingImplementation previousBackend;
            private readonly ManagedStrippingLevel previousStripping;
            private readonly Il2CppCompilerConfiguration previousCompilerConfiguration;
            private bool disposed;

            public DemoBuildProfileScope(
                BuildProfile profile,
                FrameworkBuildDefinition baselineDefinition,
                FrameworkBuildDefinition demoDefinition,
                Stage3HotUpdateDemoRequirements requirements)
            {
                this.profile = profile ?? throw new ArgumentNullException(nameof(profile));
                profileAssetPath = AssetDatabase.GetAssetPath(profile);
                if (string.IsNullOrWhiteSpace(profileAssetPath))
                {
                    throw new BuildFailedException("阶段三演示 BuildProfile 缺少可重新加载的资产路径。" );
                }

                this.baselineDefinition = baselineDefinition
                    ?? throw new ArgumentNullException(nameof(baselineDefinition));
                if (demoDefinition == null)
                {
                    throw new ArgumentNullException(nameof(demoDefinition));
                }

                if (!string.Equals(
                        baselineDefinition.ProfileId,
                        BaselineProfileId,
                        StringComparison.Ordinal)
                    || !string.Equals(
                        requirements.ResourceMode,
                        "HostPlayMode",
                        StringComparison.Ordinal))
                {
                    throw new BuildFailedException("阶段三演示只能在 development-windows BuildProfile 上临时应用 HostPlayMode。" );
                }

                profileSettings = profile.GetComponent<FrameworkBuildProfileSettings>()
                    ?? throw new BuildFailedException("阶段三演示 BuildProfile 缺少 FrameworkBuildProfileSettings。" );
                previousDefines = (profile.scriptingDefines ?? Array.Empty<string>()).ToArray();
                var expectedBaselineDefines = baselineDefinition.ScriptingDefines
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .ToArray();
                if (!previousDefines
                    .OrderBy(value => value, StringComparer.Ordinal)
                    .SequenceEqual(expectedBaselineDefines, StringComparer.Ordinal))
                {
                    throw new BuildFailedException(
                        "development-windows BuildProfile 未通过基线定义校验，拒绝临时替换为阶段三演示配置。" );
                }

                var namedTarget = NamedBuildTarget.Standalone;
                previousBackend = PlayerSettings.GetScriptingBackend(namedTarget);
                previousStripping = PlayerSettings.GetManagedStrippingLevel(namedTarget);
                previousCompilerConfiguration = PlayerSettings.GetIl2CppCompilerConfiguration(namedTarget);
                try
                {
                    profile.scriptingDefines = requirements.ScriptingDefines.ToArray();
                    profileSettings.Configure(demoDefinition);
                    EditorUtility.SetDirty(profileSettings);
                    EditorUtility.SetDirty(profile);
                    AssetDatabase.SaveAssets();
                    PlayerSettings.SetScriptingBackend(namedTarget, ScriptingImplementation.IL2CPP);
                    PlayerSettings.SetManagedStrippingLevel(namedTarget, ManagedStrippingLevel.Medium);
                    PlayerSettings.SetIl2CppCompilerConfiguration(
                        namedTarget,
                        Il2CppCompilerConfiguration.Debug);
                }
                catch
                {
                    Restore();
                    throw;
                }
            }

            public void Dispose()
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
                Restore();
            }

            private void Restore()
            {
                var namedTarget = NamedBuildTarget.Standalone;
                PlayerSettings.SetScriptingBackend(namedTarget, previousBackend);
                PlayerSettings.SetManagedStrippingLevel(namedTarget, previousStripping);
                PlayerSettings.SetIl2CppCompilerConfiguration(
                    namedTarget,
                    previousCompilerConfiguration);
                // BuildPipeline 会重载 BuildProfile 及其组件，不能继续使用构建前的原生对象引用。
                var restoredProfile = AssetDatabase.LoadAssetAtPath<BuildProfile>(profileAssetPath)
                    ?? throw new BuildFailedException(
                        $"构建后无法重新加载阶段三演示 BuildProfile：{profileAssetPath}。" );
                var restoredSettings = restoredProfile.GetComponent<FrameworkBuildProfileSettings>()
                    ?? throw new BuildFailedException(
                        "构建后重新加载的 BuildProfile 缺少 FrameworkBuildProfileSettings。" );
                restoredProfile.scriptingDefines = previousDefines;
                restoredSettings.Configure(baselineDefinition);
                EditorUtility.SetDirty(restoredSettings);
                EditorUtility.SetDirty(restoredProfile);
                AssetDatabase.SaveAssets();
            }
        }
    }
}
