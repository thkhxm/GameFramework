using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using GoogleMobileAds.Api;
using GoogleMobileAds.Common;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.SDK.Runtime;

namespace TGF.Game.SDK.Advertisements.GoogleMobileAds
{
    /// <summary>
    /// Google Mobile Ads v11.4.0 的中立广告 SPI 实现。
    /// 所有厂商对象、回调与错误仅在此包内存活，外层只接收稳定 DTO。
    /// </summary>
    public sealed class GoogleMobileAdsAdvertisementAdapter :
        SdkLifecycleService,
        IAdvertisementProviderAdapter
    {
        private static readonly SdkProviderId GoogleMobileAdsProviderId =
            new SdkProviderId("google-mobile-ads");

        private readonly object advertisementsSyncRoot = new object();
        private readonly GoogleMobileAdsConfiguration configuration;
        private readonly ISdkActivationPolicy activationPolicy;
        private readonly Dictionary<Guid, ILoadedGoogleMobileAdsAdvertisement>
            loadedAdvertisements =
                new Dictionary<Guid, ILoadedGoogleMobileAdsAdvertisement>();
        private long activationGeneration;
        private bool activationSubscriptionActive;

        public GoogleMobileAdsAdvertisementAdapter(
            GoogleMobileAdsConfiguration configuration,
            ISdkActivationPolicy activationPolicy)
        {
            this.configuration = configuration
                ?? throw new ArgumentNullException(nameof(configuration));
            this.activationPolicy = activationPolicy
                ?? throw new ArgumentNullException(nameof(activationPolicy));
        }

        public SdkProviderId ProviderId => GoogleMobileAdsProviderId;

        public override bool IsAvailable => base.IsAvailable && IsActivationAllowed();

        public async UniTask<AdvertisementLoadResult> LoadAsync(
            AdvertisementLoadRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            using (var operation = BeginOperation("GoogleMobileAds.Load", token))
            {
                if (!IsActivationAllowed())
                {
                    return AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "广告激活门禁未允许 Google Mobile Ads 加载。"));
                }

                string adUnitId;
                if (!configuration.TryResolveCurrentPlatformAdUnitId(request, out adUnitId))
                {
                    return AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkProviderNotConfigured,
                        "当前目标缺少 Google Mobile Ads 的 App ID 或广告位配置。"));
                }

                var loadActivationGeneration = Interlocked.Read(
                    ref activationGeneration);
                try
                {
                    await GoogleMobileAdsInitializationGate.EnsureInitializedAsync(
                        operation.Token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw new OperationCanceledException(token);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (FrameworkOperationException)
                {
                    throw;
                }
                catch (Exception)
                {
                    throw CreateSdkOperationException(
                        "GoogleMobileAds.Load",
                        FrameworkErrorCode.SdkProviderInitializationFailed,
                        "Google Mobile Ads 延迟初始化失败。" );
                }

                if (!IsActivationAllowed()
                    || loadActivationGeneration != Interlocked.Read(
                        ref activationGeneration))
                {
                    return AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "广告初始化期间激活许可已撤回，未提交加载请求。"));
                }

                var pendingLoad = new PendingLoad(
                    operation.Token,
                    token,
                    loadActivationGeneration);
                using (operation.Token.Register(pendingLoad.Cancel))
                {
                    if (pendingLoad.IsPending)
                    {
                        DispatchToUnityMainThread(
                            () => SubmitLoadOnUnityMainThread(request, adUnitId, pendingLoad),
                            () => pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                                FrameworkErrorCode.SdkProviderFailure,
                                "无法切回 Unity 主线程提交广告加载请求。"))));
                    }

                    return await pendingLoad.Task;
                }
            }
        }

        public async UniTask<AdvertisementShowResult> ShowAsync(
            AdvertisementHandle handle,
            IAdvertisementPresentationCommit presentationCommit,
            CancellationToken token)
        {
            if (!handle.IsValid)
            {
                throw new ArgumentException("广告句柄不能为空。", nameof(handle));
            }

            if (presentationCommit == null)
            {
                throw new ArgumentNullException(nameof(presentationCommit));
            }

            using (var operation = BeginOperation("GoogleMobileAds.Show", token))
            {
                if (handle.ProviderId != ProviderId)
                {
                    return AdvertisementShowResult.Failed(handle, CreateSdkFailure(
                        FrameworkErrorCode.SdkProviderNotConfigured,
                        "广告句柄不属于 Google Mobile Ads provider。"));
                }

                if (!IsActivationAllowed())
                {
                    return AdvertisementShowResult.Failed(handle, CreateSdkFailure(
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "广告激活门禁未允许 Google Mobile Ads 展示。"));
                }

                var pendingShow = new PendingShow(
                    handle,
                    operation.Token,
                    token,
                    ServiceShutdownToken);
                using (operation.Token.Register(
                    () => RetireShowForCancellation(pendingShow)))
                {
                    if (pendingShow.IsPending)
                    {
                        DispatchToUnityMainThread(
                            () => PresentOnUnityMainThread(pendingShow, presentationCommit),
                            () => pendingShow.TryCompleteFailure(
                                CreateSdkFailure(
                                    FrameworkErrorCode.SdkProviderFailure,
                                    "无法切回 Unity 主线程提交广告展示。")));
                    }

                    // 提交点后不再把调用方取消转换为终态，必须等待 Close、Reward 或 Failure 回调。
                    return await pendingShow.Task;
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!configuration.IsCurrentPlatformConfigured())
            {
                throw CreateSdkOperationException(
                    "GoogleMobileAds.Initialize",
                    FrameworkErrorCode.SdkProviderNotConfigured,
                    "当前目标缺少 Google Mobile Ads App ID 配置。");
            }

            // 框架初始化只验证产品配置；厂商初始化延迟到许可后的首次加载。
            activationPolicy.ActivationChanged += OnActivationChanged;
            activationSubscriptionActive = true;
            return UniTask.CompletedTask;
        }

        protected override UniTask RollbackInitializationAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            return DestroyLoadedAdvertisementsAsync();
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            return DestroyLoadedAdvertisementsAsync();
        }

        private void StartLoad(
            AdvertisementLoadRequest request,
            string adUnitId,
            PendingLoad pendingLoad)
        {
            var adRequest = new AdRequest();
            switch (request.Format)
            {
                case AdvertisementFormat.Interstitial:
                    InterstitialAd.Load(
                        adUnitId,
                        adRequest,
                        (advertisement, error) => DispatchToUnityMainThread(
                            () => CompleteInterstitialLoad(pendingLoad, request, advertisement, error),
                            () => CompleteUndispatchedLoad(
                                pendingLoad,
                                advertisement,
                                "无法切回 Unity 主线程处理插屏广告加载回调。")));
                    return;
                case AdvertisementFormat.Rewarded:
                    RewardedAd.Load(
                        adUnitId,
                        adRequest,
                        (advertisement, error) => DispatchToUnityMainThread(
                            () => CompleteRewardedLoad(pendingLoad, request, advertisement, error),
                            () => CompleteUndispatchedLoad(
                                pendingLoad,
                                advertisement,
                                "无法切回 Unity 主线程处理激励广告加载回调。")));
                    return;
                default:
                    pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkProviderNotConfigured,
                        "Google Mobile Ads provider 未实现该广告格式。")));
                    return;
            }
        }

        private void SubmitLoadOnUnityMainThread(
            AdvertisementLoadRequest request,
            string adUnitId,
            PendingLoad pendingLoad)
        {
            if (!pendingLoad.IsPending)
            {
                return;
            }

            try
            {
                StartLoad(request, adUnitId, pendingLoad);
            }
            catch (Exception)
            {
                pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderFailure,
                    "Google Mobile Ads 无法提交广告加载请求。")));
            }
        }

        private void CompleteInterstitialLoad(
            PendingLoad pendingLoad,
            AdvertisementLoadRequest request,
            InterstitialAd advertisement,
            LoadAdError error)
        {
            if (error != null)
            {
                TryDestroyAdvertisement(advertisement);
                pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                    MapLoadFailureCode(error),
                    "Google Mobile Ads 插屏广告未能加载。")));
                return;
            }

            if (advertisement == null)
            {
                pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderFailure,
                    "Google Mobile Ads 插屏广告加载回调未返回广告对象。")));
                return;
            }

            CompleteLoadedAdvertisement(
                pendingLoad,
                request,
                new GoogleMobileAdsInterstitialAdvertisement(advertisement));
        }

        private void CompleteRewardedLoad(
            PendingLoad pendingLoad,
            AdvertisementLoadRequest request,
            RewardedAd advertisement,
            LoadAdError error)
        {
            if (error != null)
            {
                TryDestroyAdvertisement(advertisement);
                pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                    MapLoadFailureCode(error),
                    "Google Mobile Ads 激励广告未能加载。")));
                return;
            }

            if (advertisement == null)
            {
                pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                    FrameworkErrorCode.SdkProviderFailure,
                    "Google Mobile Ads 激励广告加载回调未返回广告对象。")));
                return;
            }

            CompleteLoadedAdvertisement(
                pendingLoad,
                request,
                new GoogleMobileAdsRewardedAdvertisement(advertisement));
        }

        private void CompleteUndispatchedLoad(
            PendingLoad pendingLoad,
            InterstitialAd advertisement,
            string message)
        {
            TryDestroyAdvertisement(advertisement);
            pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                FrameworkErrorCode.SdkProviderFailure,
                message)));
        }

        private void CompleteUndispatchedLoad(
            PendingLoad pendingLoad,
            RewardedAd advertisement,
            string message)
        {
            TryDestroyAdvertisement(advertisement);
            pendingLoad.TrySetFailure(AdvertisementLoadResult.Failed(CreateSdkFailure(
                FrameworkErrorCode.SdkProviderFailure,
                message)));
        }

        private void CompleteLoadedAdvertisement(
            PendingLoad pendingLoad,
            AdvertisementLoadRequest request,
            ILoadedGoogleMobileAdsAdvertisement advertisement)
        {
            var retained = false;
            pendingLoad.TryComplete(() =>
            {
                if (!IsAcceptingOperations
                    || !IsActivationAllowed()
                    || pendingLoad.ActivationGeneration !=
                        Interlocked.Read(ref activationGeneration))
                {
                    return AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "广告加载完成时激活门禁已关闭。"));
                }

                AdvertisementHandle handle;
                lock (advertisementsSyncRoot)
                {
                    if (!IsAcceptingOperations
                        || !IsActivationAllowed()
                        || pendingLoad.ActivationGeneration !=
                            Interlocked.Read(ref activationGeneration))
                    {
                        return AdvertisementLoadResult.Failed(CreateSdkFailure(
                            FrameworkErrorCode.SdkActivationNotAllowed,
                            "广告加载完成时 provider 已不可用。"));
                    }

                    do
                    {
                        handle = new AdvertisementHandle(
                            Guid.NewGuid(),
                            ProviderId,
                            request.PlacementId,
                            request.Format);
                    }
                    while (loadedAdvertisements.ContainsKey(handle.Value));

                    loadedAdvertisements.Add(handle.Value, advertisement);
                    retained = true;
                }

                return AdvertisementLoadResult.Success(handle);
            });

            if (!retained)
            {
                TryDestroyLoadedAdvertisement(advertisement);
            }
        }

        private void PresentOnUnityMainThread(
            PendingShow pendingShow,
            IAdvertisementPresentationCommit presentationCommit)
        {
            ILoadedGoogleMobileAdsAdvertisement advertisementToDestroy = null;
            var shouldPresent = false;
            lock (pendingShow.SyncRoot)
            {
                if (!pendingShow.IsPending)
                {
                    return;
                }

                if (pendingShow.OperationToken.IsCancellationRequested)
                {
                    pendingShow.CompleteCancellationLocked();
                    return;
                }

                if (!IsAcceptingOperations || !IsActivationAllowed())
                {
                    pendingShow.CompleteFailureLocked(CreateSdkFailure(
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "提交展示前广告激活门禁已关闭。"));
                    return;
                }

                ILoadedGoogleMobileAdsAdvertisement advertisement;
                lock (advertisementsSyncRoot)
                {
                    if (!loadedAdvertisements.TryGetValue(pendingShow.Handle.Value, out advertisement))
                    {
                        pendingShow.CompleteFailureLocked(CreateSdkFailure(
                            FrameworkErrorCode.AdvertisementNotLoaded,
                            "广告句柄尚未加载或已被消费。"));
                        return;
                    }

                    var canShow = false;
                    var canShowCheckFailed = false;
                    try
                    {
                        canShow = advertisement.CanShow();
                    }
                    catch (Exception)
                    {
                        canShowCheckFailed = true;
                    }

                    if (!canShow)
                    {
                        loadedAdvertisements.Remove(pendingShow.Handle.Value);
                        advertisementToDestroy = advertisement;
                        pendingShow.CompleteFailureLocked(CreateSdkFailure(
                            canShowCheckFailed
                                ? FrameworkErrorCode.SdkProviderFailure
                                : FrameworkErrorCode.AdvertisementNotLoaded,
                            canShowCheckFailed
                                ? "Google Mobile Ads 无法确认广告对象可展示。"
                                : "Google Mobile Ads 广告对象已不能展示。"));
                    }
                    else if (!presentationCommit.TryCommit())
                    {
                        pendingShow.CompleteFailureLocked(CreateSdkFailure(
                            FrameworkErrorCode.SdkCapabilityUnavailable,
                            "广告展示未通过原生 present 提交门。"));
                    }
                    else
                    {
                        // 只有在 facade 原子消费 Handle 后才移除本地原生对象并调用 Show。
                        loadedAdvertisements.Remove(pendingShow.Handle.Value);
                        pendingShow.MarkCommittedLocked(advertisement);
                        shouldPresent = true;
                    }
                }

                if (shouldPresent)
                {
                    try
                    {
                        pendingShow.DisplayedAdvertisement.Show(
                            () => DispatchToUnityMainThread(
                                () => CompleteReward(pendingShow),
                                () => CompleteShowDispatchFailure(pendingShow)),
                            () => DispatchToUnityMainThread(
                                () => CompleteShowSuccess(pendingShow),
                                () => CompleteShowDispatchFailure(pendingShow)),
                            () => DispatchToUnityMainThread(
                                () => CompleteShowFailure(
                                    pendingShow,
                                    FrameworkErrorCode.AdvertisementDisplayFailed,
                                    "Google Mobile Ads 未能展示全屏广告。"),
                                () => CompleteShowDispatchFailure(pendingShow)));
                    }
                    catch (Exception)
                    {
                        advertisementToDestroy = pendingShow.TryCompleteFailureLocked(CreateSdkFailure(
                            FrameworkErrorCode.SdkOutcomeUnknown,
                            "广告展示提交后未获得可分类的 Google Mobile Ads 终态。"));
                    }
                }
            }

            if (advertisementToDestroy != null)
            {
                TryDestroyLoadedAdvertisement(advertisementToDestroy);
            }
        }

        private void CompleteReward(PendingShow pendingShow)
        {
            lock (pendingShow.SyncRoot)
            {
                pendingShow.MarkRewardLocked();
            }
        }

        private void CompleteShowSuccess(PendingShow pendingShow)
        {
            ILoadedGoogleMobileAdsAdvertisement advertisement;
            lock (pendingShow.SyncRoot)
            {
                advertisement = pendingShow.TryCompleteSuccessLocked();
            }

            TryDestroyLoadedAdvertisement(advertisement);
        }

        private void CompleteShowFailure(
            PendingShow pendingShow,
            FrameworkErrorCode code,
            string message)
        {
            ILoadedGoogleMobileAdsAdvertisement advertisement;
            lock (pendingShow.SyncRoot)
            {
                advertisement = pendingShow.TryCompleteFailureLocked(CreateSdkFailure(code, message));
            }

            TryDestroyLoadedAdvertisement(advertisement);
        }

        private void CompleteShowDispatchFailure(PendingShow pendingShow)
        {
            var advertisement = pendingShow.TryCompleteFailure(CreateSdkFailure(
                FrameworkErrorCode.SdkOutcomeUnknown,
                "广告已提交但回调无法切回 Unity 主线程，展示结果未知。"));
            TryDestroyLoadedAdvertisement(advertisement);
        }

        private void RetireShowForCancellation(PendingShow pendingShow)
        {
            var advertisement = pendingShow.CancelBeforeCommitOrForShutdown(
                CreateSdkFailure(
                    FrameworkErrorCode.SdkOutcomeUnknown,
                    "广告展示已提交，但服务关闭前未收到原生终态。"));
            if (advertisement == null)
            {
                return;
            }

            DispatchToUnityMainThread(
                () => TryDestroyLoadedAdvertisement(advertisement),
                () => TryDestroyLoadedAdvertisement(advertisement));
        }

        private UniTask DestroyLoadedAdvertisementsAsync()
        {
            List<ILoadedGoogleMobileAdsAdvertisement> advertisements;
            lock (advertisementsSyncRoot)
            {
                advertisements = new List<ILoadedGoogleMobileAdsAdvertisement>(
                    loadedAdvertisements.Values);
                loadedAdvertisements.Clear();
            }

            if (advertisements.Count == 0)
            {
                return UniTask.CompletedTask;
            }

            var completion = new UniTaskCompletionSource();
            DispatchToUnityMainThread(
                () =>
                {
                    foreach (var advertisement in advertisements)
                    {
                        TryDestroyLoadedAdvertisement(advertisement);
                    }

                    completion.TrySetResult();
                },
                () =>
                {
                    foreach (var advertisement in advertisements)
                    {
                        TryDestroyLoadedAdvertisement(advertisement);
                    }

                    completion.TrySetResult();
                });
            return completion.Task;
        }

        private bool IsActivationAllowed()
        {
            try
            {
                return activationPolicy.IsAdvertisementActivationAllowed(ProviderId);
            }
            catch (Exception)
            {
                // 策略实现异常不能绕过广告激活门禁。
                return false;
            }
        }

        private void OnActivationChanged(SdkActivationChange change)
        {
            if (change.Capability != SdkActivationCapability.Advertisements
                || change.ProviderId != ProviderId
                || change.Allowed)
            {
                return;
            }

            Interlocked.Increment(ref activationGeneration);
            DestroyLoadedAdvertisementsAsync().Forget();
        }

        private void UnsubscribeActivationPolicy()
        {
            if (!activationSubscriptionActive)
            {
                return;
            }

            activationPolicy.ActivationChanged -= OnActivationChanged;
            activationSubscriptionActive = false;
        }

        private static FrameworkErrorCode MapLoadFailureCode(LoadAdError error)
        {
            try
            {
                // v11.4.0 延续 Google Mobile Ads 的 NO_FILL 数值 3；其余原始码不跨越 SPI。
                return error.GetCode() == 3
                    ? FrameworkErrorCode.AdvertisementNoFill
                    : FrameworkErrorCode.SdkProviderFailure;
            }
            catch (Exception)
            {
                return FrameworkErrorCode.SdkProviderFailure;
            }
        }

        private static void DispatchToUnityMainThread(Action action, Action dispatchFailure)
        {
            try
            {
                MobileAdsEventExecutor.ExecuteInUpdate(action);
            }
            catch (Exception)
            {
                dispatchFailure();
            }
        }

        private static void TryDestroyAdvertisement(InterstitialAd advertisement)
        {
            try
            {
                advertisement?.Destroy();
            }
            catch (Exception)
            {
                // 原生对象的清理异常不能使晚到回调重新完成业务操作。
            }
        }

        private static void TryDestroyAdvertisement(RewardedAd advertisement)
        {
            try
            {
                advertisement?.Destroy();
            }
            catch (Exception)
            {
                // 原生对象的清理异常不能使晚到回调重新完成业务操作。
            }
        }

        private static void TryDestroyLoadedAdvertisement(
            ILoadedGoogleMobileAdsAdvertisement advertisement)
        {
            try
            {
                advertisement?.Destroy();
            }
            catch (Exception)
            {
                // 原生对象的清理异常不能使已确定的广告终态重新进入业务回调。
            }
        }

        private interface ILoadedGoogleMobileAdsAdvertisement
        {
            bool CanShow();

            void Show(Action rewardReceived, Action closed, Action failed);

            void Destroy();
        }

        private sealed class GoogleMobileAdsInterstitialAdvertisement :
            ILoadedGoogleMobileAdsAdvertisement
        {
            private readonly InterstitialAd advertisement;
            private Action closedHandler;
            private Action<AdError> failedHandler;
            private int destroyed;

            public GoogleMobileAdsInterstitialAdvertisement(InterstitialAd advertisement)
            {
                this.advertisement = advertisement
                    ?? throw new ArgumentNullException(nameof(advertisement));
            }

            public bool CanShow()
            {
                return Volatile.Read(ref destroyed) == 0 && advertisement.CanShowAd();
            }

            public void Show(Action rewardReceived, Action closed, Action failed)
            {
                if (Volatile.Read(ref destroyed) != 0)
                {
                    throw new InvalidOperationException("插屏广告已经销毁。 ");
                }

                closedHandler = closed;
                failedHandler = error => failed();
                advertisement.OnAdFullScreenContentClosed += closedHandler;
                advertisement.OnAdFullScreenContentFailed += failedHandler;
                advertisement.Show();
            }

            public void Destroy()
            {
                if (Interlocked.Exchange(ref destroyed, 1) != 0)
                {
                    return;
                }

                if (closedHandler != null)
                {
                    advertisement.OnAdFullScreenContentClosed -= closedHandler;
                }

                if (failedHandler != null)
                {
                    advertisement.OnAdFullScreenContentFailed -= failedHandler;
                }

                advertisement.Destroy();
            }
        }

        private sealed class GoogleMobileAdsRewardedAdvertisement :
            ILoadedGoogleMobileAdsAdvertisement
        {
            private readonly RewardedAd advertisement;
            private Action<Reward> rewardHandler;
            private Action closedHandler;
            private Action<AdError> failedHandler;
            private int destroyed;

            public GoogleMobileAdsRewardedAdvertisement(RewardedAd advertisement)
            {
                this.advertisement = advertisement
                    ?? throw new ArgumentNullException(nameof(advertisement));
            }

            public bool CanShow()
            {
                return Volatile.Read(ref destroyed) == 0 && advertisement.CanShowAd();
            }

            public void Show(Action rewardReceived, Action closed, Action failed)
            {
                if (Volatile.Read(ref destroyed) != 0)
                {
                    throw new InvalidOperationException("激励广告已经销毁。 ");
                }

                rewardHandler = reward => rewardReceived();
                closedHandler = closed;
                failedHandler = error => failed();
                advertisement.OnAdFullScreenContentClosed += closedHandler;
                advertisement.OnAdFullScreenContentFailed += failedHandler;
                advertisement.Show(rewardHandler);
            }

            public void Destroy()
            {
                if (Interlocked.Exchange(ref destroyed, 1) != 0)
                {
                    return;
                }

                if (closedHandler != null)
                {
                    advertisement.OnAdFullScreenContentClosed -= closedHandler;
                }

                if (failedHandler != null)
                {
                    advertisement.OnAdFullScreenContentFailed -= failedHandler;
                }

                advertisement.Destroy();
            }
        }

        private sealed class PendingLoad
        {
            private readonly object syncRoot = new object();
            private readonly CancellationToken operationToken;
            private readonly CancellationToken callerToken;
            private readonly UniTaskCompletionSource<AdvertisementLoadResult> completion =
                new UniTaskCompletionSource<AdvertisementLoadResult>();
            private bool terminal;

            public PendingLoad(
                CancellationToken operationToken,
                CancellationToken callerToken,
                long activationGeneration)
            {
                this.operationToken = operationToken;
                this.callerToken = callerToken;
                ActivationGeneration = activationGeneration;
            }

            public long ActivationGeneration { get; }

            public UniTask<AdvertisementLoadResult> Task => completion.Task;

            public bool IsPending
            {
                get
                {
                    lock (syncRoot)
                    {
                        return !terminal;
                    }
                }
            }

            public void Cancel()
            {
                lock (syncRoot)
                {
                    if (terminal)
                    {
                        return;
                    }

                    terminal = true;
                    completion.TrySetException(CreateCancellationException());
                }
            }

            public void TrySetFailure(AdvertisementLoadResult result)
            {
                lock (syncRoot)
                {
                    if (terminal)
                    {
                        return;
                    }

                    if (operationToken.IsCancellationRequested)
                    {
                        terminal = true;
                        completion.TrySetException(CreateCancellationException());
                        return;
                    }

                    terminal = true;
                    completion.TrySetResult(result);
                }
            }

            public void TryComplete(Func<AdvertisementLoadResult> resultFactory)
            {
                if (resultFactory == null)
                {
                    throw new ArgumentNullException(nameof(resultFactory));
                }

                lock (syncRoot)
                {
                    if (terminal)
                    {
                        return;
                    }

                    if (operationToken.IsCancellationRequested)
                    {
                        terminal = true;
                        completion.TrySetException(CreateCancellationException());
                        return;
                    }

                    terminal = true;
                    completion.TrySetResult(resultFactory());
                }
            }

            private OperationCanceledException CreateCancellationException()
            {
                return callerToken.IsCancellationRequested
                    ? new OperationCanceledException(callerToken)
                    : new OperationCanceledException(operationToken);
            }
        }

        private sealed class PendingShow
        {
            private readonly CancellationToken callerToken;
            private readonly CancellationToken serviceShutdownToken;
            private readonly UniTaskCompletionSource<AdvertisementShowResult> completion =
                new UniTaskCompletionSource<AdvertisementShowResult>();
            private bool terminal;
            private bool committed;
            private bool rewardEarned;

            public PendingShow(
                AdvertisementHandle handle,
                CancellationToken operationToken,
                CancellationToken callerToken,
                CancellationToken serviceShutdownToken)
            {
                Handle = handle;
                OperationToken = operationToken;
                this.callerToken = callerToken;
                this.serviceShutdownToken = serviceShutdownToken;
            }

            public object SyncRoot { get; } = new object();

            public AdvertisementHandle Handle { get; }

            public CancellationToken OperationToken { get; }

            public ILoadedGoogleMobileAdsAdvertisement DisplayedAdvertisement { get; private set; }

            public UniTask<AdvertisementShowResult> Task => completion.Task;

            public bool IsPending
            {
                get
                {
                    lock (SyncRoot)
                    {
                        return !terminal && !committed;
                    }
                }
            }

            public ILoadedGoogleMobileAdsAdvertisement CancelBeforeCommitOrForShutdown(
                FrameworkFailure shutdownFailure)
            {
                lock (SyncRoot)
                {
                    if (terminal)
                    {
                        return null;
                    }

                    if (committed)
                    {
                        if (!serviceShutdownToken.IsCancellationRequested)
                        {
                            // 调用方在原生提交点后取消，只取消等待意图，不伪造展示终态。
                            return null;
                        }

                        return TryCompleteFailureLocked(shutdownFailure);
                    }

                    CompleteCancellationLocked();
                    return null;
                }
            }

            public void CompleteCancellationLocked()
            {
                if (terminal || committed)
                {
                    return;
                }

                terminal = true;
                completion.TrySetException(callerToken.IsCancellationRequested
                    ? new OperationCanceledException(callerToken)
                    : new OperationCanceledException(OperationToken));
            }

            public void CompleteFailureLocked(FrameworkFailure failure)
            {
                if (terminal || committed)
                {
                    return;
                }

                terminal = true;
                completion.TrySetResult(AdvertisementShowResult.Failed(Handle, failure));
            }

            public void MarkCommittedLocked(ILoadedGoogleMobileAdsAdvertisement advertisement)
            {
                if (terminal || committed)
                {
                    throw new InvalidOperationException("广告展示已经结束或提交。 ");
                }

                DisplayedAdvertisement = advertisement
                    ?? throw new ArgumentNullException(nameof(advertisement));
                committed = true;
            }

            public void MarkRewardLocked()
            {
                if (!terminal && committed)
                {
                    rewardEarned = true;
                }
            }

            public ILoadedGoogleMobileAdsAdvertisement TryCompleteSuccessLocked()
            {
                if (terminal || !committed)
                {
                    return null;
                }

                terminal = true;
                completion.TrySetResult(AdvertisementShowResult.Success(Handle, rewardEarned));
                return DisplayedAdvertisement;
            }

            public ILoadedGoogleMobileAdsAdvertisement TryCompleteFailureLocked(FrameworkFailure failure)
            {
                if (terminal || !committed)
                {
                    return null;
                }

                terminal = true;
                completion.TrySetResult(AdvertisementShowResult.Failed(Handle, failure));
                return DisplayedAdvertisement;
            }

            public ILoadedGoogleMobileAdsAdvertisement TryCompleteFailure(
                FrameworkFailure failure)
            {
                lock (SyncRoot)
                {
                    if (terminal)
                    {
                        return null;
                    }

                    if (committed)
                    {
                        return TryCompleteFailureLocked(failure);
                    }

                    CompleteFailureLocked(failure);
                    return null;
                }
            }
        }

        private static class GoogleMobileAdsInitializationGate
        {
            private static readonly object syncRoot = new object();
            private static UniTaskCompletionSource initializationCompletion;
            private static bool initializationStarted;

            public static UniTask EnsureInitializedAsync(CancellationToken token)
            {
                UniTask initializationTask;
                var startsInitialization = false;
                lock (syncRoot)
                {
                    if (!initializationStarted)
                    {
                        initializationStarted = true;
                        initializationCompletion = new UniTaskCompletionSource();
                        startsInitialization = true;
                    }

                    initializationTask = initializationCompletion.Task;
                }

                if (startsInitialization)
                {
                    try
                    {
                        MobileAds.Initialize(status => DispatchToUnityMainThread(
                            () => CompleteInitialization(status),
                            () => initializationCompletion.TrySetException(
                                new InvalidOperationException(
                                    "无法切回 Unity 主线程完成 Google Mobile Ads 初始化。"))));
                    }
                    catch (Exception exception)
                    {
                        initializationCompletion.TrySetException(exception);
                    }
                }

                return initializationTask.AttachExternalCancellation(token);
            }

            private static void CompleteInitialization(InitializationStatus status)
            {
                if (status == null)
                {
                    initializationCompletion.TrySetException(new InvalidOperationException(
                        "Google Mobile Ads 初始化未返回状态。"));
                    return;
                }

                initializationCompletion.TrySetResult();
            }
        }
    }
}
