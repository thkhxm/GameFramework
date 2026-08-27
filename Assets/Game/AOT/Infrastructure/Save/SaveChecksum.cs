using System;

namespace TGF.Game.Save
{
    /// <summary>
    /// 使用固定多项式计算存档载荷的 CRC32 校验值。
    /// </summary>
    public static class SaveChecksum
    {
        private const uint Polynomial = 0xedb88320u;

        public static uint Compute(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            var checksum = uint.MaxValue;
            for (var index = 0; index < data.Length; index++)
            {
                checksum ^= data[index];
                for (var bit = 0; bit < 8; bit++)
                {
                    var mask = unchecked((uint)-(int)(checksum & 1u));
                    checksum = (checksum >> 1) ^ (Polynomial & mask);
                }
            }

            return ~checksum;
        }
    }
}
