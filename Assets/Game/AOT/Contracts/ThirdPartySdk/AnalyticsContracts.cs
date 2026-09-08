using System;

namespace TGF.Game.Contracts
{
    public enum AnalyticsParameterKind
    {
        Unknown = 0,
        String = 1,
        Int64 = 2,
        Double = 3,
        Boolean = 4,
    }

    /// <summary>
    /// 埋点参数的不可变强类型快照，禁止通过 object 或可变字典跨越程序集边界。
    /// </summary>
    public readonly struct AnalyticsParameter
    {
        public const int MaximumNameLength = 128;
        public const int MaximumStringValueLength = 2048;

        public AnalyticsParameter(string name, string value)
            : this(name, AnalyticsParameterKind.String, value, 0L, 0d, false)
        {
            if (value == null || value.Length > MaximumStringValueLength)
            {
                throw new ArgumentException(
                    $"埋点字符串参数不得为空引用或超过 {MaximumStringValueLength} 位。",
                    nameof(value));
            }
        }

        public AnalyticsParameter(string name, long value)
            : this(name, AnalyticsParameterKind.Int64, string.Empty, value, 0d, false)
        {
        }

        public AnalyticsParameter(string name, double value)
            : this(name, AnalyticsParameterKind.Double, string.Empty, 0L, value, false)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "埋点浮点参数必须是有限数值。");
            }
        }

        public AnalyticsParameter(string name, bool value)
            : this(name, AnalyticsParameterKind.Boolean, string.Empty, 0L, 0d, value)
        {
        }

        private AnalyticsParameter(
            string name,
            AnalyticsParameterKind kind,
            string stringValue,
            long int64Value,
            double doubleValue,
            bool booleanValue)
        {
            if (string.IsNullOrWhiteSpace(name)
                || name.Length > MaximumNameLength
                || name.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new ArgumentException(
                    $"埋点参数名必须为 1 至 {MaximumNameLength} 位，且不能包含换行或空字符。",
                    nameof(name));
            }

            Name = name;
            Kind = kind;
            StringValue = stringValue;
            Int64Value = int64Value;
            DoubleValue = doubleValue;
            BooleanValue = booleanValue;
        }

        public string Name { get; }

        public AnalyticsParameterKind Kind { get; }

        public string StringValue { get; }

        public long Int64Value { get; }

        public double DoubleValue { get; }

        public bool BooleanValue { get; }

        public bool IsValid
        {
            get
            {
                if (string.IsNullOrWhiteSpace(Name)
                    || Name.Length > MaximumNameLength
                    || Name.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
                {
                    return false;
                }

                switch (Kind)
                {
                    case AnalyticsParameterKind.String:
                        return StringValue != null
                            && StringValue.Length <= MaximumStringValueLength;
                    case AnalyticsParameterKind.Int64:
                    case AnalyticsParameterKind.Boolean:
                        return true;
                    case AnalyticsParameterKind.Double:
                        return !double.IsNaN(DoubleValue) && !double.IsInfinity(DoubleValue);
                    default:
                        return false;
                }
            }
        }

        public override string ToString()
        {
            return $"AnalyticsParameter({Name}, {Kind}, [REDACTED])";
        }
    }

    public sealed class AnalyticsEnqueueResult
    {
        private AnalyticsEnqueueResult(bool succeeded, FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public bool Accepted => Succeeded;

        public FrameworkFailure? Failure { get; }

        public static AnalyticsEnqueueResult Success()
        {
            return new AnalyticsEnqueueResult(true, null);
        }

        public static AnalyticsEnqueueResult Failed(FrameworkFailure failure)
        {
            ValidateFailure(failure, nameof(failure));
            return new AnalyticsEnqueueResult(false, failure);
        }

        private static void ValidateFailure(FrameworkFailure failure, string parameterName)
        {
            if (failure.Category != FrameworkErrorCategory.ThirdPartySdk
                || failure.Code == FrameworkErrorCode.None)
            {
                throw new ArgumentException("埋点失败结果必须携带 ThirdPartySdk 稳定失败。", parameterName);
            }
        }
    }

    public sealed class AnalyticsFlushResult
    {
        private AnalyticsFlushResult(
            bool succeeded,
            int flushedEventCount,
            FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            FlushedEventCount = flushedEventCount;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public int FlushedEventCount { get; }

        public FrameworkFailure? Failure { get; }

        public static AnalyticsFlushResult Success(int flushedEventCount)
        {
            ValidateCount(flushedEventCount);
            return new AnalyticsFlushResult(true, flushedEventCount, null);
        }

        public static AnalyticsFlushResult Failed(
            int flushedEventCount,
            FrameworkFailure failure)
        {
            ValidateCount(flushedEventCount);
            if (failure.Category != FrameworkErrorCategory.ThirdPartySdk
                || failure.Code == FrameworkErrorCode.None)
            {
                throw new ArgumentException("埋点失败结果必须携带 ThirdPartySdk 稳定失败。", nameof(failure));
            }

            return new AnalyticsFlushResult(false, flushedEventCount, failure);
        }

        private static void ValidateCount(int flushedEventCount)
        {
            if (flushedEventCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(flushedEventCount));
            }
        }
    }
}
