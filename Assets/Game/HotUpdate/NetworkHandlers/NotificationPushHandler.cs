using System;
using Framework.Network.Protocol.Generated;
using TGF.Game.Network.Contracts;

namespace TGF.Game.HotUpdate.NetworkHandlers
{
    public sealed class NotificationPushSnapshot
    {
        public NotificationPushSnapshot(ulong sequence, string content, long serverUnixMilliseconds)
        {
            Sequence = sequence;
            Content = content ?? string.Empty;
            ServerUnixMilliseconds = serverUnixMilliseconds;
        }

        public ulong Sequence { get; }

        public string Content { get; }

        public long ServerUnixMilliseconds { get; }
    }

    /// <summary>
    /// 热更新层推送处理器通过 AOT 路由目录订阅，不引用 Unity 原生对象或高性能包。
    /// </summary>
    public sealed class NotificationPushHandler : IDisposable
    {
        private readonly IDisposable subscription;
        private bool disposed;

        public NotificationPushHandler(ITgfNetworkClient client)
        {
            if (client == null)
            {
                throw new ArgumentNullException(nameof(client));
            }
            subscription = client.Subscribe(
                TgfProtocolCatalog.GameNotificationPush,
                NotificationPush.Parser,
                HandlePush);
        }

        public event Action<NotificationPushSnapshot> Received;

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            subscription.Dispose();
            Received = null;
        }

        private void HandlePush(NotificationPush message)
        {
            if (disposed || message == null)
            {
                return;
            }
            Received?.Invoke(new NotificationPushSnapshot(
                message.Sequence,
                message.Content,
                message.ServerUnixMs));
        }
    }
}
