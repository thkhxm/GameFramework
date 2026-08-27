using System;

namespace TGF.Game.Contracts
{
    /// <summary>
    /// 使用生成值而非裸地址的资源标识。
    /// </summary>
    public readonly struct AssetId : IEquatable<AssetId>
    {
        public AssetId(string value)
        {
            Value = value ?? string.Empty;
        }

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(AssetId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is AssetId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : Value.GetHashCode();

        public override string ToString() => Value ?? string.Empty;
    }

    /// <summary>
    /// 使用生成值而非裸路径的场景标识。
    /// </summary>
    public readonly struct SceneId : IEquatable<SceneId>
    {
        public SceneId(string value)
        {
            Value = value ?? string.Empty;
        }

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(SceneId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is SceneId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : Value.GetHashCode();

        public override string ToString() => Value ?? string.Empty;
    }

    /// <summary>
    /// 强类型配置文档标识。
    /// </summary>
    public readonly struct ConfigId : IEquatable<ConfigId>
    {
        public ConfigId(string value)
        {
            Value = value ?? string.Empty;
        }

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(ConfigId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is ConfigId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : Value.GetHashCode();

        public override string ToString() => Value ?? string.Empty;
    }

    /// <summary>
    /// 存档槽位标识。
    /// </summary>
    public readonly struct SaveSlotId : IEquatable<SaveSlotId>
    {
        public SaveSlotId(string value)
        {
            Value = value ?? string.Empty;
        }

        public string Value { get; }

        public bool IsValid => !string.IsNullOrWhiteSpace(Value);

        public bool Equals(SaveSlotId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);

        public override bool Equals(object obj) => obj is SaveSlotId other && Equals(other);

        public override int GetHashCode() => Value == null ? 0 : Value.GetHashCode();

        public override string ToString() => Value ?? string.Empty;
    }
}
