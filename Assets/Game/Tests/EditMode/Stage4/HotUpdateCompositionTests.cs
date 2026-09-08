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
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Tests.EditMode.Stage4
{
    /// <summary>
    /// 验证框架热更新组合根可由产品扩展，并且不再强制装配阶段演示。
    /// </summary>
    public sealed class HotUpdateCompositionTests
    {
        [Test]
        public async Task 热更新入口应装配当前产品模块且不启动阶段演示()
        {
            var log = new RecordingLogService();
            var network = new RecordingNetworkService();
            var entry = new FrameworkHotUpdateEntry();
            var presentation = new RecordingPresentationFacade();

            await entry.InitializeAsync(CreateContext(log, network), CancellationToken.None);
            await entry.EnterGameAsync(CancellationToken.None);
            await entry.BindPresentationAsync(presentation, CancellationToken.None);

            Assert.That(entry.IsPresentationBound, Is.True);
            Assert.That(
                presentation.Ui.OpenedPanelIds,
                Does.Not.Contain("ui.stage4.demo"));
            Assert.That(presentation.Input.GameplayModeApplied, Is.False);
            Assert.That(presentation.Camera.PriorityRigIds, Is.Empty);
            Assert.That(presentation.Camera.BoundaryRigIds, Is.Empty);
            Assert.That(presentation.Animation.AcquiredActorIds, Is.Empty);
            Assert.That(network.SubscribeCount, Is.Zero);

            HotUpdateConfigCatalogSnapshot catalog =
                await entry.ReadCurrentConfigCatalogAsync(CancellationToken.None);
            Assert.That(catalog.ItemCount, Is.EqualTo(2));

            await entry.ShutdownAsync(CancellationToken.None);

            Assert.That(
                presentation.Ui.ClosedPanelIds,
                Does.Not.Contain("ui.stage4.demo"));
            Assert.That(presentation.Animation.RecycledActorIds, Is.Empty);
            Assert.That(network.DisposeSubscriptionCount, Is.Zero);
        }

        [Test]
        public async Task 表现层门面未就绪时不得声明绑定完成()
        {
            var log = new RecordingLogService();
            var entry = new FrameworkHotUpdateEntry();
            var presentation = new RecordingPresentationFacade
            {
                IsReady = false,
            };

            await entry.InitializeAsync(CreateContext(log, null), CancellationToken.None);
            await entry.EnterGameAsync(CancellationToken.None);

            InvalidOperationException failure = null;
            try
            {
                await entry.BindPresentationAsync(presentation, CancellationToken.None);
            }
            catch (InvalidOperationException exception)
            {
                failure = exception;
            }

            Assert.That(failure, Is.Not.Null);
            Assert.That(entry.IsPresentationBound, Is.False);
            Assert.That(presentation.Ui.OpenedPanelIds, Is.Empty);
            Assert.That(presentation.Ui.ClosedPanelIds, Is.Empty);
            Assert.That(presentation.Animation.RecycledActorIds, Is.Empty);
            Assert.That(log.Warnings, Is.Empty);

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

            public bool IsReady { get; set; } = true;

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

            public List<IHotUpdateUiPayload> OpenedPayloads { get; } =
                new List<IHotUpdateUiPayload>();

            public bool IsReady => true;

            public UniTask OpenAsync(
                string panelId,
                IHotUpdateUiPayload payload,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                OpenedPanelIds.Add(panelId);
                OpenedPayloads.Add(payload);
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
                Resources = new NoOpResourceService();
                Localization = new IdentityLocalizationService();
            }

            public ILogService Log { get; }

            public ITimeService Time { get; }

            public IResourceService Resources { get; }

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

        private sealed class NoOpResourceService : IResourceService
        {
            public bool IsInitialized => true;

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

            public UniTask<AssetLease<T>> LoadAssetAsync<T>(AssetId id, CancellationToken token)
                where T : UnityEngine.Object
            {
                token.ThrowIfCancellationRequested();
                Font font = AssetDatabase.LoadAssetAtPath<Font>(
                    "Assets/Game/Content/BootstrapPackage/Fonts/NotoSansSC-Regular.otf");
                if (typeof(T) != typeof(Font) || font == null)
                {
                    throw new NotSupportedException("该测试只提供登录面板中文字体。");
                }

                var asset = (T)(UnityEngine.Object)font;
                return UniTask.FromResult(
                    new AssetLease<T>(Guid.NewGuid(), id, asset, Release));
            }

            public UniTask<SceneLease> LoadSceneAsync(
                SceneId id,
                LoadSceneMode mode,
                CancellationToken token)
            {
                throw new NotSupportedException("该测试不会触发登录场景加载。");
            }

            public UniTask DownloadAsync(
                ResourceDownloadPlan plan,
                IProgress<float> progress,
                CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                return UniTask.CompletedTask;
            }

            public void Release(IAssetLease lease)
            {
            }

            public void Release(ISceneLease lease)
            {
            }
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
