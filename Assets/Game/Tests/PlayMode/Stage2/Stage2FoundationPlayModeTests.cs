using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Audio;
using TGF.Game.Bootstrap;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage2
{
    /// <summary>
    /// 验证真实 PlayerLoop 中的 Composition Root 和 Unity 音频适配器。
    /// </summary>
    public sealed class Stage2FoundationPlayModeTests
    {
        private const float StartupTimeoutSeconds = 10f;

        [UnityTest]
        public IEnumerator BootstrapCreatesSingleRunningCompositionRootWithoutBlockingLauncher()
        {
            var load = SceneManager.LoadSceneAsync(
                BootstrapSceneCatalog.BootstrapSceneName,
                LoadSceneMode.Single);
            Assert.That(load, Is.Not.Null);
            yield return load;

            var timeoutAt = Time.realtimeSinceStartup + StartupTimeoutSeconds;
            while (Time.realtimeSinceStartup < timeoutAt)
            {
                var root = BootstrapSceneRoot.Instance;
                if (root != null
                    && string.Equals(
                        SceneManager.GetActiveScene().name,
                        BootstrapSceneCatalog.LauncherSceneName,
                        StringComparison.Ordinal)
                    && root.CompositionRoot != null
                    && root.CompositionRoot.State == BootstrapLifecycleState.Running)
                {
                    break;
                }

                yield return null;
            }

            Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo(BootstrapSceneCatalog.LauncherSceneName));
            Assert.That(BootstrapSceneRoot.Instance, Is.Not.Null);
            Assert.That(BootstrapSceneRoot.Instance.CompositionRoot, Is.SameAs(BootstrapCompositionRoot.Current));
            Assert.That(BootstrapCompositionRoot.Current.State, Is.EqualTo(BootstrapLifecycleState.Running));
        }

        [UnityTest]
        public IEnumerator AudioPlaybackStopReleasesResourceLease()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var clip = AudioClip.Create("Stage2Audio", 4410, 1, 44100, false);
            resources.RegisterBootstrapAsset(new AssetId("audio.stage2"), clip);
            var audio = new UnityAudioService(
                resources,
                log,
                new AudioServiceOptions(
                    new AssetId(FrameworkAudioMixerContract.MixerAssetAddress),
                    1,
                    4,
                    2,
                    2,
                    4,
                    2,
                    2),
                new TestAudioMixerRuntime(),
                new MemoryAudioVolumeStore());

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                await audio.InitializeAsync(CancellationToken.None);
                var handle = await audio.PlayAsync(
                    new AudioPlayRequest(new AssetId("audio.stage2"), AudioBus.Sfx, 0.5f, true),
                    CancellationToken.None);

                Assert.That(handle.IsValid, Is.True);
                Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(1));
                Assert.That(audio.Stop(handle), Is.True);
                Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);

                await audio.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            UnityEngine.Object.Destroy(clip);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDownPersistentRoot()
        {
            if (BootstrapSceneRoot.Instance != null)
            {
                UnityEngine.Object.Destroy(BootstrapSceneRoot.Instance.gameObject);
                var timeoutAt = Time.realtimeSinceStartup + StartupTimeoutSeconds;
                while (BootstrapCompositionRoot.Current != null && Time.realtimeSinceStartup < timeoutAt)
                {
                    yield return null;
                }
            }

            Assert.That(BootstrapCompositionRoot.Current, Is.Null);
        }

        private sealed class TestLogService : ILogService
        {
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
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
            }
        }

        /// <summary>
        /// 旧阶段二租约测试显式注入受信任测试路由，生产默认构造仍强制加载真实 Mixer。
        /// </summary>
        private sealed class TestAudioMixerRuntime : IAudioMixerRuntime
        {
            public void ValidateOrThrow()
            {
            }

            public void Route(AudioSource source, AudioBus bus)
            {
                source.outputAudioMixerGroup = null;
            }

            public void SetVolume(AudioBus bus, float linearVolume)
            {
            }
        }
    }
}
