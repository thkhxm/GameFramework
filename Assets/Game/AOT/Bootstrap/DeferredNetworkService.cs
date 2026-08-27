using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// TGF 契约尚未接入时的可选网络边界，不定义或猜测任何协议内容。
    /// </summary>
    public sealed class DeferredNetworkService : INetworkService
    {
        public bool IsConfigured => false;

        public NetworkConnectionState State { get; private set; } = NetworkConnectionState.Disabled;

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            State = NetworkConnectionState.Disabled;
            return UniTask.CompletedTask;
        }

        public UniTask ConnectAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!IsInitialized)
            {
                throw CreateFailure(
                    FrameworkErrorCategory.Lifecycle,
                    FrameworkErrorCode.NotInitialized,
                    "网络服务尚未初始化。");
            }

            throw CreateFailure(
                FrameworkErrorCategory.Network,
                FrameworkErrorCode.NetworkNotConfigured,
                "网络为可选能力，当前尚未接入经 TGF 服务端确认的契约。");
        }

        public UniTask DisconnectAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            State = NetworkConnectionState.Disabled;
            return UniTask.CompletedTask;
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            State = NetworkConnectionState.Disabled;
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private static FrameworkOperationException CreateFailure(
            FrameworkErrorCategory category,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                "Network.Connect",
                new FrameworkFailure(category, code, message));
        }
    }
}
