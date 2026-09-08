using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Tests.EditMode.Stage3
{
    public sealed class YooAssetConfigServiceTests
    {
        private const string FormalManifestPath =
            "Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json";
        private const string FormalDataRoot = "Assets/Game/Content/ConfigPackage/Data/";

        [Test]
        public void 构建身份配置哈希在Contracts层校验且不反向依赖Foundation()
        {
            var identity = new BuildIdentity(
                "测试构建",
                "资源-v1",
                "代码-v1",
                "测试渠道");
            string validHash = new string('a', 64);

            BuildIdentity updated = identity.WithVersions(configContentSha256: validHash);
            Assert.That(updated.ConfigContentSha256, Is.EqualTo(validHash));
            Assert.Throws<ArgumentException>(() =>
                identity.WithVersions(configContentSha256: new string('A', 64)));
            Assert.That(
                typeof(BuildIdentity).Assembly.GetReferencedAssemblies()
                    .Select(reference => reference.Name),
                Does.Not.Contain("TGF.Game.Foundation.AOT"));
        }

        [Test]
        public async Task 初始化会校验正式清单并通过资源服务原子发布全部表()
        {
            TextAsset manifestAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(FormalManifestPath);
            Assert.That(manifestAsset, Is.Not.Null);
            TestManifest manifest = JsonUtility.FromJson<TestManifest>(manifestAsset.text);
            var resources = new RecordingResourceService();
            resources.Add(YooAssetConfigService.ManifestAssetIdValue, manifestAsset);
            foreach (TestFileRecord file in manifest.files)
            {
                TextAsset table = AssetDatabase.LoadAssetAtPath<TextAsset>(FormalDataRoot + file.path);
                Assert.That(table, Is.Not.Null, file.path);
                resources.Add(ToDataAssetId(file.path), table);
            }

            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                manifest.dataVersion,
                manifest.contentHash);

            await service.InitializeAsync(CancellationToken.None);

            Assert.That(service.IsInitialized, Is.True);
            Assert.That(service.DataVersion, Is.EqualTo(manifest.dataVersion));
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            Assert.That(resources.LoadedAssetIds, Is.EqualTo(
                new[] { YooAssetConfigService.ManifestAssetIdValue }.Concat(
                    manifest.files.OrderBy(file => file.path, StringComparer.Ordinal)
                        .Select(file => ToDataAssetId(file.path)))));
            foreach (TestFileRecord file in manifest.files)
                await AssertSnapshotMatchesFormalFile(service, Path.GetFileNameWithoutExtension(file.path), file.path, manifest.dataVersion);

            await AssertSnapshotMatchesFormalFile(
                service,
                "game_tbconfigpackagemetadata",
                YooAssetConfigService.MetadataFileName,
                manifest.dataVersion);
            await AssertSnapshotMatchesFormalFile(
                service,
                "game_tbitemconfig",
                YooAssetConfigService.ItemFileName,
                manifest.dataVersion);
            await AssertSnapshotMatchesFormalFile(
                service,
                "game_tbstarterloadout",
                YooAssetConfigService.StarterLoadoutFileName,
                manifest.dataVersion);

            ConfigSnapshot first = await service.GetAsync(
                new ConfigId("game_tbitemconfig"),
                CancellationToken.None);
            byte[] callerCopy = first.CopyData();
            byte originalFirstByte = callerCopy[0];
            callerCopy[0] ^= byte.MaxValue;
            ConfigSnapshot second = await service.GetAsync(
                new ConfigId("game_tbitemconfig"),
                CancellationToken.None);
            Assert.That(second.CopyData()[0], Is.EqualTo(originalFirstByte));

            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task 清单结构缺少必需表时拒绝初始化且不发布状态()
        {
            SyntheticPackage package = CreateSyntheticPackage();
            package.Manifest.files = package.Manifest.files.Take(2).ToArray();
            package.Manifest.contentHash = ComputeContentHash(package.Manifest.files);
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                package.Manifest.contentHash);

            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
        }

        [Test]
        public async Task 新增业务表与基础表一同校验加载并发布快照()
        {
            SyntheticPackage baseline = CreateSyntheticPackage();
            var data = baseline.Data.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            const string extraName = "game_tbextension.bytes";
            data.Add(extraName, new TextAsset("扩展业务表"));
            var record = new TestFileRecord { path = extraName, size = data[extraName].bytes.LongLength, sha256 = Sha256Utility.Compute(data[extraName].bytes) };
            baseline.Manifest.files = baseline.Manifest.files.Concat(new[] { record }).ToArray();
            baseline.Manifest.contentHash = ComputeContentHash(baseline.Manifest.files);
            var package = new SyntheticPackage(baseline.Manifest, data);
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(resources, package.Manifest.dataVersion, package.Manifest.contentHash);
            await service.InitializeAsync(CancellationToken.None);
            var snapshot = await service.GetAsync(new ConfigId("game_tbextension"), CancellationToken.None);
            Assert.That(snapshot.CopyData(), Is.EqualTo(data[extraName].bytes));
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [TestCase("../escape.bytes")]
        [TestCase("nested/file.bytes")]
        [TestCase("bad.bytes\n")]
        [TestCase("bad.BYTES")]
        [TestCase("game_tbitemconfig.bytes")]
        public async Task 追加非法名称或重复表必须在加载前拒绝(string name)
        {
            var package = CreateSyntheticPackage();
            var extra = new TestFileRecord { path = name, size = 1, sha256 = new string('a', 64) };
            package.Manifest.files = package.Manifest.files.Concat(new[] { extra }).ToArray();
            package.Manifest.contentHash = ComputeContentHash(package.Manifest.files);
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(resources, package.Manifest.dataVersion, package.Manifest.contentHash);
            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
            Assert.That(resources.LoadedAssetIds, Is.EqualTo(new[] { YooAssetConfigService.ManifestAssetIdValue }));
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 每个文件的大小和SHA256都会对照实际字节校验(bool damageSize)
        {
            SyntheticPackage package = CreateSyntheticPackage();
            TestFileRecord damaged = package.Manifest.files.Single(
                file => file.path == YooAssetConfigService.ItemFileName);
            if (damageSize)
            {
                damaged.size++;
            }
            else
            {
                damaged.sha256 = new string('b', 64);
            }

            package.Manifest.contentHash = ComputeContentHash(package.Manifest.files);
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                package.Manifest.contentHash);

            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
        }

        [TestCase(true)]
        [TestCase(false)]
        public async Task 总内容哈希必须同时匹配清单和构建期望(bool damageManifestHash)
        {
            SyntheticPackage package = CreateSyntheticPackage();
            string expectedHash = package.Manifest.contentHash;
            if (damageManifestHash)
            {
                package.Manifest.contentHash = new string('c', 64);
            }
            else
            {
                expectedHash = new string('d', 64);
            }

            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var service = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                expectedHash);

            await AssertInitializationFailureLeavesNoPublishedState(service, resources);
        }

        [Test]
        public async Task 数据版本必须匹配构建期望且失败后可以修正并重新初始化()
        {
            SyntheticPackage package = CreateSyntheticPackage();
            var resources = CreateSyntheticResources(package);
            await resources.InitializeAsync(CancellationToken.None);
            var rejected = new YooAssetConfigService(
                resources,
                "不匹配版本",
                package.Manifest.contentHash);

            await AssertInitializationFailureLeavesNoPublishedState(rejected, resources);

            var accepted = new YooAssetConfigService(
                resources,
                package.Manifest.dataVersion,
                package.Manifest.contentHash);
            await accepted.InitializeAsync(CancellationToken.None);
            Assert.That(accepted.IsInitialized, Is.True);
            Assert.That(accepted.DataVersion, Is.EqualTo(package.Manifest.dataVersion));
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            await accepted.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task 配置与普通资源事务成功后只发布一次完整身份()
        {
            SyntheticPackage baselinePackage = CreateSyntheticPackage(
                "1.0.0",
                "1.0.0",
                "基线");
            SyntheticPackage remotePackage = CreateSyntheticPackage(
                "1.0.1",
                "1.0.0",
                "远端");
            var resources = new RecordingResourceService();
            resources.AddConfigPackage("config-v1", baselinePackage);
            resources.AddConfigPackage("config-v2", remotePackage);
            resources.SetActivePackageVersions("config-v1", "content-v1");
            await resources.InitializeAsync(CancellationToken.None);

            AtomicBuildIdentityProvider identities = CreateIdentityProvider(baselinePackage);
            var service = new YooAssetConfigService(resources, identities.Current, identities);
            await service.InitializeAsync(CancellationToken.None);
            var published = new List<BuildIdentity>();
            identities.Changed += identity => published.Add(identity);
            var log = new RecordingLogService(identities.Current);
            var coordinator = new RemoteConfigContentUpdateCoordinator(resources, service, log);

            RemoteConfigContentUpdateResult result = await coordinator.ApplyAsync(
                new RemoteConfigContentUpdateRequest(
                    new RemoteConfigPackageExpectation(
                        "config-v2",
                        remotePackage.Manifest.dataVersion,
                        remotePackage.Manifest.contentHash),
                    "content-v2"),
                CancellationToken.None);

            Assert.That(service.DataVersion, Is.EqualTo("1.0.1"));
            Assert.That(service.ContentSha256, Is.EqualTo(remotePackage.Manifest.contentHash));
            Assert.That(
                resources.GetActivePackageVersion(ResourcePackageId.Config),
                Is.EqualTo("config-v2"));
            Assert.That(
                resources.GetActivePackageVersion(ResourcePackageId.Content),
                Is.EqualTo("content-v2"));
            Assert.That(result.Identity.ConfigVersion, Is.EqualTo("1.0.1"));
            Assert.That(
                result.Identity.ConfigContentSha256,
                Is.EqualTo(remotePackage.Manifest.contentHash));
            Assert.That(result.Identity.ResourceVersion, Is.EqualTo("事务资源-v2"));
            Assert.That(published, Has.Count.EqualTo(1));
            Assert.That(published[0].ConfigVersion, Is.EqualTo("1.0.1"));
            Assert.That(published[0].ResourceVersion, Is.EqualTo("事务资源-v2"));
            Assert.That(resources.TransactionUpdateCount, Is.EqualTo(1));
            Assert.That(
                log.Events.Select(item => item.Operation),
                Does.Contain("ConfigContentTransactionSucceeded"));

            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task 配置语义版本降级时事务回滚且不发布中间身份()
        {
            SyntheticPackage baselinePackage = CreateSyntheticPackage(
                "1.0.0",
                "1.0.0",
                "基线");
            SyntheticPackage downgradedPackage = CreateSyntheticPackage(
                "0.9.0",
                "1.0.0",
                "降级");
            var resources = new RecordingResourceService();
            resources.AddConfigPackage("config-v1", baselinePackage);
            resources.AddConfigPackage("config-v0", downgradedPackage);
            resources.SetActivePackageVersions("config-v1", "content-v1");
            await resources.InitializeAsync(CancellationToken.None);

            AtomicBuildIdentityProvider identities = CreateIdentityProvider(baselinePackage);
            var service = new YooAssetConfigService(resources, identities.Current, identities);
            await service.InitializeAsync(CancellationToken.None);
            var published = new List<BuildIdentity>();
            identities.Changed += identity => published.Add(identity);
            var coordinator = new RemoteConfigContentUpdateCoordinator(resources, service);
            string ledgerBefore = resources.LedgerSignature;

            Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                await coordinator.ApplyAsync(
                    new RemoteConfigContentUpdateRequest(
                        new RemoteConfigPackageExpectation(
                            "config-v0",
                            downgradedPackage.Manifest.dataVersion,
                            downgradedPackage.Manifest.contentHash),
                        "content-v0"),
                    CancellationToken.None));

            Assert.That(service.DataVersion, Is.EqualTo(baselinePackage.Manifest.dataVersion));
            Assert.That(service.ContentSha256, Is.EqualTo(baselinePackage.Manifest.contentHash));
            Assert.That(
                resources.GetActivePackageVersion(ResourcePackageId.Config),
                Is.EqualTo("config-v1"));
            Assert.That(
                resources.GetActivePackageVersion(ResourcePackageId.Content),
                Is.EqualTo("content-v1"));
            Assert.That(identities.Current.ConfigVersion, Is.EqualTo("1.0.0"));
            Assert.That(
                identities.Current.ConfigContentSha256,
                Is.EqualTo(baselinePackage.Manifest.contentHash));
            Assert.That(published, Is.Empty);
            Assert.That(resources.TransactionUpdateCount, Is.EqualTo(1));
            Assert.That(resources.LedgerSignature, Is.EqualTo(ledgerBefore));

            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task 最低客户端版本不满足时事务回滚且不发布中间身份()
        {
            SyntheticPackage baselinePackage = CreateSyntheticPackage(
                "1.0.0",
                "1.0.0",
                "基线");
            SyntheticPackage unsupportedPackage = CreateSyntheticPackage(
                "1.0.1",
                "1.0.1",
                "最低版本过高");
            var resources = new RecordingResourceService();
            resources.AddConfigPackage("config-v1", baselinePackage);
            resources.AddConfigPackage("config-v2", unsupportedPackage);
            resources.SetActivePackageVersions("config-v1", "content-v1");
            await resources.InitializeAsync(CancellationToken.None);

            AtomicBuildIdentityProvider identities = CreateIdentityProvider(baselinePackage);
            var service = new YooAssetConfigService(resources, identities.Current, identities);
            await service.InitializeAsync(CancellationToken.None);
            var published = new List<BuildIdentity>();
            identities.Changed += identity => published.Add(identity);
            var coordinator = new RemoteConfigContentUpdateCoordinator(resources, service);

            Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                await coordinator.ApplyAsync(
                    new RemoteConfigContentUpdateRequest(
                        new RemoteConfigPackageExpectation(
                            "config-v2",
                            unsupportedPackage.Manifest.dataVersion,
                            unsupportedPackage.Manifest.contentHash),
                        "content-v2"),
                    CancellationToken.None));

            Assert.That(service.DataVersion, Is.EqualTo(baselinePackage.Manifest.dataVersion));
            Assert.That(
                resources.GetActivePackageVersion(ResourcePackageId.Config),
                Is.EqualTo("config-v1"));
            Assert.That(
                resources.GetActivePackageVersion(ResourcePackageId.Content),
                Is.EqualTo("content-v1"));
            Assert.That(published, Is.Empty);

            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public void 普通远端调用不能请求配置版本降级()
        {
            var constructor = typeof(RemoteConfigPackageExpectation)
                .GetConstructors()
                .Single();
            Assert.That(constructor.GetParameters(), Has.Length.EqualTo(3));
            Assert.That(
                typeof(RemoteConfigPackageExpectation).GetProperty("AllowVersionRollback"),
                Is.Null);
        }

        [Test]
        public void 抑制身份发布入口不出现在公共程序集面()
        {
            Assert.That(typeof(IConfigContentPackageTransactionHost).IsPublic, Is.False);
            Assert.That(
                typeof(YooAssetResourceService).Assembly.GetExportedTypes()
                    .Select(type => type.Name),
                Does.Not.Contain(nameof(IConfigContentPackageTransactionHost)));
            Assert.That(
                typeof(RemoteConfigContentUpdateCoordinator)
                    .GetConstructors()
                    .Single(constructor => constructor.IsPublic)
                    .GetParameters()[0].ParameterType,
                Is.EqualTo(typeof(YooAssetResourceService)));
        }

        [Test]
        public void 资源内部清单激活与账本提交不出现在公共程序集面()
        {
            Type[] exported = typeof(YooAssetResourceService).Assembly.GetExportedTypes();
            string[] exportedNames = exported.Select(type => type.Name).ToArray();

            Assert.That(typeof(IPackageUpdateBackend).IsPublic, Is.False);
            Assert.That(typeof(PackageUpdateCoordinator).IsPublic, Is.False);
            Assert.That(typeof(PackageVersionLedger).IsPublic, Is.False);
            Assert.That(exportedNames, Does.Not.Contain(nameof(IPackageUpdateBackend)));
            Assert.That(exportedNames, Does.Not.Contain(nameof(PackageUpdateCoordinator)));
            Assert.That(exportedNames, Does.Not.Contain(nameof(PackageVersionLedger)));
            Assert.That(
                typeof(YooAssetResourceService).GetProperty(nameof(YooAssetResourceService.VersionLedger))
                    ?.PropertyType,
                Is.EqualTo(typeof(IPackageVersionReader)));
            Assert.That(
                typeof(IPackageVersionReader).GetMethods().Select(method => method.Name),
                Is.EquivalentTo(new[] { "Get", "IsProtected" }));
            Assert.That(
                typeof(YooAssetRuntimeSettings).GetConstructors(BindingFlags.Public | BindingFlags.Instance),
                Is.Empty);
            Assert.That(
                typeof(YooAssetRuntimeSettings).GetMethod(
                    "CommitCompletePackageVersions",
                    BindingFlags.Public | BindingFlags.Instance),
                Is.Null);
            Assert.That(
                typeof(PackageVersionLedger).GetMethod(
                    "CommitAtomic",
                    BindingFlags.Public | BindingFlags.Instance),
                Is.Null);
            Assert.That(
                typeof(PackageVersionLedger).GetMethod(
                    "CommitStable",
                    BindingFlags.Public | BindingFlags.Instance),
                Is.Null);
            Assert.That(
                typeof(YooAssetResourceService).GetInterfaces().Select(type => type.Name),
                Does.Not.Contain(nameof(IPackageUpdateBackend)));
            Assert.That(
                typeof(YooAssetResourceService).GetInterfaces().Select(type => type.Name),
                Does.Not.Contain(nameof(IConfigContentPackageTransactionHost)));
            Assert.That(
                typeof(YooAssetResourceService).GetProperty(
                    "ConfigContentTransactionHost",
                    BindingFlags.Public | BindingFlags.Instance),
                Is.Null);
            Assert.That(
                typeof(YooAssetResourceService).GetMethod(
                    "ActivateManifestAsync",
                    BindingFlags.Public | BindingFlags.Instance),
                Is.Null);
            Assert.That(
                typeof(YooAssetResourceService).GetMethod(
                    "DownloadAndVerifyAsync",
                    BindingFlags.Public | BindingFlags.Instance),
                Is.Null);
        }

        [Test]
        public void 真实资源服务的三条普通入口都拒绝ConfigPackage()
        {
            AtomicBuildIdentityProvider identities = CreateIdentityProvider(
                CreateSyntheticPackage("1.0.0", "1.0.0", "资源服务拒绝"));
            var resources = CreateUninitializedYooAssetResourceService(identities);

            FrameworkOperationException updateFailure = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await resources.UpdateAtomicAsync(
                    new[] { new PackageUpdateRequest(ResourcePackageId.Config, "config-v2") },
                    null,
                    CancellationToken.None));
            FrameworkOperationException downloadFailure = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await resources.DownloadAsync(
                    new ResourceDownloadPlan("ConfigPackage", "config-v2", 0, 0),
                    null,
                    CancellationToken.None));
            FrameworkOperationException rollbackFailure = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await resources.RollbackAsync(
                    ResourcePackageId.Config,
                    CancellationToken.None));

            Assert.That(updateFailure.Failure.Code, Is.EqualTo(FrameworkErrorCode.InvalidArgument));
            Assert.That(downloadFailure.Failure.Code, Is.EqualTo(FrameworkErrorCode.InvalidArgument));
            Assert.That(rollbackFailure.Failure.Code, Is.EqualTo(FrameworkErrorCode.InvalidArgument));
            Assert.That(updateFailure.Operation, Is.EqualTo("Resource.UpdateAtomic"));
            Assert.That(downloadFailure.Operation, Is.EqualTo("Resource.Download"));
            Assert.That(rollbackFailure.Operation, Is.EqualTo("Resource.Rollback"));
        }

        [Test]
        public void Offline资源服务应在初始化前拒绝所有版本切换入口()
        {
            AtomicBuildIdentityProvider identities = CreateIdentityProvider(
                CreateSyntheticPackage("1.0.0", "1.0.0", "离线门禁"));
            var resources = CreateUninitializedYooAssetResourceService(identities);

            var failures = new[]
            {
                Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                    await resources.UpdateAtomicAsync(
                        new[]
                        {
                            new PackageUpdateRequest(ResourcePackageId.Content, "content-v2"),
                        },
                        null,
                        CancellationToken.None)),
                Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                    await resources.DownloadAsync(
                        new ResourceDownloadPlan("ContentPackage", "content-v2", 0, 0),
                        null,
                        CancellationToken.None)),
                Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                    await resources.RollbackAsync(
                        ResourcePackageId.Content,
                        CancellationToken.None)),
                Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                    await resources.RequestLatestVersionAsync(
                        ResourcePackageId.Content,
                        CancellationToken.None)),
                Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                    await resources.ConfigContentTransactionHost
                        .ExecuteConfigContentTransactionAsync(
                            new[]
                            {
                                new PackageUpdateRequest(ResourcePackageId.Config, "config-v2"),
                                new PackageUpdateRequest(ResourcePackageId.Content, "content-v2"),
                            },
                            (_, __) => UniTask.CompletedTask,
                            (_, __) => UniTask.FromResult(true),
                            (_, __) => UniTask.CompletedTask,
                            CancellationToken.None)),
            };

            Assert.That(resources.SupportsVersionSwitching, Is.False);
            Assert.That(
                failures.Select(failure => failure.Failure.Code),
                Is.All.EqualTo(FrameworkErrorCode.InvalidArgument));
            Assert.That(
                failures.All(failure => failure.Failure.Message.Contains("Offline 模式")),
                Is.True);
        }

        [Test]
        public void 配置资源事务重入守卫会在等待写门禁前立即拒绝()
        {
            var guard = new ConfigContentTransactionReentrancyGuard();
            using (guard.Enter())
            {
                InvalidOperationException failure = Assert.Throws<InvalidOperationException>(() =>
                    guard.Enter());

                Assert.That(failure.Message, Does.Contain("拒绝等待自身持有的资源写门禁"));
                Assert.That(guard.IsActive, Is.True);
                Assert.That(guard.IsEnteredByCurrentContext, Is.True);
            }

            Assert.That(guard.IsEnteredByCurrentContext, Is.False);
            Assert.DoesNotThrow(() =>
            {
                using (guard.Enter())
                {
                }
            });
        }

        [Test]
        public async Task 配置事务重入上下文跨异步边界仍应可识别()
        {
            var guard = new ConfigContentTransactionReentrancyGuard();
            using (guard.Enter())
            {
                await Task.Yield();
                Assert.That(guard.IsEnteredByCurrentContext, Is.True);
                Assert.Throws<InvalidOperationException>(() => guard.Enter());
            }

            Assert.That(guard.IsActive, Is.False);
            Assert.That(guard.IsEnteredByCurrentContext, Is.False);
        }

        [Test]
        public void 同步身份回调重入四条真实资源入口应立即失败而非等待自身门禁()
        {
            SyntheticPackage package = CreateSyntheticPackage("1.0.0", "1.0.0", "重入");
            AtomicBuildIdentityProvider identities = CreateIdentityProvider(package);
            YooAssetResourceService resources =
                CreateUninitializedYooAssetResourceService(identities);
            FieldInfo guardField = typeof(YooAssetResourceService).GetField(
                "configContentTransactionReentrancyGuard",
                BindingFlags.NonPublic | BindingFlags.Instance)
                ?? throw new InvalidOperationException("真实资源服务缺少事务重入守卫字段。");
            var guard = (ConfigContentTransactionReentrancyGuard)guardField.GetValue(resources);
            var observed = new List<FrameworkOperationException>();
            identities.Changed += _ =>
            {
                CaptureFrameworkFailure(
                    () => resources.UpdateAtomicAsync(
                            Array.Empty<PackageUpdateRequest>(),
                            null,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult(),
                    observed);
                CaptureFrameworkFailure(
                    () => resources.DownloadAsync(
                            new ResourceDownloadPlan("ContentPackage", "content-v2", 0, 0),
                            null,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult(),
                    observed);
                CaptureFrameworkFailure(
                    () => resources.RollbackAsync(
                            ResourcePackageId.Content,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult(),
                    observed);
                CaptureFrameworkFailure(
                    () => resources.RequestLatestVersionAsync(
                            ResourcePackageId.Content,
                            CancellationToken.None)
                        .GetAwaiter()
                        .GetResult(),
                    observed);
            };

            using (guard.Enter())
            {
                identities.UpdateVersions(resourceVersion: "资源-v2");
            }

            Assert.That(observed, Has.Count.EqualTo(4));
            Assert.That(
                observed.All(failure =>
                    failure.Failure.Code == FrameworkErrorCode.LifecycleFailure
                    && failure.Failure.Message.Contains("避免自我死锁")),
                Is.True);
        }

        [Test]
        public void 生产事务构造器要求资源配置与身份提供器同一实例()
        {
            SyntheticPackage package = CreateSyntheticPackage("1.0.0", "1.0.0", "绑定");
            AtomicBuildIdentityProvider firstIdentity = CreateIdentityProvider(package);
            AtomicBuildIdentityProvider secondIdentity = CreateIdentityProvider(package);
            YooAssetResourceService firstResources =
                CreateUninitializedYooAssetResourceService(firstIdentity);
            YooAssetResourceService secondResources =
                CreateUninitializedYooAssetResourceService(secondIdentity);
            var matchingConfig = new YooAssetConfigService(
                firstResources,
                firstIdentity.Current,
                firstIdentity);
            var mismatchedIdentityConfig = new YooAssetConfigService(
                firstResources,
                firstIdentity.Current,
                secondIdentity);

            Assert.DoesNotThrow(() =>
                new RemoteConfigContentUpdateCoordinator(firstResources, matchingConfig));
            Assert.Throws<ArgumentException>(() =>
                new RemoteConfigContentUpdateCoordinator(secondResources, matchingConfig));
            Assert.Throws<ArgumentException>(() =>
                new RemoteConfigContentUpdateCoordinator(firstResources, mismatchedIdentityConfig));
        }

        [Test]
        public void 账本事务快照会逐字恢复文件和全部版本字段()
        {
            string root = Path.Combine(
                Path.GetTempPath(),
                "TgfStage3LedgerTests",
                Guid.NewGuid().ToString("N"));
            string ledgerPath = Path.Combine(root, "ledger.json");
            try
            {
                Directory.CreateDirectory(root);
                var ledger = new PackageVersionLedger(ledgerPath);
                ledger.CommitAtomic(new Dictionary<ResourcePackageId, string>
                {
                    [ResourcePackageId.Config] = "config-v1",
                    [ResourcePackageId.Content] = "content-v1",
                });
                byte[] baselineBytes = File.ReadAllBytes(ledgerPath);
                string baselineRecords = DescribeLedger(ledger);
                PackageVersionLedgerTransactionSnapshot snapshot =
                    ledger.CaptureTransactionSnapshot();

                ledger.CommitAtomic(new Dictionary<ResourcePackageId, string>
                {
                    [ResourcePackageId.Config] = "config-v2",
                    [ResourcePackageId.Content] = "content-v2",
                });
                ledger.RestoreTransactionSnapshot(snapshot);

                Assert.That(File.ReadAllBytes(ledgerPath), Is.EqualTo(baselineBytes));
                Assert.That(DescribeLedger(ledger), Is.EqualTo(baselineRecords));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [Test]
        public async Task 事务持有资源写门禁时普通更新必须等待()
        {
            SyntheticPackage baselinePackage = CreateSyntheticPackage(
                "1.0.0",
                "1.0.0",
                "基线");
            SyntheticPackage remotePackage = CreateSyntheticPackage(
                "1.0.1",
                "1.0.0",
                "远端");
            var resources = new RecordingResourceService();
            resources.AddConfigPackage("config-v1", baselinePackage);
            resources.AddConfigPackage("config-v2", remotePackage);
            resources.SetActivePackageVersions("config-v1", "content-v1");
            resources.PauseBeforeConfigValidation();
            await resources.InitializeAsync(CancellationToken.None);
            AtomicBuildIdentityProvider identities = CreateIdentityProvider(baselinePackage);
            var service = new YooAssetConfigService(resources, identities.Current, identities);
            await service.InitializeAsync(CancellationToken.None);
            var coordinator = new RemoteConfigContentUpdateCoordinator(resources, service);

            UniTask<RemoteConfigContentUpdateResult> transaction = coordinator.ApplyAsync(
                new RemoteConfigContentUpdateRequest(
                    new RemoteConfigPackageExpectation(
                        "config-v2",
                        remotePackage.Manifest.dataVersion,
                        remotePackage.Manifest.contentHash),
                    "content-v2"),
                CancellationToken.None);
            await resources.WaitUntilTransactionReachedValidationAsync();
            UniTask ordinaryUpdate = resources.RunOrdinaryUpdateAsync(CancellationToken.None);
            await UniTask.Yield();
            Assert.That(resources.OrdinaryUpdateEntered, Is.False);

            resources.ContinueConfigValidation();
            await transaction;
            await ordinaryUpdate;
            Assert.That(resources.OrdinaryUpdateEntered, Is.True);

            await service.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
        }

        private static async Task AssertSnapshotMatchesFormalFile(
            IConfigService service,
            string idValue,
            string fileName,
            string version)
        {
            ConfigSnapshot snapshot = await service.GetAsync(
                new ConfigId(idValue),
                CancellationToken.None);
            TextAsset expected = AssetDatabase.LoadAssetAtPath<TextAsset>(FormalDataRoot + fileName);
            Assert.That(snapshot.Id, Is.EqualTo(new ConfigId(idValue)));
            Assert.That(snapshot.Version, Is.EqualTo(version));
            Assert.That(snapshot.CopyData(), Is.EqualTo(expected.bytes));
        }

        private static async Task AssertInitializationFailureLeavesNoPublishedState(
            YooAssetConfigService service,
            RecordingResourceService resources)
        {
            FrameworkOperationException failure = null;
            try
            {
                await service.InitializeAsync(CancellationToken.None);
            }
            catch (FrameworkOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.Operation, Is.EqualTo("Config.Initialize"));
            Assert.That(failure.Failure.Category, Is.EqualTo(FrameworkErrorCategory.Configuration));
            Assert.That(service.IsInitialized, Is.False);
            Assert.That(service.DataVersion, Is.Empty);
            Assert.That(resources.ActiveLeaseCount, Is.Zero);
            FrameworkOperationException getFailure = Assert.Throws<FrameworkOperationException>(() =>
                service.GetAsync(new ConfigId("game_tbitemconfig"), CancellationToken.None));
            Assert.That(getFailure.Failure.Code, Is.EqualTo(FrameworkErrorCode.NotInitialized));
        }

        private static SyntheticPackage CreateSyntheticPackage(
            string dataVersion = "test-data-v1",
            string minimumClientVersion = "0.1.0",
            string contentSuffix = "")
        {
            var data = new Dictionary<string, TextAsset>(StringComparer.Ordinal)
            {
                [YooAssetConfigService.MetadataFileName] =
                    new TextAsset("配置元数据-" + contentSuffix),
                [YooAssetConfigService.ItemFileName] =
                    new TextAsset("道具配置-" + contentSuffix),
                [YooAssetConfigService.StarterLoadoutFileName] =
                    new TextAsset("初始背包-" + contentSuffix),
            };
            TestFileRecord[] records = data
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new TestFileRecord
                {
                    path = pair.Key,
                    size = pair.Value.bytes.LongLength,
                    sha256 = Sha256Utility.Compute(pair.Value.bytes),
                })
                .ToArray();
            var manifest = new TestManifest
            {
                schemaVersion = "1",
                dataVersion = dataVersion,
                minimumClientVersion = minimumClientVersion,
                generator = new TestGeneratorRecord
                {
                    name = "Luban",
                    version = "4.11.0",
                    commit = "测试提交",
                    archiveSha256 = new string('a', 64),
                },
                files = records,
                contentHash = ComputeContentHash(records),
            };
            return new SyntheticPackage(manifest, data);
        }

        private static AtomicBuildIdentityProvider CreateIdentityProvider(
            SyntheticPackage package)
        {
            var manifest = new BuildManifestDocument
            {
                appVersion = "1.0.0",
                configVersion = package.Manifest.dataVersion,
                configContentSha256 = package.Manifest.contentHash,
                resourceVersion = "资源-v1",
            };
            return new AtomicBuildIdentityProvider(
                new BuildIdentity("测试构建", "测试渠道", manifest));
        }

        private static void CaptureFrameworkFailure(
            Action action,
            ICollection<FrameworkOperationException> observed)
        {
            try
            {
                action();
            }
            catch (FrameworkOperationException exception)
            {
                observed.Add(exception);
            }
        }

        private static YooAssetResourceService CreateUninitializedYooAssetResourceService(
            IBuildIdentityProvider identities)
        {
            return new YooAssetResourceService(
                new YooAssetRuntimeSettings(
                    ResourceRuntimeMode.Offline,
                    new PackageVersionLedger(),
                    builtInResourceVersion: "resource-v1"),
                new RecordingLogService(identities?.Current),
                identities);
        }

        private static RecordingResourceService CreateSyntheticResources(SyntheticPackage package)
        {
            var resources = new RecordingResourceService();
            resources.Add(
                YooAssetConfigService.ManifestAssetIdValue,
                new TextAsset(JsonUtility.ToJson(package.Manifest)));
            foreach (KeyValuePair<string, TextAsset> pair in package.Data)
            {
                resources.Add(ToDataAssetId(pair.Key), pair.Value);
            }

            return resources;
        }

        private static string ToDataAssetId(string fileName) =>
            "config:Data/" + System.IO.Path.GetFileNameWithoutExtension(fileName);

        private static string ComputeContentHash(IEnumerable<TestFileRecord> records)
        {
            var canonical = new StringBuilder();
            foreach (TestFileRecord record in records.OrderBy(item => item.path, StringComparer.Ordinal))
            {
                canonical.Append(record.path)
                    .Append('\0')
                    .Append(record.size)
                    .Append('\0')
                    .Append(record.sha256)
                    .Append('\n');
            }

            return Sha256Utility.Compute(new UTF8Encoding(false).GetBytes(canonical.ToString()));
        }

        private static string DescribeLedger(PackageVersionLedger ledger)
        {
            return string.Join(
                "\n",
                ledger.Snapshot().Select(record =>
                    record.packageName + "|" + record.currentVersion + "|"
                    + record.previousStableVersion));
        }

        [Serializable]
        private sealed class TestManifest
        {
            public string schemaVersion;
            public string dataVersion;
            public string minimumClientVersion;
            public TestGeneratorRecord generator;
            public TestFileRecord[] files;
            public string contentHash;
        }

        [Serializable]
        private sealed class TestGeneratorRecord
        {
            public string name;
            public string version;
            public string commit;
            public string archiveSha256;
        }

        [Serializable]
        private sealed class TestFileRecord
        {
            public string path;
            public long size;
            public string sha256;
        }

        private sealed class SyntheticPackage
        {
            public SyntheticPackage(
                TestManifest manifest,
                IReadOnlyDictionary<string, TextAsset> data)
            {
                Manifest = manifest;
                Data = data;
            }

            public TestManifest Manifest { get; }

            public IReadOnlyDictionary<string, TextAsset> Data { get; }
        }

        private sealed class RecordingLogService : ILogService
        {
            private readonly BuildIdentity identity;

            public RecordingLogService(BuildIdentity identity)
            {
                this.identity = identity ?? new BuildIdentity(
                    "测试构建",
                    "资源-v1",
                    "代码-v1",
                    "测试渠道");
            }

            public List<StructuredLogEvent> Events { get; } = new List<StructuredLogEvent>();

            public BuildIdentity Identity => identity;

            public void Write(StructuredLogEvent logEvent)
            {
                if (logEvent != null)
                {
                    Events.Add(logEvent);
                }
            }

            public void Trace(string category, string operation, string message, string correlationId = "")
            {
                Events.Add(new StructuredLogEvent(
                    LogSeverity.Trace,
                    category,
                    operation,
                    message,
                    correlationId));
            }

            public void Information(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
                Events.Add(new StructuredLogEvent(
                    LogSeverity.Information,
                    category,
                    operation,
                    message,
                    correlationId));
            }

            public void Warning(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
                Events.Add(new StructuredLogEvent(
                    LogSeverity.Warning,
                    category,
                    operation,
                    message,
                    correlationId));
            }

            public void Error(
                Exception exception,
                string category,
                string operation,
                string correlationId = "")
            {
                Events.Add(new StructuredLogEvent(
                    LogSeverity.Error,
                    category,
                    operation,
                    exception?.Message ?? string.Empty,
                    correlationId,
                    exception));
            }
        }

        private sealed class RecordingResourceService :
            IResourceService,
            IConfigContentPackageTransactionHost
        {
            private readonly Dictionary<string, TextAsset> assets =
                new Dictionary<string, TextAsset>(StringComparer.Ordinal);
            private readonly Dictionary<string, IReadOnlyDictionary<string, TextAsset>>
                configPackages =
                    new Dictionary<string, IReadOnlyDictionary<string, TextAsset>>(
                        StringComparer.Ordinal);
            private readonly Dictionary<Guid, IAssetLease> leases =
                new Dictionary<Guid, IAssetLease>();
            private readonly SemaphoreSlim mutationGate = new SemaphoreSlim(1, 1);
            private readonly TaskCompletionSource<bool> transactionReachedValidation =
                new TaskCompletionSource<bool>();
            private readonly TaskCompletionSource<bool> allowValidation =
                new TaskCompletionSource<bool>();
            private Dictionary<ResourcePackageId, PackageVersionRecord> ledgerRecords =
                CreateLedgerRecords();
            private string activeConfigPackageVersion = string.Empty;
            private string activeContentPackageVersion = string.Empty;
            private bool pauseBeforeValidation;

            public bool IsInitialized { get; private set; }

            public int ActiveLeaseCount => leases.Count;

            public int TransactionUpdateCount { get; private set; }

            public bool OrdinaryUpdateEntered { get; private set; }

            public string LedgerSignature => string.Join(
                "\n",
                ResourcePackageCatalog.OrderedIds.Select(id =>
                {
                    PackageVersionRecord record = ledgerRecords[id];
                    return record.packageName + "|" + record.currentVersion + "|"
                        + record.previousStableVersion;
                }));

            public List<string> LoadedAssetIds { get; } = new List<string>();

            public void Add(string id, TextAsset asset) => assets.Add(id, asset);

            public void AddConfigPackage(string version, SyntheticPackage package)
            {
                if (string.IsNullOrWhiteSpace(version))
                {
                    throw new ArgumentException("测试 ConfigPackage 版本不能为空。", nameof(version));
                }

                if (package == null)
                {
                    throw new ArgumentNullException(nameof(package));
                }

                var packageAssets = new Dictionary<string, TextAsset>(StringComparer.Ordinal)
                {
                    [YooAssetConfigService.ManifestAssetIdValue] =
                        new TextAsset(JsonUtility.ToJson(package.Manifest)),
                };
                foreach (KeyValuePair<string, TextAsset> pair in package.Data)
                {
                    packageAssets.Add(ToDataAssetId(pair.Key), pair.Value);
                }

                configPackages.Add(version, packageAssets);
            }

            public void SetActivePackageVersions(
                string configPackageVersion,
                string contentPackageVersion)
            {
                if (!configPackages.TryGetValue(configPackageVersion, out var packageAssets))
                {
                    throw new InvalidOperationException("测试 ConfigPackage 版本不存在。");
                }

                activeConfigPackageVersion = configPackageVersion;
                activeContentPackageVersion = contentPackageVersion;
                ReplaceActiveConfigAssets(packageAssets);
                ledgerRecords = CreateLedgerRecords();
            }

            public void PauseBeforeConfigValidation()
            {
                pauseBeforeValidation = true;
            }

            public async UniTask WaitUntilTransactionReachedValidationAsync()
            {
                await transactionReachedValidation.Task.AsUniTask();
            }

            public void ContinueConfigValidation()
            {
                allowValidation.TrySetResult(true);
            }

            public async UniTask RunOrdinaryUpdateAsync(CancellationToken token)
            {
                await mutationGate.WaitAsync(token);
                try
                {
                    OrdinaryUpdateEntered = true;
                }
                finally
                {
                    mutationGate.Release();
                }
            }

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                foreach (IAssetLease lease in leases.Values.ToArray())
                {
                    lease.Dispose();
                }

                IsInitialized = false;
                return UniTask.CompletedTask;
            }

            public UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
                where T : UnityEngine.Object
            {
                token.ThrowIfCancellationRequested();
                if (!IsInitialized)
                {
                    throw new InvalidOperationException("测试资源服务尚未初始化。");
                }

                LoadedAssetIds.Add(id.Value);
                if (!assets.TryGetValue(id.Value, out TextAsset asset) || !(asset is T typed))
                {
                    throw new InvalidOperationException($"测试资源不存在：{id}。");
                }

                var lease = new AssetLease<T>(Guid.NewGuid(), id, typed, Release);
                leases.Add(lease.LeaseId, lease);
                return UniTask.FromResult(lease);
            }

            public UniTask<SceneLease> LoadSceneAsync(
                SceneId id,
                LoadSceneMode mode,
                CancellationToken token) => throw new NotSupportedException();

            public UniTask DownloadAsync(
                ResourceDownloadPlan plan,
                IProgress<float> progress,
                CancellationToken token) => throw new NotSupportedException();

            public void Release(IAssetLease lease)
            {
                if (lease == null || !leases.ContainsKey(lease.LeaseId))
                {
                    return;
                }

                if (!lease.IsReleased)
                {
                    lease.Dispose();
                    return;
                }

                leases.Remove(lease.LeaseId);
            }

            public void Release(ISceneLease lease)
            {
            }

            public string GetActivePackageVersion(ResourcePackageId packageId)
            {
                switch (packageId)
                {
                    case ResourcePackageId.Config:
                        return activeConfigPackageVersion;
                    case ResourcePackageId.Content:
                        return activeContentPackageVersion;
                    default:
                        return "test-unchanged";
                }
            }

            public async UniTask<T> ExecuteConfigContentTransactionAsync<T>(
                IReadOnlyList<PackageUpdateRequest> requests,
                Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask>
                    captureConfigBaselineAsync,
                Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask<T>>
                    validateAndPublishAsync,
                Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask>
                    restoreConfigBaselineAsync,
                CancellationToken token)
            {
                await mutationGate.WaitAsync(token);
                ConfigContentResourceTransactionContext baseline = null;
                var configBaselineCaptured = false;
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (requests == null || requests.Count != 2)
                    {
                        throw new InvalidOperationException(
                            "测试事务必须同时提交 ConfigPackage 与 ContentPackage。");
                    }

                    PackageUpdateRequest configRequest = requests.Single(
                        request => request.PackageId == ResourcePackageId.Config);
                    PackageUpdateRequest contentRequest = requests.Single(
                        request => request.PackageId == ResourcePackageId.Content);
                    baseline = new ConfigContentResourceTransactionContext(
                        activeConfigPackageVersion,
                        activeContentPackageVersion,
                        configRequest.Version,
                        contentRequest.Version,
                        "资源-v1",
                        new PackageVersionLedgerTransactionSnapshot(
                            CloneLedgerRecords(ledgerRecords),
                            false,
                            Array.Empty<byte>()));
                    await captureConfigBaselineAsync(baseline, token);
                    configBaselineCaptured = true;

                    if (!configPackages.TryGetValue(configRequest.Version, out var packageAssets))
                    {
                        throw new InvalidOperationException("测试目标 ConfigPackage 不存在。");
                    }

                    TransactionUpdateCount++;
                    activeConfigPackageVersion = configRequest.Version;
                    activeContentPackageVersion = contentRequest.Version;
                    ReplaceActiveConfigAssets(packageAssets);
                    UpdateLedgerForTarget(ResourcePackageId.Config, configRequest.Version);
                    UpdateLedgerForTarget(ResourcePackageId.Content, contentRequest.Version);
                    baseline.ResourceIdentityVersion = "事务资源-v2";
                    if (pauseBeforeValidation)
                    {
                        transactionReachedValidation.TrySetResult(true);
                        await allowValidation.Task.AsUniTask();
                    }

                    return await validateAndPublishAsync(baseline, token);
                }
                catch
                {
                    if (baseline != null)
                    {
                        activeConfigPackageVersion = baseline.ConfigPackageVersion;
                        activeContentPackageVersion = baseline.ContentPackageVersion;
                        if (configPackages.TryGetValue(
                                baseline.ConfigPackageVersion,
                                out var baselineAssets))
                        {
                            ReplaceActiveConfigAssets(baselineAssets);
                        }

                        ledgerRecords = CloneLedgerRecords(baseline.LedgerSnapshot.Records);
                        if (configBaselineCaptured)
                        {
                            await restoreConfigBaselineAsync(baseline, CancellationToken.None);
                        }
                    }

                    throw;
                }
                finally
                {
                    mutationGate.Release();
                }
            }

            private static Dictionary<ResourcePackageId, PackageVersionRecord>
                CreateLedgerRecords()
            {
                var result = new Dictionary<ResourcePackageId, PackageVersionRecord>();
                foreach (ResourcePackageId id in ResourcePackageCatalog.OrderedIds)
                {
                    result.Add(id, new PackageVersionRecord
                    {
                        packageName = ResourcePackageCatalog.GetPackageName(id),
                        currentVersion = "资源-v1",
                        previousStableVersion = "资源-v0",
                    });
                }

                return result;
            }

            private static Dictionary<ResourcePackageId, PackageVersionRecord>
                CloneLedgerRecords(
                    IReadOnlyDictionary<ResourcePackageId, PackageVersionRecord> source)
            {
                var result = new Dictionary<ResourcePackageId, PackageVersionRecord>();
                foreach (ResourcePackageId id in ResourcePackageCatalog.OrderedIds)
                {
                    result.Add(id, source[id].Clone());
                }

                return result;
            }

            private void UpdateLedgerForTarget(ResourcePackageId id, string targetVersion)
            {
                PackageVersionRecord record = ledgerRecords[id];
                record.previousStableVersion = record.currentVersion;
                record.currentVersion = targetVersion;
            }

            private void ReplaceActiveConfigAssets(
                IReadOnlyDictionary<string, TextAsset> packageAssets)
            {
                assets.Clear();
                foreach (KeyValuePair<string, TextAsset> pair in packageAssets)
                {
                    assets.Add(pair.Key, pair.Value);
                }
            }
        }
    }
}
