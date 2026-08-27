using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Foundation
{
    public interface IFrameworkService
    {
        bool IsInitialized { get; }

        UniTask InitializeAsync(CancellationToken token);

        UniTask ShutdownAsync(CancellationToken token);
    }

    public interface IAssetLease : IDisposable
    {
        Guid LeaseId { get; }

        AssetId AssetId { get; }

        UnityEngine.Object AssetObject { get; }

        bool IsReleased { get; }
    }

    /// <summary>
    /// 资源租约负责把显式释放反馈给资源服务。
    /// </summary>
    public sealed class AssetLease<T> : IAssetLease
        where T : UnityEngine.Object
    {
        private readonly Action<IAssetLease> release;
        private int released;

        public AssetLease(Guid leaseId, AssetId assetId, T asset, Action<IAssetLease> release)
        {
            if (leaseId == Guid.Empty)
            {
                throw new ArgumentException("资源租约标识不能为空。", nameof(leaseId));
            }

            Asset = asset != null ? asset : throw new ArgumentNullException(nameof(asset));
            LeaseId = leaseId;
            AssetId = assetId;
            this.release = release ?? throw new ArgumentNullException(nameof(release));
        }

        public Guid LeaseId { get; }

        public AssetId AssetId { get; }

        public T Asset { get; }

        public UnityEngine.Object AssetObject => Asset;

        public bool IsReleased => Volatile.Read(ref released) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                release(this);
            }
        }
    }

    public interface ISceneLease : IDisposable
    {
        Guid LeaseId { get; }

        SceneId SceneId { get; }

        bool IsReleased { get; }
    }

    public sealed class SceneLease : ISceneLease
    {
        private readonly Action<ISceneLease> release;
        private int released;

        public SceneLease(Guid leaseId, SceneId sceneId, Action<ISceneLease> release)
        {
            if (leaseId == Guid.Empty)
            {
                throw new ArgumentException("场景租约标识不能为空。", nameof(leaseId));
            }

            LeaseId = leaseId;
            SceneId = sceneId;
            this.release = release ?? throw new ArgumentNullException(nameof(release));
        }

        public Guid LeaseId { get; }

        public SceneId SceneId { get; }

        public bool IsReleased => Volatile.Read(ref released) != 0;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                release(this);
            }
        }
    }

    public interface IResourceService : IFrameworkService
    {
        UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
            where T : UnityEngine.Object;

        UniTask<SceneLease> LoadSceneAsync(SceneId id, LoadSceneMode mode, CancellationToken token);

        UniTask DownloadAsync(
            ResourceDownloadPlan plan,
            IProgress<float> progress,
            CancellationToken token);

        void Release(IAssetLease lease);

        void Release(ISceneLease lease);
    }

    public interface IConfigService : IFrameworkService
    {
        string DataVersion { get; }

        UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token);
    }

    public enum NetworkConnectionState
    {
        Disabled = 0,
        Disconnected = 1,
        Connecting = 2,
        Connected = 3,
        Disconnecting = 4,
        Faulted = 5,
    }

    /// <summary>
    /// 阶段二只定义连接生命周期，不假设任何 TGF 协议、消息号或 DTO。
    /// </summary>
    public interface INetworkService : IFrameworkService
    {
        bool IsConfigured { get; }

        NetworkConnectionState State { get; }

        UniTask ConnectAsync(CancellationToken token);

        UniTask DisconnectAsync(CancellationToken token);
    }

    public interface ISaveService : IFrameworkService
    {
        UniTask<bool> ExistsAsync(SaveSlotId slotId, CancellationToken token);

        UniTask<byte[]> ReadAsync(SaveSlotId slotId, CancellationToken token);

        UniTask WriteAsync(SaveSlotId slotId, byte[] data, CancellationToken token);

        UniTask DeleteAsync(SaveSlotId slotId, CancellationToken token);
    }

    public interface IPlatformService : IFrameworkService
    {
        RuntimePlatformId Platform { get; }

        string Channel { get; }

        UniTask<LoginResult> LoginAsync(CancellationToken token);

        UniTask<PaymentResult> PayAsync(PaymentRequest request, CancellationToken token);

        void ReportEvent(AnalyticsEvent analyticsEvent);
    }

    public interface ILocalizationService : IFrameworkService
    {
        string CurrentLocale { get; }

        string GetText(string key);

        string GetText(string key, params object[] arguments);

        UniTask SetLocaleAsync(string localeCode, CancellationToken token);
    }

    public interface IAudioService : IFrameworkService
    {
        float GetBusVolume(AudioBus bus);

        void SetBusVolume(AudioBus bus, float volume);

        UniTask<AudioPlaybackHandle> PlayAsync(AudioPlayRequest request, CancellationToken token);

        bool Stop(AudioPlaybackHandle handle);
    }

    public interface IPerformanceService : IFrameworkService
    {
        bool EntitiesEnabled { get; }

        void Submit(SimulationCommandBatch commands);

        void Tick(float deltaTime);

        SimulationSnapshot GetLatestSnapshot();

        void Reset();
    }

    public interface ITelemetryService : IFrameworkService
    {
        void Report(TelemetryEvent telemetryEvent);
    }
}
