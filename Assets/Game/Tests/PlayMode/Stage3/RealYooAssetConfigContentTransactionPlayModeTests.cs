using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEngine;
using UnityEngine.TestTools;
using YooAsset;

namespace TGF.Game.Tests.PlayMode.Stage3
{
    /// <summary>
    /// 通过真实 YooAsset EditorSimulate 文件系统、资源服务和配置服务验证组合事务。
    /// 测试只复制正式清单并生成等长版本别名，不替换任何核心服务。
    /// </summary>
    public sealed class RealYooAssetConfigContentTransactionPlayModeTests
    {
        private static readonly ConfigId[] RequiredConfigIds =
        {
            new ConfigId("game_tbconfigpackagemetadata"),
            new ConfigId("game_tbitemconfig"),
            new ConfigId("game_tbstarterloadout"),
        };

        private const int TimeoutSeconds = 20;

        [UnityTest]
        public IEnumerator 真实事务发布配置后故障应完整恢复且三条公共写入口必须等待() =>
            UniTask.ToCoroutine(async () =>
            {
                RealTransactionRuntime runtime = null;
                PendingOrdinaryOperations pending = null;
                UniTaskCompletionSource<bool> allowFailure = null;
                try
                {
                    runtime = await RealTransactionRuntime.CreateAsync();
                    RuntimeState baseline = await RuntimeState.CaptureAsync(runtime);
                    YooAssetConfigService.ConfigTransactionBaseline capturedConfigBaseline = null;
                    YooAssetConfigService.ConfigTransactionBaseline publishedConfigState = null;
                    var reachedPublishedConfig = new UniTaskCompletionSource<bool>();
                    allowFailure = new UniTaskCompletionSource<bool>();

                    UniTask<bool> transaction = runtime.Resources.ConfigContentTransactionHost
                        .ExecuteConfigContentTransactionAsync<bool>(
                            runtime.CreateAlternateRequests(),
                            (context, token) =>
                            {
                                capturedConfigBaseline =
                                    runtime.Config.CaptureTransactionBaseline();
                                return UniTask.CompletedTask;
                            },
                            async (context, token) =>
                            {
                                await runtime.Config.RefreshForTransactionAsync(
                                    runtime.CreateCorrectExpectation(),
                                    token);
                                publishedConfigState =
                                    runtime.Config.CaptureTransactionBaseline();
                                reachedPublishedConfig.TrySetResult(true);
                                await allowFailure.Task.AttachExternalCancellation(token);
                                throw new InvalidOperationException(
                                    "模拟配置已经发布后的验证阶段故障。");
                            },
                            (context, token) =>
                            {
                                if (capturedConfigBaseline == null)
                                {
                                    throw new InvalidOperationException(
                                        "测试未捕获真实配置事务基线。");
                                }

                                runtime.Config.RestoreTransactionBaseline(
                                    capturedConfigBaseline);
                                return UniTask.CompletedTask;
                            },
                            CancellationToken.None);

                    await AwaitWithTimeoutAsync(
                        reachedPublishedConfig.Task,
                        "真实事务未到达配置发布后的暂停点。");
                    Assert.That(
                        publishedConfigState,
                        Is.Not.Null,
                        "真实配置服务没有生成发布后的配置状态。");
                    Assert.That(
                        ReferenceEquals(
                            capturedConfigBaseline?.Snapshots,
                            publishedConfigState?.Snapshots),
                        Is.False,
                        "真实配置刷新没有替换已发布快照集合。");
                    Assert.That(
                        runtime.Resources.GetActivePackageVersion(ResourcePackageId.Config),
                        Is.EqualTo(runtime.AlternateVersion),
                        "暂停点的 ConfigPackage 未激活临时目标清单。");
                    Assert.That(
                        runtime.Resources.GetActivePackageVersion(ResourcePackageId.Content),
                        Is.EqualTo(runtime.AlternateVersion),
                        "暂停点的 ContentPackage 未激活临时目标清单。");

                    try
                    {
                        pending = await StartOrdinaryOperationsWithoutTransactionContextAsync(
                            runtime.Resources);
                        Assert.That(
                            pending.Download.IsCompleted,
                            Is.False,
                            "事务持锁时 public Download 不应越过全局资源写门禁。");
                        Assert.That(
                            pending.UpdateAtomic.IsCompleted,
                            Is.False,
                            "事务持锁时 public UpdateAtomic 不应越过全局资源写门禁。");
                        Assert.That(
                            pending.Rollback.IsCompleted,
                            Is.False,
                            "事务持锁时 public Rollback 不应越过全局资源写门禁。");

                        pending.Cancel();
                        await pending.AssertAllCancelledAsync();
                    }
                    finally
                    {
                        pending?.Cancel();
                        allowFailure.TrySetResult(true);
                    }

                    Exception failure = await CaptureFailureAsync(transaction);
                    Assert.That(failure, Is.TypeOf<InvalidOperationException>());
                    Assert.That(
                        failure.Message,
                        Does.Contain("配置已经发布后的验证阶段故障"));

                    await baseline.AssertRestoredAsync(
                        runtime,
                        "配置发布后故障回滚");
                    Assert.That(
                        ReferenceEquals(
                            runtime.Config.CaptureTransactionBaseline().Snapshots,
                            capturedConfigBaseline?.Snapshots),
                        Is.True,
                        "配置发布后故障没有恢复原快照集合引用。");

                    RemoteConfigContentUpdateResult continued =
                        await runtime.Coordinator.ApplyAsync(
                            runtime.CreateCorrectUpdateRequest(),
                            CancellationToken.None);
                    Assert.That(
                        continued.ContentPackageVersion,
                        Is.EqualTo(runtime.AlternateVersion),
                        "回滚后无法继续完成真实生产事务。");
                    Assert.That(
                        runtime.Resources.GetActivePackageVersion(ResourcePackageId.Config),
                        Is.EqualTo(runtime.AlternateVersion));
                    Assert.That(
                        runtime.Resources.GetActivePackageVersion(ResourcePackageId.Content),
                        Is.EqualTo(runtime.AlternateVersion));
                    Assert.That(
                        runtime.PublishedIdentities,
                        Has.Count.EqualTo(baseline.IdentityNotificationCount + 1),
                        "回滚后的下一次成功更新应只发布一次完整身份。");
                }
                finally
                {
                    allowFailure?.TrySetResult(true);
                    pending?.Dispose();
                    if (runtime != null)
                    {
                        await runtime.ShutdownAsync();
                    }
                }
            });

        [UnityTest]
        public IEnumerator 生产协调器收到错误配置哈希应逐字恢复并允许后续正确更新() =>
            UniTask.ToCoroutine(async () =>
            {
                RealTransactionRuntime runtime = null;
                try
                {
                    runtime = await RealTransactionRuntime.CreateAsync();
                    RuntimeState baseline = await RuntimeState.CaptureAsync(runtime);
                    string wrongHash = ToggleLastHexCharacter(
                        runtime.ConfigManifest.contentHash);

                    Exception failure = await CaptureFailureAsync(
                        runtime.Coordinator.ApplyAsync(
                            new RemoteConfigContentUpdateRequest(
                                new RemoteConfigPackageExpectation(
                                    runtime.AlternateVersion,
                                    runtime.ConfigManifest.dataVersion,
                                    wrongHash),
                                runtime.AlternateVersion),
                            CancellationToken.None));

                    Assert.That(
                        failure,
                        Is.TypeOf<FrameworkOperationException>(),
                        "生产协调器应把错误内容哈希作为配置故障拒绝。");
                    FrameworkOperationException frameworkFailure =
                        (FrameworkOperationException)failure;
                    Assert.That(
                        frameworkFailure.Failure.Category,
                        Is.EqualTo(FrameworkErrorCategory.Configuration));
                    await baseline.AssertRestoredAsync(
                        runtime,
                        "生产协调器错误哈希回滚");

                    RemoteConfigContentUpdateResult continued =
                        await runtime.Coordinator.ApplyAsync(
                            runtime.CreateCorrectUpdateRequest(),
                            CancellationToken.None);
                    Assert.That(continued.Config.ContentSha256,
                        Is.EqualTo(runtime.ConfigManifest.contentHash));
                    Assert.That(continued.Config.DataVersion,
                        Is.EqualTo(runtime.ConfigManifest.dataVersion));
                    Assert.That(
                        runtime.PublishedIdentities,
                        Has.Count.EqualTo(baseline.IdentityNotificationCount + 1),
                        "错误哈希不得发布身份，后续正确更新只能发布一次身份。");
                }
                finally
                {
                    if (runtime != null)
                    {
                        await runtime.ShutdownAsync();
                    }
                }
            });

        private static async UniTask<PendingOrdinaryOperations>
            StartOrdinaryOperationsWithoutTransactionContextAsync(
                YooAssetResourceService resources)
        {
            Task<PendingOrdinaryOperations> launcher;
            AsyncFlowControl flowControl = ExecutionContext.SuppressFlow();
            try
            {
                launcher = Task.Run(() =>
                {
                    var cancellation = new CancellationTokenSource();
                    Task download = resources.DownloadAsync(
                            new ResourceDownloadPlan(
                                ResourcePackageCatalog.ContentPackageName,
                                string.Empty,
                                0,
                                0),
                            null,
                            cancellation.Token)
                        .AsTask();
                    Task updateAtomic = resources.UpdateAtomicAsync(
                            Array.Empty<PackageUpdateRequest>(),
                            null,
                            cancellation.Token)
                        .AsTask();
                    Task rollback = resources.RollbackAsync(
                            ResourcePackageId.Bootstrap,
                            cancellation.Token)
                        .AsTask();
                    return new PendingOrdinaryOperations(
                        cancellation,
                        download,
                        updateAtomic,
                        rollback);
                });
            }
            finally
            {
                flowControl.Undo();
            }

            return await launcher;
        }

        private static async UniTask AwaitWithTimeoutAsync(
            UniTask<bool> operation,
            string failureMessage)
        {
            using (var timeout = new CancellationTokenSource(
                       TimeSpan.FromSeconds(TimeoutSeconds)))
            {
                try
                {
                    await operation.AttachExternalCancellation(timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    Assert.Fail(failureMessage);
                }
            }
        }

        private static async UniTask<Exception> CaptureFailureAsync<T>(
            UniTask<T> operation)
        {
            try
            {
                await operation;
                return null;
            }
            catch (Exception exception)
            {
                return exception;
            }
        }

        private static async UniTask AssertCancelledAsync(Task operation, string operationName)
        {
            try
            {
                await operation.AsUniTask();
                Assert.Fail($"{operationName} 在取消后意外完成。");
            }
            catch (OperationCanceledException)
            {
            }
        }

        private static string ToggleLastHexCharacter(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 64)
            {
                throw new InvalidDataException("正式配置内容哈希不是 64 位 SHA-256。");
            }

            char replacement = value[value.Length - 1] == '0' ? '1' : '0';
            return value.Substring(0, value.Length - 1) + replacement;
        }

        private sealed class PendingOrdinaryOperations : IDisposable
        {
            private readonly CancellationTokenSource cancellation;

            public PendingOrdinaryOperations(
                CancellationTokenSource cancellation,
                Task download,
                Task updateAtomic,
                Task rollback)
            {
                this.cancellation = cancellation
                    ?? throw new ArgumentNullException(nameof(cancellation));
                Download = download ?? throw new ArgumentNullException(nameof(download));
                UpdateAtomic = updateAtomic
                    ?? throw new ArgumentNullException(nameof(updateAtomic));
                Rollback = rollback ?? throw new ArgumentNullException(nameof(rollback));
            }

            public Task Download { get; }

            public Task UpdateAtomic { get; }

            public Task Rollback { get; }

            public void Cancel() => cancellation.Cancel();

            public async UniTask AssertAllCancelledAsync()
            {
                await AssertCancelledAsync(Download, "public Download");
                await AssertCancelledAsync(UpdateAtomic, "public UpdateAtomic");
                await AssertCancelledAsync(Rollback, "public Rollback");
            }

            public void Dispose()
            {
                cancellation.Dispose();
            }
        }

        private sealed class RuntimeState
        {
            private readonly IReadOnlyDictionary<ResourcePackageId, string> activeVersions;
            private readonly string ledgerSignature;
            private readonly byte[] ledgerBytes;
            private readonly YooAssetConfigService.ConfigTransactionBaseline configBaseline;
            private readonly IReadOnlyDictionary<ConfigId, ConfigSnapshotState> configSnapshots;

            private RuntimeState(
                IReadOnlyDictionary<ResourcePackageId, string> activeVersions,
                string ledgerSignature,
                byte[] ledgerBytes,
                YooAssetConfigService.ConfigTransactionBaseline configBaseline,
                IReadOnlyDictionary<ConfigId, ConfigSnapshotState> configSnapshots,
                BuildIdentity identity,
                int identityNotificationCount)
            {
                this.activeVersions = activeVersions;
                this.ledgerSignature = ledgerSignature;
                this.ledgerBytes = ledgerBytes;
                this.configBaseline = configBaseline;
                this.configSnapshots = configSnapshots;
                Identity = identity;
                IdentityNotificationCount = identityNotificationCount;
            }

            public BuildIdentity Identity { get; }

            public int IdentityNotificationCount { get; }

            public static async UniTask<RuntimeState> CaptureAsync(
                RealTransactionRuntime runtime)
            {
                var activeVersions = new Dictionary<ResourcePackageId, string>();
                foreach (ResourcePackageId id in ResourcePackageCatalog.OrderedIds)
                {
                    activeVersions.Add(
                        id,
                        runtime.Resources.GetActivePackageVersion(id));
                }

                var snapshots = new Dictionary<ConfigId, ConfigSnapshotState>();
                foreach (ConfigId id in RequiredConfigIds)
                {
                    ConfigSnapshot snapshot = await runtime.Config.GetAsync(
                        id,
                        CancellationToken.None);
                    snapshots.Add(
                        id,
                        new ConfigSnapshotState(
                            snapshot.Version,
                            snapshot.CopyData()));
                }

                return new RuntimeState(
                    activeVersions,
                    DescribeLedger(runtime.Ledger),
                    File.ReadAllBytes(runtime.LedgerPath),
                    runtime.Config.CaptureTransactionBaseline(),
                    snapshots,
                    runtime.Identities.Current,
                    runtime.PublishedIdentities.Count);
            }

            public async UniTask AssertRestoredAsync(
                RealTransactionRuntime runtime,
                string phase)
            {
                foreach (ResourcePackageId id in ResourcePackageCatalog.OrderedIds)
                {
                    Assert.That(
                        runtime.Resources.GetActivePackageVersion(id),
                        Is.EqualTo(activeVersions[id]),
                        $"{phase}后活动清单未精确恢复：{id}。");
                }

                Assert.That(
                    DescribeLedger(runtime.Ledger),
                    Is.EqualTo(ledgerSignature),
                    $"{phase}后账本内存记录未精确恢复。");
                Assert.That(
                    File.ReadAllBytes(runtime.LedgerPath),
                    Is.EqualTo(ledgerBytes),
                    $"{phase}后账本磁盘字节未逐字恢复。");
                Assert.That(
                    runtime.Config.DataVersion,
                    Is.EqualTo(configBaseline.DataVersion),
                    $"{phase}后配置数据版本未恢复。");
                Assert.That(
                    runtime.Config.ContentSha256,
                    Is.EqualTo(configBaseline.ContentSha256),
                    $"{phase}后配置内容哈希未恢复。");
                Assert.That(
                    ReferenceEquals(
                        runtime.Config.CaptureTransactionBaseline().Snapshots,
                        configBaseline.Snapshots),
                    Is.True,
                    $"{phase}后配置快照集合引用未恢复。");

                foreach (ConfigId id in RequiredConfigIds)
                {
                    ConfigSnapshot current = await runtime.Config.GetAsync(
                        id,
                        CancellationToken.None);
                    Assert.That(
                        current.Version,
                        Is.EqualTo(configSnapshots[id].Version),
                        $"{phase}后配置表版本未恢复：{id}。");
                    Assert.That(
                        current.CopyData(),
                        Is.EqualTo(configSnapshots[id].Bytes),
                        $"{phase}后配置表字节未恢复：{id}。");
                }

                Assert.That(
                    ReferenceEquals(runtime.Identities.Current, Identity),
                    Is.True,
                    $"{phase}后构建身份引用发生变化。");
                Assert.That(
                    runtime.PublishedIdentities,
                    Has.Count.EqualTo(IdentityNotificationCount),
                    $"{phase}不应发布任何构建身份通知。");
            }
        }

        private sealed class ConfigSnapshotState
        {
            public ConfigSnapshotState(string version, byte[] bytes)
            {
                Version = version ?? string.Empty;
                Bytes = bytes == null ? Array.Empty<byte>() : (byte[])bytes.Clone();
            }

            public string Version { get; }

            public byte[] Bytes { get; }
        }

        private sealed class RealTransactionRuntime
        {
            private readonly string temporaryRoot;
            private readonly Action<BuildIdentity> identityObserver;
            private bool shutdown;

            private RealTransactionRuntime(
                string temporaryRoot,
                string ledgerPath,
                string baselineVersion,
                string alternateVersion,
                PackageVersionLedger ledger,
                AtomicBuildIdentityProvider identities,
                RecordingLogService log,
                YooAssetResourceService resources,
                YooAssetConfigService config,
                TestConfigManifest configManifest)
            {
                this.temporaryRoot = temporaryRoot;
                LedgerPath = ledgerPath;
                BaselineVersion = baselineVersion;
                AlternateVersion = alternateVersion;
                Ledger = ledger;
                Identities = identities;
                Log = log;
                Resources = resources;
                Config = config;
                ConfigManifest = configManifest;
                Coordinator = new RemoteConfigContentUpdateCoordinator(resources, config);
                identityObserver = identity => PublishedIdentities.Add(identity);
                identities.Changed += identityObserver;
            }

            public string LedgerPath { get; }

            public string BaselineVersion { get; }

            public string AlternateVersion { get; }

            public PackageVersionLedger Ledger { get; }

            public AtomicBuildIdentityProvider Identities { get; }

            public RecordingLogService Log { get; }

            public YooAssetResourceService Resources { get; }

            public YooAssetConfigService Config { get; }

            public TestConfigManifest ConfigManifest { get; }

            public RemoteConfigContentUpdateCoordinator Coordinator { get; }

            public List<BuildIdentity> PublishedIdentities { get; } =
                new List<BuildIdentity>();

            public static async UniTask<RealTransactionRuntime> CreateAsync()
            {
                Func<ResourcePackageId, string> formalResolver =
                    YooAssetEditorRuntimeBridge.PackageRootResolver;
                Assert.That(
                    formalResolver,
                    Is.Not.Null,
                    "阶段三 EditorSimulate 正式目录桥未安装。");

                string temporaryRoot = Path.GetFullPath(Path.Combine(
                    "Temp",
                    "Stage3RealConfigContentTransactions",
                    Guid.NewGuid().ToString("N")));
                YooAssetResourceService resources = null;
                YooAssetConfigService config = null;
                try
                {
                    Directory.CreateDirectory(temporaryRoot);
                    var roots = new Dictionary<ResourcePackageId, string>();
                    string baselineVersion = null;
                    foreach (ResourcePackageId id in ResourcePackageCatalog.OrderedIds)
                    {
                        string sourceRoot = formalResolver(id);
                        Assert.That(
                            Directory.Exists(sourceRoot),
                            Is.True,
                            $"正式 EditorSimulate 目录不存在：{id}。");
                        string packageName = ResourcePackageCatalog.GetPackageName(id);
                        string currentVersion = File.ReadAllText(
                                Path.Combine(sourceRoot, packageName + ".version"),
                                Encoding.UTF8)
                            .Trim();
                        Assert.That(currentVersion, Is.Not.Empty);
                        if (baselineVersion == null)
                        {
                            baselineVersion = currentVersion;
                        }
                        else
                        {
                            Assert.That(
                                currentVersion,
                                Is.EqualTo(baselineVersion),
                                "正式 EditorSimulate 六包版本不一致，拒绝伪造事务环境。");
                        }

                        string targetRoot = Path.Combine(
                            temporaryRoot,
                            "Packages",
                            packageName);
                        CopyDirectory(sourceRoot, targetRoot);
                        roots.Add(id, targetRoot);
                    }

                    string alternateVersion = CreateEqualLengthAlternateVersion(
                        baselineVersion);
                    CreateManifestAlias(
                        roots[ResourcePackageId.Config],
                        ResourcePackageCatalog.ConfigPackageName,
                        baselineVersion,
                        alternateVersion);
                    CreateManifestAlias(
                        roots[ResourcePackageId.Content],
                        ResourcePackageCatalog.ContentPackageName,
                        baselineVersion,
                        alternateVersion);

                    string ledgerPath = Path.Combine(
                        temporaryRoot,
                        "State",
                        "package-versions.json");
                    var ledger = new PackageVersionLedger(ledgerPath);
                    var identities = new AtomicBuildIdentityProvider(
                        new BuildIdentity(
                                "1.0.0",
                                "待初始化资源",
                                "测试代码",
                                "阶段三真实事务测试")
                            .WithVersions(
                                configVersion: "0.0.0",
                                configContentSha256: new string('0', 64)));
                    var log = new RecordingLogService(identities);
                    resources = new YooAssetResourceService(
                        new YooAssetRuntimeSettings(
                            ResourceRuntimeMode.EditorSimulate,
                            ledger,
                            editorPackageRootResolver: id => roots[id]),
                        log,
                        identities);
                    await resources.InitializeAsync(CancellationToken.None);

                    TestConfigManifest manifest;
                    using (AssetLease<TextAsset> manifestLease =
                           await resources.LoadAssetAsync<TextAsset>(
                               new AssetId(YooAssetConfigService.ManifestAssetIdValue),
                               CancellationToken.None))
                    {
                        manifest = JsonUtility.FromJson<TestConfigManifest>(
                            manifestLease.Asset.text);
                    }

                    Assert.That(manifest, Is.Not.Null, "正式 ConfigPackage 清单无法反序列化。");
                    Assert.That(manifest.dataVersion, Is.Not.Empty);
                    Assert.That(
                        manifest.contentHash,
                        Has.Length.EqualTo(64),
                        "正式 ConfigPackage 内容哈希无效。");
                    identities.UpdateVersions(
                        configVersion: manifest.dataVersion,
                        configContentSha256: manifest.contentHash);
                    config = new YooAssetConfigService(
                        resources,
                        identities.Current,
                        identities);
                    await config.InitializeAsync(CancellationToken.None);

                    return new RealTransactionRuntime(
                        temporaryRoot,
                        ledgerPath,
                        baselineVersion,
                        alternateVersion,
                        ledger,
                        identities,
                        log,
                        resources,
                        config,
                        manifest);
                }
                catch
                {
                    if (config != null && config.IsInitialized)
                    {
                        await config.ShutdownAsync(CancellationToken.None);
                    }

                    if (resources != null && resources.IsInitialized)
                    {
                        await resources.ShutdownAsync(CancellationToken.None);
                    }

                    DeleteTemporaryRoot(temporaryRoot);
                    throw;
                }
            }

            public IReadOnlyList<PackageUpdateRequest> CreateAlternateRequests() =>
                new[]
                {
                    new PackageUpdateRequest(
                        ResourcePackageId.Config,
                        AlternateVersion),
                    new PackageUpdateRequest(
                        ResourcePackageId.Content,
                        AlternateVersion),
                };

            public RemoteConfigPackageExpectation CreateCorrectExpectation() =>
                new RemoteConfigPackageExpectation(
                    AlternateVersion,
                    ConfigManifest.dataVersion,
                    ConfigManifest.contentHash);

            public RemoteConfigContentUpdateRequest CreateCorrectUpdateRequest() =>
                new RemoteConfigContentUpdateRequest(
                    CreateCorrectExpectation(),
                    AlternateVersion);

            public async UniTask ShutdownAsync()
            {
                if (shutdown)
                {
                    return;
                }

                shutdown = true;
                Identities.Changed -= identityObserver;
                try
                {
                    if (Config.IsInitialized)
                    {
                        await Config.ShutdownAsync(CancellationToken.None);
                    }
                }
                finally
                {
                    try
                    {
                        if (Resources.IsInitialized)
                        {
                            await Resources.ShutdownAsync(CancellationToken.None);
                        }
                    }
                    finally
                    {
                        DeleteTemporaryRoot(temporaryRoot);
                    }
                }
            }

            private static string CreateEqualLengthAlternateVersion(string baseline)
            {
                if (string.IsNullOrWhiteSpace(baseline))
                {
                    throw new InvalidDataException("正式 EditorSimulate 版本为空。");
                }

                const string preferred = "framework-test1-20260827";
                string alternate;
                if (preferred.Length == baseline.Length
                    && !string.Equals(preferred, baseline, StringComparison.Ordinal))
                {
                    alternate = preferred;
                }
                else
                {
                    char last = baseline[baseline.Length - 1];
                    char replacement = last == 'a' ? 'b' : 'a';
                    alternate = baseline.Substring(0, baseline.Length - 1) + replacement;
                }

                Assert.That(alternate, Has.Length.EqualTo(baseline.Length));
                Assert.That(alternate, Is.Not.EqualTo(baseline));
                return alternate;
            }

            private static void CreateManifestAlias(
                string packageRoot,
                string packageName,
                string baselineVersion,
                string alternateVersion)
            {
                string sourceBytes = Path.Combine(
                    packageRoot,
                    packageName + "_" + baselineVersion + ".bytes");
                string sourceJson = Path.Combine(
                    packageRoot,
                    packageName + "_" + baselineVersion + ".json");
                Assert.That(File.Exists(sourceBytes), Is.True);
                Assert.That(File.Exists(sourceJson), Is.True);

                byte[] patchedBytes = ReplaceSingleOccurrence(
                    File.ReadAllBytes(sourceBytes),
                    Encoding.UTF8.GetBytes(baselineVersion),
                    Encoding.UTF8.GetBytes(alternateVersion),
                    packageName + " 二进制清单");
                string patchedJson = ReplaceSingleOccurrence(
                    File.ReadAllText(sourceJson, Encoding.UTF8),
                    baselineVersion,
                    alternateVersion,
                    packageName + " JSON 清单");
                string targetBytes = Path.Combine(
                    packageRoot,
                    packageName + "_" + alternateVersion + ".bytes");
                string targetJson = Path.Combine(
                    packageRoot,
                    packageName + "_" + alternateVersion + ".json");
                string targetHash = Path.Combine(
                    packageRoot,
                    packageName + "_" + alternateVersion + ".hash");
                File.WriteAllBytes(targetBytes, patchedBytes);
                File.WriteAllText(targetJson, patchedJson, new UTF8Encoding(false));
                File.WriteAllText(
                    targetHash,
                    HashUtility.FileCRC32(targetBytes),
                    new UTF8Encoding(false));
            }

            private static byte[] ReplaceSingleOccurrence(
                byte[] source,
                byte[] expected,
                byte[] replacement,
                string description)
            {
                if (expected.Length != replacement.Length)
                {
                    throw new InvalidDataException(
                        description + " 的版本补丁不是等长替换。");
                }

                int match = -1;
                var matchCount = 0;
                for (var index = 0; index <= source.Length - expected.Length; index++)
                {
                    var equals = true;
                    for (var offset = 0; offset < expected.Length; offset++)
                    {
                        if (source[index + offset] != expected[offset])
                        {
                            equals = false;
                            break;
                        }
                    }

                    if (!equals)
                    {
                        continue;
                    }

                    match = index;
                    matchCount++;
                }

                if (matchCount != 1)
                {
                    throw new InvalidDataException(
                        $"{description} 中正式版本必须唯一命中，实际 {matchCount} 次。");
                }

                byte[] result = (byte[])source.Clone();
                Buffer.BlockCopy(replacement, 0, result, match, replacement.Length);
                return result;
            }

            private static string ReplaceSingleOccurrence(
                string source,
                string expected,
                string replacement,
                string description)
            {
                int first = source.IndexOf(expected, StringComparison.Ordinal);
                int last = source.LastIndexOf(expected, StringComparison.Ordinal);
                if (first < 0 || first != last)
                {
                    var count = first < 0 ? 0 : 2;
                    throw new InvalidDataException(
                        $"{description} 中正式版本必须唯一命中，实际至少 {count} 次。");
                }

                return source.Substring(0, first)
                    + replacement
                    + source.Substring(first + expected.Length);
            }

            private static void CopyDirectory(string sourceRoot, string targetRoot)
            {
                Directory.CreateDirectory(targetRoot);
                foreach (string sourceFile in Directory.GetFiles(
                             sourceRoot,
                             "*",
                             SearchOption.AllDirectories))
                {
                    string relative = sourceFile.Substring(sourceRoot.Length)
                        .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string targetFile = Path.Combine(targetRoot, relative);
                    string targetDirectory = Path.GetDirectoryName(targetFile);
                    if (string.IsNullOrWhiteSpace(targetDirectory))
                    {
                        throw new InvalidDataException("临时清单目标文件缺少父目录。");
                    }

                    Directory.CreateDirectory(targetDirectory);
                    File.Copy(sourceFile, targetFile, true);
                }
            }

            private static void DeleteTemporaryRoot(string temporaryRoot)
            {
                if (string.IsNullOrWhiteSpace(temporaryRoot)
                    || !Directory.Exists(temporaryRoot))
                {
                    return;
                }

                string allowedRoot = Path.GetFullPath(Path.Combine(
                    "Temp",
                    "Stage3RealConfigContentTransactions"));
                string resolved = Path.GetFullPath(temporaryRoot);
                if (!resolved.StartsWith(
                        allowedRoot + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(
                        "拒绝删除不属于阶段三真实事务测试的目录。");
                }

                Directory.Delete(resolved, true);
            }
        }

        private static string DescribeLedger(PackageVersionLedger ledger)
        {
            return string.Join(
                "\n",
                ledger.Snapshot().Select(record =>
                    record.packageName + "|"
                    + record.currentVersion + "|"
                    + record.previousStableVersion));
        }

        [Serializable]
        private sealed class TestConfigManifest
        {
            public string dataVersion = string.Empty;
            public string contentHash = string.Empty;
        }

        private sealed class RecordingLogService : ILogService
        {
            private readonly IBuildIdentityProvider identities;

            public RecordingLogService(IBuildIdentityProvider identities)
            {
                this.identities = identities
                    ?? throw new ArgumentNullException(nameof(identities));
            }

            public BuildIdentity Identity => identities.Current;

            public List<StructuredLogEvent> Events { get; } =
                new List<StructuredLogEvent>();

            public void Write(StructuredLogEvent logEvent)
            {
                if (logEvent != null)
                {
                    Events.Add(logEvent);
                }
            }

            public void Trace(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
            }

            public void Information(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
            }

            public void Warning(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
            }

            public void Error(
                Exception exception,
                string category,
                string operation,
                string correlationId = "")
            {
            }
        }
    }
}
