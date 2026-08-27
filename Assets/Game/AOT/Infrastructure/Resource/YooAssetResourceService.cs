using System;
using System.Collections.Generic;
using System.IO;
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
    public sealed class YooAssetResourceService : IResourceService, IPackageUpdateBackend
    {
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
        private readonly SemaphoreSlim packageMutationGate = new SemaphoreSlim(1, 1);
        private readonly SemaphoreSlim lifecycleGate = new SemaphoreSlim(1, 1);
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
            updateCoordinator = new PackageUpdateCoordinator(this, settings.VersionLedger);
        }

        public bool IsInitialized { get; private set; }

        public int ActiveAssetLeaseCount => assetLeases.Count;

        public int ActiveSceneLeaseCount => sceneLeases.Count;

        public int PendingSceneReleaseCount => pendingSceneReleaseCount;

        public PackageVersionLedger VersionLedger => settings.VersionLedger;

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
                    }
                    else if (settings.Mode == ResourceRuntimeMode.Offline)
                    {
                        await ActivateOfflinePackagesAsync(token);
                    }
                    else
                    {
                        await ActivateBuiltInBaselineAsync(token);
                        await UpdateRemotePackagesWithFallbackAsync(token);
                    }

                    UpdateIdentityFromLedgerIfComplete();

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

            AssetHandle handle;
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.LoadAsset");
                handle = packages[location.PackageId].LoadAssetAsync<T>(location.Address);
                pendingHandleLoadCount++;
            }
            finally
            {
                packageMutationGate.Release();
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
            EnsureInitialized("Resource.Download");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.Download");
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
            finally
            {
                packageMutationGate.Release();
            }
        }

        public async UniTask<PackageUpdateResult> UpdateAtomicAsync(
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
                    return result;
                }

                if (result.RolledBack)
                {
                    return result;
                }

                if (await TryActivateCompleteFallbackAsync(CancellationToken.None))
                {
                    UpdateIdentityFromLedgerIfComplete();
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

        public async UniTask RollbackAsync(ResourcePackageId id, CancellationToken token)
        {
            EnsureInitialized("Resource.Rollback");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.Rollback");
                try
                {
                    await updateCoordinator.RollbackAsync(id, token);
                    UpdateIdentityFromLedgerIfComplete();
                }
                catch (Exception exception)
                {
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
            EnsureInitialized("Resource.RequestVersion");
            await packageMutationGate.WaitAsync(token);
            try
            {
                EnsureInitialized("Resource.RequestVersion");
                var operation = packages[id].RequestPackageVersionAsync();
                await AwaitOperationAsync(operation, "Resource.RequestVersion", token);
                if (string.IsNullOrWhiteSpace(operation.PackageVersion))
                {
                    throw ResourceFailure(
                        "Resource.RequestVersion",
                        FrameworkErrorCode.OperationFailed,
                        $"资源包 {ResourcePackageCatalog.GetPackageName(id)} 未返回有效版本。");
                }

                return operation.PackageVersion;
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

        async UniTask IPackageUpdateBackend.ActivateManifestAsync(
            ResourcePackageId packageId,
            string version,
            CancellationToken token)
        {
            await ActivateManifestAsync(packageId, version, token);
        }

        string IPackageUpdateBackend.GetActiveVersion(ResourcePackageId packageId)
        {
            return activePackageVersions.TryGetValue(packageId, out var version)
                ? version
                : string.Empty;
        }

        async UniTask IPackageUpdateBackend.DownloadAndVerifyAsync(
            ResourcePackageId packageId,
            IProgress<float> progress,
            CancellationToken token)
        {
            await DownloadPackageAsync(packageId, null, progress, token);
        }

        private async UniTask InitializePackageAsync(ResourcePackageId id, CancellationToken token)
        {
            var name = ResourcePackageCatalog.GetPackageName(id);
            var package = YooAssets.TryGetPackage(name);
            if (package == null)
            {
                package = YooAssets.CreatePackage(name);
                ownedPackages.Add(id);
            }

            packages.Add(id, package);
            if (package.InitializeStatus == EOperationStatus.Succeed)
            {
                return;
            }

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

                var editorVersion = File.ReadAllText(versionPath, Encoding.UTF8).Trim();
                if (string.IsNullOrWhiteSpace(editorVersion))
                {
                    throw new InvalidDataException(
                        $"EditorSimulate 包版本为空：{versionPath}。");
                }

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

            if (!await TryActivateCompleteFallbackAsync(token))
            {
                throw ResourceFailure(
                    "Resource.OfflineManifest",
                    FrameworkErrorCode.OperationFailed,
                    "Offline 模式无法为六个包激活完整的当前、上一稳定或内置清单组合。");
            }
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

            settings.CommitCompletePackageVersions(activated);
            log.Information(
                "Resource",
                "BuiltInBaseline",
                "[STAGE3_BUILTIN_BASELINE_READY] Host/Web 已激活 Player 内置六包基线。");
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

                var result = await updateCoordinator.UpdateAtomicAsync(requests, null, token);
                if (!result.Succeeded)
                {
                    throw result.Failure ?? new InvalidOperationException("六包原子更新失败。");
                }

                UpdateIdentityFromLedgerIfComplete();

                log.Information(
                    "Resource",
                    "RemoteUpdate",
                    "[STAGE3_REMOTE_ATOMIC_UPDATE_OK] 六包远端清单已完整下载、校验并原子提交版本指针。");
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                if (!await TryActivateCompleteFallbackAsync(CancellationToken.None))
                {
                    throw ResourceFailure(
                        "Resource.RemoteUpdate",
                        FrameworkErrorCode.OperationFailed,
                        "远端更新失败，且六个包无法完整回退到当前、上一稳定或内置清单。",
                        exception);
                }

                log.Warning(
                    "Resource",
                    "RemoteUpdateFallback",
                    "[STAGE3_MANIFEST_FALLBACK] 远端更新失败，已恢复可用的稳定清单组合。");
            }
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

            var versions = new string[ResourcePackageCatalog.OrderedIds.Count];
            for (var index = 0; index < ResourcePackageCatalog.OrderedIds.Count; index++)
            {
                versions[index] = settings.VersionLedger
                    .Get(ResourcePackageCatalog.OrderedIds[index])
                    .currentVersion;
                if (string.IsNullOrWhiteSpace(versions[index]))
                {
                    return;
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
                UpdateResourceIdentity(first);
                return;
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
            UpdateResourceIdentity("mixed-" + aggregate.Substring(0, 24));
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
            if (string.IsNullOrWhiteSpace(version))
            {
                throw new ArgumentException("资源清单版本不能为空。", nameof(version));
            }

            var operation = packages[id].UpdatePackageManifestAsync(version);
            await AwaitOperationAsync(operation, "Resource.UpdateManifest", token);
            activePackageVersions[id] = version;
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
