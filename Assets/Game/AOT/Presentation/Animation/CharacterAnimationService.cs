using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TGF.Game.Presentation.Animation
{
    public sealed class CharacterAnimationService : ICharacterAnimationService
    {
        private readonly Dictionary<AnimationActorId, CharacterAnimationView> actors =
            new Dictionary<AnimationActorId, CharacterAnimationView>();
        private bool disposed;

        public void Register(CharacterAnimationView view)
        {
            ThrowIfDisposed();
            if (view == null)
            {
                throw new ArgumentNullException(nameof(view));
            }

            if (!view.ActorId.IsValid)
            {
                throw new InvalidOperationException("动画 View 缺少稳定角色标识。");
            }

            if (actors.ContainsKey(view.ActorId))
            {
                throw new InvalidOperationException($"动画角色已注册：{view.ActorId}。");
            }

            actors.Add(view.ActorId, view);
        }

        public bool Unregister(AnimationActorId actor)
        {
            ThrowIfDisposed();
            if (!actors.TryGetValue(actor, out CharacterAnimationView view))
            {
                return false;
            }

            view.Recycle();
            return actors.Remove(actor);
        }

        public void Acquire(AnimationActorId actor, bool resetAnimator) =>
            RequireActor(actor).Acquire(resetAnimator);

        public void Recycle(AnimationActorId actor) => RequireActor(actor).Recycle();

        public void SetFloat(AnimationActorId actor, AnimationParameterId parameter, float value) =>
            RequireActor(actor).SetFloat(parameter, value);

        public void SetBool(AnimationActorId actor, AnimationParameterId parameter, bool value) =>
            RequireActor(actor).SetBool(parameter, value);

        public void SetTrigger(AnimationActorId actor, AnimationParameterId parameter) =>
            RequireActor(actor).SetTrigger(parameter);

        public UniTask PlayAsync(AnimationPlayIntent intent, CancellationToken token) =>
            RequireActor(intent.Actor).PlayAsync(intent, token);

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            foreach (CharacterAnimationView view in actors.Values)
            {
                if (view != null)
                {
                    view.Recycle();
                }
            }

            actors.Clear();
        }

        private CharacterAnimationView RequireActor(AnimationActorId actor)
        {
            ThrowIfDisposed();
            if (!actors.TryGetValue(actor, out CharacterAnimationView view) || view == null)
            {
                throw new KeyNotFoundException($"动画角色未注册：{actor}。");
            }

            return view;
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(CharacterAnimationService));
            }
        }
    }
}
