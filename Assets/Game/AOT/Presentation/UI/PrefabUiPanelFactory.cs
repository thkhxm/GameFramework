using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Foundation;
using TGF.Game.Presentation.Effects;
using UnityEngine;

namespace TGF.Game.Presentation.UI
{
    /// <summary>
    /// 通过统一资源服务加载 Prefab，并把资源租约绑定到面板实例生命周期。
    /// </summary>
    public sealed class PrefabUiPanelFactory : IUiPanelFactory
    {
        private readonly IResourceService resources;
        private readonly IViewTransitionService transitions;

        public PrefabUiPanelFactory(IResourceService resources, IViewTransitionService transitions)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.transitions = transitions ?? throw new ArgumentNullException(nameof(transitions));
        }

        public async UniTask<IUiPanelLease> CreateAsync(
            UiPanelRegistration registration,
            Transform parent,
            CancellationToken token)
        {
            if (registration == null)
            {
                throw new ArgumentNullException(nameof(registration));
            }

            if (parent == null)
            {
                throw new ArgumentNullException(nameof(parent));
            }

            AssetLease<GameObject> assetLease = null;
            GameObject instance = null;
            try
            {
                assetLease = await resources.LoadAssetAsync<GameObject>(registration.PrefabAssetId, token);
                token.ThrowIfCancellationRequested();
                instance = UnityEngine.Object.Instantiate(assetLease.Asset, parent, false);
                instance.name = registration.Id.Value;

                IUiPanel panel = FindSinglePanel(instance);
                if (panel is IUiPanelBinding binding)
                {
                    binding.Bind(registration.Id);
                }

                if (panel is IUiPanelTransitionBinding transitionBinding)
                {
                    transitionBinding.BindTransitions(transitions);
                }

                return new PrefabUiPanelLease(panel, instance, assetLease);
            }
            catch
            {
                if (instance != null)
                {
                    DestroyObject(instance);
                }

                assetLease?.Dispose();
                throw;
            }
        }

        private static IUiPanel FindSinglePanel(GameObject instance)
        {
            IUiPanel result = null;
            foreach (MonoBehaviour behaviour in instance.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (!(behaviour is IUiPanel panel))
                {
                    continue;
                }

                if (result != null)
                {
                    throw new InvalidOperationException(
                        $"面板 Prefab {instance.name} 包含多个 IUiPanel 组件。");
                }

                result = panel;
            }

            return result ?? throw new InvalidOperationException(
                $"面板 Prefab {instance.name} 未包含 IUiPanel 组件。");
        }

        private static void DestroyObject(UnityEngine.Object target)
        {
            if (Application.isPlaying)
            {
                UnityEngine.Object.Destroy(target);
            }
            else
            {
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private sealed class PrefabUiPanelLease : IUiPanelLease
        {
            private readonly AssetLease<GameObject> assetLease;
            private bool released;

            public PrefabUiPanelLease(
                IUiPanel panel,
                GameObject instance,
                AssetLease<GameObject> assetLease)
            {
                Panel = panel ?? throw new ArgumentNullException(nameof(panel));
                Instance = instance != null ? instance : throw new ArgumentNullException(nameof(instance));
                this.assetLease = assetLease ?? throw new ArgumentNullException(nameof(assetLease));
            }

            public IUiPanel Panel { get; }

            public GameObject Instance { get; }

            public bool IsReleased => released;

            public void Dispose()
            {
                if (released)
                {
                    return;
                }

                released = true;
                Panel.Release();
                if (Instance != null)
                {
                    DestroyObject(Instance);
                }

                assetLease.Dispose();
            }
        }
    }
}
