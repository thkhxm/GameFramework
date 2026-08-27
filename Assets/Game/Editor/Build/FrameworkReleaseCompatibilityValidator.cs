using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Network.Contracts;
using TGF.Game.Resource;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.PackageManager;
using UnityEngine;
using YooAsset;
using HybridCLR;

namespace TGF.Game.Editor.Build
{
    /// <summary>
    /// 在 Player 构建前交叉验证发布清单、代码包和六个 YooAsset 包属于同一版本组合。
    /// </summary>
    public static class FrameworkReleaseCompatibilityValidator
    {
        public const string ReadyMarker = "[FRAMEWORK_RELEASE_COMPATIBILITY_READY]";
        private const string CodeDescriptorPath =
            "Assets/Game/Content/CodePackage/manifest/code-package.json";
        private const string SbpRoot = "Bundles/Stage3/SBP";

        public static void ValidateForCli()
        {
            var profileId = ReadCommandLineValue("-tgfBuildProfile", "development-windows");
            var expectedVersion = ReadCommandLineValue(
                "-stage3PackageVersion",
                Environment.GetEnvironmentVariable("TGF_RESOURCE_VERSION"));
            var definition = FrameworkBuildProfileCatalog.GetRequired(profileId);
            var report = ValidatePreparedContent(definition, expectedVersion);
            WriteReport(report);
            Debug.Log(
                $"{ReadyMarker} profile={definition.ProfileId} version={report.packageVersion} packages={report.packageCount}。" );
        }

        public static FrameworkCompatibilityReport ValidatePreparedContent(
            FrameworkBuildDefinition definition,
            string expectedVersion)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (string.IsNullOrWhiteSpace(expectedVersion))
            {
                throw new BuildFailedException("发布相容校验要求明确的资源/代码包版本。");
            }

            expectedVersion = expectedVersion.Trim();
            var manifest = FrameworkBuildManifestGenerator.ReadAndValidate();
            var codeDescriptor = ReadCodeDescriptor();
            ValidateVersionCombination(definition, expectedVersion, manifest, codeDescriptor);

            var packageRoot = Path.GetFullPath(Path.Combine(
                SbpRoot,
                GetSbpTargetDirectory(definition.Target)));
            var packageHashes = new List<FrameworkPackageCompatibilityRecord>();
            foreach (var packageId in ResourcePackageCatalog.OrderedIds)
            {
                var packageName = ResourcePackageCatalog.GetPackageName(packageId);
                var versionRoot = Path.Combine(packageRoot, packageName, expectedVersion);
                packageHashes.Add(ValidatePackageOutput(packageName, expectedVersion, versionRoot));
            }

            return new FrameworkCompatibilityReport
            {
                schemaVersion = 2,
                profileId = definition.ProfileId,
                target = definition.Target.ToString(),
                packageVersion = expectedVersion,
                appVersion = manifest.appVersion,
                configVersion = manifest.configVersion,
                protocolVersion = manifest.protocolVersion,
                manifestSha256 = manifest.manifestSha256,
                packageCount = packageHashes.Count,
                packages = packageHashes.ToArray(),
            };
        }

        public static void ValidateVersionCombination(
            FrameworkBuildDefinition definition,
            string expectedVersion,
            BuildManifestDocument manifest,
            CodePackageDescriptor codeDescriptor)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            if (manifest == null)
            {
                throw new ArgumentNullException(nameof(manifest));
            }

            CodePackageValidator.ValidateShape(codeDescriptor);
            var mismatches = new List<string>();
            try
            {
                RuntimeBuildManifestLoader.ValidateManifest(manifest);
            }
            catch (Exception exception)
            {
                mismatches.Add("BuildManifest 完整性校验失败：" + exception.Message);
            }

            AddMismatch(mismatches, "profileId", definition.ProfileId, manifest.profileId);
            AddMismatch(mismatches, "target", definition.Target.ToString(), manifest.target);
            AddMismatch(
                mismatches,
                "resourceMode",
                definition.ResourceMode.ToString(),
                manifest.resourceMode);
            AddMismatch(
                mismatches,
                "serverEnvironment",
                definition.ServerEnvironment.ToString(),
                manifest.serverEnvironment);
            AddMismatch(mismatches, "logLevel", definition.LogLevel.ToString(), manifest.logLevel);
            AddMismatch(mismatches, "resourceVersion", expectedVersion, manifest.resourceVersion);
            AddMismatch(mismatches, "codeVersion", expectedVersion, manifest.codeVersion);
            AddMismatch(mismatches, "CodePackage.codeVersion", expectedVersion, codeDescriptor.codeVersion);
            AddMismatch(mismatches, "CodePackage.appVersion", manifest.appVersion, codeDescriptor.appVersion);
            AddMismatch(
                mismatches,
                "CodePackage.target",
                GetCodePackageTarget(definition.Target),
                codeDescriptor.target);
            AddMismatch(
                mismatches,
                "CodePackage.unityVersion",
                Application.unityVersion,
                codeDescriptor.unityVersion);
            var hybridPackage = UnityEditor.PackageManager.PackageInfo.FindForAssembly(
                typeof(RuntimeApi).Assembly);
            AddMismatch(
                mismatches,
                "CodePackage.hybridClrVersion",
                hybridPackage?.version ?? string.Empty,
                codeDescriptor.hybridClrVersion);
            AddMismatch(
                mismatches,
                "protocolVersion",
                TgfProtocolFacts.ProtocolVersion.ToString(),
                manifest.protocolVersion.ToString());
            AddMismatch(
                mismatches,
                "protocolManifestSha256",
                TgfProtocolFacts.ManifestSha256,
                manifest.protocolManifestSha256);

            if (manifest.protocolVersion <= 0)
            {
                mismatches.Add("protocolVersion 必须大于 0");
            }

            if (!Sha256Utility.IsValidHex(manifest.configContentSha256)
                || !Sha256Utility.IsValidHex(manifest.protocolManifestSha256)
                || !Sha256Utility.IsValidHex(manifest.manifestSha256))
            {
                mismatches.Add("配置、协议或构建清单摘要不是有效 SHA-256");
            }

            if (mismatches.Count > 0)
            {
                throw new BuildFailedException(
                    "发布版本组合不相容：" + string.Join("；", mismatches) + "。");
            }
        }

        public static FrameworkPackageCompatibilityRecord ValidatePackageOutput(
            string packageName,
            string expectedVersion,
            string versionRoot)
        {
            if (!Directory.Exists(versionRoot))
            {
                throw new DirectoryNotFoundException($"YooAsset 包输出不存在：{versionRoot}。");
            }

            var versionPath = Path.Combine(versionRoot, packageName + ".version");
            if (!File.Exists(versionPath))
            {
                throw new FileNotFoundException($"YooAsset 包缺少版本文件：{versionPath}。", versionPath);
            }

            var actualVersion = File.ReadAllText(versionPath, Encoding.UTF8).Trim();
            if (!string.Equals(actualVersion, expectedVersion, StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    $"YooAsset 包 {packageName} 版本不一致：期望 {expectedVersion}，实际 {actualVersion}。");
            }

            var manifestBytesPath = Path.Combine(
                versionRoot,
                $"{packageName}_{expectedVersion}.bytes");
            var manifestHashPath = Path.Combine(
                versionRoot,
                $"{packageName}_{expectedVersion}.hash");
            var manifestJsonPath = Path.Combine(
                versionRoot,
                $"{packageName}_{expectedVersion}.json");
            foreach (var requiredPath in new[]
                     {
                         manifestBytesPath,
                         manifestHashPath,
                         manifestJsonPath,
                     })
            {
                var info = new FileInfo(requiredPath);
                if (!info.Exists || info.Length <= 0)
                {
                    throw new InvalidDataException($"YooAsset 包清单文件为空或不存在：{requiredPath}。");
                }
            }

            ValidatePackageManifestChecksum(manifestBytesPath, manifestHashPath);
            var manifestProbe = JsonUtility.FromJson<YooAssetManifestProbe>(
                File.ReadAllText(manifestJsonPath, Encoding.UTF8));
            if (manifestProbe == null
                || !string.Equals(manifestProbe.PackageName, packageName, StringComparison.Ordinal)
                || !string.Equals(
                    manifestProbe.PackageVersion,
                    expectedVersion,
                    StringComparison.Ordinal)
                || manifestProbe.BundleList == null
                || manifestProbe.BundleList.Length == 0)
            {
                throw new InvalidDataException(
                    $"YooAsset JSON 清单的包名、版本或 Bundle 列表无效：{manifestJsonPath}。");
            }

            if (!Enum.IsDefined(typeof(EFileNameStyle), manifestProbe.OutputNameStyle))
            {
                throw new InvalidDataException(
                    $"YooAsset JSON 清单包含不受支持的输出命名样式 {manifestProbe.OutputNameStyle}：{manifestJsonPath}。");
            }

            var bundleNames = new HashSet<string>(StringComparer.Ordinal);
            var bundleFileNames = new HashSet<string>(StringComparer.Ordinal);
            var bundleRecords = new List<FrameworkBundleCompatibilityRecord>();
            for (var index = 0; index < manifestProbe.BundleList.Length; index++)
            {
                var bundle = manifestProbe.BundleList[index];
                if (bundle == null
                    || string.IsNullOrWhiteSpace(bundle.BundleName)
                    || string.IsNullOrWhiteSpace(bundle.FileHash)
                    || bundle.FileHash.Length != 32
                    || bundle.FileHash.Any(character => !Uri.IsHexDigit(character))
                    || bundle.FileSize <= 0
                    || !bundleNames.Add(bundle.BundleName))
                {
                    throw new InvalidDataException(
                        $"YooAsset JSON 清单包含空、重复或无效 Bundle：{manifestJsonPath}。");
                }

                var bundleFileName = ResolveBundleFileName(manifestProbe.OutputNameStyle, bundle);
                if (!bundleFileNames.Add(bundleFileName))
                {
                    throw new InvalidDataException(
                        $"YooAsset JSON 清单的多个 Bundle 解析为同一文件 {bundleFileName}：{manifestJsonPath}。");
                }

                var bundlePath = Path.Combine(versionRoot, bundleFileName);
                var bundleInfo = new FileInfo(bundlePath);
                if (!bundleInfo.Exists)
                {
                    throw new FileNotFoundException(
                        $"YooAsset 清单声明的 Bundle 文件不存在：{bundlePath}。",
                        bundlePath);
                }

                if (bundleInfo.Length != bundle.FileSize)
                {
                    throw new InvalidDataException(
                        $"YooAsset Bundle 大小不匹配：{bundlePath}，" +
                        $"清单为 {bundle.FileSize}，实际为 {bundleInfo.Length}。");
                }

                var actualFileHash = HashUtility.FileMD5(bundlePath);
                if (!string.Equals(bundle.FileHash, actualFileHash, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(
                        $"YooAsset Bundle 内容哈希不匹配：{bundlePath}，" +
                        $"清单为 {bundle.FileHash}，实际为 {actualFileHash}。");
                }

                bundleRecords.Add(new FrameworkBundleCompatibilityRecord
                {
                    bundleName = bundle.BundleName,
                    fileName = bundleFileName,
                    declaredFileHash = bundle.FileHash.ToLowerInvariant(),
                    actualFileHash = actualFileHash.ToLowerInvariant(),
                    declaredBytes = bundle.FileSize.ToString(),
                    actualBytes = bundleInfo.Length.ToString(),
                    actualSha256 = Sha256Utility.ComputeFile(bundlePath),
                });
            }

            ValidateNoUnexpectedBundleFiles(
                versionRoot,
                packageName,
                expectedVersion,
                bundleFileNames);

            return new FrameworkPackageCompatibilityRecord
            {
                packageName = packageName,
                packageVersion = actualVersion,
                manifestCrc32 = File.ReadAllText(manifestHashPath, Encoding.UTF8).Trim(),
                manifestBytesSha256 = Sha256Utility.ComputeFile(manifestBytesPath),
                manifestJsonSha256 = Sha256Utility.ComputeFile(manifestJsonPath),
                bundleCount = manifestProbe.BundleList.Length,
                bundles = bundleRecords.ToArray(),
            };
        }

        private static string ResolveBundleFileName(
            int outputNameStyle,
            YooAssetBundleProbe bundle)
        {
            var extension = Path.GetExtension(bundle.BundleName);
            string fileName;
            switch ((EFileNameStyle)outputNameStyle)
            {
                case EFileNameStyle.HashName:
                    fileName = bundle.FileHash + extension;
                    break;
                case EFileNameStyle.BundleName:
                    fileName = bundle.BundleName;
                    break;
                case EFileNameStyle.BundleName_HashName:
                    fileName = string.IsNullOrEmpty(extension)
                        ? bundle.BundleName + "_" + bundle.FileHash
                        : Path.GetFileNameWithoutExtension(bundle.BundleName) +
                          "_" + bundle.FileHash + extension;
                    break;
                default:
                    throw new InvalidDataException($"不受支持的 YooAsset 输出命名样式：{outputNameStyle}。");
            }

            if (string.IsNullOrWhiteSpace(fileName)
                || Path.IsPathRooted(fileName)
                || !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal)
                || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new InvalidDataException(
                    $"YooAsset Bundle 解析出了不安全的文件名：{fileName}。");
            }

            return fileName;
        }

        private static void ValidateNoUnexpectedBundleFiles(
            string versionRoot,
            string packageName,
            string expectedVersion,
            ISet<string> expectedBundleFileNames)
        {
            var auxiliaryFileNames = new HashSet<string>(StringComparer.Ordinal)
            {
                $"{packageName}_{expectedVersion}.bytes",
                $"{packageName}_{expectedVersion}.hash",
                $"{packageName}_{expectedVersion}.json",
                $"{packageName}_{expectedVersion}.report",
                packageName + ".version",
                "buildlogtep.json",
                "link.xml",
            };
            var actualBundleFileNames = Directory.GetFiles(versionRoot, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(fileName => !auxiliaryFileNames.Contains(fileName))
                .ToHashSet(StringComparer.Ordinal);
            var missing = expectedBundleFileNames.Except(actualBundleFileNames, StringComparer.Ordinal).ToArray();
            var unexpected = actualBundleFileNames.Except(expectedBundleFileNames, StringComparer.Ordinal).ToArray();
            if (missing.Length > 0 || unexpected.Length > 0)
            {
                throw new InvalidDataException(
                    $"YooAsset Bundle 文件集合与 JSON 清单不一致：{versionRoot}；" +
                    $"缺失={string.Join(",", missing)}；多余={string.Join(",", unexpected)}。");
            }
        }

        public static void ValidatePackageManifestChecksum(
            string manifestBytesPath,
            string manifestHashPath)
        {
            if (string.IsNullOrWhiteSpace(manifestBytesPath)
                || string.IsNullOrWhiteSpace(manifestHashPath)
                || !File.Exists(manifestBytesPath)
                || !File.Exists(manifestHashPath))
            {
                throw new FileNotFoundException("YooAsset 清单或 CRC32 文件不存在。");
            }

            var declared = File.ReadAllText(manifestHashPath, Encoding.UTF8).Trim();
            var actual = HashUtility.FileCRC32(manifestBytesPath);
            if (string.IsNullOrWhiteSpace(declared)
                || !string.Equals(declared, actual, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(
                    $"YooAsset 二进制清单 CRC32 不匹配：{manifestBytesPath}。");
            }
        }

        private static CodePackageDescriptor ReadCodeDescriptor()
        {
            var path = Path.GetFullPath(CodeDescriptorPath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("CodePackage 版本描述不存在。", path);
            }

            return CodePackageDescriptorSerializer.Deserialize(
                File.ReadAllText(path, Encoding.UTF8));
        }

        private static void WriteReport(FrameworkCompatibilityReport report)
        {
            var reportRoot = Path.GetFullPath("Artifacts/BuildReports");
            Directory.CreateDirectory(reportRoot);
            var reportPath = Path.Combine(
                reportRoot,
                $"release-compatibility-{report.profileId}.json");
            File.WriteAllText(
                reportPath,
                JsonUtility.ToJson(report, true).Replace("\r\n", "\n") + "\n",
                new UTF8Encoding(false));
        }

        private static string GetSbpTargetDirectory(FrameworkBuildTarget target)
        {
            switch (target)
            {
                case FrameworkBuildTarget.Windows64:
                    return "StandaloneWindows64";
                case FrameworkBuildTarget.Android:
                    return "Android";
                case FrameworkBuildTarget.Ios:
                    return "iOS";
                case FrameworkBuildTarget.WebGl:
                    return "WebGL";
                default:
                    throw new ArgumentOutOfRangeException(nameof(target), target, "未知构建目标。");
            }
        }

        private static string GetCodePackageTarget(FrameworkBuildTarget target)
        {
            switch (target)
            {
                case FrameworkBuildTarget.Windows64:
                    return BuildTarget.StandaloneWindows64.ToString();
                case FrameworkBuildTarget.Android:
                    return BuildTarget.Android.ToString();
                case FrameworkBuildTarget.Ios:
                    return BuildTarget.iOS.ToString();
                case FrameworkBuildTarget.WebGl:
                    return BuildTarget.WebGL.ToString();
                default:
                    throw new ArgumentOutOfRangeException(nameof(target), target, "未知构建目标。");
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

            return fallback ?? string.Empty;
        }
    }

    [Serializable]
    public sealed class FrameworkCompatibilityReport
    {
        public int schemaVersion;
        public string profileId = string.Empty;
        public string target = string.Empty;
        public string packageVersion = string.Empty;
        public string appVersion = string.Empty;
        public string configVersion = string.Empty;
        public int protocolVersion;
        public string manifestSha256 = string.Empty;
        public int packageCount;
        public FrameworkPackageCompatibilityRecord[] packages =
            Array.Empty<FrameworkPackageCompatibilityRecord>();
    }

    [Serializable]
    public sealed class FrameworkPackageCompatibilityRecord
    {
        public string packageName = string.Empty;
        public string packageVersion = string.Empty;
        public string manifestCrc32 = string.Empty;
        public string manifestBytesSha256 = string.Empty;
        public string manifestJsonSha256 = string.Empty;
        public int bundleCount;
        public FrameworkBundleCompatibilityRecord[] bundles =
            Array.Empty<FrameworkBundleCompatibilityRecord>();
    }

    [Serializable]
    public sealed class FrameworkBundleCompatibilityRecord
    {
        public string bundleName = string.Empty;
        public string fileName = string.Empty;
        public string declaredFileHash = string.Empty;
        public string actualFileHash = string.Empty;
        public string declaredBytes = string.Empty;
        public string actualBytes = string.Empty;
        public string actualSha256 = string.Empty;
    }

    [Serializable]
    internal sealed class YooAssetManifestProbe
    {
        public string PackageName = string.Empty;
        public string PackageVersion = string.Empty;
        public int OutputNameStyle;
        public YooAssetBundleProbe[] BundleList = Array.Empty<YooAssetBundleProbe>();
    }

    [Serializable]
    internal sealed class YooAssetBundleProbe
    {
        public string BundleName = string.Empty;
        public string FileHash = string.Empty;
        public long FileSize;
    }
}
