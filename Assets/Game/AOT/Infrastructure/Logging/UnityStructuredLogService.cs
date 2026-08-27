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

        public UnityStructuredLogService(BuildIdentity identity, LogSeverity minimumSeverity)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.minimumSeverity = minimumSeverity;
        }

        public BuildIdentity Identity { get; }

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
            var builder = new StringBuilder(256);
            builder.Append("[TGF] severity=").Append(logEvent.Severity);
            Append(builder, "category", logEvent.Category);
            Append(builder, "operation", logEvent.Operation);
            Append(builder, "build", Identity.Build);
            Append(builder, "resourceVersion", Identity.ResourceVersion);
            Append(builder, "codeVersion", Identity.CodeVersion);
            Append(builder, "channel", Identity.Channel);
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
