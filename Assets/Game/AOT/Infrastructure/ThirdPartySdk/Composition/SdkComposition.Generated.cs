using TGF.Game.Foundation;
using TGF.Game.SDK.Runtime;

namespace TGF.Game.SDK.Composition
{
    /// <summary>
    /// sdk-none 的可提交生成基线。非默认选择由锁文件确定性重建本文件与 asmdef。
    /// </summary>
    public static class SdkCompositionFactory
    {
        public const string SelectionId = "sdk-none";
        public const string GraphSha256 =
            "c7b9fdd3b9ec365b78476a3aa87a90dc79ad43e9e91171b638609766e79ad38c";

        public static SdkComposition Create()
        {
            var authentication = new DisabledAuthenticationService();
            var advertisements = new DisabledAdvertisementService();
            var analytics = new DisabledAnalyticsService();
            return new SdkComposition(
                authentication,
                advertisements,
                analytics,
                new IFrameworkService[]
                {
                    authentication,
                    advertisements,
                    analytics,
                });
        }
    }
}
