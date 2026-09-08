using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    /// <summary>
    /// SDK facade 与 adapter 共用的确定性生命周期基类。
    /// 初始化并发调用共享首个初始化任务，关闭任务不受任一等待者取消影响。
    /// </summary>
    public abstract class SdkLifecycleService : ISdkCapabilityService
    {
        private readonly object lifecycleSyncRoot = new object();
        private readonly CancellationTokenSource operationCancellation =
            new CancellationTokenSource();

        private SdkCapabilityState state = SdkCapabilityState.Created;
        private UniTaskCompletionSource initializationCompletion;
        private UniTaskCompletionSource shutdownCompletion;
        private UniTaskCompletionSource operationsDrainedCompletion;
        private CancellationTokenSource initializationCancellation;
        private CancellationToken initializationCallerToken;
        private int activeOperationCount;
        private bool isInitialized;

        public SdkCapabilityState State
        {
            get
            {
                lock (lifecycleSyncRoot)
                {
                    return state;
                }
            }
        }

        public bool IsInitialized
        {
            get
            {
                lock (lifecycleSyncRoot)
                {
                    return isInitialized;
                }
            }
        }

        public virtual bool IsAvailable => State == SdkCapabilityState.Ready;

        protected virtual SdkCapabilityState InitializedState => SdkCapabilityState.Ready;

        protected bool IsAcceptingOperations => State == SdkCapabilityState.Ready;

        /// <summary>
        /// 仅用于区分调用方取消与服务关闭；实现不得主动取消或释放该令牌来源。
        /// </summary>
        protected CancellationToken ServiceShutdownToken => operationCancellation.Token;

        public UniTask InitializeAsync(CancellationToken token)
        {
            UniTask completionTask;
            var startsInitialization = false;
            lock (lifecycleSyncRoot)
            {
                if (isInitialized)
                {
                    token.ThrowIfCancellationRequested();
                    return UniTask.CompletedTask;
                }

                switch (state)
                {
                    case SdkCapabilityState.Created:
                        state = SdkCapabilityState.Initializing;
                        initializationCompletion = new UniTaskCompletionSource();
                        initializationCallerToken = token;
                        initializationCancellation =
                            CancellationTokenSource.CreateLinkedTokenSource(token);
                        completionTask = initializationCompletion.Task;
                        startsInitialization = true;
                        break;
                    case SdkCapabilityState.Initializing:
                        completionTask = initializationCompletion.Task;
                        break;
                    case SdkCapabilityState.Faulted:
                    case SdkCapabilityState.ShuttingDown:
                    case SdkCapabilityState.Shutdown:
                        throw CreateLifecycleException(
                            "Sdk.Initialize",
                            FrameworkErrorCode.StateTransitionRejected,
                            $"SDK 能力当前状态 {state} 不允许重新初始化。");
                    default:
                        throw CreateLifecycleException(
                            "Sdk.Initialize",
                            FrameworkErrorCode.StateTransitionRejected,
                            $"SDK 能力当前状态 {state} 不允许初始化。");
                }
            }

            if (startsInitialization)
            {
                CompleteInitializationAsync().Forget();
                return completionTask;
            }

            token.ThrowIfCancellationRequested();
            return completionTask.AttachExternalCancellation(token);
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            UniTask completionTask;
            UniTask initializationTask = default;
            UniTask operationsDrainedTask;
            CancellationTokenSource initializationToCancel = null;
            var hasInitializationTask = false;
            var startsShutdown = false;

            lock (lifecycleSyncRoot)
            {
                if (state == SdkCapabilityState.Shutdown)
                {
                    completionTask = shutdownCompletion == null
                        ? UniTask.CompletedTask
                        : shutdownCompletion.Task;
                    token.ThrowIfCancellationRequested();
                    return completionTask.AttachExternalCancellation(token);
                }

                if (state == SdkCapabilityState.ShuttingDown)
                {
                    completionTask = shutdownCompletion.Task;
                    token.ThrowIfCancellationRequested();
                    return completionTask.AttachExternalCancellation(token);
                }

                state = SdkCapabilityState.ShuttingDown;
                isInitialized = false;
                shutdownCompletion = new UniTaskCompletionSource();
                completionTask = shutdownCompletion.Task;
                startsShutdown = true;

                if (initializationCompletion != null)
                {
                    initializationTask = initializationCompletion.Task;
                    hasInitializationTask = true;
                }

                initializationToCancel = initializationCancellation;
                if (activeOperationCount == 0)
                {
                    operationsDrainedTask = UniTask.CompletedTask;
                }
                else
                {
                    operationsDrainedCompletion = new UniTaskCompletionSource();
                    operationsDrainedTask = operationsDrainedCompletion.Task;
                }
            }

            if (startsShutdown)
            {
                CancelWithoutThrow(initializationToCancel);
                CancelWithoutThrow(operationCancellation);
                CompleteShutdownAsync(
                    hasInitializationTask,
                    initializationTask,
                    operationsDrainedTask).Forget();
            }

            return completionTask.AttachExternalCancellation(token);
        }

        protected OperationScope BeginOperation(string operation, CancellationToken callerToken)
        {
            if (string.IsNullOrWhiteSpace(operation))
            {
                throw new ArgumentException("SDK 操作名称不能为空。", nameof(operation));
            }

            callerToken.ThrowIfCancellationRequested();
            lock (lifecycleSyncRoot)
            {
                if (state != SdkCapabilityState.Ready || !isInitialized)
                {
                    throw CreateUnavailableOperationException(operation, state);
                }

                activeOperationCount++;
                try
                {
                    var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                        callerToken,
                        operationCancellation.Token);
                    return new OperationScope(this, linkedCancellation);
                }
                catch
                {
                    activeOperationCount--;
                    throw;
                }
            }
        }

        /// <summary>
        /// Disabled 实现使用该检查来返回稳定失败，而不是把未选择能力伪装为可用。
        /// </summary>
        protected void EnsureInitializedForUnavailableResult(string operation)
        {
            lock (lifecycleSyncRoot)
            {
                if (isInitialized
                    && (state == SdkCapabilityState.Disabled
                        || state == SdkCapabilityState.Ready))
                {
                    return;
                }

                throw CreateUnavailableOperationException(operation, state);
            }
        }

        protected static FrameworkFailure CreateSdkFailure(
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkFailure(
                FrameworkErrorCategory.ThirdPartySdk,
                code,
                message);
        }

        protected static FrameworkOperationException CreateSdkOperationException(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                CreateSdkFailure(code, message));
        }

        protected abstract UniTask InitializeCoreAsync(CancellationToken token);

        /// <summary>
        /// 初始化取消或失败后回滚部分资源；实现必须幂等且不得依赖调用方 token。
        /// </summary>
        protected virtual UniTask RollbackInitializationAsync(CancellationToken token)
        {
            return UniTask.CompletedTask;
        }

        /// <summary>
        /// 最终清理实现必须幂等；基类只会传入 CancellationToken.None。
        /// </summary>
        protected abstract UniTask ShutdownCoreAsync(CancellationToken token);

        private async UniTask CompleteInitializationAsync()
        {
            UniTaskCompletionSource completion;
            CancellationToken callerToken;
            CancellationToken effectiveToken;
            lock (lifecycleSyncRoot)
            {
                completion = initializationCompletion;
                callerToken = initializationCallerToken;
                effectiveToken = initializationCancellation.Token;
            }

            try
            {
                await InitializeCoreAsync(effectiveToken);
                effectiveToken.ThrowIfCancellationRequested();

                var interruptedByShutdown = false;
                lock (lifecycleSyncRoot)
                {
                    if (state == SdkCapabilityState.Initializing)
                    {
                        state = InitializedState;
                        isInitialized = true;
                    }
                    else
                    {
                        interruptedByShutdown = true;
                    }
                }

                if (interruptedByShutdown)
                {
                    await RollbackIgnoringFailureAsync();
                    completion.TrySetException(CreateSdkOperationException(
                        "Sdk.Initialize",
                        FrameworkErrorCode.SdkCapabilityUnavailable,
                        "SDK 能力初始化已被关闭流程中止。"));
                }
                else
                {
                    completion.TrySetResult();
                }
            }
            catch (OperationCanceledException)
            {
                await RollbackIgnoringFailureAsync();
                MarkInitializationFaultedUnlessShuttingDown();
                if (callerToken.IsCancellationRequested)
                {
                    completion.TrySetException(new OperationCanceledException(callerToken));
                }
                else
                {
                    completion.TrySetException(CreateSdkOperationException(
                        "Sdk.Initialize",
                        FrameworkErrorCode.SdkCapabilityUnavailable,
                        "SDK 能力初始化已被关闭流程中止。"));
                }
            }
            catch (FrameworkOperationException exception)
            {
                await RollbackIgnoringFailureAsync();
                MarkInitializationFaultedUnlessShuttingDown();
                completion.TrySetException(new FrameworkOperationException(
                    "Sdk.Initialize",
                    exception.Failure));
            }
            catch (Exception)
            {
                await RollbackIgnoringFailureAsync();
                MarkInitializationFaultedUnlessShuttingDown();
                completion.TrySetException(CreateSdkOperationException(
                    "Sdk.Initialize",
                    FrameworkErrorCode.SdkProviderInitializationFailed,
                    "SDK provider 初始化失败。"));
            }
            finally
            {
                CancellationTokenSource cancellation;
                lock (lifecycleSyncRoot)
                {
                    cancellation = initializationCancellation;
                    initializationCancellation = null;
                }

                cancellation?.Dispose();
            }
        }

        private async UniTask CompleteShutdownAsync(
            bool hasInitializationTask,
            UniTask initializationTask,
            UniTask operationsDrainedTask)
        {
            if (hasInitializationTask)
            {
                try
                {
                    await initializationTask;
                }
                catch
                {
                    // 初始化结果已由原调用方观察；关闭仍必须继续收口。
                }
            }

            await operationsDrainedTask;

            FrameworkOperationException shutdownFailure = null;
            try
            {
                await ShutdownCoreAsync(CancellationToken.None);
            }
            catch
            {
                shutdownFailure = CreateLifecycleException(
                    "Sdk.Shutdown",
                    FrameworkErrorCode.LifecycleFailure,
                    "SDK 能力关闭失败。");
            }
            finally
            {
                lock (lifecycleSyncRoot)
                {
                    state = SdkCapabilityState.Shutdown;
                    isInitialized = false;
                }

                operationCancellation.Dispose();
            }

            if (shutdownFailure == null)
            {
                shutdownCompletion.TrySetResult();
            }
            else
            {
                shutdownCompletion.TrySetException(shutdownFailure);
            }
        }

        private async UniTask RollbackIgnoringFailureAsync()
        {
            try
            {
                await RollbackInitializationAsync(CancellationToken.None);
            }
            catch
            {
                // 回滚失败不能覆盖调用方取消或已分类的初始化失败；最终关闭会再次清理。
            }
        }

        private void MarkInitializationFaultedUnlessShuttingDown()
        {
            lock (lifecycleSyncRoot)
            {
                isInitialized = false;
                if (state == SdkCapabilityState.Initializing)
                {
                    state = SdkCapabilityState.Faulted;
                }
            }
        }

        private void CompleteOperation(OperationScope scope)
        {
            UniTaskCompletionSource drained = null;
            lock (lifecycleSyncRoot)
            {
                if (activeOperationCount <= 0)
                {
                    return;
                }

                activeOperationCount--;
                if (activeOperationCount == 0 && operationsDrainedCompletion != null)
                {
                    drained = operationsDrainedCompletion;
                    operationsDrainedCompletion = null;
                }
            }

            drained?.TrySetResult();
        }

        private static FrameworkOperationException CreateUnavailableOperationException(
            string operation,
            SdkCapabilityState currentState)
        {
            if (currentState == SdkCapabilityState.Created
                || currentState == SdkCapabilityState.Initializing)
            {
                return CreateLifecycleException(
                    operation,
                    FrameworkErrorCode.NotInitialized,
                    "SDK 能力尚未完成初始化。");
            }

            return CreateSdkOperationException(
                operation,
                FrameworkErrorCode.SdkCapabilityUnavailable,
                $"SDK 能力当前状态 {currentState} 不可用。");
        }

        private static FrameworkOperationException CreateLifecycleException(
            string operation,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(
                    FrameworkErrorCategory.Lifecycle,
                    code,
                    message));
        }

        private static void CancelWithoutThrow(CancellationTokenSource cancellation)
        {
            if (cancellation == null)
            {
                return;
            }

            try
            {
                cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // 完成线程可能已释放令牌源，关闭状态仍由共享完成源决定。
            }
            catch (AggregateException)
            {
                // 第三方取消回调不得阻止生命周期继续关闭。
            }
        }

        protected sealed class OperationScope : IDisposable
        {
            private readonly SdkLifecycleService owner;
            private CancellationTokenSource cancellation;

            internal OperationScope(
                SdkLifecycleService owner,
                CancellationTokenSource cancellation)
            {
                this.owner = owner;
                this.cancellation = cancellation;
            }

            public CancellationToken Token => cancellation == null
                ? new CancellationToken(true)
                : cancellation.Token;

            public void Dispose()
            {
                var current = Interlocked.Exchange(ref cancellation, null);
                if (current == null)
                {
                    return;
                }

                current.Dispose();
                owner.CompleteOperation(this);
            }
        }
    }
}
