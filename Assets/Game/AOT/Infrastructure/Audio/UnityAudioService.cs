using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Audio
{
    /// <summary>
    /// 使用资源租约和 AudioSource 的最小真实音频实现。
    /// </summary>
    public sealed class UnityAudioService : IAudioService
    {
        private readonly Dictionary<AudioBus, float> busVolumes = new Dictionary<AudioBus, float>();
        private readonly Dictionary<Guid, PlaybackRecord> playbacks = new Dictionary<Guid, PlaybackRecord>();
        private readonly IResourceService resources;
        private readonly ILogService log;
        private GameObject host;
        private CancellationTokenSource lifetimeCancellation;

        public UnityAudioService(IResourceService resources, ILogService log)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.log = log ?? throw new ArgumentNullException(nameof(log));

            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                busVolumes[bus] = 1f;
            }
        }

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (IsInitialized)
            {
                return UniTask.CompletedTask;
            }

            host = new GameObject("FrameworkAudioRoot");
            host.hideFlags = HideFlags.DontSave;
            UnityEngine.Object.DontDestroyOnLoad(host);
            lifetimeCancellation = new CancellationTokenSource();
            IsInitialized = true;
            return UniTask.CompletedTask;
        }

        public float GetBusVolume(AudioBus bus)
        {
            return busVolumes.TryGetValue(bus, out var volume) ? volume : 1f;
        }

        public void SetBusVolume(AudioBus bus, float volume)
        {
            if (volume < 0f || volume > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume));
            }

            busVolumes[bus] = volume;
            foreach (var record in playbacks.Values)
            {
                if (record.Bus == bus && record.Source != null)
                {
                    record.Source.volume = record.RequestVolume * volume;
                }
            }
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

            AssetLease<AudioClip> lease = null;
            try
            {
                lease = await resources.LoadAssetAsync<AudioClip>(request.ClipId, token);
                token.ThrowIfCancellationRequested();

                var playbackObject = new GameObject($"Audio_{request.Bus}_{request.ClipId}");
                playbackObject.transform.SetParent(host.transform, false);
                var source = playbackObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.loop = request.Loop;
                source.clip = lease.Asset;
                source.volume = request.Volume * GetBusVolume(request.Bus);

                var handle = new AudioPlaybackHandle(Guid.NewGuid());
                playbacks.Add(
                    handle.Value,
                    new PlaybackRecord(source, lease, request.Bus, request.Volume));
                source.Play();

                if (!request.Loop)
                {
                    CleanupAfterPlaybackAsync(
                            handle,
                            TimeSpan.FromSeconds(Math.Max(0.01d, lease.Asset.length)),
                            lifetimeCancellation.Token)
                        .ForgetLogged(log, "Audio.CleanupPlayback", "Audio");
                }

                return handle;
            }
            catch (OperationCanceledException)
            {
                lease?.Dispose();
                throw;
            }
            catch (FrameworkOperationException exception)
                when (exception.Failure.Code == FrameworkErrorCode.AssetNotFound)
            {
                lease?.Dispose();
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
                lease?.Dispose();
                throw new FrameworkOperationException(
                    "Audio.Play",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Audio,
                        FrameworkErrorCode.AudioPlaybackFailed,
                        $"音频播放失败：{request.ClipId}。"),
                    exception);
            }
        }

        public bool Stop(AudioPlaybackHandle handle)
        {
            if (!handle.IsValid || !playbacks.TryGetValue(handle.Value, out var record))
            {
                return false;
            }

            playbacks.Remove(handle.Value);
            if (record.Source != null)
            {
                record.Source.Stop();
                DestroyObject(record.Source.gameObject);
            }

            record.Lease.Dispose();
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
            var handles = new List<Guid>(playbacks.Keys);
            foreach (var id in handles)
            {
                Stop(new AudioPlaybackHandle(id));
            }

            if (host != null)
            {
                DestroyObject(host);
                host = null;
            }

            lifetimeCancellation.Dispose();
            lifetimeCancellation = null;
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private async UniTask CleanupAfterPlaybackAsync(
            AudioPlaybackHandle handle,
            TimeSpan duration,
            CancellationToken token)
        {
            try
            {
                await UniTask.Delay(
                    duration,
                    DelayType.Realtime,
                    PlayerLoopTiming.Update,
                    token);
                Stop(handle);
            }
            catch (OperationCanceledException)
            {
                // 服务关闭会统一停止播放并释放租约，取消清理任务无需记录错误。
            }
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

        private readonly struct PlaybackRecord
        {
            public PlaybackRecord(
                AudioSource source,
                IAssetLease lease,
                AudioBus bus,
                float requestVolume)
            {
                Source = source;
                Lease = lease;
                Bus = bus;
                RequestVolume = requestVolume;
            }

            public AudioSource Source { get; }

            public IAssetLease Lease { get; }

            public AudioBus Bus { get; }

            public float RequestVolume { get; }
        }
    }
}
