using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Editor.Build;
using TGF.Game.Network.Contracts;
using TGF.Game.Resource;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using YooAsset;

namespace TGF.Game.Tests.EditMode.Stage9
{
    /// <summary>
    /// 验证六个构建入口、默认关闭的 Entities 开关与版本清单摘要。
    /// </summary>
    public sealed class FrameworkBuildProfileTests
    {
        [Test]
        public void 构建目录应固定六个唯一且安全的输出入口()
        {
            var definitions = FrameworkBuildProfileCatalog.Definitions;
            Assert.That(definitions.Count, Is.EqualTo(6));
            Assert.That(
                definitions.Select(definition => definition.ProfileId).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                Is.EqualTo(6));
            Assert.That(
                definitions.Select(definition => definition.AssetName).Distinct(StringComparer.Ordinal).Count(),
                Is.EqualTo(6));

            foreach (var definition in definitions)
            {
                Assert.That(definition.OutputPath, Does.StartWith("Builds/"));
                Assert.That(definition.OutputPath, Does.Not.Contain(".."));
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
            Assert.That(manifest.schemaVersion, Is.EqualTo(1));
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
                var report = FrameworkReleaseCompatibilityValidator.ValidatePackageOutput(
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
        public void 发布相容校验应拒绝YooAssetBundle大小或内容哈希漂移()
        {
            var sizeFixture = CreateYooAssetPackageFixture();
            try
            {
                File.AppendAllText(sizeFixture.BundlePath, "大小漂移");
                Assert.Throws<InvalidDataException>(() =>
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutput(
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
                    FrameworkReleaseCompatibilityValidator.ValidatePackageOutput(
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
                schemaVersion = 1,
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
                resourceVersion = version,
                codeVersion = version,
                configVersion = "config-1",
                configContentSha256 = new string('a', 64),
                protocolVersion = TgfProtocolFacts.ProtocolVersion,
                protocolManifestSha256 = TgfProtocolFacts.ManifestSha256,
                sourceRevision = "test-revision",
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

        private static YooAssetPackageFixture CreateYooAssetPackageFixture()
        {
            const string packageName = "TestPackage";
            const string version = "test-version";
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

            var manifestBytesPath = Path.Combine(root, $"{packageName}_{version}.bytes");
            File.WriteAllBytes(manifestBytesPath, new byte[] { 2, 4, 6, 8 });
            File.WriteAllText(
                Path.Combine(root, $"{packageName}_{version}.hash"),
                HashUtility.FileCRC32(manifestBytesPath));
            File.WriteAllText(Path.Combine(root, packageName + ".version"), version);
            File.WriteAllText(
                Path.Combine(root, $"{packageName}_{version}.json"),
                "{\n" +
                $"  \"OutputNameStyle\": 0,\n" +
                $"  \"PackageName\": \"{packageName}\",\n" +
                $"  \"PackageVersion\": \"{version}\",\n" +
                "  \"BundleList\": [\n" +
                "    {\n" +
                "      \"BundleName\": \"test.bundle\",\n" +
                $"      \"FileHash\": \"{fileHash}\",\n" +
                $"      \"FileSize\": {bundleBytes.LongLength}\n" +
                "    }\n" +
                "  ]\n" +
                "}\n");

            return new YooAssetPackageFixture(root, packageName, version, bundlePath);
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
    }
}
