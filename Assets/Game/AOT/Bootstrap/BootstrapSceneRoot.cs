using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Presentation;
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

        private AsyncOperation launcherLoadOperation;
        private BootstrapCompositionRoot compositionRoot;
        private CancellationTokenSource lifetimeCancellation;
        private bool launcherLoaded;
        private LauncherSceneRoot launcherRoot;
        private bool presentationInitialized;
        private bool hotUpdatePresentationBound;
        private bool startupFaulted;

        public static BootstrapSceneRoot Instance => instance;

        public bool IsLauncherLoadPending => launcherLoadOperation != null && !launcherLoadOperation.isDone;

        public BootstrapCompositionRoot CompositionRoot => compositionRoot;

        public bool IsLauncherLoaded => launcherLoaded;

        public bool IsPresentationInitialized => presentationInitialized;

        public bool IsHotUpdatePresentationBound => hotUpdatePresentationBound;

        public bool IsFullSmokeReady => !startupFaulted
                                        && launcherLoaded
                                        && launcherRoot != null
                                        && launcherRoot.IsReady
                                        && presentationInitialized
                                        && hotUpdatePresentationBound;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            instance = null;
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
            lifetimeCancellation = new CancellationTokenSource();
            LauncherSceneRoot.Ready += RegisterLauncherRoot;
            StartBootstrapAsync(lifetimeCancellation.Token).Forget(HandleStartupException);
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }

            LauncherSceneRoot.Ready -= RegisterLauncherRoot;

            if (compositionRoot != null)
            {
                ShutdownCompositionRootAsync(compositionRoot, lifetimeCancellation)
                    .ForgetLogged(compositionRoot.Log, "Bootstrap.Shutdown", "Bootstrap");
                compositionRoot = null;
                lifetimeCancellation = null;
            }
            else
            {
                lifetimeCancellation?.Dispose();
                lifetimeCancellation = null;
            }
        }

        private void Update()
        {
            compositionRoot?.Tick(Time.unscaledDeltaTime);
        }

        private void LateUpdate()
        {
            compositionRoot?.LateTick(Time.unscaledDeltaTime);
        }

        private static async UniTask ShutdownCompositionRootAsync(
            BootstrapCompositionRoot root,
            CancellationTokenSource lifetime)
        {
            try
            {
                lifetime?.Cancel();
                await root.ShutdownAsync(CancellationToken.None);
            }
            finally
            {
                lifetime?.Dispose();
            }
        }

        private static async UniTask<BootstrapRunResult> InitializeCompositionRootAsync(
            BootstrapCompositionRoot root,
            CancellationToken token)
        {
            return await root.InitializeAsync(token);
        }

        private async UniTask StartBootstrapAsync(CancellationToken token)
        {
            var identity = await RuntimeBuildManifestLoader.LoadAsync(token);
            token.ThrowIfCancellationRequested();

            var root = BootstrapCompositionRoot.CreateDefault(identity);
            compositionRoot = root;
            if (!BootstrapCompositionRoot.TryAttachCurrent(root))
            {
                throw new FrameworkOperationException(
                    "Bootstrap.AttachCompositionRoot",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.AlreadyInitialized,
                        "检测到重复的 Bootstrap Composition Root。"));
            }

            BeginLauncherLoad();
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

            if (!FrameworkFullSmokeAcceptance.TryComplete(root, result))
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
                BootstrapCompositionRoot root = instance.compositionRoot;
                if (root != null)
                {
                    root.ShutdownAsync(CancellationToken.None)
                        .ForgetLogged(root.Log, "Bootstrap.StartupFailureShutdown", "Bootstrap");
                }
            }

            FrameworkFullSmokeAcceptance.TryFailStartup(
                exception,
                Environment.GetCommandLineArgs(),
                Debug.LogError,
                Application.Quit);
        }

        private void BeginLauncherLoad()
        {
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

            launcherLoadOperation.completed += OnLauncherLoadCompleted;
        }

        private void OnLauncherLoadCompleted(AsyncOperation operation)
        {
            operation.completed -= OnLauncherLoadCompleted;
            launcherLoaded = true;
        }

        private void RegisterLauncherRoot(LauncherSceneRoot candidate)
        {
            if (candidate == null)
            {
                throw new ArgumentNullException(nameof(candidate));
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
                "[STAGE4_PRESENTATION_INTEGRATED] Launcher、AOT 表现门面与热更新演示面板已完成同链装配。");
        }
    }

    /// <summary>
    /// 仅在完整启动链成功后响应框架冒烟开关，避免 Launcher 首帧提前结束 Player。
    /// </summary>
    public static class FrameworkFullSmokeAcceptance
    {
        public static bool TryComplete(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult)
        {
            return TryComplete(
                root,
                bootstrapResult,
                Environment.GetCommandLineArgs(),
                Debug.Log,
                Application.Quit,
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
