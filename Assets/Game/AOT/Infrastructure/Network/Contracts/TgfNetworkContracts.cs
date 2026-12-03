using System;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;

namespace TGF.Game.Network.Contracts
{
    public enum TgfNetworkSessionState
    {
        Disconnected = 0,
        Connecting = 1,
        Handshaking = 2,
        Authenticating = 3,
        Connected = 4,
        Reconnecting = 5,
        Disconnecting = 6,
        Faulted = 7,
    }

    public enum TgfFailureCategory
    {
        None = 0,
        Transport = 1,
        Timeout = 2,
        Cancelled = 3,
        Backpressure = 4,
        ProtocolCompatibility = 5,
        InvalidRequest = 6,
        Authentication = 7,
        NotFound = 8,
        Server = 9,
        UnknownFramework = 10,
        UnknownBusiness = 11,
    }

    public sealed class TgfNetworkFailure
    {
        public TgfNetworkFailure(int code, TgfFailureCategory category, string message, bool retryable)
        {
            Code = code;
            Category = category;
            Message = TgfLogRedactor.RedactSensitiveText(message ?? string.Empty);
            Retryable = retryable;
        }

        public int Code { get; }

        public TgfFailureCategory Category { get; }

        public string Message { get; }

        public bool Retryable { get; }

        public static TgfNetworkFailure FromProtocolCode(int code, string message)
        {
            switch (code)
            {
                case 0:
                    return null;
                case TgfProtocolErrorCodes.TgfGateBusy:
                    return new TgfNetworkFailure(code, TgfFailureCategory.Backpressure, message, true);
                case TgfProtocolErrorCodes.ProtocolVersionUnsupported:
                case TgfProtocolErrorCodes.ManifestMismatch:
                    return new TgfNetworkFailure(code, TgfFailureCategory.ProtocolCompatibility, message, false);
                case TgfProtocolErrorCodes.InvalidArgument:
                    return new TgfNetworkFailure(code, TgfFailureCategory.InvalidRequest, message, false);
                case TgfProtocolErrorCodes.AuthenticationFailed:
                case TgfProtocolErrorCodes.Unauthenticated:
                    return new TgfNetworkFailure(code, TgfFailureCategory.Authentication, message, false);
                case TgfProtocolErrorCodes.NotFound:
                    return new TgfNetworkFailure(code, TgfFailureCategory.NotFound, message, false);
                case TgfProtocolErrorCodes.Internal:
                    return new TgfNetworkFailure(code, TgfFailureCategory.Server, message, true);
                default:
                    return code < 0
                        ? new TgfNetworkFailure(code, TgfFailureCategory.UnknownFramework, message, true)
                        : new TgfNetworkFailure(code, TgfFailureCategory.UnknownBusiness, message, false);
            }
        }

        public static TgfNetworkFailure Transport(string message)
        {
            return new TgfNetworkFailure(0, TgfFailureCategory.Transport, message, true);
        }

        public static TgfNetworkFailure Timeout(string message)
        {
            return new TgfNetworkFailure(0, TgfFailureCategory.Timeout, message, true);
        }

        public static TgfNetworkFailure Cancelled(string message)
        {
            return new TgfNetworkFailure(0, TgfFailureCategory.Cancelled, message, false);
        }
    }

    public sealed class TgfNetworkException : Exception
    {
        public TgfNetworkException(TgfNetworkFailure failure)
            : base((failure ?? throw new ArgumentNullException(nameof(failure))).Message)
        {
            Failure = failure;
        }

        public TgfNetworkFailure Failure { get; }
    }

    public sealed class TgfCallResult<T>
    {
        private TgfCallResult(T value, TgfNetworkFailure failure, T errorResponse = default)
        {
            Value = value;
            Failure = failure;
            ErrorResponse = errorResponse;
        }

        public bool IsSuccess => Failure == null;

        public T Value { get; }

        public T ErrorResponse { get; }

        public TgfNetworkFailure Failure { get; }

        public static TgfCallResult<T> Succeeded(T value)
        {
            if (value == null)
            {
                throw new ArgumentNullException(nameof(value));
            }

            return new TgfCallResult<T>(value, null);
        }

        public static TgfCallResult<T> Failed(TgfNetworkFailure failure)
        {
            return Failed(failure, default);
        }

        public static TgfCallResult<T> Failed(TgfNetworkFailure failure, T errorResponse)
        {
            return new TgfCallResult<T>(default, failure ?? throw new ArgumentNullException(nameof(failure)), errorResponse);
        }
    }

    public sealed class TgfRequestRoute
    {
        public TgfRequestRoute(string route, int requestMessageId, int responseMessageId, bool requiresAuthentication)
        {
            Route = ValidateRoute(route);
            RequestMessageId = ValidateMessageId(requestMessageId, nameof(requestMessageId));
            ResponseMessageId = ValidateMessageId(responseMessageId, nameof(responseMessageId));
            RequiresAuthentication = requiresAuthentication;
        }

        public string Route { get; }

        public int RequestMessageId { get; }

        public int ResponseMessageId { get; }

        public bool RequiresAuthentication { get; }

        internal static string ValidateRoute(string route)
        {
            if (string.IsNullOrWhiteSpace(route))
            {
                throw new ArgumentException("TGF 路由不能为空。", nameof(route));
            }

            var separator = route.IndexOf('.');
            if (separator <= 0 || separator >= route.Length - 1 || route.IndexOf('.', separator + 1) >= 0)
            {
                throw new ArgumentException("TGF 路由必须采用 module.Method 格式。", nameof(route));
            }

            return route;
        }

        internal static int ValidateMessageId(int messageId, string parameterName)
        {
            if (messageId <= 0)
            {
                throw new ArgumentOutOfRangeException(parameterName, "稳定消息号必须为正整数。");
            }

            return messageId;
        }
    }

    public sealed class TgfPushRoute
    {
        public TgfPushRoute(string route, int messageId, bool requiresAuthentication)
        {
            Route = TgfRequestRoute.ValidateRoute(route);
            MessageId = TgfRequestRoute.ValidateMessageId(messageId, nameof(messageId));
            RequiresAuthentication = requiresAuthentication;
        }

        public string Route { get; }

        public int MessageId { get; }

        public bool RequiresAuthentication { get; }
    }

    /// <summary>
    /// 登录凭据租约把敏感字符限制在最短调用周期内；释放时会覆盖内部字符缓冲区。
    /// </summary>
    public sealed class TgfCredential : IDisposable
    {
        private char[] loginToken;

        public TgfCredential(string userId, string loginToken)
        {
            if (string.IsNullOrWhiteSpace(userId))
            {
                throw new ArgumentException("用户标识不能为空。", nameof(userId));
            }
            if (string.IsNullOrWhiteSpace(loginToken))
            {
                throw new ArgumentException("登录令牌不能为空。", nameof(loginToken));
            }

            UserId = userId;
            this.loginToken = loginToken.ToCharArray();
        }

        public string UserId { get; }

        public bool IsDisposed => loginToken == null;

        public string CopyLoginToken()
        {
            var characters = loginToken;
            if (characters == null)
            {
                throw new ObjectDisposedException(nameof(TgfCredential));
            }

            return new string(characters);
        }

        public void Dispose()
        {
            var characters = Interlocked.Exchange(ref loginToken, null);
            if (characters != null)
            {
                Array.Clear(characters, 0, characters.Length);
            }
        }

        public override string ToString()
        {
            return $"TgfCredential(UserId={UserId}, LoginToken=***)";
        }
    }

    public interface ITgfCredentialProvider
    {
        Task<TgfCredential> AcquireAsync(CancellationToken cancellationToken);
    }

    public sealed class TgfConnectionOptions
    {
        public TgfConnectionOptions(
            Uri endpoint,
            string clientBuild,
            string platform,
            TimeSpan requestTimeout,
            TimeSpan initialReconnectDelay,
            TimeSpan maximumReconnectDelay,
            int maximumReconnectAttempts,
            int maximumFrameBytes = 4 * 1024 * 1024,
            TimeSpan? heartbeatProbeInterval = null,
            TimeSpan? heartbeatResponseTimeout = null)
        {
            Endpoint = ValidateEndpoint(endpoint);
            ClientBuild = string.IsNullOrWhiteSpace(clientBuild)
                ? throw new ArgumentException("客户端构建标识不能为空。", nameof(clientBuild))
                : clientBuild;
            Platform = string.IsNullOrWhiteSpace(platform)
                ? throw new ArgumentException("平台标识不能为空。", nameof(platform))
                : platform;
            RequestTimeout = ValidatePositiveDuration(requestTimeout, nameof(requestTimeout));
            InitialReconnectDelay = ValidatePositiveDuration(initialReconnectDelay, nameof(initialReconnectDelay));
            MaximumReconnectDelay = ValidatePositiveDuration(maximumReconnectDelay, nameof(maximumReconnectDelay));
            if (maximumReconnectDelay < initialReconnectDelay)
            {
                throw new ArgumentException("最大重连延迟不能小于初始重连延迟。", nameof(maximumReconnectDelay));
            }
            if (maximumReconnectAttempts < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumReconnectAttempts), "最大重连次数不能为负数。");
            }
            if (maximumFrameBytes < 1024)
            {
                throw new ArgumentOutOfRangeException(nameof(maximumFrameBytes), "最大帧长度不能小于 1024 字节。");
            }

            MaximumReconnectAttempts = maximumReconnectAttempts;
            MaximumFrameBytes = maximumFrameBytes;
            HeartbeatInterval = ValidatePositiveDuration(
                heartbeatProbeInterval ?? TimeSpan.FromMilliseconds(TgfCompiledProtocol.Current.HeartbeatIntervalMilliseconds),
                nameof(heartbeatProbeInterval));
            HeartbeatTimeout = ValidatePositiveDuration(
                heartbeatResponseTimeout ?? TimeSpan.FromMilliseconds(TgfCompiledProtocol.Current.HeartbeatTimeoutMilliseconds),
                nameof(heartbeatResponseTimeout));
        }

        public Uri Endpoint { get; }

        public string ClientBuild { get; }

        public string Platform { get; }

        public TimeSpan RequestTimeout { get; }

        public TimeSpan InitialReconnectDelay { get; }

        public TimeSpan MaximumReconnectDelay { get; }

        public int MaximumReconnectAttempts { get; }

        public int MaximumFrameBytes { get; }

        public TimeSpan HeartbeatInterval { get; }

        public TimeSpan HeartbeatTimeout { get; }

        public override string ToString()
        {
            return $"TgfConnectionOptions(Endpoint={TgfLogRedactor.RedactEndpoint(Endpoint)}, ClientBuild={ClientBuild}, Platform={Platform})";
        }

        private static Uri ValidateEndpoint(Uri endpoint)
        {
            if (endpoint == null || !endpoint.IsAbsoluteUri)
            {
                throw new ArgumentException("网络端点必须是绝对 URI。", nameof(endpoint));
            }
            if (!string.Equals(endpoint.Scheme, "ws", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(endpoint.Scheme, "wss", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("TGF WebSocket 端点只允许 ws 或 wss。", nameof(endpoint));
            }

            return endpoint;
        }

        private static TimeSpan ValidatePositiveDuration(TimeSpan value, string parameterName)
        {
            if (value <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(parameterName, "持续时间必须大于零。");
            }

            return value;
        }
    }

    public interface ITgfNetworkClient
    {
        TgfNetworkSessionState State { get; }

        event Action<TgfNetworkSessionState> StateChanged;

        Task ConnectAsync(CancellationToken cancellationToken);

        Task DisconnectAsync(CancellationToken cancellationToken);

        Task<TgfCallResult<TResponse>> CallAsync<TRequest, TResponse>(
            TgfRequestRoute route,
            TRequest request,
            MessageParser<TResponse> responseParser,
            TimeSpan timeout,
            CancellationToken cancellationToken)
            where TRequest : class, IMessage<TRequest>
            where TResponse : class, IMessage<TResponse>;

        IDisposable Subscribe<TMessage>(
            TgfPushRoute route,
            MessageParser<TMessage> parser,
            Action<TMessage> handler)
            where TMessage : class, IMessage<TMessage>;
    }
}
