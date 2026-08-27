using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TGF.Game.Contracts;
using TGF.Game.Presentation.UI;
using UnityEngine;

namespace TGF.Game.Tests.EditMode.Stage4
{
    public sealed class UiServiceLifecycleTests
    {
        [Test]
        public async Task 面板应覆盖返回缓存并在最终释放时归还租约()
        {
            UiRoot root = UiRoot.CreateRuntime("Stage4UiTestRoot");
            var factory = new FakePanelFactory();
            var service = new UiService(root, factory);
            var normal = new UiPanelId("normal");
            var popup = new UiPanelId("popup");
            service.Register(new UiPanelRegistration(
                normal,
                new AssetId("normal.prefab"),
                UiLayer.Normal,
                UiCachePolicy.RetainInstance,
                true,
                false,
                false));
            service.Register(new UiPanelRegistration(
                popup,
                new AssetId("popup.prefab"),
                UiLayer.Popup,
                UiCachePolicy.DestroyOnClose,
                true,
                true,
                true));

            FakePanel normalPanel = (FakePanel)await service.OpenAsync(
                new UiOpenContext(normal),
                CancellationToken.None);
            await service.OpenAsync(new UiOpenContext(popup), CancellationToken.None);

            Assert.That(normalPanel.CoverCount, Is.EqualTo(1));
            Assert.That(await service.BackAsync(CancellationToken.None), Is.True);
            Assert.That(normalPanel.RevealCount, Is.EqualTo(1));
            Assert.That(factory.ReleasedCount, Is.EqualTo(1));

            Assert.That(await service.CloseAsync(normal, CancellationToken.None), Is.True);
            Assert.That(factory.ReleasedCount, Is.EqualTo(1), "缓存面板关闭时不得释放资源租约。");
            FakePanel reopened = (FakePanel)await service.OpenAsync(
                new UiOpenContext(normal),
                CancellationToken.None);
            Assert.That(reopened, Is.SameAs(normalPanel));
            Assert.That(factory.CreatedCount, Is.EqualTo(2));

            service.Dispose();
            Assert.That(factory.ReleasedCount, Is.EqualTo(2));
            UnityEngine.Object.DestroyImmediate(root.gameObject);
        }
    }

    public sealed class FakePanelFactory : IUiPanelFactory
    {
        public int CreatedCount { get; private set; }

        public int ReleasedCount { get; private set; }

        public UniTask<IUiPanelLease> CreateAsync(
            UiPanelRegistration registration,
            Transform parent,
            CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var instance = new GameObject(registration.Id.Value, typeof(RectTransform), typeof(FakePanel));
            instance.transform.SetParent(parent, false);
            FakePanel panel = instance.GetComponent<FakePanel>();
            panel.Bind(registration.Id);
            CreatedCount++;
            return UniTask.FromResult<IUiPanelLease>(new FakePanelLease(panel, instance, this));
        }

        private sealed class FakePanelLease : IUiPanelLease
        {
            private readonly FakePanelFactory owner;

            public FakePanelLease(FakePanel panel, GameObject instance, FakePanelFactory owner)
            {
                Panel = panel;
                Instance = instance;
                this.owner = owner;
            }

            public IUiPanel Panel { get; }

            public GameObject Instance { get; }

            public bool IsReleased { get; private set; }

            public void Dispose()
            {
                if (IsReleased)
                {
                    return;
                }

                IsReleased = true;
                Panel.Release();
                owner.ReleasedCount++;
                UnityEngine.Object.DestroyImmediate(Instance);
            }
        }
    }

    public sealed class FakePanel : MonoBehaviour, IUiPanel, IUiPanelBinding
    {
        public UiPanelId Id { get; private set; }

        public RectTransform Root => (RectTransform)transform;

        public bool IsCreated { get; private set; }

        public int CoverCount { get; private set; }

        public int RevealCount { get; private set; }

        public void Bind(UiPanelId panelId)
        {
            Id = panelId;
        }

        public UniTask OnCreateAsync(UiOpenContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            IsCreated = true;
            return UniTask.CompletedTask;
        }

        public UniTask OnOpenAsync(UiOpenContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            gameObject.SetActive(true);
            return UniTask.CompletedTask;
        }

        public UniTask OnCoverAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CoverCount++;
            return UniTask.CompletedTask;
        }

        public UniTask OnRevealAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            RevealCount++;
            return UniTask.CompletedTask;
        }

        public UniTask OnCloseAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            gameObject.SetActive(false);
            return UniTask.CompletedTask;
        }

        public void ResetForCache()
        {
        }

        public void Release()
        {
            IsCreated = false;
        }
    }
}
