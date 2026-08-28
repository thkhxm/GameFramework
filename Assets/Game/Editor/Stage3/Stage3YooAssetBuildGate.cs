using System;
using System.Collections.Generic;
using System.IO;
using TGF.Game.Resource;
using TGF.Game.Editor.Build;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using YooAsset;
using YooAsset.Editor;

namespace TGF.Game.Editor.Stage3
{
    public static class Stage3YooAssetBuildGate
    {
        public const string DefaultPackageVersion = "stage3-dev";
        private const string EditorOutputRoot = "Bundles/Stage3/EditorSimulate";
        private const string SbpOutputRoot = "Bundles/Stage3/SBP";
        private const string EditorRootIndexPath = "Library/Stage3/EditorSimulateRoots.txt";
        private static readonly Dictionary<ResourcePackageId, string> editorRoots =
            new Dictionary<ResourcePackageId, string>();

        [MenuItem("TGF/阶段三/构建 YooAsset/六包 EditorSimulate")]
        public static void BuildAllEditorSimulate()
        {
            EnsureActiveBuildTarget(GetBuildTargetFromCommandLine());
            BuildAllEditorSimulate(GetPackageVersionFromCommandLine());
        }

        [MenuItem("TGF/阶段三/构建 YooAsset/六包 SBP")]
        public static void BuildAllSbp()
        {
            EnsureActiveBuildTarget(GetBuildTargetFromCommandLine());
            BuildAllSbp(
                GetPackageVersionFromCommandLine(),
                GetIncludeSymbolsFromCommandLine());
        }

        public static IReadOnlyDictionary<ResourcePackageId, string> BuildAllEditorSimulate(
            string version)
        {
            ValidateVersion(version);
            PrepareAllPackageWriteBoundaries(version, EditorOutputRoot, false);
            Stage3YooAssetProjectGenerator.Generate();
            editorRoots.Clear();
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                editorRoots[id] = BuildEditorSimulatePackage(id, version);
            }

            if (editorRoots.Count != 6)
            {
                throw new BuildFailedException("YooAsset EditorSimulate 六包构建数量不正确。");
            }

            SaveEditorRootIndex();

            Debug.Log("[STAGE3_YOOASSET_EDITOR_SIMULATE_OK] 六包 EditorSimulate 构建门禁通过。");
            return new Dictionary<ResourcePackageId, string>(editorRoots);
        }

        public static void BuildAllSbp(string version)
        {
            BuildAllSbp(version, false);
        }

        public static void BuildAllSbp(string version, bool includeSymbols)
        {
            ValidateVersion(version);
            PrepareAllPackageWriteBoundaries(version, SbpOutputRoot, true);
            Stage3HybridClrGate.ValidateInstallation();
            Stage3YooAssetProjectGenerator.Generate();
            Stage3CodePackageBuilder.Prepare(
                EditorUserBuildSettings.activeBuildTarget,
                version,
                includeSymbols,
                true);

            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                BuildSbpPackage(ResourcePackageCatalog.OrderedIds[index], version);
            }

            Debug.Log("[STAGE3_YOOASSET_SBP_OK] 六包 Scriptable Build Pipeline 构建门禁通过。");
        }

        public static string EnsureEditorSimulatePackage(ResourcePackageId id)
        {
            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            LoadEditorRootIndex();
            if (editorRoots.TryGetValue(id, out var existing) && Directory.Exists(existing))
            {
                return existing;
            }


            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException(
                    $"进入 PlayMode 前未构建 {ResourcePackageCatalog.GetPackageName(id)} 的 EditorSimulate 包，请先运行阶段三 EditMode 门禁。");
            }

            PreparePackageWriteBoundary(id, DefaultPackageVersion, EditorOutputRoot, false);
            Stage3YooAssetProjectGenerator.Generate();
            var root = BuildEditorSimulatePackage(id, DefaultPackageVersion);
            editorRoots[id] = root;
            SaveEditorRootIndex();
            return root;
        }

        public static string BuildEditorSimulatePackage(ResourcePackageId id, string version)
        {
            ValidateVersion(version);
            PreparePackageWriteBoundary(id, version, EditorOutputRoot, false);
            if (id == ResourcePackageId.Code)
            {
                Stage3CodePackageBuilder.Prepare(
                    EditorUserBuildSettings.activeBuildTarget,
                    version,
                    true,
                    false);
            }

            Stage3ResourceIdGenerator.ValidateGeneratedSource();

            var parameters = new EditorSimulateBuildParameters
            {
                BuildOutputRoot = ToAbsoluteProjectPath(EditorOutputRoot),
                BuildinFileRoot = AssetBundleBuilderHelper.GetStreamingAssetsRoot(),
                BuildPipeline = EBuildPipeline.EditorSimulateBuildPipeline.ToString(),
                BuildBundleType = (int)EBuildBundleType.VirtualBundle,
                BuildTarget = EditorUserBuildSettings.activeBuildTarget,
                PackageName = ResourcePackageCatalog.GetPackageName(id),
                PackageVersion = version,
                FileNameStyle = EFileNameStyle.HashName,
                BuildinFileCopyOption = EBuildinFileCopyOption.None,
                BuildinFileCopyParams = string.Empty,
                ClearBuildCacheFiles = true,
                UseAssetDependencyDB = true,
            };
            var result = new EditorSimulateBuildPipeline().Run(parameters, false);
            EnsureBuildSucceeded(result, id, "EditorSimulate");
            return result.OutputPackageDirectory;
        }

        public static string BuildSbpPackage(ResourcePackageId id, string version)
        {
            ValidateVersion(version);
            PreparePackageWriteBoundary(id, version, SbpOutputRoot, true);
            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            var packageName = ResourcePackageCatalog.GetPackageName(id);
            var uniqueBundleName = AssetBundleCollectorSettingData.Setting.UniqueBundleName;
            var shaderRule = DefaultPackRule.CreateShadersPackRuleResult();
            var parameters = new ScriptableBuildParameters
            {
                BuildOutputRoot = ToAbsoluteProjectPath(SbpOutputRoot),
                BuildinFileRoot = AssetBundleBuilderHelper.GetStreamingAssetsRoot(),
                BuildPipeline = EBuildPipeline.ScriptableBuildPipeline.ToString(),
                BuildBundleType = (int)EBuildBundleType.AssetBundle,
                BuildTarget = EditorUserBuildSettings.activeBuildTarget,
                PackageName = packageName,
                PackageVersion = version,
                EnableSharePackRule = true,
                VerifyBuildingResult = true,
                FileNameStyle = EFileNameStyle.HashName,
                BuildinFileCopyOption = GetBuildinCopyOption(id),
                BuildinFileCopyParams = GetBuildinCopyTags(id),
                CompressOption = ECompressOption.LZ4,
                ClearBuildCacheFiles = true,
                UseAssetDependencyDB = true,
                BuiltinShadersBundleName = shaderRule.GetBundleName(packageName, uniqueBundleName),
            };
            var result = new Unity65YooAssetSbpBuildPipeline().Run(parameters, false);
            EnsureBuildSucceeded(result, id, "SBP");
            var packageOutput = FrameworkReleaseCompatibilityValidator.ValidatePackageOutput(
                ResourcePackageCatalog.GetPackageName(id),
                version,
                result.OutputPackageDirectory);
            FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosure(
                id,
                version,
                packageOutput);
            return result.OutputPackageDirectory;
        }

        private static void EnsureBuildSucceeded(
            BuildResult result,
            ResourcePackageId id,
            string pipeline)
        {
            if (result == null || !result.Success
                || string.IsNullOrWhiteSpace(result.OutputPackageDirectory)
                || !Directory.Exists(result.OutputPackageDirectory))
            {
                throw new BuildFailedException(
                    $"{ResourcePackageCatalog.GetPackageName(id)} 的 {pipeline} 构建失败：{result?.ErrorInfo}。");
            }
        }

        public static EBuildinFileCopyOption GetBuildinCopyOption(ResourcePackageId id)
        {
            // YooAsset 的清空边界是当前包目录，而不是整个 yoo 根目录。
            // 每包都必须先清空，避免旧清单仍可激活、但当前 BuildinCatalog 已不再登记其 bundle。
            return id == ResourcePackageId.Localization
                ? EBuildinFileCopyOption.ClearAndCopyByTags
                : EBuildinFileCopyOption.ClearAndCopyAll;
        }

        public static string GetBuildinCopyTags(ResourcePackageId id)
        {
            return id == ResourcePackageId.Localization
                ? FrameworkReleaseCompatibilityValidator.LocalizationBuiltInCopyTags
                : string.Empty;
        }

        private static string GetPackageVersionFromCommandLine()
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], "-stage3PackageVersion", StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return DefaultPackageVersion;
        }

        private static BuildTarget GetBuildTargetFromCommandLine()
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (!string.Equals(arguments[index], "-stage3BuildTarget", StringComparison.Ordinal))
                {
                    continue;
                }

                return Stage3BuildTargetCatalog.Parse(arguments[index + 1]);
            }

            return EditorUserBuildSettings.activeBuildTarget;
        }

        private static bool GetIncludeSymbolsFromCommandLine()
        {
            var arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (!string.Equals(
                        arguments[index],
                        "-stage3IncludeSymbols",
                        StringComparison.Ordinal))
                {
                    continue;
                }

                if (string.Equals(arguments[index + 1], "1", StringComparison.Ordinal))
                {
                    return true;
                }

                if (string.Equals(arguments[index + 1], "0", StringComparison.Ordinal))
                {
                    return false;
                }

                throw new BuildFailedException(
                    "-stage3IncludeSymbols 只能显式传入 0 或 1。");
            }

            return false;
        }

        private static void EnsureActiveBuildTarget(BuildTarget target)
        {
            var group = BuildPipeline.GetBuildTargetGroup(target);
            if (!BuildPipeline.IsBuildTargetSupported(group, target))
            {
                throw new BuildFailedException(
                    $"未安装或不支持 YooAsset 构建目标模块：{target}。");
            }

            if (EditorUserBuildSettings.activeBuildTarget == target)
            {
                return;
            }

            if (!EditorUserBuildSettings.SwitchActiveBuildTarget(group, target))
            {
                throw new BuildFailedException($"无法切换 YooAsset 构建目标：{target}。");
            }
        }

        private static void ValidateVersion(string version)
        {
            FrameworkReleaseCompatibilityValidator.RequireSafePackageVersion(version);
        }

        private static void PrepareAllPackageWriteBoundaries(
            string version,
            string outputRoot,
            bool prepareBuiltInRoot)
        {
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                PreparePackageWriteBoundary(
                    ResourcePackageCatalog.OrderedIds[index],
                    version,
                    outputRoot,
                    prepareBuiltInRoot);
            }
        }

        private static void PreparePackageWriteBoundary(
            ResourcePackageId id,
            string version,
            string outputRoot,
            bool prepareBuiltInRoot)
        {
            FrameworkReleaseCompatibilityValidator.PreparePackageBuildWriteBoundary(
                id,
                EditorUserBuildSettings.activeBuildTarget,
                version,
                ToAbsoluteProjectPath(outputRoot),
                AssetBundleBuilderHelper.GetStreamingAssetsRoot(),
                prepareBuiltInRoot);
        }

        private static string ToAbsoluteProjectPath(string relativePath)
        {
            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            return Path.GetFullPath(Path.Combine(projectRoot, relativePath));
        }

        private static void SaveEditorRootIndex()
        {
            var path = ToAbsoluteProjectPath(EditorRootIndexPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>();
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                var id = ResourcePackageCatalog.OrderedIds[index];
                if (editorRoots.TryGetValue(id, out var root))
                {
                    lines.Add($"{id}={root}");
                }
            }

            File.WriteAllLines(path, lines);
        }

        private static void LoadEditorRootIndex()
        {
            if (editorRoots.Count == ResourcePackageCatalog.OrderedIds.Count)
            {
                return;
            }

            var path = ToAbsoluteProjectPath(EditorRootIndexPath);
            if (!File.Exists(path))
            {
                return;
            }

            foreach (var line in File.ReadAllLines(path))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0 || separator == line.Length - 1
                    || !Enum.TryParse(line.Substring(0, separator), out ResourcePackageId id))
                {
                    continue;
                }

                var root = line.Substring(separator + 1);
                if (Directory.Exists(root))
                {
                    editorRoots[id] = root;
                }
            }
        }
    }

    [InitializeOnLoad]
    internal static class Stage3EditorSimulateBridgeInstaller
    {
        static Stage3EditorSimulateBridgeInstaller()
        {
            YooAssetEditorRuntimeBridge.PackageRootResolver =
                Stage3YooAssetBuildGate.EnsureEditorSimulatePackage;
        }
    }
}
