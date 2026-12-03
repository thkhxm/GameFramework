using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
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
        public const string LocalizationBuiltInCopyTags = "locale.shared;locale.zh-CN";
        private const string CodeDescriptorPath =
            "Assets/Game/Content/CodePackage/manifest/code-package.json";
        private const string SbpRoot = "Bundles/Stage3/SBP";
        private static StringComparison FileSystemPathComparison =>
            Path.DirectorySeparatorChar == '\\'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

        public static void ValidateForCli()
        {
            var profileId = ReadCommandLineValue("-tgfBuildProfile", "development-windows");
            var expectedVersion = ReadCommandLineValue(
                "-stage3PackageVersion",
                Environment.GetEnvironmentVariable("TGF_RESOURCE_VERSION"));
            var definition = FrameworkBuildProfileCatalog.GetRequired(profileId);
            var report = ValidateForDelivery(definition, expectedVersion);
            WriteReport(report);
            Debug.Log(
                $"{ReadyMarker} profile={definition.ProfileId} version={report.packageVersion} packages={report.packageCount}。" );
        }

        public static FrameworkCompatibilityReport ValidateForDelivery(FrameworkBuildDefinition definition, string version)
        {
            var report = ValidatePreparedContent(definition, version);
            if (definition.ProfileId == DevelopmentHostProfile.Id)
            {
                FrameworkBuildStaticValidator.Validate();
                DevelopmentHostContentSnapshot.Export(Path.GetFullPath(SbpRoot), report);
                var reports = Directory.CreateDirectory(Path.GetFullPath("Artifacts/BuildReports/" + DevelopmentHostProfile.Id));
                File.WriteAllText(Path.Combine(reports.FullName, report.packageVersion + ".json"),
                    JsonUtility.ToJson(report, true).Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));
            }
            return report;
        }

        public static FrameworkCompatibilityReport ValidatePreparedContent(
            FrameworkBuildDefinition definition,
            string expectedVersion)
        {
            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            expectedVersion = RequireSafePackageVersion(expectedVersion);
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
                var packageDirectory = Path.GetFullPath(Path.Combine(packageRoot, packageName));
                var versionRoot = Path.GetFullPath(Path.Combine(
                    packageDirectory,
                    expectedVersion));
                if (!versionRoot.StartsWith(
                        packageDirectory + Path.DirectorySeparatorChar,
                        FileSystemPathComparison))
                {
                    throw new BuildFailedException(
                        $"YooAsset 包版本目录越出包边界：{versionRoot}。");
                }

                var packageRecord = ValidatePackageOutput(
                    packageName,
                    expectedVersion,
                    versionRoot);
                ValidateBuiltInPackageClosure(packageId, expectedVersion, packageRecord);
                packageHashes.Add(packageRecord);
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
            var requestedSourceRevision = Environment.GetEnvironmentVariable(
                "TGF_SOURCE_REVISION");
            if (!string.IsNullOrWhiteSpace(requestedSourceRevision))
            {
                AddMismatch(
                    mismatches,
                    "sourceRevision",
                    requestedSourceRevision.Trim(),
                    manifest.sourceRevision);
            }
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
                TgfCompiledProtocol.Current.ProtocolVersion.ToString(),
                manifest.protocolVersion.ToString());
            AddMismatch(
                mismatches,
                "protocolManifestSha256",
                TgfCompiledProtocol.Current.ManifestSha256,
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

        /// <summary>
        /// 在 YooAsset 执行清理或写入前，确认包输出与内置包目录位于项目可信根内，
        /// 且所有既有目录、文件都不经过符号链接、目录联接或其他重解析点。
        /// </summary>
        public static void PreparePackageBuildWriteBoundary(
            ResourcePackageId id,
            BuildTarget target,
            string expectedVersion,
            string buildOutputRoot,
            string builtInFileRoot,
            bool prepareBuiltInRoot)
        {
            if (target == BuildTarget.NoTarget)
            {
                throw new BuildFailedException("YooAsset 写入边界要求明确构建目标。");
            }

            RequireSafePackageVersion(expectedVersion);
            if (string.IsNullOrWhiteSpace(buildOutputRoot))
            {
                throw new BuildFailedException("YooAsset 写入边界要求明确构建输出根目录。");
            }

            var projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var packageName = ResourcePackageCatalog.GetPackageName(id);
            var packageRoot = Path.Combine(
                Path.GetFullPath(buildOutputRoot),
                target.ToString(),
                packageName);
            PrepareTrustedDirectoryForWriteAtPath(
                projectRoot,
                packageRoot,
                $"YooAsset 输出包 {packageName}");

            if (!prepareBuiltInRoot)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(builtInFileRoot))
            {
                throw new BuildFailedException("YooAsset 内置包写入边界要求明确根目录。");
            }

            PrepareTrustedDirectoryForWriteAtPath(
                projectRoot,
                Path.Combine(Path.GetFullPath(builtInFileRoot), packageName),
                $"YooAsset 内置包 {packageName}");
        }

        public static FrameworkPackageCompatibilityRecord ValidatePackageOutput(
            string packageName,
            string expectedVersion,
            string versionRoot)
        {
            if (string.IsNullOrWhiteSpace(versionRoot))
            {
                throw new BuildFailedException("YooAsset 包输出校验要求明确版本目录。");
            }

            versionRoot = Path.GetFullPath(versionRoot);
            ValidateTrustedDirectoryBeforeRead(
                Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                versionRoot,
                $"YooAsset 包 {packageName}");
            return ValidatePackageOutputAtPath(packageName, expectedVersion, versionRoot);
        }

        /// <summary>
        /// 隔离测试可在临时目录复用完整包语义校验；生产入口必须调用公开方法并验证项目边界。
        /// </summary>
        internal static FrameworkPackageCompatibilityRecord ValidatePackageOutputAtPathForTesting(
            string packageName,
            string expectedVersion,
            string versionRoot)
        {
            return ValidatePackageOutputAtPath(packageName, expectedVersion, versionRoot);
        }

        private static FrameworkPackageCompatibilityRecord ValidatePackageOutputAtPath(
            string packageName,
            string expectedVersion,
            string versionRoot)
        {
            expectedVersion = RequireSafePackageVersion(expectedVersion);
            versionRoot = Path.GetFullPath(versionRoot);
            if (!Directory.Exists(versionRoot))
            {
                throw new DirectoryNotFoundException($"YooAsset 包输出不存在：{versionRoot}。");
            }

            var versionPath = Path.Combine(versionRoot, packageName + ".version");
            if (!File.Exists(versionPath))
            {
                throw new FileNotFoundException($"YooAsset 包缺少版本文件：{versionPath}。", versionPath);
            }

            var actualVersion = ReadStrictAsciiText(versionPath, "YooAsset 包版本文件");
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
            var manifestJson = File.ReadAllText(manifestJsonPath, Encoding.UTF8);
            ValidatePackageManifestBinarySemantics(
                manifestBytesPath,
                manifestJson,
                packageName,
                expectedVersion);
            var manifestProbe = JsonUtility.FromJson<YooAssetManifestProbe>(manifestJson);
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
                    tags = (bundle.Tags ?? Array.Empty<string>())
                        .Where(tag => !string.IsNullOrWhiteSpace(tag))
                        .Select(tag => tag.Trim())
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(tag => tag, StringComparer.Ordinal)
                        .ToArray(),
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
                manifestCrc32 = ReadStrictAsciiText(
                    manifestHashPath,
                    "YooAsset 包清单 CRC32 文件"),
                manifestBytesSha256 = Sha256Utility.ComputeFile(manifestBytesPath),
                manifestJsonSha256 = Sha256Utility.ComputeFile(manifestJsonPath),
                bundleCount = manifestProbe.BundleList.Length,
                bundles = bundleRecords.ToArray(),
            };
        }

        private static void ValidatePackageManifestBinarySemantics(
            string manifestBytesPath,
            string manifestJson,
            string packageName,
            string expectedVersion)
        {
            try
            {
                var manifestTools = typeof(YooAssets).Assembly.GetType(
                    "YooAsset.ManifestTools",
                    true,
                    false);
                var deserializeJson = manifestTools.GetMethod(
                    "DeserializeFromJson",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(string) },
                    null);
                var deserializeBinary = manifestTools
                    .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                    .SingleOrDefault(method =>
                    {
                        if (!string.Equals(
                                method.Name,
                                "DeserializeFromBinary",
                                StringComparison.Ordinal))
                        {
                            return false;
                        }

                        var parameters = method.GetParameters();
                        return parameters.Length == 2
                            && parameters[0].ParameterType == typeof(byte[])
                            && string.Equals(
                                parameters[1].ParameterType.FullName,
                                "YooAsset.IManifestRestoreServices",
                                StringComparison.Ordinal);
                    });
                if (deserializeJson == null || deserializeBinary == null)
                {
                    throw new MissingMethodException(
                        manifestTools.FullName,
                        "DeserializeFromJson/DeserializeFromBinary");
                }

                var jsonManifest = deserializeJson.Invoke(null, new object[] { manifestJson });
                var binaryManifest = deserializeBinary.Invoke(
                    null,
                    new object[] { File.ReadAllBytes(manifestBytesPath), null });
                if (jsonManifest == null || binaryManifest == null)
                {
                    throw new InvalidDataException("YooAsset JSON 或二进制清单反序列化结果为空。");
                }

                var jsonCanonical = JsonUtility.ToJson(jsonManifest, false);
                var binaryCanonical = JsonUtility.ToJson(binaryManifest, false);
                if (!string.Equals(jsonCanonical, binaryCanonical, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"YooAsset 包 {packageName}@{expectedVersion} 的 JSON 与二进制清单运行时语义不一致："
                        + "包身份、输出样式、资源映射、Bundle 元数据、标签或依赖发生漂移。");
                }
            }
            catch (TargetInvocationException exception)
            {
                throw new InvalidDataException(
                    $"YooAsset 包 {packageName}@{expectedVersion} 的二进制清单反序列化失败："
                    + manifestBytesPath + "。",
                    exception.InnerException ?? exception);
            }
            catch (Exception exception) when (!(exception is InvalidDataException))
            {
                throw new InvalidDataException(
                    $"无法比对 YooAsset 包 {packageName}@{expectedVersion} 的 JSON 与二进制清单："
                    + manifestBytesPath + "。",
                    exception);
            }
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
            var unexpectedDirectories = Directory
                .GetDirectories(versionRoot, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedDirectories.Length > 0)
            {
                throw new InvalidDataException(
                    $"YooAsset SBP 版本目录必须是严格平面文件集，禁止子目录：{versionRoot}；" +
                    $"目录={string.Join(",", unexpectedDirectories)}。");
            }

            var reparseEntries = Directory
                .EnumerateFileSystemEntries(versionRoot, "*", SearchOption.TopDirectoryOnly)
                .Where(path =>
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (reparseEntries.Length > 0)
            {
                throw new InvalidDataException(
                    $"YooAsset SBP 版本目录包含符号链接或重解析点：{versionRoot}；" +
                    $"条目={string.Join(",", reparseEntries)}。");
            }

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

        /// <summary>
        /// 校验内置目录、JSON/二进制 Catalog 与本轮 SBP 包严格闭合。
        /// Player 构建前会再次调用，因此预制内容路径也不能绕过本门禁。
        /// </summary>
        public static void ValidateBuiltInPackageClosure(
            ResourcePackageId id,
            string expectedVersion,
            FrameworkPackageCompatibilityRecord packageOutput = null)
        {
            expectedVersion = RequireSafePackageVersion(expectedVersion);
            var packageName = ResourcePackageCatalog.GetPackageName(id);
            var packageRoot = Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "StreamingAssets",
                "yoo",
                packageName));
            ValidateTrustedDirectoryBeforeRead(
                Path.GetFullPath(Path.Combine(Application.dataPath, "..")),
                packageRoot,
                $"内置包 {packageName}");
            ValidateBuiltInPackageClosureAtPath(
                id,
                expectedVersion,
                packageRoot,
                packageOutput);
        }

        /// <summary>
        /// 在指定目录执行内置包闭包校验，供构建门禁和隔离测试共用同一套规则。
        /// </summary>
        internal static void ValidateBuiltInPackageClosureAtPath(
            ResourcePackageId id,
            string expectedVersion,
            string packageRoot,
            FrameworkPackageCompatibilityRecord packageOutput = null)
        {
            if (string.IsNullOrWhiteSpace(packageRoot))
            {
                throw new BuildFailedException("内置包闭包校验要求明确目录。");
            }

            expectedVersion = RequireSafePackageVersion(expectedVersion);
            var packageName = ResourcePackageCatalog.GetPackageName(id);
            packageRoot = Path.GetFullPath(packageRoot);
            if (!Directory.Exists(packageRoot))
            {
                throw new BuildFailedException($"内置包目录不存在：{packageRoot}。");
            }

            ValidateBuiltInPathBoundaryBeforeRead(packageRoot);

            var catalogJsonPath = Path.Combine(packageRoot, "BuildinCatalog.json");
            var catalogBinaryPath = Path.Combine(packageRoot, "BuildinCatalog.bytes");
            if (!File.Exists(catalogJsonPath) || !File.Exists(catalogBinaryPath)
                || new FileInfo(catalogBinaryPath).Length <= 0)
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 缺少有效的 BuildinCatalog JSON 或二进制文件。");
            }

            var jsonCatalog = JsonUtility.FromJson<BuiltInCatalogProbe>(
                File.ReadAllText(catalogJsonPath, Encoding.UTF8));
            var binaryCatalog = DeserializeBuiltInCatalogBinary(catalogBinaryPath);
            ValidateCatalogIdentity(jsonCatalog, packageName, expectedVersion, "JSON");
            ValidateCatalogIdentity(binaryCatalog, packageName, expectedVersion, "二进制");
            if (!string.Equals(
                    jsonCatalog.FileVersion,
                    binaryCatalog.FileVersion,
                    StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 JSON 与二进制 BuildinCatalog 文件版本不一致。");
            }

            var jsonSignatures = GetCatalogWrapperSignatures(jsonCatalog, packageName, "JSON");
            var binarySignatures = GetCatalogWrapperSignatures(
                binaryCatalog,
                packageName,
                "二进制");
            if (!jsonSignatures.SequenceEqual(binarySignatures, StringComparer.Ordinal))
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 JSON 与二进制 BuildinCatalog wrapper 不一致。");
            }

            var wrapperNames = jsonCatalog.Wrappers
                .Select(wrapper => wrapper.FileName)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            var actualBundleNames = Directory.GetFiles(
                    packageRoot,
                    "*.bundle",
                    SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            if (!wrapperNames.SequenceEqual(actualBundleNames, StringComparer.Ordinal))
            {
                var missing = wrapperNames.Except(actualBundleNames, StringComparer.Ordinal);
                var stale = actualBundleNames.Except(wrapperNames, StringComparer.Ordinal);
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 bundle 与 BuildinCatalog 不闭合；缺失："
                    + $"{string.Join(", ", missing)}；残留：{string.Join(", ", stale)}。");
            }

            foreach (var wrapper in jsonCatalog.Wrappers)
            {
                var bundlePath = Path.Combine(packageRoot, wrapper.FileName);
                if (new FileInfo(bundlePath).Length <= 0)
                {
                    throw new BuildFailedException($"内置包 bundle 为空：{bundlePath}。");
                }
            }

            if (packageOutput != null)
            {
                ValidateBuiltInBundlesAgainstPackageOutput(
                    id,
                    packageName,
                    expectedVersion,
                    packageRoot,
                    jsonCatalog,
                    jsonSignatures,
                    packageOutput);
            }

            var manifestBytesName = $"{packageName}_{expectedVersion}.bytes";
            var manifestHashName = $"{packageName}_{expectedVersion}.hash";
            ValidateSingleBuiltInVersionFile(
                packageRoot,
                packageName,
                ".bytes",
                manifestBytesName);
            ValidateSingleBuiltInVersionFile(
                packageRoot,
                packageName,
                ".hash",
                manifestHashName);

            var manifestBytesPath = Path.Combine(packageRoot, manifestBytesName);
            var manifestHashPath = Path.Combine(packageRoot, manifestHashName);
            ValidatePackageManifestChecksum(manifestBytesPath, manifestHashPath);
            if (packageOutput != null
                && (!string.Equals(
                        Sha256Utility.ComputeFile(manifestBytesPath),
                        packageOutput.manifestBytesSha256,
                        StringComparison.OrdinalIgnoreCase)
                    || !string.Equals(
                        ReadStrictAsciiText(
                            manifestHashPath,
                            "YooAsset 内置包清单 CRC32 文件"),
                        packageOutput.manifestCrc32,
                        StringComparison.Ordinal)))
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的二进制清单内容与本轮 SBP 输出不一致。");
            }

            var versionPath = Path.Combine(packageRoot, $"{packageName}.version");
            var actualVersion = File.Exists(versionPath)
                ? ReadStrictAsciiText(versionPath, "YooAsset 内置包版本文件")
                : string.Empty;
            if (!string.Equals(actualVersion, expectedVersion, StringComparison.Ordinal))
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的版本文件与本次构建版本不一致："
                    + $"{actualVersion} != {expectedVersion}。");
            }

            ValidateStrictBuiltInDirectoryLayout(
                packageRoot,
                wrapperNames,
                manifestBytesName,
                manifestHashName,
                packageName + ".version");
        }

        private static void ValidateBuiltInBundlesAgainstPackageOutput(
            ResourcePackageId id,
            string packageName,
            string expectedVersion,
            string packageRoot,
            BuiltInCatalogProbe catalog,
            IReadOnlyList<string> catalogSignatures,
            FrameworkPackageCompatibilityRecord packageOutput)
        {
            if (!string.Equals(packageOutput.packageName, packageName, StringComparison.Ordinal)
                || !string.Equals(
                    packageOutput.packageVersion,
                    expectedVersion,
                    StringComparison.Ordinal)
                || packageOutput.bundles == null
                || packageOutput.bundleCount != packageOutput.bundles.Length
                || packageOutput.bundles.Length == 0)
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 对应的本轮 SBP 相容记录无效。");
            }

            var outputBySignature = new Dictionary<string, FrameworkBundleCompatibilityRecord>(
                StringComparer.Ordinal);
            for (var index = 0; index < packageOutput.bundles.Length; index++)
            {
                var bundle = packageOutput.bundles[index];
                var signature = (bundle?.declaredFileHash ?? string.Empty)
                    + "\0"
                    + (bundle?.fileName ?? string.Empty);
                if (bundle == null
                    || string.IsNullOrWhiteSpace(bundle.declaredFileHash)
                    || string.IsNullOrWhiteSpace(bundle.fileName)
                    || !outputBySignature.TryAdd(signature, bundle))
                {
                    throw new BuildFailedException(
                        $"内置包 {packageName} 对应的本轮 SBP bundle 记录为空或重复。");
                }
            }

            IEnumerable<FrameworkBundleCompatibilityRecord> expectedBundles =
                packageOutput.bundles;
            if (id == ResourcePackageId.Localization)
            {
                var selectedTags = LocalizationBuiltInCopyTags
                    .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .ToHashSet(StringComparer.Ordinal);
                expectedBundles = packageOutput.bundles.Where(bundle =>
                    (bundle.tags ?? Array.Empty<string>()).Any(selectedTags.Contains));
            }

            var expectedSignatures = expectedBundles
                .Select(bundle => bundle.declaredFileHash + "\0" + bundle.fileName)
                .OrderBy(signature => signature, StringComparer.Ordinal)
                .ToArray();
            if (!expectedSignatures.SequenceEqual(catalogSignatures, StringComparer.Ordinal))
            {
                var missing = expectedSignatures.Except(catalogSignatures, StringComparer.Ordinal);
                var unexpected = catalogSignatures.Except(expectedSignatures, StringComparer.Ordinal);
                throw new BuildFailedException(
                    $"内置包 {packageName} 未按本轮复制规则完整复制 SBP bundle；"
                    + $"缺失：{string.Join(", ", missing)}；"
                    + $"多余：{string.Join(", ", unexpected)}。");
            }

            for (var index = 0; index < catalog.Wrappers.Length; index++)
            {
                var wrapper = catalog.Wrappers[index];
                var signature = wrapper.BundleGUID + "\0" + wrapper.FileName;
                ValidateBuiltInBundleIntegrity(
                    packageName,
                    Path.Combine(packageRoot, wrapper.FileName),
                    wrapper,
                    outputBySignature[signature]);
            }
        }

        private static void ValidateBuiltInBundleIntegrity(
            string packageName,
            string bundlePath,
            BuiltInCatalogWrapperProbe wrapper,
            FrameworkBundleCompatibilityRecord packageOutput)
        {
            if (!long.TryParse(
                    packageOutput.actualBytes,
                    NumberStyles.None,
                    CultureInfo.InvariantCulture,
                    out var expectedBytes)
                || expectedBytes <= 0
                || !Sha256Utility.IsValidHex(packageOutput.actualSha256))
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 SBP bundle 完整性记录无效：{packageOutput.fileName}。");
            }

            var info = new FileInfo(bundlePath);
            var actualMd5 = HashUtility.FileMD5(bundlePath);
            var actualSha256 = Sha256Utility.ComputeFile(bundlePath);
            if (info.Length != expectedBytes
                || !string.Equals(actualMd5, wrapper.BundleGUID, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    actualMd5,
                    packageOutput.actualFileHash,
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    actualSha256,
                    packageOutput.actualSha256,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 bundle 内容与本轮 SBP 输出不一致：{bundlePath}。");
            }
        }

        private static void ValidateCatalogIdentity(
            BuiltInCatalogProbe catalog,
            string packageName,
            string expectedVersion,
            string format)
        {
            if (catalog == null
                || string.IsNullOrWhiteSpace(catalog.FileVersion)
                || !string.Equals(catalog.PackageName, packageName, StringComparison.Ordinal)
                || !string.Equals(catalog.PackageVersion, expectedVersion, StringComparison.Ordinal)
                || catalog.Wrappers == null
                || catalog.Wrappers.Length == 0)
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 {format} BuildinCatalog 身份或 wrapper 集合无效。");
            }
        }

        private static string[] GetCatalogWrapperSignatures(
            BuiltInCatalogProbe catalog,
            string packageName,
            string format)
        {
            var signatures = catalog.Wrappers
                .Select(wrapper =>
                    (wrapper?.BundleGUID ?? string.Empty)
                    + "\0"
                    + (wrapper?.FileName ?? string.Empty))
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            var bundleGuids = catalog.Wrappers
                .Select(wrapper => wrapper?.BundleGUID ?? string.Empty)
                .ToArray();
            var fileNames = catalog.Wrappers
                .Select(wrapper => wrapper?.FileName ?? string.Empty)
                .ToArray();
            if (catalog.Wrappers.Any(wrapper => wrapper == null
                    || string.IsNullOrWhiteSpace(wrapper.BundleGUID)
                    || string.IsNullOrWhiteSpace(wrapper.FileName))
                || bundleGuids.Distinct(StringComparer.Ordinal).Count() != bundleGuids.Length
                || fileNames.Distinct(StringComparer.Ordinal).Count() != fileNames.Length)
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 的 {format} BuildinCatalog 包含空值、重复 GUID 或重复文件名。");
            }

            return signatures;
        }

        private static BuiltInCatalogProbe DeserializeBuiltInCatalogBinary(string path)
        {
            try
            {
                var catalogTools = typeof(YooAssets).Assembly.GetType(
                    "YooAsset.CatalogTools",
                    true,
                    false);
                var deserialize = catalogTools.GetMethod(
                    "DeserializeFromBinary",
                    BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    new[] { typeof(byte[]) },
                    null);
                if (deserialize == null)
                {
                    throw new MissingMethodException(
                        catalogTools.FullName,
                        "DeserializeFromBinary(byte[])");
                }

                var rawCatalog = deserialize.Invoke(null, new object[] { File.ReadAllBytes(path) });
                var wrappers = ReadRequiredField(rawCatalog, "Wrappers") as IEnumerable;
                if (wrappers == null)
                {
                    throw new InvalidDataException("YooAsset 二进制 Catalog 缺少 wrapper 集合。");
                }

                var wrapperProbes = new List<BuiltInCatalogWrapperProbe>();
                foreach (var wrapper in wrappers)
                {
                    wrapperProbes.Add(new BuiltInCatalogWrapperProbe
                    {
                        BundleGUID = ReadRequiredField(wrapper, "BundleGUID") as string,
                        FileName = ReadRequiredField(wrapper, "FileName") as string,
                    });
                }

                return new BuiltInCatalogProbe
                {
                    FileVersion = ReadRequiredField(rawCatalog, "FileVersion") as string,
                    PackageName = ReadRequiredField(rawCatalog, "PackageName") as string,
                    PackageVersion = ReadRequiredField(rawCatalog, "PackageVersion") as string,
                    Wrappers = wrapperProbes.ToArray(),
                };
            }
            catch (TargetInvocationException exception)
            {
                throw new InvalidDataException(
                    $"YooAsset 二进制 BuildinCatalog 反序列化失败：{path}。",
                    exception.InnerException ?? exception);
            }
            catch (Exception exception) when (!(exception is InvalidDataException))
            {
                throw new InvalidDataException(
                    $"无法读取 YooAsset 二进制 BuildinCatalog：{path}。",
                    exception);
            }
        }

        private static object ReadRequiredField(object instance, string fieldName)
        {
            if (instance == null)
            {
                throw new InvalidDataException($"YooAsset Catalog 字段宿主为空：{fieldName}。");
            }

            var field = instance.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null)
            {
                throw new MissingFieldException(instance.GetType().FullName, fieldName);
            }

            return field.GetValue(instance);
        }

        private static void ValidateSingleBuiltInVersionFile(
            string packageRoot,
            string packageName,
            string extension,
            string expectedName)
        {
            var actualNames = Directory.GetFiles(packageRoot, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(name => name.StartsWith(packageName + "_", StringComparison.Ordinal)
                    && name.EndsWith(extension, StringComparison.Ordinal))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            var expectedPath = Path.Combine(packageRoot, expectedName);
            if (actualNames.Length != 1
                || !string.Equals(actualNames[0], expectedName, StringComparison.Ordinal)
                || !File.Exists(expectedPath)
                || new FileInfo(expectedPath).Length <= 0)
            {
                throw new BuildFailedException(
                    $"内置包 {packageName} 存在非本次版本或空的 {extension} 文件："
                    + $"{string.Join(", ", actualNames)}；期望：{expectedName}。");
            }
        }

        private static void ValidateStrictBuiltInDirectoryLayout(
            string packageRoot,
            IEnumerable<string> bundleNames,
            params string[] requiredNames)
        {
            var allowedNames = new HashSet<string>(bundleNames, StringComparer.Ordinal)
            {
                "BuildinCatalog.json",
                "BuildinCatalog.bytes",
            };
            allowedNames.UnionWith(requiredNames);

            var unexpectedFiles = new List<string>();
            foreach (var path in Directory.GetFiles(packageRoot, "*", SearchOption.TopDirectoryOnly))
            {
                var info = new FileInfo(path);
                var name = info.Name;
                var allowed = allowedNames.Contains(name)
                    || (name.EndsWith(".meta", StringComparison.Ordinal)
                        && allowedNames.Contains(name.Substring(0, name.Length - 5)));
                if (!allowed || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    unexpectedFiles.Add(name);
                }
            }

            var unexpectedDirectories = Directory
                .GetDirectories(packageRoot, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            if (unexpectedFiles.Count > 0 || unexpectedDirectories.Length > 0)
            {
                unexpectedFiles.Sort(StringComparer.Ordinal);
                throw new BuildFailedException(
                    $"内置包目录包含闭包之外的文件、重解析点或子目录：{packageRoot}；"
                    + $"文件={string.Join(", ", unexpectedFiles)}；"
                    + $"目录={string.Join(", ", unexpectedDirectories)}。");
            }
        }

        private static void ValidateBuiltInPathBoundaryBeforeRead(string packageRoot)
        {
            var rootInfo = new DirectoryInfo(packageRoot);
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new BuildFailedException(
                    $"内置包目录不能是符号链接或重解析点：{packageRoot}。");
            }

            foreach (var path in Directory.EnumerateFileSystemEntries(
                         packageRoot,
                         "*",
                         SearchOption.TopDirectoryOnly))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new BuildFailedException(
                        $"内置包目录包含符号链接或重解析点，拒绝读取：{path}。");
                }
            }
        }

        private static void ValidateTrustedDirectoryBeforeRead(
            string trustedRoot,
            string targetDirectory,
            string description)
        {
            NormalizeAndValidateTrustedBoundary(
                ref trustedRoot,
                ref targetDirectory,
                description);

            if (!Directory.Exists(targetDirectory))
            {
                throw new BuildFailedException($"{description} 目录不存在：{targetDirectory}。");
            }

            var segments = GetTrustedRelativeSegments(trustedRoot, targetDirectory);
            var current = trustedRoot;
            for (var index = 0; index < segments.Length; index++)
            {
                current = Path.Combine(current, segments[index]);
                var attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.Directory) == 0
                    || (attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new BuildFailedException(
                        $"{description} 路径包含非目录或重解析点，拒绝读取：{current}。");
                }
            }

            ValidateNoReparsePointsRecursively(targetDirectory, description, "读取");
        }

        /// <summary>
        /// 在可信根内逐段创建目标目录，并在任何清理或覆盖发生前拒绝既有重解析点。
        /// </summary>
        internal static void PrepareTrustedDirectoryForWriteAtPath(
            string trustedRoot,
            string targetDirectory,
            string description)
        {
            NormalizeAndValidateTrustedBoundary(
                ref trustedRoot,
                ref targetDirectory,
                description);

            var segments = GetTrustedRelativeSegments(trustedRoot, targetDirectory);
            var current = trustedRoot;
            for (var index = 0; index < segments.Length; index++)
            {
                var segment = segments[index];
                var next = Path.Combine(current, segment);
                var existingEntry = Directory
                    .EnumerateFileSystemEntries(current, "*", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(path => string.Equals(
                        Path.GetFileName(path),
                        segment,
                        FileSystemPathComparison));
                if (existingEntry == null)
                {
                    Directory.CreateDirectory(next);
                }
                else
                {
                    next = existingEntry;
                }

                var attributes = File.GetAttributes(next);
                if ((attributes & FileAttributes.Directory) == 0
                    || (attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new BuildFailedException(
                        $"{description} 路径包含非目录或重解析点，拒绝写入：{next}。");
                }

                current = next;
            }

            ValidateNoReparsePointsRecursively(targetDirectory, description, "写入");
        }

        private static void NormalizeAndValidateTrustedBoundary(
            ref string trustedRoot,
            ref string targetDirectory,
            string description)
        {
            if (string.IsNullOrWhiteSpace(trustedRoot)
                || string.IsNullOrWhiteSpace(targetDirectory))
            {
                throw new BuildFailedException($"{description} 缺少可信根或目标目录。");
            }

            trustedRoot = NormalizeDirectoryPath(trustedRoot);
            targetDirectory = NormalizeDirectoryPath(targetDirectory);
            if (!Directory.Exists(trustedRoot))
            {
                throw new BuildFailedException($"{description} 可信根不存在：{trustedRoot}。");
            }

            var trustedAttributes = File.GetAttributes(trustedRoot);
            if ((trustedAttributes & FileAttributes.Directory) == 0
                || (trustedAttributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new BuildFailedException(
                    $"{description} 可信根不能是非目录或重解析点：{trustedRoot}。");
            }

            if (string.Equals(targetDirectory, trustedRoot, FileSystemPathComparison)
                || !targetDirectory.StartsWith(
                    trustedRoot + Path.DirectorySeparatorChar,
                    FileSystemPathComparison))
            {
                throw new BuildFailedException(
                    $"{description} 目录越出可信项目根：{targetDirectory}。");
            }
        }

        private static string[] GetTrustedRelativeSegments(
            string trustedRoot,
            string targetDirectory)
        {
            return targetDirectory.Substring(trustedRoot.Length)
                .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Split(
                    new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
                    StringSplitOptions.RemoveEmptyEntries);
        }

        private static string NormalizeDirectoryPath(string path)
        {
            var fullPath = Path.GetFullPath(path);
            var volumeRoot = Path.GetPathRoot(fullPath) ?? string.Empty;
            while (fullPath.Length > volumeRoot.Length
                && (fullPath[fullPath.Length - 1] == Path.DirectorySeparatorChar
                    || fullPath[fullPath.Length - 1] == Path.AltDirectorySeparatorChar))
            {
                fullPath = fullPath.Substring(0, fullPath.Length - 1);
            }

            return fullPath;
        }

        private static void ValidateNoReparsePointsRecursively(
            string targetDirectory,
            string description,
            string operation)
        {
            var pending = new Stack<string>();
            pending.Push(targetDirectory);
            while (pending.Count > 0)
            {
                var directory = pending.Pop();
                foreach (var path in Directory.EnumerateFileSystemEntries(
                             directory,
                             "*",
                             SearchOption.TopDirectoryOnly))
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        throw new BuildFailedException(
                            $"{description} 包含符号链接或重解析点，拒绝{operation}：{path}。");
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        pending.Push(path);
                    }
                }
            }
        }

        /// <summary>
        /// 包版本同时参与输出路径和文件名，必须是单一、可移植且无路径语义的安全段。
        /// </summary>
        public static string RequireSafePackageVersion(string value)
        {
            try
            {
                return ResourcePackageVersionContract.RequireSafe(value, nameof(value));
            }
            catch (ArgumentException exception)
            {
                throw new BuildFailedException(exception.Message);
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

            var declared = ReadStrictAsciiText(
                manifestHashPath,
                "YooAsset 包清单 CRC32 文件");
            var actual = HashUtility.FileCRC32(manifestBytesPath);
            if (string.IsNullOrWhiteSpace(declared)
                || !string.Equals(declared, actual, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"YooAsset 二进制清单 CRC32 不匹配：{manifestBytesPath}。");
            }
        }

        private static string ReadStrictAsciiText(string path, string description)
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0 || bytes.Any(value => value > 0x7f))
            {
                throw new InvalidDataException(
                    $"{description} 必须是非空、无 BOM 的 ASCII 原文：{path}。");
            }

            return Encoding.ASCII.GetString(bytes);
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
        public string[] tags = Array.Empty<string>();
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
        public string[] Tags = Array.Empty<string>();
    }

    [Serializable]
    internal sealed class BuiltInCatalogProbe
    {
        public string FileVersion = string.Empty;
        public string PackageName = string.Empty;
        public string PackageVersion = string.Empty;
        public BuiltInCatalogWrapperProbe[] Wrappers =
            Array.Empty<BuiltInCatalogWrapperProbe>();
    }

    [Serializable]
    internal sealed class BuiltInCatalogWrapperProbe
    {
        public string BundleGUID = string.Empty;
        public string FileName = string.Empty;
    }
}
