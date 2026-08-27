#if !UNITY_WEBGL || UNITY_EDITOR
using System;
using System.IO;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// 桌面与 Android 使用的真实 ClientWebSocket 二进制传输实现。
    /// </summary>
    public sealed class ClientWebSocketTransport : ITgfWebSocketTransport
    {
        private readonly object syncRoot = new object();
        private readonly SemaphoreSlim sendGate = new SemaphoreSlim(1, 1);
        private ClientWebSocket socket;
        private CancellationTokenSource receiveCancellation;
        private int maximumFrameBytes;
        private bool disposed;
        private int closeNotificationSent;

        public TgfWebSocketTransportState State { get; private set; } = TgfWebSocketTransportState.Closed;

        public event Action<byte[]> BinaryMessageReceived;

        public event Action<Exception> Closed;

        public async Task ConnectAsync(Uri endpoint, TimeSpan keepAliveInterval, int maximumFrameBytes, CancellationToken cancellationToken)
        {
            if (endpoint == null)
            {
                throw new ArgumentNullException(nameof(endpoint));
            }
            if (maximumFrameBytes < 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes));
            }

            ClientWebSocket connectingSocket;
            lock (syncRoot)
            {
                ThrowIfDisposed();
                if (State != TgfWebSocketTransportState.Closed)
                {
                    throw new InvalidOperationException("WebSocket 传输只有关闭状态才能连接。");
                }

                closeNotificationSent = 0;
                State = TgfWebSocketTransportState.Connecting;
                this.maximumFrameBytes = maximumFrameBytes;
                connectingSocket = new ClientWebSocket();
                connectingSocket.Options.KeepAliveInterval = keepAliveInterval;
                socket = connectingSocket;
            }

            try
            {
                await connectingSocket.ConnectAsync(endpoint, cancellationToken).ConfigureAwait(false);
                CancellationTokenSource receiverCancellation;
                lock (syncRoot)
                {
                    if (!ReferenceEquals(socket, connectingSocket) || disposed)
                    {
                        throw new ObjectDisposedException(nameof(ClientWebSocketTransport));
                    }

                    receiveCancellation = new CancellationTokenSource();
                    receiverCancellation = receiveCancellation;
                    State = TgfWebSocketTransportState.Open;
                }

                _ = ReceiveLoopAsync(connectingSocket, receiverCancellation.Token);
            }
            catch
            {
                lock (syncRoot)
                {
                    if (ReferenceEquals(socket, connectingSocket))
                    {
                        socket = null;
                        State = TgfWebSocketTransportState.Closed;
                    }
                }
                connectingSocket.Dispose();
                throw;
            }
        }

        public async Task SendAsync(byte[] payload, CancellationToken cancellationToken)
        {
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }
            if (payload.Length == 0 || payload.Length > maximumFrameBytes)
            {
                throw new InvalidDataException("WebSocket 二进制帧为空或超过客户端上限。");
            }

            ClientWebSocket current;
            lock (syncRoot)
            {
                ThrowIfDisposed();
                current = socket;
                if (State != TgfWebSocketTransportState.Open || current == null || current.State != WebSocketState.Open)
                {
                    throw new InvalidOperationException("WebSocket 连接尚未打开。");
                }
            }

            await sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await current.SendAsync(
                    new ArraySegment<byte>(payload),
                    WebSocketMessageType.Binary,
                    true,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                sendGate.Release();
            }
        }

        public async Task CloseAsync(CancellationToken cancellationToken)
        {
            ClientWebSocket current;
            CancellationTokenSource receiverCancellation;
            lock (syncRoot)
            {
                if (disposed)
                {
                    return;
                }

                current = socket;
                receiverCancellation = receiveCancellation;
                if (current == null || State == TgfWebSocketTransportState.Closed)
                {
                    State = TgfWebSocketTransportState.Closed;
                    return;
                }
                State = TgfWebSocketTransportState.Closing;
            }

            Exception closeError = null;
            try
            {
                if (current.State == WebSocketState.Open || current.State == WebSocketState.CloseReceived)
                {
                    await current.CloseAsync(WebSocketCloseStatus.NormalClosure, "客户端主动断开", cancellationToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                current.Abort();
                throw;
            }
            catch (Exception exception)
            {
                closeError = exception;
                current.Abort();
            }
            finally
            {
                receiverCancellation?.Cancel();
                SignalClosed(current, closeError);
            }
        }

        public void Dispose()
        {
            ClientWebSocket current;
            CancellationTokenSource receiverCancellation;
            lock (syncRoot)
            {
                if (disposed)
                {
                    return;
                }
                disposed = true;
                current = socket;
                socket = null;
                receiverCancellation = receiveCancellation;
                receiveCancellation = null;
                State = TgfWebSocketTransportState.Closed;
            }

            receiverCancellation?.Cancel();
            receiverCancellation?.Dispose();
            current?.Abort();
            current?.Dispose();
            sendGate.Dispose();
        }

        private async Task ReceiveLoopAsync(ClientWebSocket current, CancellationToken cancellationToken)
        {
            Exception terminalError = null;
            var receiveBuffer = new byte[8192];
            try
            {
                while (!cancellationToken.IsCancellationRequested && current.State == WebSocketState.Open)
                {
                    using (var message = new MemoryStream())
                    {
                        WebSocketReceiveResult result;
                        do
                        {
                            result = await current.ReceiveAsync(new ArraySegment<byte>(receiveBuffer), cancellationToken).ConfigureAwait(false);
                            if (result.MessageType == WebSocketMessageType.Close)
                            {
                                return;
                            }
                            if (result.MessageType != WebSocketMessageType.Binary)
                            {
                                throw new InvalidDataException("TGF WebSocket 只接受二进制响应帧。");
                            }

                            message.Write(receiveBuffer, 0, result.Count);
                            if (message.Length > maximumFrameBytes)
                            {
                                throw new InvalidDataException("WebSocket 响应帧超过客户端上限。");
                            }
                        }
                        while (!result.EndOfMessage);

                        BinaryMessageReceived?.Invoke(message.ToArray());
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                terminalError = exception;
            }
            finally
            {
                SignalClosed(current, terminalError);
            }
        }

        private void SignalClosed(ClientWebSocket source, Exception error)
        {
            CancellationTokenSource receiverCancellation = null;
            lock (syncRoot)
            {
                if (!ReferenceEquals(socket, source) || Interlocked.Exchange(ref closeNotificationSent, 1) != 0)
                {
                    return;
                }

                socket = null;
                receiverCancellation = receiveCancellation;
                receiveCancellation = null;
                State = TgfWebSocketTransportState.Closed;
            }

            receiverCancellation?.Dispose();
            source.Dispose();
            Closed?.Invoke(error);
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(ClientWebSocketTransport));
            }
        }
    }
}
#endif
