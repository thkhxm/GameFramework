using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Framework.Network.Protocol.Generated;
using Google.Protobuf;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.HotUpdate.NetworkHandlers;
using TGF.Game.Network.Contracts;
using TGF.Game.Network.Transport;

namespace TGF.Game.Tests.EditMode.Stage6
{
    public sealed class Stage6TgfNetworkTests
    {
        [Test]
        public void 生成的消息号错误码与运行时目录应保持同一事实源()
        {
            Assert.That(
                TgfProtocolCatalog.SessionHandshake.RequestMessageId,
                Is.EqualTo(TgfProtocolMessageIds.SessionHandshakeRequest));
            Assert.That(
                TgfProtocolCatalog.GameNotificationPush.MessageId,
                Is.EqualTo(TgfProtocolMessageIds.GameNotificationPush));
            Assert.That(
                (int)ErrorCode.ManifestMismatch,
                Is.EqualTo(TgfProtocolErrorCodes.ManifestMismatch));
            Assert.That(TgfProtocolErrorCodes.TgfGateBusy, Is.LessThan(0));
        }

        [Test]
        public void 包络编解码应匹配固定字段并支持GZip响应()
        {
            var codec = new TgfWebSocketEnvelopeCodec(1024 * 1024);
            var requestPayload = new EchoRequest
            {
                RequestId = "编码-1",
                Payload = ByteString.CopyFromUtf8("负载"),
            }.ToByteArray();
            var request = FakeRequest.Decode(codec.EncodeRequest("game.Echo", requestPayload, 42));
            Assert.That(request.Route, Is.EqualTo("game.Echo"));
            Assert.That(request.RequestId, Is.EqualTo(42));
            Assert.That(EchoRequest.Parser.ParseFrom(request.Payload).RequestId, Is.EqualTo("编码-1"));

            var responsePayload = Enumerable.Repeat((byte)0x5a, 4096).ToArray();
            var response = codec.DecodeResponse(codec.EncodeResponseForTesting(
                "game.Echo",
                responsePayload,
                42,
                0,
                true));
            Assert.That(response.MessageType, Is.EqualTo("game.Echo"));
            Assert.That(response.RequestId, Is.EqualTo(42));
            Assert.That(response.Compressed, Is.True);
            Assert.That(response.Data, Is.EqualTo(responsePayload));
        }

        [Test]
        public void 错误码应区分业务失败框架背压和未知错误()
        {
            var backpressure = TgfNetworkFailure.FromProtocolCode(TgfProtocolErrorCodes.TgfGateBusy, "网关繁忙");
            Assert.That(backpressure.Category, Is.EqualTo(TgfFailureCategory.Backpressure));
            Assert.That(backpressure.Retryable, Is.True);

            Assert.That(
                TgfNetworkFailure.FromProtocolCode(TgfProtocolErrorCodes.ManifestMismatch, "清单不一致").Category,
                Is.EqualTo(TgfFailureCategory.ProtocolCompatibility));
            Assert.That(
                TgfNetworkFailure.FromProtocolCode(TgfProtocolErrorCodes.AuthenticationFailed, "鉴权失败").Category,
                Is.EqualTo(TgfFailureCategory.Authentication));
            Assert.That(
                TgfNetworkFailure.FromProtocolCode(-777, "未知框架错误").Category,
                Is.EqualTo(TgfFailureCategory.UnknownFramework));
            Assert.That(
                TgfNetworkFailure.FromProtocolCode(1777, "未知业务错误").Category,
                Is.EqualTo(TgfFailureCategory.UnknownBusiness));
        }

        [Test]
        public async Task 乱序响应应按请求关联号返回给原调用()
        {
            var fixture = CreateConnectedFixture(bufferEcho: true);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var first = fixture.Client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "first", Payload = ByteString.CopyFromUtf8("一") },
                    EchoResponse.Parser,
                    TimeSpan.FromSeconds(1),
                    CancellationToken.None);
                var second = fixture.Client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "second", Payload = ByteString.CopyFromUtf8("二") },
                    EchoResponse.Parser,
                    TimeSpan.FromSeconds(1),
                    CancellationToken.None);

                await WaitUntilAsync(() => fixture.Server.BufferedEchoRequests.Count == 2, TimeSpan.FromSeconds(1));
                fixture.Server.RespondEcho(fixture.Server.BufferedEchoRequests[1]);
                fixture.Server.RespondEcho(fixture.Server.BufferedEchoRequests[0]);

                Assert.That((await first).Value.RequestId, Is.EqualTo("first"));
                Assert.That((await second).Value.RequestId, Is.EqualTo("second"));
            }
        }

        [TestCase(2210, 2210, true)]
        [TestCase(2210, 2211, false)]
        [TestCase(-777, -777, false)]
        public async Task 仅透传与信封一致的业务失败载荷(int envelopeCode, int messageCode, bool includePayload)
        {
            var fixture = CreateConnectedFixture(bufferEcho: true);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var call = fixture.Client.CallAsync(TgfProtocolCatalog.GameEcho, new EchoRequest(),
                    Result.Parser, TimeSpan.FromSeconds(1), CancellationToken.None);
                await WaitUntilAsync(() => fixture.Server.BufferedEchoRequests.Count == 1, TimeSpan.FromSeconds(1));
                var request = fixture.Server.BufferedEchoRequests[0];
                var payload = new Result { Code = (ErrorCode)messageCode, Message = "参数" };
                fixture.Transport.EmitResponse(request.Route, payload.ToByteArray(), request.RequestId, envelopeCode, false);
                var result = await call;
                Assert.That(result.IsSuccess, Is.False);
                Assert.That(result.Value, Is.Null);
                Assert.That(result.Failure.Code, Is.EqualTo(envelopeCode));
                Assert.That(result.ErrorResponse?.Message, Is.EqualTo(includePayload ? "参数" : null));
            }
        }

        [Test]
        public async Task 重复响应只能完成一次原请求且不得破坏会话()
        {
            var fixture = CreateConnectedFixture(bufferEcho: true);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var call = fixture.Client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "duplicate", Payload = ByteString.CopyFromUtf8("唯一结果") },
                    EchoResponse.Parser,
                    TimeSpan.FromSeconds(1),
                    CancellationToken.None);

                await WaitUntilAsync(() => fixture.Server.BufferedEchoRequests.Count == 1, TimeSpan.FromSeconds(1));
                FakeRequest request = fixture.Server.BufferedEchoRequests[0];
                fixture.Server.RespondEcho(request);
                fixture.Server.RespondEcho(request);

                TgfCallResult<EchoResponse> result = await call;
                Assert.That(result.IsSuccess, Is.True);
                Assert.That(result.Value.RequestId, Is.EqualTo("duplicate"));
                Assert.That(fixture.Client.State, Is.EqualTo(TgfNetworkSessionState.Connected));
            }
        }

        [Test]
        public async Task 请求超时和调用方取消应产生不同分类()
        {
            var fixture = CreateConnectedFixture(bufferEcho: true);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var timedOut = await fixture.Client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "timeout" },
                    EchoResponse.Parser,
                    TimeSpan.FromMilliseconds(30),
                    CancellationToken.None);
                Assert.That(timedOut.Failure.Category, Is.EqualTo(TgfFailureCategory.Timeout));

                fixture.Transport.BlockEchoSend = true;
                var sendTimedOut = await fixture.Client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "send-timeout" },
                    EchoResponse.Parser,
                    TimeSpan.FromMilliseconds(30),
                    CancellationToken.None);
                Assert.That(sendTimedOut.Failure.Category, Is.EqualTo(TgfFailureCategory.Timeout));
                fixture.Transport.BlockEchoSend = false;

                using (var cancellation = new CancellationTokenSource())
                {
                    var cancelledTask = fixture.Client.CallAsync(
                        TgfProtocolCatalog.GameEcho,
                        new EchoRequest { RequestId = "cancelled" },
                        EchoResponse.Parser,
                        TimeSpan.FromSeconds(1),
                        cancellation.Token);
                    cancellation.Cancel();
                    var cancelled = await cancelledTask;
                    Assert.That(cancelled.Failure.Category, Is.EqualTo(TgfFailureCategory.Cancelled));
                }
            }
        }

        [Test]
        public async Task 断线后应指数退避重连并携带恢复令牌()
        {
            var fixture = CreateConnectedFixture(bufferEcho: false, reconnectAttempts: 2);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                fixture.Transport.Drop(new IOException("测试断线"));
                await WaitUntilAsync(
                    () => fixture.Client.State == TgfNetworkSessionState.Connected && fixture.Transport.ConnectCount >= 2,
                    TimeSpan.FromSeconds(1));

                Assert.That(fixture.Transport.ConnectCount, Is.EqualTo(2));
                Assert.That(fixture.Server.AuthenticationResumeTokens.Count, Is.GreaterThanOrEqualTo(2));
                Assert.That(fixture.Server.AuthenticationResumeTokens[1], Is.Not.Empty);
            }
        }

        [Test]
        public async Task 鉴权拒绝与重连耗尽都必须进入故障状态()
        {
            var authenticationTransport = new FakeTgfWebSocketTransport();
            var authenticationServer = new ScriptedTgfServer(authenticationTransport)
            {
                AuthenticationErrorCode = TgfProtocolErrorCodes.AuthenticationFailed,
            };
            using (var authenticationClient = CreateClient(authenticationTransport))
            {
                var exception = Assert.ThrowsAsync<TgfNetworkException>(async () =>
                    await authenticationClient.ConnectAsync(CancellationToken.None));
                Assert.That(exception.Failure.Category, Is.EqualTo(TgfFailureCategory.Authentication));
                Assert.That(authenticationClient.State, Is.EqualTo(TgfNetworkSessionState.Faulted));
                Assert.That(authenticationServer.AuthenticationResumeTokens, Has.Count.EqualTo(1));
            }

            var reconnectFixture = CreateConnectedFixture(bufferEcho: false, reconnectAttempts: 2);
            using (reconnectFixture.Client)
            {
                await reconnectFixture.Client.ConnectAsync(CancellationToken.None);
                reconnectFixture.Transport.FailConnectionsAfterFirst = true;
                reconnectFixture.Transport.Drop(new IOException("模拟无法恢复的网络切换"));
                await WaitUntilAsync(
                    () => reconnectFixture.Client.State == TgfNetworkSessionState.Faulted,
                    TimeSpan.FromSeconds(1));
                Assert.That(reconnectFixture.Transport.ConnectCount, Is.EqualTo(3));
            }
        }

        [Test]
        public async Task 心跳响应超时应关闭连接并进入故障状态()
        {
            var transport = new FakeTgfWebSocketTransport();
            var server = new ScriptedTgfServer(transport) { RespondToHeartbeat = false };
            using (var client = CreateClient(
                transport,
                reconnectAttempts: 0,
                heartbeatInterval: TimeSpan.FromMilliseconds(5),
                heartbeatTimeout: TimeSpan.FromMilliseconds(20)))
            {
                await client.ConnectAsync(CancellationToken.None);
                await WaitUntilAsync(
                    () => client.State == TgfNetworkSessionState.Faulted,
                    TimeSpan.FromSeconds(1));
                Assert.That(server.HeartbeatRequestCount, Is.GreaterThan(0));
                Assert.That(transport.CloseCount, Is.GreaterThan(0));
            }
        }

        [Test]
        public async Task 推送路由和热更新处理器应交付稳定快照()
        {
            var fixture = CreateConnectedFixture(bufferEcho: false);
            using (fixture.Client)
            using (var handler = new NotificationPushHandler(fixture.Client))
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var completion = new TaskCompletionSource<NotificationPushSnapshot>();
                handler.Received += value => completion.TrySetResult(value);
                fixture.Server.EmitNotification(7, "通知内容");
                var snapshot = await completion.Task;
                Assert.That(snapshot.Sequence, Is.EqualTo(7));
                Assert.That(snapshot.Content, Is.EqualTo("通知内容"));
            }
        }

        [Test]
        public async Task 回显热更新处理器应只通过AOT契约调用()
        {
            var fixture = CreateConnectedFixture(bufferEcho: false);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var handler = new EchoNetworkHandler(fixture.Client, TimeSpan.FromSeconds(1));
                var result = await handler.EchoAsync("热更回显", new byte[] { 1, 2, 3 }, CancellationToken.None);
                Assert.That(result.IsSuccess, Is.True);
                Assert.That(result.Value.Payload.ToByteArray(), Is.EqualTo(new byte[] { 1, 2, 3 }));
            }
        }

        [Test]
        public void 坏清单握手应失败关闭且不得进入已连接状态()
        {
            var transport = new FakeTgfWebSocketTransport();
            _ = new ScriptedTgfServer(transport) { ManifestSha256 = new string('0', 64) };
            using (var client = CreateClient(transport))
            {
                var exception = Assert.ThrowsAsync<TgfNetworkException>(
                    async () => await client.ConnectAsync(CancellationToken.None));
                Assert.That(exception.Failure.Category, Is.EqualTo(TgfFailureCategory.ProtocolCompatibility));
                Assert.That(client.State, Is.EqualTo(TgfNetworkSessionState.Faulted));
                Assert.That(transport.CloseCount, Is.GreaterThan(0));
            }
        }

        [Test]
        public void 不兼容协议版本握手应在鉴权前失败()
        {
            var transport = new FakeTgfWebSocketTransport();
            var server = new ScriptedTgfServer(transport)
            {
                NegotiatedProtocolVersion = (uint)TgfCompiledProtocol.Current.ProtocolVersion + 1,
            };
            using (var client = CreateClient(transport))
            {
                var exception = Assert.ThrowsAsync<TgfNetworkException>(
                    async () => await client.ConnectAsync(CancellationToken.None));
                Assert.That(exception.Failure.Category, Is.EqualTo(TgfFailureCategory.ProtocolCompatibility));
                Assert.That(server.AuthenticationResumeTokens, Is.Empty);
            }
        }

        [Test]
        public void 令牌端点和凭据字符串必须统一脱敏()
        {
            var raw = "Authorization: " + "Bearer " + "abc.def.ghi login" +
                      "_token=secret-value endpoint=ws://127.0.0.1:8082/ws";
            var redacted = TgfLogRedactor.RedactSensitiveText(raw);
            Assert.That(redacted, Does.Not.Contain("abc.def.ghi"));
            Assert.That(redacted, Does.Not.Contain("secret-value"));
            Assert.That(redacted, Does.Not.Contain("127.0.0.1"));
            Assert.That(redacted, Does.Contain(TgfLogRedactor.RedactedEndpoint));

            var jsonSecret = "{\"resume" + "_token\":\"json-secret-value\"}";
            var jsonRedacted = TgfLogRedactor.RedactSensitiveText(jsonSecret);
            Assert.That(jsonRedacted, Does.Not.Contain("json-secret-value"));

            using (var credential = new TgfCredential("单元测试用户", "仅用于内存的单元测试值"))
            {
                Assert.That(credential.ToString(), Does.Not.Contain("仅用于内存的单元测试值"));
            }
        }

        [Test]
        public async Task 网关背压响应应返回可重试失败而不是伪成功()
        {
            var fixture = CreateConnectedFixture(bufferEcho: true);
            using (fixture.Client)
            {
                await fixture.Client.ConnectAsync(CancellationToken.None);
                var call = fixture.Client.CallAsync(
                    TgfProtocolCatalog.GameEcho,
                    new EchoRequest { RequestId = "busy" },
                    EchoResponse.Parser,
                    TimeSpan.FromSeconds(1),
                    CancellationToken.None);
                await WaitUntilAsync(() => fixture.Server.BufferedEchoRequests.Count == 1, TimeSpan.FromSeconds(1));
                fixture.Server.RespondGateBusy(fixture.Server.BufferedEchoRequests[0]);
                var result = await call;
                Assert.That(result.IsSuccess, Is.False);
                Assert.That(result.Failure.Category, Is.EqualTo(TgfFailureCategory.Backpressure));
                Assert.That(result.Failure.Retryable, Is.True);
            }
        }

        [Test]
        public void 运行时工厂缺少端点时应明确返回未配置()
        {
            var identity = new BuildIdentity("stage6-runtime", "resource", "code", "test");
            var log = new RecordingLogService(identity);
            var result = TgfRuntimeNetworkFactory.CreateFromSources(
                new[] { "Framework.exe" },
                null,
                identity,
                RuntimePlatformId.Editor,
                log);

            Assert.That(result.Status, Is.EqualTo(TgfRuntimeNetworkFactoryStatus.NotConfigured));
            Assert.That(result.IsConfigured, Is.False);
            Assert.That(result.EndpointSource, Is.EqualTo(TgfRuntimeEndpointSource.None));
            Assert.That(result.Service, Is.Null);
            Assert.That(result.Options, Is.Null);
            Assert.That(result.Diagnostic, Does.Contain("未配置"));
            Assert.That(log.Events.Any(value =>
                value.Severity == LogSeverity.Warning && value.Message.Contains("未配置")), Is.True);
        }

        [Test]
        public void 运行时工厂应优先命令行并使用固定真实服务参数()
        {
            var identity = new BuildIdentity("stage6-runtime-build", "resource", "code", "test");
            var log = new RecordingLogService(identity);
            var commandEndpoint = "wss://command.example.invalid/ws";
            var result = TgfRuntimeNetworkFactory.CreateFromSources(
                new[] { "Framework.exe", "-tgfServerEndpoint", commandEndpoint },
                "ws://environment.example.invalid/ws",
                identity,
                RuntimePlatformId.Android,
                log,
                new MemoryCredentialProvider());

            using (result.Service)
            {
                Assert.That(result.Status, Is.EqualTo(TgfRuntimeNetworkFactoryStatus.Configured));
                Assert.That(result.IsConfigured, Is.True);
                Assert.That(result.EndpointSource, Is.EqualTo(TgfRuntimeEndpointSource.CommandLine));
                Assert.That(result.Options.Endpoint.AbsoluteUri, Is.EqualTo(commandEndpoint));
                Assert.That(result.Options.ClientBuild, Is.EqualTo(identity.Build));
                Assert.That(result.Options.Platform, Is.EqualTo("android"));
                Assert.That(
                    result.Options.RequestTimeout,
                    Is.EqualTo(TimeSpan.FromMilliseconds(TgfRuntimeNetworkFactory.RequestTimeoutMilliseconds)));
                Assert.That(
                    result.Options.InitialReconnectDelay,
                    Is.EqualTo(TimeSpan.FromMilliseconds(TgfRuntimeNetworkFactory.InitialReconnectDelayMilliseconds)));
                Assert.That(
                    result.Options.MaximumReconnectDelay,
                    Is.EqualTo(TimeSpan.FromMilliseconds(TgfRuntimeNetworkFactory.MaximumReconnectDelayMilliseconds)));
                Assert.That(
                    result.Options.MaximumReconnectAttempts,
                    Is.EqualTo(TgfRuntimeNetworkFactory.MaximumReconnectAttempts));
                Assert.That(result.Options.MaximumFrameBytes, Is.EqualTo(TgfRuntimeNetworkFactory.MaximumFrameBytes));
                Assert.That(result.Options.HeartbeatInterval, Is.EqualTo(
                    TimeSpan.FromMilliseconds(TgfCompiledProtocol.Current.HeartbeatIntervalMilliseconds)));
                Assert.That(result.Options.HeartbeatTimeout, Is.EqualTo(
                    TimeSpan.FromMilliseconds(TgfCompiledProtocol.Current.HeartbeatTimeoutMilliseconds)));
                Assert.That(result.Service, Is.InstanceOf<ITgfHttpClient>());
            }

            var logText = string.Join("\n", log.Events.Select(value => value.Message));
            Assert.That(logText, Does.Not.Contain("command.example.invalid"));
            Assert.That(logText, Does.Not.Contain("environment.example.invalid"));
            Assert.That(logText, Does.Contain(TgfLogRedactor.RedactedEndpoint));
        }

        [Test]
        public void HTTP边界必须拒绝非法端点并区分调用方取消()
        {
            var transport = new UnityWebRequestHttpTransport();
            Assert.ThrowsAsync<ArgumentException>(async () => await transport.PostProtobufAsync(
                new Uri("ftp://example.invalid/request"),
                Array.Empty<byte>(),
                null,
                TimeSpan.FromSeconds(1),
                CancellationToken.None));

            using (var cancellation = new CancellationTokenSource())
            {
                cancellation.Cancel();
                var exception = Assert.ThrowsAsync<TgfNetworkException>(async () =>
                    await transport.PostProtobufAsync(
                        new Uri("http://127.0.0.1:1/request"),
                        Array.Empty<byte>(),
                        null,
                        TimeSpan.FromSeconds(5),
                        cancellation.Token));
                Assert.That(exception.Failure.Category, Is.EqualTo(TgfFailureCategory.Cancelled));
            }
        }

        [Test]
        public void 运行时工厂无命令行时应读取进程环境端点()
        {
            var identity = new BuildIdentity("stage6-runtime", "resource", "code", "test");
            var log = new RecordingLogService(identity);
            var result = TgfRuntimeNetworkFactory.CreateFromSources(
                new[] { "Framework.exe" },
                "ws://environment.example.invalid/ws",
                identity,
                RuntimePlatformId.WebGL,
                log,
                new MemoryCredentialProvider());

            using (result.Service)
            {
                Assert.That(result.IsConfigured, Is.True);
                Assert.That(result.EndpointSource, Is.EqualTo(TgfRuntimeEndpointSource.ProcessEnvironment));
                Assert.That(result.Options.Platform, Is.EqualTo("webgl"));
            }
        }

        [Test]
        public void 运行时工厂无进程覆盖时应使用BuildManifest端点()
        {
            var identity = new BuildIdentity("stage6-runtime", "resource", "code", "test");
            var log = new RecordingLogService(identity);
            var result = TgfRuntimeNetworkFactory.CreateFromSources(
                new[] { "Framework.exe" },
                null,
                "wss://manifest.example.invalid/ws",
                identity,
                RuntimePlatformId.Windows,
                log,
                new MemoryCredentialProvider());

            using (result.Service)
            {
                Assert.That(result.IsConfigured, Is.True);
                Assert.That(result.EndpointSource, Is.EqualTo(TgfRuntimeEndpointSource.BuildManifest));
                Assert.That(result.Options.Platform, Is.EqualTo("windows"));
            }
        }

        [Test]
        public void 运行时工厂显式坏端点不得回退或泄露原值()
        {
            var identity = new BuildIdentity("stage6-runtime", "resource", "code", "test");
            var log = new RecordingLogService(identity);
            var privateEndpoint = "https://private" + ".example.invalid/ws";
            var result = TgfRuntimeNetworkFactory.CreateFromSources(
                new[] { "Framework.exe", "-tgfServerEndpoint", privateEndpoint },
                "wss://fallback.example.invalid/ws",
                identity,
                RuntimePlatformId.Windows,
                log);

            Assert.That(result.Status, Is.EqualTo(TgfRuntimeNetworkFactoryStatus.InvalidConfiguration));
            Assert.That(result.EndpointSource, Is.EqualTo(TgfRuntimeEndpointSource.CommandLine));
            Assert.That(result.Service, Is.Null);
            Assert.That(result.Diagnostic, Does.Not.Contain("private.example.invalid"));
            Assert.That(string.Join("\n", log.Events.Select(value => value.Message)),
                Does.Not.Contain("private.example.invalid"));
        }

        [Test]
        public void 运行时工厂配置端点但缺少凭据提供器时必须失败关闭()
        {
            var identity = new BuildIdentity("stage6-runtime", "resource", "code", "test");
            var log = new RecordingLogService(identity);
            var result = TgfRuntimeNetworkFactory.CreateFromSources(
                new[] { "Framework.exe" },
                "wss://server.example.invalid/ws",
                string.Empty,
                identity,
                RuntimePlatformId.Android,
                log,
                null);

            Assert.That(result.Status, Is.EqualTo(TgfRuntimeNetworkFactoryStatus.InvalidConfiguration));
            Assert.That(result.Service, Is.Null);
            Assert.That(result.Diagnostic, Does.Contain("凭据提供器"));
        }

        [Test]
        public void 正式环境端点必须使用Wss且平台凭据可通过注册表注入()
        {
            var manifest = new BuildManifestDocument
            {
                serverEnvironment = "Production",
            };
            var identity = new BuildIdentity("stage6-runtime", "release", manifest);
            var log = new RecordingLogService(identity);
            var credentialProvider = new MemoryCredentialProvider();
            var rejected = TgfRuntimeNetworkFactory.CreateFromSources(
                Array.Empty<string>(),
                "ws://server.example.invalid/ws",
                string.Empty,
                identity,
                RuntimePlatformId.WebGL,
                log,
                credentialProvider);
            Assert.That(rejected.Status, Is.EqualTo(TgfRuntimeNetworkFactoryStatus.InvalidConfiguration));

            using (TgfRuntimeCredentialProviderRegistry.Register(credentialProvider))
            {
                var accepted = TgfRuntimeNetworkFactory.CreateFromSources(
                    Array.Empty<string>(),
                    "wss://server.example.invalid/ws",
                    identity,
                    RuntimePlatformId.WebGL,
                    log);
                using (accepted.Service)
                {
                    Assert.That(accepted.Status, Is.EqualTo(TgfRuntimeNetworkFactoryStatus.Configured));
                }
            }
        }

        private static NetworkFixture CreateConnectedFixture(
            bool bufferEcho,
            int reconnectAttempts = 1)
        {
            var transport = new FakeTgfWebSocketTransport();
            var server = new ScriptedTgfServer(transport) { BufferEcho = bufferEcho };
            return new NetworkFixture(transport, server, CreateClient(transport, reconnectAttempts));
        }

        private static TgfNetworkClient CreateClient(
            FakeTgfWebSocketTransport transport,
            int reconnectAttempts = 1,
            TimeSpan? heartbeatInterval = null,
            TimeSpan? heartbeatTimeout = null)
        {
            var options = new TgfConnectionOptions(
                new Uri("ws://127.0.0.1:8082/ws"),
                "stage6-unit-tests",
                "editor",
                TimeSpan.FromSeconds(1),
                TimeSpan.FromMilliseconds(1),
                TimeSpan.FromMilliseconds(4),
                reconnectAttempts,
                1024 * 1024,
                heartbeatInterval ?? TimeSpan.FromHours(1),
                heartbeatTimeout ?? TimeSpan.FromSeconds(1));
            return new TgfNetworkClient(
                transport,
                new MemoryCredentialProvider(),
                options,
                new FixedTimeSource(),
                new TaskTgfDelayScheduler(),
                NullTgfNetworkLogSink.Instance,
                new SynchronizationContextTgfCallbackDispatcher(null));
        }

        private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
        {
            var stopwatch = Stopwatch.StartNew();
            while (!condition())
            {
                if (stopwatch.Elapsed > timeout)
                {
                    Assert.Fail("等待异步网络条件超时。");
                }
                await Task.Delay(1);
            }
        }

        private sealed class NetworkFixture
        {
            public NetworkFixture(FakeTgfWebSocketTransport transport, ScriptedTgfServer server, TgfNetworkClient client)
            {
                Transport = transport;
                Server = server;
                Client = client;
            }

            public FakeTgfWebSocketTransport Transport { get; }

            public ScriptedTgfServer Server { get; }

            public TgfNetworkClient Client { get; }
        }

        private sealed class MemoryCredentialProvider : ITgfCredentialProvider
        {
            public Task<TgfCredential> AcquireAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(new TgfCredential("单元测试用户", "仅用于内存的单元测试值"));
            }
        }

        private sealed class FixedTimeSource : ITgfTimeSource
        {
            public long UtcNowUnixMilliseconds => 123456789L;
        }

        private sealed class RecordingLogService : ILogService
        {
            public RecordingLogService(BuildIdentity identity)
            {
                Identity = identity;
            }

            public BuildIdentity Identity { get; }

            public List<StructuredLogEvent> Events { get; } = new List<StructuredLogEvent>();

            public void Write(StructuredLogEvent logEvent)
            {
                Events.Add(logEvent);
            }

            public void Trace(string category, string operation, string message, string correlationId = "")
            {
                Write(new StructuredLogEvent(LogSeverity.Trace, category, operation, message, correlationId));
            }

            public void Information(string category, string operation, string message, string correlationId = "")
            {
                Write(new StructuredLogEvent(LogSeverity.Information, category, operation, message, correlationId));
            }

            public void Warning(string category, string operation, string message, string correlationId = "")
            {
                Write(new StructuredLogEvent(LogSeverity.Warning, category, operation, message, correlationId));
            }

            public void Error(Exception exception, string category, string operation, string correlationId = "")
            {
                Write(new StructuredLogEvent(
                    LogSeverity.Error,
                    category,
                    operation,
                    exception == null ? string.Empty : exception.Message,
                    correlationId,
                    exception));
            }
        }

        private sealed class ScriptedTgfServer
        {
            private readonly FakeTgfWebSocketTransport transport;
            private ulong pushSequence;
            private int authenticationCount;

            public ScriptedTgfServer(FakeTgfWebSocketTransport transport)
            {
                this.transport = transport;
                ManifestSha256 = TgfCompiledProtocol.Current.ManifestSha256;
                NegotiatedProtocolVersion = (uint)TgfCompiledProtocol.Current.ProtocolVersion;
                RespondToHeartbeat = true;
                transport.RequestReceived = HandleRequestAsync;
            }

            public string ManifestSha256 { get; set; }

            public uint NegotiatedProtocolVersion { get; set; }

            public bool RespondToHeartbeat { get; set; }

            public bool BufferEcho { get; set; }

            public int AuthenticationErrorCode { get; set; }

            public int HeartbeatRequestCount { get; private set; }

            public List<FakeRequest> BufferedEchoRequests { get; } = new List<FakeRequest>();

            public List<string> AuthenticationResumeTokens { get; } = new List<string>();

            public void RespondEcho(FakeRequest request)
            {
                var value = EchoRequest.Parser.ParseFrom(request.Payload);
                Respond(request, new EchoResponse
                {
                    Result = Ok(),
                    RequestId = value.RequestId,
                    Payload = value.Payload,
                    ServerUnixMs = 123456789L,
                });
            }

            public void RespondGateBusy(FakeRequest request)
            {
                // tgf v2.2.0 的真实 replyGateBusy 使用 nil data，只在 WSResponse.code 写入 -429。
                transport.EmitResponse(
                    request.Route,
                    Array.Empty<byte>(),
                    request.RequestId,
                    TgfProtocolErrorCodes.TgfGateBusy,
                    false);
            }

            public void EmitNotification(ulong sequence, string content)
            {
                transport.EmitResponse(
                    TgfProtocolCatalog.GameNotificationPush.Route,
                    new NotificationPush
                    {
                        Sequence = sequence,
                        Content = content,
                        ServerUnixMs = 123456789L,
                    }.ToByteArray(),
                    0,
                    0,
                    false);
            }

            private Task HandleRequestAsync(FakeRequest request)
            {
                switch (request.Route)
                {
                    case "session.Handshake":
                        var handshakeRequest = HandshakeRequest.Parser.ParseFrom(request.Payload);
                        Respond(request, new HandshakeResponse
                        {
                            Result = Ok(),
                            NegotiatedProtocolVersion = this.NegotiatedProtocolVersion,
                            MinimumCompatibleProtocolVersion = (uint)TgfCompiledProtocol.Current.MinimumCompatibleProtocolVersion,
                            ManifestSha256 = ManifestSha256,
                            TgfVersion = TgfCompiledProtocol.Current.TgfVersion,
                            ServerUnixMs = 123456789L,
                            HeartbeatIntervalMs = (uint)TgfCompiledProtocol.Current.HeartbeatIntervalMilliseconds,
                            HeartbeatTimeoutMs = (uint)TgfCompiledProtocol.Current.HeartbeatTimeoutMilliseconds,
                            ClientNonce = handshakeRequest.ClientNonce,
                        });
                        break;
                    case "session.Authenticate":
                        var authentication = AuthenticateRequest.Parser.ParseFrom(request.Payload);
                        AuthenticationResumeTokens.Add(authentication.ResumeToken);
                        authenticationCount++;
                        var authenticationResult = AuthenticationErrorCode == 0
                            ? Ok()
                            : new Result
                            {
                                Code = (ErrorCode)AuthenticationErrorCode,
                                Message = "测试鉴权被拒绝",
                            };
                        Respond(request, new AuthenticateResponse
                        {
                            Result = authenticationResult,
                            UserId = authentication.UserId,
                            ResumeToken = "内存恢复值-" + authenticationCount,
                            AuthenticatedUnixMs = 123456789L,
                        }, AuthenticationErrorCode);
                        break;
                    case "session.Heartbeat":
                        HeartbeatRequestCount++;
                        if (RespondToHeartbeat)
                        {
                            var heartbeat = HeartbeatRequest.Parser.ParseFrom(request.Payload);
                            Respond(request, new HeartbeatResponse
                            {
                                Result = Ok(),
                                Sequence = heartbeat.Sequence,
                                ClientUnixMs = heartbeat.ClientUnixMs,
                                ServerUnixMs = 123456789L,
                            });
                        }
                        break;
                    case "game.Echo":
                        if (BufferEcho)
                        {
                            BufferedEchoRequests.Add(request);
                        }
                        else
                        {
                            RespondEcho(request);
                        }
                        break;
                    default:
                        throw new InvalidOperationException("测试服务器收到未支持路由：" + request.Route);
                }

                return Task.CompletedTask;
            }

            private void Respond(FakeRequest request, IMessage response, int code = 0)
            {
                transport.EmitResponse(request.Route, response.ToByteArray(), request.RequestId, code, false);
            }

            private static Result Ok()
            {
                return new Result { Code = ErrorCode.Ok };
            }
        }

        private sealed class FakeTgfWebSocketTransport : ITgfWebSocketTransport
        {
            private readonly TgfWebSocketEnvelopeCodec codec = new TgfWebSocketEnvelopeCodec(1024 * 1024);
            private bool disposed;

            public TgfWebSocketTransportState State { get; private set; }

            public int ConnectCount { get; private set; }

            public int CloseCount { get; private set; }

            public bool BlockEchoSend { get; set; }

            public bool FailConnectionsAfterFirst { get; set; }

            public Func<FakeRequest, Task> RequestReceived { get; set; }

            public event Action<byte[]> BinaryMessageReceived;

            public event Action<Exception> Closed;

            public Task ConnectAsync(Uri endpoint, TimeSpan keepAliveInterval, int maximumFrameBytes, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (disposed)
                {
                    throw new ObjectDisposedException(nameof(FakeTgfWebSocketTransport));
                }
                ConnectCount++;
                if (FailConnectionsAfterFirst && ConnectCount > 1)
                {
                    State = TgfWebSocketTransportState.Closed;
                    throw new IOException("模拟重连失败");
                }
                State = TgfWebSocketTransportState.Open;
                return Task.CompletedTask;
            }

            public async Task SendAsync(byte[] payload, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (State != TgfWebSocketTransportState.Open)
                {
                    throw new InvalidOperationException("测试 WebSocket 未连接。");
                }
                var request = FakeRequest.Decode(payload);
                if (BlockEchoSend && request.Route == TgfProtocolCatalog.GameEcho.Route)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }
                if (RequestReceived != null)
                {
                    await RequestReceived(request);
                }
            }

            public Task CloseAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (State == TgfWebSocketTransportState.Closed)
                {
                    return Task.CompletedTask;
                }
                CloseCount++;
                State = TgfWebSocketTransportState.Closed;
                Closed?.Invoke(null);
                return Task.CompletedTask;
            }

            public void Drop(Exception error)
            {
                State = TgfWebSocketTransportState.Closed;
                Closed?.Invoke(error);
            }

            public void EmitResponse(string route, byte[] payload, int requestId, int code, bool compressed)
            {
                BinaryMessageReceived?.Invoke(codec.EncodeResponseForTesting(route, payload, requestId, code, compressed));
            }

            public void Dispose()
            {
                disposed = true;
                State = TgfWebSocketTransportState.Closed;
            }
        }

        private sealed class FakeRequest
        {
            private FakeRequest(string route, byte[] payload, int requestId)
            {
                Route = route;
                Payload = payload;
                RequestId = requestId;
            }

            public string Route { get; }

            public byte[] Payload { get; }

            public int RequestId { get; }

            public static FakeRequest Decode(byte[] frame)
            {
                var input = new CodedInputStream(frame);
                var module = string.Empty;
                var method = string.Empty;
                var payload = Array.Empty<byte>();
                var requestId = 0;
                uint tag;
                while ((tag = input.ReadTag()) != 0)
                {
                    switch (WireFormat.GetTagFieldNumber(tag))
                    {
                        case 1:
                            module = input.ReadString();
                            break;
                        case 2:
                            method = input.ReadString();
                            break;
                        case 3:
                            payload = input.ReadBytes().ToByteArray();
                            break;
                        case 4:
                            requestId = input.ReadInt32();
                            break;
                        default:
                            input.SkipLastField();
                            break;
                    }
                }
                return new FakeRequest(module + "." + method, payload, requestId);
            }
        }
    }
}
