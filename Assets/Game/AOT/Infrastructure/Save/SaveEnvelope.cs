using System;
using MessagePack;
using MessagePack.Resolvers;

namespace TGF.Game.Save
{
    /// <summary>
    /// 正式存档使用的版本化 MessagePack 信封。
    /// </summary>
    [MessagePackObject]
    public sealed class SaveEnvelope
    {
        [Key(0)]
        public int SchemaVersion { get; set; }

        [Key(1)]
        public long SavedAtUnixMs { get; set; }

        [Key(2)]
        public byte[] Payload { get; set; } = Array.Empty<byte>();

        [Key(3)]
        public uint Checksum { get; set; }
    }

    /// <summary>
    /// 仅为显式标记的存档类型生成 AOT 安全格式化器。
    /// </summary>
    [GeneratedMessagePackResolver]
    public partial class SaveGeneratedMessagePackResolver
    {
    }

    /// <summary>
    /// 集中管理正式存档的 MessagePack 安全选项。
    /// </summary>
    public static class SaveEnvelopeSerializer
    {
        private static readonly MessagePackSerializerOptions Options =
            MessagePackSerializerOptions.Standard
                .WithResolver(CompositeResolver.Create(SaveGeneratedMessagePackResolver.Instance))
                .WithSecurity(MessagePackSecurity.UntrustedData);

        public static byte[] Serialize(SaveEnvelope envelope)
        {
            if (envelope == null)
            {
                throw new ArgumentNullException(nameof(envelope));
            }

            return MessagePackSerializer.Serialize(envelope, Options);
        }

        public static SaveEnvelope Deserialize(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            return MessagePackSerializer.Deserialize<SaveEnvelope>(bytes, Options);
        }
    }
}
