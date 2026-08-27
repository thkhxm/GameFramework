using System;
using System.Collections;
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
    }
}
