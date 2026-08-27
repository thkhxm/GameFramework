using System;
using System.Threading;
using System.Threading.Tasks;

namespace TGF.Game.Network.Transport
{
    public enum TgfWebSocketTransportState
    {
        Closed = 0,
        Connecting = 1,
        Open = 2,
        Closing = 3,
    }

    public interface ITgfWebSocketTransport : IDisposable
    {
        TgfWebSocketTransportState State { get; }

        event Action<byte[]> BinaryMessageReceived;

        event Action<Exception> Closed;

        Task ConnectAsync(Uri endpoint, TimeSpan keepAliveInterval, int maximumFrameBytes, CancellationToken cancellationToken);

        Task SendAsync(byte[] payload, CancellationToken cancellationToken);

        Task CloseAsync(CancellationToken cancellationToken);
    }

    public interface ITgfTimeSource
    {
        long UtcNowUnixMilliseconds { get; }
    }

    public interface ITgfDelayScheduler
    {
        Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken);
    }

    public interface ITgfNetworkLogSink
    {
        void Information(string operation, string message);

        void Warning(string operation, string message);

        void Error(string operation, string message);
    }

    public interface ITgfCallbackDispatcher
    {
        void Dispatch(Action callback);
    }

    public sealed class SystemTgfTimeSource : ITgfTimeSource
    {
        public long UtcNowUnixMilliseconds => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    public sealed class TaskTgfDelayScheduler : ITgfDelayScheduler
    {
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            return Task.Delay(delay, cancellationToken);
        }
    }

    public sealed class SynchronizationContextTgfCallbackDispatcher : ITgfCallbackDispatcher
    {
        private readonly SynchronizationContext context;

        public SynchronizationContextTgfCallbackDispatcher(SynchronizationContext context)
        {
            this.context = context;
        }

        public void Dispatch(Action callback)
        {
            if (callback == null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            if (context == null || ReferenceEquals(SynchronizationContext.Current, context))
            {
                callback();
                return;
            }

            context.Post(_ => callback(), null);
        }
    }

    public sealed class NullTgfNetworkLogSink : ITgfNetworkLogSink
    {
        public static readonly NullTgfNetworkLogSink Instance = new NullTgfNetworkLogSink();

        private NullTgfNetworkLogSink()
        {
        }

        public void Information(string operation, string message)
        {
        }

        public void Warning(string operation, string message)
        {
        }

        public void Error(string operation, string message)
        {
        }
    }

    public sealed class TgfWebSocketResponseFrame
    {
        public TgfWebSocketResponseFrame(string messageType, byte[] data, int requestId, int code, bool compressed)
        {
            MessageType = messageType ?? string.Empty;
            Data = data ?? Array.Empty<byte>();
            RequestId = requestId;
            Code = code;
            Compressed = compressed;
        }

        public string MessageType { get; }

        public byte[] Data { get; }

        public int RequestId { get; }

        public int Code { get; }

        public bool Compressed { get; }
    }
}
