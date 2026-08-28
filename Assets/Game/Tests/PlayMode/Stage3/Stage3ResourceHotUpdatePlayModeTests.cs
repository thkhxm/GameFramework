using System;
using System.Collections;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Presentation;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Presentation.UI;
using TGF.Game.Resource;
using TGF.Game.Save;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TestTools;
using YooAsset;

namespace TGF.Game.Tests.PlayMode.Stage3
{
    /// <summary>
    /// 使用真实 YooAsset EditorSimulate 六包验证资源、场景租约和热更新启动链。
    /// </summary>
    public sealed class Stage3ResourceHotUpdatePlayModeTests
    {
        private const float TimeoutSeconds = 20f;

        [UnityTest]
        public IEnumerator SixPackagesLoadAssetsAndReleaseSceneHandlesCompletely() =>
            UniTask.ToCoroutine(async () =>
            {
                var resolver = YooAssetEditorRuntimeBridge.PackageRootResolver;
                Assert.That(resolver, Is.Not.Null, "阶段三 EditorSimulate 目录桥未安装。");
                var log = new RecordingLogService();
                var resources = new YooAssetResourceService(
                    new YooAssetRuntimeSettings(
                        ResourceRuntimeMode.EditorSimulate,
                        new PackageVersionLedger(),
                        editorPackageRootResolver: resolver),
                    log);

                try
                {
                    await resources.InitializeAsync(CancellationToken.None);
                    Assert.That(resources.IsInitialized, Is.True);
                    Assert.That(YooAssets.GetAllPackages(), Has.Count.EqualTo(6));

                    using (var asset = await resources.LoadAssetAsync<TextAsset>(
                               new AssetId("bootstrap:PackageMarker"),
                               CancellationToken.None))
                    {
                        Assert.That(asset.Asset.text, Does.Contain("BootstrapPackage"));
                        Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(1));
                    }

                    Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);
                    var scene = await resources.LoadSceneAsync(
                        new SceneId("content:Scenes/Stage3LeaseTest"),
                        LoadSceneMode.Additive,
                        CancellationToken.None);
                    Assert.That(resources.ActiveSceneLeaseCount, Is.EqualTo(1));
                    Assert.That(
                        SceneManager.GetSceneByName("Stage3LeaseTest").isLoaded,
                        Is.True);

                    scene.Dispose();
                    using (var timeout = new CancellationTokenSource(
                               TimeSpan.FromSeconds(TimeoutSeconds)))
                    {
                        await UniTask.WaitUntil(
                            () => resources.PendingSceneReleaseCount == 0,
                            cancellationToken: timeout.Token);
                    }
                    Assert.That(resources.ActiveSceneLeaseCount, Is.Zero);
                    Assert.That(
                        SceneManager.GetSceneByName("Stage3LeaseTest").isLoaded,
                        Is.False);
                }
                finally
                {
                    await resources.ShutdownAsync(CancellationToken.None);
                }

                Assert.That(resources.IsInitialized, Is.False);
                Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);
                Assert.That(resources.ActiveSceneLeaseCount, Is.Zero);
                Assert.That(resources.PendingSceneReleaseCount, Is.Zero);
                Assert.That(YooAssets.GetAllPackages(), Is.Empty);
            });

        [UnityTest]
        public IEnumerator 同名外部YooAsset包冲突应拒绝初始化且不得销毁外部包() =>
            UniTask.ToCoroutine(async () =>
            {
                Assert.That(
                    YooAssets.Initialized,
                    Is.False,
                    "测试开始前 YooAssets 全局状态必须干净。");
                YooAssets.Initialize();
                string packageName = ResourcePackageCatalog.GetPackageName(
                    ResourcePackageId.Bootstrap);
                ResourcePackage externalPackage = YooAssets.CreatePackage(packageName);
                try
                {
                    var settings = new YooAssetRuntimeSettings(
                        ResourceRuntimeMode.Offline,
                        new PackageVersionLedger(),
                        builtInResourceVersion: "builtin-v1");
                    var service = new YooAssetResourceService(
                        settings,
                        new RecordingLogService());

                    FrameworkOperationException failure = null;
                    try
                    {
                        await service.InitializeAsync(CancellationToken.None);
                    }
                    catch (FrameworkOperationException exception)
                    {
                        failure = exception;
                    }

                    Assert.That(failure, Is.Not.Null, "同名外部包必须阻止资源服务接管全局状态。");
                    Assert.That(
                        failure.Operation,
                        Is.EqualTo("Resource.InitializePackage"));
                    Assert.That(YooAssets.Initialized, Is.True);
                    Assert.That(
                        YooAssets.TryGetPackage(packageName),
                        Is.SameAs(externalPackage));
                    Assert.That(YooAssets.GetAllPackages(), Has.Count.EqualTo(1));
                }
                finally
                {
                    if (YooAssets.Initialized)
                    {
                        ResourcePackage retained = YooAssets.TryGetPackage(packageName);
                        if (retained != null)
                        {
                            Assert.That(YooAssets.RemovePackage(retained), Is.True);
                        }

                        YooAssets.Destroy();
                    }
                }
            });

        [UnityTest]
        public IEnumerator Bootstrap在Launcher场景激活被挂起时关闭应恢复激活并等待真实加载终止() =>
            UniTask.ToCoroutine(async () =>
            {
                BootstrapSceneRoot.DeferLauncherActivationForTesting = true;
                BootstrapSceneRoot sceneRoot = null;
                try
                {
                    SceneManager.LoadScene(
                        BootstrapSceneCatalog.BootstrapSceneName,
                        LoadSceneMode.Single);
                    using (var timeout = new CancellationTokenSource(
                               TimeSpan.FromSeconds(TimeoutSeconds)))
                    {
                        await UniTask.WaitUntil(
                            () => BootstrapSceneRoot.Instance != null
                                  && BootstrapSceneRoot.Instance
                                      .IsLauncherActivationDeferredForTesting,
                            cancellationToken: timeout.Token);
                    }

                    sceneRoot = BootstrapSceneRoot.Instance;
                    Assert.That(sceneRoot, Is.Not.Null);
                    Assert.That(sceneRoot.IsLauncherLoadPending, Is.True);
                    Assert.That(sceneRoot.IsFullSmokeReady, Is.False);

                    await AwaitWithTestTimeoutAsync(
                        sceneRoot.ShutdownAsync(CancellationToken.None),
                        "Launcher 场景激活挂起时关闭");

                    Assert.That(sceneRoot.IsShutdownComplete, Is.True);
                    Assert.That(sceneRoot.IsLauncherLoadPending, Is.False);
                    Assert.That(sceneRoot.CompositionRoot, Is.Null);
                    Assert.That(sceneRoot.IsLauncherLoaded, Is.False);
                    Assert.That(sceneRoot.IsPresentationInitialized, Is.False);
                    Assert.That(sceneRoot.IsHotUpdatePresentationBound, Is.False);
                    Assert.That(BootstrapCompositionRoot.Current, Is.Null);
                    Assert.That(
                        SceneManager.GetActiveScene().name,
                        Is.EqualTo(BootstrapSceneCatalog.LauncherSceneName));
                }
                finally
                {
                    BootstrapSceneRoot.DeferLauncherActivationForTesting = false;
                    if (sceneRoot != null)
                    {
                        try
                        {
                            await AwaitWithTestTimeoutAsync(
                                sceneRoot.ShutdownAsync(CancellationToken.None),
                                "Launcher 场景激活挂起测试最终清理");
                        }
                        finally
                        {
                            UnityEngine.Object.Destroy(sceneRoot.gameObject);
                            await UniTask.Yield();
                        }
                    }
                }

                Assert.That(BootstrapSceneRoot.Instance, Is.Null);
                Assert.That(
                    FrameworkApplicationLifetime.HasRegisteredQuitHandler,
                    Is.False);
            });

        [UnityTest]
        public IEnumerator Bootstrap在Launcher完成回调挂起时关闭应等待启动终止且不允许回调复活状态() =>
            UniTask.ToCoroutine(async () =>
            {
                BootstrapSceneRoot.DeferLauncherCompletionForTesting = true;
                BootstrapSceneRoot sceneRoot = null;
                try
                {
                    SceneManager.LoadScene(
                        BootstrapSceneCatalog.BootstrapSceneName,
                        LoadSceneMode.Single);
                    using (var timeout = new CancellationTokenSource(
                               TimeSpan.FromSeconds(TimeoutSeconds)))
                    {
                        await UniTask.WaitUntil(
                            () => BootstrapSceneRoot.Instance != null
                                  && BootstrapSceneRoot.Instance.IsLauncherCompletionDeferredForTesting,
                            cancellationToken: timeout.Token);
                    }

                    sceneRoot = BootstrapSceneRoot.Instance;
                    Assert.That(sceneRoot, Is.Not.Null);
                    Assert.That(sceneRoot.IsLauncherCompletionDeferredForTesting, Is.True);
                    Assert.That(sceneRoot.IsFullSmokeReady, Is.False);

                    await AwaitWithTestTimeoutAsync(
                        sceneRoot.ShutdownAsync(CancellationToken.None),
                        "Launcher 延迟回调场景关闭");
                    sceneRoot.CompleteDeferredLauncherLoadForTesting();
                    await UniTask.DelayFrame(2);

                    Assert.That(sceneRoot.IsShutdownComplete, Is.True);
                    Assert.That(sceneRoot.CompositionRoot, Is.Null);
                    Assert.That(sceneRoot.IsLauncherLoaded, Is.False);
                    Assert.That(sceneRoot.IsPresentationInitialized, Is.False);
                    Assert.That(sceneRoot.IsHotUpdatePresentationBound, Is.False);
                    Assert.That(BootstrapCompositionRoot.Current, Is.Null);
                }
                finally
                {
                    BootstrapSceneRoot.DeferLauncherCompletionForTesting = false;
                    if (sceneRoot != null)
                    {
                        try
                        {
                            await AwaitWithTestTimeoutAsync(
                                sceneRoot.ShutdownAsync(CancellationToken.None),
                                "Launcher 延迟回调场景最终清理");
                        }
                        finally
                        {
                            UnityEngine.Object.Destroy(sceneRoot.gameObject);
                            await UniTask.Yield();
                        }
                    }
                }

                Assert.That(BootstrapSceneRoot.Instance, Is.Null);
                Assert.That(
                    FrameworkApplicationLifetime.HasRegisteredQuitHandler,
                    Is.False);
            });

        [UnityTest]
        public IEnumerator BootstrapStartsRealYooAssetAndFixedHotUpdateEntry()
        {
            var operation = SceneManager.LoadSceneAsync(
                BootstrapSceneCatalog.BootstrapSceneName,
                LoadSceneMode.Single);
            Assert.That(operation, Is.Not.Null);
            yield return operation;

            var timeoutAt = Time.realtimeSinceStartup + TimeoutSeconds;
            while (Time.realtimeSinceStartup < timeoutAt)
            {
                var root = BootstrapSceneRoot.Instance?.CompositionRoot;
                if (root != null
                    && root.State == BootstrapLifecycleState.Running
                    && BootstrapSceneRoot.Instance.IsFullSmokeReady
                    && string.Equals(
                        SceneManager.GetActiveScene().name,
                        BootstrapSceneCatalog.LauncherSceneName,
                        StringComparison.Ordinal))
                {
                    break;
                }

                yield return null;
            }

            var compositionRoot = BootstrapSceneRoot.Instance?.CompositionRoot;
            Assert.That(compositionRoot, Is.Not.Null);
            Assert.That(compositionRoot.State, Is.EqualTo(BootstrapLifecycleState.Running));
            Assert.That(compositionRoot.Context.Resources, Is.TypeOf<YooAssetResourceService>());
            Assert.That(compositionRoot.HotUpdate, Is.Not.Null);
            Assert.That(compositionRoot.HotUpdate.IsInitialized, Is.True);
            Assert.That(compositionRoot.HotUpdate.Entry, Is.Not.Null);
            Assert.That(compositionRoot.HotUpdate.LoadedCodeVersion, Is.Not.Empty);
            Assert.That(BootstrapSceneRoot.Instance.IsLauncherLoaded, Is.True);
            Assert.That(BootstrapSceneRoot.Instance.IsPresentationInitialized, Is.True);
            Assert.That(BootstrapSceneRoot.Instance.IsHotUpdatePresentationBound, Is.True);
            Assert.That(
                compositionRoot.HotUpdate.Entry is IHotUpdatePresentationBinder binder
                && binder.IsPresentationBound,
                Is.True);
            LauncherSceneRoot launcher = UnityEngine.Object.FindAnyObjectByType<LauncherSceneRoot>();
            Assert.That(launcher, Is.Not.Null);
            Assert.That(launcher.Presentation, Is.Not.Null);
            Assert.That(launcher.Presentation.IsInitialized, Is.True);
            Assert.That(
                launcher.Presentation.UI.GetSnapshot().Any(snapshot =>
                    snapshot.Id.Value == "ui.stage4.demo"
                    && snapshot.State == TGF.Game.Presentation.UI.UiPanelState.Open),
                Is.True);
            AssertRealPanelDynamicFontRendering();
            Assert.That(
                FrameworkFullSmokeAcceptance.IsFullReady(
                    compositionRoot,
                    compositionRoot.LastResult),
                Is.True);

            var markers = new System.Collections.Generic.List<string>();
            var exitCodes = new System.Collections.Generic.List<int>();
            var failedResult = BootstrapRunResult.Failed(
                "HotUpdate",
                0.9f,
                new FrameworkFailure(
                    FrameworkErrorCategory.Lifecycle,
                    FrameworkErrorCode.LifecycleFailure,
                    "模拟热更新启动失败。"));
            var failureCompleted = FrameworkFullSmokeAcceptance.TryComplete(
                compositionRoot,
                failedResult,
                new[] { FrameworkSmokeContract.CommandLineSwitch },
                markers.Add,
                exitCodes.Add);
            Assert.That(failureCompleted, Is.False);
            Assert.That(markers, Is.Empty);
            Assert.That(exitCodes, Is.Empty);

            var startupFailureMarkers = new System.Collections.Generic.List<string>();
            var startupFailureExitCodes = new System.Collections.Generic.List<int>();
            var startupFailure = new InvalidOperationException("模拟完整启动链失败。");
            Assert.That(
                FrameworkFullSmokeAcceptance.TryFailStartup(
                    startupFailure,
                    Array.Empty<string>(),
                    startupFailureMarkers.Add,
                    startupFailureExitCodes.Add),
                Is.False);
            Assert.That(startupFailureMarkers, Is.Empty);
            Assert.That(startupFailureExitCodes, Is.Empty);
            Assert.That(
                FrameworkFullSmokeAcceptance.TryFailStartup(
                    startupFailure,
                    new[] { FrameworkSmokeContract.CommandLineSwitch },
                    startupFailureMarkers.Add,
                    startupFailureExitCodes.Add),
                Is.True);
            Assert.That(startupFailureMarkers, Is.EqualTo(new[]
            {
                FrameworkSmokeContract.FailedLogMarker
                + " component=BootstrapStartup errorType=InvalidOperationException",
            }));
            Assert.That(startupFailureExitCodes, Is.EqualTo(new[] { 1 }));

            var probeFailureMarkers = new System.Collections.Generic.List<string>();
            var probeFailureExitCodes = new System.Collections.Generic.List<int>();
            LogAssert.Expect(
                LogType.Error,
                new Regex("\\[TGF\\].*operation=\"Smoke\\.MessagePackAot\""));
            var probeFailureCompleted = FrameworkFullSmokeAcceptance.TryComplete(
                compositionRoot,
                compositionRoot.LastResult,
                new[] { FrameworkSmokeContract.CommandLineSwitch },
                probeFailureMarkers.Add,
                probeFailureExitCodes.Add,
                () => throw new InvalidOperationException("模拟 MessagePack AOT 探针失败。"));
            Assert.That(probeFailureCompleted, Is.True);
            Assert.That(probeFailureMarkers, Is.EqualTo(new[]
            {
                FrameworkSmokeContract.FailedLogMarker
                + " component=MessagePackAot errorType=InvalidOperationException",
            }));
            Assert.That(probeFailureExitCodes, Is.EqualTo(new[] { 1 }));
            Assert.That(
                probeFailureMarkers.Any(marker =>
                    marker.Contains(FrameworkSmokeContract.MessagePackAotReadyLogMarker)
                    || marker.Contains(FrameworkSmokeContract.FullReadyLogMarker)),
                Is.False);

            var successCompleted = FrameworkFullSmokeAcceptance.TryComplete(
                compositionRoot,
                compositionRoot.LastResult,
                new[] { FrameworkSmokeContract.CommandLineSwitch },
                markers.Add,
                exitCodes.Add,
                () => new SaveMessagePackAotSmokeResult(37, 0xcbf43926u));
            Assert.That(successCompleted, Is.True);
            Assert.That(markers, Is.EqualTo(new[]
            {
                FrameworkSmokeContract.MessagePackAotReadyLogMarker
                + " serializedLength=37 checksum=0xcbf43926",
                FrameworkSmokeContract.FullReadyLogMarker,
            }));
            Assert.That(exitCodes, Is.EqualTo(new[] { 0 }));
            Assert.That(
                SceneManager.GetActiveScene().name,
                Is.EqualTo(BootstrapSceneCatalog.LauncherSceneName));

            BootstrapSceneRoot sceneRoot = BootstrapSceneRoot.Instance;
            PresentationCompositionRoot presentation = launcher.Presentation;
            yield return AwaitWithTestTimeoutAsync(
                    sceneRoot.ShutdownAsync(CancellationToken.None),
                    "真实 Bootstrap 运行时关闭")
                .ToCoroutine();

            Assert.That(sceneRoot.IsShutdownComplete, Is.True);
            Assert.That(sceneRoot.CompositionRoot, Is.Null);
            Assert.That(sceneRoot.IsPresentationInitialized, Is.False);
            Assert.That(sceneRoot.IsHotUpdatePresentationBound, Is.False);
            Assert.That(compositionRoot.State, Is.EqualTo(BootstrapLifecycleState.Shutdown));
            Assert.That(compositionRoot.HotUpdate.IsInitialized, Is.False);
            Assert.That(compositionRoot.HotUpdate.Entry, Is.Null);
            Assert.That(presentation.IsInitialized, Is.False);
            Assert.That(BootstrapCompositionRoot.Current, Is.Null);
        }

        private static void AssertRealPanelDynamicFontRendering()
        {
            ReusableListPanelView panel =
                UnityEngine.Object.FindAnyObjectByType<ReusableListPanelView>();
            Assert.That(panel, Is.Not.Null, "真实 Stage4 演示面板未实例化。");
            TMP_Text[] labels = panel.GetComponentsInChildren<TMP_Text>(true);
            Assert.That(labels, Is.Not.Empty, "真实 Stage4 演示面板不包含 TMP 文本。");

            TMP_Text label = labels[0];
            TMP_FontAsset configuredFont = label.font;
            Assert.That(configuredFont, Is.Not.Null, "真实面板没有绑定阶段5字体资产。");
            Assert.That(
                configuredFont.sourceFontFile,
                Is.Not.Null,
                "阶段5字体未保留 Player 动态加字所需的源字体数据。");

            TMP_FontAsset transientFont = TMP_FontAsset.CreateFontAsset(
                configuredFont.sourceFontFile,
                90,
                9,
                GlyphRenderMode.SDFAA,
                1024,
                1024,
                AtlasPopulationMode.Dynamic,
                true);
            Assert.That(transientFont, Is.Not.Null, "无法从阶段5源字体创建瞬态动态字体。");

            TMP_FontAsset originalFont = label.font;
            Material originalMaterial = label.fontSharedMaterial;
            string originalText = label.text;
            Material transientMaterial = transientFont.material;
            Texture2D[] transientAtlases = transientFont.atlasTextures?.ToArray()
                ?? Array.Empty<Texture2D>();
            const string acceptanceText = "框架中文 English café";
            try
            {
                bool added = transientFont.TryAddCharacters(
                    acceptanceText,
                    out string missingCharacters);
                Assert.That(added, Is.True, $"动态字体缺少字符：{missingCharacters}。");
                Assert.That(missingCharacters, Is.Empty);

                label.font = transientFont;
                label.fontSharedMaterial = transientMaterial;
                label.text = acceptanceText;
                label.ForceMeshUpdate(true, true);

                Assert.That(label.textInfo.characterCount, Is.EqualTo(acceptanceText.Length));
                Assert.That(
                    label.textInfo.characterInfo.Count(character => character.isVisible),
                    Is.GreaterThan(0),
                    "真实面板没有生成可见 TMP 字符网格。");
                Assert.That(
                    label.textInfo.meshInfo.Sum(mesh => mesh.vertexCount),
                    Is.GreaterThan(0),
                    "真实面板的 TMP 网格顶点数为零。");
            }
            finally
            {
                label.font = originalFont;
                label.fontSharedMaterial = originalMaterial;
                label.text = originalText;
                label.ForceMeshUpdate(true, true);
                UnityEngine.Object.DestroyImmediate(transientFont);
                if (transientMaterial != null)
                {
                    UnityEngine.Object.DestroyImmediate(transientMaterial);
                }

                foreach (Texture2D atlas in transientAtlases.Where(item => item != null))
                {
                    UnityEngine.Object.DestroyImmediate(atlas);
                }
            }
        }

        [UnityTearDown]
        public IEnumerator TearDownPersistentRoot() =>
            UniTask.ToCoroutine(async () =>
            {
                BootstrapSceneRoot root = BootstrapSceneRoot.Instance;
                Exception shutdownFailure = null;
                if (root != null)
                {
                    try
                    {
                        await AwaitWithTestTimeoutAsync(
                            root.ShutdownAsync(CancellationToken.None),
                            "PlayMode 全局清理关闭");
                    }
                    catch (Exception exception)
                    {
                        shutdownFailure = exception;
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(root.gameObject);
                        await UniTask.Yield();
                    }
                }

                Assert.That(BootstrapCompositionRoot.Current, Is.Null);
                Assert.That(BootstrapSceneRoot.Instance, Is.Null);
                Assert.That(
                    FrameworkApplicationLifetime.HasRegisteredQuitHandler,
                    Is.False);
                if (shutdownFailure != null)
                {
                    ExceptionDispatchInfo.Capture(shutdownFailure).Throw();
                }
            });

        private static async UniTask AwaitWithTestTimeoutAsync(
            UniTask operation,
            string operationName)
        {
            using (var timeout = new CancellationTokenSource(
                       TimeSpan.FromSeconds(TimeoutSeconds)))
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

        private sealed class RecordingLogService : ILogService
        {
            public BuildIdentity Identity { get; } =
                new BuildIdentity("stage3-test", "stage3-test", "stage3-test", "stage3-test");

            public void Write(StructuredLogEvent logEvent)
            {
            }

            public void Trace(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
            }

            public void Information(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
            }

            public void Warning(
                string category,
                string operation,
                string message,
                string correlationId = "")
            {
            }

            public void Error(
                Exception exception,
                string category,
                string operation,
                string correlationId = "")
            {
            }
        }
    }
}
