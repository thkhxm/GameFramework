using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Presentation;
using TGF.Game.Presentation.Effects;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Save;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 驻留于整个应用生命周期的 AOT 启动根对象。
    /// </summary>
    [DefaultExecutionOrder(-10000)]
    [DisallowMultipleComponent]
    public sealed class BootstrapSceneRoot : MonoBehaviour
    {
        private static BootstrapSceneRoot instance;

        private readonly object shutdownSyncRoot = new object();
        private AsyncOperation launcherLoadOperation;
        private BootstrapCompositionRoot compositionRoot;
        private CancellationTokenSource lifetimeCancellation;
        private FrameworkPlayerQuitCoordinator quitCoordinator;
        private UniTaskCompletionSource runtimeShutdownCompletion;
        private UniTaskCompletionSource startupCompletion;
        private ILogService lifecycleLog;
        private bool launcherLoaded;
        private LauncherSceneRoot launcherRoot;
        private bool presentationInitialized;
        private bool hotUpdatePresentationBound;
        private bool startupFaulted;
        private bool runtimeShutdownCompleted;
        private bool runtimeShutdownStarted;
        private bool allowApplicationQuit;
        private bool deferLauncherActivationForTesting;
        private bool deferLauncherCompletionForTesting;
        private bool launcherCompletionDeferredForTesting;

        public static BootstrapSceneRoot Instance => instance;

        public bool IsLauncherLoadPending => launcherLoadOperation != null && !launcherLoadOperation.isDone;

        public BootstrapCompositionRoot CompositionRoot => compositionRoot;

        public bool IsLauncherLoaded => launcherLoaded;

        public bool IsPresentationInitialized => presentationInitialized;

        public bool IsHotUpdatePresentationBound => hotUpdatePresentationBound;

        public bool IsShutdownComplete => runtimeShutdownCompleted;

        internal static bool DeferLauncherCompletionForTesting { get; set; }

        internal static bool DeferLauncherActivationForTesting { get; set; }

        internal bool IsLauncherActivationDeferredForTesting =>
            launcherLoadOperation != null
            && !launcherLoadOperation.isDone
            && !launcherLoadOperation.allowSceneActivation;

        internal bool IsLauncherCompletionDeferredForTesting =>
            launcherCompletionDeferredForTesting;

        public bool IsFullSmokeReady => !runtimeShutdownStarted
                                        && !startupFaulted
                                        && launcherLoaded
                                        && launcherRoot != null
                                        && launcherRoot.IsReady
                                        && presentationInitialized
                                        && hotUpdatePresentationBound;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            if (instance != null)
            {
                Application.wantsToQuit -= instance.OnApplicationWantsToQuit;
                FrameworkApplicationLifetime.UnregisterQuitHandler(
                    instance.TryHandleFrameworkQuit);
            }

            instance = null;
            DeferLauncherActivationForTesting = false;
            DeferLauncherCompletionForTesting = false;
            BootstrapCompositionRoot.ResetCurrentBoundary();
        }

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);
            deferLauncherActivationForTesting = DeferLauncherActivationForTesting;
            deferLauncherCompletionForTesting = DeferLauncherCompletionForTesting;
            lifetimeCancellation = new CancellationTokenSource();
            startupCompletion = new UniTaskCompletionSource();
            quitCoordinator = new FrameworkPlayerQuitCoordinator(
                EnsureRuntimeShutdownAsync,
                WriteQuitMarker,
                ReportOrderedShutdownFailure,
                CompleteApplicationQuit);
            Application.wantsToQuit -= OnApplicationWantsToQuit;
            Application.wantsToQuit += OnApplicationWantsToQuit;
            FrameworkApplicationLifetime.RegisterQuitHandler(TryHandleFrameworkQuit);
            LauncherSceneRoot.Ready += RegisterLauncherRoot;
            RunBootstrapLifetimeAsync(
                    lifetimeCancellation.Token,
                    startupCompletion)
                .Forget();
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }

            Application.wantsToQuit -= OnApplicationWantsToQuit;
            FrameworkApplicationLifetime.UnregisterQuitHandler(TryHandleFrameworkQuit);
            LauncherSceneRoot.Ready -= RegisterLauncherRoot;
            if (launcherLoadOperation != null)
            {
                launcherLoadOperation.completed -= OnLauncherLoadCompleted;
            }

            BootstrapCompositionRoot root = compositionRoot;
            if (!runtimeShutdownCompleted)
            {
                UniTask shutdown = EnsureRuntimeShutdownAsync();
                if (root != null)
                {
                    shutdown.ForgetLogged(root.Log, "Bootstrap.Shutdown", "Bootstrap");
                }
                else
                {
                    shutdown.Forget(ReportOrderedShutdownFailure);
                }
            }
        }

        private void OnApplicationQuit()
        {
            if (runtimeShutdownCompleted)
            {
                return;
            }

            var exception = new InvalidOperationException(
                "原生终止未经过可等待的框架退出边界，Unity 已进入不可取消的销毁阶段。");
            if (lifecycleLog != null)
            {
                lifecycleLog.Error(
                    exception,
                    "Bootstrap",
                    "Shutdown.UnorderedNativeTermination");
                return;
            }

            Debug.LogError(
                $"{FrameworkSmokeContract.FailedLogMarker} "
                + "component=NativeTermination errorType=InvalidOperationException");
        }

        private void Update()
        {
            compositionRoot?.Tick(Time.unscaledDeltaTime);
        }

        private void LateUpdate()
        {
            compositionRoot?.LateTick(Time.unscaledDeltaTime);
        }

        /// <summary>
        /// 显式等待场景根完成有序关闭；重复调用共享同一个关闭任务。
        /// </summary>
        public async UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            await EnsureRuntimeShutdownAsync().AttachExternalCancellation(token);
        }

        private UniTask EnsureRuntimeShutdownAsync()
        {
            UniTaskCompletionSource completion;
            var shouldStart = false;
            lock (shutdownSyncRoot)
            {
                if (runtimeShutdownCompletion == null)
                {
                    runtimeShutdownStarted = true;
                    runtimeShutdownCompletion = new UniTaskCompletionSource();
                    shouldStart = true;
                }

                completion = runtimeShutdownCompletion;
            }

            if (shouldStart)
            {
                CompleteRuntimeShutdownAsync(completion).Forget();
            }

            return completion.Task;
        }

        private async UniTask CompleteRuntimeShutdownAsync(UniTaskCompletionSource completion)
        {
            try
            {
                await ShutdownRuntimeCoreAsync();
                completion.TrySetResult();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        }

        private async UniTask ShutdownRuntimeCoreAsync()
        {
            CancellationTokenSource lifetime = lifetimeCancellation;
            BootstrapCompositionRoot root = null;
            PresentationCompositionRoot presentation = null;
            Exception firstFailure = null;

            try
            {
                try
                {
                    lifetime?.Cancel();
                }
                catch (Exception exception)
                {
                    firstFailure = exception;
                }

                try
                {
                    if (startupCompletion != null)
                    {
                        await startupCompletion.Task;
                    }
                }
                catch (Exception exception)
                {
                    firstFailure = firstFailure ?? exception;
                }

                try
                {
                    AsyncOperation pendingLauncherLoad = launcherLoadOperation;
                    if (pendingLauncherLoad != null && !pendingLauncherLoad.isDone)
                    {
                        if (!pendingLauncherLoad.allowSceneActivation)
                        {
                            pendingLauncherLoad.allowSceneActivation = true;
                        }

                        await UniTask.WaitUntil(() => pendingLauncherLoad.isDone);
                    }
                }
                catch (Exception exception)
                {
                    firstFailure = firstFailure ?? exception;
                }

                DetachLauncherCallbacks();
                root = compositionRoot;
                presentation = launcherRoot != null ? launcherRoot.Presentation : null;
                if (root != null)
                {
                    try
                    {
                        await root.ShutdownAsync(
                            CancellationToken.None,
                            _ => DisposePresentationAsync(presentation));
                    }
                    catch (Exception exception)
                    {
                        firstFailure = firstFailure ?? exception;
                    }

                    if (root.State != BootstrapLifecycleState.Shutdown)
                    {
                        firstFailure = firstFailure ?? new InvalidOperationException(
                            $"Bootstrap 有序关闭结束后状态仍为 {root.State}。");
                    }
                }
            }
            finally
            {
                DetachLauncherCallbacks();
                try
                {
                    DisposePresentation(presentation);
                }
                catch (Exception exception)
                {
                    firstFailure = firstFailure ?? exception;
                }

                lifetime?.Dispose();
                compositionRoot = null;
                lifetimeCancellation = null;
                startupCompletion = null;
                launcherLoadOperation = null;
                launcherRoot = null;
                launcherLoaded = false;
                presentationInitialized = false;
                hotUpdatePresentationBound = false;
                deferLauncherActivationForTesting = false;
                deferLauncherCompletionForTesting = false;
                launcherCompletionDeferredForTesting = false;
                DeferLauncherActivationForTesting = false;
                DeferLauncherCompletionForTesting = false;
                runtimeShutdownCompleted = true;
            }

            if (firstFailure != null)
            {
                throw new FrameworkOperationException(
                    "Bootstrap.OrderedShutdown",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.LifecycleFailure,
                        "Player 有序关闭期间发生错误，已继续执行全部清理。"),
                    firstFailure);
            }
        }

        private void DetachLauncherCallbacks()
        {
            LauncherSceneRoot.Ready -= RegisterLauncherRoot;
            if (launcherLoadOperation != null)
            {
                launcherLoadOperation.completed -= OnLauncherLoadCompleted;
            }
        }

        private static UniTask DisposePresentationAsync(
            PresentationCompositionRoot presentation)
        {
            DisposePresentation(presentation);
            return UniTask.CompletedTask;
        }

        private static void DisposePresentation(PresentationCompositionRoot presentation)
        {
            if (presentation != null)
            {
                presentation.Dispose();
            }
        }

        private bool OnApplicationWantsToQuit()
        {
            if (allowApplicationQuit)
            {
                return true;
            }

            TryHandleFrameworkQuit(0);
            return false;
        }

        private bool TryHandleFrameworkQuit(int exitCode)
        {
            if (allowApplicationQuit || quitCoordinator == null)
            {
                return false;
            }

            quitCoordinator.TryRequestQuit(exitCode, false);
            return true;
        }

        internal static void RequestFullSmokeQuit(int exitCode)
        {
            BootstrapSceneRoot root = instance;
            if (root == null || root.quitCoordinator == null)
            {
                Debug.LogError(
                    $"{FrameworkSmokeContract.FailedLogMarker} "
                    + "component=Shutdown errorType=MissingBootstrapSceneRoot");
                Application.Quit(exitCode == 0 ? 1 : exitCode);
                return;
            }

            root.quitCoordinator.TryRequestQuit(exitCode, exitCode == 0);
        }

        private void WriteQuitMarker(string marker)
        {
            if (marker.StartsWith(FrameworkSmokeContract.FailedLogMarker, StringComparison.Ordinal))
            {
                Debug.LogError(marker);
                return;
            }

            Debug.Log(marker);
        }

        private void ReportOrderedShutdownFailure(Exception exception)
        {
            if (lifecycleLog != null)
            {
                lifecycleLog.Error(
                    exception,
                    "Bootstrap",
                    "Shutdown.OrderedPlayerQuit");
                return;
            }

            Debug.LogError($"[FRAMEWORK_ORDERED_SHUTDOWN_FAILED] {exception}");
        }

        private void CompleteApplicationQuit(int exitCode)
        {
            allowApplicationQuit = true;
            Application.wantsToQuit -= OnApplicationWantsToQuit;
            FrameworkApplicationLifetime.UnregisterQuitHandler(TryHandleFrameworkQuit);
            Application.Quit(exitCode);
        }

        private static async UniTask<BootstrapRunResult> InitializeCompositionRootAsync(
            BootstrapCompositionRoot root,
            CancellationToken token)
        {
            return await root.InitializeAsync(token);
        }

        private async UniTask RunBootstrapLifetimeAsync(
            CancellationToken token,
            UniTaskCompletionSource completion)
        {
            try
            {
                await StartBootstrapAsync(token);
            }
            catch (Exception exception)
            {
                // 先发布启动失败并升级退出码，再唤醒正在等待启动终止的关闭链。
                HandleStartupException(exception);
            }
            finally
            {
                completion.TrySetResult();
            }
        }

        private async UniTask StartBootstrapAsync(CancellationToken token)
        {
            var identity = await RuntimeBuildManifestLoader.LoadAsync(token);
            token.ThrowIfCancellationRequested();

            var root = BootstrapCompositionRoot.CreateDefault(identity);
            compositionRoot = root;
            lifecycleLog = root.Log;
            if (!BootstrapCompositionRoot.TryAttachCurrent(root))
            {
                throw new FrameworkOperationException(
                    "Bootstrap.AttachCompositionRoot",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.AlreadyInitialized,
                        "检测到重复的 Bootstrap Composition Root。"));
            }

            await BeginLauncherLoadAsync(token);
            BootstrapRunResult result = await InitializeCompositionRootAsync(root, token);
            if (!result.Succeeded)
            {
                if (Stage3RemotePackageUpdateAcceptance.IsRequested)
                {
                    await Stage3RemotePackageUpdateAcceptance.TryCompleteAsync(root, result, token);
                }
                else
                {
                    Stage3HotUpdateDemoAcceptance.TryComplete(root, result);
                }
                return;
            }

            await UniTask.WaitUntil(
                () => launcherLoaded,
                cancellationToken: token);
            await InitializePresentationAsync(root, token);

            if (Stage3RemotePackageUpdateAcceptance.IsRequested)
            {
                await Stage3RemotePackageUpdateAcceptance.TryCompleteAsync(root, result, token);
                return;
            }

            if (!await FrameworkFullSmokeAcceptance.TryCompleteAsync(
                    root, result, launcherRoot.Presentation, token))
            {
                Stage3HotUpdateDemoAcceptance.TryComplete(root, result);
            }
        }

        private static void HandleStartupException(Exception exception)
        {
            if (exception is OperationCanceledException)
            {
                return;
            }

            Debug.LogError($"[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED] {exception}");
            if (instance != null)
            {
                instance.startupFaulted = true;
            }

            bool smokeExitRequested = FrameworkFullSmokeAcceptance.TryFailStartup(
                exception,
                Environment.GetCommandLineArgs(),
                Debug.LogError,
                FrameworkApplicationLifetime.RequestQuit);
            if (!smokeExitRequested && instance != null)
            {
                BootstrapCompositionRoot root = instance.compositionRoot;
                UniTask shutdown = instance.EnsureRuntimeShutdownAsync();
                if (root != null)
                {
                    shutdown.ForgetLogged(
                        root.Log,
                        "Bootstrap.StartupFailureShutdown",
                        "Bootstrap");
                }
                else
                {
                    shutdown.Forget(instance.ReportOrderedShutdownFailure);
                }
            }
        }

        private async UniTask BeginLauncherLoadAsync(CancellationToken token)
        {
            if (deferLauncherActivationForTesting)
            {
                await UniTask.Yield();
                token.ThrowIfCancellationRequested();
            }

            var activeScene = SceneManager.GetActiveScene();
            if (!string.Equals(activeScene.name, BootstrapSceneCatalog.BootstrapSceneName, System.StringComparison.Ordinal))
            {
                throw new BootstrapSceneException(
                    BootstrapSceneFailure.StartupSceneMismatch,
                    activeScene.name,
                    $"启动根对象只能从 {BootstrapSceneCatalog.BootstrapSceneName} 场景创建，当前场景为 {activeScene.name}。");
            }

            if (!Application.CanStreamedLevelBeLoaded(BootstrapSceneCatalog.LauncherSceneName))
            {
                throw new BootstrapSceneException(
                    BootstrapSceneFailure.LauncherSceneUnavailable,
                    BootstrapSceneCatalog.LauncherSceneName,
                    $"构建设置中缺少可加载场景 {BootstrapSceneCatalog.LauncherSceneName}。");
            }

            launcherLoadOperation = SceneManager.LoadSceneAsync(
                BootstrapSceneCatalog.LauncherSceneName,
                LoadSceneMode.Single);

            if (launcherLoadOperation == null)
            {
                throw new BootstrapSceneException(
                    BootstrapSceneFailure.SceneLoadRequestRejected,
                    BootstrapSceneCatalog.LauncherSceneName,
                    $"Unity 拒绝创建 {BootstrapSceneCatalog.LauncherSceneName} 场景的异步加载请求。");
            }

            if (deferLauncherActivationForTesting)
            {
                launcherLoadOperation.allowSceneActivation = false;
            }

            launcherLoadOperation.completed += OnLauncherLoadCompleted;
        }

        private void OnLauncherLoadCompleted(AsyncOperation operation)
        {
            operation.completed -= OnLauncherLoadCompleted;
            if (runtimeShutdownStarted || runtimeShutdownCompleted)
            {
                return;
            }

            if (deferLauncherCompletionForTesting)
            {
                launcherCompletionDeferredForTesting = true;
                return;
            }

            launcherLoaded = true;
        }

        internal void CompleteDeferredLauncherLoadForTesting()
        {
            launcherCompletionDeferredForTesting = false;
            if (!runtimeShutdownStarted && !runtimeShutdownCompleted)
            {
                launcherLoaded = true;
            }
        }

        private void RegisterLauncherRoot(LauncherSceneRoot candidate)
        {
            if (candidate == null)
            {
                throw new ArgumentNullException(nameof(candidate));
            }

            if (runtimeShutdownStarted || runtimeShutdownCompleted)
            {
                return;
            }

            if (launcherRoot != null && launcherRoot != candidate)
            {
                throw new InvalidOperationException("检测到多个 LauncherSceneRoot，启动链无法确定唯一表现层根。");
            }

            launcherRoot = candidate;
        }

        private async UniTask InitializePresentationAsync(
            BootstrapCompositionRoot root,
            CancellationToken token)
        {
            if (!launcherLoaded
                || root == null
                || root.State != BootstrapLifecycleState.Running)
            {
                throw new InvalidOperationException("Launcher 或 Bootstrap 尚未就绪，不能初始化表现层。");
            }

            if (launcherRoot == null || !launcherRoot.IsReady || launcherRoot.Presentation == null)
            {
                throw new InvalidOperationException(
                    "Launcher 场景未显式登记可用的 PresentationCompositionRoot。");
            }

            PresentationCompositionRoot presentation = launcherRoot.Presentation;
            if (!presentation.IsInitialized)
            {
                presentation.Initialize(root.Context);
            }

            if (!presentation.IsInitialized || presentation.HotUpdateFacade == null)
            {
                throw new InvalidOperationException("PresentationCompositionRoot 初始化未生成可用热更新门面。");
            }

            if (!(root.HotUpdate?.Entry is IHotUpdatePresentationBinder binder))
            {
                throw new InvalidOperationException("热更新入口未实现受控表现层绑定契约。");
            }

            await binder.BindPresentationAsync(presentation.HotUpdateFacade, token);
            if (!binder.IsPresentationBound)
            {
                throw new InvalidOperationException("热更新入口返回后仍未确认表现层绑定完成。");
            }

            presentationInitialized = true;
            hotUpdatePresentationBound = true;
            root.Log.Information(
                "Bootstrap",
                "InitializePresentation",
                "[PRESENTATION_INTEGRATED] Launcher、AOT 表现门面与热更新业务入口已完成装配。");
        }
    }

    /// <summary>
    /// 仅在完整启动链成功后响应框架冒烟开关，避免 Launcher 首帧提前结束 Player。
    /// </summary>
    public static class FrameworkFullSmokeAcceptance
    {
        internal static async UniTask<bool> TryCompleteAsync(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult,
            PresentationCompositionRoot presentation,
            CancellationToken token)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            if (!HasSmokeArgument(arguments) || !IsFullReady(root, bootstrapResult))
            {
                return false;
            }

            if (CommercialTweenAdapterGate.IsAvailable)
            {
                try
                {
                    await ValidateDotweenAotAsync(presentation.Tweens, token);
                }
                catch (Exception exception) when (!token.IsCancellationRequested)
                {
                    root.Log.Error(exception, "Bootstrap", "Smoke.DotweenAot");
                    Debug.LogError(
                        $"{FrameworkSmokeContract.FailedLogMarker} "
                        + $"component=DotweenAot errorType={exception.GetType().Name}");
                    BootstrapSceneRoot.RequestFullSmokeQuit(1);
                    return true;
                }
            }

            token.ThrowIfCancellationRequested();
            return TryComplete(
                root, bootstrapResult, arguments, Debug.Log, BootstrapSceneRoot.RequestFullSmokeQuit);
        }

        internal static async UniTask ValidateDotweenAotAsync(
            IPresentationTweenService tweens,
            CancellationToken token)
        {
            const float durationSeconds = 0.1f;
            const float target = 1f;
            var owner = new object();
            float lastValue = float.NaN;
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (deadline.CancelAfterSlim(TimeSpan.FromSeconds(5), DelayType.Realtime))
            {
                try
                {
                    await tweens.TweenFloatAsync(
                        owner, 0f, target, durationSeconds, PresentationEase.Linear,
                        value => lastValue = value, deadline.Token)
                        .AttachExternalCancellation(deadline.Token);
                    deadline.Token.ThrowIfCancellationRequested();
                    if (lastValue != target)
                    {
                        throw new InvalidOperationException($"DOTween AOT 冒烟未到达终值，实际为 {lastValue}。");
                    }
                }
                catch (OperationCanceledException exception) when (
                    deadline.IsCancellationRequested && !token.IsCancellationRequested)
                {
                    throw new TimeoutException("DOTween AOT 冒烟未在时限内完成。", exception);
                }
                finally
                {
                    tweens.Release(owner);
                }
            }
        }

        public static bool TryComplete(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult)
        {
            return TryComplete(
                root,
                bootstrapResult,
                Environment.GetCommandLineArgs(),
                Debug.Log,
                BootstrapSceneRoot.RequestFullSmokeQuit,
                SaveMessagePackAotSmokeProbe.ValidateOrThrow);
        }

        /// <summary>
        /// 提供确定性的验收边界，使测试可证明失败路径不会记录完整就绪标记或退出。
        /// </summary>
        public static bool TryComplete(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult,
            IReadOnlyList<string> commandLineArguments,
            Action<string> writeMarker,
            Action<int> quit)
        {
            return TryComplete(
                root,
                bootstrapResult,
                commandLineArguments,
                writeMarker,
                quit,
                SaveMessagePackAotSmokeProbe.ValidateOrThrow);
        }

        /// <summary>
        /// 注入 AOT 冒烟探针以验证成功和失败门禁，不允许探针失败后继续发布完整就绪。
        /// </summary>
        public static bool TryComplete(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult,
            IReadOnlyList<string> commandLineArguments,
            Action<string> writeMarker,
            Action<int> quit,
            Func<SaveMessagePackAotSmokeResult> validateMessagePackAot)
        {
            if (!IsFullReady(root, bootstrapResult)
                || !HasSmokeArgument(commandLineArguments))
            {
                return false;
            }

            if (writeMarker == null)
            {
                throw new ArgumentNullException(nameof(writeMarker));
            }

            if (quit == null)
            {
                throw new ArgumentNullException(nameof(quit));
            }

            if (validateMessagePackAot == null)
            {
                throw new ArgumentNullException(nameof(validateMessagePackAot));
            }

            SaveMessagePackAotSmokeResult messagePackResult;
            try
            {
                messagePackResult = validateMessagePackAot();
            }
            catch (Exception exception)
            {
                root.Log.Error(
                    exception,
                    "Bootstrap",
                    "Smoke.MessagePackAot");
                writeMarker(
                    $"{FrameworkSmokeContract.FailedLogMarker} "
                    + $"component=MessagePackAot errorType={exception.GetType().Name}");
                quit(1);
                return true;
            }

            writeMarker(
                $"{FrameworkSmokeContract.MessagePackAotReadyLogMarker} "
                + $"serializedLength={messagePackResult.SerializedLength} "
                + $"checksum=0x{messagePackResult.Checksum:x8}");
            writeMarker(FrameworkSmokeContract.FullReadyLogMarker);
            quit(0);
            return true;
        }

        public static bool IsFullReady(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult)
        {
            if (root == null
                || bootstrapResult == null
                || !bootstrapResult.Succeeded
                || root.State != BootstrapLifecycleState.Running)
            {
                return false;
            }

            var hotUpdate = root.HotUpdate;
            if (hotUpdate == null
                || !hotUpdate.IsInitialized
                || hotUpdate.Entry == null
                || string.IsNullOrWhiteSpace(hotUpdate.LoadedCodeVersion)
                || !(hotUpdate.Entry is IHotUpdatePresentationBinder binder)
                || !binder.IsPresentationBound)
            {
                return false;
            }

            BootstrapSceneRoot bootstrapRoot = BootstrapSceneRoot.Instance;
            return bootstrapRoot != null
                   && ReferenceEquals(bootstrapRoot.CompositionRoot, root)
                   && bootstrapRoot.IsFullSmokeReady;
        }

        /// <summary>
        /// 完整冒烟启动失败时必须立即记录统一失败标记并以非零码退出，避免明确错误退化为超时。
        /// </summary>
        public static bool TryFailStartup(
            Exception exception,
            IReadOnlyList<string> commandLineArguments,
            Action<string> writeMarker,
            Action<int> quit)
        {
            if (exception == null)
            {
                throw new ArgumentNullException(nameof(exception));
            }

            if (!HasSmokeArgument(commandLineArguments))
            {
                return false;
            }

            if (writeMarker == null)
            {
                throw new ArgumentNullException(nameof(writeMarker));
            }

            if (quit == null)
            {
                throw new ArgumentNullException(nameof(quit));
            }

            writeMarker(
                $"{FrameworkSmokeContract.FailedLogMarker} "
                + $"component=BootstrapStartup errorType={exception.GetType().Name}");
            quit(1);
            return true;
        }

        private static bool HasSmokeArgument(IReadOnlyList<string> commandLineArguments)
        {
            if (commandLineArguments == null)
            {
                return false;
            }

            for (var index = 0; index < commandLineArguments.Count; index++)
            {
                if (string.Equals(
                        commandLineArguments[index],
                        FrameworkSmokeContract.CommandLineSwitch,
                        StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
