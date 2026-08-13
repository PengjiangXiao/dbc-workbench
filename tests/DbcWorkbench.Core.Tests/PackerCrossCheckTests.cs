using DbcWorkbench.Core.Checks;
using EasyDbc.Models;
using EasyDbc.Parsers;

namespace DbcWorkbench.Core.Test
{
    /// <summary>
    /// 交叉验证：我们的 BitLayout 位映射必须与库 Packer 的打包结果一致，
    /// 才能保证体检位重叠、C 代码生成符合 DBC 标准字节序语义（不只是自洽）。
    /// </summary>
    public class PackerCrossCheckTests
    {
        private static ulong Extract(byte[] data, List<int> bits)
        {
            ulong raw = 0;
            for (int k = 0; k < bits.Count; k++)
            {
                int a = bits[k];
                raw |= (ulong)((data[a / 8] >> (a % 8)) & 1) << k;
            }
            return raw;
        }

        [Test]
        public void BitLayout_Matches_Packer_Intel()
        {
            var s = new Signal { Name = "x", StartBit = 8, Length = 8, ByteOrder = 1, Factor = 1, Offset = 0, ValueType = DbcValueType.Unsigned };
            var data = new byte[8];
            Packer.TxSignalPack(data, 0x5A, s);
            Assert.That(Extract(data, BitLayout.GetOccupiedBits(s, 8)), Is.EqualTo(0x5Aul));
        }

        [Test]
        public void BitLayout_Matches_Packer_Motorola()
        {
            // Motorola 起始位23 长12（跨字节锯齿），raw=0xABC
            var s = new Signal { Name = "x", StartBit = 23, Length = 12, ByteOrder = 0, Factor = 1, Offset = 0, ValueType = DbcValueType.Unsigned };
            var data = new byte[8];
            Packer.TxSignalPack(data, 0xABC, s);
            Assert.That(Extract(data, BitLayout.GetOccupiedBits(s, 8)), Is.EqualTo(0xABCul));
        }

        [Test]
        public void BitLayout_Matches_Packer_Motorola_ByteAligned()
        {
            var s = new Signal { Name = "x", StartBit = 7, Length = 8, ByteOrder = 0, Factor = 1, Offset = 0, ValueType = DbcValueType.Unsigned };
            var data = new byte[8];
            Packer.TxSignalPack(data, 0xC3, s);
            Assert.That(Extract(data, BitLayout.GetOccupiedBits(s, 8)), Is.EqualTo(0xC3ul));
        }
    }
}
