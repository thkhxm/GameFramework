using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Editor.Build;
using TGF.Game.Network.Contracts;
using TGF.Game.Resource;
using TGF.Game.SDK.Composition;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using YooAsset;

namespace TGF.Game.Tests.EditMode.Stage9
{
    /// <summary>
    /// 验证七个构建入口、默认关闭的 Entities 开关与版本清单摘要。
    /// </summary>
    public sealed class FrameworkBuildProfileTests
    {
        [Test]
        public void 开发Host候选应按包名托管且同一版本不得替换已发布字节()
        {
            var fixture = CreateYooAssetPackageFixture("test-host-" + Guid.NewGuid().ToString("N"));
            var snapshot = Path.GetFullPath(Path.Combine("Artifacts", "DevelopmentHost", fixture.Version));
            try
            {
                var package = FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                    fixture.PackageName, fixture.Version, fixture.Root);
                var sbpRoot = Path.Combine(fixture.Root, "SBP");
                var source = Directory.CreateDirectory(Path.Combine(
                    sbpRoot, "StandaloneWindows64", fixture.PackageName, fixture.Version));
                foreach (var file in Directory.GetFiles(fixture.Root))
                {
                    File.Copy(file, Path.Combine(source.FullName, Path.GetFileName(file)));
                }
                var report = new FrameworkCompatibilityReport
                {
                    packageVersion = fixture.Version,
                    packages = new[] { package },
                };
                DevelopmentHostContentSnapshot.Export(sbpRoot, report);
                var served = Path.Combine(snapshot, fixture.PackageName, Path.GetFileName(fixture.BundlePath));
                Assert.That(File.ReadAllBytes(served), Is.EqualTo(File.ReadAllBytes(fixture.BundlePath)));
                Assert.DoesNotThrow(() => DevelopmentHostContentSnapshot.Export(sbpRoot, report));
                File.AppendAllText(served, "差异");
                Assert.Throws<IOException>(() => DevelopmentHostContentSnapshot.Export(sbpRoot, report));
            }
            finally
            {
                if (Directory.Exists(snapshot))
                {
                    Directory.Delete(snapshot, true);
                }
                Directory.Delete(fixture.Root, true);
            }
        }

        [TestCase("http://127.0.0.1:8899/content", "ws://[::1]:8082/ws", true)]
        [TestCase("https://localhost/content", "wss://127.0.0.1/ws", true)]
        [TestCase("http://example.org/content", "ws://127.0.0.1/ws", false)]
        [TestCase("http://127.0.0.1/content", "wss://example.org/ws", false)]
        [TestCase("http://user@localhost/content", "ws://127.0.0.1/ws", false)]
        public void 开发Host仅接受回环资源和服务端点(string resource, string server, bool accepted)
        {
            if (accepted)
            {
                Assert.DoesNotThrow(() => DevelopmentHostProfile.ValidateEndpoints(resource, "", server));
            }
            else
            {
                Assert.Throws<InvalidDataException>(() => DevelopmentHostProfile.ValidateEndpoints(resource, "", server));
            }
            Assert.Throws<InvalidDataException>(() => DevelopmentHostProfile.ValidateEndpoints(
                "http://localhost/content", "http://example.org/backup", "ws://127.0.0.1/ws"));
        }

        [Test]
        public void 构建目录应固定七个唯一且安全的输出入口()
        {
            var definitions = FrameworkBuildProfileCatalog.Definitions;
            Assert.That(definitions.Count, Is.EqualTo(7));
            Assert.That(
                definitions.Select(definition => definition.ProfileId).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                Is.EqualTo(7));
            Assert.That(
                definitions.Select(definition => definition.AssetName).Distinct(StringComparer.Ordinal).Count(),
                Is.EqualTo(7));

            foreach (var definition in definitions)
            {
                Assert.That(definition.OutputPath, Does.StartWith("Builds/"));
                Assert.That(definition.OutputPath, Does.Not.Contain(".."));
                Assert.That(definition.DefaultSdkSelectionId, Is.EqualTo("sdk-none"));
                Assert.That(definition.ScriptingDefines, Does.Not.Contain("TGF_ENABLE_ENTITIES"));
                var expectedResourceDefine = definition.ResourceMode == FrameworkResourceMode.OfflinePlayMode
                    ? "TGF_RESOURCE_OFFLINE"
                    : definition.ResourceMode == FrameworkResourceMode.WebPlayMode
                        ? "TGF_RESOURCE_WEB"
                        : "TGF_RESOURCE_HOST";
                Assert.That(definition.ScriptingDefines, Does.Contain(expectedResourceDefine));
            }
        }

        [Test]
        public void 开发与发布配置应固定日志服务器和签名语义()
        {
            foreach (var definition in FrameworkBuildProfileCatalog.Definitions)
            {
                if (definition.DevelopmentBuild)
                {
                    Assert.That(definition.ServerEnvironment, Is.EqualTo(FrameworkServerEnvironment.Development));
                    Assert.That(definition.LogLevel, Is.EqualTo(FrameworkBuildLogLevel.Trace));
                    Assert.That(definition.ScriptingDefines, Does.Contain("TGF_BUILD_DEVELOPMENT"));
                }
                else
                {
                    Assert.That(definition.ServerEnvironment, Is.EqualTo(FrameworkServerEnvironment.Production));
                    Assert.That(definition.LogLevel, Is.Not.EqualTo(FrameworkBuildLogLevel.Trace));
                    Assert.That(definition.ScriptingDefines, Does.Contain("TGF_BUILD_RELEASE"));
                }
            }

            Assert.That(
                FrameworkBuildProfileCatalog.GetRequired("release-android").SigningMode,
                Is.EqualTo(FrameworkSigningMode.AndroidEnvironment));
            Assert.That(
                FrameworkBuildProfileCatalog.GetRequired("release-ios").SigningMode,
                Is.EqualTo(FrameworkSigningMode.IosEnvironment));
            Assert.That(
                FrameworkBuildProfileCatalog.GetRequired("release-windows").SigningMode,
                Is.EqualTo(FrameworkSigningMode.ExternalArtifact));
        }

        [Test]
        public void 真实BuildProfiles应与目录和IL2CPP门禁一致()
        {
            Assert.DoesNotThrow(FrameworkBuildStaticValidator.Validate);
        }

        [Test]
        public void BuildManifest应通过内容摘要复核()
        {
            Assert.That(File.Exists(FrameworkBuildManifestGenerator.ManifestAssetPath), Is.True);
            Assert.That(
                File.Exists(FrameworkBuildManifestGenerator.StreamingManifestAssetPath),
                Is.True);
            var manifest = FrameworkBuildManifestGenerator.ReadAndValidate();
            Assert.That(manifest.schemaVersion, Is.EqualTo(2));
            Assert.That(manifest.sdkSelectionId, Is.EqualTo(SdkCompositionFactory.SelectionId));
            Assert.That(manifest.sdkGraphSha256, Is.EqualTo(SdkCompositionFactory.GraphSha256));
            Assert.That(manifest.packagesManifestSha256, Has.Length.EqualTo(64));
            Assert.That(manifest.packagesLockSha256, Has.Length.EqualTo(64));
            Assert.That(manifest.sdkCapabilityIds, Is.Empty);
            Assert.That(manifest.sdkProviderIds, Is.Empty);
            Assert.That(manifest.protocolVersion, Is.GreaterThan(0));
            Assert.That(manifest.manifestSha256, Has.Length.EqualTo(64));
            Assert.That(manifest.configContentSha256, Has.Length.EqualTo(64));
            Assert.That(manifest.protocolManifestSha256, Has.Length.EqualTo(64));
        }

        [Test]
        public void 运行时构建身份应携带完整发布版本组合()
        {
            var manifest = FrameworkBuildManifestGenerator.ReadAndValidate();
            var identity = new BuildIdentity("build-guid", manifest.profileId, manifest);

            Assert.That(identity.Build, Is.EqualTo("build-guid"));
            Assert.That(identity.AppVersion, Is.EqualTo(manifest.appVersion));
            Assert.That(identity.BuildNumber, Is.EqualTo(manifest.buildNumber));
            Assert.That(identity.UnityVersion, Is.EqualTo(manifest.unityVersion));
            Assert.That(identity.ProfileId, Is.EqualTo(manifest.profileId));
            Assert.That(identity.Target, Is.EqualTo(manifest.target));
            Assert.That(identity.ResourceMode, Is.EqualTo(manifest.resourceMode));
            Assert.That(identity.PrimaryResourceUrl, Is.EqualTo(manifest.primaryResourceUrl));
            Assert.That(identity.FallbackResourceUrl, Is.EqualTo(manifest.fallbackResourceUrl));
            Assert.That(identity.ServerEnvironment, Is.EqualTo(manifest.serverEnvironment));
            Assert.That(identity.ServerEndpoint, Is.EqualTo(manifest.serverEndpoint));
            Assert.That(identity.LogLevel, Is.EqualTo(manifest.logLevel));
            Assert.That(identity.SdkSelectionId, Is.EqualTo(manifest.sdkSelectionId));
            Assert.That(identity.SdkGraphSha256, Is.EqualTo(manifest.sdkGraphSha256));
            Assert.That(
                identity.PackagesManifestSha256,
                Is.EqualTo(manifest.packagesManifestSha256));
            Assert.That(identity.PackagesLockSha256, Is.EqualTo(manifest.packagesLockSha256));
            Assert.That(identity.SdkCapabilityIds, Is.EqualTo(manifest.sdkCapabilityIds));
            Assert.That(identity.SdkProviderIds, Is.EqualTo(manifest.sdkProviderIds));
            Assert.That(identity.ResourceVersion, Is.EqualTo(manifest.resourceVersion));
            Assert.That(identity.CodeVersion, Is.EqualTo(manifest.codeVersion));
            Assert.That(identity.ConfigVersion, Is.EqualTo(manifest.configVersion));
            Assert.That(
                identity.ConfigContentSha256,
                Is.EqualTo(manifest.configContentSha256));
            Assert.That(identity.ProtocolVersion, Is.EqualTo(manifest.protocolVersion));
            Assert.That(identity.SourceRevision, Is.EqualTo(manifest.sourceRevision));
            Assert.That(identity.ManifestSha256, Is.EqualTo(manifest.manifestSha256));
            Assert.That(identity.Channel, Is.EqualTo(manifest.profileId));
        }

        [Test]
        public void 发布相容校验应拒绝资源代码或Profile交叉组合()
        {
            var definition = FrameworkBuildProfileCatalog.GetRequired("development-windows");
            var manifest = CreateCompatibilityManifest(definition, "version-1");
            var descriptor = CreateCodeDescriptor("version-1", manifest.appVersion);

            Assert.DoesNotThrow(() =>
                FrameworkReleaseCompatibilityValidator.ValidateVersionCombination(
                    definition,
                    "version-1",
                    manifest,
                    descriptor));

            descriptor.codeVersion = "version-2";
            Assert.Throws<BuildFailedException>(() =>
                FrameworkReleaseCompatibilityValidator.ValidateVersionCombination(
                    definition,
                    "version-1",
                    manifest,
                    descriptor));
        }

        [Test]
        public void 发布相容校验应拒绝构建清单来源修订漂移()
        {
            var previous = Environment.GetEnvironmentVariable("TGF_SOURCE_REVISION");
            const string expectedRevision = "0123456789abcdef0123456789abcdef01234567";
            try
            {
                Environment.SetEnvironmentVariable("TGF_SOURCE_REVISION", expectedRevision);
                var definition = FrameworkBuildProfileCatalog.GetRequired("development-windows");
                var manifest = CreateCompatibilityManifest(definition, "version-1");
                manifest.sourceRevision = expectedRevision;
                manifest.manifestSha256 = RuntimeBuildManifestLoader.ComputeManifestSha256(manifest);
                var descriptor = CreateCodeDescriptor("version-1", manifest.appVersion);

                Assert.DoesNotThrow(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateVersionCombination(
                        definition,
                        "version-1",
                        manifest,
                        descriptor));

                manifest.sourceRevision = new string('f', 40);
                manifest.manifestSha256 = RuntimeBuildManifestLoader.ComputeManifestSha256(manifest);
                Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateVersionCombination(
                        definition,
                        "version-1",
                        manifest,
                        descriptor));
            }
            finally
            {
                Environment.SetEnvironmentVariable("TGF_SOURCE_REVISION", previous);
            }
        }

        [TestCase(".")]
        [TestCase("..")]
        [TestCase("../escape")]
        [TestCase("version/child")]
        [TestCase("version.")]
        [TestCase("-version")]
        [TestCase("version-")]
        [TestCase(" version ")]
        [TestCase("CON")]
        [TestCase("con.txt")]
        [TestCase("COM1")]
        [TestCase("LPT9.log")]
        public void YooAsset包版本应拒绝路径语义和非可移植边界(string version)
        {
            Assert.Throws<BuildFailedException>(() =>
                FrameworkReleaseCompatibilityValidator.RequireSafePackageVersion(version));
            Assert.That(
                FrameworkReleaseCompatibilityValidator.RequireSafePackageVersion(
                    "stage7fix-builtincatalog-20260828"),
                Is.EqualTo("stage7fix-builtincatalog-20260828"));
        }

        [Test]
        public void 发布相容校验应复核YooAsset二进制清单CRC32()
        {
            var root = Path.Combine(Path.GetTempPath(), "TGF-YooAsset-CRC-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var bytesPath = Path.Combine(root, "Package.bytes");
                var hashPath = Path.Combine(root, "Package.hash");
                File.WriteAllBytes(bytesPath, new byte[] { 1, 2, 3, 4 });
                File.WriteAllText(hashPath, HashUtility.FileCRC32(bytesPath));
                Assert.DoesNotThrow(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageManifestChecksum(
                        bytesPath,
                        hashPath));

                File.AppendAllText(bytesPath, "损坏");
                Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageManifestChecksum(
                        bytesPath,
                        hashPath));
            }
            finally
            {
                Directory.Delete(root, true);
            }
        }

        [Test]
        public void 发布相容校验应逐项复核YooAssetBundle大小哈希与Sha256()
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                var report = FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                    fixture.PackageName,
                    fixture.Version,
                    fixture.Root);

                Assert.That(report.bundleCount, Is.EqualTo(1));
                Assert.That(report.bundles, Has.Length.EqualTo(1));
                Assert.That(report.bundles[0].fileName, Is.EqualTo(Path.GetFileName(fixture.BundlePath)));
                Assert.That(report.bundles[0].declaredFileHash, Is.EqualTo(report.bundles[0].actualFileHash));
                Assert.That(report.bundles[0].declaredBytes, Is.EqualTo(report.bundles[0].actualBytes));
                Assert.That(report.bundles[0].actualSha256, Has.Length.EqualTo(64));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 发布相容校验应拒绝清单声明但缺失的YooAssetBundle()
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                File.Delete(fixture.BundlePath);
                Assert.Throws<FileNotFoundException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        fixture.PackageName,
                        fixture.Version,
                        fixture.Root));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 发布相容校验应拒绝YooAssetBundle大小或内容哈希漂移()
        {
            var sizeFixture = CreateYooAssetPackageFixture();
            try
            {
                File.AppendAllText(sizeFixture.BundlePath, "大小漂移");
                Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        sizeFixture.PackageName,
                        sizeFixture.Version,
                        sizeFixture.Root));
            }
            finally
            {
                Directory.Delete(sizeFixture.Root, true);
            }

            var hashFixture = CreateYooAssetPackageFixture();
            try
            {
                var bytes = File.ReadAllBytes(hashFixture.BundlePath);
                bytes[0] ^= 0xff;
                File.WriteAllBytes(hashFixture.BundlePath, bytes);
                Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        hashFixture.PackageName,
                        hashFixture.Version,
                        hashFixture.Root));
            }
            finally
            {
                Directory.Delete(hashFixture.Root, true);
            }
        }

        [Test]
        public void 发布相容校验应拒绝YooAsset清单之外的多余Bundle()
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                File.WriteAllBytes(Path.Combine(fixture.Root, "unexpected.bundle"), new byte[] { 9, 9, 9 });
                Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        fixture.PackageName,
                        fixture.Version,
                        fixture.Root));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 预制SBP包校验应拒绝带尾随换行的版本原文()
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                File.AppendAllText(
                    Path.Combine(fixture.Root, fixture.PackageName + ".version"),
                    "\n");
                Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        fixture.PackageName,
                        fixture.Version,
                        fixture.Root));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 预制SBP包校验应拒绝版本目录中的嵌套残留()
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                var staleDirectory = Path.Combine(fixture.Root, "stale");
                Directory.CreateDirectory(staleDirectory);
                File.WriteAllText(Path.Combine(staleDirectory, "anything.dat"), "闭包之外");

                var exception = Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        fixture.PackageName,
                        fixture.Version,
                        fixture.Root));
                Assert.That(exception.Message, Does.Contain("严格平面文件集"));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 包输出公开校验应拒绝读取项目可信根之外的目录()
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutput(
                        fixture.PackageName,
                        fixture.Version,
                        fixture.Root));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 构建写入边界应创建安全目录并拒绝文件冲突和越界目标()
        {
            var trustedRoot = Path.Combine(
                Path.GetTempPath(),
                "TGF-Write-Boundary-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(trustedRoot);
            try
            {
                var safeTarget = Path.Combine(trustedRoot, "nested", "package");
                Assert.DoesNotThrow(() =>
                    FrameworkReleaseCompatibilityValidator.PrepareTrustedDirectoryForWriteAtPath(
                        trustedRoot,
                        safeTarget,
                        "隔离写入边界"));
                Assert.That(Directory.Exists(safeTarget), Is.True);

                var conflict = Path.Combine(trustedRoot, "file-conflict");
                File.WriteAllText(conflict, "不是目录");
                Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.PrepareTrustedDirectoryForWriteAtPath(
                        trustedRoot,
                        Path.Combine(conflict, "child"),
                        "隔离写入边界"));

                var outsideTarget = Path.Combine(
                    Path.GetDirectoryName(trustedRoot),
                    "outside-" + Guid.NewGuid().ToString("N"));
                Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.PrepareTrustedDirectoryForWriteAtPath(
                        trustedRoot,
                        outsideTarget,
                        "隔离写入边界"));
            }
            finally
            {
                Directory.Delete(trustedRoot, true);
            }
        }

        [TestCase("\"PackageVersion\": \"test-version\"", "\"PackageVersion\": \"historical-version\"")]
        [TestCase("\"AssetPath\": \"Assets/Game/Test.asset\"", "\"AssetPath\": \"Assets/Game/Other.asset\"")]
        [TestCase("\"Tags\": [\"fixture\"]", "\"Tags\": [\"historical\"]")]
        public void 发布相容校验应拒绝JSON与二进制PackageManifest运行时语义漂移(
            string original,
            string replacement)
        {
            var fixture = CreateYooAssetPackageFixture();
            try
            {
                var jsonPath = Path.Combine(
                    fixture.Root,
                    $"{fixture.PackageName}_{fixture.Version}.json");
                var bytesPath = Path.Combine(
                    fixture.Root,
                    $"{fixture.PackageName}_{fixture.Version}.bytes");
                var hashPath = Path.Combine(
                    fixture.Root,
                    $"{fixture.PackageName}_{fixture.Version}.hash");
                var binaryJson = File.ReadAllText(jsonPath).Replace(original, replacement);
                Assert.That(binaryJson, Is.Not.EqualTo(File.ReadAllText(jsonPath)));
                WritePackageManifestBinaryFromJson(binaryJson, bytesPath);
                File.WriteAllText(hashPath, HashUtility.FileCRC32(bytesPath));

                var exception = Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutputAtPathForTesting(
                        fixture.PackageName,
                        fixture.Version,
                        fixture.Root));
                Assert.That(exception.Message, Does.Contain("JSON 与二进制清单运行时语义不一致"));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [TestCase(".bundle", "残留")]
        [TestCase(".bytes", "非本次版本")]
        [TestCase(".hash", "非本次版本")]
        [TestCase(".dat", "闭包之外")]
        public void 内置包闭包校验应拒绝残留Bundle与历史清单(
            string extension,
            string expectedMessage)
        {
            var fixture = CreateBuiltInCatalogFixture();
            try
            {
                Assert.DoesNotThrow(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        fixture.PackageId,
                        fixture.Version,
                        fixture.Root,
                        fixture.PackageOutput));

                var staleFileName = extension == ".bundle"
                    ? "stale.bundle"
                    : fixture.PackageName + "_historical" + extension;
                File.WriteAllBytes(
                    Path.Combine(fixture.Root, staleFileName),
                    new byte[] { 9, 9, 9 });
                var exception = Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        fixture.PackageId,
                        fixture.Version,
                        fixture.Root,
                        fixture.PackageOutput));
                Assert.That(exception.Message, Does.Contain(expectedMessage));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void 内置包闭包校验应拒绝JSON与二进制Catalog漂移(bool driftFileVersion)
        {
            var fixture = CreateBuiltInCatalogFixture();
            try
            {
                var jsonPath = Path.Combine(fixture.Root, "BuildinCatalog.json");
                var json = File.ReadAllText(jsonPath);
                File.WriteAllText(
                    jsonPath,
                    driftFileVersion
                        ? json.Replace("1.0.0", "9.9.9")
                        : json.Replace(fixture.BundleGuid, new string('f', 32)));

                var exception = Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        fixture.PackageId,
                        fixture.Version,
                        fixture.Root,
                        fixture.PackageOutput));
                Assert.That(exception.Message, Does.Contain("JSON 与二进制"));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void 全量内置包闭包校验应拒绝遗漏本轮SBPBundle()
        {
            var fixture = CreateBuiltInCatalogFixture();
            try
            {
                var packageOutput = fixture.PackageOutput;
                packageOutput.bundleCount = 2;
                packageOutput.bundles = packageOutput.bundles
                    .Concat(new[]
                    {
                        new FrameworkBundleCompatibilityRecord
                        {
                            declaredFileHash = new string('e', 32),
                            fileName = new string('e', 32) + ".bundle",
                            actualFileHash = new string('e', 32),
                            actualBytes = "4",
                            actualSha256 = new string('e', 64),
                        },
                    })
                    .ToArray();

                var exception = Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        fixture.PackageId,
                        fixture.Version,
                        fixture.Root,
                        packageOutput));
                Assert.That(exception.Message, Does.Contain("完整复制"));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void 内置包闭包校验应拒绝Bundle或清单内容漂移(bool damageManifest)
        {
            var fixture = CreateBuiltInCatalogFixture();
            try
            {
                var damagePath = damageManifest
                    ? fixture.ManifestBytesPath
                    : fixture.BundlePath;
                File.AppendAllText(damagePath, "损坏");

                Assert.Catch<Exception>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        fixture.PackageId,
                        fixture.Version,
                        fixture.Root,
                        fixture.PackageOutput));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [TestCase("version-newline")]
        [TestCase("hash-newline")]
        [TestCase("hash-uppercase")]
        public void 内置包闭包校验应按YooAsset运行时语义严格匹配版本和哈希原文(
            string mutation)
        {
            var fixture = CreateBuiltInCatalogFixture();
            try
            {
                var versionPath = Path.Combine(fixture.Root, fixture.PackageName + ".version");
                var hashPath = Path.Combine(
                    fixture.Root,
                    $"{fixture.PackageName}_{fixture.Version}.hash");
                switch (mutation)
                {
                    case "version-newline":
                        File.AppendAllText(versionPath, "\n");
                        break;
                    case "hash-newline":
                        File.AppendAllText(hashPath, "\n");
                        break;
                    case "hash-uppercase":
                        var originalHash = File.ReadAllText(hashPath);
                        var uppercaseHash = originalHash.ToUpperInvariant();
                        Assert.That(uppercaseHash, Is.Not.EqualTo(originalHash));
                        File.WriteAllText(hashPath, uppercaseHash);
                        break;
                    default:
                        Assert.Fail("未知原文漂移测试类型：" + mutation);
                        break;
                }

                Assert.Catch<Exception>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        fixture.PackageId,
                        fixture.Version,
                        fixture.Root,
                        fixture.PackageOutput));
            }
            finally
            {
                Directory.Delete(fixture.Root, true);
            }
        }

        [Test]
        public void Localization内置闭包应精确匹配选定语言标签()
        {
            var selected = CreateBuiltInCatalogFixture(
                ResourcePackageId.Localization,
                new[] { "locale.zh-CN" });
            var excluded = CreateBuiltInCatalogFixture(
                ResourcePackageId.Localization,
                new[] { "locale.en" });
            try
            {
                Assert.DoesNotThrow(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        selected.PackageId,
                        selected.Version,
                        selected.Root,
                        selected.PackageOutput));
                var exception = Assert.Throws<BuildFailedException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidateBuiltInPackageClosureAtPath(
                        excluded.PackageId,
                        excluded.Version,
                        excluded.Root,
                        excluded.PackageOutput));
                Assert.That(exception.Message, Does.Contain("复制规则"));
            }
            finally
            {
                Directory.Delete(selected.Root, true);
                Directory.Delete(excluded.Root, true);
            }
        }

        [Test]
        public void 正式BuildManifest必须使用Https和Wss()
        {
            var definition = FrameworkBuildProfileCatalog.GetRequired("release-windows");
            var manifest = CreateCompatibilityManifest(definition, "version-1");
            Assert.DoesNotThrow(() => RuntimeBuildManifestLoader.ValidateManifest(manifest));

            manifest.primaryResourceUrl = "http://cdn.example.invalid/tgf";
            manifest.manifestSha256 = RuntimeBuildManifestLoader.ComputeManifestSha256(manifest);
            Assert.Throws<InvalidDataException>(() =>
                RuntimeBuildManifestLoader.ValidateManifest(manifest));

            manifest.primaryResourceUrl = "https://cdn.example.invalid/tgf";
            manifest.serverEndpoint = "ws://server.example.invalid/ws";
            manifest.manifestSha256 = RuntimeBuildManifestLoader.ComputeManifestSha256(manifest);
            Assert.Throws<InvalidDataException>(() =>
                RuntimeBuildManifestLoader.ValidateManifest(manifest));
        }

        private static BuildManifestDocument CreateCompatibilityManifest(
            FrameworkBuildDefinition definition,
            string version)
        {
            var manifest = new BuildManifestDocument
            {
                schemaVersion = 2,
                appVersion = Application.version,
                buildNumber = "42",
                unityVersion = Application.unityVersion,
                profileId = definition.ProfileId,
                target = definition.Target.ToString(),
                resourceMode = definition.ResourceMode.ToString(),
                primaryResourceUrl = definition.ResourceMode == FrameworkResourceMode.OfflinePlayMode
                    ? string.Empty
                    : "https://cdn.example.invalid/tgf",
                serverEnvironment = definition.ServerEnvironment.ToString(),
                serverEndpoint = definition.ServerEnvironment == FrameworkServerEnvironment.Production
                    ? "wss://server.example.invalid/ws"
                    : string.Empty,
                logLevel = definition.LogLevel.ToString(),
                channel = definition.ProfileId,
                sdkSelectionId = SdkCompositionFactory.SelectionId,
                sdkGraphSha256 = SdkCompositionFactory.GraphSha256,
                packagesManifestSha256 = new string('b', 64),
                packagesLockSha256 = new string('c', 64),
                sdkCapabilityIds = Array.Empty<string>(),
                sdkProviderIds = Array.Empty<string>(),
                resourceVersion = version,
                codeVersion = version,
                configVersion = "config-1",
                configContentSha256 = new string('a', 64),
                protocolVersion = TgfCompiledProtocol.Current.ProtocolVersion,
                protocolManifestSha256 = TgfCompiledProtocol.Current.ManifestSha256,
                sourceRevision = string.IsNullOrWhiteSpace(
                    Environment.GetEnvironmentVariable("TGF_SOURCE_REVISION"))
                    ? "test-revision"
                    : Environment.GetEnvironmentVariable("TGF_SOURCE_REVISION").Trim(),
                generatedAtUtc = "2026-08-27T00:00:00.0000000Z",
            };
            manifest.manifestSha256 = RuntimeBuildManifestLoader.ComputeManifestSha256(manifest);
            return manifest;
        }

        private static CodePackageDescriptor CreateCodeDescriptor(
            string version,
            string appVersion)
        {
            var descriptor = new CodePackageDescriptor
            {
                appVersion = appVersion,
                codeVersion = version,
                target = BuildTarget.StandaloneWindows64.ToString(),
                unityVersion = Application.unityVersion,
                hybridClrVersion = "8.14.1",
                files = new[]
                {
                    new CodePackageFileDescriptor
                    {
                        address = "assemblies/TGF.Game.HotUpdate.Entry.dll",
                        relativePath = "assemblies/TGF.Game.HotUpdate.Entry.dll.bytes",
                        sha256 = new string('d', 64),
                        size = 1,
                        kind = CodePackageFileKind.HotUpdateAssembly,
                    },
                },
                assemblies = new[]
                {
                    new HotUpdateAssemblyDescriptor
                    {
                        assemblyName = "TGF.Game.HotUpdate.Entry",
                        dllAddress = "assemblies/TGF.Game.HotUpdate.Entry.dll",
                        dependencies = Array.Empty<string>(),
                    },
                },
                metadataAddresses = Array.Empty<string>(),
            };
            descriptor.aotMetadataFingerprintSha256 =
                CodePackageValidator.ComputeAotMetadataFingerprint(descriptor.files);
            return descriptor;
        }

        private static YooAssetPackageFixture CreateYooAssetPackageFixture(string version = "test-version")
        {
            const string packageName = "TestPackage";
            var root = Path.Combine(
                Path.GetTempPath(),
                "TGF-YooAsset-Bundles-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            var bundleBytes = new byte[] { 1, 3, 5, 7, 9, 11, 13, 15 };
            var hashProbePath = Path.Combine(root, "hash-probe.bundle");
            File.WriteAllBytes(hashProbePath, bundleBytes);
            var fileHash = HashUtility.FileMD5(hashProbePath);
            var bundlePath = Path.Combine(root, fileHash + ".bundle");
            File.Move(hashProbePath, bundlePath);

            var manifestJsonPath = Path.Combine(root, $"{packageName}_{version}.json");
            var manifestJson =
                "{\n" +
                $"  \"FileVersion\": \"{ManifestDefine.FileVersion}\",\n" +
                "  \"EnableAddressable\": true,\n" +
                "  \"SupportExtensionless\": false,\n" +
                "  \"LocationToLower\": false,\n" +
                "  \"IncludeAssetGUID\": true,\n" +
                "  \"ReplaceAssetPathWithAddress\": false,\n" +
                "  \"OutputNameStyle\": 0,\n" +
                "  \"BuildBundleType\": 1,\n" +
                "  \"BuildPipeline\": \"ScriptableBuildPipeline\",\n" +
                $"  \"PackageName\": \"{packageName}\",\n" +
                $"  \"PackageVersion\": \"{version}\",\n" +
                "  \"PackageNote\": \"测试清单\",\n" +
                "  \"AssetList\": [\n" +
                "    {\n" +
                "      \"Address\": \"test.asset\",\n" +
                "      \"AssetPath\": \"Assets/Game/Test.asset\",\n" +
                "      \"AssetGUID\": \"0123456789abcdef0123456789abcdef\",\n" +
                "      \"AssetTags\": [\"fixture\"],\n" +
                "      \"BundleID\": 0,\n" +
                "      \"DependBundleIDs\": []\n" +
                "    }\n" +
                "  ],\n" +
                "  \"BundleList\": [\n" +
                "    {\n" +
                "      \"BundleName\": \"test.bundle\",\n" +
                "      \"UnityCRC\": 0,\n" +
                $"      \"FileHash\": \"{fileHash}\",\n" +
                "      \"FileCRC\": 0,\n" +
                $"      \"FileSize\": {bundleBytes.LongLength},\n" +
                "      \"Encrypted\": false,\n" +
                "      \"Tags\": [\"fixture\"],\n" +
                "      \"DependBundleIDs\": []\n" +
                "    }\n" +
                "  ]\n" +
                "}\n";
            File.WriteAllText(manifestJsonPath, manifestJson);
            var manifestBytesPath = Path.Combine(root, $"{packageName}_{version}.bytes");
            WritePackageManifestBinaryFromJson(manifestJson, manifestBytesPath);
            File.WriteAllText(
                Path.Combine(root, $"{packageName}_{version}.hash"),
                HashUtility.FileCRC32(manifestBytesPath));
            File.WriteAllText(Path.Combine(root, packageName + ".version"), version);

            return new YooAssetPackageFixture(root, packageName, version, bundlePath);
        }

        private static void WritePackageManifestBinaryFromJson(string json, string bytesPath)
        {
            var manifestTools = typeof(YooAssets).Assembly.GetType(
                "YooAsset.ManifestTools",
                true,
                false);
            var deserialize = manifestTools.GetMethod(
                "DeserializeFromJson",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string) },
                null);
            var serialize = manifestTools
                .GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .SingleOrDefault(method =>
                {
                    if (!string.Equals(method.Name, "SerializeToBinary", StringComparison.Ordinal))
                    {
                        return false;
                    }

                    var parameters = method.GetParameters();
                    return parameters.Length == 3
                        && parameters[0].ParameterType == typeof(string)
                        && string.Equals(
                            parameters[2].ParameterType.FullName,
                            "YooAsset.IManifestProcessServices",
                            StringComparison.Ordinal);
                });
            Assert.That(deserialize, Is.Not.Null, "YooAsset JSON 清单反序列化入口必须存在。");
            Assert.That(serialize, Is.Not.Null, "YooAsset 二进制清单序列化入口必须存在。");
            var manifest = deserialize.Invoke(null, new object[] { json });
            Assert.That(manifest, Is.Not.Null, "YooAsset 测试清单必须可反序列化。");
            serialize.Invoke(null, new[] { bytesPath, manifest, null });
        }

        private static BuiltInCatalogFixture CreateBuiltInCatalogFixture(
            ResourcePackageId packageId = ResourcePackageId.Code,
            string[] bundleTags = null)
        {
            const string version = "builtin-test-version";
            var packageName = ResourcePackageCatalog.GetPackageName(packageId);
            var root = Path.Combine(
                Path.GetTempPath(),
                "TGF-Buildin-Catalog-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);

            var bundleBytes = new byte[] { 1, 3, 5, 7 };
            var bundleProbePath = Path.Combine(root, "bundle-probe.bundle");
            File.WriteAllBytes(bundleProbePath, bundleBytes);
            var bundleGuid = HashUtility.FileMD5(bundleProbePath);
            var bundleFileName = bundleGuid + ".bundle";
            var bundlePath = Path.Combine(root, bundleFileName);
            File.Move(bundleProbePath, bundlePath);

            var manifestBytesPath = Path.Combine(root, $"{packageName}_{version}.bytes");
            File.WriteAllBytes(manifestBytesPath, new byte[] { 2, 4, 6, 8 });
            var manifestCrc32 = HashUtility.FileCRC32(manifestBytesPath);
            File.WriteAllText(
                Path.Combine(root, $"{packageName}_{version}.hash"),
                manifestCrc32);
            File.WriteAllText(Path.Combine(root, packageName + ".version"), version);
            WriteBuiltInCatalog(
                root,
                packageName,
                version,
                bundleGuid,
                bundleFileName);

            var packageOutput = new FrameworkPackageCompatibilityRecord
            {
                packageName = packageName,
                packageVersion = version,
                manifestCrc32 = manifestCrc32,
                manifestBytesSha256 = Sha256Utility.ComputeFile(manifestBytesPath),
                bundleCount = 1,
                bundles = new[]
                {
                    new FrameworkBundleCompatibilityRecord
                    {
                        bundleName = "fixture.bundle",
                        fileName = bundleFileName,
                        declaredFileHash = bundleGuid,
                        actualFileHash = bundleGuid,
                        declaredBytes = bundleBytes.LongLength.ToString(),
                        actualBytes = bundleBytes.LongLength.ToString(),
                        actualSha256 = Sha256Utility.ComputeFile(bundlePath),
                        tags = bundleTags ?? Array.Empty<string>(),
                    },
                },
            };

            return new BuiltInCatalogFixture(
                root,
                packageId,
                packageName,
                version,
                bundleGuid,
                bundleFileName,
                bundlePath,
                manifestBytesPath,
                packageOutput);
        }

        private static void WriteBuiltInCatalog(
            string root,
            string packageName,
            string version,
            string bundleGuid,
            string bundleFileName)
        {
            var yooAssetAssembly = typeof(YooAssets).Assembly;
            var catalogType = yooAssetAssembly.GetType(
                "YooAsset.DefaultBuildinFileCatalog",
                true,
                false);
            var wrapperType = catalogType.GetNestedType(
                "FileWrapper",
                BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(wrapperType, Is.Not.Null, "YooAsset Catalog wrapper 类型必须存在。");
            var catalog = Activator.CreateInstance(catalogType);
            SetRequiredField(catalog, "FileVersion", "1.0.0");
            SetRequiredField(catalog, "PackageName", packageName);
            SetRequiredField(catalog, "PackageVersion", version);
            var wrappers = (IList)GetRequiredField(catalog, "Wrappers");
            var wrapper = Activator.CreateInstance(wrapperType);
            SetRequiredField(wrapper, "BundleGUID", bundleGuid);
            SetRequiredField(wrapper, "FileName", bundleFileName);
            wrappers.Add(wrapper);

            File.WriteAllText(
                Path.Combine(root, "BuildinCatalog.json"),
                JsonUtility.ToJson(catalog, true));
            var catalogTools = yooAssetAssembly.GetType("YooAsset.CatalogTools", true, false);
            var serialize = catalogTools.GetMethod(
                "SerializeToBinary",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(string), catalogType },
                null);
            Assert.That(serialize, Is.Not.Null, "YooAsset Catalog 二进制序列化入口必须存在。");
            serialize.Invoke(
                null,
                new[]
                {
                    Path.Combine(root, "BuildinCatalog.bytes"),
                    catalog,
                });
        }

        private static object GetRequiredField(object instance, string fieldName)
        {
            var field = instance.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"YooAsset Catalog 字段必须存在：{fieldName}。");
            return field.GetValue(instance);
        }

        private static void SetRequiredField(object instance, string fieldName, object value)
        {
            var field = instance.GetType().GetField(
                fieldName,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, $"YooAsset Catalog 字段必须存在：{fieldName}。");
            field.SetValue(instance, value);
        }

        private sealed class YooAssetPackageFixture
        {
            public YooAssetPackageFixture(
                string root,
                string packageName,
                string version,
                string bundlePath)
            {
                Root = root;
                PackageName = packageName;
                Version = version;
                BundlePath = bundlePath;
            }

            public string Root { get; }

            public string PackageName { get; }

            public string Version { get; }

            public string BundlePath { get; }
        }

        private sealed class BuiltInCatalogFixture
        {
            public BuiltInCatalogFixture(
                string root,
                ResourcePackageId packageId,
                string packageName,
                string version,
                string bundleGuid,
                string bundleFileName,
                string bundlePath,
                string manifestBytesPath,
                FrameworkPackageCompatibilityRecord packageOutput)
            {
                Root = root;
                PackageId = packageId;
                PackageName = packageName;
                Version = version;
                BundleGuid = bundleGuid;
                BundleFileName = bundleFileName;
                BundlePath = bundlePath;
                ManifestBytesPath = manifestBytesPath;
                PackageOutput = packageOutput;
            }

            public string Root { get; }

            public ResourcePackageId PackageId { get; }

            public string PackageName { get; }

            public string Version { get; }

            public string BundleGuid { get; }

            public string BundleFileName { get; }

            public string BundlePath { get; }

            public string ManifestBytesPath { get; }

            public FrameworkPackageCompatibilityRecord PackageOutput { get; }
        }
    }
}
