using System;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;

namespace TGF.Game.Foundation
{
    public interface IState<TContext>
    {
        UniTask EnterAsync(TContext context, CancellationToken token);

        void Tick(TContext context, float deltaTime);

        UniTask ExitAsync(TContext context, CancellationToken token);
    }

    /// <summary>
    /// 串行化状态切换的轻量异步状态机，不承担跨系统服务定位职责。
    /// </summary>
    public sealed class AsyncStateMachine<TContext>
    {
        private readonly TContext context;
        private readonly SemaphoreSlim transitionGate = new SemaphoreSlim(1, 1);
        private IState<TContext> current;
        private bool shuttingDown;

        public AsyncStateMachine(TContext context)
        {
            this.context = context;
        }

        public IState<TContext> Current => current;

        public async UniTask StartAsync(IState<TContext> initialState, CancellationToken token)
        {
            if (initialState == null)
            {
                throw new ArgumentNullException(nameof(initialState));
            }

            await transitionGate.WaitAsync(token);
            try
            {
                if (current != null)
                {
                    throw CreateTransitionException("StateMachine.Start", FrameworkErrorCode.AlreadyInitialized);
                }

                ThrowIfShuttingDown("StateMachine.Start");
                await initialState.EnterAsync(context, token);
                current = initialState;
            }
            finally
            {
                transitionGate.Release();
            }
        }

        public async UniTask TransitionAsync(IState<TContext> nextState, CancellationToken token)
        {
            if (nextState == null)
            {
                throw new ArgumentNullException(nameof(nextState));
            }

            await transitionGate.WaitAsync(token);
            try
            {
                ThrowIfShuttingDown("StateMachine.Transition");
                var previous = current;
                if (ReferenceEquals(previous, nextState))
                {
                    return;
                }

                if (previous != null)
                {
                    await previous.ExitAsync(context, token);
                    current = null;
                }

                await nextState.EnterAsync(context, token);
                current = nextState;
            }
            finally
            {
                transitionGate.Release();
            }
        }

        public void Tick(float deltaTime)
        {
            if (deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            current?.Tick(context, deltaTime);
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            await transitionGate.WaitAsync(token);
            try
            {
                if (shuttingDown)
                {
                    return;
                }

                shuttingDown = true;
                if (current != null)
                {
                    await current.ExitAsync(context, token);
                    current = null;
                }
            }
            finally
            {
                transitionGate.Release();
            }
        }

        private void ThrowIfShuttingDown(string operation)
        {
            if (shuttingDown)
            {
                throw CreateTransitionException(operation, FrameworkErrorCode.StateTransitionRejected);
            }
        }

        private static FrameworkOperationException CreateTransitionException(
            string operation,
            FrameworkErrorCode code)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(
                    FrameworkErrorCategory.Lifecycle,
                    code,
                    "当前生命周期不允许执行该状态切换。"));
        }
    }
}
