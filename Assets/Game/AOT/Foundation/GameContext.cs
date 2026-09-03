using System;

namespace TGF.Game.Foundation
{
    public interface IGameContext
    {
        ILogService Log { get; }

        ITimeService Time { get; }

        IResourceService Resources { get; }

        IConfigService Config { get; }

        INetworkService Network { get; }

        ISaveService Save { get; }

        IPlatformService Platform { get; }

        IAuthenticationService Authentication { get; }

        IAdvertisementService Advertisements { get; }

        IAnalyticsService Analytics { get; }

        ILocalizationService Localization { get; }

        IAudioService Audio { get; }

        IPerformanceService Performance { get; }
    }

    /// <summary>
    /// 由唯一 Composition Root 显式创建的稳定服务上下文。
    /// </summary>
    public sealed class GameContext : IGameContext
    {
        public GameContext(
            ILogService log,
            ITimeService time,
            IResourceService resources,
            IConfigService config,
            INetworkService network,
            ISaveService save,
            IPlatformService platform,
            IAuthenticationService authentication,
            IAdvertisementService advertisements,
            IAnalyticsService analytics,
            ILocalizationService localization,
            IAudioService audio,
            IPerformanceService performance)
        {
            Log = log ?? throw new ArgumentNullException(nameof(log));
            Time = time ?? throw new ArgumentNullException(nameof(time));
            Resources = resources ?? throw new ArgumentNullException(nameof(resources));
            Config = config ?? throw new ArgumentNullException(nameof(config));
            Network = network ?? throw new ArgumentNullException(nameof(network));
            Save = save ?? throw new ArgumentNullException(nameof(save));
            Platform = platform ?? throw new ArgumentNullException(nameof(platform));
            Authentication = authentication ?? throw new ArgumentNullException(nameof(authentication));
            Advertisements = advertisements ?? throw new ArgumentNullException(nameof(advertisements));
            Analytics = analytics ?? throw new ArgumentNullException(nameof(analytics));
            Localization = localization ?? throw new ArgumentNullException(nameof(localization));
            Audio = audio ?? throw new ArgumentNullException(nameof(audio));
            Performance = performance ?? throw new ArgumentNullException(nameof(performance));
        }

        public ILogService Log { get; }

        public ITimeService Time { get; }

        public IResourceService Resources { get; }

        public IConfigService Config { get; }

        public INetworkService Network { get; }

        public ISaveService Save { get; }

        public IPlatformService Platform { get; }

        public IAuthenticationService Authentication { get; }

        public IAdvertisementService Advertisements { get; }

        public IAnalyticsService Analytics { get; }

        public ILocalizationService Localization { get; }

        public IAudioService Audio { get; }

        public IPerformanceService Performance { get; }
    }
}
