using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TGF.Game.Presentation.Effects
{
    /// <summary>
    /// 零插件依赖的逐帧表现 Tween 实现，所有运行实例均按 owner 可取消和释放。
    /// </summary>
    public sealed class BuiltInPresentationTweenService : IPresentationTweenService
    {
        private readonly Dictionary<object, CancellationTokenSource> operations =
            new Dictionary<object, CancellationTokenSource>();
        private bool disposed;

        public async UniTask TweenFloatAsync(
            object owner,
            float from,
            float to,
            float durationSeconds,
            PresentationEase ease,
            Action<float> apply,
            CancellationToken token)
        {
            ThrowIfDisposed();
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            if (apply == null)
            {
                throw new ArgumentNullException(nameof(apply));
            }

            token.ThrowIfCancellationRequested();
            Cancel(owner);

            var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
            operations.Add(owner, linked);
            try
            {
                if (durationSeconds <= 0f)
                {
                    apply(to);
                    return;
                }

                float elapsed = 0f;
                apply(from);
                while (elapsed < durationSeconds)
                {
                    await UniTask.Yield(PlayerLoopTiming.Update, linked.Token);
                    elapsed = Mathf.Min(durationSeconds, elapsed + Mathf.Max(0f, Time.unscaledDeltaTime));
                    float normalized = elapsed / durationSeconds;
                    apply(Mathf.LerpUnclamped(from, to, Evaluate(normalized, ease)));
                }

                apply(to);
            }
            finally
            {
                if (operations.TryGetValue(owner, out CancellationTokenSource active)
                    && ReferenceEquals(active, linked))
                {
                    operations.Remove(owner);
                }

                linked.Dispose();
            }
        }

        public void Cancel(object owner)
        {
            if (owner == null || !operations.TryGetValue(owner, out CancellationTokenSource source))
            {
                return;
            }

            operations.Remove(owner);
            source.Cancel();
        }

        public void Release(object owner)
        {
            Cancel(owner);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            foreach (CancellationTokenSource source in operations.Values)
            {
                source.Cancel();
                source.Dispose();
            }

            operations.Clear();
        }

        private static float Evaluate(float value, PresentationEase ease)
        {
            value = Mathf.Clamp01(value);
            switch (ease)
            {
                case PresentationEase.Linear:
                    return value;
                case PresentationEase.EaseOutCubic:
                {
                    float inverse = 1f - value;
                    return 1f - inverse * inverse * inverse;
                }
                case PresentationEase.EaseInCubic:
                    return value * value * value;
                case PresentationEase.EaseInOutCubic:
                    return value < 0.5f
                        ? 4f * value * value * value
                        : 1f - Mathf.Pow(-2f * value + 2f, 3f) * 0.5f;
                default:
                    throw new ArgumentOutOfRangeException(nameof(ease), ease, "未知表现缓动类型。");
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(BuiltInPresentationTweenService));
            }
        }
    }

    /// <summary>
    /// 默认面板淡入缩放过渡，复用统一 owner 取消语义。
    /// </summary>
    public sealed class BuiltInViewTransitionService : IViewTransitionService
    {
        private readonly IPresentationTweenService tweenService;
        private readonly float openDuration;
        private readonly float closeDuration;

        public BuiltInViewTransitionService(
            IPresentationTweenService tweenService,
            float openDuration = 0.16f,
            float closeDuration = 0.12f)
        {
            this.tweenService = tweenService ?? throw new ArgumentNullException(nameof(tweenService));
            this.openDuration = Mathf.Max(0f, openDuration);
            this.closeDuration = Mathf.Max(0f, closeDuration);
        }

        public UniTask PlayOpenAsync(RectTransform root, CancellationToken token)
        {
            return PlayAsync(root, 1f, Vector3.one, openDuration, PresentationEase.EaseOutCubic, token);
        }

        public UniTask PlayCloseAsync(RectTransform root, CancellationToken token)
        {
            return PlayAsync(
                root,
                0f,
                new Vector3(0.96f, 0.96f, 1f),
                closeDuration,
                PresentationEase.EaseInCubic,
                token);
        }

        public void Cancel(RectTransform root)
        {
            if (root != null)
            {
                tweenService.Cancel(root);
            }
        }

        public void Release(RectTransform root)
        {
            if (root != null)
            {
                tweenService.Release(root);
            }
        }

        private UniTask PlayAsync(
            RectTransform root,
            float targetAlpha,
            Vector3 targetScale,
            float duration,
            PresentationEase ease,
            CancellationToken token)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            CanvasGroup canvasGroup = root.GetComponent<CanvasGroup>();
            if (canvasGroup == null)
            {
                canvasGroup = root.gameObject.AddComponent<CanvasGroup>();
            }

            float startAlpha = canvasGroup.alpha;
            Vector3 startScale = root.localScale;
            return tweenService.TweenFloatAsync(
                root,
                0f,
                1f,
                duration,
                ease,
                value =>
                {
                    if (root == null || canvasGroup == null)
                    {
                        return;
                    }

                    canvasGroup.alpha = Mathf.LerpUnclamped(startAlpha, targetAlpha, value);
                    root.localScale = Vector3.LerpUnclamped(startScale, targetScale, value);
                },
                token);
        }
    }
}
