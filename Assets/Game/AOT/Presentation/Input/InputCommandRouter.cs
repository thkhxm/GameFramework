using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

namespace TGF.Game.Presentation.Input
{
    /// <summary>
    /// 唯一设备输入适配边界，把 InputAction 回调转换为普通命令值。
    /// </summary>
    public sealed class InputCommandRouter : IInputCommandSource, IDisposable
    {
        public const string GameplayMapName = "Gameplay";
        public const string UiMapName = "UI";
        public const string MenuMapName = "Menu";
        public const string DebugMapName = "Debug";

        private readonly InputActionAsset actions;
        private readonly bool ownsActions;
        private readonly Func<bool> developmentBuildGate;
        private InputActionMap gameplayMap;
        private InputActionMap uiMap;
        private InputActionMap menuMap;
        private InputActionMap debugMap;
        private InputAction moveAction;
        private InputAction aimAction;
        private InputAction skillOneAction;
        private InputAction skillTwoAction;
        private InputAction openMenuAction;
        private InputAction uiSubmitAction;
        private InputAction uiCancelAction;
        private InputAction toggleConsoleAction;
        private InputAction reloadPresentationAction;
        private InputAction stepFrameAction;
        private bool initialized;
        private bool disposed;

        public InputCommandRouter(
            InputActionAsset actions,
            bool ownsActions,
            Func<bool> developmentBuildGate = null)
        {
            this.actions = actions != null ? actions : throw new ArgumentNullException(nameof(actions));
            this.ownsActions = ownsActions;
            this.developmentBuildGate = developmentBuildGate ?? (() => Debug.isDebugBuild);
            Mode = InputMapMode.Disabled;
        }

        public event Action<MoveCommand> MoveIssued;

        public event Action<AimCommand> AimIssued;

        public event Action<UseSkillCommand> UseSkillIssued;

        public event Action<MenuCommand> MenuIssued;

        public event Action<DebugCommand> DebugIssued;

        public InputMapMode Mode { get; private set; }

        public InputActionAsset RuntimeActions => actions;

        public static InputCommandRouter CreateRuntime(
            InputActionAsset template,
            Func<bool> developmentBuildGate = null)
        {
            if (template == null)
            {
                throw new ArgumentNullException(nameof(template));
            }

            return new InputCommandRouter(
                UnityEngine.Object.Instantiate(template),
                true,
                developmentBuildGate);
        }

        public void Initialize(InputMapMode initialMode = InputMapMode.Gameplay)
        {
            ThrowIfDisposed();
            if (initialized)
            {
                throw new InvalidOperationException("输入命令路由已初始化。");
            }

            gameplayMap = RequireMap(GameplayMapName);
            uiMap = RequireMap(UiMapName);
            menuMap = RequireMap(MenuMapName);
            debugMap = RequireMap(DebugMapName);
            moveAction = RequireAction(gameplayMap, "Move");
            aimAction = RequireAction(gameplayMap, "Aim");
            skillOneAction = RequireAction(gameplayMap, "UseSkill1");
            skillTwoAction = RequireAction(gameplayMap, "UseSkill2");
            openMenuAction = RequireAction(menuMap, "OpenMenu");
            uiSubmitAction = RequireAction(uiMap, "Submit");
            uiCancelAction = RequireAction(uiMap, "Cancel");
            toggleConsoleAction = RequireAction(debugMap, "ToggleConsole");
            reloadPresentationAction = RequireAction(debugMap, "ReloadPresentation");
            stepFrameAction = RequireAction(debugMap, "StepFrame");

            moveAction.performed += OnMove;
            moveAction.canceled += OnMove;
            aimAction.performed += OnAim;
            aimAction.canceled += OnAim;
            skillOneAction.performed += OnSkillOne;
            skillTwoAction.performed += OnSkillTwo;
            openMenuAction.performed += OnOpenMenu;
            uiSubmitAction.performed += OnUiSubmit;
            uiCancelAction.performed += OnUiCancel;
            toggleConsoleAction.performed += OnToggleConsole;
            reloadPresentationAction.performed += OnReloadPresentation;
            stepFrameAction.performed += OnStepFrame;
            initialized = true;
            SetMode(initialMode);
        }

        public void SetMode(InputMapMode mode)
        {
            ThrowIfDisposed();
            if (!initialized)
            {
                Mode = mode;
                return;
            }

            gameplayMap.Disable();
            uiMap.Disable();
            menuMap.Disable();
            debugMap.Disable();

            switch (mode)
            {
                case InputMapMode.Disabled:
                    break;
                case InputMapMode.Gameplay:
                    gameplayMap.Enable();
                    uiMap.Enable();
                    break;
                case InputMapMode.UiOnly:
                    uiMap.Enable();
                    break;
                case InputMapMode.Menu:
                    uiMap.Enable();
                    menuMap.Enable();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, "未知输入图模式。");
            }

            if (mode != InputMapMode.Disabled && developmentBuildGate())
            {
                debugMap.Enable();
            }

            Mode = mode;
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            if (initialized)
            {
                actions.Disable();
                moveAction.performed -= OnMove;
                moveAction.canceled -= OnMove;
                aimAction.performed -= OnAim;
                aimAction.canceled -= OnAim;
                skillOneAction.performed -= OnSkillOne;
                skillTwoAction.performed -= OnSkillTwo;
                openMenuAction.performed -= OnOpenMenu;
                uiSubmitAction.performed -= OnUiSubmit;
                uiCancelAction.performed -= OnUiCancel;
                toggleConsoleAction.performed -= OnToggleConsole;
                reloadPresentationAction.performed -= OnReloadPresentation;
                stepFrameAction.performed -= OnStepFrame;
            }

            if (ownsActions && actions != null)
            {
                if (Application.isPlaying)
                {
                    UnityEngine.Object.Destroy(actions);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(actions);
                }
            }
        }

        private InputActionMap RequireMap(string name)
        {
            return actions.FindActionMap(name, false)
                ?? throw new InvalidOperationException($"InputActionAsset 缺少 Action Map：{name}。");
        }

        private static InputAction RequireAction(InputActionMap map, string name)
        {
            return map.FindAction(name, false)
                ?? throw new InvalidOperationException($"Action Map {map.name} 缺少 Action：{name}。");
        }

        private void OnMove(InputAction.CallbackContext context)
        {
            Vector2 value = context.ReadValue<Vector2>();
            MoveIssued?.Invoke(new MoveCommand(
                new CommandVector2(value.x, value.y),
                Time.unscaledTimeAsDouble));
        }

        private void OnAim(InputAction.CallbackContext context)
        {
            Vector2 value = context.ReadValue<Vector2>();
            AimIssued?.Invoke(new AimCommand(
                new CommandVector2(value.x, value.y),
                Time.unscaledTimeAsDouble));
        }

        private void OnSkillOne(InputAction.CallbackContext context) =>
            UseSkillIssued?.Invoke(new UseSkillCommand(1, Time.unscaledTimeAsDouble));

        private void OnSkillTwo(InputAction.CallbackContext context) =>
            UseSkillIssued?.Invoke(new UseSkillCommand(2, Time.unscaledTimeAsDouble));

        private void OnOpenMenu(InputAction.CallbackContext context) =>
            MenuIssued?.Invoke(new MenuCommand(MenuCommandType.OpenOrClose, Time.unscaledTimeAsDouble));

        private void OnUiSubmit(InputAction.CallbackContext context) =>
            MenuIssued?.Invoke(new MenuCommand(MenuCommandType.Confirm, Time.unscaledTimeAsDouble));

        private void OnUiCancel(InputAction.CallbackContext context) =>
            MenuIssued?.Invoke(new MenuCommand(MenuCommandType.Cancel, Time.unscaledTimeAsDouble));

        private void OnToggleConsole(InputAction.CallbackContext context) =>
            DebugIssued?.Invoke(new DebugCommand(DebugCommandType.ToggleConsole, Time.unscaledTimeAsDouble));

        private void OnReloadPresentation(InputAction.CallbackContext context) =>
            DebugIssued?.Invoke(new DebugCommand(DebugCommandType.ReloadPresentation, Time.unscaledTimeAsDouble));

        private void OnStepFrame(InputAction.CallbackContext context) =>
            DebugIssued?.Invoke(new DebugCommand(DebugCommandType.StepFrame, Time.unscaledTimeAsDouble));

        private void ThrowIfDisposed()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(InputCommandRouter));
            }
        }
    }
}
