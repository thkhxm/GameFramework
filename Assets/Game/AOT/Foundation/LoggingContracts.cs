using System;
using TGF.Game.Contracts;

namespace TGF.Game.Foundation
{
    public enum LogSeverity
    {
        Trace = 0,
        Information = 1,
        Warning = 2,
        Error = 3,
        Critical = 4,
    }

    /// <summary>
    /// 结构化日志事件。敏感值应在进入此结构前或由日志适配器统一脱敏。
    /// </summary>
    public sealed class StructuredLogEvent
    {
        public StructuredLogEvent(
            LogSeverity severity,
            string category,
            string operation,
            string message,
            string correlationId,
            Exception exception = null)
        {
            Severity = severity;
            Category = category ?? string.Empty;
            Operation = operation ?? string.Empty;
            Message = message ?? string.Empty;
            CorrelationId = correlationId ?? string.Empty;
            Exception = exception;
        }

        public LogSeverity Severity { get; }

        public string Category { get; }

        public string Operation { get; }

        public string Message { get; }

        public string CorrelationId { get; }

        public Exception Exception { get; }
    }

    public interface ILogService
    {
        BuildIdentity Identity { get; }

        void Write(StructuredLogEvent logEvent);

        void Trace(string category, string operation, string message, string correlationId = "");

        void Information(string category, string operation, string message, string correlationId = "");

        void Warning(string category, string operation, string message, string correlationId = "");

        void Error(Exception exception, string category, string operation, string correlationId = "");
    }
}
