using System;
using System.Collections;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Framework.Network.Protocol.Generated;
using Google.Protobuf;
using NUnit.Framework;
using TGF.Game.Network.Contracts;
using TGF.Game.Network.Transport;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage6
{
    public sealed class Stage6TgfIntegrationTests
    {
        [Test]
        public void 编辑器默认工厂必须返回真实桌面WebSocket实现()
        {
            using (var transport = TgfWebSocketTransportFactory.CreateDefault())
            {
                Assert.That(transport, Is.TypeOf<ClientWebSocketTransport>());
            }
        }

        [UnityTest]
        public IEnumerator 跨平台HTTP实现应向真实本机端点发送并读取Protobuf字节() =>
            UniTask.ToCoroutine(async () =>
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try
                {
                    int port = ((IPEndPoint)listener.LocalEndpoint).Port;
                    byte[] requestBody = Encoding.UTF8.GetBytes("stage6-http-request");
                    byte[] responseBody = Encoding.UTF8.GetBytes("stage6-http-response");
                    Task<byte[]> server = ServeSingleHttpRequestAsync(listener, responseBody);
                    var transport = new UnityWebRequestHttpTransport();

                    TgfHttpResponse response = await transport.PostProtobufAsync(
                        new Uri($"http://127.0.0.1:{port}/protobuf"),
                        requestBody,
                        null,
                        TimeSpan.FromSeconds(3),
                        CancellationToken.None);
                    byte[] receivedBody = await server;

                    Assert.That(response.StatusCode, Is.EqualTo(200));
                    Assert.That(response.IsSuccessStatusCode, Is.True);
                    Assert.That(response.Body, Is.EqualTo(responseBody));
                    Assert.That(receivedBody, Is.EqualTo(requestBody));
                }
                finally
                {
                    listener.Stop();
                }
            });

        [UnityTest]
        public IEnumerator 真实参考服应完成握手鉴权心跳回显和推送() => UniTask.ToCoroutine(async () =>
        {
            if (!string.Equals(
                    Environment.GetEnvironmentVariable("TGF_STAGE6_INTEGRATION", EnvironmentVariableTarget.Process),
                    "1",
                    StringComparison.Ordinal))
            {
                Assert.Ignore("仅由阶段六本地联调脚本在进程环境凭据就绪时执行。");
                return;
            }

            var endpointText = Environment.GetEnvironmentVariable("TGF_STAGE6_ENDPOINT", EnvironmentVariableTarget.Process);
            var endpoint = new Uri(string.IsNullOrWhiteSpace(endpointText)
                ? "ws://127.0.0.1:8082/ws"
                : endpointText);
            var options = new TgfConnectionOptions(
                endpoint,
                "stage6-unity-integration",
                "editor",
                TimeSpan.FromSeconds(3),
                TimeSpan.FromMilliseconds(100),
                TimeSpan.FromSeconds(1),
                0,
                4 * 1024 * 1024,
                TimeSpan.FromHours(1),
                TimeSpan.FromSeconds(3));

            using (var client = new TgfNetworkClient(
                TgfWebSocketTransportFactory.CreateDefault(),
                new EnvironmentTgfCredentialProvider(),
                options))
            {
                await client.ConnectAsync(CancellationToken.None);
                Assert.That(client.State, Is.EqualTo(TgfNetworkSessionState.Connected));

                var heartbeat = await client.CallAsync(
                    TgfProtocolCatalog.SessionHeartbeat,
                    new HeartbeatRequest { Sequence = 1, ClientUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() },
                    HeartbeatResponse.Parser,
                    TimeSpan.FromSeconds(3),
                    CancellationToken.None);
                Assert.That(heartbeat.IsSuccess, Is.True);
                Assert.That(heartbeat.Value.Sequence, Is.EqualTo(1));

                var echoPayload = ByteString.CopyFromUtf8("stage6-unity-echo");
                var echo = await client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "unity-echo-1", Payload = echoPayload },
                    EchoResponse.Parser,
                    TimeSpan.FromSeconds(3),
                    CancellationToken.None);
                Assert.That(echo.IsSuccess, Is.True);
                Assert.That(echo.Value.RequestId, Is.EqualTo("unity-echo-1"));
                Assert.That(echo.Value.Payload, Is.EqualTo(echoPayload));

                var pushCompletion = new TaskCompletionSource<NotificationPush>(TaskCreationOptions.RunContinuationsAsynchronously);
                using (client.Subscribe(
                    TgfProtocolCatalog.GameNotificationPush,
                    NotificationPush.Parser,
                    value => pushCompletion.TrySetResult(value)))
                {
                    var requestPush = await client.CallAsync(
                        TgfProtocolCatalog.GameRequestPush,
                        new RequestPushRequest
                        {
                            ClientRequestId = "unity-push-1",
                            Content = "stage6-unity-push",
                        },
                        RequestPushResponse.Parser,
                        TimeSpan.FromSeconds(3),
                        CancellationToken.None);
                    Assert.That(requestPush.IsSuccess, Is.True);

                    var completed = await Task.WhenAny(pushCompletion.Task, Task.Delay(TimeSpan.FromSeconds(3)));
                    Assert.That(completed, Is.SameAs(pushCompletion.Task));
                    var push = await pushCompletion.Task;
                    Assert.That(push.Sequence, Is.EqualTo(requestPush.Value.PushSequence));
                    Assert.That(push.Content, Is.EqualTo("stage6-unity-push"));
                }

                await client.DisconnectAsync(CancellationToken.None);
                Assert.That(client.State, Is.EqualTo(TgfNetworkSessionState.Disconnected));
            }
        });

        private static async Task<byte[]> ServeSingleHttpRequestAsync(
            TcpListener listener,
            byte[] responseBody)
        {
            using (TcpClient client = await listener.AcceptTcpClientAsync())
            using (NetworkStream stream = client.GetStream())
            {
                byte[] headerBytes = await ReadHttpHeadersAsync(stream);
                string headers = Encoding.ASCII.GetString(headerBytes);
                int contentLength = ParseContentLength(headers);
                var requestBody = new byte[contentLength];
                int offset = 0;
                while (offset < requestBody.Length)
                {
                    int read = await stream.ReadAsync(
                        requestBody,
                        offset,
                        requestBody.Length - offset,
                        CancellationToken.None);
                    if (read == 0)
                    {
                        throw new EndOfStreamException("本机 HTTP 测试端点在请求体完成前关闭。 ");
                    }

                    offset += read;
                }

                byte[] responseHeaders = Encoding.ASCII.GetBytes(
                    "HTTP/1.1 200 OK\r\n" +
                    "Content-Type: application/x-protobuf\r\n" +
                    $"Content-Length: {responseBody.Length}\r\n" +
                    "Connection: close\r\n\r\n");
                await stream.WriteAsync(
                    responseHeaders,
                    0,
                    responseHeaders.Length,
                    CancellationToken.None);
                await stream.WriteAsync(
                    responseBody,
                    0,
                    responseBody.Length,
                    CancellationToken.None);
                await stream.FlushAsync(CancellationToken.None);
                return requestBody;
            }
        }

        private static async Task<byte[]> ReadHttpHeadersAsync(NetworkStream stream)
        {
            using (var headers = new MemoryStream())
            {
                var suffix = new byte[4];
                int suffixCount = 0;
                while (headers.Length < 16 * 1024)
                {
                    int value = stream.ReadByte();
                    if (value < 0)
                    {
                        throw new EndOfStreamException("本机 HTTP 测试端点在请求头完成前关闭。");
                    }

                    headers.WriteByte((byte)value);
                    suffix[suffixCount % suffix.Length] = (byte)value;
                    suffixCount++;
                    if (suffixCount >= 4
                        && suffix[(suffixCount - 4) % 4] == '\r'
                        && suffix[(suffixCount - 3) % 4] == '\n'
                        && suffix[(suffixCount - 2) % 4] == '\r'
                        && suffix[(suffixCount - 1) % 4] == '\n')
                    {
                        return headers.ToArray();
                    }

                    await Task.Yield();
                }

                throw new InvalidDataException("本机 HTTP 测试请求头超过 16 KiB 上限。");
            }
        }

        private static int ParseContentLength(string headers)
        {
            foreach (string line in headers.Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                const string name = "Content-Length:";
                if (line.StartsWith(name, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line.Substring(name.Length).Trim(), out int length)
                    && length >= 0
                    && length <= 1024 * 1024)
                {
                    return length;
                }
            }

            throw new InvalidDataException("本机 HTTP 测试请求缺少合法 Content-Length。");
        }
    }
}
