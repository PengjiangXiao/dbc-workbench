using DbcWorkbench.Core.Editing;
using EasyDbc.Generators;
using EasyDbc.Models;
using EasyDbc.Parsers;

namespace DbcWorkbench.Core.Test
{
    public class EditingTests
    {
        [Test]
        public void CreateNew_HasDefaultNodeAndNoMessages()
        {
            var dbc = DbcDocumentEditor.CreateNew();

            Assert.That(dbc.Nodes.Select(node => node.Name), Is.EqualTo(new[] { "ECU" }));
            Assert.That(dbc.Messages, Is.Empty);
        }

        [Test]
        public void AddMessage_ReturnsNewDocumentWithoutMutatingSource()
        {
            var source = DbcDocumentEditor.CreateNew();

            var revised = DbcDocumentEditor.AddMessage(source, new DbcMessageDefinition
            {
                Id = 0x123,
                Name = "Status",
                Dlc = 8,
                Transmitter = "ECU",
            });

            Assert.That(source.Messages, Is.Empty);
            var message = revised.Messages.Single();
            Assert.Multiple(() =>
            {
                Assert.That(message.ID, Is.EqualTo(0x123));
                Assert.That(message.Name, Is.EqualTo("Status"));
                Assert.That(message.DLC, Is.EqualTo(8));
                Assert.That(message.Transmitter, Is.EqualTo("ECU"));
            });
        }

        [Test]
        public void AddSignal_KeepsParentsConsistentAndRoundTripsThroughDbcText()
        {
            var dbc = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(), new DbcMessageDefinition
            {
                Id = 0x123, Name = "Status", Dlc = 8, Transmitter = "ECU",
            });
            var withFirst = DbcDocumentEditor.AddSignal(dbc, 0x123, isExtended: false, new DbcSignalDefinition
            {
                Name = "Speed", StartBit = 0, Length = 16, ByteOrder = 1,
                ValueType = DbcValueType.Unsigned, Factor = 0.1, Offset = 0,
                Minimum = 0, Maximum = 6553.5, Unit = "km/h", Receivers = new[] { "ECU" },
            });
            var withSecond = DbcDocumentEditor.AddSignal(withFirst, 0x123, isExtended: false, new DbcSignalDefinition
            {
                Name = "Temperature", StartBit = 16, Length = 8, ByteOrder = 1,
                ValueType = DbcValueType.Unsigned, Factor = 1, Offset = -40,
                Minimum = -40, Maximum = 215, Unit = "degC", Receivers = new[] { "ECU" },
            });

            Assert.That(withFirst.Messages.Single().Signals, Has.Count.EqualTo(1));
            var revisedMessage = withSecond.Messages.Single();
            Assert.That(revisedMessage.Signals, Has.Count.EqualTo(2));
            Assert.That(revisedMessage.Signals.All(signal => ReferenceEquals(signal.Parent, revisedMessage)), Is.True);

            using var writer = new StringWriter();
            DbcGenerator.WriteToWriter(withSecond, writer);
            var reparsed = Parser.Parse(writer.ToString());
            Assert.That(reparsed.Messages.Single().Signals.Select(signal => signal.Name),
                Is.EqualTo(new[] { "Speed", "Temperature" }));
        }

        [TestCase(0x800u, false, "标准")]
        [TestCase(0x20000000u, true, "扩展")]
        public void AddMessage_RejectsOutOfRangeId(uint id, bool isExtended, string expected)
        {
            var definition = new DbcMessageDefinition
            {
                Id = id, IsExtended = isExtended, Name = "M", Dlc = 8, Transmitter = "ECU",
            };

            Assert.That(() => DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(), definition),
                Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contains(expected));
        }

        [TestCase((ushort)0)]
        [TestCase((ushort)65)]
        public void AddMessage_RejectsInvalidDlc(ushort dlc)
        {
            var definition = new DbcMessageDefinition { Id = 1, Name = "M", Dlc = dlc, Transmitter = "ECU" };

            Assert.That(() => DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(), definition),
                Throws.TypeOf<ArgumentOutOfRangeException>().With.Message.Contains("DLC"));
        }

        [Test]
        public void AddMessage_RejectsDuplicateIdNameAndUndeclaredTransmitter()
        {
            var source = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition { Id = 1, Name = "First", Dlc = 8, Transmitter = "ECU" });

            Assert.That(() => DbcDocumentEditor.AddMessage(source,
                new DbcMessageDefinition { Id = 1, Name = "Second", Dlc = 8, Transmitter = "ECU" }),
                Throws.ArgumentException.With.Message.Contains("ID"));
            Assert.That(() => DbcDocumentEditor.AddMessage(source,
                new DbcMessageDefinition { Id = 2, Name = "First", Dlc = 8, Transmitter = "ECU" }),
                Throws.ArgumentException.With.Message.Contains("名称"));
            Assert.That(() => DbcDocumentEditor.AddMessage(source,
                new DbcMessageDefinition { Id = 2, Name = "Second", Dlc = 8, Transmitter = "MISSING" }),
                Throws.ArgumentException.With.Message.Contains("发送节点"));
        }

        [Test]
        public void AddMessage_AllowsStandardAndExtendedFramesWithSameNumericId()
        {
            var standard = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition
                {
                    Id = 0x123, IsExtended = false, Name = "Standard", Dlc = 8, Transmitter = "ECU",
                });

            var both = DbcDocumentEditor.AddMessage(standard, new DbcMessageDefinition
            {
                Id = 0x123, IsExtended = true, Name = "Extended", Dlc = 8, Transmitter = "ECU",
            });

            Assert.That(both.Messages.Select(message => (message.ID, message.IsExtID)),
                Is.EquivalentTo(new[] { (0x123u, false), (0x123u, true) }));
        }

        [TestCase("")]
        [TestCase("1Message")]
        [TestCase("Bad-Name")]
        public void AddMessage_RejectsInvalidDbcIdentifier(string name)
        {
            var definition = new DbcMessageDefinition { Id = 1, Name = name, Dlc = 8, Transmitter = "ECU" };

            Assert.That(() => DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(), definition),
                Throws.ArgumentException.With.Message.Contains("名称"));
        }

        [Test]
        public void AddSignal_RejectsDuplicateOutOfBoundsInvalidFloatAndZeroFactor()
        {
            var source = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition { Id = 1, Name = "M", Dlc = 1, Transmitter = "ECU" });
            var valid = new DbcSignalDefinition
            {
                Name = "S", StartBit = 0, Length = 8, ByteOrder = 1,
                ValueType = DbcValueType.Unsigned, Factor = 1, Maximum = 255, Receivers = new[] { "ECU" },
            };
            var withSignal = DbcDocumentEditor.AddSignal(source, 1, false, valid);

            Assert.That(() => DbcDocumentEditor.AddSignal(withSignal, 1, false, valid),
                Throws.ArgumentException.With.Message.Contains("重复"));
            Assert.That(() => DbcDocumentEditor.AddSignal(source, 1, false, valid with { Name = "Wide", Length = 16 }),
                Throws.ArgumentException.With.Message.Contains("越界"));
            Assert.That(() => DbcDocumentEditor.AddSignal(source, 1, false,
                    valid with { Name = "Float", ValueType = DbcValueType.IEEEFloat, Length = 8 }),
                Throws.ArgumentException.With.Message.Contains("32"));
            Assert.That(() => DbcDocumentEditor.AddSignal(source, 1, false, valid with { Name = "Zero", Factor = 0 }),
                Throws.ArgumentException.With.Message.Contains("Factor"));
        }

        [Test]
        public void AddSignal_RejectsMissingMessageAndUndeclaredReceiver()
        {
            var source = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition { Id = 1, Name = "M", Dlc = 8, Transmitter = "ECU" });
            var signal = new DbcSignalDefinition
            {
                Name = "S", StartBit = 0, Length = 8, ByteOrder = 1,
                ValueType = DbcValueType.Unsigned, Factor = 1, Maximum = 255,
                Receivers = new[] { "MISSING" },
            };

            Assert.That(() => DbcDocumentEditor.AddSignal(source, 2, false, signal),
                Throws.TypeOf<KeyNotFoundException>());
            Assert.That(() => DbcDocumentEditor.AddSignal(source, 1, false, signal),
                Throws.ArgumentException.With.Message.Contains("接收节点"));
        }

        [Test]
        public void AddSignal_RejectsNegativeMuxGroupAndNegativeRange()
        {
            var source = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition { Id = 1, Name = "M", Dlc = 8, Transmitter = "ECU" });
            var selector = ValidSignal("Root") with { StartBit = 0, Length = 4, Multiplexing = "M" };
            var withSelector = DbcDocumentEditor.AddSignal(source, 1, false, selector);

            Assert.That(() => DbcDocumentEditor.AddSignal(withSelector, 1, false,
                    ValidSignal("NegativeGroup") with { StartBit = 8, Multiplexing = "m-1" }),
                Throws.ArgumentException.With.Message.Contains("非负"));
            Assert.That(() => DbcDocumentEditor.AddSignal(withSelector, 1, false,
                    ValidSignal("NegativeRange") with
                    {
                        StartBit = 16,
                        Multiplexing = "m0",
                        MultiplexRanges = new[]
                        {
                            new SignalMultiplexRange("Root", new[] { new MultiplexRange(-1, 0) }),
                        },
                    }),
                Throws.ArgumentException.With.Message.Contains("非负"));
        }

        [Test]
        public void AddSignal_AcceptsNestedMuxAndRejectsRangeReferencingOrdinarySignal()
        {
            var source = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition { Id = 1, Name = "M", Dlc = 8, Transmitter = "ECU" });
            var withRoot = DbcDocumentEditor.AddSignal(source, 1, false,
                ValidSignal("Root") with { StartBit = 0, Length = 4, Multiplexing = "M" });
            var withOrdinary = DbcDocumentEditor.AddSignal(withRoot, 1, false,
                ValidSignal("Ordinary") with { StartBit = 8 });
            var nested = ValidSignal("Nested") with
            {
                StartBit = 16,
                Length = 4,
                Multiplexing = "m0M",
                MultiplexRanges = new[]
                {
                    new SignalMultiplexRange("Root", new[] { new MultiplexRange(0, 0) }),
                },
            };

            Dbc revised = DbcDocumentEditor.AddSignal(withOrdinary, 1, false, nested);
            Assert.That(revised.Messages.Single().Signals.Single(signal => signal.Name == "Nested").Multiplexing,
                Is.EqualTo("m0M"));

            Assert.That(() => DbcDocumentEditor.AddSignal(withOrdinary, 1, false,
                    ValidSignal("UnmarkedRange") with
                    {
                        StartBit = 24,
                        MultiplexRanges = new[]
                        {
                            new SignalMultiplexRange("Root", new[] { new MultiplexRange(0, 0) }),
                        },
                    }),
                Throws.ArgumentException.With.Message.Contains("必须使用 m"));

            Assert.That(() => DbcDocumentEditor.AddSignal(withOrdinary, 1, false,
                    nested with
                    {
                        Name = "BadReference",
                        StartBit = 24,
                        MultiplexRanges = new[]
                        {
                            new SignalMultiplexRange("Ordinary", new[] { new MultiplexRange(0, 0) }),
                        },
                    }),
                Throws.ArgumentException.With.Message.Contains("不是选择器"));
        }

        [Test]
        public void DbcGenerator_PreservesNestedMultiplexorMarker()
        {
            var source = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
                new DbcMessageDefinition { Id = 1, Name = "M", Dlc = 8, Transmitter = "ECU" });
            var withRoot = DbcDocumentEditor.AddSignal(source, 1, false,
                ValidSignal("Root") with { StartBit = 0, Length = 4, Multiplexing = "M" });
            var withNested = DbcDocumentEditor.AddSignal(withRoot, 1, false,
                ValidSignal("Nested") with
                {
                    StartBit = 8,
                    Length = 4,
                    Multiplexing = "m0M",
                    MultiplexRanges = new[]
                    {
                        new SignalMultiplexRange("Root", new[] { new MultiplexRange(0, 0) }),
                    },
                });
            using var writer = new StringWriter();

            DbcGenerator.WriteToWriter(withNested, writer);

            Assert.That(writer.ToString(), Does.Contain("SG_ Nested m0M :"));
        }

        private static DbcSignalDefinition ValidSignal(string name) => new()
        {
            Name = name,
            StartBit = 0,
            Length = 8,
            ByteOrder = 1,
            ValueType = DbcValueType.Unsigned,
            Factor = 1,
            Minimum = 0,
            Maximum = 255,
            Receivers = new[] { "ECU" },
        };
    }
}
