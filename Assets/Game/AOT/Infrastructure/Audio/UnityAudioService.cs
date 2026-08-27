using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;
using UnityEngine.Audio;

namespace TGF.Game.Audio
{
    /// <summary>
    /// 基于真实 AudioMixer、资源租约和有界 AudioSource 池的 AOT 音频服务。
    /// </summary>
    public sealed class UnityAudioService : IAudioService
    {
        private readonly Dictionary<AudioBus, float> busVolumes = new Dictionary<AudioBus, float>();
        private readonly Dictionary<Guid, PlaybackRecord> playbacks =
            new Dictionary<Guid, PlaybackRecord>();
        private readonly Stack<AudioSource> pooledSources = new Stack<AudioSource>();
        private readonly IResourceService resources;
        private readonly ILogService log;
        private readonly AudioServiceOptions options;
        private readonly IAudioMixerRuntime injectedMixerRuntime;
        private readonly IAudioVolumeStore volumeStore;
        private GameObject host;
        private CancellationTokenSource lifetimeCancellation;
        private AssetLease<AudioMixer> mixerLease;
        private IAudioMixerRuntime mixerRuntime;
        private long playbackSequence;
        private int createdSourceCount;
        private int evictionCount;

        public UnityAudioService(IResourceService resources, ILogService log)
            : this(
                resources,
                log,
                AudioServiceOptions.CreateDefault(),
                null,
                new PlayerPrefsAudioVolumeStore())
        {
        }

        internal UnityAudioService(
            IResourceService resources,
            ILogService log,
            AudioServiceOptions options,
            IAudioMixerRuntime mixerRuntime,
            IAudioVolumeStore volumeStore)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            injectedMixerRuntime = mixerRuntime;
            this.volumeStore = volumeStore ?? throw new ArgumentNullException(nameof(volumeStore));

            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                busVolumes.Add(bus, 1f);
            }
        }

        public bool IsInitialized { get; private set; }

        public AudioServiceDiagnostics Diagnostics
        {
            get
            {
                var activeMusicCount = 0;
                foreach (PlaybackRecord record in playbacks.Values)
                {
                    if (record.Bus == AudioBus.Music)
                    {
                        activeMusicCount++;
                    }
                }

                return new AudioServiceDiagnostics(
                    playbacks.Count,
                    pooledSources.Count,
                    createdSourceCount,
                    evictionCount,
                    activeMusicCount);
            }
        }

        public async UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (IsInitialized)
            {
                return;
            }

            AssetLease<AudioMixer> loadedMixerLease = null;
            try
            {
                mixerRuntime = injectedMixerRuntime;
                if (mixerRuntime == null)
                {
                    loadedMixerLease = await resources.LoadAssetAsync<AudioMixer>(
                        options.MixerAssetId,
                        token);
                    token.ThrowIfCancellationRequested();
                    mixerRuntime = new UnityAudioMixerRuntime(loadedMixerLease.Asset);
                }

                mixerRuntime.ValidateOrThrow();
                LoadPersistedVolumes();

                host = new GameObject("FrameworkAudioRoot");
                host.hideFlags = HideFlags.DontSave;
                UnityEngine.Object.DontDestroyOnLoad(host);
                lifetimeCancellation = new CancellationTokenSource();
                mixerLease = loadedMixerLease;
                loadedMixerLease = null;

                for (var index = 0; index < options.InitialPoolSize; index++)
                {
                    pooledSources.Push(CreateSource());
                }

                IsInitialized = true;
            }
            catch (OperationCanceledException)
            {
                loadedMixerLease?.Dispose();
                CleanupFailedInitialization();
                throw;
            }
            catch (Exception exception)
            {
                loadedMixerLease?.Dispose();
                CleanupFailedInitialization();
                throw new FrameworkOperationException(
                    "Audio.Initialize",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Audio,
                        FrameworkErrorCode.AudioPlaybackFailed,
                        $"AudioMixer 初始化失败：{options.MixerAssetId}。"),
                    exception);
            }
        }

        public float GetBusVolume(AudioBus bus)
        {
            ValidateBus(bus);
            return busVolumes[bus];
        }

        public void SetBusVolume(AudioBus bus, float volume)
        {
            EnsureInitialized("Audio.SetBusVolume");
            ValidateBus(bus);
            ValidateLinearVolume(volume, nameof(volume));
            mixerRuntime.SetVolume(bus, volume);
            busVolumes[bus] = volume;
            volumeStore.SetVolume(bus, volume);
            volumeStore.Save();
        }

        public async UniTask<AudioPlaybackHandle> PlayAsync(
            AudioPlayRequest request,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Audio.Play");
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            AssetLease<AudioClip> clipLease = null;
            AudioSource acquiredSource = null;
            PlaybackRecord record = null;
            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                       token,
                       lifetimeCancellation.Token))
            {
                try
                {
                    clipLease = await resources.LoadAssetAsync<AudioClip>(request.ClipId, linked.Token);
                    linked.Token.ThrowIfCancellationRequested();
                    acquiredSource = await AcquireSourceAsync(request, linked.Token);
                    var handle = new AudioPlaybackHandle(Guid.NewGuid());
                    record = new PlaybackRecord(
                        handle,
                        acquiredSource,
                        clipLease,
                        request,
                        ++playbackSequence,
                        CancellationTokenSource.CreateLinkedTokenSource(lifetimeCancellation.Token));
                    clipLease = null;
                    playbacks.Add(handle.Value, record);

                    ConfigureSource(record);
                    acquiredSource.Play();
                    if (request.FadeInSeconds > 0f)
                    {
                        FadeInAsync(record).ForgetLogged(log, "Audio.FadeIn", "Audio");
                    }

                    if (!request.Loop)
                    {
                        CleanupAfterPlaybackAsync(record)
                            .ForgetLogged(log, "Audio.CleanupPlayback", "Audio");
                    }

                    return handle;
                }
                catch (OperationCanceledException)
                {
                    if (record != null)
                    {
                        ReleaseRecord(record, true);
                    }
                    else
                    {
                        ReturnUnclaimedSource(acquiredSource);
                    }

                    clipLease?.Dispose();
                    throw;
                }
                catch (FrameworkOperationException exception)
                    when (exception.Failure.Code == FrameworkErrorCode.AssetNotFound)
                {
                    if (record != null)
                    {
                        ReleaseRecord(record, true);
                    }
                    else
                    {
                        ReturnUnclaimedSource(acquiredSource);
                    }

                    clipLease?.Dispose();
                    throw new FrameworkOperationException(
                        "Audio.Play",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Audio,
                            FrameworkErrorCode.AudioClipNotFound,
                            $"音频资源不存在：{request.ClipId}。"),
                        exception);
                }
                catch (Exception exception)
                {
                    if (record != null)
                    {
                        ReleaseRecord(record, true);
                    }
                    else
                    {
                        ReturnUnclaimedSource(acquiredSource);
                    }

                    clipLease?.Dispose();
                    if (exception is FrameworkOperationException frameworkException
                        && frameworkException.Failure.Category == FrameworkErrorCategory.Audio)
                    {
                        throw;
                    }

                    throw new FrameworkOperationException(
                        "Audio.Play",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Audio,
                            FrameworkErrorCode.AudioPlaybackFailed,
                            $"音频播放失败：{request.ClipId}。"),
                        exception);
                }
            }
        }

        public bool Stop(AudioPlaybackHandle handle)
        {
            if (!handle.IsValid
                || !playbacks.TryGetValue(handle.Value, out PlaybackRecord record)
                || record.IsStopping)
            {
                return false;
            }

            if (record.FadeOutSeconds <= 0f)
            {
                record.IsStopping = true;
                record.PlaybackCancellation.Cancel();
                ReleaseRecord(record, true);
                return true;
            }

            StopRecordAsync(record, record.FadeOutSeconds, lifetimeCancellation.Token)
                .ForgetLogged(log, "Audio.FadeOut", "Audio");
            return true;
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!IsInitialized)
            {
                return UniTask.CompletedTask;
            }

            lifetimeCancellation.Cancel();
            var records = new List<PlaybackRecord>(playbacks.Values);
            for (var index = 0; index < records.Count; index++)
            {
                ReleaseRecord(records[index], false);
            }

            playbacks.Clear();
            pooledSources.Clear();
            createdSourceCount = 0;
            playbackSequence = 0;
            if (host != null)
            {
                DestroyObject(host);
                host = null;
            }

            mixerLease?.Dispose();
            mixerLease = null;
            mixerRuntime = injectedMixerRuntime;
            volumeStore.Save();
            lifetimeCancellation.Dispose();
            lifetimeCancellation = null;
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        internal bool TryGetPlaybackSource(
            AudioPlaybackHandle handle,
            out AudioSource source)
        {
            if (handle.IsValid
                && playbacks.TryGetValue(handle.Value, out PlaybackRecord record)
                && !record.Released)
            {
                source = record.Source;
                return source != null;
            }

            source = null;
            return false;
        }

        private async UniTask<AudioSource> AcquireSourceAsync(
            AudioPlayRequest request,
            CancellationToken token)
        {
            bool busFull = CountBusPlaybacks(request.Bus) >= options.GetBusVoiceLimit(request.Bus);
            bool globallyFull = playbacks.Count >= options.MaximumVoices;
            bool clipFull = request.MaximumSimultaneousInstances
                > AudioPlayRequest.NoSimultaneousInstanceLimit
                && CountClipPlaybacks(request.ClipId)
                >= request.MaximumSimultaneousInstances;
            if (busFull || globallyFull || clipFull)
            {
                PlaybackRecord victim = FindEvictionCandidate(request, busFull, clipFull);
                if (victim == null || victim.Priority > request.Priority)
                {
                    throw new FrameworkOperationException(
                        "Audio.Play.Concurrency",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Audio,
                            FrameworkErrorCode.AudioPlaybackFailed,
                            $"音频并发已满，且不存在可由优先级 {request.Priority} 淘汰的声音。"));
                }

                evictionCount++;
                await StopRecordAsync(victim, victim.FadeOutSeconds, token);
                token.ThrowIfCancellationRequested();
            }

            if (pooledSources.Count > 0)
            {
                return pooledSources.Pop();
            }

            if (createdSourceCount >= options.MaximumVoices)
            {
                throw new FrameworkOperationException(
                    "Audio.Play.Pool",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Audio,
                        FrameworkErrorCode.AudioPlaybackFailed,
                        "AudioSource 池已达全局上限，暂时没有可复用声部。"));
            }

            return CreateSource();
        }

        private PlaybackRecord FindEvictionCandidate(
            AudioPlayRequest request,
            bool constrainToBus,
            bool constrainToClip)
        {
            PlaybackRecord selected = null;
            foreach (PlaybackRecord candidate in playbacks.Values)
            {
                if (candidate.IsStopping
                    || (constrainToBus && candidate.Bus != request.Bus)
                    || (constrainToClip && !candidate.ClipId.Equals(request.ClipId)))
                {
                    continue;
                }

                if (selected == null
                    || candidate.Priority < selected.Priority
                    || (candidate.Priority == selected.Priority
                        && candidate.Sequence < selected.Sequence))
                {
                    selected = candidate;
                }
            }

            return selected;
        }

        private int CountBusPlaybacks(AudioBus bus)
        {
            var count = 0;
            foreach (PlaybackRecord record in playbacks.Values)
            {
                if (record.Bus == bus)
                {
                    count++;
                }
            }

            return count;
        }

        private int CountClipPlaybacks(AssetId clipId)
        {
            var count = 0;
            foreach (PlaybackRecord record in playbacks.Values)
            {
                if (record.ClipId.Equals(clipId))
                {
                    count++;
                }
            }

            return count;
        }

        private AudioSource CreateSource()
        {
            if (host == null || createdSourceCount >= options.MaximumVoices)
            {
                throw new InvalidOperationException("AudioSource 池无法继续创建声部。");
            }

            var sourceObject = new GameObject($"PooledAudioSource_{createdSourceCount + 1:D2}");
            sourceObject.transform.SetParent(host.transform, false);
            var source = sourceObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            sourceObject.SetActive(false);
            createdSourceCount++;
            return source;
        }

        private void ConfigureSource(PlaybackRecord record)
        {
            AudioSource source = record.Source;
            source.gameObject.SetActive(true);
            source.playOnAwake = false;
            source.loop = record.Loop;
            source.clip = record.Lease.Asset;
            source.volume = record.FadeInSeconds > 0f ? 0f : record.RequestVolume;
            source.pitch = 1f;
            source.panStereo = 0f;
            source.mute = false;
            mixerRuntime.Route(source, record.Bus);
        }

        private async UniTask FadeInAsync(PlaybackRecord record)
        {
            try
            {
                await FadeSourceAsync(
                    record.Source,
                    0f,
                    record.RequestVolume,
                    record.FadeInSeconds,
                    record.PlaybackCancellation.Token);
            }
            catch (OperationCanceledException)
            {
                // 停止、淘汰或服务关闭会接管后续音量与释放流程。
            }
        }

        private async UniTask CleanupAfterPlaybackAsync(PlaybackRecord record)
        {
            try
            {
                double totalSeconds = Math.Max(0.01d, record.Lease.Asset.length);
                double fadeSeconds = Math.Min(totalSeconds, record.FadeOutSeconds);
                double waitSeconds = Math.Max(0d, totalSeconds - fadeSeconds);
                if (waitSeconds > 0d)
                {
                    await UniTask.Delay(
                        TimeSpan.FromSeconds(waitSeconds),
                        DelayType.Realtime,
                        PlayerLoopTiming.Update,
                        record.PlaybackCancellation.Token);
                }

                if (!record.PlaybackCancellation.IsCancellationRequested)
                {
                    await StopRecordAsync(
                        record,
                        (float)fadeSeconds,
                        lifetimeCancellation.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // 显式停止、淘汰或关闭会统一释放该播放记录。
            }
        }

        private async UniTask StopRecordAsync(
            PlaybackRecord record,
            float fadeOutSeconds,
            CancellationToken token)
        {
            if (record == null || record.Released || record.IsStopping)
            {
                return;
            }

            record.IsStopping = true;
            record.PlaybackCancellation.Cancel();
            try
            {
                if (record.Source != null && fadeOutSeconds > 0f)
                {
                    await FadeSourceAsync(
                        record.Source,
                        record.Source.volume,
                        0f,
                        fadeOutSeconds,
                        token);
                }
            }
            catch (OperationCanceledException)
            {
                // 无论淡出是否被服务关闭取消，都必须在 finally 中释放租约和声部。
            }
            finally
            {
                ReleaseRecord(record, true);
            }
        }

        private static async UniTask FadeSourceAsync(
            AudioSource source,
            float from,
            float to,
            float durationSeconds,
            CancellationToken token)
        {
            if (source == null)
            {
                return;
            }

            if (durationSeconds <= 0f)
            {
                source.volume = to;
                return;
            }

            float elapsed = 0f;
            source.volume = from;
            while (elapsed < durationSeconds)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                elapsed = Mathf.Min(
                    durationSeconds,
                    elapsed + Mathf.Max(0f, Time.unscaledDeltaTime));
                if (source != null)
                {
                    source.volume = Mathf.Lerp(from, to, elapsed / durationSeconds);
                }
            }
        }

        private void ReleaseRecord(PlaybackRecord record, bool returnToPool)
        {
            if (record == null || record.Released)
            {
                return;
            }

            record.Released = true;
            if (playbacks.TryGetValue(record.Handle.Value, out PlaybackRecord active)
                && ReferenceEquals(active, record))
            {
                playbacks.Remove(record.Handle.Value);
            }

            record.PlaybackCancellation.Cancel();
            record.PlaybackCancellation.Dispose();
            if (record.Source != null)
            {
                ResetSource(record.Source);
                if (returnToPool && host != null)
                {
                    pooledSources.Push(record.Source);
                }
            }

            record.Lease.Dispose();
        }

        private void ReturnUnclaimedSource(AudioSource source)
        {
            if (source == null || host == null)
            {
                return;
            }

            ResetSource(source);
            pooledSources.Push(source);
        }

        private static void ResetSource(AudioSource source)
        {
            source.Stop();
            source.clip = null;
            source.outputAudioMixerGroup = null;
            source.loop = false;
            source.volume = 1f;
            source.pitch = 1f;
            source.panStereo = 0f;
            source.mute = false;
            source.gameObject.SetActive(false);
        }

        private void LoadPersistedVolumes()
        {
            var repaired = false;
            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                float volume = 1f;
                if (volumeStore.TryGetVolume(bus, out float stored))
                {
                    if (IsValidLinearVolume(stored))
                    {
                        volume = stored;
                    }
                    else
                    {
                        repaired = true;
                        volumeStore.SetVolume(bus, volume);
                        log.Warning(
                            "Audio",
                            "LoadVolume",
                            $"检测到无效持久化音量，已恢复默认值：{bus}={stored}。");
                    }
                }

                busVolumes[bus] = volume;
                mixerRuntime.SetVolume(bus, volume);
            }

            if (repaired)
            {
                volumeStore.Save();
            }
        }

        private void CleanupFailedInitialization()
        {
            if (host != null)
            {
                DestroyObject(host);
                host = null;
            }

            pooledSources.Clear();
            createdSourceCount = 0;
            lifetimeCancellation?.Cancel();
            lifetimeCancellation?.Dispose();
            lifetimeCancellation = null;
            mixerLease?.Dispose();
            mixerLease = null;
            mixerRuntime = injectedMixerRuntime;
            IsInitialized = false;
        }

        private void EnsureInitialized(string operation)
        {
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "音频服务尚未初始化。"));
            }
        }

        private static void ValidateBus(AudioBus bus)
        {
            if (!Enum.IsDefined(typeof(AudioBus), bus))
            {
                throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }
        }

        private static void ValidateLinearVolume(float volume, string argumentName)
        {
            if (!IsValidLinearVolume(volume))
            {
                throw new ArgumentOutOfRangeException(argumentName, volume, "音量必须位于 0 到 1。");
            }
        }

        private static bool IsValidLinearVolume(float volume) =>
            !float.IsNaN(volume)
            && !float.IsInfinity(volume)
            && volume >= 0f
            && volume <= 1f;

        private static void DestroyObject(UnityEngine.Object target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(target);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private sealed class PlaybackRecord
        {
            public PlaybackRecord(
                AudioPlaybackHandle handle,
                AudioSource source,
                AssetLease<AudioClip> lease,
                AudioPlayRequest request,
                long sequence,
                CancellationTokenSource playbackCancellation)
            {
                Handle = handle;
                Source = source != null ? source : throw new ArgumentNullException(nameof(source));
                Lease = lease ?? throw new ArgumentNullException(nameof(lease));
                ClipId = request.ClipId;
                Bus = request.Bus;
                RequestVolume = request.Volume;
                Loop = request.Loop;
                Priority = request.Priority;
                FadeInSeconds = request.FadeInSeconds;
                FadeOutSeconds = request.FadeOutSeconds;
                Sequence = sequence;
                PlaybackCancellation = playbackCancellation
                    ?? throw new ArgumentNullException(nameof(playbackCancellation));
            }

            public AudioPlaybackHandle Handle { get; }

            public AudioSource Source { get; }

            public AssetLease<AudioClip> Lease { get; }

            public AssetId ClipId { get; }

            public AudioBus Bus { get; }

            public float RequestVolume { get; }

            public bool Loop { get; }

            public int Priority { get; }

            public float FadeInSeconds { get; }

            public float FadeOutSeconds { get; }

            public long Sequence { get; }

            public CancellationTokenSource PlaybackCancellation { get; }

            public bool IsStopping { get; set; }

            public bool Released { get; set; }
        }
    }
}
