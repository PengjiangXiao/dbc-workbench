using DbcWorkbench.Core.Checks;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public class BitLayoutTests
    {
        private static Signal Intel(ushort start, ushort len) =>
            new Signal { Name = "s", StartBit = start, Length = len, ByteOrder = 1 };

        private static Signal Motorola(ushort start, ushort len) =>
            new Signal { Name = "s", StartBit = start, Length = len, ByteOrder = 0 };

        [Test]
        public void Intel_OccupiesContiguousBits()
        {
            var bits = BitLayout.GetOccupiedBits(Intel(8, 4), dlc: 8);
            Assert.That(bits, Is.EquivalentTo(new[] { 8, 9, 10, 11 }));
        }

        [Test]
        public void Intel_OutOfBounds_WhenExceedsDlc()
        {
            // DLC=1 → 8 位；起始位6 + 长度4 = 越到第10位
            Assert.That(BitLayout.IsOutOfBounds(Intel(6, 4), dlc: 1), Is.True);
            Assert.That(BitLayout.IsOutOfBounds(Intel(0, 8), dlc: 1), Is.False);
        }

        [Test]
        public void Intel_NoOverlap_And_Overlap()
        {
            var a = new HashSet<int>(BitLayout.GetOccupiedBits(Intel(0, 8), 8));
            var b = BitLayout.GetOccupiedBits(Intel(8, 8), 8);
            Assert.That(b.Any(a.Contains), Is.False, "相邻不重叠");

            var c = BitLayout.GetOccupiedBits(Intel(4, 8), 8);
            Assert.That(c.Any(a.Contains), Is.True, "4..11 与 0..7 重叠");
        }

        [Test]
        public void Motorola_StandardStartByte_MapsBackToOriginalBits()
        {
            // Motorola，起始位 7（byte0 的 MSB），长度 8 → 占满 byte0 的 8 位（绝对位 0..7）
            var bits = BitLayout.GetOccupiedBits(Motorola(7, 8), dlc: 8);
            Assert.That(bits, Is.EquivalentTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
        }

        [Test]
        public void Motorola_And_Intel_SameByte_Overlap()
        {
            // Motorola 起始位7 长度8 占 byte0；Intel 起始位0 长度8 也占 byte0 → 应重叠
            var mot = new HashSet<int>(BitLayout.GetOccupiedBits(Motorola(7, 8), 8));
            var intel = BitLayout.GetOccupiedBits(Intel(0, 8), 8);
            Assert.That(intel.Any(mot.Contains), Is.True);
        }

        [Test]
        public void Motorola_OutOfBounds()
        {
            // DLC=1（8位），Motorola 起始位7 长度16 → 越界
            Assert.That(BitLayout.IsOutOfBounds(Motorola(7, 16), dlc: 1), Is.True);
        }
    }
}
