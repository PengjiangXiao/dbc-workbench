using DbcWorkbench.Core.Decode;
using EasyDbc.Models;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class FrameDecoderTests
    {
        [TestCase("01 A2 FF")]
        [TestCase("0x01, 0xA2, 0xFF")]
        [TestCase("01-A2-FF")]
        [TestCase("01:A2:FF")]
        [TestCase("01A2FF")]
        [TestCase("0x01A2FF")]
        public void ParseHexData_AcceptsCommonFormats(string text)
        {
            Assert.That(FrameDecoder.ParseHexData(text), Is.EqualTo(new byte[] { 0x01, 0xA2, 0xFF }));
        }

        [TestCase("")]
        [TestCase("123")]
        [TestCase("01 GG")]
        [TestCase("0x")]
        public void ParseHexData_RejectsMalformedInput(string text)
        {
            Assert.That(() => FrameDecoder.ParseHexData(text), Throws.ArgumentException);
        }

        [TestCase("123", false, 0x123u)]
        [TestCase("0x7FF", false, 0x7FFu)]
        [TestCase("18DAF110", true, 0x18DAF110u)]
        public void ParseCanId_UsesHexadecimalNotation(string text, bool isExtended, uint expected)
        {
            Assert.That(FrameDecoder.ParseCanId(text, isExtended), Is.EqualTo(expected));
        }

        [Test]
        public void Decode_MatchesFrameFormatAndValidatesDlc()
        {
            var standard = Msg(0x123, "Standard", dlc: 2, isExtId: false, signals: new[] { Sig("S") });
            var extended = Msg(0x123, "Extended", dlc: 2, isExtId: true, signals: new[] { Sig("S") });
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { standard, extended });

            Assert.That(FrameDecoder.Decode(dbc, 0x123, false, "01 02").MessageName, Is.EqualTo("Standard"));
            Assert.That(FrameDecoder.Decode(dbc, 0x123, true, "01 02").MessageName, Is.EqualTo("Extended"));
            Assert.That(() => FrameDecoder.Decode(dbc, 0x123, false, "01"),
                Throws.ArgumentException.With.Message.Contains("DLC=2"));
            Assert.That(() => FrameDecoder.Decode(dbc, 0x456, false, "01 02"),
                Throws.TypeOf<KeyNotFoundException>().With.Message.Contains("0x456"));
        }

        [Test]
        public void Decode_IntelSignedPhysicalAndValueTable()
        {
            var mode = Sig("Mode", startBit: 0, length: 8);
            mode.ValueType = DbcValueType.Unsigned;
            mode.ValueTableMap = new Dictionary<int, string> { [0] = "OFF", [1] = "ON" };
            var temperature = Sig("Temperature", startBit: 8, length: 8, factor: 1, offset: -40, min: -168, max: 87, unit: "degC");
            temperature.ValueType = DbcValueType.Signed;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x100, "Status", dlc: 2, signals: new[] { mode, temperature }),
            });

            var result = FrameDecoder.Decode(dbc, 0x100, false, "01 FF");
            var decodedMode = result.Signals.Single(signal => signal.Name == "Mode");
            var decodedTemperature = result.Signals.Single(signal => signal.Name == "Temperature");

            Assert.Multiple(() =>
            {
                Assert.That(decodedMode.RawText, Is.EqualTo("1"));
                Assert.That(decodedMode.ValueDescription, Is.EqualTo("ON"));
                Assert.That(decodedTemperature.RawText, Is.EqualTo("-1"));
                Assert.That(decodedTemperature.PhysicalValue, Is.EqualTo(-41));
                Assert.That(decodedTemperature.Unit, Is.EqualTo("degC"));
            });
        }

        [Test]
        public void Decode_MotorolaSignalUsesCoreBitLayout()
        {
            var signal = Sig("Big", startBit: 7, length: 16, byteOrder: 0, factor: 1, max: 65535);
            signal.ValueType = DbcValueType.Unsigned;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(0x101, "M", dlc: 2, signals: new[] { signal }) });

            var decoded = FrameDecoder.Decode(dbc, 0x101, false, "12 34").Signals.Single();

            Assert.That(decoded.RawUnsigned, Is.EqualTo(0x1234));
            Assert.That(decoded.PhysicalValue, Is.EqualTo(0x1234));
        }

        [Test]
        public void Decode_IeeeFloatPreservesBitPatternAndPhysicalValue()
        {
            var signal = Sig("FloatValue", startBit: 0, length: 32, factor: 1);
            signal.ValueType = DbcValueType.IEEEFloat;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { Msg(0x102, "FloatMsg", dlc: 4, signals: new[] { signal }) });
            string hex = Convert.ToHexString(BitConverter.GetBytes(3.025f));

            var decoded = FrameDecoder.Decode(dbc, 0x102, false, hex).Signals.Single();

            Assert.That(decoded.RawText, Does.StartWith("0x"));
            Assert.That(decoded.PhysicalValue, Is.EqualTo(3.025).Within(1e-6));
        }

        [Test]
        public void Decode_MultiplexingReturnsOnlyActiveBranch()
        {
            var selector = Sig("Mux", startBit: 0, length: 8);
            selector.ValueType = DbcValueType.Unsigned;
            selector.Multiplexing = "M";
            var branch0 = Sig("Branch0", startBit: 8, length: 8);
            branch0.Multiplexing = "m0";
            var branch1 = Sig("Branch1", startBit: 8, length: 8);
            branch1.Multiplexing = "m1";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x103, "MuxMsg", dlc: 2, signals: new[] { selector, branch0, branch1 }),
            });

            var result = FrameDecoder.Decode(dbc, 0x103, false, "00 12");

            Assert.That(result.Signals.Select(signal => signal.Name), Is.EqualTo(new[] { "Mux", "Branch0" }));
        }

        [Test]
        public void Decode_ExtendedMultiplexRangesRespectParentSelector()
        {
            var root = Sig("Root", startBit: 0, length: 2);
            root.ValueType = DbcValueType.Unsigned;
            root.Multiplexing = "M";
            var nested = Sig("Nested", startBit: 2, length: 2);
            nested.ValueType = DbcValueType.Unsigned;
            nested.Multiplexing = "m0M";
            nested.MultiplexRanges.Add(new SignalMultiplexRange("Root", new[] { new MultiplexRange(0, 0) }));
            var nestedBranch = Sig("NestedBranch", startBit: 8, length: 8);
            nestedBranch.Multiplexing = "m2";
            nestedBranch.MultiplexRanges.Add(new SignalMultiplexRange("Nested", new[] { new MultiplexRange(2, 2) }));
            var otherRootBranch = Sig("OtherRootBranch", startBit: 8, length: 8);
            otherRootBranch.Multiplexing = "m1";
            otherRootBranch.MultiplexRanges.Add(new SignalMultiplexRange("Root", new[] { new MultiplexRange(1, 1) }));
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x104, "NestedMux", dlc: 2, signals: new[] { root, nested, nestedBranch, otherRootBranch }),
            });

            var activeNested = FrameDecoder.Decode(dbc, 0x104, false, "08 5A");
            var activeOther = FrameDecoder.Decode(dbc, 0x104, false, "01 A5");

            Assert.That(activeNested.Signals.Select(signal => signal.Name),
                Is.EqualTo(new[] { "Root", "Nested", "NestedBranch" }));
            Assert.That(activeOther.Signals.Select(signal => signal.Name),
                Is.EqualTo(new[] { "Root", "OtherRootBranch" }));
        }

        [Test]
        public void Decode_RejectsNegativeMultiplexRangeInsteadOfClampingIt()
        {
            var root = Sig("Root", startBit: 0, length: 4);
            root.ValueType = DbcValueType.Unsigned;
            root.Multiplexing = "M";
            var branch = Sig("Branch", startBit: 8, length: 8);
            branch.Multiplexing = "m0";
            branch.MultiplexRanges.Add(new SignalMultiplexRange(
                "Root", new[] { new MultiplexRange(-1, 0) }));
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x105, "InvalidMux", dlc: 2, signals: new[] { root, branch }),
            });

            Assert.That(() => FrameDecoder.Decode(dbc, 0x105, false, "00 12"),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("非负"));
        }

        [Test]
        public void Decode_RejectsClassicBranchWithoutRootSelector()
        {
            var branch = Sig("Branch", startBit: 0, length: 8);
            branch.Multiplexing = "m0";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0x106, "MissingRoot", dlc: 1, signals: new[] { branch }),
            });

            Assert.That(() => FrameDecoder.Decode(dbc, 0x106, false, "00"),
                Throws.TypeOf<InvalidDataException>().With.Message.Contains("根选择器"));
        }
    }
}
