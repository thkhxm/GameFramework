using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Bootstrap;
using TGF.Game.Presentation.Effects;
using UnityEngine.TestTools;

namespace TGF.Game.Tests.PlayMode.Stage3
{
    public sealed class FrameworkTweenSmokeTests
    {
        [UnityTest]
        public IEnumerator 正时长冒烟等待正式表现服务完成() =>
            UniTask.ToCoroutine(async () =>
            {
                using (IPresentationTweenService tweens = PresentationTweenServiceFactory.Create())
                {
                    UniTask smoke = FrameworkFullSmokeAcceptance.ValidateDotweenAotAsync(
                        tweens, CancellationToken.None);
                    Assert.That(smoke.Status, Is.EqualTo(UniTaskStatus.Pending));
                    await smoke;
                }
            });

        [Test]
        public void 未到终值时拒绝完成并释放本次所有者()
        {
            var tweens = new IncompleteTweenService(waitForCancellation: false);
            Assert.Throws<InvalidOperationException>(() =>
                FrameworkFullSmokeAcceptance.ValidateDotweenAotAsync(tweens, CancellationToken.None)
                    .GetAwaiter().GetResult());
            Assert.That(tweens.ReleasedOwner, Is.SameAs(tweens.StartedOwner));
        }

        [UnityTest]
        public IEnumerator 冒烟超时后取消服务并释放本次所有者() =>
            UniTask.ToCoroutine(async () =>
            {
                var tweens = new IncompleteTweenService(waitForCancellation: true);
                try
                {
                    await FrameworkFullSmokeAcceptance.ValidateDotweenAotAsync(tweens, CancellationToken.None);
                    Assert.Fail("挂起的 Tween 不应通过冒烟。");
                }
                catch (TimeoutException)
                {
                    Assert.That(tweens.Token.IsCancellationRequested, Is.True);
                    Assert.That(tweens.ReleasedOwner, Is.SameAs(tweens.StartedOwner));
                }
            });

        [UnityTest]
        public IEnumerator 提前关闭时保留生命周期取消并释放本次所有者() =>
            UniTask.ToCoroutine(async () =>
            {
                using (var lifetime = new CancellationTokenSource())
                {
                    var tweens = new IncompleteTweenService(waitForCancellation: true);
                    UniTask smoke = FrameworkFullSmokeAcceptance.ValidateDotweenAotAsync(tweens, lifetime.Token);
                    lifetime.Cancel();
                    Assert.That(await smoke.SuppressCancellationThrow(), Is.True);
                    Assert.That(tweens.Token.IsCancellationRequested, Is.True);
                    Assert.That(tweens.ReleasedOwner, Is.SameAs(tweens.StartedOwner));
                }
            });

        private sealed class IncompleteTweenService : IPresentationTweenService
        {
            private readonly bool waitForCancellation;

            public object StartedOwner { get; private set; }
            public object ReleasedOwner { get; private set; }
            public CancellationToken Token { get; private set; }

            public IncompleteTweenService(bool waitForCancellation)
            {
                this.waitForCancellation = waitForCancellation;
            }

            public UniTask TweenFloatAsync(
                object owner, float from, float to, float durationSeconds, PresentationEase ease,
                Action<float> apply, CancellationToken token)
            {
                Assert.That(durationSeconds, Is.Positive);
                Assert.That(owner, Is.Not.Null);
                StartedOwner = owner;
                Token = token;
                apply(from);
                return waitForCancellation ? UniTask.WaitUntilCanceled(token) : UniTask.CompletedTask;
            }

            public void Release(object owner) => ReleasedOwner = owner;
            public void Cancel(object owner) => Assert.Fail("冒烟应释放本次所有者。");
            public void Dispose() => Assert.Fail("冒烟应保留表现层共享服务。");
        }
    }
}
