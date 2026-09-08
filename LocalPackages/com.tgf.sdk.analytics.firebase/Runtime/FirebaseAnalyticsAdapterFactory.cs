using System;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Analytics.Firebase
{
    /// <summary>
    /// Firebase 埋点 adapter 的唯一强类型构造入口；构造本身不触发 Firebase 全局初始化。
    /// </summary>
    public static class FirebaseAnalyticsAdapterFactory
    {
        public static FirebaseAnalyticsSinkAdapter Create(ISdkActivationPolicy activationPolicy)
        {
            if (activationPolicy == null)
            {
                throw new ArgumentNullException(nameof(activationPolicy));
            }

            return new FirebaseAnalyticsSinkAdapter(activationPolicy);
        }
    }
}
