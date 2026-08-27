using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Foundation;

namespace TGF.Game.HotUpdate.Entry
{
    /// <summary>
    /// 热更新业务的固定入口；具体玩法模块由该入口显式装配。
    /// </summary>
    public sealed class FrameworkHotUpdateEntry : IHotUpdateEntry
    {
        private IGameContext context;
        private bool entered;

        public static string GetCodeBehaviorVersion() => "hotupdate-code-v1";

        public UniTask InitializeAsync(IGameContext gameContext, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (context != null)
            {
                throw new InvalidOperationException("热更新入口已初始化。");
            }

            context = gameContext ?? throw new ArgumentNullException(nameof(gameContext));
            context.Log.Information(
                "HotUpdate",
                "Initialize",
                $"[STAGE3_HOTUPDATE_ENTRY_READY] 代码行为版本：{GetCodeBehaviorVersion()}。");
            return UniTask.CompletedTask;
        }

        public UniTask EnterGameAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized();
            entered = true;
            context.Log.Information(
                "HotUpdate",
                "EnterGame",
                "热更新业务入口已进入游戏状态。");
            return UniTask.CompletedTask;
        }

        public void Tick(float deltaTime)
        {
            if (entered && deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }
        }

        public void LateTick(float deltaTime)
        {
            if (entered && deltaTime < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(deltaTime));
            }
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            entered = false;
            context = null;
            return UniTask.CompletedTask;
        }

        private void EnsureInitialized()
        {
            if (context == null)
            {
                throw new InvalidOperationException("热更新入口尚未初始化。");
            }
        }
    }
}
