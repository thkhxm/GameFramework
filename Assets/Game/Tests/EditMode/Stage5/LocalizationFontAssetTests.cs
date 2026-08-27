using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TMPro;
using TGF.Game.Editor.Stage5;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace TGF.Game.Tests.EditMode.Stage5
{
    /// <summary>
    /// 验证正式中文字体已进入 TextMeshPro 默认链和真实演示预制体。
    /// </summary>
    public sealed class LocalizationFontAssetTests
    {
        private const string TemporaryFontFolderPrefix =
            "Assets/Game/Tests/EditMode/Stage5/TemporaryFont_";

        [Test]
        public void 默认字体应归属Bootstrap且演示面板不得直接引用语言包字体()
        {
            Font source = AssetDatabase.LoadAssetAtPath<Font>(
                Stage5LocalizationAssetGenerator.FontPath);
            TMP_FontAsset fontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                Stage5LocalizationAssetGenerator.TmpFontAssetPath);
            Font defaultSource = AssetDatabase.LoadAssetAtPath<Font>(
                Stage5LocalizationAssetGenerator.BootstrapDefaultFontPath);
            TMP_FontAsset defaultFontAsset = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                Stage5LocalizationAssetGenerator.BootstrapDefaultTmpFontAssetPath);
            GameObject panel = AssetDatabase.LoadAssetAtPath<GameObject>(
                Stage5LocalizationAssetGenerator.Stage4DemoPanelPrefabPath);

            Assert.That(source, Is.Not.Null);
            Assert.That(fontAsset, Is.Not.Null);
            Assert.That(fontAsset.sourceFontFile, Is.SameAs(source));
            Assert.That(fontAsset.atlasPopulationMode, Is.EqualTo(AtlasPopulationMode.Dynamic));
            Assert.That(fontAsset.isMultiAtlasTexturesEnabled, Is.True);
            Assert.That(fontAsset.atlasWidth, Is.EqualTo(2048));
            Assert.That(fontAsset.atlasHeight, Is.EqualTo(2048));
            Assert.That(fontAsset.atlasTextures, Is.Not.Empty);
            Assert.That(fontAsset.atlasTextures.All(texture => texture != null), Is.True);
            Assert.That(AssetDatabase.Contains(fontAsset.material), Is.True);
            Assert.That(AssetDatabase.IsSubAsset(fontAsset.material), Is.True);
            Assert.That(
                AssetDatabase.GetAssetPath(fontAsset.material),
                Is.EqualTo(Stage5LocalizationAssetGenerator.TmpFontAssetPath));
            Assert.That(
                fontAsset.atlasTextures.All(texture =>
                    AssetDatabase.Contains(texture)
                    && AssetDatabase.IsSubAsset(texture)
                    && string.Equals(
                        AssetDatabase.GetAssetPath(texture),
                        Stage5LocalizationAssetGenerator.TmpFontAssetPath,
                        StringComparison.Ordinal)),
                Is.True);
            var importer = AssetImporter.GetAtPath(
                Stage5LocalizationAssetGenerator.FontPath) as TrueTypeFontImporter;
            Assert.That(importer, Is.Not.Null);
            Assert.That(importer.includeFontData, Is.True);
            long serializedBytes = new FileInfo(
                Path.Combine(
                    Directory.GetParent(Application.dataPath)!.FullName,
                    Stage5LocalizationAssetGenerator.TmpFontAssetPath)).Length;
            Assert.That(serializedBytes, Is.GreaterThan(0));
            Assert.That(
                serializedBytes,
                Is.LessThanOrEqualTo(
                    Stage5LocalizationAssetGenerator.MaximumSerializedTmpFontBytes));
            Assert.That(defaultSource, Is.Not.Null);
            Assert.That(defaultFontAsset, Is.Not.Null);
            Assert.That(defaultFontAsset, Is.Not.SameAs(fontAsset));
            Assert.That(defaultFontAsset.sourceFontFile, Is.SameAs(defaultSource));
            Assert.That(
                AssetDatabase.GetAssetPath(defaultFontAsset),
                Does.StartWith(Stage5LocalizationAssetGenerator.BootstrapFontDirectory + "/"));
            Assert.That(TMP_Settings.defaultFontAsset, Is.SameAs(defaultFontAsset));
            Assert.That(
                (TMP_Settings.fallbackFontAssets ?? new System.Collections.Generic.List<TMP_FontAsset>())
                    .Where(item => item != null)
                    .All(item => !AssetDatabase.GetAssetPath(item).StartsWith(
                        Stage5LocalizationAssetGenerator.LocalizationPackageRoot + "/",
                        StringComparison.Ordinal)),
                Is.True);
            Assert.That(panel, Is.Not.Null);
            Assert.That(panel.GetComponentsInChildren<TMP_Text>(true), Is.Not.Empty);
            Assert.That(
                panel.GetComponentsInChildren<TMP_Text>(true).All(label =>
                {
                    var serialized = new SerializedObject(label);
                    return serialized.FindProperty("m_fontAsset")?.objectReferenceValue == null
                        && serialized.FindProperty("m_sharedMaterial")?.objectReferenceValue == null;
                }),
                Is.True);
            Assert.DoesNotThrow(Stage5StaticValidator.ValidateLocalizationAssetsOrThrow);
        }

        [Test]
        public void TMP字体从空路径首次创建并重载后再次生成应保持GUID与字节不变()
        {
            string folder = TemporaryFontFolderPrefix + Guid.NewGuid().ToString("N");
            string assetPath = folder + "/NotoSansSC-Regular SDF.asset";
            string folderName = Path.GetFileName(folder);
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            Assert.That(parent, Is.Not.Null.And.Not.Empty);
            Assert.That(AssetDatabase.CreateFolder(parent!, folderName), Is.Not.Empty);

            try
            {
                Font source = AssetDatabase.LoadAssetAtPath<Font>(
                    Stage5LocalizationAssetGenerator.FontPath);
                Assert.That(source, Is.Not.Null);
                TMP_FontAsset first = Stage5LocalizationAssetGenerator
                    .EnsureTmpFontAssetForTests(assetPath, source);
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(
                    assetPath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                first = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath);
                Assert.That(first, Is.Not.Null);
                Assert.That(first.material, Is.Not.Null);
                Assert.That(AssetDatabase.IsSubAsset(first.material), Is.True);
                Assert.That(first.atlasTextures, Is.Not.Empty);
                Assert.That(first.atlasTextures.All(AssetDatabase.IsSubAsset), Is.True);

                string firstGuid = AssetDatabase.AssetPathToGUID(assetPath);
                byte[] firstAssetBytes = File.ReadAllBytes(ToAbsolutePath(assetPath));
                byte[] firstMetaBytes = File.ReadAllBytes(ToAbsolutePath(assetPath + ".meta"));

                TMP_FontAsset second = Stage5LocalizationAssetGenerator
                    .EnsureTmpFontAssetForTests(assetPath, source);
                Assert.That(second, Is.SameAs(first));
                AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(
                    assetPath,
                    ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

                Assert.That(AssetDatabase.AssetPathToGUID(assetPath), Is.EqualTo(firstGuid));
                CollectionAssert.AreEqual(
                    firstAssetBytes,
                    File.ReadAllBytes(ToAbsolutePath(assetPath)));
                CollectionAssert.AreEqual(
                    firstMetaBytes,
                    File.ReadAllBytes(ToAbsolutePath(assetPath + ".meta")));
            }
            finally
            {
                if (AssetDatabase.IsValidFolder(folder))
                {
                    AssetDatabase.DeleteAsset(folder);
                }
            }
        }

        private static string ToAbsolutePath(string assetPath)
        {
            string projectRoot = Directory.GetParent(Application.dataPath)?.FullName
                ?? throw new InvalidOperationException("无法解析 Unity 项目根目录。");
            return Path.Combine(projectRoot, assetPath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
