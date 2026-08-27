using System;
using System.Collections.Generic;
using System.Linq;
using TGF.Game.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;

namespace TGF.Game.Editor.Stage5
{
    /// <summary>
    /// 生成确定性 Unity Localization StringTable 资产，不创建 Addressables 配置。
    /// </summary>
    public static class Stage5LocalizationAssetGenerator
    {
        public const string RootDirectory =
            "Assets/Game/Content/LocalizationPackage/Tables";
        public const string SharedDirectory = RootDirectory + "/Shared";
        public const string ChineseDirectory = RootDirectory + "/zh-CN";
        public const string EnglishDirectory = RootDirectory + "/en";
        public const string SharedTablePath = SharedDirectory + "/Framework Shared Data.asset";
        public const string ChineseTablePath = ChineseDirectory + "/Framework.asset";
        public const string EnglishTablePath = EnglishDirectory + "/Framework.asset";
        public const string FontPath =
            SharedDirectory + "/Fonts/NotoSansSC-Regular.otf";

        private static readonly LocalizedRecord[] Records =
        {
            new LocalizedRecord("framework.failed", "框架服务启动失败", "Framework services failed to start"),
            new LocalizedRecord("framework.ready", "框架基础服务已就绪", "Framework services are ready"),
            new LocalizedRecord("item.starter_coin.name", "新手金币", "Starter Coin"),
            new LocalizedRecord("item.starter_ticket.name", "新手入场券", "Starter Ticket"),
            new LocalizedRecord("network.disconnected", "网络连接已断开", "Network connection was lost"),
            new LocalizedRecord("save.recovered", "已从备份恢复存档", "Save data was restored from backup"),
            new LocalizedRecord("ui.player.welcome", "欢迎，{0}", "Welcome, {0}"),
            new LocalizedRecord("ui.stage4.empty", "当前没有可显示的项目", "There are no items to display"),
            new LocalizedRecord("ui.stage4.title", "<b>配置与表现层</b>", "<b>Configuration and Presentation</b>"),
        };

        [MenuItem("TGF/阶段5/生成本地化语言表")]
        public static void Generate()
        {
            EnsureDirectories();
            var shared = LoadOrCreate<SharedTableData>(SharedTablePath);
            ConfigureSharedData(shared);
            ConfigureTable(
                ChineseTablePath,
                FrameworkLocalizationCatalog.DefaultLocaleCode,
                shared,
                record => record.Chinese);
            ConfigureTable(
                EnglishTablePath,
                FrameworkLocalizationCatalog.EnglishLocaleCode,
                shared,
                record => record.English);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Stage5StaticValidator.ValidateLocalizationAssetsOrThrow();
            Debug.Log("[FRAMEWORK_STAGE5_LOCALIZATION_ASSETS_READY] 阶段5语言表已生成并通过静态门禁。");
        }

        public static void GenerateForCli()
        {
            Generate();
        }

        private static void ConfigureSharedData(SharedTableData shared)
        {
            shared.TableCollectionName = "Framework";
            shared.Clear();
            var ordered = Records.OrderBy(record => record.Key, StringComparer.Ordinal).ToArray();
            for (var index = 0; index < ordered.Length; index++)
            {
                shared.AddKey(ordered[index].Key, index + 1L);
            }

            EditorUtility.SetDirty(shared);
        }

        private static void ConfigureTable(
            string assetPath,
            string localeCode,
            SharedTableData shared,
            Func<LocalizedRecord, string> valueSelector)
        {
            var table = LoadOrCreate<StringTable>(assetPath);
            table.SharedData = shared;
            table.LocaleIdentifier = new LocaleIdentifier(localeCode);
            table.Clear();
            foreach (var record in Records.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                table.AddEntry(record.Key, valueSelector(record));
            }

            EditorUtility.SetDirty(table);
        }

        private static T LoadOrCreate<T>(string assetPath)
            where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (asset != null)
            {
                return asset;
            }

            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, assetPath);
            return asset;
        }

        private static void EnsureDirectories()
        {
            EnsureDirectory("Assets/Game/Content", "LocalizationPackage");
            EnsureDirectory("Assets/Game/Content/LocalizationPackage", "Tables");
            EnsureDirectory(RootDirectory, "Shared");
            EnsureDirectory(RootDirectory, "zh-CN");
            EnsureDirectory(RootDirectory, "en");
            EnsureDirectory(SharedDirectory, "Fonts");
        }

        private static void EnsureDirectory(string parent, string name)
        {
            var path = $"{parent}/{name}";
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(parent, name);
            }
        }

        private readonly struct LocalizedRecord
        {
            public LocalizedRecord(string key, string chinese, string english)
            {
                Key = key;
                Chinese = chinese;
                English = english;
            }

            public string Key { get; }

            public string Chinese { get; }

            public string English { get; }
        }
    }
}
