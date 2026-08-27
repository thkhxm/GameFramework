using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEngine;
using UnityEngine.SceneManagement;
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

            var successCompleted = FrameworkFullSmokeAcceptance.TryComplete(
                compositionRoot,
                compositionRoot.LastResult,
                new[] { FrameworkSmokeContract.CommandLineSwitch },
                markers.Add,
                exitCodes.Add);
            Assert.That(successCompleted, Is.True);
            Assert.That(markers, Is.EqualTo(new[]
            {
                FrameworkSmokeContract.FullReadyLogMarker,
            }));
            Assert.That(exitCodes, Is.EqualTo(new[] { 0 }));
            Assert.That(
                SceneManager.GetActiveScene().name,
                Is.EqualTo(BootstrapSceneCatalog.LauncherSceneName));
        }

        [UnityTearDown]
        public IEnumerator TearDownPersistentRoot()
        {
            if (BootstrapSceneRoot.Instance != null)
            {
                UnityEngine.Object.Destroy(BootstrapSceneRoot.Instance.gameObject);
                var timeoutAt = Time.realtimeSinceStartup + TimeoutSeconds;
                while (BootstrapCompositionRoot.Current != null
                       && Time.realtimeSinceStartup < timeoutAt)
                {
                    yield return null;
                }
            }

            Assert.That(BootstrapCompositionRoot.Current, Is.Null);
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
