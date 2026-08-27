using System;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Telemetry
{
    /// <summary>
    /// 在外部遥测端点未配置时，将结构化事件可靠收口到 AOT 日志。
    /// </summary>
    public sealed class StructuredTelemetryService : ITelemetryService
    {
        private readonly ILogService log;

        public StructuredTelemetryService(ILogService log)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        public bool IsInitialized { get; private set; }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = true;
            return UniTask.CompletedTask;
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        public void Report(TelemetryEvent telemetryEvent)
        {
            if (telemetryEvent == null)
            {
                throw new ArgumentNullException(nameof(telemetryEvent));
            }

            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    "Telemetry.Report",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "遥测服务尚未初始化。"));
            }

            var builder = new StringBuilder();
            var fields = telemetryEvent.CopyFields();
            for (var index = 0; index < fields.Length; index++)
            {
                if (index > 0)
                {
                    builder.Append(';');
                }

                builder.Append(fields[index].Name)
                    .Append('=')
                    .Append(fields[index].Sensitive ? "***" : fields[index].Value);
            }

            log.Information(
                telemetryEvent.Category,
                telemetryEvent.Operation,
                builder.ToString(),
                telemetryEvent.CorrelationId);
        }
    }
}
