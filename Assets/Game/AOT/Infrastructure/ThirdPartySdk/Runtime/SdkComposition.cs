using System;
using System.Collections.Generic;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Runtime
{
    /// <summary>
    /// 由确定性生成器创建的 SDK 服务图；列表顺序同时定义初始化顺序。
    /// </summary>
    public sealed class SdkComposition
    {
        private readonly IReadOnlyList<IFrameworkService> servicesInStartOrder;

        public SdkComposition(
            IAuthenticationService authentication,
            IAdvertisementService advertisements,
            IAnalyticsService analytics,
            IEnumerable<IFrameworkService> servicesInStartOrder)
        {
            Authentication = authentication ?? throw new ArgumentNullException(nameof(authentication));
            Advertisements = advertisements ?? throw new ArgumentNullException(nameof(advertisements));
            Analytics = analytics ?? throw new ArgumentNullException(nameof(analytics));
            if (servicesInStartOrder == null)
            {
                throw new ArgumentNullException(nameof(servicesInStartOrder));
            }

            var snapshot = new List<IFrameworkService>();
            foreach (var service in servicesInStartOrder)
            {
                if (service == null)
                {
                    throw new ArgumentException("SDK 服务图不能包含空服务。", nameof(servicesInStartOrder));
                }

                for (var index = 0; index < snapshot.Count; index++)
                {
                    if (ReferenceEquals(snapshot[index], service))
                    {
                        throw new ArgumentException("SDK 服务图不能重复包含同一实例。", nameof(servicesInStartOrder));
                    }
                }

                snapshot.Add(service);
            }

            RequireService(snapshot, Authentication, nameof(authentication));
            RequireService(snapshot, Advertisements, nameof(advertisements));
            RequireService(snapshot, Analytics, nameof(analytics));
            this.servicesInStartOrder = Array.AsReadOnly(snapshot.ToArray());
        }

        public IAuthenticationService Authentication { get; }

        public IAdvertisementService Advertisements { get; }

        public IAnalyticsService Analytics { get; }

        public IReadOnlyList<IFrameworkService> ServicesInStartOrder => servicesInStartOrder;

        private static void RequireService(
            IReadOnlyList<IFrameworkService> services,
            IFrameworkService expected,
            string parameterName)
        {
            for (var index = 0; index < services.Count; index++)
            {
                if (ReferenceEquals(services[index], expected))
                {
                    return;
                }
            }

            throw new ArgumentException(
                "SDK 服务图必须包含每个公开能力门面。",
                parameterName);
        }
    }
}
