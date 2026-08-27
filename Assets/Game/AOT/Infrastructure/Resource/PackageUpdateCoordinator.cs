using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TGF.Game.Resource
{
    public readonly struct PackageUpdateRequest
    {
        public PackageUpdateRequest(ResourcePackageId packageId, string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                throw new ArgumentException("目标资源版本不能为空。", nameof(version));
            }

            PackageId = packageId;
            Version = version;
        }

        public ResourcePackageId PackageId { get; }

        public string Version { get; }
    }

    public interface IPackageUpdateBackend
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
    /// 在资源服务全局写门禁内完成整组清单切换与下载校验，再一次性提交版本指针。
    /// 任一失败会恢复全部已切换清单，业务加载不会观察到中间组合。
    /// </summary>
    public sealed class PackageUpdateCoordinator
    {
        private readonly IPackageUpdateBackend backend;
        private readonly PackageVersionLedger ledger;

        public PackageUpdateCoordinator(IPackageUpdateBackend backend, PackageVersionLedger ledger)
        {
            this.backend = backend ?? throw new ArgumentNullException(nameof(backend));
            this.ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        }

        public async UniTask<PackageUpdateResult> UpdateAtomicAsync(
            IReadOnlyList<PackageUpdateRequest> requests,
            IProgress<float> progress,
            CancellationToken token)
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

        public async UniTask RollbackAsync(ResourcePackageId id, CancellationToken token)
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
