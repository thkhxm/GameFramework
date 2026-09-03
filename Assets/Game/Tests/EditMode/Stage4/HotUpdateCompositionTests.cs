using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Google.Protobuf;
using NUnit.Framework;
using TGF.Game.ConfigGenerated;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.HotUpdate.Entry;
using TGF.Game.Network.Contracts;
using UnityEngine;

namespace TGF.Game.Tests.EditMode.Stage4
{
    /// <summary>
    /// 验证热更新组合根只使用 AOT 稳定表现门面，并且失败时不会保留就绪状态。
    /// </summary>
    public sealed class HotUpdateCompositionTests
    {
        [Test]
        public async Task 热更新入口应显式装配业务网络与阶段4演示面板()
        {
            var log = new RecordingLogService();
            var network = new RecordingNetworkService();
            var entry = new FrameworkHotUpdateEntry();
            var presentation = new RecordingPresentationFacade();

            await entry.InitializeAsync(CreateContext(log, network), CancellationToken.None);
            await entry.EnterGameAsync(CancellationToken.None);
            await entry.BindPresentationAsync(presentation, CancellationToken.None);

            Assert.That(entry.Catalog, Is.Not.Null);
            Assert.That(entry.Gameplay, Is.Not.Null);
            Assert.That(entry.Activities, Is.Not.Null);
            Assert.That(entry.DemoPanel, Is.Not.Null);
            Assert.That(entry.EchoNetwork, Is.Not.Null);
            Assert.That(entry.NotificationPush, Is.Not.Null);
            Assert.That(entry.IsPresentationBound, Is.True);
            Assert.That(presentation.Input.GameplayModeApplied, Is.True);
            Assert.That(presentation.Camera.PriorityRigIds, Is.EqualTo(new[] { "launcher.main" }));
            Assert.That(presentation.Camera.BoundaryRigIds, Is.EqualTo(new[] { "launcher.main" }));
            Assert.That(presentation.Animation.AcquiredActorIds, Is.EqualTo(new[] { "launcher.animation-sample" }));
            Assert.That(presentation.Ui.OpenedPanelIds, Is.EqualTo(new[] { "ui.stage4.demo" }));
            Assert.That(presentation.Ui.LastItemCount, Is.EqualTo(2));
            Assert.That(network.SubscribeCount, Is.EqualTo(1));

            await entry.ShutdownAsync(CancellationToken.None);

            Assert.That(presentation.Ui.ClosedPanelIds, Is.EqualTo(new[] { "ui.stage4.demo" }));
            Assert.That(presentation.Animation.RecycledActorIds, Is.EqualTo(new[] { "launcher.animation-sample" }));
            Assert.That(network.DisposeSubscriptionCount, Is.EqualTo(1));
        }

        [Test]
        public async Task 表现层打开失败应回滚且不能声明绑定完成()
        {
            var log = new RecordingLogService();
            var entry = new FrameworkHotUpdateEntry();
            var presentation = new RecordingPresentationFacade
            {
                ThrowWhenOpening = true,
            };

            await entry.InitializeAsync(CreateContext(log, null), CancellationToken.None);
            await entry.EnterGameAsync(CancellationToken.None);

            FrameworkOperationException failure = null;
            try
            {
                await entry.BindPresentationAsync(presentation, CancellationToken.None);
            }
            catch (FrameworkOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.Operation, Is.EqualTo("HotUpdate.BindPresentation"));
            Assert.That(entry.IsPresentationBound, Is.False);
            Assert.That(presentation.Ui.OpenedPanelIds, Is.EqualTo(new[] { "ui.stage4.demo" }));
            Assert.That(presentation.Ui.ClosedPanelIds, Is.EqualTo(new[] { "ui.stage4.demo" }));
            Assert.That(presentation.Animation.RecycledActorIds, Is.EqualTo(new[] { "launcher.animation-sample" }));
            Assert.That(
                log.Warnings,
                Does.Contain("[STAGE4_NETWORK_NOT_CONFIGURED] 当前 IGameContext.Network 未实现 ITgfNetworkClient；继续离线业务流程。"));

            await entry.ShutdownAsync(CancellationToken.None);
        }

        private static IGameContext CreateContext(
            RecordingLogService log,
            INetworkService network)
        {
            return new TestGameContext(
                log,
                new FileConfigService("1.0.0"),
                network,
                new FixedTimeService());
        }

        private sealed class RecordingPresentationFacade : IHotUpdatePresentationFacade
        {
            public RecordingPresentationFacade()
            {
                Ui = new RecordingUiFacade(this);
                Input = new RecordingInputFacade();
                Camera = new RecordingCameraFacade();
                Animation = new RecordingAnimationFacade();
            }

            public bool ThrowWhenOpening { get; set; }

            public bool IsReady { get; private set; } = true;

            public RecordingUiFacade Ui { get; }

            public RecordingInputFacade Input { get; }

            public RecordingCameraFacade Camera { get; }

            public RecordingAnimationFacade Animation { get; }

            IHotUpdateUiFacade IHotUpdatePresentationFacade.Ui => Ui;

            IHotUpdateInputFacade IHotUpdatePresentationFacade.Input => Input;

            IHotUpdateCameraFacade IHotUpdatePresentationFacade.Camera => Camera;

            IHotUpdateAnimationFacade IHotUpdatePresentationFacade.Animation => Animation;

            public void Dispose()
            {
                IsReady = false;
            }
        }

        private sealed class RecordingUiFacade : IHotUpdateUiFacade
        {
            private readonly RecordingPresentationFacade owner;

            public RecordingUiFacade(RecordingPresentationFacade owner)
            {
                this.owner = owner;
            }

            public List<string> OpenedPanelIds { get; } = new List<string>();

            public List<string> ClosedPanelIds { get; } = new List<string>();

            public int LastItemCount { get; private set; }

            public bool IsReady => true;

            public UniTask OpenAsync(
                string panelId,
                IHotUpdateListDataSource dataSource,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                OpenedPanelIds.Add(panelId);
                LastItemCount = dataSource.Count;
                if (owner.ThrowWhenOpening)
                {
                    throw new InvalidOperationException("模拟面板打开失败。");
                }

                return UniTask.CompletedTask;
            }

            public UniTask<bool> CloseAsync(string panelId, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                ClosedPanelIds.Add(panelId);
                return UniTask.FromResult(true);
            }

            public UniTask<bool> BackAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.FromResult(false);
            }
        }

        private sealed class RecordingInputFacade : IHotUpdateInputFacade
        {
            public bool IsReady => true;

            public bool GameplayModeApplied { get; private set; }

            public event Action CancelIssued;

            public void SetGameplayMode()
            {
                GameplayModeApplied = true;
            }

            public void RaiseCancel()
            {
                CancelIssued?.Invoke();
            }
        }

        private sealed class RecordingCameraFacade : IHotUpdateCameraFacade
        {
            public List<string> PriorityRigIds { get; } = new List<string>();

            public List<string> BoundaryRigIds { get; } = new List<string>();

            public bool IsReady => true;

            public void SetPriority(string rigId, int priority)
            {
                PriorityRigIds.Add(rigId);
            }

            public void SetBoundary(string rigId, string boundaryId)
            {
                BoundaryRigIds.Add(rigId);
            }
        }

        private sealed class RecordingAnimationFacade : IHotUpdateAnimationFacade
        {
            public List<string> AcquiredActorIds { get; } = new List<string>();

            public List<string> RecycledActorIds { get; } = new List<string>();

            public bool IsReady => true;

            public void Acquire(string actorId, bool resetAnimator)
            {
                AcquiredActorIds.Add(actorId);
            }

            public void Recycle(string actorId)
            {
                RecycledActorIds.Add(actorId);
            }
        }

        private sealed class FileConfigService : IConfigService
        {
            private readonly Dictionary<ConfigId, ConfigSnapshot> snapshots;

            public FileConfigService(string dataVersion)
            {
                DataVersion = dataVersion;
                snapshots = new Dictionary<ConfigId, ConfigSnapshot>
                {
                    [LubanConfigIds.Metadata] = CreateSnapshot(
                        LubanConfigIds.Metadata,
                        LubanConfigIds.MetadataName),
                    [LubanConfigIds.Items] = CreateSnapshot(
                        LubanConfigIds.Items,
                        LubanConfigIds.ItemName),
                    [LubanConfigIds.StarterLoadout] = CreateSnapshot(
                        LubanConfigIds.StarterLoadout,
                        LubanConfigIds.StarterLoadoutName),
                };
            }

            public bool IsInitialized => true;

            public string DataVersion { get; }

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask<ConfigSnapshot> GetAsync(ConfigId id, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.FromResult(snapshots[id]);
            }

            private ConfigSnapshot CreateSnapshot(ConfigId id, string fileName)
            {
                string path = Path.Combine(
                    Application.dataPath,
                    "Game",
                    "Content",
                    "ConfigPackage",
                    "Data",
                    fileName + ".bytes");
                return new ConfigSnapshot(id, DataVersion, File.ReadAllBytes(path));
            }
        }

        private sealed class RecordingNetworkService : INetworkService, ITgfNetworkClient
        {
            public int SubscribeCount { get; private set; }

            public int DisposeSubscriptionCount { get; private set; }

            public bool IsInitialized => true;

            public bool IsConfigured => true;

            public NetworkConnectionState State => NetworkConnectionState.Disconnected;

            TgfNetworkSessionState ITgfNetworkClient.State => TgfNetworkSessionState.Disconnected;

            public event Action<TgfNetworkSessionState> StateChanged;

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask ConnectAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask DisconnectAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            Task ITgfNetworkClient.ConnectAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }

            Task ITgfNetworkClient.DisconnectAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }

            public Task<TgfCallResult<TResponse>> CallAsync<TRequest, TResponse>(
                TgfRequestRoute route,
                TRequest request,
                MessageParser<TResponse> responseParser,
                TimeSpan timeout,
                CancellationToken cancellationToken)
                where TRequest : class, IMessage<TRequest>
                where TResponse : class, IMessage<TResponse>
            {
                return Task.FromException<TgfCallResult<TResponse>>(
                    new NotSupportedException("测试网络不会发起请求。"));
            }

            public IDisposable Subscribe<TMessage>(
                TgfPushRoute route,
                MessageParser<TMessage> parser,
                Action<TMessage> handler)
                where TMessage : class, IMessage<TMessage>
            {
                SubscribeCount++;
                return new Subscription(this);
            }

            private sealed class Subscription : IDisposable
            {
                private RecordingNetworkService owner;

                public Subscription(RecordingNetworkService owner)
                {
                    this.owner = owner;
                }

                public void Dispose()
                {
                    if (owner == null)
                    {
                        return;
                    }

                    owner.DisposeSubscriptionCount++;
                    owner = null;
                }
            }
        }

        private sealed class FixedTimeService : ITimeService
        {
            public DateTimeOffset UtcNow => new DateTimeOffset(
                2026,
                8,
                27,
                0,
                0,
                0,
                TimeSpan.Zero);

            public double RealtimeSinceStartup => 1d;

            public float DeltaTime => 1f / 60f;

            public float UnscaledDeltaTime => 1f / 60f;
        }

        private sealed class TestGameContext : IGameContext
        {
            public TestGameContext(
                ILogService log,
                IConfigService config,
                INetworkService network,
                ITimeService time)
            {
                Log = log;
                Config = config;
                Network = network;
                Time = time;
                Localization = new IdentityLocalizationService();
            }

            public ILogService Log { get; }

            public ITimeService Time { get; }

            public IResourceService Resources => null;

            public IConfigService Config { get; }

            public INetworkService Network { get; }

            public ISaveService Save => null;

            public IPlatformService Platform => null;

            public IAuthenticationService Authentication => null;

            public IAdvertisementService Advertisements => null;

            public IAnalyticsService Analytics => null;

            public ILocalizationService Localization { get; }

            public IAudioService Audio => null;

            public IPerformanceService Performance => null;
        }

        private sealed class IdentityLocalizationService : ILocalizationService
        {
            public bool IsInitialized => true;

            public string CurrentLocale => "zh-CN";

            public UniTask InitializeAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public UniTask ShutdownAsync(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public string GetText(string key) => "本地化:" + key;

            public string GetText(string key, params object[] arguments) => GetText(key);

            public UniTask SetLocaleAsync(string localeCode, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }
        }

        private sealed class RecordingLogService : ILogService
        {
            public List<string> Warnings { get; } = new List<string>();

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
                Warnings.Add(message);
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
            }
        }
    }
}
