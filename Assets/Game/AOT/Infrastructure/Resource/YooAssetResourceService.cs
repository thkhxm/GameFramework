using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;
using UnityEngine.SceneManagement;
using YooAsset;

namespace TGF.Game.Resource
{
    /// <summary>
    /// YooAsset 2.3.19 的六包资源服务。业务层只能持有框架租约，不能取得 YooAsset 句柄。
    /// </summary>
    public sealed class YooAssetResourceService :
        IResourceService,
        IConfigPackageActivationVerifier
    {
        private enum AssetLoadScope
        {
            Public,
            ConfigContentTransaction,
            Startup,
        }

        private readonly Dictionary<ResourcePackageId, ResourcePackage> packages =
            new Dictionary<ResourcePackageId, ResourcePackage>();
        private readonly Dictionary<ResourcePackageId, string> activePackageVersions =
            new Dictionary<ResourcePackageId, string>();
        private readonly HashSet<ResourcePackageId> ownedPackages =
            new HashSet<ResourcePackageId>();
        private readonly Dictionary<Guid, AssetLeaseRecord> assetLeases =
            new Dictionary<Guid, AssetLeaseRecord>();
        private readonly Dictionary<Guid, SceneLeaseRecord> sceneLeases =
            new Dictionary<Guid, SceneLeaseRecord>();
        private readonly YooAssetRuntimeSettings settings;
        private readonly ILogService log;
        private readonly IBuildIdentityProvider identityProvider;
        private readonly PackageUpdateCoordinator updateCoordinator;
        private readonly IConfigContentPackageTransactionHost
            configContentTransactionHost;
        private readonly SemaphoreSlim packageMutationGate = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim lifecycleGate = new SemaphoreSlim(1, 1);
        private readonly ConfigContentTransactionReentrancyGuard
            configContentTransactionReentrancyGuard =
                new ConfigContentTransactionReentrancyGuard();
        private VerifiedCodePackage startupCodePackage;
        private bool ownsYooAssets;
        private bool isShuttingDown;
        private bool isFaulted;
        private int pendingHandleLoadCount;
        private int pendingSceneReleaseCount;

        public YooAssetResourceService(
            YooAssetRuntimeSettings settings,
            ILogService log,
            IBuildIdentityProvider identityProvider = null)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.identityProvider = identityProvider;
            updateCoordinator = new PackageUpdateCoordinator(
                new PackageUpdateBackend(this),
                settings.VersionLedger);
            configContentTransactionHost = new ConfigContentTransactionHostAdapter(this);
        }

        public bool IsInitialized { get; private set; }

        public int ActiveAssetLeaseCount => assetLeases.Count;

        public int ActiveSceneLeaseCount => sceneLeases.Count;

        public int PendingSceneReleaseCount => pendingSceneReleaseCount;

        /// <summary>
        /// Offline 只有当前 Player 的内置版本，禁止切换到任何远端或历史清单。
        /// </summary>
        public bool SupportsVersionSwitching => settings.Mode != ResourceRuntimeMode.Offline;

        /// <summary>
        /// 仅用于读取当前与上一稳定版本，程序集外不能取得账本写入能力。
        /// </summary>
        public IPackageVersionReader VersionLedger => settings.VersionLedger;

        internal IBuildIdentityProvider IdentityProvider => identityProvider;

        internal ILogService Log => log;

        internal IConfigContentPackageTransactionHost ConfigContentTransactionHost =>
            configContentTransactionHost;

        public string GetActivePackageVersion(ResourcePackageId packageId)
        {
            return activePackageVersions.TryGetValue(packageId, out var version)
                ? version
                : string.Empty;
        }

        public async UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            await lifecycleGate.WaitAsync(token);
            try
            {
                if (IsInitialized || packages.Count > 0)
                {
                    throw LifecycleFailure(
                        "Resource.Initialize",
                        FrameworkErrorCode.AlreadyInitialized,
                        "YooAsset 资源服务已初始化或仍持有未关闭的包。");
                }

                isShuttingDown = false;
                isFaulted = false;
                ownsYooAssets = !YooAssets.Initialized;
                if (ownsYooAssets)
                {
                    YooAssets.Initialize(new YooAssetLogAdapter(log));
                }

                try
                {
                    for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        var id = ResourcePackageCatalog.OrderedIds[index];
                        await InitializePackageAsync(id, token);
                    }

                    if (settings.Mode == ResourceRuntimeMode.EditorSimulate)
                    {
                        await ActivateEditorPackagesAsync(token);
                        UpdateIdentityFromLedgerIfComplete();
                    }
                    else if (settings.Mode == ResourceRuntimeMode.Offline)
                    {
                        await ActivateOfflinePackagesAsync(token);
                        UpdateIdentityFromLedgerIfComplete();
                    }
                    else
                    {
                        await ActivateBuiltInBaselineAsync(token);
                        await UpdateRemotePackagesWithFallbackAsync(token);
                    }

                    IsInitialized = true;
                    log.Information(
                        "Resource",
                        "Initialize",
                        "[STAGE3_YOOASSET_SIX_PACKAGES_READY] 六个 YooAsset 包已初始化。");
                }
                catch
                {
                    await DestroyOwnedPackagesAsync(CancellationToken.None);
                    throw;
                }
            }
            finally
            {
                lifecycleGate.Release();
            }
        }

        public async UniTask<AssetLease<T>> LoadAssetAsync<T>(
            AssetId id,
            CancellationToken token)
            where T : UnityEngine.Object
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Resource.LoadAsset");
            ResourceLocation location;
            try
            {
                location = ResourcePackageCatalog.Route(id);
            }
            catch (ArgumentException exception)
            {
                throw ResourceFailure(
                    "Resource.LoadAsset",
                    FrameworkErrorCode.InvalidArgument,
                    exception.Message,
                    exception);
            }

            return await LoadAssetCoreAsync<T>(id, location, token, AssetLoadScope.Public);
        }

        private async UniTask<AssetLease<T>> LoadAssetCoreAsync<T>(
            AssetId id,
            ResourceLocation location,
            CancellationToken token,
            AssetLoadScope scope)
            where T : UnityEngine.Object
        {
            token.ThrowIfCancellationRequested();
            AssetHandle handle;
            if (scope == AssetLoadScope.Public)
            {
                await packageMutationGate.WaitAsync(token);
            }

            try
            {
                // 启动校验在生命周期门禁内读取，其余入口保留运行态和关闭检查。
                if (scope != AssetLoadScope.Startup)
                {
                    EnsureInitialized("Resource.LoadAsset");
                }

                handle = packages[location.PackageId].LoadAssetAsync<T>(location.Address);
                pendingHandleLoadCount++;
            }
            finally
            {
                if (scope == AssetLoadScope.Public)
                {
                    packageMutationGate.Release();
                }
            }
            try
            {
                await AwaitHandleAsync(handle, token);
                var asset = handle.GetAssetObject<T>();
                if (asset == null)
                {
                    throw ResourceFailure(
                        "Resource.LoadAsset",
                        FrameworkErrorCode.AssetNotFound,
                        $"资源未返回期望类型：{id}。");
                }

                var lease = new AssetLease<T>(Guid.NewGuid(), id, asset, Release);
                assetLeases.Add(lease.LeaseId, new AssetLeaseRecord(lease, handle));
                return lease;
            }
            catch
            {
                handle.Release();
                throw;
            }
            finally
            {
                pendingHandleLoadCount--;
            }
        }

        public async UniTask<SceneLease> LoadSceneAsync(
            SceneId id,
            LoadSceneMode mode,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Resource.LoadScene");
            ResourceLocation location;
            try
            {
                location = ResourcePackageCatalog.Route(id);
            }
            catch (ArgumentException exception)
            {
                throw ResourceFailure(
                    "Resource.LoadScene",
                    FrameworkErrorCode.InvalidArgument,
                    exception.Message,
                    exception);
            }

            YooAsset.SceneHandle handle;
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.LoadScene");
                handle = packages[location.PackageId].LoadSceneAsync(location.Address, mode);
                pendingHandleLoadCount++;
            }
            finally
            {
                packageMutationGate.Release();
            }
            try
            {
                await AwaitHandleAsync(handle, token);
                if (!handle.SceneObject.IsValid() || !handle.SceneObject.isLoaded)
                {
                    throw ResourceFailure(
                        "Resource.LoadScene",
                        FrameworkErrorCode.SceneNotFound,
                        $"YooAsset 未加载有效场景：{id}。");
                }

                var lease = new SceneLease(Guid.NewGuid(), id, Release);
                sceneLeases.Add(
                    lease.LeaseId,
                    new SceneLeaseRecord(lease, handle, mode));
                return lease;
            }
            catch (OperationCanceledException)
            {
                TrackCancelledSceneCleanupAsync(handle)
                    .ForgetLogged(log, "Resource.CancelledSceneCleanup", "Resource");
                throw;
            }
            catch
            {
                handle.Release();
                throw;
            }
            finally
            {
                pendingHandleLoadCount--;
            }
        }

        public async UniTask DownloadAsync(
            ResourceDownloadPlan plan,
            IProgress<float> progress,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            ResourcePackageId id;
            try
            {
                id = ResourcePackageCatalog.ParsePackageName(plan.PackageName);
            }
            catch (ArgumentException exception)
            {
                throw ResourceFailure(
                    "Resource.Download",
                    FrameworkErrorCode.InvalidArgument,
                    exception.Message,
                    exception);
            }

            EnsureOrdinaryPackageMutationAllowed(id, "Resource.Download");
            EnsureNoConfigContentTransactionReentrancy("Resource.Download");
            EnsureVersionSwitchingAllowed("Resource.Download");
            EnsureInitialized("Resource.Download");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.Download");

                if (string.IsNullOrWhiteSpace(plan.Version))
                {
                    await DownloadPackageAsync(id, plan, progress, token);
                    return;
                }

                var baseline = RequireActivePackageVersion(id);
                try
                {
                    await ActivateManifestAsync(id, plan.Version, token);
                    await DownloadPackageAsync(id, plan, progress, token);
                    settings.VersionLedger.CommitStable(id, plan.Version);
                    UpdateIdentityFromLedgerIfComplete();
                }
                catch (Exception failure)
                {
                    try
                    {
                        await ActivateManifestAsync(id, baseline, CancellationToken.None);
                    }
                    catch (Exception restoreFailure)
                    {
                        if (await TryActivateCompleteFallbackAsync(CancellationToken.None))
                        {
                            UpdateIdentityFromLedgerIfComplete();
                            throw;
                        }

                        var aggregate = new AggregateException(
                            $"资源包 {id} 下载失败，且无法恢复原活动清单 {baseline}。",
                            failure,
                            restoreFailure);
                        EnterFaultedState(
                            aggregate,
                            "Resource.Download",
                            "资源下载失败且无法恢复完整六包组合。");
                        throw ResourceFailure(
                            "Resource.Download",
                            FrameworkErrorCode.OperationFailed,
                            "资源下载失败且无法恢复完整六包组合，资源服务已进入故障态。",
                            aggregate);
                    }

                    throw;
                }
            }
            catch (OperationCanceledException)
            {
                log.Warning(
                    "Resource.Update",
                    "DownloadCancelled",
                    $"资源下载被调用方取消；package={plan?.PackageName ?? string.Empty}；version={plan?.Version ?? string.Empty}。");
                throw;
            }
            catch (Exception exception)
            {
                log.Error(
                    exception,
                    "Resource.Update",
                    "DownloadFailed",
                    plan?.PackageName ?? string.Empty);
                throw;
            }
            finally
            {
                packageMutationGate.Release();
            }
        }

        public UniTask<PackageUpdateResult> UpdateAtomicAsync(
            IReadOnlyList<PackageUpdateRequest> requests,
            IProgress<float> progress,
            CancellationToken token)
        {
            EnsureOrdinaryPackageRequestsAllowed(requests, "Resource.UpdateAtomic");
            EnsureNoConfigContentTransactionReentrancy("Resource.UpdateAtomic");
            EnsureVersionSwitchingAllowed("Resource.UpdateAtomic");
            return UpdateAtomicCoreAsync(requests, progress, token);
        }

        /// <summary>
        /// ConfigPackage 必须经由配置与普通资源组合事务切换，不能由一般资源 API 单独激活。
        /// 此方法仅供同程序集测试验证公共入口的拒绝规则。
        /// </summary>
        internal static void EnsureOrdinaryPackageMutationAllowed(
            ResourcePackageId packageId,
            string operation)
        {
            if (packageId != ResourcePackageId.Config)
            {
                return;
            }

            throw ResourceFailure(
                operation,
                FrameworkErrorCode.InvalidArgument,
                "ConfigPackage 不允许通过一般资源更新、下载或回滚入口操作；必须使用配置与普通资源组合事务。");
        }

        internal static void EnsureOrdinaryPackageRequestsAllowed(
            IReadOnlyList<PackageUpdateRequest> requests,
            string operation)
        {
            if (requests == null)
            {
                return;
            }

            for (var index = 0; index < requests.Count; index++)
            {
                EnsureOrdinaryPackageMutationAllowed(requests[index].PackageId, operation);
            }
        }

        private void EnsureNoConfigContentTransactionReentrancy(string operation)
        {
            if (!configContentTransactionReentrancyGuard.IsEnteredByCurrentContext)
            {
                return;
            }

            throw ResourceFailure(
                operation,
                FrameworkErrorCode.LifecycleFailure,
                "配置与内容事务的同步身份回调不允许重入一般资源写操作；"
                + "已在等待全局资源门禁前拒绝，避免自我死锁。");
        }

        private void EnsureVersionSwitchingAllowed(string operation)
        {
            if (SupportsVersionSwitching)
            {
                return;
            }

            throw ResourceFailure(
                operation,
                FrameworkErrorCode.InvalidArgument,
                "Offline 模式只允许当前 Player 的内置六包基线，禁止下载、更新、回滚或激活历史清单。");
        }

        private async UniTask<PackageUpdateResult> UpdateAtomicCoreAsync(
            IReadOnlyList<PackageUpdateRequest> requests,
            IProgress<float> progress,
            CancellationToken token)
        {
            EnsureInitialized("Resource.UpdateAtomic");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.UpdateAtomic");
                var result = await updateCoordinator.UpdateAtomicAsync(requests, progress, token);
                if (result.Succeeded)
                {
                    UpdateIdentityFromLedgerIfComplete();

                    log.Information(
                        "Resource.Update",
                        "AtomicUpdateSucceeded",
                        $"六包原子更新完成；requestCount={requests?.Count ?? 0}。");
                    return result;
                }

                if (result.RolledBack)
                {
                    log.Warning(
                        "Resource.Update",
                        "AtomicUpdateRolledBack",
                        $"六包原子更新失败并已回滚；package={result.FailedPackage}。");
                    return result;
                }

                if (await TryActivateCompleteFallbackAsync(CancellationToken.None))
                {
                    UpdateIdentityFromLedgerIfComplete();
                    log.Warning(
                        "Resource.Update",
                        "AtomicUpdateFallbackActivated",
                        $"六包原子更新失败，已激活完整回退组合；package={result.FailedPackage}。");
                    return PackageUpdateResult.Failed(
                        result.FailedPackage ?? ResourcePackageCatalog.OrderedIds[0],
                        true,
                        result.Failure);
                }

                EnterFaultedState(
                    result.Failure,
                    "Resource.UpdateAtomic",
                    "原子更新失败且无法恢复完整六包组合。");
                throw ResourceFailure(
                    "Resource.UpdateAtomic",
                    FrameworkErrorCode.OperationFailed,
                    "原子更新失败且无法恢复完整六包组合，资源服务已进入故障态。",
                    result.Failure);
            }
            finally
            {
                packageMutationGate.Release();
            }
        }

        private async UniTask<T> ExecuteConfigContentTransactionAsync<T>(
                IReadOnlyList<PackageUpdateRequest> requests,
                Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask>
                    captureConfigBaselineAsync,
                Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask<T>>
                    validateAndPublishAsync,
                Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask>
                    restoreConfigBaselineAsync,
                CancellationToken token)
        {
            if (captureConfigBaselineAsync == null)
            {
                throw new ArgumentNullException(nameof(captureConfigBaselineAsync));
            }

            if (validateAndPublishAsync == null)
            {
                throw new ArgumentNullException(nameof(validateAndPublishAsync));
            }

            if (restoreConfigBaselineAsync == null)
            {
                throw new ArgumentNullException(nameof(restoreConfigBaselineAsync));
            }

            EnsureVersionSwitchingAllowed("Resource.ConfigContentTransaction");
            token.ThrowIfCancellationRequested();
            ConfigContentResourceTransactionContext baseline = null;
            var configBaselineCaptured = false;
            IDisposable transactionLease = configContentTransactionReentrancyGuard.Enter();
            var mutationGateAcquired = false;
            try
            {
                await packageMutationGate.WaitAsync(token);
                mutationGateAcquired = true;

                EnsureInitialized("Resource.ConfigContentTransaction");
                baseline = CaptureConfigContentTransactionBaseline(requests);
                await captureConfigBaselineAsync(baseline, token);
                configBaselineCaptured = true;

                PackageUpdateResult update = await updateCoordinator.UpdateAtomicAsync(
                    requests,
                    null,
                    token);
                if (!update.Succeeded)
                {
                    throw new InvalidOperationException(
                        "ConfigPackage 与 ContentPackage 原子激活失败。",
                        update.Failure);
                }

                VerifyConfigContentActiveVersions(
                    baseline.TargetConfigPackageVersion,
                    baseline.TargetContentPackageVersion,
                    "远端资源包激活后");
                baseline.ResourceIdentityVersion = GetResourceIdentityVersionFromLedger();
                if (string.IsNullOrWhiteSpace(baseline.ResourceIdentityVersion))
                {
                    throw new InvalidOperationException(
                        "ConfigPackage 与 ContentPackage 已激活，但资源账本无法计算完整身份版本。");
                }

                return await validateAndPublishAsync(baseline, token);
            }
            catch (Exception exception)
            {
                Exception resourceRestoreFailure = null;
                Exception configRestoreFailure = null;
                if (baseline != null)
                {
                    try
                    {
                        await RestoreConfigContentTransactionBaselineAsync(baseline);
                    }
                    catch (Exception restoreException)
                    {
                        resourceRestoreFailure = restoreException;
                    }

                    if (configBaselineCaptured)
                    {
                        try
                        {
                            await restoreConfigBaselineAsync(baseline, CancellationToken.None);
                        }
                        catch (Exception restoreException)
                        {
                            configRestoreFailure = restoreException;
                        }
                    }
                }

                if (resourceRestoreFailure != null || configRestoreFailure != null)
                {
                    var failures = new List<Exception> { exception };
                    if (resourceRestoreFailure != null)
                    {
                        failures.Add(resourceRestoreFailure);
                    }

                    if (configRestoreFailure != null)
                    {
                        failures.Add(configRestoreFailure);
                    }

                    EnterFaultedState(
                        new AggregateException(failures),
                        "Resource.ConfigContentTransaction",
                        "ConfigPackage 与 ContentPackage 事务失败且无法恢复精确起点。");
                    throw new AggregateException(
                        "ConfigPackage 与 ContentPackage 事务失败，且无法恢复精确起点。",
                        failures);
                }

                log.Warning(
                    "Resource.ConfigContentTransaction",
                    "ConfigContentTransactionRolledBack",
                    "ConfigPackage 与 ContentPackage 事务被拒绝，资源清单、账本与配置快照已恢复到事务起点。");

                throw;
            }
            finally
            {
                if (mutationGateAcquired)
                {
                    packageMutationGate.Release();
                }

                transactionLease.Dispose();
            }
        }

        internal async UniTask<AssetLease<TextAsset>>
            LoadConfigAssetDuringConfigContentTransactionAsync(
                AssetId id,
                CancellationToken token)
        {
            if (!configContentTransactionReentrancyGuard.IsEnteredByCurrentContext)
            {
                throw new InvalidOperationException(
                    "ConfigPackage 内部读取只能在已持有全局资源写门禁的事务中执行。");
            }

            ResourceLocation location = ResourcePackageCatalog.Route(id);
            if (location.PackageId != ResourcePackageId.Config)
            {
                throw new InvalidOperationException("配置事务期间只允许读取 ConfigPackage。");
            }

            return await LoadAssetCoreAsync<TextAsset>(id, location, token, AssetLoadScope.ConfigContentTransaction);
        }

        private ConfigContentResourceTransactionContext
            CaptureConfigContentTransactionBaseline(
                IReadOnlyList<PackageUpdateRequest> requests)
        {
            if (requests == null || requests.Count != 2)
            {
                throw new ArgumentException(
                    "ConfigPackage 与 ContentPackage 事务必须且只能包含两个更新请求。",
                    nameof(requests));
            }

            string targetConfigVersion = null;
            string targetContentVersion = null;
            for (var index = 0; index < requests.Count; index++)
            {
                PackageUpdateRequest request = requests[index];
                if (request.PackageId == ResourcePackageId.Config
                    && targetConfigVersion == null)
                {
                    targetConfigVersion = request.Version;
                    continue;
                }

                if (request.PackageId == ResourcePackageId.Content
                    && targetContentVersion == null)
                {
                    targetContentVersion = request.Version;
                    continue;
                }

                throw new ArgumentException(
                    "ConfigPackage 与 ContentPackage 事务请求包含重复或无关资源包。",
                    nameof(requests));
            }

            if (string.IsNullOrWhiteSpace(targetConfigVersion)
                || string.IsNullOrWhiteSpace(targetContentVersion))
            {
                throw new ArgumentException(
                    "ConfigPackage 与 ContentPackage 事务缺少目标版本。",
                    nameof(requests));
            }

            string baselineResourceIdentityVersion = GetResourceIdentityVersionFromLedger();
            if (string.IsNullOrWhiteSpace(baselineResourceIdentityVersion))
            {
                throw new InvalidOperationException(
                    "ConfigPackage 与 ContentPackage 事务起点缺少完整资源账本身份。");
            }

            return new ConfigContentResourceTransactionContext(
                RequireActivePackageVersion(ResourcePackageId.Config),
                RequireActivePackageVersion(ResourcePackageId.Content),
                targetConfigVersion,
                targetContentVersion,
                baselineResourceIdentityVersion,
                settings.VersionLedger.CaptureTransactionSnapshot());
        }

        private async UniTask RestoreConfigContentTransactionBaselineAsync(
            ConfigContentResourceTransactionContext baseline)
        {
            Exception manifestRestoreFailure = null;
            try
            {
                await ActivateManifestAsync(
                    ResourcePackageId.Content,
                    baseline.ContentPackageVersion,
                    CancellationToken.None);
                await ActivateManifestAsync(
                    ResourcePackageId.Config,
                    baseline.ConfigPackageVersion,
                    CancellationToken.None);
            }
            catch (Exception exception)
            {
                manifestRestoreFailure = exception;
            }

            Exception ledgerRestoreFailure = null;
            try
            {
                settings.VersionLedger.RestoreTransactionSnapshot(baseline.LedgerSnapshot);
            }
            catch (Exception exception)
            {
                ledgerRestoreFailure = exception;
            }

            if (manifestRestoreFailure != null || ledgerRestoreFailure != null)
            {
                var failures = new List<Exception>();
                if (manifestRestoreFailure != null)
                {
                    failures.Add(manifestRestoreFailure);
                }

                if (ledgerRestoreFailure != null)
                {
                    failures.Add(ledgerRestoreFailure);
                }

                throw new AggregateException(
                    "ConfigPackage 与 ContentPackage 事务无法精确恢复资源清单或账本。",
                    failures);
            }

            VerifyConfigContentActiveVersions(
                baseline.ConfigPackageVersion,
                baseline.ContentPackageVersion,
                "事务回滚后");
        }

        private void VerifyConfigContentActiveVersions(
            string configPackageVersion,
            string contentPackageVersion,
            string phase)
        {
            if (!string.Equals(
                    GetActivePackageVersion(ResourcePackageId.Config),
                    configPackageVersion,
                    StringComparison.Ordinal)
                || !string.Equals(
                    GetActivePackageVersion(ResourcePackageId.Content),
                    contentPackageVersion,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    phase + " ConfigPackage 或 ContentPackage 的活动清单版本不一致。");
            }
        }

        public async UniTask RollbackAsync(ResourcePackageId id, CancellationToken token)
        {
            EnsureOrdinaryPackageMutationAllowed(id, "Resource.Rollback");
            EnsureNoConfigContentTransactionReentrancy("Resource.Rollback");
            EnsureVersionSwitchingAllowed("Resource.Rollback");
            EnsureInitialized("Resource.Rollback");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.Rollback");
                try
                {
                    await updateCoordinator.RollbackAsync(id, token);
                    UpdateIdentityFromLedgerIfComplete();
                    var active = settings.VersionLedger.Get(id);
                    log.Information(
                        "Resource.Update",
                        "RollbackSucceeded",
                        $"资源包显式回滚完成；package={id}；version={active.currentVersion}。");
                }
                catch (Exception exception)
                {
                    log.Error(
                        exception,
                        "Resource.Update",
                        "RollbackFailed",
                        id.ToString());
                    if (await TryActivateCompleteFallbackAsync(CancellationToken.None))
                    {
                        UpdateIdentityFromLedgerIfComplete();
                        throw;
                    }

                    EnterFaultedState(
                        exception,
                        "Resource.Rollback",
                        "显式回滚失败且无法恢复完整六包组合。");
                    throw ResourceFailure(
                        "Resource.Rollback",
                        FrameworkErrorCode.OperationFailed,
                        "显式回滚失败且无法恢复完整六包组合，资源服务已进入故障态。",
                        exception);
                }
            }
            finally
            {
                packageMutationGate.Release();
            }
        }

        public async UniTask<string> RequestLatestVersionAsync(
            ResourcePackageId id,
            CancellationToken token)
        {
            EnsureNoConfigContentTransactionReentrancy("Resource.RequestVersion");
            EnsureVersionSwitchingAllowed("Resource.RequestVersion");
            EnsureInitialized("Resource.RequestVersion");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.RequestVersion");
                var operation = packages[id].RequestPackageVersionAsync();
                await AwaitOperationAsync(operation, "Resource.RequestVersion", token);
                return RequireSafeManifestVersion(
                    id,
                    operation.PackageVersion,
                    "Resource.RequestVersion");
            }
            finally
            {
                packageMutationGate.Release();
            }
        }

        public void Release(IAssetLease lease)
        {
            if (lease == null || !assetLeases.TryGetValue(lease.LeaseId, out var record))
            {
                return;
            }

            if (!lease.IsReleased)
            {
                lease.Dispose();
                return;
            }

            assetLeases.Remove(lease.LeaseId);
            record.Handle.Release();
        }

        public void Release(ISceneLease lease)
        {
            if (lease == null || !sceneLeases.TryGetValue(lease.LeaseId, out var record))
            {
                return;
            }

            if (!lease.IsReleased)
            {
                lease.Dispose();
                return;
            }

            sceneLeases.Remove(lease.LeaseId);
            TrackSceneReleaseAsync(record)
                .ForgetLogged(log, "Resource.ReleaseScene", "Resource");
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            await lifecycleGate.WaitAsync(token);
            var mutationGateAcquired = false;
            try
            {
                if (!IsInitialized && packages.Count == 0)
                {
                    isFaulted = false;
                    return;
                }

                // 先拒绝新工作，再等待已经进入全局写门禁的操作自然结束。
                isShuttingDown = true;
                await packageMutationGate.WaitAsync(token);
                mutationGateAcquired = true;
                IsInitialized = false;

                // 已创建的资源句柄可能仍在等待底层异步操作，必须先让它们收敛。
                await UniTask.WaitUntil(() => pendingHandleLoadCount == 0);

                var assets = new List<AssetLeaseRecord>(assetLeases.Values);
                assetLeases.Clear();
                for (var index = 0; index < assets.Count; index++)
                {
                    assets[index].Handle.Release();
                    assets[index].Lease.Dispose();
                }

                var scenes = new List<SceneLeaseRecord>(sceneLeases.Values);
                sceneLeases.Clear();
                for (var index = 0; index < scenes.Count; index++)
                {
                    scenes[index].Lease.Dispose();
                    await ReleaseSceneHandleAsync(scenes[index]);
                }

                // 一旦开始销毁就必须完整结束，避免取消留下半关闭的全局 YooAssets 状态。
                await UniTask.WaitUntil(() => pendingSceneReleaseCount == 0);
                await DestroyOwnedPackagesAsync(CancellationToken.None);
                isFaulted = false;
            }
            finally
            {
                if (mutationGateAcquired)
                {
                    packageMutationGate.Release();
                }

                isShuttingDown = false;
                lifecycleGate.Release();
            }
        }

        private async UniTask InitializePackageAsync(ResourcePackageId id, CancellationToken token)
        {
            var name = ResourcePackageCatalog.GetPackageName(id);
            var package = YooAssets.TryGetPackage(name);
            if (package != null)
            {
                throw LifecycleFailure(
                    "Resource.InitializePackage",
                    FrameworkErrorCode.AlreadyInitialized,
                    $"YooAsset 已存在同名包 {name}；无法证明其文件系统与当前运行模式一致，拒绝复用。");
            }

            package = YooAssets.CreatePackage(name);
            ownedPackages.Add(id);
            packages.Add(id, package);
            var operation = package.InitializeAsync(CreateInitializeParameters(id));
            await AwaitOperationAsync(operation, "Resource.InitializePackage", token);
        }

        private async UniTask ActivateEditorPackagesAsync(CancellationToken token)
        {
            var activated = new Dictionary<ResourcePackageId, string>(
                ResourcePackageCatalog.OrderedIds.Count);
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                // EditorSimulate 初始化只挂载模拟文件系统，仍需显式激活本次构建清单。
                token.ThrowIfCancellationRequested();
                var id = ResourcePackageCatalog.OrderedIds[index];
                var name = ResourcePackageCatalog.GetPackageName(id);
                var packageRoot = settings.EditorPackageRootResolver(id);
                var versionPath = Path.Combine(packageRoot, name + ".version");
                if (!File.Exists(versionPath))
                {
                    throw new FileNotFoundException(
                        $"EditorSimulate 包缺少版本文件：{versionPath}。",
                        versionPath);
                }

                var editorVersion = File.ReadAllText(versionPath, Encoding.UTF8);

                await ActivateManifestAsync(id, editorVersion, token);
                activated.Add(id, editorVersion);
            }

            settings.CommitCompletePackageVersions(activated);
        }

        private async UniTask ActivateOfflinePackagesAsync(CancellationToken token)
        {
            // Offline 首启必须先从内置文件系统请求版本，再显式激活对应清单。
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var id = ResourcePackageCatalog.OrderedIds[index];
                var operation = packages[id].RequestPackageVersionAsync();
                await AwaitOperationAsync(operation, "Resource.RequestBuiltInVersion", token);
                settings.ValidateRequestedBuiltInVersion(operation.PackageVersion);
            }

            // Offline 只有内置文件系统，没有可承载历史远端 bundle 的缓存文件系统。
            // 因此必须严格激活当前 Player 的六包版本，不能让持久化账本选中旧清单。
            await ActivateBuiltInBaselineAsync(token);
        }

        private async UniTask ActivateBuiltInBaselineAsync(CancellationToken token)
        {
            // Host 会在文件系统初始化时把内置 hash/manifest 复制进 Cache；
            // Web 的远端服务则把这个精确版本映射到 StreamingAssets。
            var activated = new Dictionary<ResourcePackageId, string>(
                ResourcePackageCatalog.OrderedIds.Count);
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var id = ResourcePackageCatalog.OrderedIds[index];
                await ActivateManifestAsync(id, settings.BuiltInResourceVersion, token);
                activated.Add(id, settings.BuiltInResourceVersion);
            }

            settings.CommitBuiltInBaselinePackageVersions(activated);
            log.Information(
                "Resource",
                "BuiltInBaseline",
                "[STAGE3_BUILTIN_BASELINE_READY] 已严格激活 Player 内置六包基线。");
        }

        private async UniTask UpdateRemotePackagesWithFallbackAsync(CancellationToken token)
        {
            try
            {
                var requests = new List<PackageUpdateRequest>(
                    ResourcePackageCatalog.OrderedIds.Count);
                for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
                {
                    var id = ResourcePackageCatalog.OrderedIds[index];
                    var operation = packages[id].RequestPackageVersionAsync();
                    await AwaitOperationAsync(operation, "Resource.RequestVersion", token);
                    requests.Add(new PackageUpdateRequest(id, operation.PackageVersion));
                }

                await ActivateStartupGroupAsync(requests, token);
                UpdateIdentityFromLedgerIfComplete();
                log.Information(
                    "Resource",
                    "RemoteUpdate",
                    "[STAGE3_REMOTE_ATOMIC_UPDATE_OK] 远端六包与代码兼容性已通过校验并提交。");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception remoteFailure)
            {
                try
                {
                    await ActivateStartupFallbackAsync(token);
                }
                catch (Exception fallbackFailure) when (!(fallbackFailure is OperationCanceledException))
                {
                    throw ResourceFailure(
                        "Resource.RemoteUpdate", FrameworkErrorCode.OperationFailed,
                        "远端候选、缓存与内置六包都无法通过启动校验。",
                        new AggregateException(remoteFailure, fallbackFailure));
                }

                UpdateIdentityFromLedgerIfComplete();
                if (remoteFailure is FrameworkOperationException codeFailure
                    && codeFailure.Operation == "HotUpdate.Load")
                {
                    log.Warning(
                        "HotUpdate",
                        "CodePackageRollbackSucceeded",
                        $"[STAGE3_CODE_HASH_ROLLBACK] 候选代码包校验失败，已重新校验整组六包。{codeFailure.Message}");
                }

                log.Warning(
                    "Resource",
                    "RemoteUpdateFallback",
                    "[STAGE3_MANIFEST_FALLBACK] 远端更新失败，已恢复并校验完整启动组合。");
            }
        }

        private async UniTask ActivateStartupFallbackAsync(CancellationToken token)
        {
            foreach (var group in settings.GetStartupFallbackGroups())
            {
                try
                {
                    if (group.All(request => request.Version == settings.BuiltInResourceVersion))
                    {
                        await ActivateBuiltInStartupFallbackAsync(token);
                    }
                    else
                    {
                        await ActivateStartupGroupAsync(group, token);
                    }
                    return;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    var operation = (exception as FrameworkOperationException)?.Operation ?? exception.GetType().Name;
                    log.Warning("Resource", "CachedGroupRejected", $"缓存组合未通过启动校验，失败步骤为 {operation}。");
                }
            }

            await ActivateBuiltInStartupFallbackAsync(token);
        }

        private async UniTask ActivateBuiltInStartupFallbackAsync(CancellationToken token)
        {
            // 内置语言包只随 Player 提供默认语言，首次离线启动不应请求其他语言。
            await ActivateBuiltInBaselineAsync(token);
            var verified = await ReadStartupCodeAsync(token);
            token.ThrowIfCancellationRequested();
            settings.CommitCompletePackageVersions(activePackageVersions);
            startupCodePackage = verified;
        }

        private async UniTask ActivateStartupGroupAsync(
            IReadOnlyList<PackageUpdateRequest> requests,
            CancellationToken token)
        {
            VerifiedCodePackage verified = null;
            var result = await updateCoordinator.UpdateAtomicAsync(
                requests, null, token, async verificationToken =>
                {
                    verified = await ReadStartupCodeAsync(verificationToken);
                });
            if (!result.Succeeded)
            {
                throw result.Failure;
            }

            startupCodePackage = verified;
        }

        private UniTask<VerifiedCodePackage> ReadStartupCodeAsync(CancellationToken token)
        {
            return VerifiedCodePackage.ReadAsync(
                (id, loadToken) => LoadAssetCoreAsync<TextAsset>(
                    id, ResourcePackageCatalog.Route(id), loadToken,
                    AssetLoadScope.Startup),
                RequireActivePackageVersion(ResourcePackageId.Code),
                token);
        }

        internal VerifiedCodePackage TakeStartupCodePackage()
        {
            if (!IsInitialized || isShuttingDown || isFaulted)
            {
                return null;
            }

            var prepared = startupCodePackage;
            startupCodePackage = null;
            return prepared?.Descriptor.codeVersion == GetActivePackageVersion(ResourcePackageId.Code)
                ? prepared
                : null;
        }

        private async UniTask<bool> TryActivateCompleteFallbackAsync(CancellationToken token)
        {
            var activated = new Dictionary<ResourcePackageId, string>(
                ResourcePackageCatalog.OrderedIds.Count);
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var id = ResourcePackageCatalog.OrderedIds[index];
                var candidates = settings.GetFallbackManifestCandidates(id);
                var packageActivated = false;
                for (var candidateIndex = 0; candidateIndex < candidates.Count; candidateIndex++)
                {
                    try
                    {
                        var version = candidates[candidateIndex];
                        await ActivateManifestAsync(id, version, token);
                        activated.Add(id, version);
                        packageActivated = true;
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // 当前候选不可用时继续尝试上一稳定版本和 Player 内置版本。
                    }
                }

                if (!packageActivated)
                {
                    return false;
                }
            }

            // 只有六个包全部成功激活后才允许账本发生一次原子写入。
            settings.CommitCompletePackageVersions(activated);
            return true;
        }

        private InitializeParameters CreateInitializeParameters(ResourcePackageId id)
        {
            switch (settings.Mode)
            {
                case ResourceRuntimeMode.EditorSimulate:
                {
                    var root = settings.EditorPackageRootResolver(id);
                    if (string.IsNullOrWhiteSpace(root))
                    {
                        throw new InvalidOperationException(
                            $"未生成 {ResourcePackageCatalog.GetPackageName(id)} 的 EditorSimulate 包目录。");
                    }

                    return new EditorSimulateModeParameters
                    {
                        BundleLoadingMaxConcurrency = settings.DownloadConcurrency,
                        AutoUnloadBundleWhenUnused = true,
                        EditorFileSystemParameters =
                            FileSystemParameters.CreateDefaultEditorFileSystemParameters(root),
                    };
                }
                case ResourceRuntimeMode.Offline:
                    return new OfflinePlayModeParameters
                    {
                        BundleLoadingMaxConcurrency = settings.DownloadConcurrency,
                        AutoUnloadBundleWhenUnused = true,
                        BuildinFileSystemParameters =
                            FileSystemParameters.CreateDefaultBuildinFileSystemParameters(),
                    };
                case ResourceRuntimeMode.Host:
                {
                    var remote = CreateRemoteServices(id);
                    var builtIn = FileSystemParameters
                        .CreateDefaultBuildinFileSystemParameters();
                    builtIn.AddParameter(
                        FileSystemParametersDefine.COPY_BUILDIN_PACKAGE_MANIFEST,
                        true);
                    return new HostPlayModeParameters
                    {
                        BundleLoadingMaxConcurrency = settings.DownloadConcurrency,
                        AutoUnloadBundleWhenUnused = true,
                        BuildinFileSystemParameters = builtIn,
                        CacheFileSystemParameters =
                            FileSystemParameters.CreateDefaultCacheFileSystemParameters(remote),
                    };
                }
                case ResourceRuntimeMode.Web:
                {
                    var remote = CreateRemoteServices(id);
                    return new WebPlayModeParameters
                    {
                        BundleLoadingMaxConcurrency = settings.DownloadConcurrency,
                        AutoUnloadBundleWhenUnused = true,
                        WebServerFileSystemParameters =
                            FileSystemParameters.CreateDefaultWebServerFileSystemParameters(),
                        WebRemoteFileSystemParameters =
                            FileSystemParameters.CreateDefaultWebRemoteFileSystemParameters(remote),
                    };
                }
                default:
                    throw new ArgumentOutOfRangeException();
            }
        }

        private void UpdateIdentityFromLedgerIfComplete()
        {
            if (identityProvider == null)
            {
                return;
            }

            string version = GetResourceIdentityVersionFromLedger();
            if (!string.IsNullOrWhiteSpace(version))
            {
                UpdateResourceIdentity(version);
            }
        }

        private string GetResourceIdentityVersionFromLedger()
        {
            var versions = new string[ResourcePackageCatalog.OrderedIds.Count];
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                versions[index] = settings.VersionLedger
                    .Get(ResourcePackageCatalog.OrderedIds[index])
                    .currentVersion;
                if (string.IsNullOrWhiteSpace(versions[index]))
                {
                    return string.Empty;
                }
            }

            var first = versions[0];
            var allEqual = true;
            for (var index = 1; index < versions.Length; index++)
            {
                allEqual &= string.Equals(first, versions[index], StringComparison.Ordinal);
            }

            if (allEqual)
            {
                return first;
            }

            var canonical = new StringBuilder(256);
            for (var index = 0; index < versions.Length; index++)
            {
                canonical.Append(ResourcePackageCatalog.OrderedIds[index])
                    .Append('=')
                    .Append(versions[index])
                    .Append('\n');
            }

            var aggregate = Sha256Utility.Compute(Encoding.UTF8.GetBytes(canonical.ToString()));
            return "mixed-" + aggregate.Substring(0, 24);
        }

        private void UpdateResourceIdentity(string version)
        {
            if (identityProvider == null || string.IsNullOrWhiteSpace(version))
            {
                return;
            }

            identityProvider.UpdateVersions(resourceVersion: version);
        }

        private YooAssetRemoteServices CreateRemoteServices(ResourcePackageId id)
        {
            var packageName = ResourcePackageCatalog.GetPackageName(id);
            if (settings.Mode == ResourceRuntimeMode.Web)
            {
                return new YooAssetRemoteServices(
                    settings.GetPrimaryPackageUrl(id),
                    settings.GetFallbackPackageUrl(id),
                    packageName,
                    settings.BuiltInResourceVersion,
                    GetWebBuiltInPackageRoot(packageName));
            }

            return new YooAssetRemoteServices(
                settings.GetPrimaryPackageUrl(id),
                settings.GetFallbackPackageUrl(id));
        }

        private static string GetWebBuiltInPackageRoot(string packageName)
        {
            var root = Application.streamingAssetsPath.Replace('\\', '/').TrimEnd('/');
            var yooFolder = YooAssetSettingsData.GetDefaultYooFolderName();
            if (!string.IsNullOrWhiteSpace(yooFolder))
            {
                root += "/" + yooFolder.Trim('/');
            }

            return root + "/" + packageName;
        }

        private async UniTask ActivateManifestAsync(
            ResourcePackageId id,
            string version,
            CancellationToken token)
        {
            version = RequireSafeManifestVersion(id, version, "Resource.UpdateManifest");

            var operation = packages[id].UpdatePackageManifestAsync(version);
            await AwaitOperationAsync(operation, "Resource.UpdateManifest", token);
            activePackageVersions[id] = version;
        }

        private static string RequireSafeManifestVersion(
            ResourcePackageId id,
            string version,
            string operation)
        {
            try
            {
                return ResourcePackageVersionContract.RequireSafe(version, nameof(version));
            }
            catch (ArgumentException exception)
            {
                throw ResourceFailure(
                    operation,
                    FrameworkErrorCode.InvalidArgument,
                    $"资源包 {ResourcePackageCatalog.GetPackageName(id)} 返回或请求了不安全的清单版本。",
                    exception);
            }
        }

        private string RequireActivePackageVersion(ResourcePackageId id)
        {
            if (!activePackageVersions.TryGetValue(id, out var version)
                || string.IsNullOrWhiteSpace(version))
            {
                throw ResourceFailure(
                    "Resource.ActiveManifest",
                    FrameworkErrorCode.OperationFailed,
                    $"资源包 {ResourcePackageCatalog.GetPackageName(id)} 尚未激活清单。");
            }

            return version;
        }

        private async UniTask DownloadPackageAsync(
            ResourcePackageId id,
            ResourceDownloadPlan plan,
            IProgress<float> progress,
            CancellationToken token)
        {
            ResourceDownloaderOperation downloader;
            if (plan != null && plan.Tags.Count > 0)
            {
                var tags = new string[plan.Tags.Count];
                for (var index = 0; index < tags.Length; index++)
                {
                    tags[index] = plan.Tags[index];
                }

                downloader = packages[id].CreateResourceDownloader(
                    tags,
                    settings.DownloadConcurrency,
                    settings.DownloadRetryCount);
            }
            else
            {
                downloader = packages[id].CreateResourceDownloader(
                    settings.DownloadConcurrency,
                    settings.DownloadRetryCount);
            }

            if (plan != null)
            {
                if (plan.FileCount > 0 && plan.FileCount != downloader.TotalDownloadCount)
                {
                    throw ResourceFailure(
                        "Resource.Download",
                        FrameworkErrorCode.InvalidArgument,
                        $"下载文件数与计划不一致：计划 {plan.FileCount}，实际 {downloader.TotalDownloadCount}。");
                }

                if (plan.TotalBytes > 0 && plan.TotalBytes != downloader.TotalDownloadBytes)
                {
                    throw ResourceFailure(
                        "Resource.Download",
                        FrameworkErrorCode.InvalidArgument,
                        $"下载字节数与计划不一致：计划 {plan.TotalBytes}，实际 {downloader.TotalDownloadBytes}。");
                }
            }

            if (downloader.TotalDownloadCount == 0)
            {
                progress?.Report(1f);
                return;
            }

            downloader.DownloadUpdateCallback = data => progress?.Report(data.Progress);
            downloader.BeginDownload();
            using (token.Register(downloader.CancelDownload))
            {
                await AwaitOperationAsync(downloader, "Resource.Download", token);
                progress?.Report(1f);
            }
        }

        private static async UniTask AwaitHandleAsync(HandleBase handle, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var task = handle.Task;
            if (task == null)
            {
                throw new InvalidOperationException("YooAsset 句柄无效，无法等待加载结果。");
            }

            var cancelled = false;
            try
            {
                await task.AsUniTask().AttachExternalCancellation(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cancelled = true;
                // YooAsset 句柄没有统一取消 API，必须等待真实操作结束后再释放句柄。
                await task.AsUniTask();
            }

            if (cancelled)
            {
                throw new OperationCanceledException(token);
            }

            if (handle.Status != EOperationStatus.Succeed)
            {
                throw ResourceFailure(
                    "Resource.Load",
                    FrameworkErrorCode.OperationFailed,
                    $"YooAsset 加载失败：{handle.LastError}。");
            }
        }

        private static async UniTask AwaitOperationAsync(
            AsyncOperationBase operation,
            string operationName,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var task = operation.Task;
            if (task == null)
            {
                throw new InvalidOperationException("YooAsset 操作无效，无法等待完成状态。");
            }

            var cancelled = false;
            try
            {
                await task.AsUniTask().AttachExternalCancellation(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                cancelled = true;
                // 清单操作没有公开取消 API；先等待它落定，调用方才能安全补偿。
                await task.AsUniTask();
            }

            if (cancelled)
            {
                throw new OperationCanceledException(token);
            }

            if (operation.Status != EOperationStatus.Succeed)
            {
                throw ResourceFailure(
                    operationName,
                    FrameworkErrorCode.OperationFailed,
                    $"YooAsset 操作失败：{operation.Error}。");
            }
        }

        private static async UniTask CleanupCancelledSceneAsync(YooAsset.SceneHandle handle)
        {
            if (!handle.IsDone && handle.Task != null)
            {
                await handle.Task.AsUniTask();
            }

            if (handle.IsValid && handle.Status == EOperationStatus.Succeed)
            {
                var unload = handle.UnloadAsync();
                await unload.Task.AsUniTask();
            }
            else if (handle.IsValid)
            {
                handle.Release();
            }
        }

        private async UniTask TrackCancelledSceneCleanupAsync(YooAsset.SceneHandle handle)
        {
            pendingSceneReleaseCount++;
            try
            {
                await CleanupCancelledSceneAsync(handle);
            }
            finally
            {
                pendingSceneReleaseCount--;
            }
        }

        private async UniTask TrackSceneReleaseAsync(SceneLeaseRecord record)
        {
            pendingSceneReleaseCount++;
            try
            {
                await ReleaseSceneHandleAsync(record);
            }
            finally
            {
                pendingSceneReleaseCount--;
            }
        }

        private static async UniTask ReleaseSceneHandleAsync(SceneLeaseRecord record)
        {
            if (!record.Handle.IsValid)
            {
                return;
            }

            if (record.Mode == LoadSceneMode.Additive && record.Handle.SceneObject.isLoaded)
            {
                var operation = record.Handle.UnloadAsync();
                await operation.Task.AsUniTask();
                return;
            }

            record.Handle.Release();
        }

        private async UniTask DestroyOwnedPackagesAsync(CancellationToken token)
        {
            for (var index = ResourcePackageCatalog.OrderedIds.Count - 1; index >= 0; index--)
            {
                token.ThrowIfCancellationRequested();
                var id = ResourcePackageCatalog.OrderedIds[index];
                if (!ownedPackages.Contains(id) || !packages.TryGetValue(id, out var package))
                {
                    continue;
                }

                var operation = package.DestroyAsync();
                await AwaitOperationAsync(operation, "Resource.DestroyPackage", token);
                YooAssets.RemovePackage(package);
            }

            startupCodePackage = null;
            packages.Clear();
            activePackageVersions.Clear();
            ownedPackages.Clear();
            if (ownsYooAssets && YooAssets.Initialized && YooAssets.GetAllPackages().Count == 0)
            {
                YooAssets.Destroy();
            }

            ownsYooAssets = false;
        }

        private void EnsureInitialized(string operation)
        {
            if (isFaulted)
            {
                throw ResourceFailure(
                    operation,
                    FrameworkErrorCode.OperationFailed,
                    "YooAsset 资源服务处于故障态，必须先完整关闭后再重新初始化。");
            }

            if (isShuttingDown)
            {
                throw LifecycleFailure(
                    operation,
                    FrameworkErrorCode.StateTransitionRejected,
                    "YooAsset 资源服务正在关闭，拒绝启动新操作。");
            }

            if (!IsInitialized)
            {
                throw LifecycleFailure(
                    operation,
                    FrameworkErrorCode.NotInitialized,
                    "YooAsset 资源服务尚未初始化。");
            }
        }

        private void EnterFaultedState(
            Exception exception,
            string operation,
            string message)
        {
            isFaulted = true;
            log.Error(
                exception ?? new InvalidOperationException(message),
                "Resource",
                operation);
        }

        private static FrameworkOperationException LifecycleFailure(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(FrameworkErrorCategory.Lifecycle, code, message));
        }

        private static FrameworkOperationException ResourceFailure(
            string operation,
            FrameworkErrorCode code,
            string message,
            Exception inner = null)
        {
            var failure = new FrameworkFailure(FrameworkErrorCategory.Resource, code, message);
            return inner == null
                ? new FrameworkOperationException(operation, failure)
                : new FrameworkOperationException(operation, failure, inner);
        }

        /// <summary>
        /// 仅在 Resource 程序集内把清单切换能力交给更新协调器，外部无法取得此适配器。
        /// </summary>
        private sealed class PackageUpdateBackend : IPackageUpdateBackend
        {
            private readonly YooAssetResourceService owner;

            public PackageUpdateBackend(YooAssetResourceService owner)
            {
                this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            }

            public string GetActiveVersion(ResourcePackageId packageId)
            {
                return owner.GetActivePackageVersion(packageId);
            }

            public async UniTask ActivateManifestAsync(
                ResourcePackageId packageId,
                string version,
                CancellationToken token)
            {
                await owner.ActivateManifestAsync(packageId, version, token);
            }

            public async UniTask DownloadAndVerifyAsync(
                ResourcePackageId packageId,
                IProgress<float> progress,
                CancellationToken token)
            {
                await owner.DownloadPackageAsync(packageId, null, progress, token);
            }
        }

        /// <summary>
        /// 仅在 Resource 程序集内把长事务入口交给受控协调器，避免公开类型直接实现内部事务接口。
        /// </summary>
        private sealed class ConfigContentTransactionHostAdapter :
            IConfigContentPackageTransactionHost
        {
            private readonly YooAssetResourceService owner;

            public ConfigContentTransactionHostAdapter(YooAssetResourceService owner)
            {
                this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            }

            public string GetActivePackageVersion(ResourcePackageId packageId)
            {
                return owner.GetActivePackageVersion(packageId);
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
                return await owner.ExecuteConfigContentTransactionAsync(
                    requests,
                    captureConfigBaselineAsync,
                    validateAndPublishAsync,
                    restoreConfigBaselineAsync,
                    token);
            }
        }

        private readonly struct AssetLeaseRecord
        {
            public AssetLeaseRecord(IAssetLease lease, AssetHandle handle)
            {
                Lease = lease;
                Handle = handle;
            }

            public IAssetLease Lease { get; }

            public AssetHandle Handle { get; }
        }

        private readonly struct SceneLeaseRecord
        {
            public SceneLeaseRecord(
                SceneLease lease,
                YooAsset.SceneHandle handle,
                LoadSceneMode mode)
            {
                Lease = lease;
                Handle = handle;
                Mode = mode;
            }

            public SceneLease Lease { get; }

            public YooAsset.SceneHandle Handle { get; }

            public LoadSceneMode Mode { get; }
        }

        private sealed class YooAssetLogAdapter : YooAsset.ILogger
        {
            private readonly ILogService log;

            public YooAssetLogAdapter(ILogService log)
            {
                this.log = log;
            }

            public void Log(string message) =>
                log.Trace("Resource.YooAsset", "Runtime", message ?? string.Empty);

            public void Warning(string message) =>
                log.Warning("Resource.YooAsset", "Runtime", message ?? string.Empty);

            public void Error(string message) =>
                log.Write(new StructuredLogEvent(
                    LogSeverity.Error,
                    "Resource.YooAsset",
                    "Runtime",
                    message ?? string.Empty,
                    string.Empty));

            public void Exception(Exception exception) =>
                log.Error(exception, "Resource.YooAsset", "Runtime");
        }
    }
}
