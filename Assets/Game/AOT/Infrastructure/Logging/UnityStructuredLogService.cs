using System;
using System.Text;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine;

namespace TGF.Game.Logging
{
    /// <summary>
    /// 在热更新代码加载前即可使用的 Unity 结构化日志适配器。
    /// </summary>
    public sealed class UnityStructuredLogService : ILogService
    {
        private readonly LogSeverity minimumSeverity;
        private readonly IBuildIdentityProvider identityProvider;

        public UnityStructuredLogService(BuildIdentity identity, LogSeverity minimumSeverity)
            : this(new AtomicBuildIdentityProvider(identity), minimumSeverity)
        {
        }

        public UnityStructuredLogService(
            IBuildIdentityProvider identityProvider,
            LogSeverity minimumSeverity)
        {
            this.identityProvider = identityProvider
                ?? throw new ArgumentNullException(nameof(identityProvider));
            this.minimumSeverity = minimumSeverity;
        }

        public BuildIdentity Identity => identityProvider.Current;

        public void Write(StructuredLogEvent logEvent)
        {
            if (logEvent == null)
            {
                throw new ArgumentNullException(nameof(logEvent));
            }

            if (logEvent.Severity < minimumSeverity)
            {
                return;
            }

            var line = Format(logEvent);
            switch (logEvent.Severity)
            {
                case LogSeverity.Warning:
                    Debug.LogWarning(line);
                    break;
                case LogSeverity.Error:
                case LogSeverity.Critical:
                    Debug.LogError(line);
                    break;
                default:
                    Debug.Log(line);
                    break;
            }
        }

        public void Trace(string category, string operation, string message, string correlationId = "")
        {
            Write(new StructuredLogEvent(
                LogSeverity.Trace,
                category,
                operation,
                message,
                correlationId));
        }

        public void Information(string category, string operation, string message, string correlationId = "")
        {
            Write(new StructuredLogEvent(
                LogSeverity.Information,
                category,
                operation,
                message,
                correlationId));
        }

        public void Warning(string category, string operation, string message, string correlationId = "")
        {
            Write(new StructuredLogEvent(
                LogSeverity.Warning,
                category,
                operation,
                message,
                correlationId));
        }

        public void Error(Exception exception, string category, string operation, string correlationId = "")
        {
            if (exception == null)
            {
                throw new ArgumentNullException(nameof(exception));
            }

            Write(new StructuredLogEvent(
                LogSeverity.Error,
                category,
                operation,
                exception.Message,
                correlationId,
                exception));
        }

        private string Format(StructuredLogEvent logEvent)
        {
            var identity = Identity;
            var builder = new StringBuilder(256);
            builder.Append("[TGF] severity=").Append(logEvent.Severity);
            Append(builder, "category", logEvent.Category);
            Append(builder, "operation", logEvent.Operation);
            Append(builder, "build", identity.Build);
            Append(builder, "appVersion", identity.AppVersion);
            Append(builder, "buildNumber", identity.BuildNumber);
            Append(builder, "unityVersion", identity.UnityVersion);
            Append(builder, "profileId", identity.ProfileId);
            Append(builder, "target", identity.Target);
            Append(builder, "resourceMode", identity.ResourceMode);
            Append(builder, "serverEnvironment", identity.ServerEnvironment);
            Append(builder, "sdkSelectionId", identity.SdkSelectionId);
            Append(builder, "sdkGraphSha256", identity.SdkGraphSha256);
            Append(builder, "resourceVersion", identity.ResourceVersion);
            Append(builder, "codeVersion", identity.CodeVersion);
            Append(builder, "configVersion", identity.ConfigVersion);
            Append(builder, "configContentSha256", identity.ConfigContentSha256);
            Append(builder, "protocolVersion", identity.ProtocolVersion.ToString());
            Append(builder, "sourceRevision", identity.SourceRevision);
            Append(builder, "manifestSha256", identity.ManifestSha256);
            Append(builder, "channel", identity.Channel);
            Append(builder, "correlationId", logEvent.CorrelationId);
            Append(builder, "message", logEvent.Message);

            if (logEvent.Exception != null)
            {
                Append(builder, "exceptionType", logEvent.Exception.GetType().FullName);
                if (Debug.isDebugBuild)
                {
                    Append(builder, "stack", logEvent.Exception.StackTrace);
                }
            }

            return builder.ToString();
        }

        private static void Append(StringBuilder builder, string name, string value)
        {
            var safe = SensitiveDataRedactor.Redact(value)
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n");
            builder.Append(' ').Append(name).Append("=\"").Append(safe).Append('"');
        }
    }
}
