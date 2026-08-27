using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.U2D.Animation;

namespace TGF.Game.Presentation.Animation
{
    /// <summary>
    /// Animator 与 SpriteSkin 的生命周期边界，对象回池时取消所有等待并停止变形更新。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CharacterAnimationView : MonoBehaviour
    {
        [SerializeField]
        private string actorId = string.Empty;

        [SerializeField]
        private Animator animator;

        [SerializeField]
        private SpriteSkin[] spriteSkins = Array.Empty<SpriteSkin>();

        private CancellationTokenSource lifecycle;

        public AnimationActorId ActorId => new AnimationActorId(actorId);

        public Animator Animator => animator;

        public IReadOnlyList<SpriteSkin> SpriteSkins => spriteSkins;

        public bool IsAcquired { get; private set; }

        public void Configure(string stableActorId, Animator targetAnimator, SpriteSkin[] skins)
        {
            if (string.IsNullOrWhiteSpace(stableActorId))
            {
                throw new ArgumentException("动画角色标识不能为空。", nameof(stableActorId));
            }

            actorId = stableActorId;
            animator = targetAnimator != null ? targetAnimator : throw new ArgumentNullException(nameof(targetAnimator));
            spriteSkins = skins == null ? Array.Empty<SpriteSkin>() : (SpriteSkin[])skins.Clone();
        }

        public void Acquire(bool resetAnimator)
        {
            ValidateConfiguration();
            CancelLifecycle();
            lifecycle = new CancellationTokenSource();
            gameObject.SetActive(true);
            animator.enabled = true;
            if (resetAnimator)
            {
                animator.Rebind();
                animator.Update(0f);
            }

            foreach (SpriteSkin skin in spriteSkins)
            {
                if (skin != null)
                {
                    skin.alwaysUpdate = false;
                    skin.enabled = true;
                }
            }

            IsAcquired = true;
        }

        public void Recycle()
        {
            CancelLifecycle();
            if (animator != null)
            {
                animator.enabled = false;
            }

            foreach (SpriteSkin skin in spriteSkins)
            {
                if (skin != null)
                {
                    skin.enabled = false;
                }
            }

            IsAcquired = false;
            gameObject.SetActive(false);
        }

        public void SetFloat(AnimationParameterId parameter, float value)
        {
            RequireAcquired();
            animator.SetFloat(parameter.Hash, value);
        }

        public void SetBool(AnimationParameterId parameter, bool value)
        {
            RequireAcquired();
            animator.SetBool(parameter.Hash, value);
        }

        public void SetTrigger(AnimationParameterId parameter)
        {
            RequireAcquired();
            animator.SetTrigger(parameter.Hash);
        }

        public async UniTask PlayAsync(AnimationPlayIntent intent, CancellationToken token)
        {
            RequireAcquired();
            if (intent.Layer < 0 || intent.Layer >= animator.layerCount)
            {
                throw new ArgumentOutOfRangeException(nameof(intent), "动画层索引超出范围。");
            }

            if (intent.TransitionSeconds < 0f || intent.TimeoutSeconds <= 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(intent), "动画过渡不能为负数，超时必须大于 0。");
            }

            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
                       token,
                       lifecycle.Token,
                       this.GetCancellationTokenOnDestroy()))
            {
                animator.CrossFadeInFixedTime(
                    intent.State.Hash,
                    intent.TransitionSeconds,
                    intent.Layer,
                    0f);
                if (!intent.WaitForCompletion)
                {
                    return;
                }

                double deadline = Time.realtimeSinceStartupAsDouble + intent.TimeoutSeconds;
                bool entered = false;
                while (Time.realtimeSinceStartupAsDouble <= deadline)
                {
                    linked.Token.ThrowIfCancellationRequested();
                    AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(intent.Layer);
                    if (state.fullPathHash == intent.State.Hash || state.shortNameHash == intent.State.Hash)
                    {
                        entered = true;
                        if (!animator.IsInTransition(intent.Layer) && state.normalizedTime >= 1f)
                        {
                            return;
                        }
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update, linked.Token);
                }

                throw new TimeoutException(entered
                    ? $"动画状态 {intent.State.Hash} 在超时前未播放完成。"
                    : $"动画状态 {intent.State.Hash} 在超时前未进入。");
            }
        }

        private void OnDestroy()
        {
            CancelLifecycle();
        }

        private void ValidateConfiguration()
        {
            if (!ActorId.IsValid)
            {
                throw new InvalidOperationException("CharacterAnimationView 缺少稳定角色标识。");
            }

            if (animator == null)
            {
                throw new InvalidOperationException($"动画角色 {ActorId} 缺少 Animator。");
            }
        }

        private void RequireAcquired()
        {
            if (!IsAcquired || lifecycle == null)
            {
                throw new InvalidOperationException($"动画角色 {ActorId} 尚未启用或已经回池。");
            }
        }

        private void CancelLifecycle()
        {
            if (lifecycle == null)
            {
                return;
            }

            lifecycle.Cancel();
            lifecycle.Dispose();
            lifecycle = null;
        }
    }
}
