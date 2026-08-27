using System;
using System.Collections.Generic;
using System.Linq;
using TGF.Game.Contracts;
using UnityEngine;
using UnityEngine.Audio;

namespace TGF.Game.Audio
{
    internal interface IAudioMixerRuntime
    {
        void ValidateOrThrow();

        void Route(AudioSource source, AudioBus bus);

        void SetVolume(AudioBus bus, float linearVolume);
    }

    /// <summary>
    /// 真实 AudioMixer 运行时，只接受 Master 根与四类播放总线及各自暴露音量参数。
    /// </summary>
    internal sealed class UnityAudioMixerRuntime : IAudioMixerRuntime
    {
        private const float SilenceDecibels = -80f;

        private readonly AudioMixer mixer;
        private readonly Dictionary<AudioBus, AudioMixerGroup> groups =
            new Dictionary<AudioBus, AudioMixerGroup>();

        public UnityAudioMixerRuntime(AudioMixer mixer)
        {
            this.mixer = mixer != null ? mixer : throw new ArgumentNullException(nameof(mixer));
            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                string expectedName = FrameworkAudioMixerContract.GetGroupName(bus);
                AudioMixerGroup[] matches = mixer.FindMatchingGroups(expectedName)
                    .Where(group => group != null
                                    && string.Equals(group.name, expectedName, StringComparison.Ordinal))
                    .ToArray();
                if (matches.Length != 1)
                {
                    throw new InvalidOperationException(
                        $"AudioMixer 总线 {expectedName} 必须唯一，实际匹配 {matches.Length} 个。");
                }

                groups.Add(bus, matches[0]);
            }

            AudioMixerGroup[] allGroups = mixer.FindMatchingGroups(string.Empty)
                .Where(group => group != null)
                .ToArray();
            if (allGroups.Length != 5
                || allGroups.Distinct().Count() != 5
                || allGroups.Any(group => !groups.Values.Contains(group)))
            {
                throw new InvalidOperationException(
                    "AudioMixer 运行时只接受 Master/Music/SFX/Voice/UI 五总线，不允许额外总线。");
            }
        }

        public void ValidateOrThrow()
        {
            if (groups.Count != 5 || groups.Values.Distinct().Count() != 5)
            {
                throw new InvalidOperationException(
                    "AudioMixer 必须提供唯一的 Master/Music/SFX/Voice/UI 五总线。");
            }

            foreach (AudioBus bus in Enum.GetValues(typeof(AudioBus)))
            {
                SetVolume(bus, 1f);
            }
        }

        public void Route(AudioSource source, AudioBus bus)
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            if (!groups.TryGetValue(bus, out AudioMixerGroup group))
            {
                throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }

            source.outputAudioMixerGroup = group;
        }

        public void SetVolume(AudioBus bus, float linearVolume)
        {
            string parameter = FrameworkAudioMixerContract.GetVolumeParameter(bus);
            float decibels = LinearToDecibels(linearVolume);
            if (!mixer.SetFloat(parameter, decibels))
            {
                throw new InvalidOperationException(
                    $"AudioMixer 缺少可写暴露参数：{parameter}。");
            }
        }

        internal static float LinearToDecibels(float linearVolume)
        {
            if (float.IsNaN(linearVolume)
                || float.IsInfinity(linearVolume)
                || linearVolume < 0f
                || linearVolume > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(linearVolume));
            }

            return linearVolume <= 0.0001f
                ? SilenceDecibels
                : Mathf.Clamp(20f * Mathf.Log10(linearVolume), SilenceDecibels, 0f);
        }
    }
}
