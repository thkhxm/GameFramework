using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.SDK.Advertisements.GoogleMobileAds
{
    /// <summary>
    /// Google Mobile Ads 的显式、无厂商对象配置。
    /// App ID 仅用于在装配前验证当前目标配置；实际原生设置仍由受控的上游包同步流程提供。
    /// </summary>
    public sealed class GoogleMobileAdsConfiguration
    {
        private const int MaximumIdentifierLength = 256;

        private readonly Dictionary<GoogleMobileAdsPlacementKey, GoogleMobileAdsAdUnitConfiguration>
            adUnitConfigurations;

        public GoogleMobileAdsConfiguration(
            string androidApplicationId,
            string iosApplicationId,
            IEnumerable<GoogleMobileAdsAdUnitConfiguration> adUnits)
        {
            AndroidApplicationId = NormalizeOptionalIdentifier(
                androidApplicationId,
                nameof(androidApplicationId));
            IosApplicationId = NormalizeOptionalIdentifier(
                iosApplicationId,
                nameof(iosApplicationId));

            if (adUnits == null)
            {
                throw new ArgumentNullException(nameof(adUnits));
            }

            adUnitConfigurations =
                new Dictionary<GoogleMobileAdsPlacementKey, GoogleMobileAdsAdUnitConfiguration>();
            foreach (var adUnit in adUnits)
            {
                if (adUnit == null)
                {
                    throw new ArgumentException("广告位配置不能包含空项。", nameof(adUnits));
                }

                var key = new GoogleMobileAdsPlacementKey(adUnit.PlacementId, adUnit.Format);
                if (adUnitConfigurations.ContainsKey(key))
                {
                    throw new ArgumentException(
                        "同一广告位和格式只能配置一次。",
                        nameof(adUnits));
                }

                adUnitConfigurations.Add(key, adUnit);
            }

            if (adUnitConfigurations.Count == 0)
            {
                throw new ArgumentException("Google Mobile Ads 至少需要一个广告位配置。", nameof(adUnits));
            }
        }

        public string AndroidApplicationId { get; }

        public string IosApplicationId { get; }

        internal bool IsCurrentPlatformConfigured()
        {
            string applicationId;
            return TryGetCurrentPlatformApplicationId(out applicationId);
        }

        internal bool TryResolveCurrentPlatformAdUnitId(
            AdvertisementLoadRequest request,
            out string adUnitId)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            string applicationId;
            if (!TryGetCurrentPlatformApplicationId(out applicationId))
            {
                adUnitId = string.Empty;
                return false;
            }

            GoogleMobileAdsAdUnitConfiguration configuration;
            if (!adUnitConfigurations.TryGetValue(
                    new GoogleMobileAdsPlacementKey(request.PlacementId, request.Format),
                    out configuration))
            {
                adUnitId = string.Empty;
                return false;
            }

            return configuration.TryGetCurrentPlatformAdUnitId(out adUnitId);
        }

        private bool TryGetCurrentPlatformApplicationId(out string applicationId)
        {
#if UNITY_EDITOR
            applicationId = string.Empty;
#elif UNITY_ANDROID
            applicationId = AndroidApplicationId;
#elif UNITY_IOS
            applicationId = IosApplicationId;
#else
            applicationId = string.Empty;
#endif
            return !string.IsNullOrEmpty(applicationId);
        }

        internal static string NormalizeOptionalIdentifier(string value, string parameterName)
        {
            if (value == null)
            {
                return string.Empty;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                return string.Empty;
            }

            if (value.Length > MaximumIdentifierLength)
            {
                throw new ArgumentException(
                    $"配置标识不得超过 {MaximumIdentifierLength} 位。",
                    parameterName);
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if (char.IsWhiteSpace(character) || character == '\0')
                {
                    throw new ArgumentException(
                        "配置标识不能包含空白或空字符。",
                        parameterName);
                }
            }

            return value;
        }
    }

    /// <summary>
    /// 一个逻辑广告位在 Android 与 iOS 上的独立广告单元 ID。
    /// 当前 provider 只实现插屏与激励广告，其他格式必须由其他明确 provider 处理。
    /// </summary>
    public sealed class GoogleMobileAdsAdUnitConfiguration
    {
        public GoogleMobileAdsAdUnitConfiguration(
            AdvertisementPlacementId placementId,
            AdvertisementFormat format,
            string androidAdUnitId,
            string iosAdUnitId)
        {
            if (!placementId.IsValid)
            {
                throw new ArgumentException("广告位标识不能为空。", nameof(placementId));
            }

            if (format != AdvertisementFormat.Interstitial
                && format != AdvertisementFormat.Rewarded)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(format),
                    format,
                    "Google Mobile Ads provider 一期只支持插屏与激励广告。");
            }

            AndroidAdUnitId = GoogleMobileAdsConfiguration.NormalizeOptionalIdentifier(
                androidAdUnitId,
                nameof(androidAdUnitId));
            IosAdUnitId = GoogleMobileAdsConfiguration.NormalizeOptionalIdentifier(
                iosAdUnitId,
                nameof(iosAdUnitId));
            if (string.IsNullOrEmpty(AndroidAdUnitId) && string.IsNullOrEmpty(IosAdUnitId))
            {
                throw new ArgumentException(
                    "广告位至少需要一个目标平台的广告单元 ID。",
                    nameof(androidAdUnitId));
            }

            PlacementId = placementId;
            Format = format;
        }

        public AdvertisementPlacementId PlacementId { get; }

        public AdvertisementFormat Format { get; }

        public string AndroidAdUnitId { get; }

        public string IosAdUnitId { get; }

        internal bool TryGetCurrentPlatformAdUnitId(out string adUnitId)
        {
#if UNITY_EDITOR
            adUnitId = string.Empty;
#elif UNITY_ANDROID
            adUnitId = AndroidAdUnitId;
#elif UNITY_IOS
            adUnitId = IosAdUnitId;
#else
            adUnitId = string.Empty;
#endif
            return !string.IsNullOrEmpty(adUnitId);
        }
    }

    internal readonly struct GoogleMobileAdsPlacementKey :
        IEquatable<GoogleMobileAdsPlacementKey>
    {
        public GoogleMobileAdsPlacementKey(
            AdvertisementPlacementId placementId,
            AdvertisementFormat format)
        {
            PlacementId = placementId;
            Format = format;
        }

        public AdvertisementPlacementId PlacementId { get; }

        public AdvertisementFormat Format { get; }

        public bool Equals(GoogleMobileAdsPlacementKey other)
        {
            return PlacementId == other.PlacementId && Format == other.Format;
        }

        public override bool Equals(object obj)
        {
            return obj is GoogleMobileAdsPlacementKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (PlacementId.GetHashCode() * 397) ^ (int)Format;
            }
        }
    }
}
