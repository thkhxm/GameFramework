using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.SDK.Composition;
using TGF.Game.SDK.Runtime;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.ThirdPartySdk
{
    public sealed class ThirdPartySdkDefaultPlayModeTests
    {
        [UnityTest]
        public IEnumerator sdk_none装配应在PlayMode按顺序启停且始终保持禁用() =>
            UniTask.ToCoroutine(async () =>
            {
                var composition = SdkCompositionFactory.Create();
                Assert.That(SdkCompositionFactory.SelectionId, Is.EqualTo("sdk-none"));
                Assert.That(SdkCompositionFactory.GraphSha256, Has.Length.EqualTo(64));
                Assert.That(composition.ServicesInStartOrder, Has.Count.EqualTo(3));
                Assert.That(composition.Authentication, Is.TypeOf<DisabledAuthenticationService>());
                Assert.That(composition.Advertisements, Is.TypeOf<DisabledAdvertisementService>());
                Assert.That(composition.Analytics, Is.TypeOf<DisabledAnalyticsService>());

                try
                {
                    for (var index = 0; index < composition.ServicesInStartOrder.Count; index++)
                    {
                        await composition.ServicesInStartOrder[index].InitializeAsync(
                            CancellationToken.None);
                    }

                    Assert.That(composition.Authentication.State, Is.EqualTo(SdkCapabilityState.Disabled));
                    Assert.That(composition.Advertisements.State, Is.EqualTo(SdkCapabilityState.Disabled));
                    Assert.That(composition.Analytics.State, Is.EqualTo(SdkCapabilityState.Disabled));
                    Assert.That(composition.Authentication.IsAvailable, Is.False);
                    Assert.That(composition.Advertisements.IsAvailable, Is.False);
                    Assert.That(composition.Analytics.IsAvailable, Is.False);

                    var authentication = await composition.Authentication.AuthenticateAsync(
                        new AuthenticationRequest(new SdkProviderId("playmode.authentication")),
                        CancellationToken.None);
                    Assert.That(authentication.Succeeded, Is.False);
                    Assert.That(
                        authentication.Failure.Value.Code,
                        Is.EqualTo(FrameworkErrorCode.SdkProviderNotConfigured));
                }
                finally
                {
                    for (var index = composition.ServicesInStartOrder.Count - 1;
                         index >= 0;
                         index--)
                    {
                        await composition.ServicesInStartOrder[index].ShutdownAsync(
                            CancellationToken.None);
                    }
                }

                for (var index = 0; index < composition.ServicesInStartOrder.Count; index++)
                {
                    Assert.That(
                        ((ISdkCapabilityService)composition.ServicesInStartOrder[index]).State,
                        Is.EqualTo(SdkCapabilityState.Shutdown));
                }
            });
    }
}
