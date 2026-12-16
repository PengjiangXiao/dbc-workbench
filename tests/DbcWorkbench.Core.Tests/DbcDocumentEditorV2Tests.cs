using System.Globalization;
using DbcWorkbench.Core.Editing;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Generators;
using EasyDbc.Models;

namespace DbcWorkbench.Core.Test
{
    public sealed class DbcDocumentEditorV2Tests
    {
        [Test]
        public void NodeCrud_RenamesCascadeAndDeletesOnlyWhenUnreferenced()
        {
            Dbc doc = DbcDocumentEditor.CreateNew("VCU");
            doc = DbcDocumentEditor.AddNode(doc, "BMS", "Battery");
            doc = DbcDocumentEditor.AddMessage(doc, new DbcMessageDefinition
            {
                Id = 0x100,
                Name = "Status",
                Dlc = 8,
                Transmitter = "VCU",
            });
            doc = DbcDocumentEditor.AddSignal(doc, 0x100, false, new DbcSignalDefinition
            {
                Name = "Voltage",
                StartBit = 0,
                Length = 16,
                Receivers = new[] { "BMS" },
            });

            Assert.Throws<InvalidOperationException>(() => DbcDocumentEditor.DeleteNode(doc, "BMS"));

            Dbc renamed = DbcDocumentEditor.UpdateNode(doc, "BMS", "BMS_Main", "Primary");
            Assert.Multiple(() =>
            {
                Assert.That(renamed.Nodes.Any(n => n.Name == "BMS_Main" && n.Comment == "Primary"), Is.True);
                Assert.That(renamed.Messages.Single().Signals.Single().Receiver, Is.EqualTo(new[] { "BMS_Main" }));
                // Original document remains immutable
                Assert.That(doc.Nodes.Any(n => n.Name == "BMS"), Is.True);
                Assert.That(doc.Messages.Single().Signals.Single().Receiver, Is.EqualTo(new[] { "BMS" }));
            });

            Dbc withExtra = DbcDocumentEditor.AddNode(renamed, "Unused");
            Dbc afterDelete = DbcDocumentEditor.DeleteNode(withExtra, "Unused");
            Assert.That(afterDelete.Nodes.Any(n => n.Name == "Unused"), Is.False);
        }

        [Test]
        public void MessageAndSignalCrud_SupportsDuplicateUpdateDeleteAndRoundTrip()
        {
            Dbc doc = DbcDocumentEditor.CreateNew("VCU");
            doc = DbcDocumentEditor.AddMessage(doc, new DbcMessageDefinition
            {
                Id = 0x100,
                Name = "BaseMsg",
                Dlc = 16,
                Transmitter = "VCU",
                CycleTimeMs = 20,
                FrameFormat = "StandardCAN_FD",
                Comment = "Base comment",
            });
            doc = DbcDocumentEditor.AddSignal(doc, 0x100, false, new DbcSignalDefinition
            {
                Name = "Gear",
                StartBit = 8,
                Length = 4,
                ByteOrder = 1,
                ValueType = DbcValueType.Unsigned,
                Factor = 1,
                Offset = 0,
                Minimum = 0,
                Maximum = 15,
                Receivers = new[] { "VCU" },
                ValueTable = ValueTableText.Parse("0 = P\n1 = R\n2 = N\n3 = D"),
                Comment = "Gear signal",
                StartValueRaw = 2,
            });

            // Shrinking DLC below signal bounds is rejected
            Assert.Throws<ArgumentException>(() => DbcDocumentEditor.UpdateMessage(doc, 0x100, false, new DbcMessageDefinition
            {
                Id = 0x100,
                Name = "BaseMsg",
                Dlc = 1,
                Transmitter = "VCU",
            }));

            // Duplicate signal & message
            Dbc withDupSig = DbcDocumentEditor.DuplicateSignal(doc, 0x100, false, "Gear");
            Assert.That(withDupSig.Messages.Single().Signals.Select(s => s.Name), Is.EqualTo(new[] { "Gear", "Gear_Copy" }));
            Assert.That(withDupSig.Messages.Single().Signals[1].StartBit, Is.EqualTo(0));

            Dbc withDupMsg = DbcDocumentEditor.DuplicateMessage(withDupSig, 0x100, false);
            Assert.That(withDupMsg.Messages.Count(), Is.EqualTo(2));
            Assert.That(withDupMsg.Messages.Last().Name, Is.EqualTo("BaseMsg_Copy"));
            Assert.That(withDupMsg.Messages.Last().ID, Is.EqualTo(0x101u));

            // Delete duplicated signal and message
            Dbc afterDelSig = DbcDocumentEditor.DeleteSignal(withDupMsg, 0x100, false, "Gear_Copy");
            Dbc afterDelMsg = DbcDocumentEditor.DeleteMessage(afterDelSig, 0x101, false);
            Assert.That(afterDelMsg.Messages.Count(), Is.EqualTo(1));
            Assert.That(afterDelMsg.Messages.Single().Signals.Count, Is.EqualTo(1));

            // Write and re-parse to verify custom properties & value table round-trip cleanly
            string dbcText;
            using (var writer = new StringWriter(CultureInfo.InvariantCulture))
            {
                DbcGenerator.WriteToWriter(afterDelMsg, writer);
                dbcText = writer.ToString();
            }

            Dbc reparsed = ParseDbc(dbcText);
            Message msg = reparsed.Messages.Single();
            Signal sig = msg.Signals.Single();
            Assert.Multiple(() =>
            {
                Assert.That(DbcPropertyHelper.TryGetCycleTimeMs(msg, out int cycleMs) && cycleMs == 20, Is.True);
                Assert.That(DbcPropertyHelper.TryGetFrameFormat(msg, out string fmt) && fmt == "StandardCAN_FD", Is.True);
                Assert.That(DbcPropertyHelper.TryGetStartValueRaw(sig, out double startRaw) && Math.Abs(startRaw - 2) < 1e-6, Is.True);
                Assert.That(sig.ValueTableMap[3], Is.EqualTo("D"));
            });
        }

        private static Dbc ParseDbc(string content)
            => StrictDbcParser.ParseText(content, "edited-roundtrip.dbc");
    }
}
