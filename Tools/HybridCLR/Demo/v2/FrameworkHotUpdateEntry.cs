using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Foundation;

namespace TGF.Game.HotUpdate.Entry
{
    /// <summary>
    /// 同一 Player 代码热更演示的第二版入口源码；行为常量与第一版不同。
    /// </summary>
    public sealed class FrameworkHotUpdateEntry : IHotUpdateEntry
    {
        private IGameContext context;

        public static string GetCodeBehaviorVersion() => "hotupdate-code-v2";

        public UniTask InitializeAsync(IGameContext gameContext, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            context = gameContext ?? throw new ArgumentNullException(nameof(gameContext));
            context.Log.Information("HotUpdate.Demo", "Initialize", "演示热更新代码 v2 已执行。");
            return UniTask.CompletedTask;
        }

        public UniTask EnterGameAsync(CancellationToken token)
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
            context = null;
            return UniTask.CompletedTask;
        }
    }
}
