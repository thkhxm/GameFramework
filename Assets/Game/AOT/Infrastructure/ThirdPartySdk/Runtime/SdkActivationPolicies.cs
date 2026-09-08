using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    /// <summary>
    /// 干净检出与 sdk-none 使用的默认门禁；没有显式产品策略时始终拒绝隐私能力激活。
    /// </summary>
    public sealed class DefaultDenySdkActivationPolicy : ISdkActivationPolicy
    {
        public event System.Action<SdkActivationChange> ActivationChanged
        {
            add { }
            remove { }
        }

        public bool IsAdvertisementActivationAllowed(SdkProviderId providerId)
        {
            return false;
        }

        public bool IsAnalyticsActivationAllowed(SdkProviderId providerId)
        {
            return false;
        }
    }
}
