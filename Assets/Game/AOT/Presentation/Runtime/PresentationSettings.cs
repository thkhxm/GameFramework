using System;
using System.Collections.Generic;
using TGF.Game.Contracts;
using TGF.Game.Presentation.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Scripting.APIUpdating;

namespace TGF.Game.Presentation.Runtime
{
    [Serializable]
    public sealed class UiPanelAssetEntry
    {
        [SerializeField]
        private string panelId = string.Empty;

        [SerializeField]
        private string assetId = string.Empty;

        [SerializeField]
        private UiLayer layer = UiLayer.Normal;

        [SerializeField]
        private UiCachePolicy cachePolicy = UiCachePolicy.RetainInstance;

        [SerializeField]
        private bool closesOnBack = true;

        [SerializeField]
        private bool coversPrevious;

        [SerializeField]
        private bool usesMask;

        public UiPanelRegistration CreateRegistration()
        {
            return new UiPanelRegistration(
                new UiPanelId(panelId),
                new AssetId(assetId),
                layer,
                cachePolicy,
                closesOnBack,
                coversPrevious,
                usesMask);
        }

        public void Configure(
            string stablePanelId,
            string stableAssetId,
            UiLayer targetLayer,
            UiCachePolicy targetCachePolicy,
            bool closeOnBack,
            bool coverPrevious,
            bool useMask)
        {
            panelId = stablePanelId ?? string.Empty;
            assetId = stableAssetId ?? string.Empty;
            layer = targetLayer;
            cachePolicy = targetCachePolicy;
            closesOnBack = closeOnBack;
            coversPrevious = coverPrevious;
            usesMask = useMask;
        }
    }

    /// <summary>
    /// 表现层可更新注册数据；业务不直接散落 Prefab 地址和层级策略。
    /// </summary>
    [MovedFrom(
        true,
        "TGF.Game.Presentation.Runtime",
        "TGF.Game.Presentation.AOT",
        "Stage4PresentationSettings")]
    [CreateAssetMenu(fileName = "PresentationSettings", menuName = "TGF/表现层设置")]
    public sealed class PresentationSettings : ScriptableObject
    {
        [SerializeField]
        private InputActionAsset inputActions;

        [SerializeField]
        private UiRoot uiRootPrefab;

        [SerializeField]
        private UiPanelAssetEntry[] panels = Array.Empty<UiPanelAssetEntry>();

        public InputActionAsset InputActions => inputActions;

        public UiRoot UiRootPrefab => uiRootPrefab;

        public IReadOnlyList<UiPanelAssetEntry> Panels => panels;

        public void Configure(
            InputActionAsset actions,
            UiRoot rootPrefab,
            UiPanelAssetEntry[] panelEntries)
        {
            inputActions = actions != null ? actions : throw new ArgumentNullException(nameof(actions));
            uiRootPrefab = rootPrefab != null ? rootPrefab : throw new ArgumentNullException(nameof(rootPrefab));
            panels = panelEntries == null
                ? Array.Empty<UiPanelAssetEntry>()
                : (UiPanelAssetEntry[])panelEntries.Clone();
        }

        public void ValidateOrThrow()
        {
            if (inputActions == null)
            {
                throw new InvalidOperationException("表现层设置缺少 InputActionAsset。");
            }

            if (uiRootPrefab == null)
            {
                throw new InvalidOperationException("表现层设置缺少 UiRoot Prefab。");
            }

            var ids = new HashSet<UiPanelId>();
            foreach (UiPanelAssetEntry entry in panels)
            {
                if (entry == null)
                {
                    throw new InvalidOperationException("表现层面板注册表包含空条目。");
                }

                UiPanelRegistration registration = entry.CreateRegistration();
                if (!ids.Add(registration.Id))
                {
                    throw new InvalidOperationException($"表现层面板标识重复：{registration.Id}。");
                }
            }
        }
    }
}
