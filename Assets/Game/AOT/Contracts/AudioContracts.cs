using System;

namespace TGF.Game.Contracts
{
    public enum AudioBus
    {
        Music = 0,
        Sfx = 1,
        Voice = 2,
        UI = 3,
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
        public AudioPlayRequest(AssetId clipId, AudioBus bus, float volume, bool loop)
        {
            if (volume < 0f || volume > 1f)
            {
                throw new ArgumentOutOfRangeException(nameof(volume));
            }

            ClipId = clipId;
            Bus = bus;
            Volume = volume;
            Loop = loop;
        }

        public AssetId ClipId { get; }

        public AudioBus Bus { get; }

        public float Volume { get; }

        public bool Loop { get; }
    }
}
