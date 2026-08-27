using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TGF.Game.Editor.Stage3;
using TGF.Game.Generated.Resources;
using TGF.Game.Resource;

namespace TGF.Game.Tests.EditMode.Stage3
{
    public sealed class Stage3ResourceIdGenerationTests
    {
        [Test]
        public void GeneratedSourceMatchesCurrentSixPackageContent()
        {
            var actual = File.ReadAllText(
                    Stage3ResourceIdGenerator.OutputFilePath,
                    Encoding.UTF8)
                .Replace("\r\n", "\n")
                .Replace('\r', '\n');

            Assert.That(
                actual,
                Is.EqualTo(Stage3ResourceIdGenerator.BuildExpectedSource()),
                "强类型资源 ID 必须与六包内容保持同步，禁止手工修改生成文件。");
            Assert.DoesNotThrow(Stage3ResourceIdGenerator.ValidateGeneratedSource);
        }

        [Test]
        public void GeneratedCatalogUsesTypedIdsAndRoutesEveryValue()
        {
            var expectedSource = Stage3ResourceIdGenerator.BuildExpectedSource();
            Assert.That(
                GameAssetIds.All,
                Has.Count.EqualTo(Regex.Matches(expectedSource, "new AssetId\\(").Count));
            Assert.That(
                GameSceneIds.All,
                Has.Count.EqualTo(Regex.Matches(expectedSource, "new SceneId\\(").Count));
            Assert.That(
                GameAssetIds.All.Select(id => id.Value).Distinct(StringComparer.Ordinal).Count(),
                Is.EqualTo(GameAssetIds.All.Count));
            Assert.That(
                GameSceneIds.All.Select(id => id.Value).Distinct(StringComparer.Ordinal).Count(),
                Is.EqualTo(GameSceneIds.All.Count));

            foreach (var id in GameAssetIds.All)
            {
                Assert.That(id.IsValid, Is.True);
                Assert.DoesNotThrow(() => ResourcePackageCatalog.Route(id));
                Assert.That(id.Value, Does.Not.Contain("PackageMarker"));
                Assert.That(id.Value, Does.Not.Contain("code:assemblies/"));
                Assert.That(id.Value, Does.Not.Contain("code:metadata/"));
                Assert.That(id.Value, Does.Not.Contain("code:symbols/"));
            }

            foreach (var id in GameSceneIds.All)
            {
                Assert.That(id.IsValid, Is.True);
                Assert.DoesNotThrow(() => ResourcePackageCatalog.Route(id));
            }
        }

        [Test]
        public void StableTechnicalAndSceneAddressesHaveNamedFields()
        {
            Assert.That(
                GameAssetIds.Bootstrap.Build_BuildManifest.Value,
                Is.EqualTo("bootstrap:Build/BuildManifest"));
            Assert.That(
                GameAssetIds.Code.Manifest_Code_Package.Value,
                Is.EqualTo("code:manifest/code-package"));
            Assert.That(
                GameAssetIds.Localization.Tables_Zh_CN_Framework.Value,
                Is.EqualTo("localization:Tables/zh-CN/Framework"));
            Assert.That(
                GameSceneIds.Content.Scenes_Stage3LeaseTest.Value,
                Is.EqualTo("content:Scenes/Stage3LeaseTest"));
        }

        [Test]
        public void SourceRenderingIsDeterministic()
        {
            var first = Stage3ResourceIdGenerator.BuildExpectedSource();
            var second = Stage3ResourceIdGenerator.BuildExpectedSource();

            Assert.That(second, Is.EqualTo(first));
            Assert.That(first, Does.Contain("禁止手工修改"));
            Assert.That(first, Does.Not.Contain("PackageMarker"));
            Assert.That(first, Does.Not.Contain("code:assemblies/"));
        }
    }
}
