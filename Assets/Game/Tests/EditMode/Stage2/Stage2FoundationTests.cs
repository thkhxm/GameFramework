using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using TGF.Game.Save;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Tests.EditMode.Stage2
{
    /// <summary>
    /// 验证阶段二稳定契约、生命周期、状态机和数据所有权。
    /// </summary>
    public sealed class Stage2FoundationTests
    {
        [Test]
        public void GameContextRejectsMissingDependencies()
        {
            Assert.Throws<ArgumentNullException>(() => new GameContext(
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null));
        }

        [Test]
        public void 构建身份提供器应原子切换版本且保留固定发布字段()
        {
            var initial = new BuildIdentity("build-1", "resource-1", "code-1", "channel-1");
            var provider = new AtomicBuildIdentityProvider(initial);
            BuildIdentity observed = null;
            provider.Changed += value => observed = value;

            var updated = provider.UpdateVersions(
                resourceVersion: "resource-2",
                codeVersion: "code-2",
                configVersion: "config-2");

            Assert.That(provider.Current, Is.SameAs(updated));
            Assert.That(observed, Is.SameAs(updated));
            Assert.That(updated.Build, Is.EqualTo(initial.Build));
            Assert.That(updated.Channel, Is.EqualTo(initial.Channel));
            Assert.That(updated.ResourceVersion, Is.EqualTo("resource-2"));
            Assert.That(updated.CodeVersion, Is.EqualTo("code-2"));
            Assert.That(updated.ConfigVersion, Is.EqualTo("config-2"));
            Assert.That(initial.ResourceVersion, Is.EqualTo("resource-1"));
        }

        [Test]
        public void 构建身份观察者失败不得回滚提交或阻断后续观察者()
        {
            var provider = new AtomicBuildIdentityProvider(
                new BuildIdentity("build", "resource-1", "code-1", "channel"));
            BuildIdentity observed = null;
            provider.Changed += _ => throw new InvalidOperationException("观察者测试失败");
            provider.Changed += value => observed = value;

            BuildIdentity updated = null;
            Assert.DoesNotThrow(() =>
                updated = provider.UpdateVersions(
                    resourceVersion: "resource-2",
                    codeVersion: "code-2"));

            Assert.That(provider.Current, Is.SameAs(updated));
            Assert.That(observed, Is.SameAs(updated));
        }

        [Test]
        public async Task AsyncStateMachineExecutesEnterTransitionAndExitInOrder()
        {
            var events = new List<string>();
            var machine = new AsyncStateMachine<List<string>>(events);
            var first = new RecordingState("first");
            var second = new RecordingState("second");

            await machine.StartAsync(first, CancellationToken.None);
            machine.Tick(0.25f);
            await machine.TransitionAsync(second, CancellationToken.None);
            await machine.ShutdownAsync(CancellationToken.None);

            Assert.That(events, Is.EqualTo(new[]
            {
                "first.enter",
                "first.tick:0.25",
                "first.exit",
                "second.enter",
                "second.exit",
            }));
            Assert.That(machine.Current, Is.Null);
        }

        [Test]
        public async Task AsyncStateMachinePropagatesCancellation()
        {
            var machine = new AsyncStateMachine<List<string>>(new List<string>());
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            try
            {
                await machine.StartAsync(new RecordingState("cancelled"), cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            Assert.Fail("已取消的状态机启动必须传播取消异常。");
        }

        [Test]
        public async Task ResourceLeaseAndConfigSnapshotPreserveOwnership()
        {
            var log = new RecordingLogService();
            var resources = new BootstrapResourceService(log);
            var asset = ScriptableObject.CreateInstance<TestAsset>();
            var assetId = new AssetId("test.asset");
            resources.RegisterBootstrapAsset(assetId, asset);
            await resources.InitializeAsync(CancellationToken.None);

            var lease = await resources.LoadAssetAsync<TestAsset>(assetId, CancellationToken.None);
            Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(1));
            Assert.That(lease.Asset, Is.SameAs(asset));
            lease.Dispose();
            lease.Dispose();
            Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);

            var explicitlyReleased = await resources.LoadAssetAsync<TestAsset>(
                assetId,
                CancellationToken.None);
            resources.Release(explicitlyReleased);
            Assert.That(explicitlyReleased.IsReleased, Is.True);
            Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);

            var original = new byte[] { 1, 2, 3 };
            var config = new MemoryConfigService("test");
            config.Register(new ConfigSnapshot(new ConfigId("sample"), "1", original));
            original[0] = 9;
            await config.InitializeAsync(CancellationToken.None);
            var snapshot = await config.GetAsync(new ConfigId("sample"), CancellationToken.None);
            var firstRead = snapshot.CopyData();
            firstRead[1] = 8;
            var secondRead = (await config.GetAsync(new ConfigId("sample"), CancellationToken.None)).CopyData();
            Assert.That(secondRead, Is.EqualTo(new byte[] { 1, 2, 3 }));

            await config.ShutdownAsync(CancellationToken.None);
            await resources.ShutdownAsync(CancellationToken.None);
            UnityEngine.Object.DestroyImmediate(asset);
        }

        [Test]
        public async Task MemorySaveCopiesInputAndOutputBuffers()
        {
            var service = new MemorySaveService();
            var slot = new SaveSlotId("profile-1");
            await service.InitializeAsync(CancellationToken.None);

            var input = new byte[] { 4, 5, 6 };
            await service.WriteAsync(slot, input, CancellationToken.None);
            input[0] = 0;
            var firstRead = await service.ReadAsync(slot, CancellationToken.None);
            firstRead[1] = 0;
            var secondRead = await service.ReadAsync(slot, CancellationToken.None);

            Assert.That(secondRead, Is.EqualTo(new byte[] { 4, 5, 6 }));
            Assert.That(await service.ExistsAsync(slot, CancellationToken.None), Is.True);
            await service.DeleteAsync(slot, CancellationToken.None);
            Assert.That(await service.ExistsAsync(slot, CancellationToken.None), Is.False);
            await service.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task DeferredNetworkReportsStableNotConfiguredFailure()
        {
            var service = new DeferredNetworkService();
            await service.InitializeAsync(CancellationToken.None);

            var exception = Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                await service.ConnectAsync(CancellationToken.None));
            Assert.That(exception.Failure.Category, Is.EqualTo(FrameworkErrorCategory.Network));
            Assert.That(exception.Failure.Code, Is.EqualTo(FrameworkErrorCode.NetworkNotConfigured));
            Assert.That(exception.Operation, Is.EqualTo("Network.Connect"));

            await service.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public async Task ManagedPerformanceFallbackProducesDeterministicManagedSnapshot()
        {
            var service = new ManagedPerformanceService();
            await service.InitializeAsync(CancellationToken.None);
            service.Submit(new SimulationCommandBatch(new[]
            {
                new SimulationCommand(2, SimulationCommandKind.SetPosition, 5f, 6f),
                new SimulationCommand(1, SimulationCommandKind.SetPosition, 1f, 2f),
                new SimulationCommand(1, SimulationCommandKind.AddPosition, 3f, 4f),
            }));

            service.Tick(0.016f);
            var snapshot = service.GetLatestSnapshot();
            Assert.That(service.EntitiesEnabled, Is.False);
            Assert.That(snapshot.Count, Is.EqualTo(2));
            Assert.That(snapshot[0].EntityId, Is.EqualTo(1));
            Assert.That(snapshot[0].X, Is.EqualTo(4f));
            Assert.That(snapshot[0].Y, Is.EqualTo(6f));
            Assert.That(snapshot[1].EntityId, Is.EqualTo(2));

            await service.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public void 应用退出边界应把原始非零退出码交给唯一有序关闭处理器()
        {
            var exitCodes = new List<int>();
            Func<int, bool> handler = exitCode =>
            {
                exitCodes.Add(exitCode);
                return true;
            };

            FrameworkApplicationLifetime.RegisterQuitHandler(handler);
            FrameworkApplicationLifetime.RegisterQuitHandler(handler);
            try
            {
                Assert.That(
                    FrameworkApplicationLifetime.HasRegisteredQuitHandler,
                    Is.True);
                Assert.Throws<InvalidOperationException>(() =>
                    FrameworkApplicationLifetime.RegisterQuitHandler(_ => true));
                FrameworkApplicationLifetime.RequestQuit(42);
            }
            finally
            {
                FrameworkApplicationLifetime.UnregisterQuitHandler(handler);
            }

            Assert.That(exitCodes, Is.EqualTo(new[] { 42 }));
            Assert.That(
                FrameworkApplicationLifetime.HasRegisteredQuitHandler,
                Is.False);
        }

        [Test]
        public async Task 后台线程退出请求应切回Unity主线程再进入有序关闭边界()
        {
            var handled = new UniTaskCompletionSource<int>();
            int mainThreadId = Thread.CurrentThread.ManagedThreadId;
            Func<int, bool> handler = exitCode =>
            {
                handled.TrySetResult(Thread.CurrentThread.ManagedThreadId);
                return true;
            };
            FrameworkApplicationLifetime.RegisterQuitHandler(handler);
            try
            {
                await AwaitWithTestTimeoutAsync(
                    Task.Run(() => FrameworkApplicationLifetime.RequestQuit(23)).AsUniTask(),
                    "后台线程提交退出请求");
                int handledThreadId = await AwaitWithTestTimeoutAsync(
                    handled.Task,
                    "后台退出请求切回主线程");
                Assert.That(handledThreadId, Is.EqualTo(mainThreadId));
            }
            finally
            {
                FrameworkApplicationLifetime.UnregisterQuitHandler(handler);
            }
        }

        [Test]
        public async Task CompositionRootStartsAndStopsServicesInExplicitOrder()
        {
            var events = new List<string>();
            var root = CreateRoot(events, null);

            var result = await root.InitializeAsync(CancellationToken.None);
            Assert.That(result.Succeeded, Is.True);
            Assert.That(root.State, Is.EqualTo(BootstrapLifecycleState.Running));

            await root.ShutdownAsync(CancellationToken.None);
            Assert.That(root.State, Is.EqualTo(BootstrapLifecycleState.Shutdown));
            Assert.That(events, Is.EqualTo(new[]
            {
                "start:telemetry",
                "start:platform",
                "start:resource",
                "start:config",
                "start:save",
                "start:localization",
                "start:audio",
                "start:network",
                "start:performance",
                "report:telemetry",
                "stop:performance",
                "stop:network",
                "stop:audio",
                "stop:localization",
                "stop:save",
                "stop:config",
                "stop:resource",
                "stop:platform",
                "stop:telemetry",
            }));
        }

        [Test]
        public void CompositionRoot应在基础服务之后装配Sdk并为反向关闭保留顺序()
        {
            var root = CreateRoot(new List<string>(), null);
            var services = root.ServicesInStartOrder;

            Assert.That(services, Has.Count.EqualTo(12));
            for (var index = 0; index < 9; index++)
            {
                Assert.That(services[index].GetType().Name, Is.EqualTo("ServiceDouble"));
            }

            Assert.That(
                services[9].GetType().Name,
                Is.EqualTo("DisabledAuthenticationService"));
            Assert.That(
                services[10].GetType().Name,
                Is.EqualTo("DisabledAdvertisementService"));
            Assert.That(
                services[11].GetType().Name,
                Is.EqualTo("DisabledAnalyticsService"));
        }

        [Test]
        public async Task CompositionRoot按热更新表现层与基础服务的固定顺序关闭且保持幂等()
        {
            var events = new List<string>();
            var hotUpdate = new RecordingHotUpdateRuntime(events);
            var root = CreateRoot(events, null, hotUpdate);

            BootstrapRunResult result = await root.InitializeAsync(CancellationToken.None);
            Assert.That(result.Succeeded, Is.True);

            var presentationShutdownCount = 0;
            await root.ShutdownAsync(
                CancellationToken.None,
                _ =>
                {
                    Assert.That(hotUpdate.IsInitialized, Is.False);
                    presentationShutdownCount++;
                    events.Add("stop:presentation");
                    return UniTask.CompletedTask;
                });
            await root.ShutdownAsync(
                CancellationToken.None,
                _ =>
                {
                    presentationShutdownCount++;
                    events.Add("stop:presentation-duplicate");
                    return UniTask.CompletedTask;
                });

            Assert.That(root.State, Is.EqualTo(BootstrapLifecycleState.Shutdown));
            Assert.That(presentationShutdownCount, Is.EqualTo(1));
            Assert.That(events, Is.EqualTo(new[]
            {
                "start:telemetry",
                "start:platform",
                "start:resource",
                "start:config",
                "start:save",
                "start:localization",
                "start:audio",
                "start:network",
                "start:performance",
                "start:hotupdate",
                "report:telemetry",
                "stop:hotupdate",
                "stop:presentation",
                "stop:performance",
                "stop:network",
                "stop:audio",
                "stop:localization",
                "stop:save",
                "stop:config",
                "stop:resource",
                "stop:platform",
                "stop:telemetry",
            }));
        }

        [Test]
        public void CompositionRoot关闭边界失败后仍应释放全部服务并进入Shutdown()
        {
            var events = new List<string>();
            var hotUpdate = new RecordingHotUpdateRuntime(events, failOnShutdown: true);
            var root = CreateRoot(events, null, hotUpdate);
            Assert.That(
                root.InitializeAsync(CancellationToken.None).GetAwaiter().GetResult().Succeeded,
                Is.True);

            FrameworkOperationException failure = Assert.ThrowsAsync<FrameworkOperationException>(
                async () => await root.ShutdownAsync(
                    CancellationToken.None,
                    _ =>
                    {
                        events.Add("stop:presentation");
                        throw new InvalidOperationException("模拟表现层关闭失败。");
                    }));

            Assert.That(failure.Operation, Is.EqualTo("Bootstrap.Shutdown"));
            Assert.That(failure.InnerException, Is.TypeOf<InvalidOperationException>());
            Assert.That(
                failure.InnerException.Message,
                Is.EqualTo("模拟热更新关闭失败。"));
            Assert.That(root.State, Is.EqualTo(BootstrapLifecycleState.Shutdown));
            Assert.That(events, Does.Contain("stop:hotupdate"));
            Assert.That(events, Does.Contain("stop:presentation"));
            Assert.That(
                events.IndexOf("stop:hotupdate"),
                Is.LessThan(events.IndexOf("stop:presentation")));
            Assert.That(
                events.IndexOf("stop:presentation"),
                Is.LessThan(events.IndexOf("stop:performance")));
            Assert.That(events.GetRange(events.Count - 9, 9), Is.EqualTo(new[]
            {
                "stop:performance",
                "stop:network",
                "stop:audio",
                "stop:localization",
                "stop:save",
                "stop:config",
                "stop:resource",
                "stop:platform",
                "stop:telemetry",
            }));
        }

        [Test]
        public async Task CompositionRoot初始化失败后应逆序释放全部服务()
        {
            var events = new List<string>();
            var root = CreateRoot(events, "save");

            var result = await root.InitializeAsync(CancellationToken.None);

            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Failure.HasValue, Is.True);
            Assert.That(result.Failure.Value.Category, Is.EqualTo(FrameworkErrorCategory.Lifecycle));
            Assert.That(root.State, Is.EqualTo(BootstrapLifecycleState.Faulted));
            Assert.That(events, Is.EqualTo(new[]
            {
                "start:telemetry",
                "start:platform",
                "start:resource",
                "start:config",
                "start:save",
                "stop:performance",
                "stop:network",
                "stop:audio",
                "stop:localization",
                "stop:save",
                "stop:config",
                "stop:resource",
                "stop:platform",
                "stop:telemetry",
            }));

            await root.ShutdownAsync(CancellationToken.None);
        }

        [Test]
        public void StableContractsDoNotExposeNativeOrDotsTypes()
        {
            var forbiddenPrefixes = new[]
            {
                "Unity.Collections.",
                "Unity.Jobs.",
                "Unity.Entities.",
                "Unity.Burst.",
            };
            var assemblies = new[]
            {
                typeof(FrameworkFailure).Assembly,
                typeof(IGameContext).Assembly,
            };

            foreach (var assembly in assemblies)
            {
                foreach (var type in assembly.GetExportedTypes())
                {
                    foreach (var member in type.GetMembers())
                    {
                        var signature = member.ToString();
                        foreach (var prefix in forbiddenPrefixes)
                        {
                            Assert.That(signature, Does.Not.Contain(prefix), $"{type.FullName}.{member.Name}");
                        }
                    }
                }
            }
        }

        private static async UniTask<T> AwaitWithTestTimeoutAsync<T>(
            UniTask<T> operation,
            string operationName)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                try
                {
                    return await operation.AttachExternalCancellation(timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    throw new AssertionException($"测试异步操作超时：{operationName}。");
                }
            }
        }

        private static async UniTask AwaitWithTestTimeoutAsync(
            UniTask operation,
            string operationName)
        {
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            {
                try
                {
                    await operation.AttachExternalCancellation(timeout.Token);
                }
                catch (OperationCanceledException) when (timeout.IsCancellationRequested)
                {
                    throw new AssertionException($"测试异步操作超时：{operationName}。");
                }
            }
        }

        private static BootstrapCompositionRoot CreateRoot(
            List<string> events,
            string failingService,
            IHotUpdateRuntime hotUpdate = null)
        {
            var log = new RecordingLogService();
            var telemetry = new ServiceDouble("telemetry", events, failingService);
            var platform = new ServiceDouble("platform", events, failingService);
            var resource = new ServiceDouble("resource", events, failingService);
            var config = new ServiceDouble("config", events, failingService);
            var save = new ServiceDouble("save", events, failingService);
            var localization = new ServiceDouble("localization", events, failingService);
            var audio = new ServiceDouble("audio", events, failingService);
            var network = new ServiceDouble("network", events, failingService);
            var performance = new ServiceDouble("performance", events, failingService);

            return new BootstrapCompositionRoot(
                log,
                new FixedTimeService(),
                resource,
                config,
                network,
                save,
                platform,
                localization,
                audio,
                performance,
                telemetry,
                hotUpdate);
        }

        private sealed class TestAsset : ScriptableObject
        {
        }

        private sealed class RecordingState : IState<List<string>>
        {
            private readonly string name;

            public RecordingState(string name)
            {
                this.name = name;
            }

            public UniTask EnterAsync(List<string> context, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                context.Add($"{name}.enter");
                return UniTask.CompletedTask;
            }

            public void Tick(List<string> context, float deltaTime)
            {
                context.Add($"{name}.tick:{deltaTime:0.00}");
            }

            public UniTask ExitAsync(List<string> context, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                context.Add($"{name}.exit");
                return UniTask.CompletedTask;
            }
        }

        private sealed class FixedTimeService : ITimeService
        {
            public DateTimeOffset UtcNow => DateTimeOffset.UnixEpoch;

            public double RealtimeSinceStartup => 0d;

            public float DeltaTime => 0f;

            public float UnscaledDeltaTime => 0f;
        }

        private sealed class RecordingLogService : ILogService
        {
            public BuildIdentity Identity { get; } = new BuildIdentity("test", "test", "test", "test");

            public void Write(StructuredLogEvent logEvent)
            {
            }

            public void Trace(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Information(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Warning(string category, string operation, string message, string correlationId = "")
            {
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
            }
        }

        private sealed class ServiceDouble :
            IResourceService,
            IConfigService,
            INetworkService,
            ISaveService,
            IPlatformService,
            ILocalizationService,
            IAudioService,
            IPerformanceService,
            ITelemetryService
        {
            private readonly string name;
            private readonly List<string> events;
            private readonly string failingService;

            public ServiceDouble(string name, List<string> events, string failingService)
            {
                this.name = name;
                this.events = events;
                this.failingService = failingService;
            }

            public bool IsInitialized { get; private set; }

            public string DataVersion => "test";

            public bool IsConfigured => false;

            public NetworkConnectionState State => NetworkConnectionState.Disabled;

            public RuntimePlatformId Platform => RuntimePlatformId.Editor;

            public string Channel => "test";

            public string CurrentLocale => "zh-CN";

            public bool EntitiesEnabled => false;

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                events.Add($"start:{name}");
                if (string.Equals(name, failingService, StringComparison.Ordinal))
                {
                    throw new FrameworkOperationException(
                        $"Test.{name}",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Lifecycle,
                            FrameworkErrorCode.LifecycleFailure,
                            $"测试服务 {name} 初始化失败。"));
                }

                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                events.Add($"stop:{name}");
                IsInitialized = false;
                return UniTask.CompletedTask;
            }

            public void Report(TelemetryEvent telemetryEvent) => events.Add($"report:{name}");

            public UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
                where T : UnityEngine.Object => throw new NotSupportedException();

            public UniTask<SceneLease> LoadSceneAsync(SceneId id, LoadSceneMode mode, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask DownloadAsync(ResourceDownloadPlan plan, IProgress<float> progress, CancellationToken token) =>
                throw new NotSupportedException();

            public void Release(IAssetLease lease)
            {
            }

            public void Release(ISceneLease lease)
            {
            }

            public UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask ConnectAsync(CancellationToken token) => throw new NotSupportedException();

            public UniTask DisconnectAsync(CancellationToken token) => UniTask.CompletedTask;

            public UniTask<bool> ExistsAsync(SaveSlotId slotId, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask<byte[]> ReadAsync(SaveSlotId slotId, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask WriteAsync(SaveSlotId slotId, byte[] data, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask DeleteAsync(SaveSlotId slotId, CancellationToken token) =>
                throw new NotSupportedException();

            public UniTask<LoginResult> LoginAsync(CancellationToken token) => throw new NotSupportedException();

            public UniTask<PaymentResult> PayAsync(PaymentRequest request, CancellationToken token) =>
                throw new NotSupportedException();

            public void ReportEvent(AnalyticsEvent analyticsEvent)
            {
            }

            public string GetText(string key) => key;

            public string GetText(string key, params object[] arguments) => key;

            public UniTask SetLocaleAsync(string localeCode, CancellationToken token) => UniTask.CompletedTask;

            public float GetBusVolume(AudioBus bus) => 1f;

            public void SetBusVolume(AudioBus bus, float volume)
            {
            }

            public UniTask<AudioPlaybackHandle> PlayAsync(AudioPlayRequest request, CancellationToken token) =>
                throw new NotSupportedException();

            public bool Stop(AudioPlaybackHandle handle) => false;

            public void Submit(SimulationCommandBatch commands)
            {
            }

            public void Tick(float deltaTime)
            {
            }

            public SimulationSnapshot GetLatestSnapshot() =>
                new SimulationSnapshot(0, Array.Empty<SimulationEntitySnapshot>());

            public void Reset()
            {
            }
        }

        private sealed class RecordingHotUpdateRuntime : IHotUpdateRuntime
        {
            private readonly List<string> events;
            private readonly bool failOnShutdown;

            public RecordingHotUpdateRuntime(
                List<string> events,
                bool failOnShutdown = false)
            {
                this.events = events;
                this.failOnShutdown = failOnShutdown;
            }

            public bool IsInitialized { get; private set; }

            public string LoadedCodeVersion => IsInitialized ? "test-v1" : string.Empty;

            public IHotUpdateEntry Entry => null;

            public UniTask InitializeAsync(IGameContext context, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                events.Add("start:hotupdate");
                IsInitialized = true;
                return UniTask.CompletedTask;
            }

            public void Tick(float deltaTime)
            {
            }

            public void LateTick(float deltaTime)
            {
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                events.Add("stop:hotupdate");
                IsInitialized = false;
                if (failOnShutdown)
                {
                    throw new InvalidOperationException("模拟热更新关闭失败。");
                }

                return UniTask.CompletedTask;
            }
        }
    }
}
