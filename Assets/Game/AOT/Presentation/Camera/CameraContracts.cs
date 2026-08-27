using System;

namespace TGF.Game.Presentation.Camera
{
    public readonly struct CameraRigId : IEquatable<CameraRigId>
    {
        public CameraRigId(string value) => Value = value ?? string.Empty;

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(CameraRigId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is CameraRigId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct CameraTargetId : IEquatable<CameraTargetId>
    {
        public CameraTargetId(string value) => Value = value ?? string.Empty;

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(CameraTargetId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is CameraTargetId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => Value ?? string.Empty;
    }

    public readonly struct CameraBoundaryId : IEquatable<CameraBoundaryId>
    {
        public CameraBoundaryId(string value) => Value = value ?? string.Empty;

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(CameraBoundaryId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is CameraBoundaryId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);

        public override string ToString() => Value ?? string.Empty;
    }

    public enum CameraBlendStyle
    {
        Cut = 0,
        EaseInOut = 1,
        EaseIn = 2,
        EaseOut = 3,
        Linear = 4,
    }

    public readonly struct CameraFollowIntent
    {
        public CameraFollowIntent(
            CameraRigId rig,
            CameraTargetId followTarget,
            CameraTargetId lookAtTarget)
        {
            Rig = rig;
            FollowTarget = followTarget;
            LookAtTarget = lookAtTarget;
        }

        public CameraRigId Rig { get; }

        public CameraTargetId FollowTarget { get; }

        public CameraTargetId LookAtTarget { get; }
    }

    public readonly struct CameraShakeIntent
    {
        public CameraShakeIntent(CameraRigId rig, float x, float y, float amplitude, float durationSeconds)
        {
            Rig = rig;
            X = x;
            Y = y;
            Amplitude = amplitude;
            DurationSeconds = durationSeconds;
        }

        public CameraRigId Rig { get; }

        public float X { get; }

        public float Y { get; }

        public float Amplitude { get; }

        public float DurationSeconds { get; }
    }

    public interface ICameraService : IDisposable
    {
        void ApplyFollow(CameraFollowIntent intent);

        void SetPriority(CameraRigId rig, int priority);

        void SetBlend(CameraBlendStyle style, float durationSeconds);

        void Shake(CameraShakeIntent intent);

        void SetBoundary(CameraRigId rig, CameraBoundaryId boundary);

        void ClearBoundary(CameraRigId rig);
    }
}
