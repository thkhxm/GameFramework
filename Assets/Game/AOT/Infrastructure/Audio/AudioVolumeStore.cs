using System;
using System.Collections.Generic;
using TGF.Game.Contracts;
using UnityEngine;

namespace TGF.Game.Audio
{
    internal interface IAudioVolumeStore
    {
        bool TryGetVolume(AudioBus bus, out float volume);

        void SetVolume(AudioBus bus, float volume);

        void Save();
    }

    internal sealed class PlayerPrefsAudioVolumeStore : IAudioVolumeStore
    {
        private const string KeyPrefix = "TGF.Audio.Volume.";

        public bool TryGetVolume(AudioBus bus, out float volume)
        {
            string key = GetKey(bus);
            if (!PlayerPrefs.HasKey(key))
            {
                volume = 1f;
                return false;
            }

            volume = PlayerPrefs.GetFloat(key, 1f);
            return true;
        }

        public void SetVolume(AudioBus bus, float volume)
        {
            PlayerPrefs.SetFloat(GetKey(bus), volume);
        }

        public void Save()
        {
            PlayerPrefs.Save();
        }

        private static string GetKey(AudioBus bus)
        {
            if (!Enum.IsDefined(typeof(AudioBus), bus))
            {
                throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }

            return KeyPrefix + FrameworkAudioMixerContract.GetGroupName(bus);
        }
    }

    /// <summary>
    /// 仅供受信任测试程序集验证跨服务实例持久化，不进入生产装配。
    /// </summary>
    internal sealed class MemoryAudioVolumeStore : IAudioVolumeStore
    {
        private readonly Dictionary<AudioBus, float> volumes = new Dictionary<AudioBus, float>();

        public int SaveCount { get; private set; }

        public bool TryGetVolume(AudioBus bus, out float volume) => volumes.TryGetValue(bus, out volume);

        public void SetVolume(AudioBus bus, float volume)
        {
            volumes[bus] = volume;
        }

        public void Save()
        {
            SaveCount++;
        }
    }
}
