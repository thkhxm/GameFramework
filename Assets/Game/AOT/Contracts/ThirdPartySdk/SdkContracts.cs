using System;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 跨能力使用的中立 SDK provider 标识，不携带程序集或厂商运行时类型。
    /// </summary>
    public readonly struct SdkProviderId : IEquatable<SdkProviderId>
    {
        public const int MaximumLength = 128;

        public SdkProviderId(string value)
        {
            if (!IsValidValue(value))
            {
                throw new ArgumentException(
                    "SDK provider 标识必须为 1 至 128 位，并且只能包含 ASCII 字母、数字、点、下划线和连字符。",
                    nameof(value));
            }

            Value = value;
        }

        public string Value { get; }

        public bool IsValid => IsValidValue(Value);

        public bool Equals(SdkProviderId other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is SdkProviderId other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value == null ? 0 : Value.GetHashCode();
        }

        public override string ToString()
        {
            return Value ?? string.Empty;
        }

        public static bool operator ==(SdkProviderId left, SdkProviderId right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(SdkProviderId left, SdkProviderId right)
        {
            return !left.Equals(right);
        }

        private static bool IsValidValue(string value)
        {
            if (string.IsNullOrEmpty(value)
                || value.Length > MaximumLength
                || !IsAsciiAlphaNumeric(value[0])
                || !IsAsciiAlphaNumeric(value[value.Length - 1]))
            {
                return false;
            }

            for (var index = 1; index < value.Length - 1; index++)
            {
                var character = value[index];
                if (!IsAsciiAlphaNumeric(character)
                    && character != '.'
                    && character != '_'
                    && character != '-')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsAsciiAlphaNumeric(char value)
        {
            return (value >= '0' && value <= '9')
                || (value >= 'A' && value <= 'Z')
                || (value >= 'a' && value <= 'z');
        }
    }

    /// <summary>
    /// SDK 能力的稳定生命周期状态。
    /// </summary>
    public enum SdkCapabilityState
    {
        Created = 0,
        Initializing = 1,
        Ready = 2,
        Faulted = 3,
        ShuttingDown = 4,
        Shutdown = 5,
        Disabled = 6,
    }
}
