using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    /// <summary>
    /// 广告 facade 保证同广告位/格式加载单飞，以及全屏展示全局单飞。
    /// </summary>
    public sealed class CompositeAdvertisementService :
        SdkLifecycleService,
        IAdvertisementService
    {
        private readonly object advertisementSyncRoot = new object();
        private readonly IAdvertisementProviderAdapter adapter;
        private readonly ISdkActivationPolicy activationPolicy;
        private readonly HashSet<AdvertisementLoadKey> activeLoads =
            new HashSet<AdvertisementLoadKey>();
        private readonly HashSet<Guid> activeShows = new HashSet<Guid>();
        private readonly Dictionary<Guid, AdvertisementHandle> loadedHandles =
            new Dictionary<Guid, AdvertisementHandle>();
        private bool fullScreenShowInProgress;
        private bool activationSubscriptionActive;
        private long activationGeneration;

        public CompositeAdvertisementService(
            IAdvertisementProviderAdapter adapter,
            ISdkActivationPolicy activationPolicy)
        {
            this.adapter = adapter ?? throw new ArgumentNullException(nameof(adapter));
            this.activationPolicy = activationPolicy
                ?? throw new ArgumentNullException(nameof(activationPolicy));
            if (!adapter.ProviderId.IsValid)
            {
                throw new ArgumentException("广告 adapter 必须声明有效 provider 标识。", nameof(adapter));
            }
        }

        public SdkProviderId ProviderId => adapter.ProviderId;

        public override bool IsAvailable => base.IsAvailable && adapter.IsAvailable;

        public async UniTask<AdvertisementLoadResult> LoadAsync(
            AdvertisementLoadRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            using (var operation = BeginOperation("Advertisements.Load", token))
            {
                if (!IsActivationAllowed())
                {
                    return AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkActivationNotAllowed,
                        "广告激活许可尚未授予或已撤回。"));
                }

                if (!adapter.IsAvailable)
                {
                    return AdvertisementLoadResult.Failed(CreateSdkFailure(
                        FrameworkErrorCode.SdkCapabilityUnavailable,
                        "广告 provider 当前不可用。"));
                }

                var loadActivationGeneration = Interlocked.Read(
                    ref activationGeneration);
                var key = new AdvertisementLoadKey(request.PlacementId, request.Format);
                lock (advertisementSyncRoot)
                {
                    if (!activeLoads.Add(key))
                    {
                        throw CreateSdkOperationException(
                            "Advertisements.Load",
                            FrameworkErrorCode.SdkOperationInProgress,
                            "同一广告位与格式已有加载操作正在进行。");
                    }
                }

                try
                {
                    AdvertisementLoadResult result;
                    try
                    {
                        result = await adapter.LoadAsync(request, operation.Token);
                        operation.Token.ThrowIfCancellationRequested();
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (FrameworkOperationException exception)
                    {
                        if (exception.Failure.Category == FrameworkErrorCategory.Lifecycle)
                        {
                            throw new FrameworkOperationException(
                                "Advertisements.Load",
                                exception.Failure);
                        }

                        return AdvertisementLoadResult.Failed(
                            NormalizeProviderFailure(exception.Failure, "广告 provider 返回了无效加载失败分类。"));
                    }
                    catch (Exception)
                    {
                        return AdvertisementLoadResult.Failed(CreateSdkFailure(
                            FrameworkErrorCode.SdkProviderFailure,
                            "广告 provider 加载失败。"));
                    }

                    if (result == null)
                    {
                        return AdvertisementLoadResult.Failed(CreateSdkFailure(
                            FrameworkErrorCode.SdkProviderFailure,
                            "广告 provider 返回了空加载结果。"));
                    }

                    if (!result.Succeeded)
                    {
                        return result;
                    }

                    var handle = result.Handle;
                    if (!handle.IsValid
                        || handle.ProviderId != adapter.ProviderId
                        || handle.PlacementId != request.PlacementId
                        || handle.Format != request.Format)
                    {
                        return AdvertisementLoadResult.Failed(CreateSdkFailure(
                            FrameworkErrorCode.SdkProviderFailure,
                            "广告 provider 返回了与请求不匹配的句柄。"));
                    }

                    lock (advertisementSyncRoot)
                    {
                        if (loadActivationGeneration != Interlocked.Read(
                                ref activationGeneration)
                            || !adapter.IsAvailable)
                        {
                            return AdvertisementLoadResult.Failed(CreateSdkFailure(
                                FrameworkErrorCode.SdkActivationNotAllowed,
                                "广告加载期间激活许可已撤回，句柄未被接收。"));
                        }

                        if (loadedHandles.ContainsKey(handle.Value))
                        {
                            return AdvertisementLoadResult.Failed(CreateSdkFailure(
                                FrameworkErrorCode.SdkProviderFailure,
                                "广告 provider 返回了重复句柄。"));
                        }

                        loadedHandles.Add(handle.Value, handle);
                    }

                    return result;
                }
                finally
                {
                    lock (advertisementSyncRoot)
                    {
                        activeLoads.Remove(key);
                    }
                }
            }
        }

        public async UniTask<AdvertisementShowResult> ShowAsync(
            AdvertisementHandle handle,
            CancellationToken token)
        {
            if (!handle.IsValid)
            {
                throw new ArgumentException("广告句柄不能为空。", nameof(handle));
            }

            using (var operation = BeginOperation("Advertisements.Show", token))
            {
                if (handle.ProviderId != adapter.ProviderId)
                {
                    return AdvertisementShowResult.Failed(
                        handle,
                        CreateSdkFailure(
                            FrameworkErrorCode.SdkProviderNotConfigured,
                            "广告句柄不属于当前选择的 provider。"));
                }

                if (!IsActivationAllowed())
                {
                    return AdvertisementShowResult.Failed(
                        handle,
                        CreateSdkFailure(
                            FrameworkErrorCode.SdkActivationNotAllowed,
                            "广告激活许可尚未授予或已撤回。"));
                }

                if (!adapter.IsAvailable)
                {
                    return AdvertisementShowResult.Failed(
                        handle,
                        CreateSdkFailure(
                            FrameworkErrorCode.SdkCapabilityUnavailable,
                            "广告 provider 当前不可用。"));
                }

                var isFullScreen = IsFullScreen(handle.Format);
                lock (advertisementSyncRoot)
                {
                    if (!loadedHandles.TryGetValue(handle.Value, out var loaded)
                        || loaded != handle)
                    {
                        return AdvertisementShowResult.Failed(
                            handle,
                            CreateSdkFailure(
                                FrameworkErrorCode.AdvertisementNotLoaded,
                                "广告句柄尚未加载、已消费或不匹配。"));
                    }

                    if (activeShows.Contains(handle.Value)
                        || (isFullScreen && fullScreenShowInProgress))
                    {
                        throw CreateSdkOperationException(
                            "Advertisements.Show",
                            FrameworkErrorCode.SdkOperationInProgress,
                            "已有冲突的广告展示操作正在进行。");
                    }

                    activeShows.Add(handle.Value);
                    if (isFullScreen)
                    {
                        fullScreenShowInProgress = true;
                    }
                }

                var presentationCommit = new AdvertisementPresentationCommit(
                    this,
                    handle,
                    isFullScreen);
                try
                {
                    AdvertisementShowResult result;
                    try
                    {
                        result = await adapter.ShowAsync(
                            handle,
                            presentationCommit,
                            operation.Token);
                        if (!presentationCommit.IsCommitted)
                        {
                            operation.Token.ThrowIfCancellationRequested();
                        }
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(token);
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (FrameworkOperationException exception)
                    {
                        if (exception.Failure.Category == FrameworkErrorCategory.Lifecycle)
                        {
                            throw new FrameworkOperationException(
                                "Advertisements.Show",
                                exception.Failure);
                        }

                        return AdvertisementShowResult.Failed(
                            handle,
                            NormalizeProviderFailure(exception.Failure, "广告 provider 返回了无效展示失败分类。"));
                    }
                    catch (Exception)
                    {
                        InvalidateFullScreenHandle(handle);
                        return AdvertisementShowResult.Failed(
                            handle,
                            CreateSdkFailure(
                                FrameworkErrorCode.SdkOutcomeUnknown,
                                "广告 provider 未返回可分类终态，展示结果未知。"));
                    }

                    if (result == null || result.Handle != handle)
                    {
                        InvalidateFullScreenHandle(handle);
                        return AdvertisementShowResult.Failed(
                            handle,
                            CreateSdkFailure(
                                FrameworkErrorCode.SdkOutcomeUnknown,
                                "广告 provider 返回了不符合 SPI 的展示结果。"));
                    }

                    if (result.Succeeded && !presentationCommit.IsCommitted)
                    {
                        InvalidateFullScreenHandle(handle);
                        return AdvertisementShowResult.Failed(
                            handle,
                            CreateSdkFailure(
                                FrameworkErrorCode.SdkOutcomeUnknown,
                                "广告 provider 未确认原生 present 提交点，展示结果未知。"));
                    }

                    return result;
                }
                finally
                {
                    lock (advertisementSyncRoot)
                    {
                        activeShows.Remove(handle.Value);
                        if (isFullScreen)
                        {
                            fullScreenShowInProgress = false;
                        }
                    }
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!adapter.IsInitialized
                || adapter.State != SdkCapabilityState.Ready)
            {
                throw CreateSdkOperationException(
                    "Advertisements.Initialize",
                    FrameworkErrorCode.SdkProviderInitializationFailed,
                    $"广告 provider {adapter.ProviderId} 未在 facade 之前就绪。");
            }

            activationPolicy.ActivationChanged += OnActivationChanged;
            activationSubscriptionActive = true;

            return UniTask.CompletedTask;
        }

        protected override UniTask RollbackInitializationAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            ClearFacadeState();
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            ClearFacadeState();
            return UniTask.CompletedTask;
        }

        private void OnActivationChanged(SdkActivationChange change)
        {
            if (change.Capability == SdkActivationCapability.Advertisements
                && change.ProviderId == adapter.ProviderId
                && !change.Allowed)
            {
                Interlocked.Increment(ref activationGeneration);
                InvalidateLoadedHandles();
            }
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

        private void ClearFacadeState()
        {
            lock (advertisementSyncRoot)
            {
                activeLoads.Clear();
                activeShows.Clear();
                loadedHandles.Clear();
                fullScreenShowInProgress = false;
            }
        }

        private void InvalidateLoadedHandles()
        {
            lock (advertisementSyncRoot)
            {
                loadedHandles.Clear();
            }
        }

        private bool IsActivationAllowed()
        {
            try
            {
                return activationPolicy.IsAdvertisementActivationAllowed(
                    adapter.ProviderId);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool TryCommitPresentation(AdvertisementHandle handle, bool consumeHandle)
        {
            lock (advertisementSyncRoot)
            {
                if (!IsAcceptingOperations
                    || !activeShows.Contains(handle.Value)
                    || !loadedHandles.TryGetValue(handle.Value, out var loaded)
                    || loaded != handle)
                {
                    return false;
                }

                if (consumeHandle)
                {
                    loadedHandles.Remove(handle.Value);
                }

                return true;
            }
        }

        private void InvalidateFullScreenHandle(AdvertisementHandle handle)
        {
            if (!IsFullScreen(handle.Format))
            {
                return;
            }

            lock (advertisementSyncRoot)
            {
                loadedHandles.Remove(handle.Value);
            }
        }

        private static bool IsFullScreen(AdvertisementFormat format)
        {
            return format != AdvertisementFormat.Banner;
        }

        private static FrameworkFailure NormalizeProviderFailure(
            FrameworkFailure failure,
            string fallbackMessage)
        {
            return failure.Category == FrameworkErrorCategory.ThirdPartySdk
                && failure.Code != FrameworkErrorCode.None
                ? failure
                : CreateSdkFailure(FrameworkErrorCode.SdkProviderFailure, fallbackMessage);
        }

        private readonly struct AdvertisementLoadKey : IEquatable<AdvertisementLoadKey>
        {
            public AdvertisementLoadKey(
                AdvertisementPlacementId placementId,
                AdvertisementFormat format)
            {
                PlacementId = placementId;
                Format = format;
            }

            public AdvertisementPlacementId PlacementId { get; }

            public AdvertisementFormat Format { get; }

            public bool Equals(AdvertisementLoadKey other)
            {
                return PlacementId == other.PlacementId && Format == other.Format;
            }

            public override bool Equals(object obj)
            {
                return obj is AdvertisementLoadKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    return (PlacementId.GetHashCode() * 397) ^ (int)Format;
                }
            }
        }

        private sealed class AdvertisementPresentationCommit :
            IAdvertisementPresentationCommit
        {
            private readonly CompositeAdvertisementService owner;
            private readonly AdvertisementHandle handle;
            private readonly bool consumeHandle;
            private int commitState;

            public AdvertisementPresentationCommit(
                CompositeAdvertisementService owner,
                AdvertisementHandle handle,
                bool consumeHandle)
            {
                this.owner = owner;
                this.handle = handle;
                this.consumeHandle = consumeHandle;
            }

            public bool IsCommitted => Volatile.Read(ref commitState) == 1;

            public bool TryCommit()
            {
                if (Interlocked.CompareExchange(ref commitState, 2, 0) != 0)
                {
                    return false;
                }

                if (!owner.TryCommitPresentation(handle, consumeHandle))
                {
                    return false;
                }

                Volatile.Write(ref commitState, 1);
                return true;
            }
        }
    }
}
