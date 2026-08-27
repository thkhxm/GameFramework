using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TGF.Game.Presentation.UI
{
    /// <summary>
    /// 在一个根节点下维护固定八层 Canvas，层级缺失时以确定性参数补齐。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UiRoot : MonoBehaviour
    {
        public const int LayerSortingStep = 100;

        private readonly Dictionary<UiLayer, RectTransform> layers =
            new Dictionary<UiLayer, RectTransform>();

        public IReadOnlyDictionary<UiLayer, RectTransform> Layers => layers;

        private void Awake()
        {
            EnsureHierarchy();
        }

        public void EnsureHierarchy()
        {
            layers.Clear();
            foreach (UiLayer layer in Enum.GetValues(typeof(UiLayer)))
            {
                string layerName = layer.ToString();
                Transform existing = transform.Find(layerName);
                RectTransform layerRoot;
                if (existing == null)
                {
                    var layerObject = new GameObject(
                        layerName,
                        typeof(RectTransform),
                        typeof(Canvas),
                        typeof(CanvasScaler),
                        typeof(GraphicRaycaster));
                    layerRoot = layerObject.GetComponent<RectTransform>();
                    layerRoot.SetParent(transform, false);
                }
                else
                {
                    layerRoot = existing as RectTransform;
                    if (layerRoot == null)
                    {
                        throw new InvalidOperationException($"UI 层 {layerName} 必须使用 RectTransform。");
                    }
                }

                ConfigureLayer(layerRoot, layer);
                layers.Add(layer, layerRoot);
            }
        }

        public RectTransform GetLayer(UiLayer layer)
        {
            if (layers.Count != Enum.GetValues(typeof(UiLayer)).Length)
            {
                EnsureHierarchy();
            }

            if (!layers.TryGetValue(layer, out RectTransform result) || result == null)
            {
                throw new InvalidOperationException($"UI 层尚未创建：{layer}。");
            }

            return result;
        }

        public static UiRoot CreateRuntime(string name = "UIRoot")
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(UiRoot));
            var rect = root.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            UiRoot uiRoot = root.GetComponent<UiRoot>();
            uiRoot.EnsureHierarchy();
            return uiRoot;
        }

        private static void ConfigureLayer(RectTransform layerRoot, UiLayer layer)
        {
            layerRoot.anchorMin = Vector2.zero;
            layerRoot.anchorMax = Vector2.one;
            layerRoot.pivot = new Vector2(0.5f, 0.5f);
            layerRoot.offsetMin = Vector2.zero;
            layerRoot.offsetMax = Vector2.zero;
            layerRoot.localScale = Vector3.one;
            layerRoot.SetSiblingIndex((int)layer);

            Canvas canvas = GetOrAdd<Canvas>(layerRoot.gameObject);
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.overrideSorting = true;
            canvas.sortingOrder = (int)layer * LayerSortingStep;

            CanvasScaler scaler = GetOrAdd<CanvasScaler>(layerRoot.gameObject);
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            GetOrAdd<GraphicRaycaster>(layerRoot.gameObject);
        }

        private static T GetOrAdd<T>(GameObject target)
            where T : Component
        {
            T component = target.GetComponent<T>();
            return component != null ? component : target.AddComponent<T>();
        }
    }
}
