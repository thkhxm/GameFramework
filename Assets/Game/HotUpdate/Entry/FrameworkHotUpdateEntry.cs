using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.ConfigGenerated;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.HotUpdate.Entry
{
    /// <summary>
    /// 框架热更新组合根。具体产品通过同一 HotUpdate 程序集中的 partial 扩展装配业务模块。
    /// </summary>
    public sealed partial class FrameworkHotUpdateEntry :
        IHotUpdateEntry,
        IHotUpdatePresentationBinder,
        IHotUpdateConfigRefreshProbe
    {
        private IGameContext context;
        private IHotUpdateProductModule productModule;
        private bool entered;
        private bool presentationBound;

        public static string GetCodeBehaviorVersion() => "hotupdate-framework-entry-v3";

        public bool IsPresentationBound => presentationBound;

        public async UniTask InitializeAsync(IGameContext gameContext, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (context != null)
            {
                throw new InvalidOperationException("热更新入口已初始化。");
            }

            context = gameContext ?? throw new ArgumentNullException(nameof(gameContext));
            IHotUpdateProductModule configured = null;
            ConfigureProductModule(ref configured);
            productModule = configured ?? EmptyHotUpdateProductModule.Instance;
            try
            {
                await productModule.InitializeAsync(context, token);
                context.Log.Information(
                    "HotUpdate",
                    "Initialize",
                    "[HOTUPDATE_ENTRY_READY] 热更新组合根及产品模块已初始化。");
            }
            catch (Exception exception)
            {
                await ShutdownAfterFailureAsync(exception);
                throw;
            }
        }

        public async UniTask EnterGameAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            if (entered)
            {
                throw new InvalidOperationException("热更新业务入口已进入游戏状态。");
            }

            await productModule.EnterGameAsync(token);
            entered = true;
        }

        public async UniTask BindPresentationAsync(
            IHotUpdatePresentationFacade presentation,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            if (!entered)
            {
                throw new InvalidOperationException("热更新入口尚未进入游戏状态，不能绑定表现层。");
            }

            if (presentationBound)
            {
                throw new InvalidOperationException("热更新表现层已经完成绑定。");
            }

            if (presentation == null || !presentation.IsReady)
            {
                throw new InvalidOperationException("AOT 表现层门面未就绪。");
            }

            try
            {
                await productModule.BindPresentationAsync(presentation, token);
                token.ThrowIfCancellationRequested();
                presentationBound = true;
            }
            catch (OperationCanceledException)
            {
                await productModule.UnbindPresentationAsync(CancellationToken.None);
                throw;
            }
            catch (Exception exception)
            {
                try
                {
                    await productModule.UnbindPresentationAsync(CancellationToken.None);
                }
                catch (Exception rollbackFailure)
                {
                    throw new AggregateException(exception, rollbackFailure);
                }

                throw CreateLifecycleFailure(
                    "HotUpdate.BindPresentation",
                    "热更新产品表现层绑定失败，已执行回滚。",
                    exception);
            }
        }

        public async UniTask<HotUpdateConfigCatalogSnapshot> ReadCurrentConfigCatalogAsync(
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            GameConfigCatalog current = await GameConfigCatalog.LoadAsync(context.Config, token);
            return new HotUpdateConfigCatalogSnapshot(
                current.Version.DataVersion,
                current.Items.Count,
                current.StarterLoadout.ItemId,
                current.StarterLoadout.ItemCount);
        }

        public void Tick(float deltaTime)
        {
            if (!entered)
            {
                return;
            }

            if (deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            productModule.Tick(deltaTime);
        }

        public void LateTick(float deltaTime)
        {
            if (!entered)
            {
                return;
            }

            if (deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }

            productModule.LateTick(deltaTime);
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            bool cancellationRequested = token.IsCancellationRequested;
            Exception failure = null;
            IHotUpdateProductModule module = productModule;
            if (module != null)
            {
                try
                {
                    await module.UnbindPresentationAsync(CancellationToken.None);
                }
                catch (Exception exception)
                {
                    failure = exception;
                }

                try
                {
                    await module.ShutdownAsync(CancellationToken.None);
                }
                catch (Exception exception)
                {
                    failure = failure == null
                        ? exception
                        : new AggregateException(failure, exception);
                }
            }

            productModule = null;
            context = null;
            entered = false;
            presentationBound = false;

            if (failure != null)
            {
                throw CreateLifecycleFailure(
                    "HotUpdate.Shutdown",
                    "热更新组合根关闭失败。",
                    failure);
            }

            if (cancellationRequested)
            {
                throw new OperationCanceledException(token);
            }
        }

        partial void ConfigureProductModule(ref IHotUpdateProductModule module);

        private async UniTask ShutdownAfterFailureAsync(Exception initializationFailure)
        {
            try
            {
                await ShutdownAsync(CancellationToken.None);
            }
            catch (Exception shutdownFailure)
            {
                throw new AggregateException(initializationFailure, shutdownFailure);
            }
        }

        private void EnsureInitialized()
        {
            if (context == null || productModule == null)
            {
                throw new InvalidOperationException("热更新入口尚未完成组合根初始化。");
            }
        }

        private static FrameworkOperationException CreateLifecycleFailure(
            string operation,
            string message,
            Exception inner)
        {
            return new FrameworkOperationException(
                operation,
                new FrameworkFailure(
                    FrameworkErrorCategory.Lifecycle,
                    FrameworkErrorCode.LifecycleFailure,
                    message),
                inner);
        }
    }

    internal interface IHotUpdateProductModule
    {
        UniTask InitializeAsync(IGameContext context, CancellationToken token);

        UniTask EnterGameAsync(CancellationToken token);

        UniTask BindPresentationAsync(
            IHotUpdatePresentationFacade presentation,
            CancellationToken token);

        UniTask UnbindPresentationAsync(CancellationToken token);

        void Tick(float deltaTime);

        void LateTick(float deltaTime);

        UniTask ShutdownAsync(CancellationToken token);
    }

    internal sealed class EmptyHotUpdateProductModule : IHotUpdateProductModule
    {
        public static readonly EmptyHotUpdateProductModule Instance =
            new EmptyHotUpdateProductModule();

        private EmptyHotUpdateProductModule()
        {
        }

        public UniTask InitializeAsync(IGameContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        public UniTask EnterGameAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        public UniTask BindPresentationAsync(
            IHotUpdatePresentationFacade presentation,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        public UniTask UnbindPresentationAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }

        public void Tick(float deltaTime)
        {
        }

        public void LateTick(float deltaTime)
        {
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return UniTask.CompletedTask;
        }
    }
}
