using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using UnityEditor;
using UnityEditor.Compilation;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 对 UPM、编译程序集和插件导入器做双向库存核对，未选择项与未知残留均失败。
    /// </summary>
    internal static class SdkInventoryValidator
    {
        private const string RuntimeAssembly = "TGF.Game.SDK.Runtime.AOT";
        private const string CompositionAssembly = "TGF.Game.SDK.Composition.AOT";

        public static SdkInventorySnapshot Validate(
            SdkLockModel lockModel,
            SdkCatalogModel catalog,
            SdkManifestPlanModel manifestPlan)
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                throw new InvalidOperationException(
                    "Unity 正在编译或刷新资产，当前库存不是稳定快照；拒绝开始 Player 构建。");
            }

            var expectedPackages = new HashSet<string>(
                lockModel.ManifestDependencies.Select(value => value.PackageId),
                StringComparer.Ordinal);
            var knownPackageVersions = BuildKnownPackageVersions(catalog);
            ValidateManifestObservation(manifestPlan, expectedPackages);
            var managedPackages = ValidateRegisteredPackages(
                expectedPackages,
                knownPackageVersions,
                catalog.ManagedPackagePrefixes);
            ValidateFirebasePrivacyAssets(expectedPackages);

            var knownProviderAssemblies = new HashSet<string>(
                catalog.Nodes
                    .Where(value => value.Composition != null)
                    .Select(value => value.Composition.AdapterAssembly),
                StringComparer.Ordinal);
            var expectedProviderAssemblies = new HashSet<string>(
                lockModel.Composition.Select(value => value.AdapterAssembly),
                StringComparer.Ordinal);
            var providerAssemblies = ValidateAssemblies(
                expectedProviderAssemblies,
                knownProviderAssemblies);
            var sdkPluginPaths = ValidatePluginImporters(
                expectedPackages,
                knownPackageVersions.Keys,
                catalog.ManagedPackagePrefixes);
            var nativeInventorySha256 = ComputeNativeInventorySha256(sdkPluginPaths);

            return new SdkInventorySnapshot(
                managedPackages,
                providerAssemblies,
                sdkPluginPaths,
                nativeInventorySha256);
        }

        internal static void ValidateExactSet(
            IEnumerable<string> expected,
            IEnumerable<string> known,
            IEnumerable<string> actual,
            string subject)
        {
            var expectedSet = new HashSet<string>(expected, StringComparer.Ordinal);
            var knownSet = new HashSet<string>(known, StringComparer.Ordinal);
            var actualSet = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in actual)
            {
                if (!actualSet.Add(value))
                {
                    throw new InvalidDataException(
                        $"{subject} 库存包含重复身份：{value}。");
                }

                if (!knownSet.Contains(value))
                {
                    throw new InvalidDataException(
                        $"{subject} 库存包含未知残留：{value}。");
                }
            }

            var missing = expectedSet.Except(actualSet, StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            var extra = actualSet.Except(expectedSet, StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            if (missing.Length > 0 || extra.Length > 0)
            {
                throw new InvalidDataException(
                    $"{subject} 库存与 lock 不一致；缺失=[{string.Join(",", missing)}]，" +
                    $"未选择残留=[{string.Join(",", extra)}]。");
            }
        }

        private static Dictionary<string, string> BuildKnownPackageVersions(
            SdkCatalogModel catalog)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var node in catalog.Nodes)
            {
                if (node.ManifestDependency == null)
                {
                    continue;
                }

                var packageId = node.ManifestDependency.PackageId;
                if (result.TryGetValue(packageId, out var existingVersion)
                    && !string.Equals(existingVersion, node.Version, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"catalog 中同一 UPM 包存在多个版本：{packageId}。");
                }

                result[packageId] = node.Version;
            }

            return result;
        }

        private static void ValidateManifestObservation(
            SdkManifestPlanModel plan,
            HashSet<string> expectedPackages)
        {
            if (!string.Equals(plan.Action, "none", StringComparison.Ordinal)
                || !string.Equals(
                    plan.CurrentManifestSha256,
                    plan.NextManifestSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Packages/manifest.json 尚未与当前 SDK lock 同步；只读计划要求更新。");
            }

            if (!string.Equals(
                    plan.PackagesLock.State,
                    "root-set-matches",
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "Packages/packages-lock.json 尚未由 Unity Package Manager 解析到当前 SDK 根集合。");
            }

            ValidateExactSet(
                expectedPackages,
                expectedPackages,
                plan.PackagesLock.CurrentManagedPackageIds,
                "packages-lock SDK 根");
            ValidateExactSet(
                expectedPackages,
                expectedPackages,
                plan.PackagesLock.ExpectedManagedPackageIds,
                "packages-lock 期望 SDK 根");
        }

        private static string[] ValidateRegisteredPackages(
            HashSet<string> expectedPackages,
            IReadOnlyDictionary<string, string> knownPackageVersions,
            string[] managedPrefixes)
        {
            var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
            if (packages == null)
            {
                throw new InvalidOperationException(
                    "Unity Package Manager 未返回已注册包库存。");
            }

            var managed = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var package in packages)
            {
                if (package == null || !MatchesManagedPrefix(package.name, managedPrefixes))
                {
                    continue;
                }

                if (!seen.Add(package.name))
                {
                    throw new InvalidDataException(
                        $"PackageInfo 返回重复 SDK 包：{package.name}。");
                }

                if (!knownPackageVersions.TryGetValue(package.name, out var expectedVersion))
                {
                    throw new InvalidDataException(
                        $"PackageInfo 包含 catalog 未声明的 SDK 包：{package.name}。");
                }

                if (string.IsNullOrWhiteSpace(package.resolvedPath)
                    || !Directory.Exists(package.resolvedPath))
                {
                    throw new InvalidDataException(
                        $"SDK 包没有可读 resolvedPath：{package.name}。");
                }

                if (!string.Equals(package.version, expectedVersion, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"SDK 包版本与 catalog 不一致：{package.name}，" +
                        $"期望 {expectedVersion}，实际 {package.version}。");
                }

                managed.Add(package.name);
            }

            ValidateExactSet(
                expectedPackages,
                knownPackageVersions.Keys,
                managed,
                "PackageInfo SDK 包");
            return managed.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        }

        private static string[] ValidateAssemblies(
            HashSet<string> expectedProviderAssemblies,
            HashSet<string> knownProviderAssemblies)
        {
            var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player);
            if (assemblies == null)
            {
                throw new InvalidOperationException(
                    "CompilationPipeline 未返回 Player 程序集库存。");
            }

            var allNames = new HashSet<string>(StringComparer.Ordinal);
            var actualProviders = new List<string>();
            foreach (var assembly in assemblies)
            {
                if (assembly == null || string.IsNullOrWhiteSpace(assembly.name))
                {
                    throw new InvalidDataException(
                        "CompilationPipeline 返回了空程序集身份。");
                }

                if (!allNames.Add(assembly.name))
                {
                    throw new InvalidDataException(
                        $"CompilationPipeline 返回重复程序集：{assembly.name}。");
                }

                if (knownProviderAssemblies.Contains(assembly.name))
                {
                    actualProviders.Add(assembly.name);
                }
                else if (assembly.name.StartsWith("TGF.Game.SDK.", StringComparison.Ordinal)
                         && !string.Equals(
                             assembly.name,
                             RuntimeAssembly,
                             StringComparison.Ordinal)
                         && !string.Equals(
                             assembly.name,
                             CompositionAssembly,
                             StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"编译图包含 catalog 未声明的 SDK 程序集：{assembly.name}。");
                }
            }

            if (!allNames.Contains(RuntimeAssembly) || !allNames.Contains(CompositionAssembly))
            {
                throw new InvalidDataException(
                    "Player 编译图缺少 SDK Runtime 或 Composition 核心程序集。");
            }

            ValidateExactSet(
                expectedProviderAssemblies,
                knownProviderAssemblies,
                actualProviders,
                "Player provider 程序集");
            return actualProviders.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        }

        private static string[] ValidatePluginImporters(
            HashSet<string> expectedPackages,
            IEnumerable<string> knownPackages,
            string[] managedPrefixes)
        {
            var knownSet = new HashSet<string>(knownPackages, StringComparer.Ordinal);
            var importers = PluginImporter.GetAllImporters();
            if (importers == null)
            {
                throw new InvalidOperationException(
                    "PluginImporter 未返回插件库存。");
            }

            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var importer in importers)
            {
                if (importer == null)
                {
                    throw new InvalidDataException("PluginImporter 库存包含空项。");
                }

                var assetPath = SdkProjectPaths.NormalizeAssetPath(importer.assetPath);
                if (string.IsNullOrWhiteSpace(assetPath))
                {
                    throw new InvalidDataException("PluginImporter 包含空资产路径。");
                }

                var packageId = ExtractPackageId(assetPath);
                if (packageId != null && MatchesManagedPrefix(packageId, managedPrefixes))
                {
                    if (!knownSet.Contains(packageId))
                    {
                        throw new InvalidDataException(
                            $"插件库存包含 catalog 未声明的 SDK 包路径：{assetPath}。");
                    }

                    if (!expectedPackages.Contains(packageId))
                    {
                        throw new InvalidDataException(
                            $"插件库存包含未选择 SDK 的残留：{assetPath}。");
                    }

                    if (!seen.Add(assetPath))
                    {
                        throw new InvalidDataException(
                            $"插件库存包含重复路径：{assetPath}。");
                    }

                    paths.Add(assetPath);
                    continue;
                }

                if (LooksLikeMisplacedProviderPlugin(assetPath))
                {
                    throw new InvalidDataException(
                        $"SDK 插件不得散落在受控 UPM 包之外：{assetPath}。");
                }
            }

            return paths.OrderBy(value => value, StringComparer.Ordinal).ToArray();
        }

        private static void ValidateFirebasePrivacyAssets(
            HashSet<string> expectedPackages)
        {
            const string firebasePackageId = "com.tgf.sdk.analytics.firebase";
            if (!expectedPackages.Contains(firebasePackageId))
            {
                return;
            }

            var package = UnityEditor.PackageManager.PackageInfo
                .GetAllRegisteredPackages()
                .SingleOrDefault(value => value != null
                    && string.Equals(
                        value.name,
                        firebasePackageId,
                        StringComparison.Ordinal));
            if (package == null || string.IsNullOrWhiteSpace(package.resolvedPath))
            {
                throw new InvalidDataException(
                    "Firebase Analytics 包缺少可验证的 resolvedPath。");
            }

            var androidManifestPath = Path.Combine(
                package.resolvedPath,
                "Plugins",
                "Android",
                "TGFFirebasePrivacy.androidlib",
                "AndroidManifest.xml");
            if (!File.Exists(androidManifestPath))
            {
                throw new FileNotFoundException(
                    "Firebase Analytics 缺少启动前关闭自动采集的 Android manifest。",
                    androidManifestPath);
            }

            var document = new XmlDocument { XmlResolver = null };
            document.Load(androidManifestPath);
            var manager = new XmlNamespaceManager(document.NameTable);
            manager.AddNamespace("android", "http://schemas.android.com/apk/res/android");
            var nodes = document.SelectNodes(
                "/manifest/application/meta-data[@android:name='firebase_analytics_collection_enabled' and @android:value='false']",
                manager);
            if (nodes == null || nodes.Count != 1)
            {
                throw new InvalidDataException(
                    "Firebase Android 原生自动采集未唯一配置为关闭。");
            }

            var iosPostprocessorPath = Path.Combine(
                package.resolvedPath,
                "Editor",
                "FirebaseAnalyticsIosPostprocessor.cs");
            if (!File.Exists(iosPostprocessorPath))
            {
                throw new FileNotFoundException(
                    "Firebase Analytics 缺少 iOS 启动前自动采集门禁。",
                    iosPostprocessorPath);
            }

            var iosText = File.ReadAllText(iosPostprocessorPath, Encoding.UTF8);
            if (iosText.IndexOf(
                    "SetBoolean(CollectionEnabledKey, false)",
                    StringComparison.Ordinal) < 0
                || iosText.IndexOf(
                    "FIREBASE_ANALYTICS_COLLECTION_ENABLED",
                    StringComparison.Ordinal) < 0)
            {
                throw new InvalidDataException(
                    "Firebase iOS 自动采集门禁未固定为关闭。");
            }
        }

        private static string ComputeNativeInventorySha256(IEnumerable<string> paths)
        {
            var builder = new StringBuilder();
            foreach (var path in paths.OrderBy(value => value, StringComparer.Ordinal))
            {
                builder.Append(path).Append('\n');
            }

            return SdkProjectPaths.ComputeSha256(
                new UTF8Encoding(false).GetBytes(builder.ToString()));
        }

        private static bool MatchesManagedPrefix(string packageId, string[] prefixes)
        {
            if (string.IsNullOrWhiteSpace(packageId))
            {
                return false;
            }

            foreach (var prefix in prefixes)
            {
                if (packageId.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        private static string ExtractPackageId(string assetPath)
        {
            const string prefix = "Packages/";
            if (!assetPath.StartsWith(prefix, StringComparison.Ordinal))
            {
                return null;
            }

            var separator = assetPath.IndexOf('/', prefix.Length);
            return separator < 0
                ? assetPath.Substring(prefix.Length)
                : assetPath.Substring(prefix.Length, separator - prefix.Length);
        }

        private static bool LooksLikeMisplacedProviderPlugin(string assetPath)
        {
            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                return false;
            }

            var normalized = assetPath.ToLowerInvariant();
            return normalized.Contains("/com.tgf.sdk.")
                || normalized.Contains("googlemobileads")
                || normalized.Contains("googleplaygames")
                || normalized.Contains("firebaseanalytics")
                || normalized.Contains("authenticationservices");
        }
    }
}
