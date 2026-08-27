using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Audio;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage4
{
    public sealed class UnityAudioServicePlayModeTests
    {
        [UnityTest]
        public IEnumerator Master与四类播放总线音量应持久化并恢复到Mixer()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var store = new MemoryAudioVolumeStore();
            var firstMixer = new TestAudioMixerRuntime();
            var secondMixer = new TestAudioMixerRuntime();

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                var first = CreateService(resources, log, firstMixer, store, 1, 4, 4);
                await first.InitializeAsync(CancellationToken.None);
                first.SetBusVolume(AudioBus.Master, 0.8f);
                first.SetBusVolume(AudioBus.Music, 0.35f);
                first.SetBusVolume(AudioBus.Sfx, 0.6f);
                first.SetBusVolume(AudioBus.Voice, 0.55f);
                first.SetBusVolume(AudioBus.UI, 0.9f);
                await first.ShutdownAsync(CancellationToken.None);

                var second = CreateService(resources, log, secondMixer, store, 1, 4, 4);
                await second.InitializeAsync(CancellationToken.None);
                Assert.That(second.GetBusVolume(AudioBus.Master), Is.EqualTo(0.8f));
                Assert.That(second.GetBusVolume(AudioBus.Music), Is.EqualTo(0.35f));
                Assert.That(second.GetBusVolume(AudioBus.Sfx), Is.EqualTo(0.6f));
                Assert.That(second.GetBusVolume(AudioBus.Voice), Is.EqualTo(0.55f));
                Assert.That(second.GetBusVolume(AudioBus.UI), Is.EqualTo(0.9f));
                Assert.That(secondMixer.Volumes[AudioBus.Master], Is.EqualTo(0.8f));
                Assert.That(secondMixer.Volumes[AudioBus.Music], Is.EqualTo(0.35f));
                Assert.That(secondMixer.Volumes[AudioBus.Sfx], Is.EqualTo(0.6f));
                Assert.That(secondMixer.Volumes[AudioBus.Voice], Is.EqualTo(0.55f));
                Assert.That(secondMixer.Volumes[AudioBus.UI], Is.EqualTo(0.9f));
                Assert.That(store.SaveCount, Is.GreaterThanOrEqualTo(6));

                await second.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            yield return null;
        }

        [UnityTest]
        public IEnumerator 池达到并发上限时应拒绝低优先级并淘汰最旧低优先级()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var mixer = new TestAudioMixerRuntime();
            var store = new MemoryAudioVolumeStore();
            AudioClip firstClip = CreateClip("Stage4AudioPriorityFirst");
            AudioClip secondClip = CreateClip("Stage4AudioPrioritySecond");
            AudioClip thirdClip = CreateClip("Stage4AudioPriorityThird");
            var firstId = new AssetId("audio.stage4.priority.first");
            var secondId = new AssetId("audio.stage4.priority.second");
            var thirdId = new AssetId("audio.stage4.priority.third");
            resources.RegisterBootstrapAsset(firstId, firstClip);
            resources.RegisterBootstrapAsset(secondId, secondClip);
            resources.RegisterBootstrapAsset(thirdId, thirdClip);

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                UnityAudioService audio = CreateService(resources, log, mixer, store, 1, 2, 2);
                await audio.InitializeAsync(CancellationToken.None);
                AudioPlaybackHandle first = await audio.PlayAsync(
                    CreateLoopRequest(firstId, 10),
                    CancellationToken.None);
                AudioPlaybackHandle second = await audio.PlayAsync(
                    CreateLoopRequest(secondId, 20),
                    CancellationToken.None);

                FrameworkOperationException rejected =
                    Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                        await audio.PlayAsync(
                            CreateLoopRequest(thirdId, 5),
                            CancellationToken.None));
                Assert.That(rejected.Failure.Category, Is.EqualTo(FrameworkErrorCategory.Audio));
                Assert.That(audio.Diagnostics.ActivePlaybackCount, Is.EqualTo(2));
                Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(2));

                AudioPlaybackHandle third = await audio.PlayAsync(
                    CreateLoopRequest(thirdId, 30),
                    CancellationToken.None);
                Assert.That(audio.Stop(first), Is.False);
                Assert.That(audio.Diagnostics.EvictionCount, Is.EqualTo(1));
                Assert.That(audio.Diagnostics.ActivePlaybackCount, Is.EqualTo(2));
                Assert.That(audio.Diagnostics.CreatedSourceCount, Is.EqualTo(2));
                Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(2));

                Assert.That(audio.Stop(second), Is.True);
                Assert.That(audio.Stop(third), Is.True);
                Assert.That(audio.Diagnostics.ActivePlaybackCount, Is.Zero);
                Assert.That(audio.Diagnostics.PooledSourceCount, Is.EqualTo(2));
                Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);
                await audio.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            DestroyClips(firstClip, secondClip, thirdClip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator Voice应独立路由并只淘汰Voice总线内的低优先级声音()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var mixer = new TestAudioMixerRuntime();
            var store = new MemoryAudioVolumeStore();
            AudioClip firstVoiceClip = CreateClip("Stage4VoiceFirst");
            AudioClip secondVoiceClip = CreateClip("Stage4VoiceSecond");
            AudioClip sfxClip = CreateClip("Stage4VoiceIndependentSfx");
            var firstVoiceId = new AssetId("audio.stage4.voice.first");
            var secondVoiceId = new AssetId("audio.stage4.voice.second");
            var sfxId = new AssetId("audio.stage4.voice.sfx");
            resources.RegisterBootstrapAsset(firstVoiceId, firstVoiceClip);
            resources.RegisterBootstrapAsset(secondVoiceId, secondVoiceClip);
            resources.RegisterBootstrapAsset(sfxId, sfxClip);

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                UnityAudioService audio = CreateService(
                    resources,
                    log,
                    mixer,
                    store,
                    1,
                    3,
                    3,
                    1);
                await audio.InitializeAsync(CancellationToken.None);
                AudioPlaybackHandle firstVoice = await audio.PlayAsync(
                    new AudioPlayRequest(
                        firstVoiceId,
                        AudioBus.Voice,
                        1f,
                        true,
                        10,
                        0f,
                        0f),
                    CancellationToken.None);
                AudioPlaybackHandle sfx = await audio.PlayAsync(
                    CreateLoopRequest(sfxId, 5),
                    CancellationToken.None);
                AudioPlaybackHandle secondVoice = await audio.PlayAsync(
                    new AudioPlayRequest(
                        secondVoiceId,
                        AudioBus.Voice,
                        1f,
                        true,
                        20,
                        0f,
                        0f),
                    CancellationToken.None);

                Assert.That(audio.Stop(firstVoice), Is.False);
                Assert.That(audio.TryGetPlaybackSource(secondVoice, out AudioSource voiceSource), Is.True);
                Assert.That(mixer.Routes[voiceSource], Is.EqualTo(AudioBus.Voice));
                Assert.That(audio.TryGetPlaybackSource(sfx, out AudioSource sfxSource), Is.True);
                Assert.That(mixer.Routes[sfxSource], Is.EqualTo(AudioBus.Sfx));
                Assert.That(audio.Diagnostics.EvictionCount, Is.EqualTo(1));
                Assert.That(audio.Diagnostics.ActivePlaybackCount, Is.EqualTo(2));
                Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(2));

                Assert.That(audio.Stop(sfx), Is.True);
                Assert.That(audio.Stop(secondVoice), Is.True);
                await audio.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            DestroyClips(firstVoiceClip, secondVoiceClip, sfxClip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 同一音效实例上限应在总线未满时独立执行优先级淘汰()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var mixer = new TestAudioMixerRuntime();
            var store = new MemoryAudioVolumeStore();
            AudioClip clip = CreateClip("Stage4PerClipConcurrency");
            var clipId = new AssetId("audio.stage4.same-clip-limit");
            resources.RegisterBootstrapAsset(clipId, clip);

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                UnityAudioService audio = CreateService(resources, log, mixer, store, 1, 4, 4);
                await audio.InitializeAsync(CancellationToken.None);
                AudioPlaybackHandle first = await audio.PlayAsync(
                    CreateLimitedLoopRequest(clipId, 10, 1),
                    CancellationToken.None);
                FrameworkOperationException rejected =
                    Assert.ThrowsAsync<FrameworkOperationException>(async () =>
                        await audio.PlayAsync(
                            CreateLimitedLoopRequest(clipId, 5, 1),
                            CancellationToken.None));
                Assert.That(rejected.Failure.Category, Is.EqualTo(FrameworkErrorCategory.Audio));
                Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(1));

                AudioPlaybackHandle replacement = await audio.PlayAsync(
                    CreateLimitedLoopRequest(clipId, 20, 1),
                    CancellationToken.None);
                Assert.That(audio.Stop(first), Is.False);
                Assert.That(audio.Diagnostics.ActivePlaybackCount, Is.EqualTo(1));
                Assert.That(audio.Diagnostics.EvictionCount, Is.EqualTo(1));
                Assert.That(resources.ActiveAssetLeaseCount, Is.EqualTo(1));

                Assert.That(audio.Stop(replacement), Is.True);
                Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);
                await audio.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            DestroyClips(clip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 淡入淡出应驱动池化AudioSource并最终释放租约()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var mixer = new TestAudioMixerRuntime();
            var store = new MemoryAudioVolumeStore();
            AudioClip clip = CreateClip("Stage4AudioFade", 0.5f);
            var clipId = new AssetId("audio.stage4.fade");
            resources.RegisterBootstrapAsset(clipId, clip);

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                UnityAudioService audio = CreateService(resources, log, mixer, store, 1, 1, 1);
                await audio.InitializeAsync(CancellationToken.None);
                var request = new AudioPlayRequest(
                    clipId,
                    AudioBus.Sfx,
                    0.8f,
                    true,
                    128,
                    0.05f,
                    0.05f);
                AudioPlaybackHandle handle = await audio.PlayAsync(request, CancellationToken.None);
                Assert.That(audio.TryGetPlaybackSource(handle, out AudioSource source), Is.True);
                Assert.That(source.volume, Is.EqualTo(0f).Within(0.001f));

                await UniTask.Delay(
                    TimeSpan.FromSeconds(0.12d),
                    DelayType.Realtime,
                    PlayerLoopTiming.Update);
                Assert.That(source.volume, Is.EqualTo(0.8f).Within(0.05f));
                Assert.That(mixer.Routes[source], Is.EqualTo(AudioBus.Sfx));
                Assert.That(audio.Stop(handle), Is.True);
                using (var timeout = new CancellationTokenSource())
                {
                    timeout.CancelAfterSlim(TimeSpan.FromSeconds(2d));
                    await UniTask.WaitUntil(
                        () => audio.Diagnostics.ActivePlaybackCount == 0,
                        cancellationToken: timeout.Token);
                }

                Assert.That(resources.ActiveAssetLeaseCount, Is.Zero);
                Assert.That(audio.Diagnostics.PooledSourceCount, Is.EqualTo(1));
                Assert.That(audio.TryGetPlaybackSource(handle, out _), Is.False);
                await audio.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            DestroyClips(clip);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 循环音乐应驻留DontDestroyOnLoad并跨活动场景保持同一播放记录()
        {
            var log = new TestLogService();
            var resources = new BootstrapResourceService(log);
            var mixer = new TestAudioMixerRuntime();
            var store = new MemoryAudioVolumeStore();
            AudioClip clip = CreateClip("Stage4PersistentMusic", 1f);
            var clipId = new AssetId("audio.stage4.music");
            resources.RegisterBootstrapAsset(clipId, clip);

            yield return UniTask.ToCoroutine(async () =>
            {
                await resources.InitializeAsync(CancellationToken.None);
                UnityAudioService audio = CreateService(resources, log, mixer, store, 1, 2, 2);
                await audio.InitializeAsync(CancellationToken.None);
                AudioPlaybackHandle handle = await audio.PlayAsync(
                    new AudioPlayRequest(clipId, AudioBus.Music, 0.7f, true),
                    CancellationToken.None);
                Assert.That(audio.TryGetPlaybackSource(handle, out AudioSource beforeSwitch), Is.True);
                Assert.That(beforeSwitch.gameObject.scene.name, Is.EqualTo("DontDestroyOnLoad"));
                Scene original = SceneManager.GetActiveScene();
                Scene transient = SceneManager.CreateScene(
                    "Stage4AudioSceneSwitch_" + Guid.NewGuid().ToString("N"));
                Assert.That(SceneManager.SetActiveScene(transient), Is.True);
                await UniTask.Yield(PlayerLoopTiming.Update);

                Assert.That(audio.TryGetPlaybackSource(handle, out AudioSource afterSwitch), Is.True);
                Assert.That(afterSwitch, Is.SameAs(beforeSwitch));
                Assert.That(afterSwitch.clip, Is.SameAs(clip));
                Assert.That(afterSwitch.loop, Is.True);
                Assert.That(afterSwitch.gameObject.scene.name, Is.EqualTo("DontDestroyOnLoad"));
                Assert.That(audio.Diagnostics.ActiveMusicCount, Is.EqualTo(1));

                Assert.That(SceneManager.SetActiveScene(original), Is.True);
                AsyncOperation unload = SceneManager.UnloadSceneAsync(transient);
                if (unload != null)
                {
                    await unload.ToUniTask();
                }

                Assert.That(audio.Stop(handle), Is.True);
                await audio.ShutdownAsync(CancellationToken.None);
                await resources.ShutdownAsync(CancellationToken.None);
            });

            DestroyClips(clip);
            yield return null;
        }

        private static UnityAudioService CreateService(
            IResourceService resources,
            ILogService log,
            IAudioMixerRuntime mixer,
            IAudioVolumeStore store,
            int initialPoolSize,
            int maximumVoices,
            int sfxVoiceLimit,
            int voiceVoiceLimit = -1) =>
            new UnityAudioService(
                resources,
                log,
                new AudioServiceOptions(
                    new AssetId(FrameworkAudioMixerContract.MixerAssetAddress),
                    initialPoolSize,
                    maximumVoices,
                    maximumVoices,
                    maximumVoices,
                    sfxVoiceLimit,
                    voiceVoiceLimit < 0 ? maximumVoices : voiceVoiceLimit,
                    maximumVoices),
                mixer,
                store);

        private static AudioPlayRequest CreateLoopRequest(AssetId id, int priority) =>
            new AudioPlayRequest(id, AudioBus.Sfx, 1f, true, priority, 0f, 0f);

        private static AudioPlayRequest CreateLimitedLoopRequest(
            AssetId id,
            int priority,
            int maximumSimultaneousInstances) =>
            new AudioPlayRequest(
                id,
                AudioBus.Sfx,
                1f,
                true,
                priority,
                0f,
                0f,
                maximumSimultaneousInstances);

        private static AudioClip CreateClip(string name, float seconds = 0.25f) =>
            AudioClip.Create(name, Mathf.CeilToInt(44100f * seconds), 1, 44100, false);

        private static void DestroyClips(params AudioClip[] clips)
        {
            for (var index = 0; index < clips.Length; index++)
            {
                if (clips[index] != null)
                {
                    UnityEngine.Object.Destroy(clips[index]);
                }
            }
        }

        private sealed class TestAudioMixerRuntime : IAudioMixerRuntime
        {
            public Dictionary<AudioBus, float> Volumes { get; } =
                new Dictionary<AudioBus, float>();

            public Dictionary<AudioSource, AudioBus> Routes { get; } =
                new Dictionary<AudioSource, AudioBus>();

            public void ValidateOrThrow()
            {
                foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
                {
                    Volumes[bus] = 1f;
                }
            }

            public void Route(AudioSource source, AudioBus bus)
            {
                source.outputAudioMixerGroup = null;
                Routes[source] = bus;
            }

            public void SetVolume(AudioBus bus, float linearVolume)
            {
                Volumes[bus] = linearVolume;
            }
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
    }
}
