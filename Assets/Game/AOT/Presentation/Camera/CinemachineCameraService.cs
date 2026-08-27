using System;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace TGF.Game.Presentation.Camera
{
    /// <summary>
    /// 把稳定摄像机意图映射到 Cinemachine 3.1.7，不向业务接口泄漏具体组件。
    /// </summary>
    public sealed class CinemachineCameraService : ICameraService
    {
        private readonly CinemachineBrain brain;
        private readonly Dictionary<CameraRigId, RigRecord> rigs =
            new Dictionary<CameraRigId, RigRecord>();
        private readonly Dictionary<CameraTargetId, Transform> targets =
            new Dictionary<CameraTargetId, Transform>();
        private readonly Dictionary<CameraBoundaryId, Collider2D> boundaries =
            new Dictionary<CameraBoundaryId, Collider2D>();
        private bool disposed;

        public CinemachineCameraService(CinemachineBrain brain)
        {
            this.brain = brain != null ? brain : throw new ArgumentNullException(nameof(brain));
        }

        public void RegisterRig(
            CameraRigId id,
            CinemachineCamera camera,
            CinemachineImpulseSource impulse,
            CinemachineConfiner2D confiner)
        {
            ThrowIfDisposed();
            RequireValid(id.IsValid, nameof(id), "摄像机标识不能为空。");
            if (camera == null)
            {
                throw new ArgumentNullException(nameof(camera));
            }

            if (rigs.ContainsKey(id))
            {
                throw new InvalidOperationException($"摄像机已注册：{id}。");
            }

            rigs.Add(id, new RigRecord(camera, impulse, confiner));
        }

        public bool UnregisterRig(CameraRigId id)
        {
            ThrowIfDisposed();
            return rigs.Remove(id);
        }

        public void RegisterTarget(CameraTargetId id, Transform target)
        {
            ThrowIfDisposed();
            RequireValid(id.IsValid, nameof(id), "摄像机目标标识不能为空。");
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (targets.ContainsKey(id))
            {
                throw new InvalidOperationException($"摄像机目标已注册：{id}。");
            }

            targets.Add(id, target);
        }

        public bool UnregisterTarget(CameraTargetId id)
        {
            ThrowIfDisposed();
            return targets.Remove(id);
        }

        public void RegisterBoundary(CameraBoundaryId id, Collider2D boundary)
        {
            ThrowIfDisposed();
            RequireValid(id.IsValid, nameof(id), "摄像机边界标识不能为空。");
            if (boundary == null)
            {
                throw new ArgumentNullException(nameof(boundary));
            }

            if (boundaries.ContainsKey(id))
            {
                throw new InvalidOperationException($"摄像机边界已注册：{id}。");
            }

            boundaries.Add(id, boundary);
        }

        public bool UnregisterBoundary(CameraBoundaryId id)
        {
            ThrowIfDisposed();
            return boundaries.Remove(id);
        }

        public void ApplyFollow(CameraFollowIntent intent)
        {
            RigRecord rig = RequireRig(intent.Rig);
            rig.Camera.Follow = RequireTarget(intent.FollowTarget);
            rig.Camera.LookAt = intent.LookAtTarget.IsValid
                ? RequireTarget(intent.LookAtTarget)
                : null;
        }

        public void SetPriority(CameraRigId rig, int priority)
        {
            RequireRig(rig).Camera.Priority = priority;
        }

        public void SetBlend(CameraBlendStyle style, float durationSeconds)
        {
            ThrowIfDisposed();
            if (durationSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(durationSeconds));
            }

            brain.DefaultBlend = new CinemachineBlendDefinition(MapBlend(style), durationSeconds);
        }

        public void Shake(CameraShakeIntent intent)
        {
            RigRecord rig = RequireRig(intent.Rig);
            if (rig.Impulse == null)
            {
                throw new InvalidOperationException($"摄像机 {intent.Rig} 未配置 Impulse Source。");
            }

            if (intent.Amplitude < 0f || intent.DurationSeconds < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(intent), "震屏幅度和时长不能为负数。");
            }

            Vector2 direction = new Vector2(intent.X, intent.Y);
            if (direction.sqrMagnitude <= Mathf.Epsilon)
            {
                direction = Vector2.down;
            }
            else
            {
                direction.Normalize();
            }

            if (rig.Impulse.ImpulseDefinition != null)
            {
                rig.Impulse.ImpulseDefinition.ImpulseDuration = intent.DurationSeconds;
            }

            rig.Impulse.GenerateImpulseWithVelocity(
                new Vector3(direction.x, direction.y, 0f) * intent.Amplitude);
        }

        public void SetBoundary(CameraRigId rig, CameraBoundaryId boundary)
        {
            RigRecord record = RequireRig(rig);
            if (record.Confiner == null)
            {
                throw new InvalidOperationException($"摄像机 {rig} 未配置 CinemachineConfiner2D。");
            }

            if (!boundaries.TryGetValue(boundary, out Collider2D collider) || collider == null)
            {
                throw new KeyNotFoundException($"摄像机边界未注册：{boundary}。");
            }

            record.Confiner.BoundingShape2D = collider;
            record.Confiner.InvalidateBoundingShapeCache();
        }

        public void ClearBoundary(CameraRigId rig)
        {
            RigRecord record = RequireRig(rig);
            if (record.Confiner == null)
            {
                return;
            }

            record.Confiner.BoundingShape2D = null;
            record.Confiner.InvalidateBoundingShapeCache();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            rigs.Clear();
            targets.Clear();
            boundaries.Clear();
        }

        private RigRecord RequireRig(CameraRigId id)
        {
            ThrowIfDisposed();
            if (!rigs.TryGetValue(id, out RigRecord record) || record.Camera == null)
            {
                throw new KeyNotFoundException($"摄像机未注册：{id}。");
            }

            return record;
        }

        private Transform RequireTarget(CameraTargetId id)
        {
            if (!targets.TryGetValue(id, out Transform target) || target == null)
            {
                throw new KeyNotFoundException($"摄像机目标未注册：{id}。");
            }

            return target;
        }

        private static CinemachineBlendDefinition.Styles MapBlend(CameraBlendStyle style)
        {
            switch (style)
            {
                case CameraBlendStyle.Cut:
                    return CinemachineBlendDefinition.Styles.Cut;
                case CameraBlendStyle.EaseInOut:
                    return CinemachineBlendDefinition.Styles.EaseInOut;
                case CameraBlendStyle.EaseIn:
                    return CinemachineBlendDefinition.Styles.EaseIn;
                case CameraBlendStyle.EaseOut:
                    return CinemachineBlendDefinition.Styles.EaseOut;
                case CameraBlendStyle.Linear:
                    return CinemachineBlendDefinition.Styles.Linear;
                default:
                    throw new ArgumentOutOfRangeException(nameof(style), style, "未知摄像机 Blend 类型。");
            }
        }

        private static void RequireValid(bool valid, string parameterName, string message)
        {
            if (!valid)
            {
                throw new ArgumentException(message, parameterName);
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(CinemachineCameraService));
            }
        }

        private sealed class RigRecord
        {
            public RigRecord(
                CinemachineCamera camera,
                CinemachineImpulseSource impulse,
                CinemachineConfiner2D confiner)
            {
                Camera = camera;
                Impulse = impulse;
                Confiner = confiner;
            }

            public CinemachineCamera Camera { get; }

            public CinemachineImpulseSource Impulse { get; }

            public CinemachineConfiner2D Confiner { get; }
        }
    }
}
