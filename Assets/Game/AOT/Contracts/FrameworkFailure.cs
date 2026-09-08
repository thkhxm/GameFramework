using System;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 框架失败的稳定分类。业务逻辑不得依赖异常文本判断失败类型。
    /// </summary>
    public enum FrameworkErrorCategory
    {
        None = 0,
        Validation = 1,
        Environment = 2,
        Lifecycle = 3,
        Resource = 4,
        Configuration = 5,
        Network = 6,
        Storage = 7,
        Platform = 8,
        Localization = 9,
        Audio = 10,
        Performance = 11,
        Timeout = 12,
        Cancelled = 13,
        Internal = 14,
        ThirdPartySdk = 15,
    }

    /// <summary>
    /// 可跨程序集、跨热更边界稳定传递的框架错误码。
    /// </summary>
    public enum FrameworkErrorCode
    {
        None = 0,
        InvalidArgument = 1000,
        NotInitialized = 1001,
        AlreadyInitialized = 1002,
        LifecycleFailure = 1003,
        StateTransitionRejected = 1004,
        OperationFailed = 1005,
        AssetNotFound = 2000,
        SceneNotFound = 2001,
        ResourceProviderUnavailable = 2002,
        DownloadUnavailable = 2003,
        ConfigNotFound = 3000,
        NetworkNotConfigured = 4000,
        NetworkUnavailable = 4001,
        SaveSlotNotFound = 5000,
        SaveCorrupted = 5001,
        SaveMigrationMissing = 5002,
        SaveIoFailure = 5003,
        PlatformOperationUnsupported = 6000,
        LocaleUnavailable = 7000,
        LocalizationKeyNotFound = 7001,
        AudioClipNotFound = 8000,
        AudioPlaybackFailed = 8001,
        Timeout = 9000,
        Cancelled = 9001,
        SdkCapabilityUnavailable = 10000,
        SdkProviderNotConfigured = 10001,
        SdkProviderInitializationFailed = 10002,
        SdkOperationInProgress = 10003,
        SdkProviderFailure = 10004,
        SdkOutcomeUnknown = 10005,
        SdkActivationNotAllowed = 10006,
        AuthenticationUserCancelled = 10007,
        AuthenticationDenied = 10008,
        AuthenticationCredentialUnavailable = 10009,
        AdvertisementNotLoaded = 10010,
        AdvertisementNoFill = 10011,
        AdvertisementDisplayFailed = 10012,
        AdvertisementRewardUnconfirmed = 10013,
        AnalyticsEventRejected = 10014,
        AnalyticsQueueFull = 10015,
        AnalyticsFlushFailed = 10016,
    }

    /// <summary>
    /// 不包含运行时实现类型的稳定失败描述。
    /// </summary>
    public readonly struct FrameworkFailure : IEquatable<FrameworkFailure>
    {
        public FrameworkFailure(
            FrameworkErrorCategory category,
            FrameworkErrorCode code,
            string message)
        {
            if (category == FrameworkErrorCategory.None || code == FrameworkErrorCode.None)
            {
                throw new ArgumentException("失败分类与错误码不能为 None。", nameof(category));
            }

            Category = category;
            Code = code;
            Message = message ?? string.Empty;
        }

        public FrameworkErrorCategory Category { get; }

        public FrameworkErrorCode Code { get; }

        public string Message { get; }

        public bool Equals(FrameworkFailure other)
        {
            return Category == other.Category
                && Code == other.Code
                && string.Equals(Message, other.Message, StringComparison.Ordinal);
        }

        public override bool Equals(object obj)
        {
            return obj is FrameworkFailure other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = (int)Category;
                hash = (hash * 397) ^ (int)Code;
                hash = (hash * 397) ^ (Message == null ? 0 : Message.GetHashCode());
                return hash;
            }
        }

        public override string ToString()
        {
            return $"{Category}/{Code}: {Message}";
        }
    }

    /// <summary>
    /// 携带稳定错误分类的框架操作异常。
    /// </summary>
    public sealed class FrameworkOperationException : InvalidOperationException
    {
        public FrameworkOperationException(string operation, FrameworkFailure failure)
            : base(failure.Message)
        {
            Operation = operation ?? string.Empty;
            Failure = failure;
        }

        public FrameworkOperationException(string operation, FrameworkFailure failure, Exception innerException)
            : base(failure.Message, innerException)
        {
            Operation = operation ?? string.Empty;
            Failure = failure;
        }

        public string Operation { get; }

        public FrameworkFailure Failure { get; }
    }
}
