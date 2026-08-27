using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TGF.Game.Network.Contracts
{
    /// <summary>
    /// 表示一次已完成的 HTTP protobuf 响应；HTTP 状态失败与传输失败保持不同语义。
    /// </summary>
    public sealed class TgfHttpResponse
    {
        public TgfHttpResponse(long statusCode, byte[] body)
        {
            StatusCode = statusCode;
            Body = body ?? Array.Empty<byte>();
        }

        public long StatusCode { get; }

        public byte[] Body { get; }

        public bool IsSuccessStatusCode => StatusCode >= 200 && StatusCode <= 299;
    }

    /// <summary>
    /// 为 HotUpdate 暴露不依赖 UnityEngine 的 AOT HTTP 边界；具体端点仍必须来自服务端契约或受控配置。
    /// </summary>
    public interface ITgfHttpClient
    {
        Task<TgfHttpResponse> PostProtobufAsync(
            Uri endpoint,
            byte[] payload,
            IReadOnlyDictionary<string, string> headers,
            TimeSpan timeout,
            CancellationToken cancellationToken);
    }
}
