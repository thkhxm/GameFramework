using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TGF.Game.Network.Contracts;
using UnityEngine.Networking;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// UnityWebRequest 提供桌面、Android 与 WebGL 均可执行的 AOT HTTP 二进制传输。
    /// </summary>
    public sealed class UnityWebRequestHttpTransport : ITgfHttpClient
    {
        private readonly ITgfNetworkLogSink log;

        public UnityWebRequestHttpTransport(ITgfNetworkLogSink log = null)
        {
            this.log = log ?? NullTgfNetworkLogSink.Instance;
        }

        public async Task<TgfHttpResponse> PostProtobufAsync(
            Uri endpoint,
            byte[] payload,
            IReadOnlyDictionary<string, string> headers,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            ValidateEndpoint(endpoint);
            if (payload == null)
            {
                throw new ArgumentNullException(nameof(payload));
            }
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout));
            }

            log.Information("HTTP请求", "开始发送 protobuf 请求，端点=" + TgfLogRedactor.RedactEndpoint(endpoint));
            using (var request = new UnityWebRequest(endpoint.AbsoluteUri, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(payload);
                request.downloadHandler = new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type", "application/x-protobuf");
                request.timeout = Math.Max(2, (int)Math.Ceiling(timeout.TotalSeconds) + 1);
                if (headers != null)
                {
                    foreach (var header in headers)
                    {
                        if (string.IsNullOrWhiteSpace(header.Key) || header.Value == null)
                        {
                            throw new ArgumentException("HTTP 请求头名称和值不能为空。", nameof(headers));
                        }
                        request.SetRequestHeader(header.Key, header.Value);
                    }
                }

                var completion = new TaskCompletionSource<bool>();
                var operation = request.SendWebRequest();
                operation.completed += _ => completion.TrySetResult(true);
                using (var timeoutCancellation =
                    CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    timeoutCancellation.CancelAfter(timeout);
                    using (timeoutCancellation.Token.Register(() => completion.TrySetCanceled()))
                    {
                        try
                        {
                            // 保留 Unity 同步上下文，确保后续 UnityWebRequest API 仍在主线程访问。
                            await completion.Task;
                        }
                        catch (OperationCanceledException)
                        {
                            request.Abort();
                            if (cancellationToken.IsCancellationRequested)
                            {
                                throw new TgfNetworkException(
                                    TgfNetworkFailure.Cancelled("HTTP protobuf 请求已由调用方取消。"));
                            }

                            throw new TgfNetworkException(
                                TgfNetworkFailure.Timeout("HTTP protobuf 请求超过固定超时。"));
                        }
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (request.result == UnityWebRequest.Result.ConnectionError ||
                    request.result == UnityWebRequest.Result.DataProcessingError)
                {
                    var safeMessage = TgfLogRedactor.RedactSensitiveText(request.error ?? "HTTP 传输失败");
                    log.Warning("HTTP请求", safeMessage + "，端点=" + TgfLogRedactor.RedactEndpoint(endpoint));
                    throw new TgfNetworkException(TgfNetworkFailure.Transport(safeMessage));
                }

                return new TgfHttpResponse(request.responseCode, request.downloadHandler.data);
            }
        }

        private static void ValidateEndpoint(Uri endpoint)
        {
            if (endpoint == null || !endpoint.IsAbsoluteUri ||
                (!string.Equals(endpoint.Scheme, "http", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(endpoint.Scheme, "https", StringComparison.OrdinalIgnoreCase)))
            {
                throw new ArgumentException("HTTP 端点必须是 http 或 https 绝对 URI。", nameof(endpoint));
            }
        }
    }
}
