using DbcWorkbench.Core.Checks;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class BitLayoutMatrixTests
    {
        [Test]
        public void Build_DetectsRealOverlapsButAllowsMutuallyExclusiveMuxBranches()
        {
            var msg = new Message
            {
                ID = 0x200,
                Name = "MuxAndOverlap",
                DLC = 8,
                Transmitter = "ECU",
            };
            msg.Signals.Add(new Signal { Name = "MuxSel", StartBit = 0, Length = 8, ByteOrder = 1, Multiplexing = "M" });
            msg.Signals.Add(new Signal { Name = "Branch0Sig", StartBit = 8, Length = 16, ByteOrder = 1, Multiplexing = "m0" });
            msg.Signals.Add(new Signal { Name = "Branch1Sig", StartBit = 8, Length = 16, ByteOrder = 1, Multiplexing = "m1" });
            msg.Signals.Add(new Signal { Name = "OverlapA", StartBit = 32, Length = 8, ByteOrder = 1 });
            msg.Signals.Add(new Signal { Name = "OverlapB", StartBit = 36, Length = 8, ByteOrder = 1 });

            BitLayoutMatrix allMatrix = BitLayoutMatrix.Build(msg);
            BitLayoutMatrix branch0Matrix = BitLayoutMatrix.Build(msg, muxBranchFilter: 0);

            Assert.Multiple(() =>
            {
                Assert.That(allMatrix.Dlc, Is.EqualTo(8));
                Assert.That(allMatrix.TotalBits, Is.EqualTo(64));
                Assert.That(allMatrix.ConflictBitCount, Is.EqualTo(4)); // bits 36..39 only, not m0/m1 bits 8..23
                Assert.That(allMatrix.AvailableMuxBranches, Is.EqualTo(new[] { 0, 1 }));
                Assert.That(branch0Matrix.Legend.Select(l => l.SignalName),
                    Is.EqualTo(new[] { "MuxSel", "Branch0Sig", "OverlapA", "OverlapB" }));
            });
        }

        [Test]
        public void Build_SupportsCanFd64BytesAndMotorolaLayout()
        {
            var msg = new Message
            {
                ID = 0x300,
                Name = "FdBig",
                DLC = 64,
                Transmitter = "ECU",
            };
            msg.Signals.Add(new Signal { Name = "Moto16", StartBit = 7, Length = 16, ByteOrder = 0 });
            msg.Signals.Add(new Signal { Name = "TailByte", StartBit = 504, Length = 8, ByteOrder = 1 });

            BitLayoutMatrix matrix = BitLayoutMatrix.Build(msg);

            Assert.Multiple(() =>
            {
                Assert.That(matrix.Rows.Count, Is.EqualTo(64));
                Assert.That(matrix.UsedBits, Is.EqualTo(24));
                Assert.That(matrix.ConflictBitCount, Is.EqualTo(0));
                Assert.That(matrix.Rows[0].Cells[0].Occupants.Single().SignalName, Is.EqualTo("Moto16"));
                Assert.That(matrix.Rows[0].Cells[0].Occupants.Single().IsStartBit, Is.True);
                Assert.That(matrix.Rows[63].Cells[0].Occupants.Single().SignalName, Is.EqualTo("TailByte"));
            });
        }
    }
}
