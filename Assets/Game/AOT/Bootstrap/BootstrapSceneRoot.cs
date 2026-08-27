using UnityEngine;
using UnityEngine.SceneManagement;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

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
            compositionRoot = BootstrapCompositionRoot.CreateDefault();
            if (!BootstrapCompositionRoot.TryAttachCurrent(compositionRoot))
            {
                throw new FrameworkOperationException(
                    "Bootstrap.AttachCompositionRoot",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.AlreadyInitialized,
                        "检测到重复的 Bootstrap Composition Root。"));
            }

            lifetimeCancellation = new CancellationTokenSource();
            compositionRoot.InitializeAsync(lifetimeCancellation.Token)
                .ForgetLogged(compositionRoot.Log, "Bootstrap.Initialize", "Bootstrap");
            BeginLauncherLoad();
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
        }
    }
}
