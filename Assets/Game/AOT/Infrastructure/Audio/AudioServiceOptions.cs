using System;
using TGF.Game.Contracts;

namespace TGF.Game.Audio
{
    /// <summary>
    /// 音频池和并发上限的不可变运行参数。
    /// </summary>
    public sealed class AudioServiceOptions
    {
        public AudioServiceOptions(
            AssetId mixerAssetId,
            int initialPoolSize,
            int maximumVoices,
            int masterVoiceLimit,
            int musicVoiceLimit,
            int sfxVoiceLimit,
            int voiceVoiceLimit,
            int uiVoiceLimit)
        {
            if (!mixerAssetId.IsValid)
            {
                throw new ArgumentException("AudioMixer 资源标识不能为空。", nameof(mixerAssetId));
            }

            if (maximumVoices <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumVoices), "最大声部数量必须大于零。");
            }

            if (initialPoolSize < 0 || initialPoolSize > maximumVoices)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(initialPoolSize),
                    "初始池大小必须位于零和最大声部数量之间。");
            }

            ValidateBusLimit(masterVoiceLimit, maximumVoices, nameof(masterVoiceLimit));
            ValidateBusLimit(musicVoiceLimit, maximumVoices, nameof(musicVoiceLimit));
            ValidateBusLimit(sfxVoiceLimit, maximumVoices, nameof(sfxVoiceLimit));
            ValidateBusLimit(voiceVoiceLimit, maximumVoices, nameof(voiceVoiceLimit));
            ValidateBusLimit(uiVoiceLimit, maximumVoices, nameof(uiVoiceLimit));

            MixerAssetId = mixerAssetId;
            InitialPoolSize = initialPoolSize;
            MaximumVoices = maximumVoices;
            MasterVoiceLimit = masterVoiceLimit;
            MusicVoiceLimit = musicVoiceLimit;
            SfxVoiceLimit = sfxVoiceLimit;
            VoiceVoiceLimit = voiceVoiceLimit;
            UiVoiceLimit = uiVoiceLimit;
        }

        public AssetId MixerAssetId { get; }

        public int InitialPoolSize { get; }

        public int MaximumVoices { get; }

        public int MasterVoiceLimit { get; }

        public int MusicVoiceLimit { get; }

        public int SfxVoiceLimit { get; }

        public int VoiceVoiceLimit { get; }

        public int UiVoiceLimit { get; }

        public static AudioServiceOptions CreateDefault() =>
            new AudioServiceOptions(
                new AssetId(FrameworkAudioMixerContract.MixerAssetAddress),
                8,
                32,
                4,
                2,
                24,
                8,
                8);

        public int GetBusVoiceLimit(AudioBus bus)
        {
            switch (bus)
            {
                case AudioBus.Master:
                    return MasterVoiceLimit;
                case AudioBus.Music:
                    return MusicVoiceLimit;
                case AudioBus.Sfx:
                    return SfxVoiceLimit;
                case AudioBus.Voice:
                    return VoiceVoiceLimit;
                case AudioBus.UI:
                    return UiVoiceLimit;
                default:
                    throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }
        }

        private static void ValidateBusLimit(int value, int maximumVoices, string argumentName)
        {
            if (value <= 0 || value > maximumVoices)
            {
                throw new ArgumentOutOfRangeException(
                    argumentName,
                    value,
                    "总线声部上限必须大于零且不得超过全局上限。");
            }
        }
    }

    public readonly struct AudioServiceDiagnostics
    {
        public AudioServiceDiagnostics(
            int activePlaybackCount,
            int pooledSourceCount,
            int createdSourceCount,
            int evictionCount,
            int activeMusicCount)
        {
            ActivePlaybackCount = activePlaybackCount;
            PooledSourceCount = pooledSourceCount;
            CreatedSourceCount = createdSourceCount;
            EvictionCount = evictionCount;
            ActiveMusicCount = activeMusicCount;
        }

        public int ActivePlaybackCount { get; }

        public int PooledSourceCount { get; }

        public int CreatedSourceCount { get; }

        public int EvictionCount { get; }

        public int ActiveMusicCount { get; }
    }
}
