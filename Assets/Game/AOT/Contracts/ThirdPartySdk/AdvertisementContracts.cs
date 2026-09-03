using System;

namespace TGF.Game.Contracts
{
    public readonly struct AdvertisementPlacementId : IEquatable<AdvertisementPlacementId>
    {
        public const int MaximumLength = 128;

        public AdvertisementPlacementId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > MaximumLength
                || value.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new ArgumentException(
                    $"广告位标识必须为 1 至 {MaximumLength} 位，且不能包含换行或空字符。",
                    nameof(value));
            }

            Value = value;
        }

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value)
            && Value.Length <= MaximumLength
            && Value.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0;

        public bool Equals(AdvertisementPlacementId other)
        {
            return string.Equals(Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is AdvertisementPlacementId other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Value == null ? 0 : Value.GetHashCode();
        }

        public override string ToString()
        {
            return Value ?? string.Empty;
        }

        public static bool operator ==(
            AdvertisementPlacementId left,
            AdvertisementPlacementId right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(
            AdvertisementPlacementId left,
            AdvertisementPlacementId right)
        {
            return !left.Equals(right);
        }
    }

    public enum AdvertisementFormat
    {
        Unknown = 0,
        Banner = 1,
        Interstitial = 2,
        Rewarded = 3,
        RewardedInterstitial = 4,
        AppOpen = 5,
    }

    /// <summary>
    /// 已加载广告的中立句柄。句柄只用于路由和一次性消费，不包含广告标识或厂商对象。
    /// </summary>
    public readonly struct AdvertisementHandle : IEquatable<AdvertisementHandle>
    {
        public AdvertisementHandle(
            Guid value,
            SdkProviderId providerId,
            AdvertisementPlacementId placementId,
            AdvertisementFormat format)
        {
            if (value == Guid.Empty)
            {
                throw new ArgumentException("广告句柄标识不能为空。", nameof(value));
            }

            if (!providerId.IsValid)
            {
                throw new ArgumentException("广告 provider 标识不能为空。", nameof(providerId));
            }

            if (!placementId.IsValid)
            {
                throw new ArgumentException("广告位标识不能为空。", nameof(placementId));
            }

            if (!Enum.IsDefined(typeof(AdvertisementFormat), format))
            {
                throw new ArgumentOutOfRangeException(nameof(format), format, "未知广告格式。");
            }

            if (format == AdvertisementFormat.Unknown)
            {
                throw new ArgumentOutOfRangeException(nameof(format), format, "广告格式不能为 Unknown。");
            }

            Value = value;
            ProviderId = providerId;
            PlacementId = placementId;
            Format = format;
        }

        public Guid Value { get; }

        public SdkProviderId ProviderId { get; }

        public AdvertisementPlacementId PlacementId { get; }

        public AdvertisementFormat Format { get; }

        public bool IsValid => Value != Guid.Empty
            && ProviderId.IsValid
            && PlacementId.IsValid
            && Enum.IsDefined(typeof(AdvertisementFormat), Format)
            && Format != AdvertisementFormat.Unknown;

        public bool Equals(AdvertisementHandle other)
        {
            return Value.Equals(other.Value)
                && ProviderId.Equals(other.ProviderId)
                && PlacementId.Equals(other.PlacementId)
                && Format == other.Format;
        }

        public override bool Equals(object obj)
        {
            return obj is AdvertisementHandle other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Value.GetHashCode();
                hash = (hash * 397) ^ ProviderId.GetHashCode();
                hash = (hash * 397) ^ PlacementId.GetHashCode();
                hash = (hash * 397) ^ (int)Format;
                return hash;
            }
        }

        public override string ToString()
        {
            return Value.ToString("N");
        }

        public static bool operator ==(AdvertisementHandle left, AdvertisementHandle right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(AdvertisementHandle left, AdvertisementHandle right)
        {
            return !left.Equals(right);
        }
    }

    public sealed class AdvertisementLoadRequest
    {
        public AdvertisementLoadRequest(
            AdvertisementPlacementId placementId,
            AdvertisementFormat format,
            string correlationId = "")
        {
            if (!placementId.IsValid)
            {
                throw new ArgumentException("广告位标识不能为空。", nameof(placementId));
            }

            if (!Enum.IsDefined(typeof(AdvertisementFormat), format))
            {
                throw new ArgumentOutOfRangeException(nameof(format), format, "未知广告格式。");
            }

            if (format == AdvertisementFormat.Unknown)
            {
                throw new ArgumentOutOfRangeException(nameof(format), format, "广告格式不能为 Unknown。");
            }

            correlationId = correlationId ?? string.Empty;
            if (correlationId.Length > 256
                || correlationId.IndexOfAny(new[] { '\r', '\n', '\0' }) >= 0)
            {
                throw new ArgumentException("关联标识不得超过 256 位，且不能包含换行或空字符。", nameof(correlationId));
            }

            PlacementId = placementId;
            Format = format;
            CorrelationId = correlationId;
        }

        public AdvertisementPlacementId PlacementId { get; }

        public AdvertisementFormat Format { get; }

        public string CorrelationId { get; }
    }

    public sealed class AdvertisementLoadResult
    {
        private AdvertisementLoadResult(
            bool succeeded,
            AdvertisementHandle handle,
            FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            Handle = handle;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public AdvertisementHandle Handle { get; }

        public FrameworkFailure? Failure { get; }

        public static AdvertisementLoadResult Success(AdvertisementHandle handle)
        {
            if (!handle.IsValid)
            {
                throw new ArgumentException("广告加载成功必须携带有效句柄。", nameof(handle));
            }

            return new AdvertisementLoadResult(true, handle, null);
        }

        public static AdvertisementLoadResult Failed(FrameworkFailure failure)
        {
            ValidateFailure(failure, nameof(failure));
            return new AdvertisementLoadResult(false, default, failure);
        }

        private static void ValidateFailure(FrameworkFailure failure, string parameterName)
        {
            if (failure.Category != FrameworkErrorCategory.ThirdPartySdk
                || failure.Code == FrameworkErrorCode.None)
            {
                throw new ArgumentException("广告失败结果必须携带 ThirdPartySdk 稳定失败。", parameterName);
            }
        }
    }

    public sealed class AdvertisementShowResult
    {
        private AdvertisementShowResult(
            bool succeeded,
            AdvertisementHandle handle,
            bool rewardEarned,
            FrameworkFailure? failure)
        {
            Succeeded = succeeded;
            Handle = handle;
            RewardEarned = rewardEarned;
            Failure = failure;
        }

        public bool Succeeded { get; }

        public AdvertisementHandle Handle { get; }

        public bool RewardEarned { get; }

        public FrameworkFailure? Failure { get; }

        public static AdvertisementShowResult Success(
            AdvertisementHandle handle,
            bool rewardEarned)
        {
            if (!handle.IsValid)
            {
                throw new ArgumentException("广告展示成功必须携带有效句柄。", nameof(handle));
            }

            if (rewardEarned
                && handle.Format != AdvertisementFormat.Rewarded
                && handle.Format != AdvertisementFormat.RewardedInterstitial)
            {
                throw new ArgumentException("只有激励广告格式才能报告已获得奖励。", nameof(rewardEarned));
            }

            return new AdvertisementShowResult(true, handle, rewardEarned, null);
        }

        public static AdvertisementShowResult Failed(
            AdvertisementHandle handle,
            FrameworkFailure failure)
        {
            if (!handle.IsValid)
            {
                throw new ArgumentException("广告展示失败必须关联原有效句柄。", nameof(handle));
            }

            if (failure.Category != FrameworkErrorCategory.ThirdPartySdk
                || failure.Code == FrameworkErrorCode.None)
            {
                throw new ArgumentException("广告失败结果必须携带 ThirdPartySdk 稳定失败。", nameof(failure));
            }

            return new AdvertisementShowResult(false, handle, false, failure);
        }
    }
}
