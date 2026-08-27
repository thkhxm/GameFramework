using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TGF.Game.Presentation.Input
{
    public readonly struct CommandVector2 : IEquatable<CommandVector2>
    {
        public CommandVector2(float x, float y)
        {
            X = x;
            Y = y;
        }

        public float X { get; }

        public float Y { get; }

        public bool Equals(CommandVector2 other) => X.Equals(other.X) && Y.Equals(other.Y);

        public override bool Equals(object obj) => obj is CommandVector2 other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                return (X.GetHashCode() * 397) ^ Y.GetHashCode();
            }
        }
    }

    public readonly struct MoveCommand
    {
        public MoveCommand(CommandVector2 direction, double timestamp)
        {
            Direction = direction;
            Timestamp = timestamp;
        }

        public CommandVector2 Direction { get; }

        public double Timestamp { get; }
    }

    public readonly struct AimCommand
    {
        public AimCommand(CommandVector2 direction, double timestamp)
        {
            Direction = direction;
            Timestamp = timestamp;
        }

        public CommandVector2 Direction { get; }

        public double Timestamp { get; }
    }

    public readonly struct UseSkillCommand
    {
        public UseSkillCommand(int slot, double timestamp)
        {
            if (slot <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(slot));
            }

            Slot = slot;
            Timestamp = timestamp;
        }

        public int Slot { get; }

        public double Timestamp { get; }
    }

    public enum MenuCommandType
    {
        OpenOrClose = 0,
        Confirm = 1,
        Cancel = 2,
    }

    public readonly struct MenuCommand
    {
        public MenuCommand(MenuCommandType type, double timestamp)
        {
            Type = type;
            Timestamp = timestamp;
        }

        public MenuCommandType Type { get; }

        public double Timestamp { get; }
    }

    public enum DebugCommandType
    {
        ToggleConsole = 0,
        ReloadPresentation = 1,
        StepFrame = 2,
    }

    public readonly struct DebugCommand
    {
        public DebugCommand(DebugCommandType type, double timestamp)
        {
            Type = type;
            Timestamp = timestamp;
        }

        public DebugCommandType Type { get; }

        public double Timestamp { get; }
    }

    public enum InputMapMode
    {
        Disabled = 0,
        Gameplay = 1,
        UiOnly = 2,
        Menu = 3,
    }

    public interface IInputCommandSource
    {
        event Action<MoveCommand> MoveIssued;

        event Action<AimCommand> AimIssued;

        event Action<UseSkillCommand> UseSkillIssued;

        event Action<MenuCommand> MenuIssued;

        event Action<DebugCommand> DebugIssued;

        InputMapMode Mode { get; }

        void SetMode(InputMapMode mode);
    }

    public interface IInputBindingStore
    {
        bool TryLoad(out string json);

        void Save(string json);

        void Clear();
    }

    public enum BindingRestoreStatus
    {
        Restored = 0,
        NoSavedData = 1,
        InvalidDataReset = 2,
    }

    public readonly struct InputRebindRequest
    {
        public InputRebindRequest(
            string actionMap,
            string action,
            int bindingIndex,
            string excludedControlPath = "")
        {
            ActionMap = actionMap ?? string.Empty;
            Action = action ?? string.Empty;
            BindingIndex = bindingIndex;
            ExcludedControlPath = excludedControlPath ?? string.Empty;
        }

        public string ActionMap { get; }

        public string Action { get; }

        public int BindingIndex { get; }

        public string ExcludedControlPath { get; }
    }

    public readonly struct InputRebindResult
    {
        public InputRebindResult(string effectivePath, string displayName)
        {
            EffectivePath = effectivePath ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
        }

        public string EffectivePath { get; }

        public string DisplayName { get; }
    }

    public interface IInputRebindingService : IDisposable
    {
        BindingRestoreStatus RestoreSavedOverrides();

        void SaveOverrides();

        void RestoreDefaults();

        UniTask<InputRebindResult> RebindAsync(InputRebindRequest request, CancellationToken token);

        void CancelCurrent();
    }
}
