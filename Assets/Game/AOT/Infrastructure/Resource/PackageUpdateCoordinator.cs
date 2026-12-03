using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;

namespace TGF.Game.Resource
{
    public readonly struct PackageUpdateRequest
    {
        public PackageUpdateRequest(ResourcePackageId packageId, string version)
        {
            PackageId = packageId;
            Version = ResourcePackageVersionContract.RequireSafe(version, nameof(version));
        }

        public ResourcePackageId PackageId { get; }

        public string Version { get; }
    }

    internal interface IPackageUpdateBackend
    {
        string GetActiveVersion(ResourcePackageId packageId);

        UniTask ActivateManifestAsync(
            ResourcePackageId packageId,
            string version,
            CancellationToken token);

        UniTask DownloadAndVerifyAsync(
            ResourcePackageId packageId,
            IProgress<float> progress,
            CancellationToken token);
    }

    public sealed class PackageUpdateResult
    {
        private PackageUpdateResult(
            bool succeeded,
            bool rolledBack,
            ResourcePackageId? failedPackage,
            Exception failure)
        {
            Succeeded = succeeded;
            RolledBack = rolledBack;
            FailedPackage = failedPackage;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public bool RolledBack { get; }

        public ResourcePackageId? FailedPackage { get; }

        public Exception Failure { get; }

        public static PackageUpdateResult Success() =>
            new PackageUpdateResult(true, false, null, null);

        public static PackageUpdateResult Failed(
            ResourcePackageId failedPackage,
            bool rolledBack,
            Exception failure) =>
            new PackageUpdateResult(false, rolledBack, failedPackage, failure);
    }

    /// <summary>
    /// Resource 程序集内部的 ConfigPackage 与 ContentPackage 事务还原点。
    /// </summary>
    internal sealed class ConfigContentResourceTransactionContext
    {
        internal ConfigContentResourceTransactionContext(
            string configPackageVersion,
            string contentPackageVersion,
            string targetConfigPackageVersion,
            string targetContentPackageVersion,
            string baselineResourceIdentityVersion,
            PackageVersionLedgerTransactionSnapshot ledgerSnapshot)
        {
            ConfigPackageVersion = configPackageVersion ?? string.Empty;
            ContentPackageVersion = contentPackageVersion ?? string.Empty;
            TargetConfigPackageVersion = targetConfigPackageVersion ?? string.Empty;
            TargetContentPackageVersion = targetContentPackageVersion ?? string.Empty;
            BaselineResourceIdentityVersion = baselineResourceIdentityVersion ?? string.Empty;
            LedgerSnapshot = ledgerSnapshot ?? throw new ArgumentNullException(nameof(ledgerSnapshot));
        }

        internal string ConfigPackageVersion { get; }

        internal string ContentPackageVersion { get; }

        internal string TargetConfigPackageVersion { get; }

        internal string TargetContentPackageVersion { get; }

        internal string BaselineResourceIdentityVersion { get; }

        internal PackageVersionLedgerTransactionSnapshot LedgerSnapshot { get; }

        internal string ResourceIdentityVersion { get; set; }
    }

    /// <summary>
    /// 不向程序集外暴露的受控事务主机。它在同一资源写门禁内覆盖激活、配置校验与精确恢复。
    /// </summary>
    internal interface IConfigContentPackageTransactionHost : IConfigPackageActivationVerifier
    {
        UniTask<T> ExecuteConfigContentTransactionAsync<T>(
            IReadOnlyList<PackageUpdateRequest> requests,
            Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask>
                captureConfigBaselineAsync,
            Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask<T>>
                validateAndPublishAsync,
            Func<ConfigContentResourceTransactionContext, CancellationToken, UniTask>
                restoreConfigBaselineAsync,
            CancellationToken token);
    }

    /// <summary>
    /// 在等待资源写门禁之前拒绝嵌套的 ConfigPackage 与 ContentPackage 事务。
    /// 若先等待同一门禁，身份回调等同步重入路径可能造成自我等待。
    /// </summary>
    internal sealed class ConfigContentTransactionReentrancyGuard
    {
        private readonly AsyncLocal<int> currentContextDepth = new AsyncLocal<int>();
        private int active;

        internal bool IsActive => Volatile.Read(ref active) == 1;

        internal bool IsEnteredByCurrentContext => currentContextDepth.Value > 0;

        internal IDisposable Enter()
        {
            if (IsEnteredByCurrentContext)
            {
                throw new InvalidOperationException(
                    "ConfigPackage 与 ContentPackage 事务在同一异步上下文中发生重入。"
                    + "拒绝等待自身持有的资源写门禁。");
            }

            if (Interlocked.CompareExchange(ref active, 1, 0) != 0)
            {
                throw new InvalidOperationException(
                    "ConfigPackage 与 ContentPackage 事务发生重入，拒绝等待自身持有的资源写门禁。");
            }

            currentContextDepth.Value = 1;
            return new Lease(this);
        }

        private void Exit()
        {
            currentContextDepth.Value = 0;
            Interlocked.Exchange(ref active, 0);
        }

        private sealed class Lease : IDisposable
        {
            private ConfigContentTransactionReentrancyGuard owner;

            internal Lease(ConfigContentTransactionReentrancyGuard owner)
            {
                this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            }

            public void Dispose()
            {
                ConfigContentTransactionReentrancyGuard current = Interlocked.Exchange(
                    ref owner,
                    null);
                current?.Exit();
            }
        }
    }

    /// <summary>
    /// 在资源服务全局写门禁内完成整组清单切换与下载校验，再一次性提交版本指针。
    /// 任一失败会恢复全部已切换清单，业务加载不会观察到中间组合。
    /// </summary>
    internal sealed class PackageUpdateCoordinator
    {
        private readonly IPackageUpdateBackend backend;
        private readonly PackageVersionLedger ledger;

        internal PackageUpdateCoordinator(IPackageUpdateBackend backend, PackageVersionLedger ledger)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        }

        internal async UniTask<PackageUpdateResult> UpdateAtomicAsync(
            IReadOnlyList<PackageUpdateRequest> requests,
            IProgress<float> progress,
            CancellationToken token,
            Func<CancellationToken, UniTask> verifyStartupCode = null)
        {
            if (requests == null)
            {
                throw new ArgumentNullException(nameof(requests));
            }

            if (requests.Count == 0)
            {
                progress?.Report(1f);
                return PackageUpdateResult.Success();
            }

            ValidateUniquePackages(requests);
            var baselines = new Dictionary<ResourcePackageId, string>();
            var switched = new List<ResourcePackageId>();
            ResourcePackageId? activePackage = null;

            try
            {
                for (var index = 0; index < requests.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var request = requests[index];
                    activePackage = request.PackageId;
                    baselines[request.PackageId] = backend.GetActiveVersion(request.PackageId);
                    // 清单操作没有公开取消 API；开始切换前先登记，取消或失败时必须幂等恢复。
                    switched.Add(request.PackageId);
                    await backend.ActivateManifestAsync(
                        request.PackageId,
                        request.Version,
                        token);

                    var progressIndex = index;
                    var itemProgress = new Progress<float>(value =>
                    {
                        var clamped = Math.Max(0f, Math.Min(1f, value));
                        progress?.Report((progressIndex + clamped) / requests.Count);
                    });
                    await backend.DownloadAndVerifyAsync(
                        request.PackageId,
                        itemProgress,
                        token);
                }

                var versions = new Dictionary<ResourcePackageId, string>();
                for (var index = 0; index < requests.Count; index++)
                {
                    versions.Add(requests[index].PackageId, requests[index].Version);
                }

                if (verifyStartupCode != null)
                {
                    activePackage = ResourcePackageId.Code;
                    await verifyStartupCode(token);
                }

                token.ThrowIfCancellationRequested();
                ledger.CommitAtomic(versions);
                progress?.Report(1f);
                return PackageUpdateResult.Success();
            }
            catch (OperationCanceledException exception)
            {
                var rolledBack = await RestoreAsync(switched, baselines);
                if (!rolledBack)
                {
                    return PackageUpdateResult.Failed(
                        activePackage ?? requests[0].PackageId,
                        false,
                        exception);
                }

                throw;
            }
            catch (Exception exception)
            {
                var rolledBack = await RestoreAsync(switched, baselines);
                return PackageUpdateResult.Failed(
                    activePackage ?? requests[0].PackageId,
                    rolledBack,
                    exception);
            }
        }

        internal async UniTask RollbackAsync(ResourcePackageId id, CancellationToken token)
        {
            var version = ledger.RequireRollbackVersion(id);
            var baseline = backend.GetActiveVersion(id);
            if (string.IsNullOrWhiteSpace(baseline))
            {
                throw new InvalidOperationException(
                    $"资源包 {id} 没有可补偿的活动清单，拒绝执行显式回滚。");
            }

            try
            {
                await backend.ActivateManifestAsync(id, version, token);
                await backend.DownloadAndVerifyAsync(id, null, token);
                ledger.MarkRollback(id);
            }
            catch (Exception failure)
            {
                try
                {
                    await backend.ActivateManifestAsync(
                        id,
                        baseline,
                        CancellationToken.None);
                }
                catch (Exception restoreFailure)
                {
                    throw new AggregateException(
                        $"资源包 {id} 回滚失败，且无法恢复原活动清单 {baseline}。",
                        failure,
                        restoreFailure);
                }

                throw;
            }
        }

        private static void ValidateUniquePackages(IReadOnlyList<PackageUpdateRequest> requests)
        {
            var found = new HashSet<ResourcePackageId>();
            for (var index = 0; index < requests.Count; index++)
            {
                if (!found.Add(requests[index].PackageId))
                {
                    throw new ArgumentException(
                        $"原子更新组包含重复资源包：{requests[index].PackageId}。",
                        nameof(requests));
                }
            }
        }

        private async UniTask<bool> RestoreAsync(
            IReadOnlyList<ResourcePackageId> switched,
            IReadOnlyDictionary<ResourcePackageId, string> baselines)
        {
            var restored = true;
            for (var index = switched.Count - 1; index >= 0; index--)
            {
                var id = switched[index];
                var baseline = baselines[id];
                if (string.IsNullOrWhiteSpace(baseline))
                {
                    restored = false;
                    continue;
                }

                try
                {
                    await backend.ActivateManifestAsync(id, baseline, CancellationToken.None);
                }
                catch
                {
                    restored = false;
                }
            }

            return restored;
        }
    }
}
