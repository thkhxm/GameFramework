using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Framework.Network.Protocol.Generated;
using Google.Protobuf;
using Google.Protobuf.Reflection;
using TGF.Game.Network.Contracts;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// TGF 会话客户端负责包络关联、清单握手、鉴权、应用心跳、重连和推送路由。
    /// </summary>
    public sealed class TgfNetworkClient : ITgfNetworkClient, IDisposable
    {
        private readonly object stateSync = new object();
        private readonly object pendingSync = new object();
        private readonly object subscriptionsSync = new object();
        private readonly object reconnectSync = new object();
        private readonly SemaphoreSlim lifecycleGate = new SemaphoreSlim(1, 1);
        private readonly Dictionary<int, PendingCall> pendingCalls = new Dictionary<int, PendingCall>();
        private readonly Dictionary<string, List<PushSubscription>> subscriptions = new Dictionary<string, List<PushSubscription>>(StringComparer.Ordinal);
        private readonly ITgfWebSocketTransport transport;
        private readonly ITgfCredentialProvider credentialProvider;
        private readonly TgfConnectionOptions options;
        private readonly TgfWebSocketEnvelopeCodec envelopeCodec;
        private readonly ITgfTimeSource timeSource;
        private readonly ITgfDelayScheduler delayScheduler;
        private readonly ITgfNetworkLogSink log;
        private readonly ITgfCallbackDispatcher callbackDispatcher;

        private TgfNetworkSessionState state;
        private CancellationTokenSource heartbeatCancellation;
        private CancellationTokenSource reconnectCancellation;
        private Task reconnectTask = Task.CompletedTask;
        private string resumeToken = string.Empty;
        private int nextRequestId;
        private long heartbeatSequence;
        private bool intentionalDisconnect;
        private bool connectedOnce;
        private bool disposed;

        public TgfNetworkClient(
            ITgfWebSocketTransport transport,
            ITgfCredentialProvider credentialProvider,
            TgfConnectionOptions options,
            ITgfTimeSource timeSource = null,
            ITgfDelayScheduler delayScheduler = null,
            ITgfNetworkLogSink log = null,
            ITgfCallbackDispatcher callbackDispatcher = null)
        {
            this.transport = transport ?? throw new ArgumentNullException(nameof(transport));
            this.credentialProvider = credentialProvider ?? throw new ArgumentNullException(nameof(credentialProvider));
            this.options = options ?? throw new ArgumentNullException(nameof(options));
            this.timeSource = timeSource ?? new SystemTgfTimeSource();
            this.delayScheduler = delayScheduler ?? new TaskTgfDelayScheduler();
            this.log = log ?? NullTgfNetworkLogSink.Instance;
            this.callbackDispatcher = callbackDispatcher ?? new SynchronizationContextTgfCallbackDispatcher(SynchronizationContext.Current);
            envelopeCodec = new TgfWebSocketEnvelopeCodec(options.MaximumFrameBytes);
            state = TgfNetworkSessionState.Disconnected;
            transport.BinaryMessageReceived += HandleBinaryMessage;
            transport.Closed += HandleTransportClosed;
        }

        public TgfNetworkSessionState State
        {
            get
            {
                lock (stateSync)
                {
                    return state;
                }
            }
        }

        public event Action<TgfNetworkSessionState> StateChanged;

        public async Task ConnectAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            await lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (State == TgfNetworkSessionState.Connected)
                {
                    return;
                }

                intentionalDisconnect = false;
                CancelReconnect();
                SetState(TgfNetworkSessionState.Connecting);
                try
                {
                    await OpenSessionAsync(cancellationToken).ConfigureAwait(false);
                    connectedOnce = true;
                    SetState(TgfNetworkSessionState.Connected);
                    StartHeartbeat();
                    SafeInformation("连接", "TGF 会话已建立，端点=" + TgfLogRedactor.RedactEndpoint(options.Endpoint));
                }
                catch (TgfNetworkException)
                {
                    await SafeCloseTransportAsync(CancellationToken.None).ConfigureAwait(false);
                    SetState(TgfNetworkSessionState.Faulted);
                    throw;
                }
                catch (OperationCanceledException)
                {
                    await SafeCloseTransportAsync(CancellationToken.None).ConfigureAwait(false);
                    SetState(TgfNetworkSessionState.Disconnected);
                    throw;
                }
                catch (Exception exception)
                {
                    await SafeCloseTransportAsync(CancellationToken.None).ConfigureAwait(false);
                    SetState(TgfNetworkSessionState.Faulted);
                    throw new TgfNetworkException(TgfNetworkFailure.Transport(SafeExceptionMessage(exception, "TGF 会话连接失败。")));
                }
            }
            finally
            {
                lifecycleGate.Release();
            }
        }

        public async Task DisconnectAsync(CancellationToken cancellationToken)
        {
            ThrowIfDisposed();
            await lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                intentionalDisconnect = true;
                CancelReconnect();
                StopHeartbeat();
                if (State == TgfNetworkSessionState.Disconnected)
                {
                    resumeToken = string.Empty;
                    return;
                }

                SetState(TgfNetworkSessionState.Disconnecting);
                FailAllPending(TgfNetworkFailure.Cancelled("连接已由客户端主动断开。"));
                await SafeCloseTransportAsync(cancellationToken).ConfigureAwait(false);
                resumeToken = string.Empty;
                SetState(TgfNetworkSessionState.Disconnected);
            }
            finally
            {
                lifecycleGate.Release();
            }
        }

        public Task<TgfCallResult<TResponse>> CallAsync<TRequest, TResponse>(
            TgfRequestRoute route,
            TRequest request,
            MessageParser<TResponse> responseParser,
            TimeSpan timeout,
            CancellationToken cancellationToken)
            where TRequest : class, IMessage<TRequest>
            where TResponse : class, IMessage<TResponse>
        {
            ThrowIfDisposed();
            if (State != TgfNetworkSessionState.Connected)
            {
                return Task.FromResult(TgfCallResult<TResponse>.Failed(TgfNetworkFailure.Transport("TGF 会话尚未连接。")));
            }

            return CallCoreAsync(route, request, responseParser, timeout, cancellationToken);
        }

        public IDisposable Subscribe<TMessage>(
            TgfPushRoute route,
            MessageParser<TMessage> parser,
            Action<TMessage> handler)
            where TMessage : class, IMessage<TMessage>
        {
            ThrowIfDisposed();
            if (route == null)
            {
                throw new ArgumentNullException(nameof(route));
            }
            if (parser == null)
            {
                throw new ArgumentNullException(nameof(parser));
            }
            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            var subscription = new PushSubscription(
                route.Route,
                bytes => parser.ParseFrom(bytes),
                message => handler((TMessage)message),
                RemoveSubscription);
            lock (subscriptionsSync)
            {
                if (!subscriptions.TryGetValue(route.Route, out var routeSubscriptions))
                {
                    routeSubscriptions = new List<PushSubscription>();
                    subscriptions.Add(route.Route, routeSubscriptions);
                }
                routeSubscriptions.Add(subscription);
            }

            return subscription;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            intentionalDisconnect = true;
            CancelReconnect();
            StopHeartbeat();
            FailAllPending(TgfNetworkFailure.Cancelled("网络客户端已释放。"));
            transport.BinaryMessageReceived -= HandleBinaryMessage;
            transport.Closed -= HandleTransportClosed;
            transport.Dispose();
            resumeToken = string.Empty;
            SetState(TgfNetworkSessionState.Disconnected);
            lifecycleGate.Dispose();
        }

        private async Task OpenSessionAsync(CancellationToken cancellationToken)
        {
            await transport.ConnectAsync(options.Endpoint, options.HeartbeatInterval, options.MaximumFrameBytes, cancellationToken).ConfigureAwait(false);
            SetState(State == TgfNetworkSessionState.Reconnecting
                ? TgfNetworkSessionState.Reconnecting
                : TgfNetworkSessionState.Handshaking);

            var nonce = new byte[16];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(nonce);
            }
            var handshakeRequest = new HandshakeRequest
            {
                ProtocolVersion = checked((uint)TgfCompiledProtocol.Current.ProtocolVersion),
                ClientBuild = options.ClientBuild,
                Platform = options.Platform,
                ManifestSha256 = TgfCompiledProtocol.Current.ManifestSha256,
                ClientNonce = ByteString.CopyFrom(nonce),
            };
            var handshake = await CallCoreAsync(
                TgfProtocolCatalog.SessionHandshake,
                handshakeRequest,
                HandshakeResponse.Parser,
                options.RequestTimeout,
                cancellationToken).ConfigureAwait(false);
            if (!handshake.IsSuccess)
            {
                throw new TgfNetworkException(handshake.Failure);
            }
            ValidateHandshake(handshake.Value, nonce);

            if (State != TgfNetworkSessionState.Reconnecting)
            {
                SetState(TgfNetworkSessionState.Authenticating);
            }

            using (var credential = await credentialProvider.AcquireAsync(cancellationToken).ConfigureAwait(false))
            {
                var authenticationRequest = new AuthenticateRequest
                {
                    UserId = credential.UserId,
                    LoginToken = credential.CopyLoginToken(),
                    ResumeToken = resumeToken,
                };
                TgfCallResult<AuthenticateResponse> authentication;
                try
                {
                    authentication = await CallCoreAsync(
                        TgfProtocolCatalog.SessionAuthenticate,
                        authenticationRequest,
                        AuthenticateResponse.Parser,
                        options.RequestTimeout,
                        cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    authenticationRequest.LoginToken = string.Empty;
                    authenticationRequest.ResumeToken = string.Empty;
                }

                if (!authentication.IsSuccess)
                {
                    throw new TgfNetworkException(authentication.Failure);
                }
                if (!string.Equals(authentication.Value.UserId, credential.UserId, StringComparison.Ordinal) ||
                    string.IsNullOrWhiteSpace(authentication.Value.ResumeToken))
                {
                    throw new TgfNetworkException(new TgfNetworkFailure(
                        0,
                        TgfFailureCategory.ProtocolCompatibility,
                        "鉴权响应用户标识或恢复令牌不合法。",
                        false));
                }

                resumeToken = authentication.Value.ResumeToken;
                authentication.Value.ResumeToken = string.Empty;
            }
        }

        private async Task<TgfCallResult<TResponse>> CallCoreAsync<TRequest, TResponse>(
            TgfRequestRoute route,
            TRequest request,
            MessageParser<TResponse> responseParser,
            TimeSpan timeout,
            CancellationToken cancellationToken)
            where TRequest : class, IMessage<TRequest>
            where TResponse : class, IMessage<TResponse>
        {
            if (route == null)
            {
                throw new ArgumentNullException(nameof(route));
            }
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }
            if (responseParser == null)
            {
                throw new ArgumentNullException(nameof(responseParser));
            }
            if (timeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout));
            }

            var requestId = NextRequestId();
            var pending = new PendingCall(route.Route);
            lock (pendingSync)
            {
                pendingCalls.Add(requestId, pending);
            }

            using (var timeoutCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeoutCancellation.CancelAfter(timeout);
                using (timeoutCancellation.Token.Register(() => pending.Completion.TrySetCanceled()))
                {
                    try
                    {
                        var payload = request.ToByteArray();
                        var envelope = envelopeCodec.EncodeRequest(route.Route, payload, requestId);
                        // 请求超时覆盖发送与响应等待的完整生命周期，避免底层发送阻塞绕过超时边界。
                        await transport.SendAsync(envelope, timeoutCancellation.Token).ConfigureAwait(false);
                        var outcome = await pending.Completion.Task.ConfigureAwait(false);
                        if (outcome.Failure != null)
                        {
                            return TgfCallResult<TResponse>.Failed(outcome.Failure);
                        }

                        return DecodeCallResult(outcome.Frame, responseParser);
                    }
                    catch (OperationCanceledException)
                    {
                        return cancellationToken.IsCancellationRequested
                            ? TgfCallResult<TResponse>.Failed(TgfNetworkFailure.Cancelled("TGF 请求已取消。"))
                            : TgfCallResult<TResponse>.Failed(TgfNetworkFailure.Timeout("TGF 请求等待响应超时。"));
                    }
                    catch (Exception exception)
                    {
                        return TgfCallResult<TResponse>.Failed(TgfNetworkFailure.Transport(SafeExceptionMessage(exception, "TGF 请求发送失败。")));
                    }
                    finally
                    {
                        lock (pendingSync)
                        {
                            pendingCalls.Remove(requestId);
                        }
                    }
                }
            }
        }

        private static TgfCallResult<TResponse> DecodeCallResult<TResponse>(
            TgfWebSocketResponseFrame frame,
            MessageParser<TResponse> parser)
            where TResponse : class, IMessage<TResponse>
        {
            // tgf v2.2.0 的网关背压路径只写 WSResponse.code=-429，data 明确为空。
            // 该框架响应没有业务 protobuf，必须在业务解码前分类，不能误报为协议损坏。
            if (frame.Code == TgfProtocolErrorCodes.TgfGateBusy && frame.Data.Length == 0)
            {
                return TgfCallResult<TResponse>.Failed(
                    TgfNetworkFailure.FromProtocolCode(frame.Code, "TGF 网关繁忙，请按退避策略重试。"));
            }

            TResponse response;
            try
            {
                response = parser.ParseFrom(frame.Data);
            }
            catch (Exception exception)
            {
                return TgfCallResult<TResponse>.Failed(new TgfNetworkFailure(
                    0,
                    TgfFailureCategory.ProtocolCompatibility,
                    SafeExceptionMessage(exception, "响应 protobuf 负载无法解码。"),
                    false));
            }

            var knownResult = TryGetResult(response, out var payloadCode, out var payloadMessage, out var resultPresent);
            if (knownResult && !resultPresent)
            {
                return TgfCallResult<TResponse>.Failed(new TgfNetworkFailure(
                    0,
                    TgfFailureCategory.ProtocolCompatibility,
                    "响应负载缺少 Result。",
                    false));
            }
            if (knownResult && payloadCode != frame.Code)
            {
                return TgfCallResult<TResponse>.Failed(new TgfNetworkFailure(
                    0,
                    TgfFailureCategory.ProtocolCompatibility,
                    "WSResponse.code 与响应 Result.code 不一致。",
                    false));
            }
            if (frame.Code != 0)
            {
                var failure = TgfNetworkFailure.FromProtocolCode(
                    frame.Code, string.IsNullOrEmpty(payloadMessage) ? "TGF 请求被服务器拒绝。" : payloadMessage);
                if (!knownResult && frame.Code > 0)
                {
                    var code = response.Descriptor.FindFieldByName("code");
                    if (code != null && !code.IsRepeated &&
                        (code.FieldType == FieldType.Int32 || code.FieldType == FieldType.Enum) &&
                        Convert.ToInt32(code.Accessor.GetValue(response)) == frame.Code)
                    {
                        return TgfCallResult<TResponse>.Failed(failure, response);
                    }
                }
                return TgfCallResult<TResponse>.Failed(failure);
            }

            return TgfCallResult<TResponse>.Succeeded(response);
        }

        private void HandleBinaryMessage(byte[] payload)
        {
            TgfWebSocketResponseFrame frame;
            try
            {
                frame = envelopeCodec.DecodeResponse(payload);
            }
            catch (Exception exception)
            {
                SafeError("响应解码", SafeExceptionMessage(exception, "TGF WebSocket 响应包络无法解码。"));
                _ = CloseAfterProtocolFaultAsync();
                return;
            }

            PendingCall pending = null;
            if (frame.RequestId > 0)
            {
                lock (pendingSync)
                {
                    pendingCalls.TryGetValue(frame.RequestId, out pending);
                }
            }
            if (pending != null)
            {
                if (!string.Equals(pending.Route, frame.MessageType, StringComparison.Ordinal))
                {
                    pending.Completion.TrySetResult(PendingOutcome.FromFailure(new TgfNetworkFailure(
                        0,
                        TgfFailureCategory.ProtocolCompatibility,
                        "响应路由与请求关联项不一致。",
                        false)));
                    return;
                }

                pending.Completion.TrySetResult(PendingOutcome.FromFrame(frame));
                return;
            }

            DispatchPush(frame);
        }

        private void DispatchPush(TgfWebSocketResponseFrame frame)
        {
            PushSubscription[] routeSubscriptions;
            lock (subscriptionsSync)
            {
                if (!subscriptions.TryGetValue(frame.MessageType, out var values) || values.Count == 0)
                {
                    SafeWarning("推送路由", "收到未注册的 TGF 推送路由：" + frame.MessageType);
                    return;
                }
                routeSubscriptions = values.ToArray();
            }

            if (frame.Code != 0)
            {
                var failure = TgfNetworkFailure.FromProtocolCode(frame.Code, "TGF 推送携带非零状态码。");
                SafeWarning("推送路由", failure.Category + "，code=" + failure.Code);
                return;
            }

            foreach (var subscription in routeSubscriptions)
            {
                try
                {
                    var message = subscription.Parse(frame.Data);
                    callbackDispatcher.Dispatch(() =>
                    {
                        try
                        {
                            subscription.Invoke(message);
                        }
                        catch (Exception exception)
                        {
                            SafeError("推送路由", SafeExceptionMessage(exception, "TGF 推送订阅者执行失败。"));
                        }
                    });
                }
                catch (Exception exception)
                {
                    SafeError("推送路由", SafeExceptionMessage(exception, "TGF 推送负载处理失败。"));
                }
            }
        }

        private void HandleTransportClosed(Exception error)
        {
            StopHeartbeat();
            FailAllPending(TgfNetworkFailure.Transport("TGF WebSocket 连接已中断。"));
            if (error != null)
            {
                SafeWarning("连接中断", SafeExceptionMessage(error, "TGF WebSocket 连接已中断。"));
            }

            if (disposed || intentionalDisconnect)
            {
                if (!disposed)
                {
                    SetState(TgfNetworkSessionState.Disconnected);
                }
                return;
            }
            if (!connectedOnce)
            {
                SetState(TgfNetworkSessionState.Faulted);
                return;
            }

            lock (reconnectSync)
            {
                if (!reconnectTask.IsCompleted)
                {
                    return;
                }
                reconnectCancellation = new CancellationTokenSource();
                reconnectTask = ReconnectLoopAsync(reconnectCancellation.Token);
            }
        }

        private async Task ReconnectLoopAsync(CancellationToken cancellationToken)
        {
            SetState(TgfNetworkSessionState.Reconnecting);
            for (var attempt = 1; attempt <= options.MaximumReconnectAttempts; attempt++)
            {
                try
                {
                    await delayScheduler.DelayAsync(GetReconnectDelay(attempt), cancellationToken).ConfigureAwait(false);
                    await lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        if (intentionalDisconnect || disposed)
                        {
                            return;
                        }

                        await OpenSessionAsync(cancellationToken).ConfigureAwait(false);
                        SetState(TgfNetworkSessionState.Connected);
                        StartHeartbeat();
                        SafeInformation("自动重连", "TGF 会话重连成功，次数=" + attempt + "，端点=" + TgfLogRedactor.RedactEndpoint(options.Endpoint));
                        return;
                    }
                    catch (Exception exception) when (!(exception is OperationCanceledException))
                    {
                        SafeWarning("自动重连", "第 " + attempt + " 次重连失败：" + SafeExceptionMessage(exception, "连接失败。"));
                        await SafeCloseTransportAsync(CancellationToken.None).ConfigureAwait(false);
                    }
                    finally
                    {
                        lifecycleGate.Release();
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            if (!intentionalDisconnect && !disposed)
            {
                SetState(TgfNetworkSessionState.Faulted);
                SafeError("自动重连", "达到最大重连次数，TGF 会话进入故障状态。");
            }
        }

        private void StartHeartbeat()
        {
            StopHeartbeat();
            heartbeatCancellation = new CancellationTokenSource();
            _ = HeartbeatLoopAsync(heartbeatCancellation.Token);
        }

        private async Task HeartbeatLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await delayScheduler.DelayAsync(options.HeartbeatInterval, cancellationToken).ConfigureAwait(false);
                    if (State != TgfNetworkSessionState.Connected)
                    {
                        return;
                    }

                    var sequence = unchecked((ulong)Interlocked.Increment(ref heartbeatSequence));
                    var result = await CallCoreAsync(
                        TgfProtocolCatalog.SessionHeartbeat,
                        new HeartbeatRequest
                        {
                            Sequence = sequence,
                            ClientUnixMs = timeSource.UtcNowUnixMilliseconds,
                        },
                        HeartbeatResponse.Parser,
                        options.HeartbeatTimeout,
                        cancellationToken).ConfigureAwait(false);
                    if (!result.IsSuccess || result.Value.Sequence != sequence)
                    {
                        SafeWarning("应用心跳", result.IsSuccess ? "心跳序列不一致。" : result.Failure.Category.ToString());
                        await CloseForHeartbeatFailureAsync().ConfigureAwait(false);
                        return;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception)
                {
                    SafeWarning("应用心跳", SafeExceptionMessage(exception, "心跳调用失败。"));
                    await CloseForHeartbeatFailureAsync().ConfigureAwait(false);
                    return;
                }
            }
        }

        private async Task CloseForHeartbeatFailureAsync()
        {
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                {
                    await transport.CloseAsync(timeout.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                HandleTransportClosed(new TimeoutException("应用心跳超时后关闭传输失败。"));
            }
        }

        private async Task CloseAfterProtocolFaultAsync()
        {
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                {
                    await transport.CloseAsync(timeout.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                HandleTransportClosed(new InvalidOperationException("协议故障后关闭传输失败。"));
            }
        }

        private async Task SafeCloseTransportAsync(CancellationToken cancellationToken)
        {
            try
            {
                await transport.CloseAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                SafeWarning("关闭连接", SafeExceptionMessage(exception, "关闭 TGF WebSocket 时发生异常。"));
            }
        }

        private void ValidateHandshake(HandshakeResponse response, byte[] nonce)
        {
            if (response.NegotiatedProtocolVersion != TgfCompiledProtocol.Current.ProtocolVersion ||
                response.MinimumCompatibleProtocolVersion > TgfCompiledProtocol.Current.ProtocolVersion ||
                !string.Equals(response.ManifestSha256, TgfCompiledProtocol.Current.ManifestSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(response.TgfVersion, TgfCompiledProtocol.Current.TgfVersion, StringComparison.Ordinal) ||
                !response.ClientNonce.Equals(ByteString.CopyFrom(nonce)) ||
                response.HeartbeatIntervalMs != TgfCompiledProtocol.Current.HeartbeatIntervalMilliseconds ||
                response.HeartbeatTimeoutMs != TgfCompiledProtocol.Current.HeartbeatTimeoutMilliseconds)
            {
                throw new TgfNetworkException(new TgfNetworkFailure(
                    TgfProtocolErrorCodes.ManifestMismatch,
                    TgfFailureCategory.ProtocolCompatibility,
                    "服务器握手能力与客户端锁定清单不一致。",
                    false));
            }
        }

        private static bool TryGetResult(IMessage response, out int code, out string message, out bool present)
        {
            Result result;
            switch (response)
            {
                case HandshakeResponse value:
                    result = value.Result;
                    break;
                case AuthenticateResponse value:
                    result = value.Result;
                    break;
                case HeartbeatResponse value:
                    result = value.Result;
                    break;
                case EchoResponse value:
                    result = value.Result;
                    break;
                case RequestPushResponse value:
                    result = value.Result;
                    break;
                default:
                    code = 0;
                    message = string.Empty;
                    present = false;
                    return false;
            }

            present = result != null;
            code = result == null ? 0 : (int)result.Code;
            message = result == null ? string.Empty : result.Message;
            return true;
        }

        private int NextRequestId()
        {
            int candidate;
            do
            {
                candidate = Interlocked.Increment(ref nextRequestId);
                if (candidate <= 0)
                {
                    Interlocked.CompareExchange(ref nextRequestId, 0, candidate);
                }
            }
            while (candidate <= 0);
            return candidate;
        }

        private TimeSpan GetReconnectDelay(int attempt)
        {
            var exponent = Math.Min(30, Math.Max(0, attempt - 1));
            var milliseconds = options.InitialReconnectDelay.TotalMilliseconds * Math.Pow(2, exponent);
            return TimeSpan.FromMilliseconds(Math.Min(milliseconds, options.MaximumReconnectDelay.TotalMilliseconds));
        }

        private void FailAllPending(TgfNetworkFailure failure)
        {
            PendingCall[] values;
            lock (pendingSync)
            {
                values = new PendingCall[pendingCalls.Count];
                pendingCalls.Values.CopyTo(values, 0);
                pendingCalls.Clear();
            }
            foreach (var pending in values)
            {
                pending.Completion.TrySetResult(PendingOutcome.FromFailure(failure));
            }
        }

        private void RemoveSubscription(PushSubscription subscription)
        {
            lock (subscriptionsSync)
            {
                if (!subscriptions.TryGetValue(subscription.Route, out var values))
                {
                    return;
                }
                values.Remove(subscription);
                if (values.Count == 0)
                {
                    subscriptions.Remove(subscription.Route);
                }
            }
        }

        private void StopHeartbeat()
        {
            var cancellation = Interlocked.Exchange(ref heartbeatCancellation, null);
            if (cancellation != null)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }
        }

        private void CancelReconnect()
        {
            var cancellation = Interlocked.Exchange(ref reconnectCancellation, null);
            if (cancellation != null)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }
        }

        private void SetState(TgfNetworkSessionState value)
        {
            lock (stateSync)
            {
                if (state == value)
                {
                    return;
                }
                state = value;
            }

            var handler = StateChanged;
            if (handler != null)
            {
                callbackDispatcher.Dispatch(() =>
                {
                    try
                    {
                        handler(value);
                    }
                    catch (Exception exception)
                    {
                        SafeError("状态通知", SafeExceptionMessage(exception, "网络状态订阅者执行失败。"));
                    }
                });
            }
        }

        private void SafeInformation(string operation, string message)
        {
            log.Information(operation, TgfLogRedactor.RedactSensitiveText(message));
        }

        private void SafeWarning(string operation, string message)
        {
            log.Warning(operation, TgfLogRedactor.RedactSensitiveText(message));
        }

        private void SafeError(string operation, string message)
        {
            log.Error(operation, TgfLogRedactor.RedactSensitiveText(message));
        }

        private static string SafeExceptionMessage(Exception exception, string fallback)
        {
            return TgfLogRedactor.RedactSensitiveText(
                exception == null || string.IsNullOrWhiteSpace(exception.Message) ? fallback : exception.Message);
        }

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(TgfNetworkClient));
            }
        }

        private sealed class PendingCall
        {
            public PendingCall(string route)
            {
                Route = route;
                Completion = new TaskCompletionSource<PendingOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            public string Route { get; }

            public TaskCompletionSource<PendingOutcome> Completion { get; }
        }

        private sealed class PendingOutcome
        {
            private PendingOutcome(TgfWebSocketResponseFrame frame, TgfNetworkFailure failure)
            {
                Frame = frame;
                Failure = failure;
            }

            public TgfWebSocketResponseFrame Frame { get; }

            public TgfNetworkFailure Failure { get; }

            public static PendingOutcome FromFrame(TgfWebSocketResponseFrame frame)
            {
                return new PendingOutcome(frame, null);
            }

            public static PendingOutcome FromFailure(TgfNetworkFailure failure)
            {
                return new PendingOutcome(null, failure);
            }
        }

        private sealed class PushSubscription : IDisposable
        {
            private readonly Func<byte[], object> parser;
            private readonly Action<object> handler;
            private readonly Action<PushSubscription> release;
            private int disposed;

            public PushSubscription(string route, Func<byte[], object> parser, Action<object> handler, Action<PushSubscription> release)
            {
                Route = route;
                this.parser = parser;
                this.handler = handler;
                this.release = release;
            }

            public string Route { get; }

            public object Parse(byte[] payload)
            {
                return parser(payload);
            }

            public void Invoke(object message)
            {
                if (Volatile.Read(ref disposed) == 0)
                {
                    handler(message);
                }
            }

            public void Dispose()
            {
                if (Interlocked.Exchange(ref disposed, 1) == 0)
                {
                    release(this);
                }
            }
        }
    }
}
