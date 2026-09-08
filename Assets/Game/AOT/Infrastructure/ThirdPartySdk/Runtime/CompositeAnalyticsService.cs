using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    /// <summary>
    /// 多 sink 埋点 facade。入队只代表本地接收，Flush 按固定 sink 顺序推进并保留失败位置。
    /// </summary>
    public sealed class CompositeAnalyticsService : SdkLifecycleService, IAnalyticsService
    {
        public const int DefaultQueueCapacity = 256;
        public const int MaximumQueueCapacity = 10000;

        private readonly object queueSyncRoot = new object();
        private readonly object activationSyncRoot = new object();
        private readonly IReadOnlyList<IAnalyticsSinkAdapter> sinks;
        private readonly IReadOnlyList<SdkProviderId> sinkProviderIds;
        private readonly ISdkActivationPolicy activationPolicy;
        private readonly Dictionary<SdkProviderId, bool> activationByProvider =
            new Dictionary<SdkProviderId, bool>();
        private readonly Queue<PendingAnalyticsEvent> pendingEvents =
            new Queue<PendingAnalyticsEvent>();
        private readonly int queueCapacity;
        private int flushInProgress;
        private int allProvidersActivationAllowed;
        private bool activationSubscriptionActive;
        private long activationGeneration;

        public CompositeAnalyticsService(
            IEnumerable<IAnalyticsSinkAdapter> sinks,
            ISdkActivationPolicy activationPolicy,
            int queueCapacity = DefaultQueueCapacity)
        {
            if (sinks == null)
            {
                throw new ArgumentNullException(nameof(sinks));
            }

            if (queueCapacity <= 0 || queueCapacity > MaximumQueueCapacity)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(queueCapacity),
                    queueCapacity,
                    $"埋点队列容量必须位于 1 到 {MaximumQueueCapacity}。");
            }

            this.activationPolicy = activationPolicy
                ?? throw new ArgumentNullException(nameof(activationPolicy));

            var sinkSnapshot = new List<IAnalyticsSinkAdapter>();
            var providerSnapshot = new List<SdkProviderId>();
            var providerIds = new HashSet<SdkProviderId>();
            foreach (var sink in sinks)
            {
                if (sink == null)
                {
                    throw new ArgumentException("埋点 sink 集合不能包含空项。", nameof(sinks));
                }

                if (!sink.ProviderId.IsValid)
                {
                    throw new ArgumentException("埋点 sink 必须声明有效 provider 标识。", nameof(sinks));
                }

                if (!providerIds.Add(sink.ProviderId))
                {
                    throw new ArgumentException(
                        $"埋点 sink provider 标识不能重复：{sink.ProviderId}。",
                        nameof(sinks));
                }

                sinkSnapshot.Add(sink);
                activationByProvider.Add(sink.ProviderId, false);
            }

            if (sinkSnapshot.Count == 0)
            {
                throw new ArgumentException(
                    "无埋点 sink 时必须显式使用 DisabledAnalyticsService。",
                    nameof(sinks));
            }

            sinkSnapshot.Sort((left, right) =>
                string.CompareOrdinal(left.ProviderId.Value, right.ProviderId.Value));
            for (var index = 0; index < sinkSnapshot.Count; index++)
            {
                providerSnapshot.Add(sinkSnapshot[index].ProviderId);
            }

            this.sinks = Array.AsReadOnly(sinkSnapshot.ToArray());
            sinkProviderIds = Array.AsReadOnly(providerSnapshot.ToArray());
            this.queueCapacity = queueCapacity;
        }

        public IReadOnlyList<SdkProviderId> SinkProviderIds => sinkProviderIds;

        public override bool IsAvailable
        {
            get
            {
                if (!base.IsAvailable)
                {
                    return false;
                }

                for (var index = 0; index < sinks.Count; index++)
                {
                    if (!sinks[index].IsAvailable
                        || !IsProviderActivationAllowed(sinks[index].ProviderId))
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public AnalyticsEnqueueResult Enqueue(AnalyticsEvent analyticsEvent)
        {
            ValidateAnalyticsEvent(analyticsEvent);
            using (BeginOperation("Analytics.Enqueue", CancellationToken.None))
            {
                RefreshActivationState();
                lock (activationSyncRoot)
                {
                    if (!AreAllProvidersActivationAllowedNoLock())
                    {
                        ClearPendingEvents();
                        return AnalyticsEnqueueResult.Failed(CreateSdkFailure(
                            FrameworkErrorCode.SdkActivationNotAllowed,
                            "埋点激活许可已撤回，队列已清空且事件未被接收。"));
                    }

                    lock (queueSyncRoot)
                    {
                        if (pendingEvents.Count >= queueCapacity)
                        {
                            return AnalyticsEnqueueResult.Failed(CreateSdkFailure(
                                FrameworkErrorCode.AnalyticsQueueFull,
                                "埋点队列已满，事件未被接收。"));
                        }

                        pendingEvents.Enqueue(new PendingAnalyticsEvent(analyticsEvent));
                        return AnalyticsEnqueueResult.Success();
                    }
                }
            }
        }

        public void DiscardPendingEvents()
        {
            ClearPendingEvents();
        }

        public async UniTask<AnalyticsFlushResult> FlushAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using (var operation = BeginOperation("Analytics.Flush", token))
            {
                RefreshActivationState();
                if (Interlocked.CompareExchange(ref flushInProgress, 1, 0) != 0)
                {
                    throw CreateSdkOperationException(
                        "Analytics.Flush",
                        FrameworkErrorCode.SdkOperationInProgress,
                        "已有埋点 Flush 操作正在进行。");
                }

                var flushedEventCount = 0;
                try
                {
                    while (true)
                    {
                        operation.Token.ThrowIfCancellationRequested();
                        if (!EnsureActivationAllowedOrDiscard())
                        {
                            return AnalyticsFlushResult.Failed(
                                flushedEventCount,
                                CreateSdkFailure(
                                    FrameworkErrorCode.SdkActivationNotAllowed,
                                    "埋点激活许可已撤回，剩余队列已清空。"));
                        }

                        PendingAnalyticsEvent pending;
                        lock (queueSyncRoot)
                        {
                            if (pendingEvents.Count == 0)
                            {
                                return AnalyticsFlushResult.Success(flushedEventCount);
                            }

                            pending = pendingEvents.Peek();
                        }

                        while (pending.NextSinkIndex < sinks.Count)
                        {
                            operation.Token.ThrowIfCancellationRequested();
                            var sink = sinks[pending.NextSinkIndex];
                            if (!sink.IsAvailable)
                            {
                                return AnalyticsFlushResult.Failed(
                                    flushedEventCount,
                                    CreateSdkFailure(
                                        FrameworkErrorCode.SdkCapabilityUnavailable,
                                        $"埋点 sink {sink.ProviderId} 当前不可用。"));
                            }

                            try
                            {
                                await sink.SendAsync(pending.Event, operation.Token);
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
                                        "Analytics.Flush",
                                        exception.Failure);
                                }

                                return AnalyticsFlushResult.Failed(
                                    flushedEventCount,
                                    NormalizeProviderFailure(exception.Failure));
                            }
                            catch (Exception)
                            {
                                return AnalyticsFlushResult.Failed(
                                    flushedEventCount,
                                    CreateSdkFailure(
                                        FrameworkErrorCode.AnalyticsFlushFailed,
                                        $"埋点 sink {sink.ProviderId} 发送失败。"));
                            }

                            lock (queueSyncRoot)
                            {
                                if (pendingEvents.Count == 0
                                    || !ReferenceEquals(pendingEvents.Peek(), pending))
                                {
                                    if (!AreAllProvidersActivationAllowed())
                                    {
                                        return AnalyticsFlushResult.Failed(
                                            flushedEventCount,
                                            CreateSdkFailure(
                                                FrameworkErrorCode.SdkActivationNotAllowed,
                                                "埋点发送期间激活许可被撤回，剩余队列已清空。"));
                                    }

                                    return AnalyticsFlushResult.Failed(
                                        flushedEventCount,
                                        CreateSdkFailure(
                                            FrameworkErrorCode.SdkOutcomeUnknown,
                                            "埋点队列顺序发生了非预期变化。"));
                                }

                                pending.NextSinkIndex++;
                            }
                        }

                        lock (queueSyncRoot)
                        {
                            if (pendingEvents.Count == 0
                                || !ReferenceEquals(pendingEvents.Peek(), pending))
                            {
                                if (!AreAllProvidersActivationAllowed())
                                {
                                    return AnalyticsFlushResult.Failed(
                                        flushedEventCount,
                                        CreateSdkFailure(
                                            FrameworkErrorCode.SdkActivationNotAllowed,
                                            "埋点发送期间激活许可被撤回，剩余队列已清空。"));
                                }

                                return AnalyticsFlushResult.Failed(
                                    flushedEventCount,
                                    CreateSdkFailure(
                                        FrameworkErrorCode.SdkOutcomeUnknown,
                                        "埋点队列顺序发生了非预期变化。"));
                            }

                            pendingEvents.Dequeue();
                            flushedEventCount++;
                        }
                    }
                }
                finally
                {
                    Volatile.Write(ref flushInProgress, 0);
                }
            }
        }

        protected override UniTask InitializeCoreAsync(CancellationToken token)
        {
            for (var index = 0; index < sinks.Count; index++)
            {
                token.ThrowIfCancellationRequested();
                var sink = sinks[index];
                if (!sink.IsInitialized
                    || sink.State != SdkCapabilityState.Ready)
                {
                    throw CreateSdkOperationException(
                        "Analytics.Initialize",
                        FrameworkErrorCode.SdkProviderInitializationFailed,
                        $"埋点 sink {sink.ProviderId} 未在 facade 之前就绪。");
                }
            }

            RefreshActivationState();
            activationPolicy.ActivationChanged += OnActivationChanged;
            activationSubscriptionActive = true;
            RefreshActivationState();

            return UniTask.CompletedTask;
        }

        protected override UniTask RollbackInitializationAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            ClearPendingEvents();
            return UniTask.CompletedTask;
        }

        protected override UniTask ShutdownCoreAsync(CancellationToken token)
        {
            UnsubscribeActivationPolicy();
            ClearPendingEvents();
            return UniTask.CompletedTask;
        }

        private void RefreshActivationState()
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var generation = Interlocked.Read(ref activationGeneration);
                var values = new bool[sinkProviderIds.Count];
                for (var index = 0; index < sinkProviderIds.Count; index++)
                {
                    try
                    {
                        values[index] = activationPolicy.IsAnalyticsActivationAllowed(
                            sinkProviderIds[index]);
                    }
                    catch (Exception)
                    {
                        values[index] = false;
                    }
                }

                var retry = false;
                var mustDiscard = false;
                lock (activationSyncRoot)
                {
                    if (generation != Interlocked.Read(ref activationGeneration))
                    {
                        retry = true;
                    }
                    else
                    {
                        for (var index = 0; index < sinkProviderIds.Count; index++)
                        {
                            activationByProvider[sinkProviderIds[index]] = values[index];
                            mustDiscard |= !values[index];
                        }

                        Volatile.Write(
                            ref allProvidersActivationAllowed,
                            mustDiscard ? 0 : 1);
                    }
                }

                if (retry)
                {
                    continue;
                }

                if (mustDiscard)
                {
                    ClearPendingEvents();
                }

                return;
            }

            lock (activationSyncRoot)
            {
                foreach (var providerId in sinkProviderIds)
                {
                    activationByProvider[providerId] = false;
                }

                Volatile.Write(ref allProvidersActivationAllowed, 0);
            }

            ClearPendingEvents();
        }

        private void OnActivationChanged(SdkActivationChange change)
        {
            if (change.Capability != SdkActivationCapability.Analytics)
            {
                return;
            }

            Interlocked.Increment(ref activationGeneration);
            var mustDiscard = false;
            lock (activationSyncRoot)
            {
                if (!activationByProvider.ContainsKey(change.ProviderId))
                {
                    return;
                }

                activationByProvider[change.ProviderId] = change.Allowed;
                mustDiscard = !AreAllProvidersActivationAllowedNoLock();
                Volatile.Write(
                    ref allProvidersActivationAllowed,
                    mustDiscard ? 0 : 1);
            }

            if (mustDiscard)
            {
                ClearPendingEvents();
            }
        }

        private bool EnsureActivationAllowedOrDiscard()
        {
            if (AreAllProvidersActivationAllowed())
            {
                return true;
            }

            ClearPendingEvents();
            return false;
        }

        private bool AreAllProvidersActivationAllowed()
        {
            return Volatile.Read(ref allProvidersActivationAllowed) != 0;
        }

        private bool AreAllProvidersActivationAllowedNoLock()
        {
            for (var index = 0; index < sinkProviderIds.Count; index++)
            {
                if (!activationByProvider[sinkProviderIds[index]])
                {
                    return false;
                }
            }

            return true;
        }

        private bool IsProviderActivationAllowed(SdkProviderId providerId)
        {
            lock (activationSyncRoot)
            {
                return activationByProvider.TryGetValue(providerId, out var allowed)
                    && allowed;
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

        private void ClearPendingEvents()
        {
            lock (queueSyncRoot)
            {
                pendingEvents.Clear();
            }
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

        private static FrameworkFailure NormalizeProviderFailure(FrameworkFailure failure)
        {
            return failure.Category == FrameworkErrorCategory.ThirdPartySdk
                && failure.Code != FrameworkErrorCode.None
                ? failure
                : CreateSdkFailure(
                    FrameworkErrorCode.AnalyticsFlushFailed,
                    "埋点 sink 返回了无效失败分类。");
        }

        private sealed class PendingAnalyticsEvent
        {
            public PendingAnalyticsEvent(AnalyticsEvent analyticsEvent)
            {
                Event = analyticsEvent;
            }

            public AnalyticsEvent Event { get; }

            public int NextSinkIndex { get; set; }
        }
    }
}
