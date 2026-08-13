using DbcWorkbench.Core.Export;
using EasyDbc.Models;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class ExportTests
    {
        private static Signal RecvSig(string name, ushort start, ushort len, params string[] recv)
        {
            var s = Sig(name, startBit: start, length: len);
            s.Receiver = recv;
            return s;
        }

        [Test]
        public void Matrix_ListsMessagesAndSignals()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x100, "Eng", dlc: 8, transmitter: "ECU", signals: new[] { Sig("Rpm"), Sig("Temp") }),
            });
            var md = MatrixMarkdownExporter.Export(dbc, "t.dbc");

            Assert.That(md, Does.Contain("# DBC 矩阵总览"));
            Assert.That(md, Does.Contain("Eng"));
            Assert.That(md, Does.Contain("0x100"));
            Assert.That(md, Does.Contain("Rpm"));
            Assert.That(md, Does.Contain("Temp"));
        }

        [Test]
        public void NodeView_SeparatesTxAndRx()
        {
            // GW 发送 MsgA；接收 MsgB 里的 Sig2
            var msgA = Msg(0x10, "MsgA", dlc: 8, transmitter: "GW", signals: new[] { RecvSig("Sig1", 0, 8, "OTHER") });
            var msgB = Msg(0x20, "MsgB", dlc: 8, transmitter: "OTHER", signals: new[] { RecvSig("Sig2", 0, 8, "GW") });
            var dbc = MakeDbc(new[] { Node("GW"), Node("OTHER") }, new[] { msgA, msgB });

            var md = NodeViewExporter.Export(dbc, "GW", "t.dbc");

            // Tx 段应含 MsgA，Rx 段应含 Sig2
            Assert.That(md, Does.Contain("发送 Tx（1 帧）"));
            Assert.That(md, Does.Contain("MsgA"));
            Assert.That(md, Does.Contain("接收 Rx（1 信号）"));
            Assert.That(md, Does.Contain("Sig2"));
        }

        [Test]
        public void NodeView_UnknownNode_Warns()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", dlc: 8, transmitter: "ECU", signals: new[] { Sig("S") }) });
            var md = NodeViewExporter.Export(dbc, "GHOST", "t.dbc");
            Assert.That(md, Does.Contain("未找到节点"));
        }

        [Test]
        public void NodeView_IncludesAdditionalTransmitter()
        {
            var message = Msg(0x30, "SharedTx", transmitter: "PRIMARY", signals: new[] { RecvSig("S", 0, 8, "OTHER") });
            message.AdditionalTransmitters = new[] { "BACKUP" };
            var dbc = MakeDbc(
                new[] { Node("PRIMARY"), Node("BACKUP"), Node("OTHER") },
                new[] { message });

            var md = NodeViewExporter.Export(dbc, "BACKUP", "t.dbc");

            Assert.That(md, Does.Contain("发送 Tx（1 帧）"));
            Assert.That(md, Does.Contain("SharedTx"));
        }
    }
}
