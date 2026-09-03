using System;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Advertisements.GoogleMobileAds
{
    /// <summary>
    /// Composition 仅通过此工厂创建 Google Mobile Ads adapter，避免把厂商类型泄漏到核心层。
    /// </summary>
    public static class GoogleMobileAdsAdapterFactory
    {
        public static IAdvertisementProviderAdapter Create(
            GoogleMobileAdsConfiguration configuration,
            ISdkActivationPolicy activationPolicy)
        {
            if (configuration == null)
            {
                throw new ArgumentNullException(nameof(configuration));
            }

            if (activationPolicy == null)
            {
                throw new ArgumentNullException(nameof(activationPolicy));
            }

            return new GoogleMobileAdsAdvertisementAdapter(configuration, activationPolicy);
        }
    }
}
