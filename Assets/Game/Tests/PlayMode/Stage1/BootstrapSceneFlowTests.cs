using System.Collections;
using System.Linq;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Presentation;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage1
{
    /// <summary>
    /// 验证真实 PlayMode 中的 Bootstrap 到 Launcher 永久启动链路。
    /// </summary>
    public sealed class BootstrapSceneFlowTests
    {
        private const float SceneLoadTimeoutSeconds = 10f;

        [UnityTest]
        public IEnumerator BootstrapEntersLauncherAndKeepsSinglePersistentRoot()
        {
            LogAssert.Expect(LogType.Log, FrameworkSmokeContract.ReadyLogMarker);
            SceneManager.LoadScene(
                BootstrapSceneCatalog.BootstrapSceneName,
                LoadSceneMode.Single);

            var timeoutAt = Time.realtimeSinceStartup + SceneLoadTimeoutSeconds;
            while (!string.Equals(
                       SceneManager.GetActiveScene().name,
                       BootstrapSceneCatalog.LauncherSceneName,
                       System.StringComparison.Ordinal)
                   && Time.realtimeSinceStartup < timeoutAt)
            {
                yield return null;
            }

            Assert.That(
                SceneManager.GetActiveScene().name,
                Is.EqualTo(BootstrapSceneCatalog.LauncherSceneName));

            var bootstrapRoots = Object.FindObjectsByType<BootstrapSceneRoot>(
                FindObjectsInactive.Include);
            Assert.That(bootstrapRoots, Has.Length.EqualTo(1));
            Assert.That(bootstrapRoots[0], Is.SameAs(BootstrapSceneRoot.Instance));
            Assert.That(bootstrapRoots[0].gameObject.scene.name, Is.EqualTo("DontDestroyOnLoad"));

            var launcherRoots = Object.FindObjectsByType<LauncherSceneRoot>(
                FindObjectsInactive.Include);
            Assert.That(launcherRoots, Has.Length.EqualTo(1));
            Assert.That(launcherRoots.Single().IsReady, Is.True);

            var smokeProbes = Object.FindObjectsByType<FrameworkSmokeProbe>(
                FindObjectsInactive.Include);
            Assert.That(smokeProbes, Has.Length.EqualTo(1));
            Assert.That(smokeProbes.Single().HasEmittedReadyMarker, Is.True);
            Assert.That(Application.isEditor, Is.True);
        }

        [UnityTearDown]
        public IEnumerator TearDownPersistentRoot()
        {
            if (BootstrapSceneRoot.Instance != null)
            {
                Object.Destroy(BootstrapSceneRoot.Instance.gameObject);
                yield return null;
            }
        }
    }
}
