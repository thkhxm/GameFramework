using System;

namespace TGF.Game.Contracts
{
    public enum AudioBus
    {
        Master = 0,
        Music = 1,
        Sfx = 2,
        Voice = 3,
        UI = 4,
    }

    public readonly struct AudioPlaybackHandle : IEquatable<AudioPlaybackHandle>
    {
        public AudioPlaybackHandle(Guid value)
        {
            Value = value;
        }

        public Guid Value { get; }

        public bool IsValid => Value != Guid.Empty;

        public bool Equals(AudioPlaybackHandle other) => Value.Equals(other.Value);

        public override bool Equals(object obj) => obj is AudioPlaybackHandle other && Equals(other);

        public override int GetHashCode() => Value.GetHashCode();

        public override string ToString() => Value.ToString("N");
    }

    public sealed class AudioPlayRequest
    {
        public const int DefaultPriority = 128;
        public const int MinimumPriority = 0;
        public const int MaximumPriority = 255;
        public const float MaximumFadeSeconds = 30f;
        public const int NoSimultaneousInstanceLimit = 0;

        public AudioPlayRequest(AssetId clipId, AudioBus bus, float volume, bool loop)
            : this(
                clipId,
                bus,
                volume,
                loop,
                DefaultPriority,
                0f,
                0f,
                NoSimultaneousInstanceLimit)
        {
        }

        public AudioPlayRequest(
            AssetId clipId,
            AudioBus bus,
            float volume,
            bool loop,
            int priority,
            float fadeInSeconds,
            float fadeOutSeconds)
            : this(
                clipId,
                bus,
                volume,
                loop,
                priority,
                fadeInSeconds,
                fadeOutSeconds,
                NoSimultaneousInstanceLimit)
        {
        }

        public AudioPlayRequest(
            AssetId clipId,
            AudioBus bus,
            float volume,
            bool loop,
            int priority,
            float fadeInSeconds,
            float fadeOutSeconds,
            int maximumSimultaneousInstances)
        {
            if (!clipId.IsValid)
            {
                throw new ArgumentException("音频资源标识不能为空。", nameof(clipId));
            }

            if (!Enum.IsDefined(typeof(AudioBus), bus))
            {
                throw new ArgumentOutOfRangeException(nameof(bus), bus, "未知音频总线。");
            }

            if (float.IsNaN(volume) || float.IsInfinity(volume) || volume < 0f || volume > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume));
            }

            if (priority < MinimumPriority || priority > MaximumPriority)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(priority),
                    priority,
                    $"音频优先级必须位于 {MinimumPriority} 到 {MaximumPriority}。");
            }

            ValidateFade(fadeInSeconds, nameof(fadeInSeconds));
            ValidateFade(fadeOutSeconds, nameof(fadeOutSeconds));
            if (maximumSimultaneousInstances < NoSimultaneousInstanceLimit)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maximumSimultaneousInstances),
                    maximumSimultaneousInstances,
                    "同一音效实例上限不得小于零；零表示不施加独立上限。");
            }

            ClipId = clipId;
            Bus = bus;
            Volume = volume;
            Loop = loop;
            Priority = priority;
            FadeInSeconds = fadeInSeconds;
            FadeOutSeconds = fadeOutSeconds;
            MaximumSimultaneousInstances = maximumSimultaneousInstances;
        }

        public AssetId ClipId { get; }

        public AudioBus Bus { get; }

        public float Volume { get; }

        public bool Loop { get; }

        /// <summary>
        /// 数值越大越重要；并发已满时只能淘汰不高于新请求优先级的最旧声音。
        /// </summary>
        public int Priority { get; }

        public float FadeInSeconds { get; }

        public float FadeOutSeconds { get; }

        /// <summary>
        /// 同一资源允许同时存在的播放数；零表示仅受总线与全局上限约束。
        /// </summary>
        public int MaximumSimultaneousInstances { get; }

        private static void ValidateFade(float value, string argumentName)
        {
            if (float.IsNaN(value)
                || float.IsInfinity(value)
                || value < 0f
                || value > MaximumFadeSeconds)
            {
                throw new ArgumentOutOfRangeException(
                    argumentName,
                    value,
                    $"淡入淡出时长必须位于 0 到 {MaximumFadeSeconds} 秒。");
            }
        }
    }
}
