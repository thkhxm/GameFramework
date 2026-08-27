using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Resource
{
    /// <summary>
    /// 阶段二使用的最小资源适配器。它不调用 Resources.Load，也不伪装远端下载能力。
    /// </summary>
    public sealed class BootstrapResourceService : IResourceService
    {
        private readonly Dictionary<AssetId, UnityEngine.Object> registeredAssets =
            new Dictionary<AssetId, UnityEngine.Object>();
        private readonly Dictionary<Guid, IAssetLease> assetLeases =
            new Dictionary<Guid, IAssetLease>();
        private readonly Dictionary<Guid, SceneLeaseRecord> sceneLeases =
            new Dictionary<Guid, SceneLeaseRecord>();
        private readonly ILogService log;

        public BootstrapResourceService(ILogService log)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public bool IsInitialized { get; private set; }

        public int ActiveAssetLeaseCount => assetLeases.Count;

        public int ActiveSceneLeaseCount => sceneLeases.Count;

        public void RegisterBootstrapAsset(AssetId id, UnityEngine.Object asset)
        {
            ValidateId(id, "Resource.RegisterBootstrapAsset");
            if (asset == null)
            {
                throw new ArgumentNullException(nameof(asset));
            }

            if (IsInitialized)
            {
                throw LifecycleException(
                    "Resource.RegisterBootstrapAsset",
                    FrameworkErrorCode.AlreadyInitialized,
                    "启动资源注册必须在资源服务初始化前完成。");
            }

            registeredAssets[id] = asset;
        }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            return UniTask.CompletedTask;
        }

        public UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
            where T : UnityEngine.Object
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Resource.LoadAsset");
            ValidateId(id, "Resource.LoadAsset");

            if (!registeredAssets.TryGetValue(id, out var asset) || asset == null)
            {
                throw new FrameworkOperationException(
                    "Resource.LoadAsset",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Resource,
                        FrameworkErrorCode.AssetNotFound,
                        $"启动资源不存在：{id}。"));
            }

            if (!(asset is T typedAsset))
            {
                throw new FrameworkOperationException(
                    "Resource.LoadAsset",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Resource,
                        FrameworkErrorCode.InvalidArgument,
                        $"资源 {id} 的类型为 {asset.GetType().Name}，不能作为 {typeof(T).Name} 加载。"));
            }

            var lease = new AssetLease<T>(Guid.NewGuid(), id, typedAsset, Release);
            assetLeases.Add(lease.LeaseId, lease);
            return UniTask.FromResult(lease);
        }

        public async UniTask<SceneLease> LoadSceneAsync(
            SceneId id,
            LoadSceneMode mode,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Resource.LoadScene");
            ValidateId(id, "Resource.LoadScene");

            if (!Application.CanStreamedLevelBeLoaded(id.Value))
            {
                throw new FrameworkOperationException(
                    "Resource.LoadScene",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Resource,
                        FrameworkErrorCode.SceneNotFound,
                        $"构建场景不可加载：{id}。"));
            }

            var operation = SceneManager.LoadSceneAsync(id.Value, mode);
            if (operation == null)
            {
                throw new FrameworkOperationException(
                    "Resource.LoadScene",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Resource,
                        FrameworkErrorCode.OperationFailed,
                        $"Unity 未创建场景 {id} 的加载操作。"));
            }

            await operation.ToUniTask(cancellationToken: token);
            var lease = new SceneLease(Guid.NewGuid(), id, Release);
            sceneLeases.Add(lease.LeaseId, new SceneLeaseRecord(lease, mode));
            return lease;
        }

        public UniTask DownloadAsync(
            ResourceDownloadPlan plan,
            IProgress<float> progress,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Resource.Download");
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (plan.IsEmpty)
            {
                progress?.Report(1f);
                return UniTask.CompletedTask;
            }

            throw new FrameworkOperationException(
                "Resource.Download",
                new FrameworkFailure(
                    FrameworkErrorCategory.Resource,
                    FrameworkErrorCode.DownloadUnavailable,
                    "Bootstrap 资源适配器不提供远端下载；阶段三将由 YooAsset 实现该能力。"));
        }

        public void Release(IAssetLease lease)
        {
            if (lease == null || !assetLeases.ContainsKey(lease.LeaseId))
            {
                return;
            }

            if (!lease.IsReleased)
            {
                lease.Dispose();
                return;
            }

            assetLeases.Remove(lease.LeaseId);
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
            if (record.Mode != LoadSceneMode.Additive)
            {
                return;
            }

            var scene = SceneManager.GetSceneByName(record.Lease.SceneId.Value);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                return;
            }

            var operation = SceneManager.UnloadSceneAsync(scene);
            if (operation != null)
            {
                operation.ToUniTask().ForgetLogged(log, "Resource.UnloadScene", "Resource");
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            var assets = new List<IAssetLease>(assetLeases.Values);
            foreach (var lease in assets)
            {
                lease.Dispose();
            }

            var scenes = new List<SceneLeaseRecord>(sceneLeases.Values);
            foreach (var record in scenes)
            {
                record.Lease.Dispose();
            }

            assetLeases.Clear();
            sceneLeases.Clear();
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private void EnsureInitialized(string operation)
        {
            if (!IsInitialized)
            {
                throw LifecycleException(
                    operation,
                    FrameworkErrorCode.NotInitialized,
                    "资源服务尚未初始化。");
            }
        }

        private static void ValidateId(AssetId id, string operation)
        {
            if (!id.IsValid)
            {
                throw ValidationException(operation, "资源标识不能为空。");
            }
        }

        private static void ValidateId(SceneId id, string operation)
        {
            if (!id.IsValid)
            {
                throw ValidationException(operation, "场景标识不能为空。");
            }
        }

        private static FrameworkOperationException ValidationException(string operation, string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(
                    FrameworkErrorCategory.Validation,
                    FrameworkErrorCode.InvalidArgument,
                    message));
        }

        private static FrameworkOperationException LifecycleException(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(FrameworkErrorCategory.Lifecycle, code, message));
        }

        private readonly struct SceneLeaseRecord
        {
            public SceneLeaseRecord(SceneLease lease, LoadSceneMode mode)
            {
                Lease = lease;
                Mode = mode;
            }

            public SceneLease Lease { get; }

            public LoadSceneMode Mode { get; }
        }
    }
}
