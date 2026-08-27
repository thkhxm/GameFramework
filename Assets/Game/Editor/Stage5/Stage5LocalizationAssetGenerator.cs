using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public const string TmpSettingsPath =
            "Assets/TextMesh Pro/Resources/TMP Settings.asset";
        public const string Stage4DemoPanelPrefabPath =
            "Assets/Game/Content/UI/Stage4/Stage4DemoPanel.prefab";
        public const long MaximumSerializedTmpFontBytes = 12L * 1024L * 1024L;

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
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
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
            ClearStage4DemoPanelFontOverrides();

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

        private static void ClearStage4DemoPanelFontOverrides()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(Stage4DemoPanelPrefabPath) == null)
            {
                throw new InvalidOperationException(
                    $"阶段4演示面板不存在，无法清理跨包字体覆写：{Stage4DemoPanelPrefabPath}。");
            }

            TMP_FontAsset previousDefaultFont = TMP_Settings.defaultFontAsset;
            GameObject root = null;
            try
            {
                // 激活的 TMP 组件会把空字体重新绑定为全局默认值；保存期间必须抑制该写回。
                TMP_Settings.defaultFontAsset = null;
                root = PrefabUtility.LoadPrefabContents(Stage4DemoPanelPrefabPath);
                TMP_Text[] labels = root.GetComponentsInChildren<TMP_Text>(true);
                if (labels.Length == 0)
                {
                    throw new InvalidOperationException("阶段4演示面板不包含任何 TMP 文本组件。");
                }

                bool changed = false;
                foreach (TMP_Text label in labels)
                {
                    var serializedLabel = new SerializedObject(label);
                    SerializedProperty fontProperty = serializedLabel.FindProperty("m_fontAsset")
                        ?? throw new InvalidOperationException(
                            $"TMP 文本缺少 m_fontAsset 序列化字段：{label.name}。");
                    SerializedProperty materialProperty =
                        serializedLabel.FindProperty("m_sharedMaterial")
                        ?? throw new InvalidOperationException(
                            $"TMP 文本缺少 m_sharedMaterial 序列化字段：{label.name}。");
                    if (fontProperty.objectReferenceValue == null
                        && materialProperty.objectReferenceValue == null)
                    {
                        continue;
                    }

                    fontProperty.objectReferenceValue = null;
                    materialProperty.objectReferenceValue = null;
                    serializedLabel.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(label);
                    changed = true;
                }

                if (changed)
                {
                    GameObject saved = PrefabUtility.SaveAsPrefabAsset(
                        root,
                        Stage4DemoPanelPrefabPath);
                    if (saved == null)
                    {
                        throw new InvalidOperationException(
                            $"阶段4演示面板字体覆写清理保存失败：{Stage4DemoPanelPrefabPath}。");
                    }
                }
            }
            finally
            {
                if (root != null)
                {
                    PrefabUtility.UnloadPrefabContents(root);
                }

                TMP_Settings.defaultFontAsset = previousDefaultFont;
            }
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
    }
}
