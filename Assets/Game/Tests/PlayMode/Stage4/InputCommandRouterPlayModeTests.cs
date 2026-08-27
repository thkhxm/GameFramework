using NUnit.Framework;
using TGF.Game.Presentation.Input;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TGF.Game.Tests.PlayMode.Stage4
{
    public sealed class InputCommandRouterPlayModeTests : InputTestFixture
    {
        [Test]
        public void 键盘事件应转换为普通移动和技能命令()
        {
            Keyboard keyboard = InputSystem.AddDevice<Keyboard>();
            InputActionAsset actions = CreateActions();
            var router = new InputCommandRouter(actions, true, () => false);
            MoveCommand lastMove = default;
            UseSkillCommand lastSkill = default;
            int moveCount = 0;
            int skillCount = 0;
            router.MoveIssued += command =>
            {
                lastMove = command;
                moveCount++;
            };
            router.UseSkillIssued += command =>
            {
                lastSkill = command;
                skillCount++;
            };
            router.Initialize(InputMapMode.Gameplay);

            Press(keyboard.wKey);
            PressAndRelease(keyboard.digit1Key);

            Assert.That(moveCount, Is.GreaterThan(0));
            Assert.That(lastMove.Direction.Y, Is.EqualTo(1f).Within(0.001f));
            Assert.That(skillCount, Is.EqualTo(1));
            Assert.That(lastSkill.Slot, Is.EqualTo(1));
            router.Dispose();
        }

        private static InputActionAsset CreateActions()
        {
            var asset = ScriptableObject.CreateInstance<InputActionAsset>();
            InputActionMap gameplay = asset.AddActionMap("Gameplay");
            InputAction move = gameplay.AddAction("Move", InputActionType.Value);
            move.expectedControlType = "Vector2";
            move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w")
                .With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a")
                .With("Right", "<Keyboard>/d");
            gameplay.AddAction("Aim", InputActionType.Value, "<Mouse>/delta", expectedControlLayout: "Vector2");
            gameplay.AddAction("UseSkill1", InputActionType.Button, "<Keyboard>/1");
            gameplay.AddAction("UseSkill2", InputActionType.Button, "<Keyboard>/2");

            InputActionMap ui = asset.AddActionMap("UI");
            ui.AddAction("Navigate", InputActionType.PassThrough, expectedControlLayout: "Vector2");
            ui.AddAction("Submit", InputActionType.Button, "<Keyboard>/enter");
            ui.AddAction("Cancel", InputActionType.Button, "<Keyboard>/escape");
            ui.AddAction("Point", InputActionType.PassThrough, "<Mouse>/position", expectedControlLayout: "Vector2");
            ui.AddAction("Click", InputActionType.PassThrough, "<Mouse>/leftButton", expectedControlLayout: "Button");
            ui.AddAction("ScrollWheel", InputActionType.PassThrough, "<Mouse>/scroll", expectedControlLayout: "Vector2");

            InputActionMap menu = asset.AddActionMap("Menu");
            menu.AddAction("OpenMenu", InputActionType.Button, "<Keyboard>/escape");

            InputActionMap debug = asset.AddActionMap("Debug");
            debug.AddAction("ToggleConsole", InputActionType.Button, "<Keyboard>/backquote");
            debug.AddAction("ReloadPresentation", InputActionType.Button, "<Keyboard>/f5");
            debug.AddAction("StepFrame", InputActionType.Button, "<Keyboard>/f10");
            return asset;
        }
    }
}
