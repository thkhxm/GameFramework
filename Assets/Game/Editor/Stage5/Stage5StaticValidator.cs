using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using TGF.Game.Editor.Stage3;
using TGF.Game.Localization;
using TGF.Game.Save;
using UnityEditor;
using UnityEngine;
using UnityEngine.Localization.Tables;
using UnityEngine.TextCore.LowLevel;

namespace TGF.Game.Editor.Stage5
{
    /// <summary>
    /// 验证语言表键、格式令牌、伪本地化、字体覆盖和存档序列化红线。
    /// </summary>
    public static class Stage5StaticValidator
    {
        public const string ExpectedFontSha256 =
            "faa6c9df652116dde789d351359f3d7e5d2285a2b2a1f04a2d7244df706d5ea9";

        private static readonly Regex ProtectedTokenPattern = new Regex(
            "</?[^>]+>|\\{[^{}]+\\}|%[A-Za-z]",
            RegexOptions.CultureInvariant);

        [MenuItem("TGF/阶段5/验证存档与本地化静态门禁")]
        public static void Validate()
        {
            ValidateOrThrow();
            Debug.Log("[FRAMEWORK_STAGE5_STATIC_READY] 阶段5存档与本地化静态门禁通过。");
        }

        public static void ValidateForCli()
        {
            Validate();
        }

        public static void ValidateOrThrow()
        {
            ValidateLocalizationAssetsOrThrow();
            ValidateSaveSerializerOrThrow();
        }

        public static void ValidateLocalizationAssetsOrThrow()
        {
            var shared = RequireAsset<SharedTableData>(Stage5LocalizationAssetGenerator.SharedTablePath);
            var chinese = RequireAsset<StringTable>(Stage5LocalizationAssetGenerator.ChineseTablePath);
            var english = RequireAsset<StringTable>(Stage5LocalizationAssetGenerator.EnglishTablePath);
            if (!ReferenceEquals(chinese.SharedData, shared)
                || !ReferenceEquals(english.SharedData, shared))
            {
                throw new InvalidOperationException("中文和英文 StringTable 必须引用同一份 SharedTableData。");
            }

            if (!string.Equals(
                    chinese.LocaleIdentifier.Code,
                    FrameworkLocalizationCatalog.DefaultLocaleCode,
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(
                    english.LocaleIdentifier.Code,
                    FrameworkLocalizationCatalog.EnglishLocaleCode,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("StringTable 的 LocaleIdentifier 与框架目录不一致。");
            }

            var expectedKeys = shared.Entries
                .Select(entry => entry.Key)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();
            if (expectedKeys.Length == 0)
            {
                throw new InvalidOperationException("本地化 SharedTableData 不能为空。");
            }

            ValidateTableKeys(chinese, expectedKeys);
            ValidateTableKeys(english, expectedKeys);
            foreach (var key in expectedKeys)
            {
                var chineseValue = chinese.GetEntry(key)?.LocalizedValue ?? string.Empty;
                var englishValue = english.GetEntry(key)?.LocalizedValue ?? string.Empty;
                if (string.IsNullOrWhiteSpace(chineseValue) || string.IsNullOrWhiteSpace(englishValue))
                {
                    throw new InvalidOperationException($"本地化键 {key} 存在空翻译。");
                }

                var chineseTokens = GetProtectedTokens(chineseValue);
                var englishTokens = GetProtectedTokens(englishValue);
                if (!chineseTokens.SequenceEqual(englishTokens, StringComparer.Ordinal))
                {
                    throw new InvalidOperationException($"本地化键 {key} 的标签或格式占位符不一致。");
                }

                ValidatePseudoText(key, englishValue);
            }

            ValidateFontCoverage(chinese, english);
            ValidateTmpFontIntegration();
        }

        private static void ValidateSaveSerializerOrThrow()
        {
            var source = new SaveEnvelope
            {
                SchemaVersion = 1,
                SavedAtUnixMs = 1,
                Payload = new byte[] { 1, 2, 3, 4 },
                Checksum = SaveChecksum.Compute(new byte[] { 1, 2, 3, 4 }),
            };
            var restored = SaveEnvelopeSerializer.Deserialize(SaveEnvelopeSerializer.Serialize(source));
            if (restored.SchemaVersion != source.SchemaVersion
                || restored.SavedAtUnixMs != source.SavedAtUnixMs
                || restored.Checksum != source.Checksum
                || !restored.Payload.SequenceEqual(source.Payload))
            {
                throw new InvalidOperationException("存档 MessagePack AOT 往返结果不一致。");
            }
        }

        private static void ValidateTableKeys(StringTable table, IReadOnlyList<string> expectedKeys)
        {
            var actual = table.Values
                .Select(entry => entry.Key)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();
            if (!actual.SequenceEqual(expectedKeys, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"语言表 {table.LocaleIdentifier.Code} 与共享键集合不一致。");
            }
        }

        private static void ValidatePseudoText(string key, string source)
        {
            var sourceTokens = GetProtectedTokens(source);
            var accented = PseudoLocalizationFormatter.Transform(
                source,
                PseudoLocalizationMode.AccentedExpanded);
            var rightToLeft = PseudoLocalizationFormatter.Transform(
                source,
                PseudoLocalizationMode.RightToLeft);
            if (!accented.StartsWith("⟦", StringComparison.Ordinal)
                || !accented.EndsWith("⟧", StringComparison.Ordinal)
                || accented.Length <= source.Length
                || rightToLeft.Length != source.Length + 2
                || rightToLeft[0] != '\u202B'
                || rightToLeft[rightToLeft.Length - 1] != '\u202C'
                || !GetProtectedTokens(accented).SequenceEqual(sourceTokens, StringComparer.Ordinal)
                || !GetProtectedTokens(rightToLeft).SequenceEqual(sourceTokens, StringComparer.Ordinal))
            {
                throw new InvalidOperationException($"本地化键 {key} 未通过伪本地化令牌与扩展门禁。");
            }
        }

        private static void ValidateFontCoverage(params StringTable[] tables)
        {
            var font = RequireAsset<Font>(Stage5LocalizationAssetGenerator.FontPath);
            var fontAbsolute = AbsoluteProjectPath(Stage5LocalizationAssetGenerator.FontPath);
            var actualSha = ComputeSha256(fontAbsolute);
            if (!string.Equals(actualSha, ExpectedFontSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"阶段5字体哈希不匹配。期望 {ExpectedFontSha256}，实际 {actualSha}。");
            }

            var missing = new SortedSet<char>();
            foreach (var table in tables)
            {
                foreach (var entry in table.Values)
                {
                    AddMissingCharacters(font, RemoveProtectedTokens(entry.LocalizedValue), missing);
                    var pseudo = PseudoLocalizationFormatter.Transform(
                        entry.LocalizedValue,
                        PseudoLocalizationMode.AccentedExpanded);
                    AddMissingCharacters(font, RemoveProtectedTokens(pseudo), missing);
                }
            }

            if (missing.Count > 0)
            {
                throw new InvalidOperationException(
                    $"Noto Sans SC 缺少当前语言表所需字符：{string.Join("", missing)}。");
            }
        }

        private static void AddMissingCharacters(Font font, string text, ISet<char> missing)
        {
            foreach (var character in text)
            {
                if (char.IsWhiteSpace(character)
                    || char.IsControl(character)
                    || char.GetUnicodeCategory(character) ==
                       System.Globalization.UnicodeCategory.Format)
                {
                    continue;
                }

                if (!font.HasCharacter(character))
                {
                    missing.Add(character);
                }
            }
        }

        private static void ValidateTmpFontIntegration()
        {
            Font localizationSource = ValidateFontSource(
                Stage5LocalizationAssetGenerator.FontPath,
                "语言包");
            TMP_FontAsset localizationFontAsset = ValidateTmpFontAsset(
                Stage5LocalizationAssetGenerator.TmpFontAssetPath,
                localizationSource,
                "语言包");
            Font bootstrapSource = ValidateFontSource(
                Stage5LocalizationAssetGenerator.BootstrapDefaultFontPath,
                "Bootstrap 默认");
            TMP_FontAsset defaultFontAsset = ValidateTmpFontAsset(
                Stage5LocalizationAssetGenerator.BootstrapDefaultTmpFontAssetPath,
                bootstrapSource,
                "Bootstrap 默认");

            RequireAsset<TMP_Settings>(Stage5LocalizationAssetGenerator.TmpSettingsPath);
            if (TMP_Settings.defaultFontAsset != defaultFontAsset)
            {
                throw new InvalidOperationException(
                    "TMP Settings 默认字体必须归属 BootstrapPackage，不能依赖语言包。");
            }

            if ((TMP_Settings.fallbackFontAssets ?? new List<TMP_FontAsset>())
                .Where(item => item != null)
                .Any(item => AssetDatabase.GetAssetPath(item).StartsWith(
                    Stage5LocalizationAssetGenerator.LocalizationPackageRoot + "/",
                    StringComparison.Ordinal)))
            {
                throw new InvalidOperationException(
                    "TMP Settings 回退字体链不得直接引用 LocalizationPackage 资源。");
            }

            GameObject panel = RequireAsset<GameObject>(
                Stage5LocalizationAssetGenerator.Stage4DemoPanelPrefabPath);
            TMP_Text[] labels = panel.GetComponentsInChildren<TMP_Text>(true);
            if (labels.Length == 0 || labels.Any(HasSerializedFontOverride))
            {
                throw new InvalidOperationException(
                    "阶段4演示面板的 TMP 文本必须清空字体与材质覆写，运行时使用 Bootstrap 默认字体。");
            }

            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            string generatedSource = File.ReadAllText(
                AbsoluteProjectPath(Stage3ResourceIdGenerator.OutputFilePath),
                Encoding.UTF8);
            if (!generatedSource.Contains(
                    "bootstrap:Fonts/NotoSansSC-Regular SDF",
                    StringComparison.Ordinal)
                || !generatedSource.Contains(
                    "localization:Tables/Shared/Fonts/NotoSansSC-Regular SDF",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Bootstrap 默认字体或独立语言字体未进入强类型资源 ID 生成物。");
            }

            if (ReferenceEquals(localizationFontAsset, defaultFontAsset))
            {
                throw new InvalidOperationException(
                    "Bootstrap 默认字体与 LocalizationPackage 语言字体必须是独立资产。");
            }
        }

        private static Font ValidateFontSource(string fontPath, string purpose)
        {
            Font sourceFont = RequireAsset<Font>(fontPath);
            var sourceImporter = AssetImporter.GetAtPath(fontPath) as TrueTypeFontImporter
                ?? throw new InvalidOperationException(
                    $"{purpose} Noto Sans SC 字体导入器不可用。");
            if (!sourceImporter.includeFontData)
            {
                throw new InvalidOperationException(
                    $"{purpose} Noto Sans SC 必须包含字体数据，确保 Player 可动态补充字形。");
            }

            string actualSha = ComputeSha256(AbsoluteProjectPath(fontPath));
            if (!string.Equals(actualSha, ExpectedFontSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"{purpose} Noto Sans SC 字体哈希不匹配。"
                    + $"期望 {ExpectedFontSha256}，实际 {actualSha}。");
            }

            return sourceFont;
        }

        private static TMP_FontAsset ValidateTmpFontAsset(
            string fontAssetPath,
            Font sourceFont,
            string purpose)
        {
            TMP_FontAsset fontAsset = RequireAsset<TMP_FontAsset>(fontAssetPath);
            if (fontAsset.sourceFontFile != sourceFont
                || fontAsset.atlasPopulationMode != AtlasPopulationMode.Dynamic
                || !fontAsset.isMultiAtlasTexturesEnabled
                || fontAsset.atlasWidth != 2048
                || fontAsset.atlasHeight != 2048
                || fontAsset.atlasPadding != 9
                || fontAsset.atlasRenderMode != GlyphRenderMode.SDFAA
                || fontAsset.material == null
                || fontAsset.atlasTextures == null
                || fontAsset.atlasTextures.Length < 1
                || fontAsset.atlasTextures.Any(texture => texture == null))
            {
                throw new InvalidOperationException(
                    $"{purpose} Noto Sans SC TMP 字体必须使用 2048 动态多图集 SDFAA 基线，"
                    + "并保留源字体、材质和图集。");
            }

            if (!AssetDatabase.Contains(fontAsset.material)
                || !AssetDatabase.IsSubAsset(fontAsset.material)
                || !string.Equals(
                    AssetDatabase.GetAssetPath(fontAsset.material),
                    fontAssetPath,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"{purpose} TMP 字体材质必须是 SDF 主资产内的持久化子资源。");
            }

            for (var index = 0; index < fontAsset.atlasTextures.Length; index++)
            {
                Texture2D atlas = fontAsset.atlasTextures[index];
                if (!AssetDatabase.Contains(atlas)
                    || !AssetDatabase.IsSubAsset(atlas)
                    || !string.Equals(
                        AssetDatabase.GetAssetPath(atlas),
                        fontAssetPath,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"{purpose} TMP 字体图集 {index} 必须是 SDF 主资产内的持久化子资源。");
                }
            }

            long serializedBytes = new FileInfo(AbsoluteProjectPath(fontAssetPath)).Length;
            if (serializedBytes <= 0
                || serializedBytes > Stage5LocalizationAssetGenerator.MaximumSerializedTmpFontBytes)
            {
                throw new InvalidOperationException(
                    $"{purpose} TMP 字体序列化体积越界：{serializedBytes} 字节；"
                    + $"上限 {Stage5LocalizationAssetGenerator.MaximumSerializedTmpFontBytes} 字节。");
            }

            return fontAsset;
        }

        private static bool HasSerializedFontOverride(TMP_Text label)
        {
            var serializedLabel = new SerializedObject(label);
            SerializedProperty fontProperty = serializedLabel.FindProperty("m_fontAsset")
                ?? throw new InvalidOperationException(
                    $"TMP 文本缺少 m_fontAsset 序列化字段：{label.name}。");
            SerializedProperty materialProperty = serializedLabel.FindProperty("m_sharedMaterial")
                ?? throw new InvalidOperationException(
                    $"TMP 文本缺少 m_sharedMaterial 序列化字段：{label.name}。");
            return fontProperty.objectReferenceValue != null
                || materialProperty.objectReferenceValue != null;
        }

        private static string[] GetProtectedTokens(string text)
        {
            return ProtectedTokenPattern.Matches(text)
                .Cast<Match>()
                .Select(match => match.Value)
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
        }

        private static string RemoveProtectedTokens(string text)
        {
            return ProtectedTokenPattern.Replace(text ?? string.Empty, string.Empty);
        }

        private static T RequireAsset<T>(string assetPath)
            where T : UnityEngine.Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(assetPath);
            if (asset == null)
            {
                throw new InvalidOperationException($"阶段5资产不存在或类型错误：{assetPath}。");
            }

            return asset;
        }

        private static string ComputeSha256(string path)
        {
            using (var stream = System.IO.File.OpenRead(path))
            using (var sha = SHA256.Create())
            {
                var bytes = sha.ComputeHash(stream);
                var builder = new StringBuilder(bytes.Length * 2);
                foreach (var value in bytes)
                {
                    builder.Append(value.ToString("x2"));
                }

                return builder.ToString();
            }
        }

        private static string AbsoluteProjectPath(string projectRelativePath)
        {
            var projectRoot = System.IO.Directory.GetParent(Application.dataPath).FullName;
            return System.IO.Path.GetFullPath(
                System.IO.Path.Combine(projectRoot, projectRelativePath));
        }
    }
}
