using System;
using System.Collections.Generic;
using System.Linq;
using TGF.Game.ConfigGenerated;
using TGF.Game.Presentation.UI;

namespace TGF.Game.HotUpdate.UI.Demo
{
    /// <summary>
    /// 把只读 Luban 道具快照转换为复用列表数据，不持有 View 或 Unity 资源。
    /// </summary>
    public sealed class InventoryListDataSource : IReusableListDataSource
    {
        private readonly IReadOnlyList<ItemDefinition> items;
        private readonly Func<string, string> localize;

        public InventoryListDataSource(GameConfigCatalog catalog, Func<string, string> localize)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            this.localize = localize ?? throw new ArgumentNullException(nameof(localize));
            items = catalog.Items.Values.OrderBy(item => item.Id).ToArray();
        }

        public int Count => items.Count;

        public ReusableListItemData GetItem(int index)
        {
            if (index < 0 || index >= items.Count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            ItemDefinition item = items[index];
            return new ReusableListItemData(
                localize(item.NameLocalizationKey),
                $"ID {item.Id} · {item.Rarity} · 最大堆叠 {item.MaxStack}");
        }
    }
}
