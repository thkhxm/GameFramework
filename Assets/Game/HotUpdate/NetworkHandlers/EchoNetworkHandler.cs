using System;
using System.Threading;
using System.Threading.Tasks;
using Framework.Network.Protocol.Generated;
using Google.Protobuf;
using TGF.Game.Network.Contracts;

namespace TGF.Game.HotUpdate.NetworkHandlers
{
    /// <summary>
    /// 热更新层回显示例只通过 AOT 稳定网络契约发起调用。
    /// </summary>
    public sealed class EchoNetworkHandler
    {
        private readonly ITgfNetworkClient client;
        private readonly TimeSpan timeout;

        public EchoNetworkHandler(ITgfNetworkClient client, TimeSpan timeout)
        {
            this.client = client ?? throw new ArgumentNullException(nameof(client));
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout));
            }
            this.timeout = timeout;
        }

        public Task<TgfCallResult<EchoResponse>> EchoAsync(
            string requestId,
            byte[] payload,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(requestId))
            {
                throw new ArgumentException("回显请求标识不能为空。", nameof(requestId));
            }
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }

            return client.CallAsync(
                TgfProtocolCatalog.GameEcho,
                new EchoRequest
                {
                    RequestId = requestId,
                    Payload = ByteString.CopyFrom(payload),
                },
                EchoResponse.Parser,
                timeout,
                cancellationToken);
        }
    }
}
