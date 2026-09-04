using System;
using NUnit.Framework;
using TMPro;
using TGF.Game.Editor.Stage4;
using TGF.Game.Presentation.Effects;
using TGF.Game.Presentation.Input;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Presentation.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TGF.Game.Tests.EditMode.Stage4
{
    public sealed class Stage4StaticGateTests
    {
        [Test]
        public void 阶段4静态门禁应完整通过()
        {
            Assert.DoesNotThrow(Stage4StaticValidator.ValidateOrThrow);
        }

        [Test]
        public void 表现层设置必须允许框架在没有业务面板时初始化()
        {
            InputActionAsset input = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                Stage4AssetGenerator.InputAssetPath);
            UiRoot uiRoot = AssetDatabase.LoadAssetAtPath<UiRoot>(
                Stage4AssetGenerator.UiRootPrefabPath);
            Assert.That(input, Is.Not.Null);
            Assert.That(uiRoot, Is.Not.Null);

            PresentationSettings settings = ScriptableObject.CreateInstance<PresentationSettings>();
            try
            {
                settings.Configure(input, uiRoot, Array.Empty<UiPanelAssetEntry>());
                Assert.DoesNotThrow(settings.ValidateOrThrow);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [Test]
        public void AssetBundle中的TMP类型必须进入Player裁剪保留声明()
        {
            Assert.DoesNotThrow(
                Stage4StaticValidator.ValidatePlayerLinkerPreservationOrThrow);
        }

        [Test]
        public void 输入资产必须包含四个ActionMap且Debug受门禁控制()
        {
            InputActionAsset template = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                Stage4AssetGenerator.InputAssetPath);
            Assert.That(template, Is.Not.Null);

            using (InputCommandRouter releaseRouter = InputCommandRouter.CreateRuntime(template, () => false))
            {
                releaseRouter.Initialize(InputMapMode.Gameplay);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("Gameplay").enabled, Is.True);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("UI").enabled, Is.True);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("Menu").enabled, Is.False);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("Debug").enabled, Is.False);

                releaseRouter.SetMode(InputMapMode.Menu);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("Gameplay").enabled, Is.False);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("UI").enabled, Is.True);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("Menu").enabled, Is.True);
                Assert.That(releaseRouter.RuntimeActions.FindActionMap("Debug").enabled, Is.False);
            }

            using (InputCommandRouter developmentRouter = InputCommandRouter.CreateRuntime(template, () => true))
            {
                developmentRouter.Initialize(InputMapMode.UiOnly);
                Assert.That(developmentRouter.RuntimeActions.FindActionMap("Debug").enabled, Is.True);
                developmentRouter.SetMode(InputMapMode.Disabled);
                Assert.That(developmentRouter.RuntimeActions.FindActionMap("Debug").enabled, Is.False);
            }
        }

        [Test]
        public void Tween工厂必须与本机授权门禁保持一致()
        {
            Assert.That(CommercialTweenAdapterGate.RequiredCoreVersion, Is.EqualTo("1.3.030"));
            Assert.That(CommercialTweenAdapterGate.RequiredProVersion, Is.EqualTo("1.0.430"));
            Assert.DoesNotThrow(Stage4StaticValidator.ValidateTweenBackend);
            using (IPresentationTweenService service = PresentationTweenServiceFactory.Create())
            {
                if (CommercialTweenAdapterGate.IsAvailable)
                {
                    Assert.That(service, Is.Not.TypeOf<BuiltInPresentationTweenService>());
                    Assert.That(
                        PresentationTweenServiceFactory.TryGetLicensedProvider(
                            out string providerId,
                            out string coreVersion,
                            out string proVersion),
                        Is.True);
                    Assert.That(providerId, Is.EqualTo("demigiant.dotween.aot"));
                    Assert.That(coreVersion, Is.EqualTo("1.3.030"));
                    Assert.That(proVersion, Is.EqualTo("1.0.430"));
                }
                else
                {
                    Assert.That(service, Is.TypeOf<BuiltInPresentationTweenService>());
                }
            }
        }

        [Test]
        public void ContentPackage预制体直接引用其他包资源时静态门禁必须失败()
        {
            const string temporaryPrefabPath =
                "Assets/Game/Content/ContentPackage/Stage4CrossPackageDependencyTest.prefab";
            const string localizationFontPath =
                "Assets/Game/Content/LocalizationPackage/Tables/Shared/Fonts/"
                + "NotoSansSC-Regular SDF.asset";
            TMP_FontAsset localizationFont = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(
                localizationFontPath);
            Assert.That(localizationFont, Is.Not.Null);

            var root = new GameObject("Stage4CrossPackageDependencyTest", typeof(RectTransform));
            try
            {
                var labelObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
                labelObject.transform.SetParent(root.transform, false);
                labelObject.GetComponent<TextMeshProUGUI>().font = localizationFont;
                Assert.That(
                    PrefabUtility.SaveAsPrefabAsset(root, temporaryPrefabPath),
                    Is.Not.Null);

                InvalidOperationException exception = Assert.Throws<InvalidOperationException>(
                    Stage4StaticValidator.ValidateContentPackagePrefabDependenciesOrThrow);
                Assert.That(exception.Message, Does.Contain(localizationFontPath));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(temporaryPrefabPath);
            }
        }
    }
}
