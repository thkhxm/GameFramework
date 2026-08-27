using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Google.Protobuf;
using TGF.Game.Foundation;
using TGF.Game.Network.Contracts;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// 把阶段二稳定生命周期接口适配到阶段六 TGF 会话，不直接修改组合根。
    /// </summary>
    public sealed class TgfNetworkService : INetworkService, ITgfNetworkClient, ITgfHttpClient, IDisposable
    {
        private readonly TgfNetworkClient client;
        private readonly ITgfHttpClient httpClient;
        private bool initialized;
        private bool disposed;

        internal TgfNetworkService(TgfNetworkClient client, ITgfHttpClient httpClient)
        {
            this.client = client ?? throw new ArgumentNullException(nameof(client));
            this.httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        }

        public bool IsInitialized => initialized;

        public bool IsConfigured => true;

        public TgfNetworkSessionState SessionState => client.State;

        NetworkConnectionState INetworkService.State => MapState(client.State);

        TgfNetworkSessionState ITgfNetworkClient.State => client.State;

        event Action<TgfNetworkSessionState> ITgfNetworkClient.StateChanged
        {
            add => client.StateChanged += value;
            remove => client.StateChanged -= value;
        }

        public UniTask InitializeAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            token.ThrowIfCancellationRequested();
            initialized = true;
            return UniTask.CompletedTask;
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            if (disposed)
            {
                return;
            }
            await client.DisconnectAsync(token);
            initialized = false;
        }

        UniTask INetworkService.ConnectAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            if (!initialized)
            {
                throw new InvalidOperationException("TGF 网络服务尚未初始化。");
            }
            return client.ConnectAsync(token).AsUniTask();
        }

        UniTask INetworkService.DisconnectAsync(CancellationToken token)
        {
            ThrowIfDisposed();
            return client.DisconnectAsync(token).AsUniTask();
        }

        Task ITgfNetworkClient.ConnectAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            return client.ConnectAsync(cancellationToken);
        }

        Task ITgfNetworkClient.DisconnectAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            return client.DisconnectAsync(cancellationToken);
        }

        public Task<TgfCallResult<TResponse>> CallAsync<TRequest, TResponse>(
            TgfRequestRoute route,
            TRequest request,
            MessageParser<TResponse> responseParser,
            TimeSpan timeout,
            CancellationToken cancellationToken)
            where TRequest : class, IMessage<TRequest>
            where TResponse : class, IMessage<TResponse>
        {
            ThrowIfDisposed();
            return client.CallAsync(route, request, responseParser, timeout, cancellationToken);
        }

        public IDisposable Subscribe<TMessage>(
            TgfPushRoute route,
            MessageParser<TMessage> parser,
            Action<TMessage> handler)
            where TMessage : class, IMessage<TMessage>
        {
            ThrowIfDisposed();
            return client.Subscribe(route, parser, handler);
        }

        public Task<TgfHttpResponse> PostProtobufAsync(
            Uri endpoint,
            byte[] payload,
            IReadOnlyDictionary<string, string> headers,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            return httpClient.PostProtobufAsync(
                endpoint,
                payload,
                headers,
                timeout,
                cancellationToken);
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            initialized = false;
            client.Dispose();
        }

        private static NetworkConnectionState MapState(TgfNetworkSessionState state)
        {
            switch (state)
            {
                case TgfNetworkSessionState.Connecting:
                case TgfNetworkSessionState.Handshaking:
                case TgfNetworkSessionState.Authenticating:
                case TgfNetworkSessionState.Reconnecting:
                    return NetworkConnectionState.Connecting;
                case TgfNetworkSessionState.Connected:
                    return NetworkConnectionState.Connected;
                case TgfNetworkSessionState.Disconnecting:
                    return NetworkConnectionState.Disconnecting;
                case TgfNetworkSessionState.Faulted:
                    return NetworkConnectionState.Faulted;
                default:
                    return NetworkConnectionState.Disconnected;
            }
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(TgfNetworkService));
            }
        }
    }

    public static class TgfNetworkServiceFactory
    {
        public static TgfNetworkService Create(
            TgfConnectionOptions options,
            ITgfCredentialProvider credentialProvider,
            ILogService logService)
        {
            if (logService == null)
            {
                throw new ArgumentNullException(nameof(logService));
            }

            var networkLog = new FoundationTgfNetworkLogSink(logService);
            var client = new TgfNetworkClient(
                TgfWebSocketTransportFactory.CreateDefault(),
                credentialProvider,
                options,
                new SystemTgfTimeSource(),
                new TaskTgfDelayScheduler(),
                networkLog,
                new SynchronizationContextTgfCallbackDispatcher(SynchronizationContext.Current));
            return new TgfNetworkService(
                client,
                new UnityWebRequestHttpTransport(networkLog));
        }
    }

    internal sealed class FoundationTgfNetworkLogSink : ITgfNetworkLogSink
    {
        private const string Category = "Network.TGF";
        private readonly ILogService log;

        public FoundationTgfNetworkLogSink(ILogService log)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public void Information(string operation, string message)
        {
            log.Information(Category, operation, TgfLogRedactor.RedactSensitiveText(message));
        }

        public void Warning(string operation, string message)
        {
            log.Warning(Category, operation, TgfLogRedactor.RedactSensitiveText(message));
        }

        public void Error(string operation, string message)
        {
            var safe = TgfLogRedactor.RedactSensitiveText(message);
            log.Error(new InvalidOperationException(safe), Category, operation);
        }
    }
}
