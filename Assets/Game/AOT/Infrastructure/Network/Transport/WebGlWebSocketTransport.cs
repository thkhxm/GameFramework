#if UNITY_WEBGL && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AOT;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// WebGL 通过浏览器原生 WebSocket 与 jslib 桥接真实二进制帧，不模拟连接成功。
    /// </summary>
    public sealed class WebGlWebSocketTransport : ITgfWebSocketTransport
    {
        private delegate void OpenCallback(int ownerId, int socketHandle);
        private delegate void MessageCallback(int ownerId, int socketHandle, IntPtr data, int length);
        private delegate void ErrorCallback(int ownerId, int socketHandle, IntPtr message);
        private delegate void CloseCallback(int ownerId, int socketHandle, int code, IntPtr reason);

        private static readonly object RegistrySync = new object();
        private static readonly Dictionary<int, WebGlWebSocketTransport> Registry = new Dictionary<int, WebGlWebSocketTransport>();
        private static readonly OpenCallback OpenDelegate = HandleOpen;
        private static readonly MessageCallback MessageDelegate = HandleMessage;
        private static readonly ErrorCallback ErrorDelegate = HandleError;
        private static readonly CloseCallback CloseDelegate = HandleClose;
        private static int nextOwnerId;

        private readonly int ownerId;
        private TaskCompletionSource<bool> connectCompletion;
        private TaskCompletionSource<bool> closeCompletion;
        private int socketHandle;
        private int maximumFrameBytes;
        private int closeNotificationSent;
        private bool disposed;

        public WebGlWebSocketTransport()
        {
            ownerId = Interlocked.Increment(ref nextOwnerId);
            lock (RegistrySync)
            {
                Registry.Add(ownerId, this);
            }
        }

        public TgfWebSocketTransportState State { get; private set; } = TgfWebSocketTransportState.Closed;

        public event Action<byte[]> BinaryMessageReceived;

        public event Action<Exception> Closed;

        public async Task ConnectAsync(Uri endpoint, TimeSpan keepAliveInterval, int maximumFrameBytes, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            if (endpoint == null)
            {
                throw new ArgumentNullException(nameof(endpoint));
            }
            if (State != TgfWebSocketTransportState.Closed)
            {
                throw new InvalidOperationException("WebGL WebSocket 只有关闭状态才能连接。");
            }
            if (maximumFrameBytes < 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes));
            }

            this.maximumFrameBytes = maximumFrameBytes;
            Interlocked.Exchange(ref closeNotificationSent, 0);
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            connectCompletion = completion;
            closeCompletion = null;
            State = TgfWebSocketTransportState.Connecting;
            socketHandle = TGF_WebSocket_Create(
                endpoint.AbsoluteUri,
                ownerId,
                OpenDelegate,
                MessageDelegate,
                ErrorDelegate,
                CloseDelegate);
            if (socketHandle <= 0)
            {
                State = TgfWebSocketTransportState.Closed;
                throw new InvalidOperationException("浏览器未能创建 WebSocket。");
            }

            using (cancellationToken.Register(() => completion.TrySetCanceled()))
            {
                try
                {
                    await completion.Task;
                }
                catch
                {
                    TGF_WebSocket_Close(socketHandle, 1000);
                    throw;
                }
            }
        }

        public Task SendAsync(byte[] payload, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            cancellationToken.ThrowIfCancellationRequested();
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }
            if (payload.Length == 0 || payload.Length > maximumFrameBytes)
            {
                throw new ArgumentOutOfRangeException(nameof(payload), "WebGL WebSocket 帧为空或超过客户端上限。");
            }
            if (State != TgfWebSocketTransportState.Open || TGF_WebSocket_Send(socketHandle, payload, payload.Length) != 0)
            {
                throw new InvalidOperationException("浏览器 WebSocket 未打开或二进制发送失败。");
            }

            return Task.CompletedTask;
        }

        public async Task CloseAsync(CancellationToken cancellationToken)
        {
            if (disposed || State == TgfWebSocketTransportState.Closed)
            {
                return;
            }

            State = TgfWebSocketTransportState.Closing;
            var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            closeCompletion = completion;
            var closeResult = TGF_WebSocket_Close(socketHandle, 1000);
            if (closeResult != 0)
            {
                var failure = new InvalidOperationException("浏览器 WebSocket 关闭请求失败。");
                CompleteClose(failure);
                throw failure;
            }

            using (cancellationToken.Register(() => completion.TrySetCanceled()))
            {
                await completion.Task;
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            if (socketHandle > 0)
            {
                TGF_WebSocket_Destroy(socketHandle);
                socketHandle = 0;
            }
            State = TgfWebSocketTransportState.Closed;
            lock (RegistrySync)
            {
                Registry.Remove(ownerId);
            }
        }

        [MonoPInvokeCallback(typeof(OpenCallback))]
        private static void HandleOpen(int ownerId, int socketHandle)
        {
            if (TryGetOwner(ownerId, out var owner))
            {
                owner.socketHandle = socketHandle;
                owner.State = TgfWebSocketTransportState.Open;
                owner.connectCompletion?.TrySetResult(true);
            }
        }

        [MonoPInvokeCallback(typeof(MessageCallback))]
        private static void HandleMessage(int ownerId, int socketHandle, IntPtr data, int length)
        {
            if (!TryGetOwner(ownerId, out var owner) || owner.socketHandle != socketHandle)
            {
                return;
            }
            if (length <= 0 || length > owner.maximumFrameBytes)
            {
                var failure = new InvalidOperationException("浏览器 WebSocket 响应帧为空或超过客户端上限。");
                TGF_WebSocket_Destroy(owner.socketHandle);
                owner.CompleteClose(failure);
                return;
            }

            var managed = new byte[length];
            Marshal.Copy(data, managed, 0, length);
            owner.BinaryMessageReceived?.Invoke(managed);
        }

        [MonoPInvokeCallback(typeof(ErrorCallback))]
        private static void HandleError(int ownerId, int socketHandle, IntPtr message)
        {
            if (!TryGetOwner(ownerId, out var owner) || owner.socketHandle != socketHandle)
            {
                return;
            }
            var safeMessage = Marshal.PtrToStringAnsi(message) ?? "浏览器 WebSocket 发生错误。";
            owner.connectCompletion?.TrySetException(new InvalidOperationException(safeMessage));
        }

        [MonoPInvokeCallback(typeof(CloseCallback))]
        private static void HandleClose(int ownerId, int socketHandle, int code, IntPtr reason)
        {
            if (TryGetOwner(ownerId, out var owner) && owner.socketHandle == socketHandle)
            {
                var text = Marshal.PtrToStringAnsi(reason) ?? string.Empty;
                Exception error = code == 1000
                    ? null
                    : new InvalidOperationException("浏览器 WebSocket 关闭：" + code + "，" + text);
                owner.CompleteClose(error);
            }
        }

        private static bool TryGetOwner(int ownerId, out WebGlWebSocketTransport owner)
        {
            lock (RegistrySync)
            {
                return Registry.TryGetValue(ownerId, out owner);
            }
        }

        private void CompleteClose(Exception error)
        {
            if (Interlocked.Exchange(ref closeNotificationSent, 1) != 0)
            {
                return;
            }

            var wasConnecting = State == TgfWebSocketTransportState.Connecting;
            State = TgfWebSocketTransportState.Closed;
            socketHandle = 0;
            var connecting = connectCompletion;
            var closing = closeCompletion;
            connectCompletion = null;
            closeCompletion = null;
            if (wasConnecting)
            {
                connecting?.TrySetException(error ?? new InvalidOperationException("浏览器 WebSocket 在连接完成前关闭。"));
            }
            closing?.TrySetResult(true);
            Closed?.Invoke(error);
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(WebGlWebSocketTransport));
            }
        }

        [DllImport("__Internal")]
        private static extern int TGF_WebSocket_Create(
            string endpoint,
            int ownerId,
            OpenCallback openCallback,
            MessageCallback messageCallback,
            ErrorCallback errorCallback,
            CloseCallback closeCallback);

        [DllImport("__Internal")]
        private static extern int TGF_WebSocket_Send(int socketHandle, byte[] data, int length);

        [DllImport("__Internal")]
        private static extern int TGF_WebSocket_Close(int socketHandle, int code);

        [DllImport("__Internal")]
        private static extern void TGF_WebSocket_Destroy(int socketHandle);
    }
}
#endif
