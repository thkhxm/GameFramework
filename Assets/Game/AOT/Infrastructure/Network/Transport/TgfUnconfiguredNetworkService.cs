using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// 明确表示项目允许离线启动但没有配置 TGF 端点；所有连接尝试都会返回可分类失败。
    /// </summary>
    public sealed class TgfUnconfiguredNetworkService : INetworkService
    {
        private readonly string diagnostic;
        private readonly ILogService logService;

        public TgfUnconfiguredNetworkService(string diagnostic, ILogService logService)
        {
            this.diagnostic = string.IsNullOrWhiteSpace(diagnostic)
                ? "TGF 服务端点未配置。"
                : diagnostic;
            this.logService = logService ?? throw new ArgumentNullException(nameof(logService));
        }

        public bool IsConfigured => false;

        public NetworkConnectionState State { get; private set; } = NetworkConnectionState.Disabled;

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            State = NetworkConnectionState.Disabled;
            logService.Warning("Network.TGF", "Initialize.Disabled", diagnostic);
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
                    "TGF 网络服务尚未初始化。");
            }

            throw CreateFailure(
                FrameworkErrorCategory.Network,
                FrameworkErrorCode.NetworkNotConfigured,
                diagnostic);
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
            IsInitialized = false;
            State = NetworkConnectionState.Disabled;
            return UniTask.CompletedTask;
        }

        private static FrameworkOperationException CreateFailure(
            FrameworkErrorCategory category,
            FrameworkErrorCode code,
            string message)
        {
            return new FrameworkOperationException(
                "Network.TGF.Connect",
                new FrameworkFailure(category, code, message));
        }
    }
}
