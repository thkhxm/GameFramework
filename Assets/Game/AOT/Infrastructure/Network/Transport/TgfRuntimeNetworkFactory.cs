using System;
using System.Threading;
using System.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Network.Contracts;

namespace TGF.Game.Network.Transport
{
    public enum TgfRuntimeNetworkFactoryStatus
    {
        Configured = 0,
        NotConfigured = 1,
        InvalidConfiguration = 2,
    }

    public enum TgfRuntimeEndpointSource
    {
        None = 0,
        CommandLine = 1,
        ProcessEnvironment = 2,
        BuildManifest = 3,
    }

    /// <summary>
    /// 运行时网络工厂结果明确区分已配置、未配置与错误配置，不以空服务伪造成功。
    /// </summary>
    public sealed class TgfRuntimeNetworkFactoryResult
    {
        internal TgfRuntimeNetworkFactoryResult(
            TgfRuntimeNetworkFactoryStatus status,
            TgfRuntimeEndpointSource endpointSource,
            string diagnostic,
            TgfConnectionOptions options,
            TgfNetworkService service)
        {
            Status = status;
            EndpointSource = endpointSource;
            Diagnostic = diagnostic ?? string.Empty;
            Options = options;
            Service = service;
        }

        public TgfRuntimeNetworkFactoryStatus Status { get; }

        public TgfRuntimeEndpointSource EndpointSource { get; }

        public string Diagnostic { get; }

        public TgfConnectionOptions Options { get; }

        public TgfNetworkService Service { get; }

        public bool IsConfigured => Status == TgfRuntimeNetworkFactoryStatus.Configured && Service != null;
    }

    /// <summary>
    /// 供组合根调用的运行时 TGF 工厂，只在进程显式提供合法端点时创建真实网络服务。
    /// </summary>
    public static class TgfRuntimeNetworkFactory
    {
        public const string EndpointCommandLineSwitch = "-tgfServerEndpoint";
        public const string EndpointEnvironmentVariable = "TGF_SERVER_ENDPOINT";
        public const int RequestTimeoutMilliseconds = 5000;
        public const int InitialReconnectDelayMilliseconds = 500;
        public const int MaximumReconnectDelayMilliseconds = 8000;
        public const int MaximumReconnectAttempts = 5;
        public const int MaximumFrameBytes = 4 * 1024 * 1024;

        private const string LogCategory = "Network.TGF";
        private const string LogOperation = "RuntimeConfiguration";

        public static TgfRuntimeNetworkFactoryResult CreateFromProcess(
            BuildIdentity identity,
            RuntimePlatformId platform,
            ILogService logService)
        {
            return CreateFromSources(
                Environment.GetCommandLineArgs(),
                Environment.GetEnvironmentVariable(
                    EndpointEnvironmentVariable,
                    EnvironmentVariableTarget.Process),
                identity.ServerEndpoint,
                identity,
                platform,
                logService,
                ResolveRuntimeCredentialProvider());
        }

        /// <summary>
        /// 显式输入入口用于确定性测试；运行时组合根应调用 CreateFromProcess。
        /// </summary>
        public static TgfRuntimeNetworkFactoryResult CreateFromSources(
            string[] processArguments,
            string processEnvironmentEndpoint,
            BuildIdentity identity,
            RuntimePlatformId platform,
            ILogService logService)
        {
            return CreateFromSources(
                processArguments,
                processEnvironmentEndpoint,
                string.Empty,
                identity,
                platform,
                logService,
                ResolveRuntimeCredentialProvider());
        }

        public static TgfRuntimeNetworkFactoryResult CreateFromSources(
            string[] processArguments,
            string processEnvironmentEndpoint,
            BuildIdentity identity,
            RuntimePlatformId platform,
            ILogService logService,
            ITgfCredentialProvider credentialProvider)
        {
            return CreateFromSources(
                processArguments,
                processEnvironmentEndpoint,
                string.Empty,
                identity,
                platform,
                logService,
                credentialProvider);
        }

        public static TgfRuntimeNetworkFactoryResult CreateFromSources(
            string[] processArguments,
            string processEnvironmentEndpoint,
            string buildManifestEndpoint,
            BuildIdentity identity,
            RuntimePlatformId platform,
            ILogService logService)
        {
            return CreateFromSources(
                processArguments,
                processEnvironmentEndpoint,
                buildManifestEndpoint,
                identity,
                platform,
                logService,
                ResolveRuntimeCredentialProvider());
        }

        public static TgfRuntimeNetworkFactoryResult CreateFromSources(
            string[] processArguments,
            string processEnvironmentEndpoint,
            string buildManifestEndpoint,
            BuildIdentity identity,
            RuntimePlatformId platform,
            ILogService logService,
            ITgfCredentialProvider credentialProvider)
        {
            if (identity == null)
            {
                throw new ArgumentNullException(nameof(identity));
            }
            if (logService == null)
            {
                throw new ArgumentNullException(nameof(logService));
            }

            var endpointResolution = ResolveEndpoint(
                processArguments,
                processEnvironmentEndpoint,
                buildManifestEndpoint);
            if (endpointResolution.Status == TgfRuntimeNetworkFactoryStatus.NotConfigured)
            {
                logService.Warning(LogCategory, LogOperation, endpointResolution.Diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    endpointResolution.Status,
                    endpointResolution.Source,
                    endpointResolution.Diagnostic,
                    null,
                    null);
            }
            if (endpointResolution.Status == TgfRuntimeNetworkFactoryStatus.InvalidConfiguration)
            {
                logService.Warning(LogCategory, LogOperation, endpointResolution.Diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    endpointResolution.Status,
                    endpointResolution.Source,
                    endpointResolution.Diagnostic,
                    null,
                    null);
            }

            var clientBuild = identity.Build == null ? string.Empty : identity.Build.Trim();
            if (string.IsNullOrWhiteSpace(clientBuild))
            {
                const string diagnostic = "TGF 运行时网络配置无效：BuildIdentity 缺少客户端构建标识。";
                logService.Warning(LogCategory, LogOperation, diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    TgfRuntimeNetworkFactoryStatus.InvalidConfiguration,
                    endpointResolution.Source,
                    diagnostic,
                    null,
                    null);
            }
            if (platform == RuntimePlatformId.Unknown)
            {
                const string diagnostic = "TGF 运行时网络配置无效：运行平台无法识别。";
                logService.Warning(LogCategory, LogOperation, diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    TgfRuntimeNetworkFactoryStatus.InvalidConfiguration,
                    endpointResolution.Source,
                    diagnostic,
                    null,
                    null);
            }
            if (credentialProvider == null)
            {
                const string diagnostic =
                    "TGF 运行时网络配置无效：未注册平台凭据提供器，且当前进程没有完整本地联调凭据。";
                logService.Warning(LogCategory, LogOperation, diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    TgfRuntimeNetworkFactoryStatus.InvalidConfiguration,
                    endpointResolution.Source,
                    diagnostic,
                    null,
                    null);
            }

            if (identity.ProfileId == DevelopmentHostProfile.Id &&
                !DevelopmentHostProfile.IsServerEndpoint(endpointResolution.Endpoint))
            {
                const string diagnostic = "Windows 开发 Host 的运行时服务端点必须指向本机回环地址。";
                logService.Warning(LogCategory, LogOperation, diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    TgfRuntimeNetworkFactoryStatus.InvalidConfiguration, endpointResolution.Source, diagnostic, null, null);
            }

            if (string.Equals(
                    identity.ServerEnvironment,
                    "Production",
                    StringComparison.Ordinal)
                && !string.Equals(
                    endpointResolution.Endpoint.Scheme,
                    "wss",
                    StringComparison.OrdinalIgnoreCase))
            {
                const string diagnostic = "TGF 正式环境端点必须使用 wss。";
                logService.Warning(LogCategory, LogOperation, diagnostic);
                return new TgfRuntimeNetworkFactoryResult(
                    TgfRuntimeNetworkFactoryStatus.InvalidConfiguration,
                    endpointResolution.Source,
                    diagnostic,
                    null,
                    null);
            }

            var options = new TgfConnectionOptions(
                endpointResolution.Endpoint,
                clientBuild,
                platform.ToString().ToLowerInvariant(),
                TimeSpan.FromMilliseconds(RequestTimeoutMilliseconds),
                TimeSpan.FromMilliseconds(InitialReconnectDelayMilliseconds),
                TimeSpan.FromMilliseconds(MaximumReconnectDelayMilliseconds),
                MaximumReconnectAttempts,
                MaximumFrameBytes);
            var service = TgfNetworkServiceFactory.Create(
                options,
                credentialProvider,
                logService);
            logService.Information(
                LogCategory,
                LogOperation,
                "TGF 运行时网络已配置，source=" + endpointResolution.Source +
                "，endpoint=" + TgfLogRedactor.RedactEndpoint(options.Endpoint) + "。");
            return new TgfRuntimeNetworkFactoryResult(
                TgfRuntimeNetworkFactoryStatus.Configured,
                endpointResolution.Source,
                "TGF 运行时网络已配置。",
                options,
                service);
        }

        private static EndpointResolution ResolveEndpoint(
            string[] processArguments,
            string environmentEndpoint,
            string buildManifestEndpoint)
        {
            var arguments = processArguments ?? Array.Empty<string>();
            var switchIndex = -1;
            for (var index = 0; index < arguments.Length; index++)
            {
                if (!string.Equals(arguments[index], EndpointCommandLineSwitch, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (switchIndex >= 0)
                {
                    return EndpointResolution.Invalid(
                        TgfRuntimeEndpointSource.CommandLine,
                        "TGF 服务端点命令行参数重复，配置无效。");
                }
                switchIndex = index;
            }

            string endpointText;
            TgfRuntimeEndpointSource source;
            if (switchIndex >= 0)
            {
                source = TgfRuntimeEndpointSource.CommandLine;
                if (switchIndex + 1 >= arguments.Length ||
                    string.IsNullOrWhiteSpace(arguments[switchIndex + 1]) ||
                    arguments[switchIndex + 1].StartsWith("-", StringComparison.Ordinal))
                {
                    return EndpointResolution.Invalid(source, "TGF 服务端点命令行参数缺少值，配置无效。");
                }
                endpointText = arguments[switchIndex + 1].Trim();
            }
            else if (!string.IsNullOrWhiteSpace(environmentEndpoint))
            {
                source = TgfRuntimeEndpointSource.ProcessEnvironment;
                endpointText = environmentEndpoint.Trim();
            }
            else if (!string.IsNullOrWhiteSpace(buildManifestEndpoint))
            {
                source = TgfRuntimeEndpointSource.BuildManifest;
                endpointText = buildManifestEndpoint.Trim();
            }
            else
            {
                return EndpointResolution.NotConfigured(
                    "TGF 服务端点未配置；请通过 BuildManifest、-tgfServerEndpoint 或进程环境变量 TGF_SERVER_ENDPOINT 提供。");
            }

            if (endpointText.Length > 2048 ||
                !Uri.TryCreate(endpointText, UriKind.Absolute, out var endpoint) ||
                (!string.Equals(endpoint.Scheme, "ws", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(endpoint.Scheme, "wss", StringComparison.OrdinalIgnoreCase)) ||
                string.IsNullOrWhiteSpace(endpoint.Host) ||
                !string.IsNullOrEmpty(endpoint.UserInfo) ||
                !string.IsNullOrEmpty(endpoint.Query) ||
                !string.IsNullOrEmpty(endpoint.Fragment))
            {
                return EndpointResolution.Invalid(
                    source,
                    "TGF 服务端点配置无效；只允许具有主机、且不携带用户信息或片段的 ws/wss 绝对 URI。原值不会写入日志。");
            }

            return EndpointResolution.Configured(source, endpoint);
        }

        private static ITgfCredentialProvider ResolveRuntimeCredentialProvider()
        {
            if (TgfCompiledProtocol.Current.IsProduct)
            {
                return new DeferredCredentialProvider();
            }

            return ResolveAvailableCredentialProvider();
        }

        private static ITgfCredentialProvider ResolveAvailableCredentialProvider()
        {
            if (TgfRuntimeCredentialProviderRegistry.TryResolve(out var registered))
            {
                return registered;
            }

            return EnvironmentTgfCredentialProvider.HasCompleteProcessConfiguration()
                ? new EnvironmentTgfCredentialProvider()
                : null;
        }

        // 产品登录可能晚于 Bootstrap。每次认证重新解析，重连时也遵循当前注册租约。
        private sealed class DeferredCredentialProvider : ITgfCredentialProvider
        {
            public Task<TgfCredential> AcquireAsync(CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var provider = ResolveAvailableCredentialProvider();
                if (provider == null)
                {
                    throw new TgfNetworkException(new TgfNetworkFailure(
                        TgfProtocolErrorCodes.Unauthenticated,
                        TgfFailureCategory.Authentication,
                        "认证时缺少 TGF 凭据提供器。",
                        false));
                }

                return provider.AcquireAsync(cancellationToken);
            }
        }

        private sealed class EndpointResolution
        {
            private EndpointResolution(
                TgfRuntimeNetworkFactoryStatus status,
                TgfRuntimeEndpointSource source,
                string diagnostic,
                Uri endpoint)
            {
                Status = status;
                Source = source;
                Diagnostic = diagnostic;
                Endpoint = endpoint;
            }

            public TgfRuntimeNetworkFactoryStatus Status { get; }

            public TgfRuntimeEndpointSource Source { get; }

            public string Diagnostic { get; }

            public Uri Endpoint { get; }

            public static EndpointResolution Configured(TgfRuntimeEndpointSource source, Uri endpoint)
            {
                return new EndpointResolution(
                    TgfRuntimeNetworkFactoryStatus.Configured,
                    source,
                    string.Empty,
                    endpoint);
            }

            public static EndpointResolution NotConfigured(string diagnostic)
            {
                return new EndpointResolution(
                    TgfRuntimeNetworkFactoryStatus.NotConfigured,
                    TgfRuntimeEndpointSource.None,
                    diagnostic,
                    null);
            }

            public static EndpointResolution Invalid(TgfRuntimeEndpointSource source, string diagnostic)
            {
                return new EndpointResolution(
                    TgfRuntimeNetworkFactoryStatus.InvalidConfiguration,
                    source,
                    diagnostic,
                    null);
            }
        }
    }
}
