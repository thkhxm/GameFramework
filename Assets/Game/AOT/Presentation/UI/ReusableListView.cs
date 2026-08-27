using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TGF.Game.Presentation.UI
{
    public readonly struct ReusableListItemData
    {
        public ReusableListItemData(string primaryText, string secondaryText)
        {
            PrimaryText = primaryText ?? string.Empty;
            SecondaryText = secondaryText ?? string.Empty;
        }

        public string PrimaryText { get; }

        public string SecondaryText { get; }
    }

    public interface IReusableListDataSource
    {
        int Count { get; }

        ReusableListItemData GetItem(int index);
    }

    [DisallowMultipleComponent]
    public sealed class ReusableListItemView : MonoBehaviour
    {
        [SerializeField]
        private TMP_Text primaryLabel;

        [SerializeField]
        private TMP_Text secondaryLabel;

        public int BoundIndex { get; private set; } = -1;

        public void Configure(TMP_Text primary, TMP_Text secondary)
        {
            primaryLabel = primary != null ? primary : throw new ArgumentNullException(nameof(primary));
            secondaryLabel = secondary;
        }

        public void Bind(int index, ReusableListItemData data)
        {
            if (index < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            if (primaryLabel == null)
            {
                throw new InvalidOperationException("复用列表 item 缺少主文本组件。");
            }

            BoundIndex = index;
            primaryLabel.text = data.PrimaryText;
            if (secondaryLabel != null)
            {
                secondaryLabel.text = data.SecondaryText;
            }
        }

        public void ClearBinding()
        {
            BoundIndex = -1;
            if (primaryLabel != null)
            {
                primaryLabel.text = string.Empty;
            }

            if (secondaryLabel != null)
            {
                secondaryLabel.text = string.Empty;
            }
        }
    }

    /// <summary>
    /// 固定复用可见 item 池，滚动和刷新时只重新绑定，不销毁重建列表项。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class ReusableListView : MonoBehaviour
    {
        [SerializeField]
        private ScrollRect scrollRect;

        [SerializeField]
        private RectTransform content;

        [SerializeField]
        private ReusableListItemView itemTemplate;

        [SerializeField]
        [Min(1f)]
        private float itemHeight = 72f;

        [SerializeField]
        [Range(0, 8)]
        private int extraBuffer = 2;

        private readonly List<ReusableListItemView> pool = new List<ReusableListItemView>();
        private IReusableListDataSource dataSource;
        private int firstVisibleIndex = -1;
        private bool initialized;

        public int PoolSize => pool.Count;

        public int FirstVisibleIndex => Mathf.Max(0, firstVisibleIndex);

        public void Configure(
            ScrollRect targetScrollRect,
            RectTransform targetContent,
            ReusableListItemView template,
            float rowHeight,
            int buffer)
        {
            if (initialized)
            {
                throw new InvalidOperationException("复用列表初始化后不能重新配置。");
            }

            scrollRect = targetScrollRect != null
                ? targetScrollRect
                : throw new ArgumentNullException(nameof(targetScrollRect));
            content = targetContent != null
                ? targetContent
                : throw new ArgumentNullException(nameof(targetContent));
            itemTemplate = template != null ? template : throw new ArgumentNullException(nameof(template));
            itemHeight = rowHeight > 0f ? rowHeight : throw new ArgumentOutOfRangeException(nameof(rowHeight));
            extraBuffer = Mathf.Clamp(buffer, 0, 8);
        }

        public void SetDataSource(IReusableListDataSource source)
        {
            dataSource = source ?? throw new ArgumentNullException(nameof(source));
            EnsureInitialized();
            UpdateContentHeight();
            firstVisibleIndex = -1;
            RefreshVisibleItems();
        }

        public void Refresh()
        {
            if (dataSource == null)
            {
                return;
            }

            EnsureInitialized();
            UpdateContentHeight();
            firstVisibleIndex = -1;
            RefreshVisibleItems();
        }

        private void OnEnable()
        {
            if (initialized)
            {
                scrollRect.onValueChanged.AddListener(OnScrollChanged);
                RefreshVisibleItems();
            }
        }

        private void OnDisable()
        {
            if (scrollRect != null)
            {
                scrollRect.onValueChanged.RemoveListener(OnScrollChanged);
            }
        }

        private void EnsureInitialized()
        {
            if (initialized)
            {
                return;
            }

            if (scrollRect == null || content == null || itemTemplate == null)
            {
                throw new InvalidOperationException("复用列表缺少 ScrollRect、Content 或 item 模板。");
            }

            if (itemHeight <= 0f)
            {
                throw new InvalidOperationException("复用列表 item 高度必须大于 0。");
            }

            RectTransform viewport = scrollRect.viewport != null
                ? scrollRect.viewport
                : scrollRect.GetComponent<RectTransform>();
            float viewportHeight = viewport != null ? viewport.rect.height : 0f;
            int visibleCount = viewportHeight > 0f
                ? Mathf.CeilToInt(viewportHeight / itemHeight)
                : 8;
            int desiredPoolSize = Mathf.Max(1, visibleCount + extraBuffer);
            itemTemplate.gameObject.SetActive(false);
            for (int index = 0; index < desiredPoolSize; index++)
            {
                ReusableListItemView instance = Instantiate(itemTemplate, content, false);
                instance.name = $"Item_{index}";
                instance.gameObject.SetActive(false);
                pool.Add(instance);
            }

            scrollRect.onValueChanged.AddListener(OnScrollChanged);
            initialized = true;
        }

        private void OnScrollChanged(Vector2 value)
        {
            RefreshVisibleItems();
        }

        private void UpdateContentHeight()
        {
            Vector2 size = content.sizeDelta;
            size.y = dataSource.Count * itemHeight;
            content.sizeDelta = size;
        }

        private void RefreshVisibleItems()
        {
            if (!initialized || dataSource == null)
            {
                return;
            }

            int maxFirst = Mathf.Max(0, dataSource.Count - pool.Count);
            int nextFirst = Mathf.Clamp(
                Mathf.FloorToInt(Mathf.Max(0f, content.anchoredPosition.y) / itemHeight),
                0,
                maxFirst);
            if (nextFirst == firstVisibleIndex)
            {
                RebindPool(nextFirst);
                return;
            }

            firstVisibleIndex = nextFirst;
            RebindPool(nextFirst);
        }

        private void RebindPool(int firstIndex)
        {
            for (int poolIndex = 0; poolIndex < pool.Count; poolIndex++)
            {
                int dataIndex = firstIndex + poolIndex;
                ReusableListItemView item = pool[poolIndex];
                if (dataIndex >= dataSource.Count)
                {
                    item.ClearBinding();
                    item.gameObject.SetActive(false);
                    continue;
                }

                RectTransform itemRect = (RectTransform)item.transform;
                itemRect.anchorMin = new Vector2(0f, 1f);
                itemRect.anchorMax = new Vector2(1f, 1f);
                itemRect.pivot = new Vector2(0.5f, 1f);
                itemRect.anchoredPosition = new Vector2(0f, -dataIndex * itemHeight);
                itemRect.sizeDelta = new Vector2(0f, itemHeight);
                item.Bind(dataIndex, dataSource.GetItem(dataIndex));
                item.gameObject.SetActive(true);
            }
        }
    }
}
