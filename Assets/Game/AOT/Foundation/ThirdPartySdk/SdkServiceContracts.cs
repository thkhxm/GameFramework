using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;

namespace TGF.Game.Foundation
{
    public interface ISdkCapabilityService : IFrameworkService
    {
        SdkCapabilityState State { get; }

        bool IsAvailable { get; }
    }

    public interface IAuthenticationService : ISdkCapabilityService
    {
        IReadOnlyList<SdkProviderId> ProviderIds { get; }

        UniTask<AuthenticationResult> AuthenticateAsync(
            AuthenticationRequest request,
            CancellationToken token);
    }

    /// <summary>
    /// 只供认证 adapter 实现的中立 SPI，不得暴露厂商回调、配置或原生对象。
    /// </summary>
    public interface IAuthenticationProviderAdapter : ISdkCapabilityService
    {
        SdkProviderId ProviderId { get; }

        UniTask<AuthenticationResult> AuthenticateAsync(
            AuthenticationRequest request,
            CancellationToken token);
    }

    public interface IAdvertisementService : ISdkCapabilityService
    {
        SdkProviderId ProviderId { get; }

        UniTask<AdvertisementLoadResult> LoadAsync(
            AdvertisementLoadRequest request,
            CancellationToken token);

        UniTask<AdvertisementShowResult> ShowAsync(
            AdvertisementHandle handle,
            CancellationToken token);
    }

    /// <summary>
    /// adapter 必须在原生 present 已不可撤回的提交点调用 TryCommit。
    /// 返回 false 时不得再发起展示，晚到回调只能清理 adapter 自有资源。
    /// </summary>
    public interface IAdvertisementPresentationCommit
    {
        bool TryCommit();
    }

    /// <summary>
    /// 只供广告 adapter 实现的中立 SPI，不得暴露厂商广告对象。
    /// </summary>
    public interface IAdvertisementProviderAdapter : ISdkCapabilityService
    {
        SdkProviderId ProviderId { get; }

        UniTask<AdvertisementLoadResult> LoadAsync(
            AdvertisementLoadRequest request,
            CancellationToken token);

        UniTask<AdvertisementShowResult> ShowAsync(
            AdvertisementHandle handle,
            IAdvertisementPresentationCommit presentationCommit,
            CancellationToken token);
    }

    public interface IAnalyticsService : ISdkCapabilityService
    {
        IReadOnlyList<SdkProviderId> SinkProviderIds { get; }

        AnalyticsEnqueueResult Enqueue(AnalyticsEvent analyticsEvent);

        UniTask<AnalyticsFlushResult> FlushAsync(CancellationToken token);

        void DiscardPendingEvents();
    }

    /// <summary>
    /// 只供埋点 adapter 实现的中立 SPI；成功仅表示该 sink 已接收当前事件。
    /// </summary>
    public interface IAnalyticsSinkAdapter : ISdkCapabilityService
    {
        SdkProviderId ProviderId { get; }

        UniTask SendAsync(AnalyticsEvent analyticsEvent, CancellationToken token);
    }

    /// <summary>
    /// Composition 注入的激活门禁。实现必须先更新查询结果，再从 Unity 主线程发布变化事件；
    /// 本接口不得通过 IGameContext 暴露给业务层。
    /// </summary>
    public interface ISdkActivationPolicy
    {
        event Action<SdkActivationChange> ActivationChanged;

        bool IsAdvertisementActivationAllowed(SdkProviderId providerId);

        bool IsAnalyticsActivationAllowed(SdkProviderId providerId);
    }

    public enum SdkActivationCapability
    {
        Unknown = 0,
        Advertisements = 1,
        Analytics = 2,
    }

    /// <summary>
    /// 激活策略状态变化的中立快照。策略实现必须先更新自身状态，再发布事件。
    /// </summary>
    public readonly struct SdkActivationChange
    {
        public SdkActivationChange(
            SdkActivationCapability capability,
            SdkProviderId providerId,
            bool allowed)
        {
            if (capability != SdkActivationCapability.Advertisements
                && capability != SdkActivationCapability.Analytics)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capability),
                    capability,
                    "激活变化必须属于广告或埋点能力。");
            }

            if (!providerId.IsValid)
            {
                throw new ArgumentException("激活变化必须携带有效 provider 标识。", nameof(providerId));
            }

            Capability = capability;
            ProviderId = providerId;
            Allowed = allowed;
        }

        public SdkActivationCapability Capability { get; }

        public SdkProviderId ProviderId { get; }

        public bool Allowed { get; }
    }
}
