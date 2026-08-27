using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.ConfigGenerated;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.HotUpdate.Activities;
using TGF.Game.HotUpdate.Gameplay;
using TGF.Game.HotUpdate.NetworkHandlers;
using TGF.Game.HotUpdate.UI.Demo;
using TGF.Game.Network.Contracts;

namespace TGF.Game.HotUpdate.Entry
{
    /// <summary>
    /// 热更新业务的唯一组合根。所有业务、活动、UI 与网络处理器都只能由此向下装配，
    /// 其依赖方向固定为 Entry 指向各业务模块，禁止业务模块反向引用 Entry。
    /// </summary>
    public sealed class FrameworkHotUpdateEntry :
        IHotUpdateEntry,
        IHotUpdatePresentationBinder,
        IHotUpdateConfigRefreshProbe
    {
        private const string LauncherCameraRigId = "launcher.main";
        private const string LauncherCameraBoundaryId = "launcher.bounds";
        private const string LauncherAnimationActorId = "launcher.animation-sample";

        private IGameContext context;
        private GameConfigCatalog catalog;
        private GameplaySession gameplay;
        private ActivityTimeline activities;
        private DemoPanelPresenter demoPanelPresenter;
        private InventoryListDataSource inventoryDataSource;
        private EchoNetworkHandler echoNetworkHandler;
        private NotificationPushHandler notificationPushHandler;
        private IHotUpdatePresentationFacade presentation;
        private bool animationAcquired;
        private bool entered;
        private bool presentationBound;
        private long frameSequence;

        public static string GetCodeBehaviorVersion() => "hotupdate-code-v2";

        public bool IsPresentationBound => presentationBound;

        public GameConfigCatalog Catalog => catalog;

        public GameplaySession Gameplay => gameplay;

        public ActivityTimeline Activities => activities;

        public DemoPanelPresenter DemoPanel => demoPanelPresenter;

        public EchoNetworkHandler EchoNetwork => echoNetworkHandler;

        public NotificationPushHandler NotificationPush => notificationPushHandler;

        public async UniTask InitializeAsync(IGameContext gameContext, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (context != null)
            {
                throw new InvalidOperationException("热更新入口已初始化。");
            }

            context = gameContext ?? throw new ArgumentNullException(nameof(gameContext));
            try
            {
                catalog = await GameConfigCatalog.LoadAsync(context.Config, token);
                gameplay = CreateGameplaySession(catalog);
                gameplay.Start();
                activities = CreateActivityTimeline(gameplay.Descriptor, context.Time.UtcNow);
                BindNetworkHandlers(context.Network);
                context.Log.Information(
                    "HotUpdate",
                    "Initialize",
                    $"[STAGE4_HOTUPDATE_CORE_READY] 代码行为版本：{GetCodeBehaviorVersion()}；配置版本：{catalog.Version.DataVersion}。");
            }
            catch (Exception exception)
            {
                await ShutdownCoreAfterFailureAsync(exception);
                throw;
            }
        }

        public UniTask EnterGameAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            if (entered)
            {
                throw new InvalidOperationException("热更新业务入口已进入游戏状态。");
            }

            entered = true;
            context.Log.Information(
                "HotUpdate",
                "EnterGame",
                "热更新业务核心已进入游戏状态，等待 AOT 表现层显式绑定。");
            return UniTask.CompletedTask;
        }

        public async UniTask BindPresentationAsync(
            IHotUpdatePresentationFacade hotUpdatePresentation,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            if (!entered)
            {
                throw new InvalidOperationException("热更新入口尚未进入游戏状态，不能绑定表现层。");
            }

            if (presentationBound)
            {
                throw new InvalidOperationException("热更新表现层已经完成绑定。");
            }

            presentation = hotUpdatePresentation
                ?? throw new ArgumentNullException(nameof(hotUpdatePresentation));
            try
            {
                ValidatePresentationFacade(presentation);
                presentation.Input.SetGameplayMode();
                presentation.Camera.SetPriority(LauncherCameraRigId, 100);
                presentation.Camera.SetBoundary(LauncherCameraRigId, LauncherCameraBoundaryId);
                presentation.Animation.Acquire(LauncherAnimationActorId, true);
                animationAcquired = true;

                inventoryDataSource = new InventoryListDataSource(
                    catalog,
                    key => context.Localization.GetText(key));
                demoPanelPresenter = new DemoPanelPresenter(
                    presentation.Ui,
                    presentation.Input,
                    OnPresentationOperationFailed);
                DemoPanelPresenter presenterBeingBound = demoPanelPresenter;
                await presenterBeingBound.OpenAsync(inventoryDataSource, token);
                token.ThrowIfCancellationRequested();
                if (!ReferenceEquals(demoPanelPresenter, presenterBeingBound))
                {
                    throw new OperationCanceledException(
                        "表现层绑定完成前已经进入关闭流程。",
                        token);
                }

                presentationBound = true;
                context.Log.Information(
                    "HotUpdate",
                    "BindPresentation",
                    "[STAGE4_HOTUPDATE_PRESENTATION_BOUND] 已使用 Luban 配置与本地化数据打开阶段4演示面板。");
            }
            catch (OperationCanceledException)
            {
                await RollbackPresentationBindingAsync();
                throw;
            }
            catch (Exception exception)
            {
                await RollbackPresentationBindingAsync();
                throw CreateLifecycleFailure(
                    "HotUpdate.BindPresentation",
                    "热更新表现层绑定失败，已回滚已取得的 UI、动画和输入资源。",
                    exception);
            }
        }

        public async UniTask<HotUpdateConfigCatalogSnapshot> ReadCurrentConfigCatalogAsync(
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            GameConfigCatalog current = await GameConfigCatalog.LoadAsync(context.Config, token);
            return new HotUpdateConfigCatalogSnapshot(
                current.Version.DataVersion,
                current.Items.Count,
                current.StarterLoadout.ItemId,
                current.StarterLoadout.ItemCount);
        }

        public void Tick(float deltaTime)
        {
            if (!entered)
            {
                return;
            }

            if (deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            EnsureInitialized();
            gameplay.Advance(new GameplayFrame(
                frameSequence++,
                context.Time.RealtimeSinceStartup,
                deltaTime));
            activities.AdvanceTo(context.Time.UtcNow);
        }

        public void LateTick(float deltaTime)
        {
            if (entered && deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            var cancellationRequested = token.IsCancellationRequested;
            Exception firstFailure = null;

            try
            {
                await RollbackPresentationBindingAsync();
            }
            catch (Exception exception)
            {
                firstFailure = exception;
            }

            try
            {
                notificationPushHandler?.Dispose();
            }
            catch (Exception exception)
            {
                firstFailure = firstFailure ?? exception;
            }
            finally
            {
                notificationPushHandler = null;
                echoNetworkHandler = null;
            }

            try
            {
                if (gameplay != null && gameplay.State == GameplaySessionState.Running)
                {
                    gameplay.Stop(GameplayStopReason.Shutdown);
                }
            }
            catch (Exception exception)
            {
                firstFailure = firstFailure ?? exception;
            }
            finally
            {
                activities = null;
                gameplay = null;
                catalog = null;
                inventoryDataSource = null;
                presentation = null;
                entered = false;
                presentationBound = false;
                animationAcquired = false;
                frameSequence = 0;
                context = null;
            }

            if (firstFailure != null)
            {
                throw CreateLifecycleFailure(
                    "HotUpdate.Shutdown",
                    "热更新组合根关闭失败，已继续完成其余逆序释放。",
                    firstFailure);
            }

            if (cancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
        }

        private static GameplaySession CreateGameplaySession(GameConfigCatalog config)
        {
            var descriptor = new GameplaySessionDescriptor(
                "stage4-launcher-session",
                config.Version.DataVersion);
            return new GameplaySession(
                descriptor,
                new IGameplayRule[]
                {
                    new StarterLoadoutGameplayRule(config.StarterLoadout),
                });
        }

        private static ActivityTimeline CreateActivityTimeline(
            GameplaySessionDescriptor session,
            DateTimeOffset now)
        {
            var definition = new ActivityDefinition(
                "stage4-launcher-activity",
                new ActivityWindow(now.AddMinutes(-1), now.AddHours(1)),
                100,
                session);
            var timeline = new ActivityTimeline(new[] { definition });
            timeline.Initialize(now);
            return timeline;
        }

        private void BindNetworkHandlers(INetworkService network)
        {
            if (network is ITgfNetworkClient client)
            {
                echoNetworkHandler = new EchoNetworkHandler(client, TimeSpan.FromSeconds(5));
                notificationPushHandler = new NotificationPushHandler(client);
                context.Log.Information(
                    "HotUpdate.Network",
                    "Bind",
                    "[STAGE4_NETWORK_HANDLERS_BOUND] 已显式装配 Echo 与 Notification 热更新网络处理器。");
                return;
            }

            context.Log.Warning(
                "HotUpdate.Network",
                "Bind",
                "[STAGE4_NETWORK_NOT_CONFIGURED] 当前 IGameContext.Network 未实现 ITgfNetworkClient；继续离线业务流程。");
        }

        private static void ValidatePresentationFacade(IHotUpdatePresentationFacade value)
        {
            if (!value.IsReady
                || value.Ui == null
                || value.Input == null
                || value.Camera == null
                || value.Animation == null
                || !value.Ui.IsReady
                || !value.Input.IsReady
                || !value.Camera.IsReady
                || !value.Animation.IsReady)
            {
                throw new InvalidOperationException("AOT 表现层门面未完整就绪。");
            }
        }

        private async UniTask RollbackPresentationBindingAsync()
        {
            Exception firstFailure = null;
            DemoPanelPresenter presenterToRelease = demoPanelPresenter;
            demoPanelPresenter = null;
            if (presenterToRelease != null)
            {
                try
                {
                    await presenterToRelease.CloseAsync(CancellationToken.None);
                }
                catch (Exception exception)
                {
                    firstFailure = exception;
                }
                finally
                {
                    presenterToRelease.Dispose();
                }
            }

            if (animationAcquired && presentation?.Animation != null)
            {
                try
                {
                    presentation.Animation.Recycle(LauncherAnimationActorId);
                }
                catch (Exception exception)
                {
                    firstFailure = firstFailure ?? exception;
                }
            }

            animationAcquired = false;
            inventoryDataSource = null;
            presentationBound = false;
            if (firstFailure != null)
            {
                throw CreateLifecycleFailure(
                    "HotUpdate.RollbackPresentation",
                    "表现层资源回滚失败。",
                    firstFailure);
            }
        }

        private async UniTask ShutdownCoreAfterFailureAsync(Exception initializationFailure)
        {
            try
            {
                await ShutdownAsync(CancellationToken.None);
            }
            catch (Exception shutdownFailure)
            {
                throw new AggregateException(initializationFailure, shutdownFailure);
            }
        }

        private void OnPresentationOperationFailed(Exception exception)
        {
            context?.Log.Error(exception, "HotUpdate", "Presentation.Operation");
        }

        private void EnsureInitialized()
        {
            if (context == null || catalog == null || gameplay == null || activities == null)
            {
                throw new InvalidOperationException("热更新入口尚未完成业务组合根初始化。");
            }
        }

        private static FrameworkOperationException CreateLifecycleFailure(
            string operation,
            string message,
            Exception inner)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(
                    FrameworkErrorCategory.Lifecycle,
                    FrameworkErrorCode.LifecycleFailure,
                    message),
                inner);
        }

        private sealed class StarterLoadoutGameplayRule : IGameplayRule
        {
            private readonly StarterLoadoutDefinition loadout;

            public StarterLoadoutGameplayRule(StarterLoadoutDefinition loadout)
            {
                if (loadout.ItemId <= 0 || loadout.ItemCount <= 0)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(loadout),
                        "初始道具配置必须包含正数道具标识和数量。");
                }

                this.loadout = loadout;
            }

            public string RuleId => "stage4.starter-loadout";

            public void Enter(GameplaySessionDescriptor session)
            {
                if (string.IsNullOrWhiteSpace(session.SessionId))
                {
                    throw new InvalidOperationException("玩法会话标识不能为空。");
                }
            }

            public void Tick(GameplayFrame frame)
            {
                if (frame.Sequence < 0)
                {
                    throw new ArgumentOutOfRangeException(nameof(frame));
                }
            }

            public void Exit(GameplayStopReason reason)
            {
                _ = loadout;
            }
        }
    }
}
