using EasyDbc.Models;

namespace DbcWorkbench.Core.Checks
{
    /// <summary>
    /// 信号位占用计算，严格对齐 <c>Parsers/Packer.cs</c> 的字节序处理，
    /// 保证体检结果与库的打解包一致（不自己重写 Motorola 锯齿位序）。
    ///
    /// 坐标统一到「原始字节数组的绝对位索引」= byteIndex*8 + bitInByte，
    /// Intel/Motorola 都映射到这套坐标，才能正确判断跨字节序信号是否重叠。
    /// </summary>
    public static class BitLayout
    {
        /// <summary>复刻 Packer.GetStartBitLE（把 Motorola 起始位换算成 reverse 数组上的小端连续起始位）。</summary>
        private static int GetStartBitLE(Signal signal, int messageByteCount)
        {
            int startByte = signal.StartBit / 8;
            return 8 * messageByteCount
                   - (signal.Length + 8 * startByte + (8 * (startByte + 1) - (signal.StartBit + 1)) % 8);
        }

        private static bool IsIntel(Signal s) => s.ByteOrder != 0; // 0=Motorola，非0=Intel

        /// <summary>
        /// 信号占用的绝对位索引（原始字节坐标）。可能含越界位（&lt;0 或 ≥DLC*8），
        /// 供越界检测使用；重叠检测只比较有效位。
        /// </summary>
        public static List<int> GetOccupiedBits(Signal signal, int dlc)
        {
            var bits = new List<int>(signal.Length);

            if (IsIntel(signal))
            {
                // Intel：从 StartBit 起连续 Length 位，绝对位索引就是 StartBit+i
                for (int i = 0; i < signal.Length; i++)
                    bits.Add(signal.StartBit + i);
            }
            else
            {
                // Motorola：在 reverse 数组上从 GetStartBitLE 起连续，再映射回原始字节坐标
                int g = GetStartBitLE(signal, dlc);
                for (int i = 0; i < signal.Length; i++)
                {
                    int rpos = g + i;                 // reverse 数组上的位索引
                    int rbyte = rpos / 8;
                    int bitInByte = rpos % 8;
                    int obyte = (dlc - 1) - rbyte;    // Array.Reverse 只反转字节顺序，字节内位序不变
                    bits.Add(obyte * 8 + bitInByte);
                }
            }
            return bits;
        }

        /// <summary>信号是否越出 DLC 边界。</summary>
        public static bool IsOutOfBounds(Signal signal, int dlc)
        {
            int msgBits = dlc * 8;
            if (signal.Length == 0) return false;

            if (IsIntel(signal))
                return signal.StartBit + signal.Length > msgBits || signal.StartBit < 0;

            int g = GetStartBitLE(signal, dlc);
            return g < 0 || g + signal.Length > msgBits;
        }
    }
}
