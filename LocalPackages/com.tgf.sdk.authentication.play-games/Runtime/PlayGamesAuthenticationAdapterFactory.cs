using TGF.Game.Contracts;

namespace TGF.Game.SDK.Authentication.PlayGames
{
    /// <summary>
    /// 创建固定 Play Games provider 标识的认证 adapter。
    /// </summary>
    public sealed class PlayGamesAuthenticationAdapterFactory
    {
        public const string ProviderIdValue = "play-games";

        private static readonly SdkProviderId ProviderIdentifier =
            new SdkProviderId(ProviderIdValue);

        public static SdkProviderId ProviderId => ProviderIdentifier;

        public PlayGamesAuthenticationAdapter Create()
        {
            return new PlayGamesAuthenticationAdapter(ProviderIdentifier);
        }
    }
}
