using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.SDK.Runtime;

namespace TGF.Game.Tests.EditMode.ThirdPartySdk
{
    public sealed class ThirdPartySdkRuntimeEditModeTests
    {
        private static readonly SdkProviderId AuthenticationProvider =
            new SdkProviderId("test.authentication");

        private static readonly SdkProviderId AdvertisementProvider =
            new SdkProviderId("test.advertisements");

        [Test]
        public void DTO和结果工厂应保持快照互斥不变量并脱敏凭据()
        {
            var credential = new AuthenticationCredential(
                AuthenticationCredentialKind.AuthorizationCode,
                "测试凭据正文不得出现在字符串表示中");
            var credentials = new List<AuthenticationCredential> { credential };
            var result = AuthenticationResult.Success(
                AuthenticationProvider,
                "subject-1",
                credentials);
            credentials.Clear();

            Assert.That(result.Succeeded, Is.True);
            Assert.That(result.Failure, Is.Null);
            Assert.That(result.Credentials, Has.Count.EqualTo(1));
            Assert.That(credential.ToString(), Does.Not.Contain("测试凭据正文"));
            Assert.That(credential.ToString(), Does.Contain("[REDACTED]"));

            var parameters = new[] { new AnalyticsParameter("screen", "home") };
            var analyticsEvent = new AnalyticsEvent("screen_open", "correlation-1", parameters);
            parameters[0] = new AnalyticsParameter("screen", "mutated");
            Assert.That(analyticsEvent.CopyParameters()[0].StringValue, Is.EqualTo("home"));

            Assert.Throws<ArgumentException>(() => AuthenticationResult.Failed(
                AuthenticationProvider,
                new FrameworkFailure(
                    FrameworkErrorCategory.Lifecycle,
                    FrameworkErrorCode.LifecycleFailure,
                    "错误分类不匹配。")));
        }

        [Test]
        public void 默认激活策略应对广告和埋点一律拒绝()
        {
            var policy = new DefaultDenySdkActivationPolicy();

            Assert.That(
                policy.IsAdvertisementActivationAllowed(AdvertisementProvider),
                Is.False);
            Assert.That(
                policy.IsAnalyticsActivationAllowed(
                    new SdkProviderId("test.analytics")),
                Is.False);
        }

        [Test]
        public async Task Disabled服务初始化后应返回未配置失败而非伪成功()
        {
            var authentication = new DisabledAuthenticationService();
            var advertisements = new DisabledAdvertisementService();
            var analytics = new DisabledAnalyticsService();
            var handle = CreateAdvertisementHandle();

            try
            {
                await authentication.InitializeAsync(CancellationToken.None);
                await advertisements.InitializeAsync(CancellationToken.None);
                await analytics.InitializeAsync(CancellationToken.None);

                Assert.That(authentication.State, Is.EqualTo(SdkCapabilityState.Disabled));
                Assert.That(advertisements.State, Is.EqualTo(SdkCapabilityState.Disabled));
                Assert.That(analytics.State, Is.EqualTo(SdkCapabilityState.Disabled));
                Assert.That(authentication.IsAvailable, Is.False);
                Assert.That(advertisements.IsAvailable, Is.False);
                Assert.That(analytics.IsAvailable, Is.False);

                var authenticationResult = await authentication.AuthenticateAsync(
                    new AuthenticationRequest(AuthenticationProvider),
                    CancellationToken.None);
                var loadResult = await advertisements.LoadAsync(
                    new AdvertisementLoadRequest(
                        handle.PlacementId,
                        handle.Format),
                    CancellationToken.None);
                var showResult = await advertisements.ShowAsync(handle, CancellationToken.None);
                var enqueueResult = analytics.Enqueue(
                    new AnalyticsEvent("screen_open", "disabled"));
                var flushResult = await analytics.FlushAsync(CancellationToken.None);

                AssertFailureCode(
                    authenticationResult.Failure,
                    FrameworkErrorCode.SdkProviderNotConfigured);
                AssertFailureCode(loadResult.Failure, FrameworkErrorCode.SdkProviderNotConfigured);
                AssertFailureCode(showResult.Failure, FrameworkErrorCode.SdkProviderNotConfigured);
                AssertFailureCode(enqueueResult.Failure, FrameworkErrorCode.SdkProviderNotConfigured);
                AssertFailureCode(flushResult.Failure, FrameworkErrorCode.SdkProviderNotConfigured);
            }
            finally
            {
                await analytics.ShutdownAsync(CancellationToken.None);
                await advertisements.ShutdownAsync(CancellationToken.None);
                await authentication.ShutdownAsync(CancellationToken.None);
            }
        }

        [Test]
        public async Task 初始化失败和调用方取消应分类且回滚部分状态()
        {
            var failed = new LifecycleProbe { ThrowDuringInitialization = true };
            try
            {
                var exception = await AssertFrameworkOperationExceptionAsync(
                    () => failed.InitializeAsync(CancellationToken.None));
                Assert.That(
                    exception.Failure.Category,
                    Is.EqualTo(FrameworkErrorCategory.ThirdPartySdk));
                Assert.That(
                    exception.Failure.Code,
                    Is.EqualTo(FrameworkErrorCode.SdkProviderInitializationFailed));
                Assert.That(failed.RollbackCallCount, Is.EqualTo(1));
                Assert.That(failed.State, Is.EqualTo(SdkCapabilityState.Faulted));
            }
            finally
            {
                await failed.ShutdownAsync(CancellationToken.None);
            }

            var cancelled = new LifecycleProbe { WaitForInitialization = true };
            using (var cancellation = new CancellationTokenSource())
            {
                try
                {
                    var initialization = cancelled.InitializeAsync(cancellation.Token);
                    await cancelled.InitializationEntered.Task;
                    cancellation.Cancel();

                    try
                    {
                        await initialization;
                        Assert.Fail("已取消的初始化不应返回成功。 ");
                    }
                    catch (OperationCanceledException)
                    {
                    }

                    Assert.That(cancelled.RollbackCallCount, Is.EqualTo(1));
                    Assert.That(cancelled.State, Is.EqualTo(SdkCapabilityState.Faulted));
                }
                finally
                {
                    cancelled.ReleaseInitialization.TrySetResult();
                    await cancelled.ShutdownAsync(CancellationToken.None);
                }
            }
        }

        [Test]
        public async Task 重复关闭应共用一次清理并进入终态()
        {
            var service = new LifecycleProbe { WaitForShutdown = true };
            await service.InitializeAsync(CancellationToken.None);

            var firstShutdown = service.ShutdownAsync(CancellationToken.None);
            await service.ShutdownEntered.Task;
            var secondShutdown = service.ShutdownAsync(CancellationToken.None);

            Assert.That(service.ShutdownCallCount, Is.EqualTo(1));
            service.ReleaseShutdown.TrySetResult();
            await firstShutdown;
            await secondShutdown;

            Assert.That(service.ShutdownCallCount, Is.EqualTo(1));
            Assert.That(service.State, Is.EqualTo(SdkCapabilityState.Shutdown));
            Assert.That(service.IsInitialized, Is.False);
        }

        [Test]
        public async Task 认证门面应在所有Provider之间保持全局单飞()
        {
            var adapter = new AuthenticationAdapterProbe(AuthenticationProvider);
            var authentication = new CompositeAuthenticationService(
                new IAuthenticationProviderAdapter[] { adapter });
            try
            {
                await adapter.InitializeAsync(CancellationToken.None);
                await authentication.InitializeAsync(CancellationToken.None);

                var request = new AuthenticationRequest(AuthenticationProvider);
                var first = authentication.AuthenticateAsync(request, CancellationToken.None);
                await adapter.AuthenticationEntered.Task;

                var duplicate = await AssertFrameworkOperationExceptionAsync(
                    () => authentication.AuthenticateAsync(request, CancellationToken.None));
                Assert.That(
                    duplicate.Failure.Code,
                    Is.EqualTo(FrameworkErrorCode.SdkOperationInProgress));
                Assert.That(adapter.AuthenticationCallCount, Is.EqualTo(1));

                adapter.CompleteAuthentication();
                var result = await first;
                Assert.That(result.Succeeded, Is.True);
                Assert.That(result.ProviderId, Is.EqualTo(AuthenticationProvider));
            }
            finally
            {
                await authentication.ShutdownAsync(CancellationToken.None);
                await adapter.ShutdownAsync(CancellationToken.None);
            }
        }

        [Test]
        public async Task 广告展示应只在提交点消费句柄且提交不可重复()
        {
            var adapter = new AdvertisementAdapterProbe(AdvertisementProvider);
            var activationPolicy = new MutableSdkActivationPolicy();
            activationPolicy.SetAdvertisementAllowed(adapter.ProviderId, true);
            var advertisements = new CompositeAdvertisementService(
                adapter,
                activationPolicy);
            try
            {
                await adapter.InitializeAsync(CancellationToken.None);
                await advertisements.InitializeAsync(CancellationToken.None);

                var loadResult = await advertisements.LoadAsync(
                    new AdvertisementLoadRequest(
                        adapter.Handle.PlacementId,
                        adapter.Handle.Format),
                    CancellationToken.None);
                Assert.That(loadResult.Succeeded, Is.True);

                var showResult = await advertisements.ShowAsync(
                    loadResult.Handle,
                    CancellationToken.None);
                Assert.That(showResult.Succeeded, Is.True);
                Assert.That(adapter.FirstCommitAccepted, Is.True);
                Assert.That(adapter.SecondCommitAccepted, Is.False);
                Assert.That(adapter.ShowCallCount, Is.EqualTo(1));

                var replay = await advertisements.ShowAsync(
                    loadResult.Handle,
                    CancellationToken.None);
                Assert.That(replay.Succeeded, Is.False);
                AssertFailureCode(replay.Failure, FrameworkErrorCode.AdvertisementNotLoaded);
                Assert.That(adapter.ShowCallCount, Is.EqualTo(1));
            }
            finally
            {
                await advertisements.ShutdownAsync(CancellationToken.None);
                await adapter.ShutdownAsync(CancellationToken.None);
            }
        }

        [Test]
        public async Task 广告撤回许可应使已加载句柄永久失效()
        {
            var adapter = new AdvertisementAdapterProbe(AdvertisementProvider);
            var activationPolicy = new MutableSdkActivationPolicy();
            activationPolicy.SetAdvertisementAllowed(adapter.ProviderId, true);
            var advertisements = new CompositeAdvertisementService(
                adapter,
                activationPolicy);
            try
            {
                await adapter.InitializeAsync(CancellationToken.None);
                await advertisements.InitializeAsync(CancellationToken.None);
                var loaded = await advertisements.LoadAsync(
                    new AdvertisementLoadRequest(
                        adapter.Handle.PlacementId,
                        adapter.Handle.Format),
                    CancellationToken.None);
                Assert.That(loaded.Succeeded, Is.True);

                activationPolicy.SetAdvertisementAllowed(adapter.ProviderId, false);
                activationPolicy.SetAdvertisementAllowed(adapter.ProviderId, true);
                var replay = await advertisements.ShowAsync(
                    loaded.Handle,
                    CancellationToken.None);
                Assert.That(replay.Succeeded, Is.False);
                AssertFailureCode(
                    replay.Failure,
                    FrameworkErrorCode.AdvertisementNotLoaded);
                Assert.That(adapter.ShowCallCount, Is.EqualTo(0));
            }
            finally
            {
                await advertisements.ShutdownAsync(CancellationToken.None);
                await adapter.ShutdownAsync(CancellationToken.None);
            }
        }

        [Test]
        public async Task 埋点队列应按Provider排序Flush并在满载时拒绝新事件()
        {
            var sentProviderIds = new List<string>();
            var beta = new AnalyticsSinkProbe(
                new SdkProviderId("test.analytics.beta"),
                sentProviderIds);
            var alpha = new AnalyticsSinkProbe(
                new SdkProviderId("test.analytics.alpha"),
                sentProviderIds);
            var activationPolicy = new MutableSdkActivationPolicy();
            activationPolicy.SetAnalyticsAllowed(beta.ProviderId, true);
            activationPolicy.SetAnalyticsAllowed(alpha.ProviderId, true);
            var analytics = new CompositeAnalyticsService(
                new IAnalyticsSinkAdapter[] { beta, alpha },
                activationPolicy,
                queueCapacity: 1);
            try
            {
                await beta.InitializeAsync(CancellationToken.None);
                await alpha.InitializeAsync(CancellationToken.None);
                await analytics.InitializeAsync(CancellationToken.None);

                var accepted = analytics.Enqueue(
                    new AnalyticsEvent("screen_open", "queue-1"));
                var rejected = analytics.Enqueue(
                    new AnalyticsEvent("screen_close", "queue-2"));
                Assert.That(accepted.Accepted, Is.True);
                Assert.That(rejected.Accepted, Is.False);
                AssertFailureCode(rejected.Failure, FrameworkErrorCode.AnalyticsQueueFull);

                var flushResult = await analytics.FlushAsync(CancellationToken.None);
                Assert.That(flushResult.Succeeded, Is.True);
                Assert.That(flushResult.FlushedEventCount, Is.EqualTo(1));
                Assert.That(
                    sentProviderIds,
                    Is.EqualTo(new[] { "test.analytics.alpha", "test.analytics.beta" }));
            }
            finally
            {
                await analytics.ShutdownAsync(CancellationToken.None);
                await alpha.ShutdownAsync(CancellationToken.None);
                await beta.ShutdownAsync(CancellationToken.None);
            }
        }

        [Test]
        public async Task 埋点撤回许可应立即清空队列并拒绝新事件()
        {
            var sentProviderIds = new List<string>();
            var sink = new AnalyticsSinkProbe(
                new SdkProviderId("test.analytics.consent"),
                sentProviderIds);
            var activationPolicy = new MutableSdkActivationPolicy();
            activationPolicy.SetAnalyticsAllowed(sink.ProviderId, true);
            var analytics = new CompositeAnalyticsService(
                new IAnalyticsSinkAdapter[] { sink },
                activationPolicy,
                queueCapacity: 2);
            try
            {
                await sink.InitializeAsync(CancellationToken.None);
                await analytics.InitializeAsync(CancellationToken.None);
                Assert.That(
                    analytics.Enqueue(new AnalyticsEvent("screen_open", "before-revoke")).Accepted,
                    Is.True);

                activationPolicy.SetAnalyticsAllowed(sink.ProviderId, false);
                Assert.That(analytics.IsAvailable, Is.False);
                var rejected = analytics.Enqueue(
                    new AnalyticsEvent("screen_close", "after-revoke"));
                Assert.That(rejected.Accepted, Is.False);
                AssertFailureCode(
                    rejected.Failure,
                    FrameworkErrorCode.SdkActivationNotAllowed);

                activationPolicy.SetAnalyticsAllowed(sink.ProviderId, true);
                var flush = await analytics.FlushAsync(CancellationToken.None);
                Assert.That(flush.Succeeded, Is.True);
                Assert.That(flush.FlushedEventCount, Is.EqualTo(0));
                Assert.That(sentProviderIds, Is.Empty);
            }
            finally
            {
                await analytics.ShutdownAsync(CancellationToken.None);
                await sink.ShutdownAsync(CancellationToken.None);
            }
        }

        private static AdvertisementHandle CreateAdvertisementHandle()
        {
            return new AdvertisementHandle(
                new Guid("19909dc8-1eaf-4f84-8e02-2b68e1880cd4"),
                AdvertisementProvider,
                new AdvertisementPlacementId("test-placement"),
                AdvertisementFormat.Rewarded);
        }

        private static async Task<FrameworkOperationException>
            AssertFrameworkOperationExceptionAsync(Func<UniTask> operation)
        {
            try
            {
                await operation();
            }
            catch (FrameworkOperationException exception)
            {
                return exception;
            }

            Assert.Fail("预期操作抛出 FrameworkOperationException。 ");
            return null;
        }

        private static void AssertFailureCode(
            FrameworkFailure? failure,
            FrameworkErrorCode expectedCode)
        {
            Assert.That(failure.HasValue, Is.True);
            Assert.That(
                failure.Value.Category,
                Is.EqualTo(FrameworkErrorCategory.ThirdPartySdk));
            Assert.That(failure.Value.Code, Is.EqualTo(expectedCode));
        }

        private sealed class LifecycleProbe : SdkLifecycleService
        {
            public UniTaskCompletionSource InitializationEntered { get; } =
                new UniTaskCompletionSource();

            public UniTaskCompletionSource ReleaseInitialization { get; } =
                new UniTaskCompletionSource();

            public UniTaskCompletionSource ShutdownEntered { get; } =
                new UniTaskCompletionSource();

            public UniTaskCompletionSource ReleaseShutdown { get; } =
                new UniTaskCompletionSource();

            public int InitializationCallCount { get; private set; }

            public int RollbackCallCount { get; private set; }

            public int ShutdownCallCount { get; private set; }

            public bool ThrowDuringInitialization { get; set; }

            public bool WaitForInitialization { get; set; }

            public bool WaitForShutdown { get; set; }

            protected override async UniTask InitializeCoreAsync(CancellationToken token)
            {
                InitializationCallCount++;
                InitializationEntered.TrySetResult();
                if (ThrowDuringInitialization)
                {
                    throw new InvalidOperationException("测试初始化失败。");
                }

                if (WaitForInitialization)
                {
                    await ReleaseInitialization.Task.AttachExternalCancellation(token);
                }
            }

            protected override UniTask RollbackInitializationAsync(CancellationToken token)
            {
                RollbackCallCount++;
                return UniTask.CompletedTask;
            }

            protected override async UniTask ShutdownCoreAsync(CancellationToken token)
            {
                ShutdownCallCount++;
                ShutdownEntered.TrySetResult();
                if (WaitForShutdown)
                {
                    await ReleaseShutdown.Task.AttachExternalCancellation(token);
                }
            }
        }

        private sealed class AuthenticationAdapterProbe :
            SdkLifecycleService,
            IAuthenticationProviderAdapter
        {
            private readonly UniTaskCompletionSource<AuthenticationResult> completion =
                new UniTaskCompletionSource<AuthenticationResult>();

            public AuthenticationAdapterProbe(SdkProviderId providerId)
            {
                ProviderId = providerId;
            }

            public UniTaskCompletionSource AuthenticationEntered { get; } =
                new UniTaskCompletionSource();

            public SdkProviderId ProviderId { get; }

            public int AuthenticationCallCount { get; private set; }

            public async UniTask<AuthenticationResult> AuthenticateAsync(
                AuthenticationRequest request,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                AuthenticationCallCount++;
                AuthenticationEntered.TrySetResult();
                return await completion.Task.AttachExternalCancellation(token);
            }

            public void CompleteAuthentication()
            {
                completion.TrySetResult(AuthenticationResult.Success(
                    ProviderId,
                    "subject-1",
                    new[]
                    {
                        new AuthenticationCredential(
                            AuthenticationCredentialKind.AuthorizationCode,
                            "仅限测试内存的短生命周期凭据"),
                    }));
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

        private sealed class AdvertisementAdapterProbe :
            SdkLifecycleService,
            IAdvertisementProviderAdapter
        {
            public AdvertisementAdapterProbe(SdkProviderId providerId)
            {
                ProviderId = providerId;
                Handle = new AdvertisementHandle(
                    new Guid("043cb737-43f5-4d5e-9da2-d0e811d14d79"),
                    providerId,
                    new AdvertisementPlacementId("rewarded-placement"),
                    AdvertisementFormat.Rewarded);
            }

            public SdkProviderId ProviderId { get; }

            public AdvertisementHandle Handle { get; }

            public bool FirstCommitAccepted { get; private set; }

            public bool SecondCommitAccepted { get; private set; }

            public int ShowCallCount { get; private set; }

            public UniTask<AdvertisementLoadResult> LoadAsync(
                AdvertisementLoadRequest request,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.FromResult(AdvertisementLoadResult.Success(Handle));
            }

            public UniTask<AdvertisementShowResult> ShowAsync(
                AdvertisementHandle handle,
                IAdvertisementPresentationCommit presentationCommit,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                ShowCallCount++;
                FirstCommitAccepted = presentationCommit.TryCommit();
                SecondCommitAccepted = presentationCommit.TryCommit();
                return UniTask.FromResult(AdvertisementShowResult.Success(handle, true));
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

        private sealed class AnalyticsSinkProbe : SdkLifecycleService, IAnalyticsSinkAdapter
        {
            private readonly ICollection<string> sentProviderIds;

            public AnalyticsSinkProbe(
                SdkProviderId providerId,
                ICollection<string> sentProviderIds)
            {
                ProviderId = providerId;
                this.sentProviderIds = sentProviderIds ??
                    throw new ArgumentNullException(nameof(sentProviderIds));
            }

            public SdkProviderId ProviderId { get; }

            public UniTask SendAsync(AnalyticsEvent analyticsEvent, CancellationToken token)
            {
                if (analyticsEvent == null)
                {
                    throw new ArgumentNullException(nameof(analyticsEvent));
                }

                token.ThrowIfCancellationRequested();
                sentProviderIds.Add(ProviderId.Value);
                return UniTask.CompletedTask;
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

        private sealed class MutableSdkActivationPolicy : ISdkActivationPolicy
        {
            private readonly Dictionary<SdkProviderId, bool> advertisementAllowed =
                new Dictionary<SdkProviderId, bool>();
            private readonly Dictionary<SdkProviderId, bool> analyticsAllowed =
                new Dictionary<SdkProviderId, bool>();

            public event Action<SdkActivationChange> ActivationChanged;

            public bool IsAdvertisementActivationAllowed(SdkProviderId providerId)
            {
                return advertisementAllowed.TryGetValue(providerId, out var allowed)
                    && allowed;
            }

            public bool IsAnalyticsActivationAllowed(SdkProviderId providerId)
            {
                return analyticsAllowed.TryGetValue(providerId, out var allowed)
                    && allowed;
            }

            public void SetAnalyticsAllowed(SdkProviderId providerId, bool allowed)
            {
                analyticsAllowed[providerId] = allowed;
                ActivationChanged?.Invoke(new SdkActivationChange(
                    SdkActivationCapability.Analytics,
                    providerId,
                    allowed));
            }

            public void SetAdvertisementAllowed(SdkProviderId providerId, bool allowed)
            {
                advertisementAllowed[providerId] = allowed;
                ActivationChanged?.Invoke(new SdkActivationChange(
                    SdkActivationCapability.Advertisements,
                    providerId,
                    allowed));
            }
        }
    }
}
