using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Presentation.Runtime;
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

        public static BootstrapSceneRoot Instance => instance;

        public bool IsLauncherLoadPending => launcherLoadOperation != null && !launcherLoadOperation.isDone;

        public BootstrapCompositionRoot CompositionRoot => compositionRoot;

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
            StartBootstrapAsync(lifetimeCancellation.Token).Forget(HandleStartupException);
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }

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

        private static async UniTask InitializeCompositionRootAsync(
            BootstrapCompositionRoot root,
            CancellationToken token)
        {
            var result = await root.InitializeAsync(token);
            if (!FrameworkFullSmokeAcceptance.TryComplete(root, result))
            {
                Stage3HotUpdateDemoAcceptance.TryComplete(root, result);
            }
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
            await InitializeCompositionRootAsync(root, token);
            TryInitializePresentation();
        }

        private static void HandleStartupException(Exception exception)
        {
            if (exception is OperationCanceledException)
            {
                return;
            }

            Debug.LogError($"[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED] {exception}");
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
            TryInitializePresentation();
        }

        private void TryInitializePresentation()
        {
            if (!launcherLoaded
                || compositionRoot == null
                || compositionRoot.State != BootstrapLifecycleState.Running)
            {
                return;
            }

            var presentation = FindAnyObjectByType<PresentationCompositionRoot>(
                FindObjectsInactive.Include);
            if (presentation == null)
            {
                compositionRoot.Log.Warning(
                    "Bootstrap",
                    "InitializePresentation",
                    "Launcher 场景未包含 PresentationCompositionRoot，表现层未装配。");
                return;
            }

            if (presentation.IsInitialized)
            {
                return;
            }

            try
            {
                presentation.Initialize(compositionRoot.Context);
                compositionRoot.Log.Information(
                    "Bootstrap",
                    "InitializePresentation",
                    "[STAGE4_PRESENTATION_INTEGRATED] Launcher 表现层已接收显式 GameContext。");
            }
            catch (System.Exception exception)
            {
                compositionRoot.Log.Error(
                    exception,
                    "Bootstrap",
                    "InitializePresentation");
            }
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
                Application.Quit);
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
            return hotUpdate != null
                   && hotUpdate.IsInitialized
                   && hotUpdate.Entry != null
                   && !string.IsNullOrWhiteSpace(hotUpdate.LoadedCodeVersion);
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
