using System;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 所有结构化日志和遥测共同携带的构建身份。
    /// </summary>
    public sealed class BuildIdentity
    {
        public BuildIdentity(
            string build,
            string resourceVersion,
            string codeVersion,
            string channel)
        {
            Build = build ?? string.Empty;
            ResourceVersion = resourceVersion ?? string.Empty;
            CodeVersion = codeVersion ?? string.Empty;
            Channel = channel ?? string.Empty;
        }

        public string Build { get; }

        public string ResourceVersion { get; }

        public string CodeVersion { get; }

        public string Channel { get; }
    }

    public readonly struct TelemetryField
    {
        public TelemetryField(string name, string value, bool sensitive = false)
        {
            Name = name ?? string.Empty;
            Value = value ?? string.Empty;
            Sensitive = sensitive;
        }

        public string Name { get; }

        public string Value { get; }

        public bool Sensitive { get; }
    }

    public sealed class TelemetryEvent
    {
        private readonly TelemetryField[] fields;

        public TelemetryEvent(string category, string operation, string correlationId, TelemetryField[] fields)
        {
            Category = category ?? string.Empty;
            Operation = operation ?? string.Empty;
            CorrelationId = correlationId ?? string.Empty;
            this.fields = fields == null ? Array.Empty<TelemetryField>() : (TelemetryField[])fields.Clone();
        }

        public string Category { get; }

        public string Operation { get; }

        public string CorrelationId { get; }

        public TelemetryField[] CopyFields() => (TelemetryField[])fields.Clone();
    }
}
