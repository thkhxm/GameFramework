using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TGF.Game.Presentation.Animation
{
    public readonly struct AnimationActorId : IEquatable<AnimationActorId>
    {
        public AnimationActorId(string value) => Value = value ?? string.Empty;

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(AnimationActorId other) =>
            string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is AnimationActorId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct AnimationStateId : IEquatable<AnimationStateId>
    {
        public AnimationStateId(int hash)
        {
            if (hash == 0)
            {
                throw new ArgumentException("动画状态哈希不能为 0。", nameof(hash));
            }

            Hash = hash;
        }

        public int Hash { get; }

        public bool Equals(AnimationStateId other) => Hash == other.Hash;

        public override bool Equals(object obj) => obj is AnimationStateId other && Equals(other);

        public override int GetHashCode() => Hash;
    }

    public readonly struct AnimationParameterId : IEquatable<AnimationParameterId>
    {
        public AnimationParameterId(int hash)
        {
            if (hash == 0)
            {
                throw new ArgumentException("动画参数哈希不能为 0。", nameof(hash));
            }

            Hash = hash;
        }

        public int Hash { get; }

        public bool Equals(AnimationParameterId other) => Hash == other.Hash;

        public override bool Equals(object obj) => obj is AnimationParameterId other && Equals(other);

        public override int GetHashCode() => Hash;
    }

    public readonly struct AnimationPlayIntent
    {
        public AnimationPlayIntent(
            AnimationActorId actor,
            AnimationStateId state,
            int layer,
            float transitionSeconds,
            bool waitForCompletion,
            float timeoutSeconds)
        {
            Actor = actor;
            State = state;
            Layer = layer;
            TransitionSeconds = transitionSeconds;
            WaitForCompletion = waitForCompletion;
            TimeoutSeconds = timeoutSeconds;
        }

        public AnimationActorId Actor { get; }

        public AnimationStateId State { get; }

        public int Layer { get; }

        public float TransitionSeconds { get; }

        public bool WaitForCompletion { get; }

        public float TimeoutSeconds { get; }
    }

    public interface ICharacterAnimationService : IDisposable
    {
        void Acquire(AnimationActorId actor, bool resetAnimator);

        void Recycle(AnimationActorId actor);

        void SetFloat(AnimationActorId actor, AnimationParameterId parameter, float value);

        void SetBool(AnimationActorId actor, AnimationParameterId parameter, bool value);

        void SetTrigger(AnimationActorId actor, AnimationParameterId parameter);

        UniTask PlayAsync(AnimationPlayIntent intent, CancellationToken token);
    }
}
