using System;
using System.Text;

namespace TGF.Game.Save
{
    /// <summary>
    /// 在真实 Player 内执行 MessagePack 源生成格式化器与泛型序列化往返，防止裁剪后仍误报完整就绪。
    /// </summary>
    public static class SaveMessagePackAotSmokeProbe
    {
        private const uint StandardChecksum = 0xcbf43926u;
        private static readonly byte[] StandardPayload = Encoding.ASCII.GetBytes("123456789");

        public static SaveMessagePackAotSmokeResult ValidateOrThrow()
        {
#if !UNITY_EDITOR && !ENABLE_IL2CPP
            throw new PlatformNotSupportedException(
                "MessagePack AOT 冒烟只允许在 Editor 逻辑回归或真实 IL2CPP Player 中执行。");
#endif
            if (SaveGeneratedMessagePackResolver.Instance.GetFormatter<SaveEnvelope>() == null)
            {
                throw new InvalidOperationException("MessagePack 源生成 Resolver 缺少 SaveEnvelope 格式化器。");
            }

            uint checksum = SaveChecksum.Compute(StandardPayload);
            if (checksum != StandardChecksum)
            {
                throw new InvalidOperationException("存档 CRC32 标准向量不匹配。");
            }

            var source = new SaveEnvelope
            {
                SchemaVersion = 7,
                SavedAtUnixMs = 1787788800123L,
                Payload = (byte[])StandardPayload.Clone(),
                Checksum = checksum,
            };
            byte[] encoded = SaveEnvelopeSerializer.Serialize(source);
            if (encoded == null || encoded.Length == 0)
            {
                throw new InvalidOperationException("MessagePack 未生成存档信封字节。");
            }

            SaveEnvelope restored = SaveEnvelopeSerializer.Deserialize(encoded);
            if (restored == null
                || restored.SchemaVersion != source.SchemaVersion
                || restored.SavedAtUnixMs != source.SavedAtUnixMs
                || restored.Checksum != StandardChecksum
                || !BytesEqual(restored.Payload, StandardPayload)
                || SaveChecksum.Compute(restored.Payload) != restored.Checksum)
            {
                throw new InvalidOperationException("MessagePack 存档信封泛型往返结果不一致。");
            }

            byte[] encodedAgain = SaveEnvelopeSerializer.Serialize(restored);
            if (!BytesEqual(encoded, encodedAgain))
            {
                throw new InvalidOperationException("MessagePack 存档信封重复序列化结果不确定。");
            }

            return new SaveMessagePackAotSmokeResult(encoded.Length, restored.Checksum);
        }

        private static bool BytesEqual(byte[] left, byte[] right)
        {
            if (ReferenceEquals(left, right))
            {
                return true;
            }

            if (left == null || right == null || left.Length != right.Length)
            {
                return false;
            }

            for (var index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>
    /// Player 冒烟记录使用的不可变 MessagePack AOT 结果。
    /// </summary>
    public readonly struct SaveMessagePackAotSmokeResult
    {
        public SaveMessagePackAotSmokeResult(int serializedLength, uint checksum)
        {
            if (serializedLength <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(serializedLength));
            }

            SerializedLength = serializedLength;
            Checksum = checksum;
        }

        public int SerializedLength { get; }

        public uint Checksum { get; }
    }
}
