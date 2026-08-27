using System;
using TGF.Game.Contracts;

namespace TGF.Game.Audio
{
    /// <summary>
    /// 运行时与编辑器生成器共享的 AudioMixer 固定契约。
    /// </summary>
    public static class FrameworkAudioMixerContract
    {
        public const string MixerAssetAddress = "content:Audio/FrameworkAudioMixer";
        public const string MasterGroupName = "Master";
        public const string MusicGroupName = "Music";
        public const string SfxGroupName = "SFX";
        public const string VoiceGroupName = "Voice";
        public const string UiGroupName = "UI";
        public const string MasterVolumeParameter = "MasterVolume";
        public const string MusicVolumeParameter = "MusicVolume";
        public const string SfxVolumeParameter = "SFXVolume";
        public const string VoiceVolumeParameter = "VoiceVolume";
        public const string UiVolumeParameter = "UIVolume";

        public static string GetGroupName(AudioBus bus)
        {
            switch (bus)
            {
                case AudioBus.Master:
                    return MasterGroupName;
                case AudioBus.Music:
                    return MusicGroupName;
                case AudioBus.Sfx:
                    return SfxGroupName;
                case AudioBus.Voice:
                    return VoiceGroupName;
                case AudioBus.UI:
                    return UiGroupName;
                default:
                    throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }
        }

        public static string GetVolumeParameter(AudioBus bus)
        {
            switch (bus)
            {
                case AudioBus.Master:
                    return MasterVolumeParameter;
                case AudioBus.Music:
                    return MusicVolumeParameter;
                case AudioBus.Sfx:
                    return SfxVolumeParameter;
                case AudioBus.Voice:
                    return VoiceVolumeParameter;
                case AudioBus.UI:
                    return UiVolumeParameter;
                default:
                    throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }
        }
    }
}
