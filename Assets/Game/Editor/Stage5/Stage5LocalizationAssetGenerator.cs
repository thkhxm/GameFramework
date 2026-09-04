using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using TGF.Game.Editor.Stage3;
using TGF.Game.Localization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Tables;
using UnityEngine.TextCore.LowLevel;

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
        public const string TmpFontAssetPath =
            SharedDirectory + "/Fonts/NotoSansSC-Regular SDF.asset";
        public const string BootstrapFontDirectory =
            "Assets/Game/Content/BootstrapPackage/Fonts";
        public const string BootstrapDefaultFontPath =
            BootstrapFontDirectory + "/NotoSansSC-Regular.otf";
        public const string BootstrapDefaultTmpFontAssetPath =
            BootstrapFontDirectory + "/NotoSansSC-Regular SDF.asset";
        public const string LocalizationPackageRoot =
            "Assets/Game/Content/LocalizationPackage";
        public const string AdditionalSourceRoot =
            "Assets/Game/LocalizationSources";
        public const string TmpSettingsPath =
            "Assets/TextMesh Pro/Resources/TMP Settings.asset";
        public const long MaximumSerializedTmpFontBytes = 12L * 1024L * 1024L;

        private static readonly LocalizedRecord[] BuiltInRecords =
        {
            new LocalizedRecord("framework.failed", "框架服务启动失败", "Framework services failed to start"),
            new LocalizedRecord("framework.ready", "框架基础服务已就绪", "Framework services are ready"),
            new LocalizedRecord("item.starter_coin.name", "新手金币", "Starter Coin"),
            new LocalizedRecord("item.starter_ticket.name", "新手入场券", "Starter Ticket"),
            new LocalizedRecord("network.disconnected", "网络连接已断开", "Network connection was lost"),
            new LocalizedRecord("save.recovered", "已从备份恢复存档", "Save data was restored from backup"),
            new LocalizedRecord("ui.player.welcome", "欢迎，{0}", "Welcome, {0}"),
        };

        public static void Generate()
        {
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            EnsureDirectories();
            IReadOnlyList<LocalizedRecord> records = LoadRecords();
            var shared = LoadOrCreate<SharedTableData>(SharedTablePath);
            ConfigureSharedData(shared, records);
            ConfigureTable(
                ChineseTablePath,
                FrameworkLocalizationCatalog.DefaultLocaleCode,
                shared,
                records,
                record => record.Chinese);
            ConfigureTable(
                EnglishTablePath,
                FrameworkLocalizationCatalog.EnglishLocaleCode,
                shared,
                records,
                record => record.English);
            EnsureTmpFontAsset(FontPath, TmpFontAssetPath, "语言包");
            TMP_FontAsset defaultFontAsset = EnsureBootstrapDefaultFontAsset();
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(
                TmpFontAssetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            AssetDatabase.ImportAsset(
                BootstrapDefaultTmpFontAssetPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            defaultFontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                    BootstrapDefaultTmpFontAssetPath)
                ?? throw new InvalidOperationException(
                    $"Bootstrap 默认 TMP 字体资产持久化后无法重新加载："
                    + $"{BootstrapDefaultTmpFontAssetPath}。");
            ConfigureTmpSettings(defaultFontAsset);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Stage3ResourceIdGenerator.Generate();
            Stage5StaticValidator.ValidateLocalizationAssetsOrThrow();
            Debug.Log("[FRAMEWORK_STAGE5_LOCALIZATION_ASSETS_READY] 阶段5语言表已生成并通过静态门禁。");
        }

        private static TMP_FontAsset EnsureBootstrapDefaultFontAsset()
        {
            SynchronizeBootstrapFontSource();
            return EnsureTmpFontAsset(
                BootstrapDefaultFontPath,
                BootstrapDefaultTmpFontAssetPath,
                "Bootstrap 默认");
        }

        private static TMP_FontAsset EnsureTmpFontAsset(
            string sourceFontPath,
            string fontAssetPath,
            string purpose)
        {
            var fontImporter = AssetImporter.GetAtPath(sourceFontPath) as TrueTypeFontImporter
                ?? throw new InvalidOperationException(
                    $"{purpose} Noto Sans SC 字体导入器不可用：{sourceFontPath}。");
            if (!fontImporter.includeFontData)
            {
                fontImporter.includeFontData = true;
                fontImporter.SaveAndReimport();
            }

            Font sourceFont = AssetDatabase.LoadAssetAtPath<Font>(sourceFontPath);
            if (sourceFont == null)
            {
                throw new InvalidOperationException(
                    $"{purpose} Noto Sans SC 字体源不存在或导入失败：{sourceFontPath}。");
            }

            return CreateOrReuseTmpFontAsset(fontAssetPath, sourceFont);
        }

        private static void SynchronizeBootstrapFontSource()
        {
            string sourceAbsolute = AbsoluteProjectPath(FontPath);
            string targetAbsolute = AbsoluteProjectPath(BootstrapDefaultFontPath);
            if (!File.Exists(sourceAbsolute))
            {
                throw new FileNotFoundException(
                    "语言包 Noto Sans SC 字体事实源不存在。",
                    sourceAbsolute);
            }

            if (File.Exists(targetAbsolute)
                && File.ReadAllBytes(sourceAbsolute).SequenceEqual(
                    File.ReadAllBytes(targetAbsolute)))
            {
                return;
            }

            File.Copy(sourceAbsolute, targetAbsolute, true);
            AssetDatabase.ImportAsset(
                BootstrapDefaultFontPath,
                ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
        }

        internal static TMP_FontAsset EnsureTmpFontAssetForTests(
            string assetPath,
            Font sourceFont)
        {
            if (string.IsNullOrWhiteSpace(assetPath)
                || !assetPath.StartsWith("Assets/", StringComparison.Ordinal))
            {
                throw new ArgumentException("测试 TMP 字体路径必须位于 Assets 下。", nameof(assetPath));
            }

            return CreateOrReuseTmpFontAsset(assetPath, sourceFont);
        }

        private static TMP_FontAsset CreateOrReuseTmpFontAsset(
            string assetPath,
            Font sourceFont)
        {
            if (sourceFont == null)
            {
                throw new ArgumentNullException(nameof(sourceFont));
            }

            TMP_FontAsset existing = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
            if (existing != null && IsReusableFontAsset(existing, sourceFont))
            {
                return existing;
            }

            if (existing != null)
            {
                throw new InvalidOperationException(
                    $"现有 TMP 字体资产不符合基线，拒绝删除并更换 GUID：{assetPath}。"
                    + "请先修复资产或在确认无外部引用后显式迁移。");
            }

            TMP_FontAsset created = TMP_FontAsset.CreateFontAsset(
                sourceFont,
                90,
                9,
                GlyphRenderMode.SDFAA,
                2048,
                2048,
                AtlasPopulationMode.Dynamic,
                true);
            if (created == null
                || created.material == null
                || created.atlasTextures == null
                || created.atlasTextures.Length != 1
                || created.atlasTextures[0] == null)
            {
                if (created != null)
                {
                    UnityEngine.Object.DestroyImmediate(created);
                }

                throw new InvalidOperationException("无法从 Noto Sans SC 创建动态 TMP 字体资产。");
            }

            created.name = "NotoSansSC-Regular SDF";
            created.atlasTextures[0].name = "NotoSansSC-Regular Atlas";
            created.material.name = "NotoSansSC-Regular Atlas Material";
            AssetDatabase.CreateAsset(created, assetPath);
            AssetDatabase.AddObjectToAsset(created.atlasTextures[0], created);
            AssetDatabase.AddObjectToAsset(created.material, created);
            EditorUtility.SetDirty(created);
            return created;
        }

        private static bool IsReusableFontAsset(TMP_FontAsset fontAsset, Font sourceFont)
        {
            return fontAsset.sourceFontFile == sourceFont
                && fontAsset.atlasPopulationMode == AtlasPopulationMode.Dynamic
                && fontAsset.isMultiAtlasTexturesEnabled
                && fontAsset.atlasWidth == 2048
                && fontAsset.atlasHeight == 2048
                && fontAsset.atlasPadding == 9
                && fontAsset.atlasRenderMode == GlyphRenderMode.SDFAA
                && fontAsset.material != null
                && fontAsset.atlasTextures != null
                && fontAsset.atlasTextures.Length >= 1
                && fontAsset.atlasTextures.All(texture => texture != null);
        }

        private static void ConfigureTmpSettings(TMP_FontAsset fontAsset)
        {
            TMP_Settings settings = AssetDatabase.LoadAssetAtPath<TMP_Settings>(TmpSettingsPath)
                ?? throw new InvalidOperationException($"TextMeshPro 设置不存在：{TmpSettingsPath}。");
            TMP_FontAsset previousDefault = TMP_Settings.defaultFontAsset;
            var fallbacks = (TMP_Settings.fallbackFontAssets ?? new List<TMP_FontAsset>())
                .Where(item => item != null
                    && item != fontAsset
                    && !IsLocalizationPackageAsset(item))
                .Distinct()
                .ToList();
            if (previousDefault != null
                && previousDefault != fontAsset
                && !IsLocalizationPackageAsset(previousDefault)
                && !fallbacks.Contains(previousDefault))
            {
                fallbacks.Insert(0, previousDefault);
            }

            TMP_Settings.defaultFontAsset = fontAsset;
            TMP_Settings.fallbackFontAssets = fallbacks;
            EditorUtility.SetDirty(settings);
        }

        private static bool IsLocalizationPackageAsset(UnityEngine.Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return path.StartsWith(
                LocalizationPackageRoot + "/",
                StringComparison.Ordinal);
        }

        public static void GenerateForCli()
        {
            Generate();
        }

        private static void ConfigureSharedData(
            SharedTableData shared,
            IReadOnlyList<LocalizedRecord> records)
        {
            shared.TableCollectionName = "Framework";
            shared.Clear();
            var ordered = records.OrderBy(record => record.Key, StringComparer.Ordinal).ToArray();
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
            IReadOnlyList<LocalizedRecord> records,
            Func<LocalizedRecord, string> valueSelector)
        {
            var table = LoadOrCreate<StringTable>(assetPath);
            table.SharedData = shared;
            table.LocaleIdentifier = new LocaleIdentifier(localeCode);
            table.Clear();
            foreach (var record in records.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                table.AddEntry(record.Key, valueSelector(record));
            }

            EditorUtility.SetDirty(table);
        }

        private static IReadOnlyList<LocalizedRecord> LoadRecords()
        {
            var records = new Dictionary<string, LocalizedRecord>(StringComparer.Ordinal);
            foreach (LocalizedRecord record in BuiltInRecords)
            {
                AddRecord(records, record, "框架内建语言记录");
            }

            string absoluteRoot = AbsoluteProjectPath(AdditionalSourceRoot);
            if (!Directory.Exists(absoluteRoot))
            {
                return records.Values.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
            }

            foreach (string sourcePath in Directory.GetFiles(
                         absoluteRoot,
                         "*.json",
                         SearchOption.AllDirectories)
                     .OrderBy(path => path, StringComparer.Ordinal))
            {
                LocalizationSourceDocument document = JsonUtility.FromJson<LocalizationSourceDocument>(
                    File.ReadAllText(sourcePath, Encoding.UTF8));
                if (document?.records == null || document.records.Length == 0)
                {
                    throw new InvalidDataException($"本地化源文件不包含 records：{sourcePath}。");
                }

                foreach (LocalizationSourceRecord source in document.records)
                {
                    if (source == null
                        || string.IsNullOrWhiteSpace(source.key)
                        || string.IsNullOrWhiteSpace(source.zhCN)
                        || string.IsNullOrWhiteSpace(source.en))
                    {
                        throw new InvalidDataException(
                            $"本地化源文件包含空键或空翻译：{sourcePath}。");
                    }

                    AddRecord(
                        records,
                        new LocalizedRecord(source.key.Trim(), source.zhCN, source.en),
                        sourcePath);
                }
            }

            return records.Values.OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        }

        private static void AddRecord(
            IDictionary<string, LocalizedRecord> records,
            LocalizedRecord record,
            string source)
        {
            if (records.ContainsKey(record.Key))
            {
                throw new InvalidDataException($"本地化键重复：{record.Key}（{source}）。");
            }

            records.Add(record.Key, record);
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
            EnsureDirectory("Assets/Game/Content/BootstrapPackage", "Fonts");
        }

        private static string AbsoluteProjectPath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            return Path.GetFullPath(Path.Combine(projectRoot, assetPath));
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

        [Serializable]
        private sealed class LocalizationSourceDocument
        {
            public LocalizationSourceRecord[] records = Array.Empty<LocalizationSourceRecord>();
        }

        [Serializable]
        private sealed class LocalizationSourceRecord
        {
            public string key = string.Empty;
            public string zhCN = string.Empty;
            public string en = string.Empty;
        }
    }
}
