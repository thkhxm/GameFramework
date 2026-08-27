using NUnit.Framework;
using TGF.Game.Editor.Stage4;
using TGF.Game.Presentation.Effects;
using TGF.Game.Presentation.Input;
using UnityEditor;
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
        public void 未授权商业Tween必须关闭并由内置实现提供完整能力()
        {
            Assert.That(CommercialTweenAdapterGate.IsAvailable, Is.False);
            Assert.That(CommercialTweenAdapterGate.RequiredCoreVersion, Is.EqualTo("1.3.030"));
            Assert.That(CommercialTweenAdapterGate.RequiredProVersion, Is.EqualTo("1.0.430"));
            Assert.DoesNotThrow(() => new BuiltInPresentationTweenService().Dispose());
        }
    }
}
