using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    public sealed class DisabledAuthenticationService : SdkLifecycleService, IAuthenticationService
    {
        private static readonly IReadOnlyList<SdkProviderId> EmptyProviderIds =
            Array.AsReadOnly(Array.Empty<SdkProviderId>());

        public IReadOnlyList<SdkProviderId> ProviderIds => EmptyProviderIds;

        public override bool IsAvailable => false;

        protected override SdkCapabilityState InitializedState => SdkCapabilityState.Disabled;

        public UniTask<AuthenticationResult> AuthenticateAsync(
            AuthenticationRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            token.ThrowIfCancellationRequested();
            EnsureInitializedForUnavailableResult("Authentication.Authenticate");
            return UniTask.FromResult(AuthenticationResult.Failed(
                request.ProviderId,
                CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderNotConfigured,
                    "当前构建未选择第三方认证 provider。")));
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            return UniTask.CompletedTask;
        }
    }

    public sealed class DisabledAdvertisementService : SdkLifecycleService, IAdvertisementService
    {
        public SdkProviderId ProviderId => default;

        public override bool IsAvailable => false;

        protected override SdkCapabilityState InitializedState => SdkCapabilityState.Disabled;

        public UniTask<AdvertisementLoadResult> LoadAsync(
            AdvertisementLoadRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            token.ThrowIfCancellationRequested();
            EnsureInitializedForUnavailableResult("Advertisements.Load");
            return UniTask.FromResult(AdvertisementLoadResult.Failed(
                CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderNotConfigured,
                    "当前构建未选择广告 provider。")));
        }

        public UniTask<AdvertisementShowResult> ShowAsync(
            AdvertisementHandle handle,
            CancellationToken token)
        {
            if (!handle.IsValid)
            {
                throw new ArgumentException("广告句柄不能为空。", nameof(handle));
            }

            token.ThrowIfCancellationRequested();
            EnsureInitializedForUnavailableResult("Advertisements.Show");
            return UniTask.FromResult(AdvertisementShowResult.Failed(
                handle,
                CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderNotConfigured,
                    "当前构建未选择广告 provider。")));
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            return UniTask.CompletedTask;
        }
    }

    public sealed class DisabledAnalyticsService : SdkLifecycleService, IAnalyticsService
    {
        private static readonly IReadOnlyList<SdkProviderId> EmptyProviderIds =
            Array.AsReadOnly(Array.Empty<SdkProviderId>());

        public IReadOnlyList<SdkProviderId> SinkProviderIds => EmptyProviderIds;

        public override bool IsAvailable => false;

        protected override SdkCapabilityState InitializedState => SdkCapabilityState.Disabled;

        public AnalyticsEnqueueResult Enqueue(AnalyticsEvent analyticsEvent)
        {
            ValidateAnalyticsEvent(analyticsEvent);
            EnsureInitializedForUnavailableResult("Analytics.Enqueue");
            return AnalyticsEnqueueResult.Failed(CreateSdkFailure(
                FrameworkErrorCode.SdkProviderNotConfigured,
                "当前构建未选择埋点 sink。"));
        }

        public UniTask<AnalyticsFlushResult> FlushAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitializedForUnavailableResult("Analytics.Flush");
            return UniTask.FromResult(AnalyticsFlushResult.Failed(
                0,
                CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderNotConfigured,
                    "当前构建未选择埋点 sink。")));
        }

        public void DiscardPendingEvents()
        {
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            return UniTask.CompletedTask;
        }

        private static void ValidateAnalyticsEvent(AnalyticsEvent analyticsEvent)
        {
            if (analyticsEvent == null)
            {
                throw new ArgumentNullException(nameof(analyticsEvent));
            }

            if (string.IsNullOrWhiteSpace(analyticsEvent.Name))
            {
                throw new ArgumentException("埋点事件名不能为空。", nameof(analyticsEvent));
            }
        }
    }
}
