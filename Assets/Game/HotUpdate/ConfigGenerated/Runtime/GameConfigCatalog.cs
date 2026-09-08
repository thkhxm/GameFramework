using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using Cysharp.Threading.Tasks;
using Luban;
using TGF.Game.ConfigGenerated.Game;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.ConfigGenerated
{
    /// <summary>
    /// Luban 二进制表在 ConfigPackage 中使用的稳定标识。
    /// </summary>
    public static class LubanConfigIds
    {
        public const string MetadataName = "game_tbconfigpackagemetadata";
        public const string ItemName = "game_tbitemconfig";
        public const string StarterLoadoutName = "game_tbstarterloadout";

        public static readonly ConfigId Metadata = new ConfigId(MetadataName);
        public static readonly ConfigId Items = new ConfigId(ItemName);
        public static readonly ConfigId StarterLoadout = new ConfigId(StarterLoadoutName);
    }

    /// <summary>
    /// 对外暴露的不可变配置包版本信息。
    /// </summary>
    public readonly struct ConfigPackageVersion
    {
        public ConfigPackageVersion(string schemaVersion, string dataVersion, string minimumClientVersion)
        {
            SchemaVersion = schemaVersion ?? string.Empty;
            DataVersion = dataVersion ?? string.Empty;
            MinimumClientVersion = minimumClientVersion ?? string.Empty;
        }

        public string SchemaVersion { get; }

        public string DataVersion { get; }

        public string MinimumClientVersion { get; }
    }

    /// <summary>
    /// 业务使用的不可变道具配置快照，不向调用方泄漏 Luban 的可变引用字段。
    /// </summary>
    public readonly struct ItemDefinition
    {
        public ItemDefinition(int id, string nameLocalizationKey, ItemRarity rarity, int maxStack)
        {
            Id = id;
            NameLocalizationKey = nameLocalizationKey ?? string.Empty;
            Rarity = rarity;
            MaxStack = maxStack;
        }

        public int Id { get; }

        public string NameLocalizationKey { get; }

        public ItemRarity Rarity { get; }

        public int MaxStack { get; }
    }

    /// <summary>
    /// 新玩家初始配置的不可变快照。
    /// </summary>
    public readonly struct StarterLoadoutDefinition
    {
        public StarterLoadoutDefinition(int itemId, int itemCount)
        {
            ItemId = itemId;
            ItemCount = itemCount;
        }

        public int ItemId { get; }

        public int ItemCount { get; }
    }

    /// <summary>
    /// 从 IConfigService 读取 Luban 二进制，并只发布不可变业务快照。
    /// </summary>
    public sealed class GameConfigCatalog
    {
        private readonly IReadOnlyDictionary<int, ItemDefinition> items;

        private GameConfigCatalog(
            ConfigPackageVersion version,
            IReadOnlyDictionary<int, ItemDefinition> items,
            StarterLoadoutDefinition starterLoadout)
        {
            Version = version;
            this.items = items ?? throw new ArgumentNullException(nameof(items));
            StarterLoadout = starterLoadout;
        }

        public ConfigPackageVersion Version { get; }

        public IReadOnlyDictionary<int, ItemDefinition> Items => items;

        public StarterLoadoutDefinition StarterLoadout { get; }

        public bool TryGetItem(int id, out ItemDefinition item) => items.TryGetValue(id, out item);

        public ItemDefinition GetItem(int id)
        {
            if (!items.TryGetValue(id, out ItemDefinition item))
            {
                throw new KeyNotFoundException($"未找到道具配置：{id}。");
            }

            return item;
        }

        public static async UniTask<GameConfigCatalog> LoadAsync(
            IConfigService configService,
            CancellationToken token)
        {
            if (configService == null)
            {
                throw new ArgumentNullException(nameof(configService));
            }

            token.ThrowIfCancellationRequested();
            ConfigSnapshot metadata = await configService.GetAsync(LubanConfigIds.Metadata, token);
            ConfigSnapshot itemTable = await configService.GetAsync(LubanConfigIds.Items, token);
            ConfigSnapshot starterLoadout = await configService.GetAsync(LubanConfigIds.StarterLoadout, token);

            var buffers = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                [LubanConfigIds.MetadataName] = RequireData(metadata, LubanConfigIds.Metadata),
                [LubanConfigIds.ItemName] = RequireData(itemTable, LubanConfigIds.Items),
                [LubanConfigIds.StarterLoadoutName] = RequireData(starterLoadout, LubanConfigIds.StarterLoadout),
            };

            // 基础目录只读取自己声明的三张表，新增产品表不改变既有探针契约。
            TbConfigPackageMetadata metadataTable;
            TbItemConfig itemsTable;
            TbStarterLoadout starterTable;
            try
            {
                metadataTable = new TbConfigPackageMetadata(new ByteBuf(buffers[LubanConfigIds.MetadataName]));
                itemsTable = new TbItemConfig(new ByteBuf(buffers[LubanConfigIds.ItemName]));
                starterTable = new TbStarterLoadout(new ByteBuf(buffers[LubanConfigIds.StarterLoadoutName]));
            }
            catch (Exception exception) when (!(exception is OperationCanceledException))
            {
                throw new InvalidOperationException("Luban 配置包反序列化或外键解析失败。", exception);
            }

            var itemSnapshots = new Dictionary<int, ItemDefinition>(itemsTable.DataList.Count);
            foreach (ItemConfig generated in itemsTable.DataList)
            {
                itemSnapshots.Add(
                    generated.Id,
                    new ItemDefinition(
                        generated.Id,
                        generated.NameLocalizationKey,
                        generated.Rarity,
                        generated.MaxStack));
            }

            if (!itemSnapshots.ContainsKey(starterTable.StarterItemId))
            {
                throw new InvalidOperationException(
                    $"初始道具外键不存在：{starterTable.StarterItemId}。");
            }

            var version = new ConfigPackageVersion(
                metadataTable.SchemaVersion,
                metadataTable.DataVersion,
                metadataTable.MinimumClientVersion);
            if (string.IsNullOrWhiteSpace(version.SchemaVersion)
                || string.IsNullOrWhiteSpace(version.DataVersion)
                || string.IsNullOrWhiteSpace(version.MinimumClientVersion))
            {
                throw new InvalidOperationException("配置包版本元数据不完整。");
            }

            if (!string.IsNullOrWhiteSpace(configService.DataVersion)
                && !string.Equals(configService.DataVersion, version.DataVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"资源服务配置版本 {configService.DataVersion} 与 Luban 数据版本 {version.DataVersion} 不一致。");
            }

            return new GameConfigCatalog(
                version,
                new ReadOnlyDictionary<int, ItemDefinition>(itemSnapshots),
                new StarterLoadoutDefinition(
                    starterTable.StarterItemId,
                    starterTable.StarterItemCount));
        }

        private static byte[] RequireData(ConfigSnapshot snapshot, ConfigId expectedId)
        {
            if (snapshot == null)
            {
                throw new InvalidOperationException($"配置服务未返回配置：{expectedId}。");
            }

            if (!snapshot.Id.Equals(expectedId))
            {
                throw new InvalidOperationException(
                    $"配置标识不匹配，期望 {expectedId}，实际 {snapshot.Id}。");
            }

            byte[] data = snapshot.CopyData();
            if (data.Length == 0)
            {
                throw new InvalidOperationException($"配置数据为空：{expectedId}。");
            }

            return data;
        }
    }
}
