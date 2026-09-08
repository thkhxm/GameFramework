using System;

namespace TGF.Game.Contracts
{
    public enum RuntimePlatformId
    {
        Unknown = 0,
        Windows = 1,
        MacOS = 2,
        Linux = 3,
        Android = 4,
        IOS = 5,
        WebGL = 6,
        Editor = 7,
    }

    public readonly struct LoginResult
    {
        public LoginResult(bool succeeded, string userId, string sessionId, FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            UserId = userId ?? string.Empty;
            SessionId = sessionId ?? string.Empty;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public string UserId { get; }

        public string SessionId { get; }

        public FrameworkFailure? Failure { get; }
    }

    public sealed class PaymentRequest
    {
        public PaymentRequest(string productId, string orderId, string currency, long amountMinorUnits)
        {
            ProductId = productId ?? string.Empty;
            OrderId = orderId ?? string.Empty;
            Currency = currency ?? string.Empty;
            AmountMinorUnits = amountMinorUnits;
        }

        public string ProductId { get; }

        public string OrderId { get; }

        public string Currency { get; }

        public long AmountMinorUnits { get; }
    }

    public readonly struct PaymentResult
    {
        public PaymentResult(bool succeeded, string transactionId, FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            TransactionId = transactionId ?? string.Empty;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public string TransactionId { get; }

        public FrameworkFailure? Failure { get; }
    }

    public sealed class AnalyticsEvent
    {
        private readonly AnalyticsParameter[] parameters;

        public AnalyticsEvent(string name, string correlationId)
            : this(name, correlationId, null)
        {
        }

        public AnalyticsEvent(
            string name,
            string correlationId,
            AnalyticsParameter[] parameters)
        {
            Name = name ?? string.Empty;
            CorrelationId = correlationId ?? string.Empty;
            this.parameters = parameters == null
                ? Array.Empty<AnalyticsParameter>()
                : (AnalyticsParameter[])parameters.Clone();

            for (var index = 0; index < this.parameters.Length; index++)
            {
                if (!this.parameters[index].IsValid)
                {
                    throw new ArgumentException("埋点参数集合包含无效项。", nameof(parameters));
                }
            }
        }

        public string Name { get; }

        public string CorrelationId { get; }

        public AnalyticsParameter[] CopyParameters() =>
            (AnalyticsParameter[])parameters.Clone();
    }
}
