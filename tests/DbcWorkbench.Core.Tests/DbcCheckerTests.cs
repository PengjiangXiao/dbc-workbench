using DbcWorkbench.Core.Checks;
using EasyDbc.Models;
using EasyDbc.Parsers;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class DbcCheckerTests
    {
        private static int CountCat(CheckReport r, string category) =>
            r.Issues.Count(i => i.Category == category);

        [Test]
        public void DetectsDuplicateMessageId()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(100, "A", dlc: 8),
                Msg(100, "B", dlc: 8),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "重复"), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void StandardAndExtendedFramesWithSameNumericId_AreNotDuplicates()
        {
            var standard = Msg(0x123, "Standard", dlc: 8);
            var extended = Msg(0x123, "Extended", dlc: 8);
            extended.IsExtID = true;
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { standard, extended });

            Assert.That(CountCat(DbcChecker.Check(dbc), "重复"), Is.Zero);
        }

        [Test]
        public void DetectsBitOverlap()
        {
            // 两个 Intel 信号：0..7 与 4..11 重叠
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(200, "M", dlc: 8, signals: new[]
                {
                    Sig("X", startBit: 0, length: 8),
                    Sig("Y", startBit: 4, length: 8),
                }),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "位重叠"), Is.EqualTo(1));
        }

        [Test]
        public void DetectsOverlapBetweenAlwaysActiveAndMultiplexedSignal()
        {
            var always = Sig("Always", startBit: 8, length: 8);
            var branch = Sig("Branch", startBit: 8, length: 8);
            branch.Multiplexing = "m0";
            var selector = Sig("Mux", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(201, "MuxMessage", signals: new[] { selector, always, branch }),
            });

            Assert.That(CountCat(DbcChecker.Check(dbc), "位重叠"), Is.EqualTo(1));
        }

        [Test]
        public void DetectsOverlapWithinSameMultiplexedBranch()
        {
            var first = Sig("First", startBit: 8, length: 8);
            first.Multiplexing = "m0";
            var second = Sig("Second", startBit: 12, length: 8);
            second.Multiplexing = "m0";
            var selector = Sig("Mux", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(202, "MuxMessage", signals: new[] { selector, first, second }),
            });

            Assert.That(CountCat(DbcChecker.Check(dbc), "位重叠"), Is.EqualTo(1));
        }

        [Test]
        public void AllowsOverlapBetweenMutuallyExclusiveMultiplexedBranches()
        {
            var branch0 = Sig("Branch0", startBit: 8, length: 8);
            branch0.Multiplexing = "m0";
            var branch1 = Sig("Branch1", startBit: 8, length: 8);
            branch1.Multiplexing = "m1";
            var selector = Sig("Mux", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(203, "MuxMessage", signals: new[] { selector, branch0, branch1 }),
            });

            Assert.That(CountCat(DbcChecker.Check(dbc), "位重叠"), Is.EqualTo(0));
        }

        [Test]
        public void ExtendedNestedMultiplexing_DoesNotReportMutuallyExclusiveOverlap()
        {
            string path = Path.Combine(
                TestContext.CurrentContext.TestDirectory, "Fixtures", "ext_multiplexed.dbc");
            var dbc = Parser.ParseFromPath(path);

            Assert.That(CountCat(DbcChecker.Check(dbc), "位重叠"), Is.EqualTo(0));
        }

        [Test]
        public void DetectsInvalidMultiplexingMetadata()
        {
            var ordinary = Sig("Ordinary", startBit: 0, length: 4);
            var invalidMarker = Sig("InvalidMarker", startBit: 8, length: 8);
            invalidMarker.Multiplexing = "m-1";
            var invalidReference = Sig("InvalidReference", startBit: 16, length: 8);
            invalidReference.Multiplexing = "m0";
            invalidReference.MultiplexRanges.Add(new SignalMultiplexRange(
                "Ordinary", new[] { new MultiplexRange(-1, 0) }));
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(204, "InvalidMux", signals: new[] { ordinary, invalidMarker, invalidReference }),
            });

            CheckReport report = DbcChecker.Check(dbc);

            Assert.That(report.Issues.Count(issue => issue.Category == "多路复用"),
                Is.GreaterThanOrEqualTo(2));
            Assert.That(report.Issues.Any(issue => issue.Detail.Contains("非负")), Is.True);
            Assert.That(report.Issues.Any(issue => issue.Detail.Contains("不是选择器")), Is.True);
        }

        [Test]
        public void DetectsIncompleteOrCyclicMultiplexingGraph()
        {
            var missingRoot = Sig("MissingRoot", startBit: 0, length: 4);
            missingRoot.Multiplexing = "m0";

            var rootA = Sig("RootA", startBit: 0, length: 4);
            rootA.Multiplexing = "M";
            var rootB = Sig("RootB", startBit: 4, length: 4);
            rootB.Multiplexing = "M";

            var selector = Sig("Selector", startBit: 0, length: 4);
            selector.Multiplexing = "M";
            var unmarkedRange = Sig("UnmarkedRange", startBit: 8, length: 8);
            unmarkedRange.MultiplexRanges.Add(new SignalMultiplexRange(
                "Selector", new[] { new MultiplexRange(0, 0) }));

            var cycleA = Sig("CycleA", startBit: 0, length: 4);
            cycleA.Multiplexing = "m0M";
            cycleA.MultiplexRanges.Add(new SignalMultiplexRange(
                "CycleB", new[] { new MultiplexRange(0, 0) }));
            var cycleB = Sig("CycleB", startBit: 4, length: 4);
            cycleB.Multiplexing = "m0M";
            cycleB.MultiplexRanges.Add(new SignalMultiplexRange(
                "CycleA", new[] { new MultiplexRange(0, 0) }));

            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(205, "MissingRootMessage", signals: new[] { missingRoot }),
                Msg(206, "MultipleRootsMessage", signals: new[] { rootA, rootB }),
                Msg(207, "UnmarkedRangeMessage", signals: new[] { selector, unmarkedRange }),
                Msg(208, "CyclicMessage", signals: new[] { cycleA, cycleB }),
            });

            CheckReport report = DbcChecker.Check(dbc);
            string[] details = report.Issues
                .Where(issue => issue.Category == "多路复用")
                .Select(issue => issue.Detail)
                .ToArray();

            Assert.Multiple(() =>
            {
                Assert.That(details.Any(detail => detail.Contains("根选择器")), Is.True);
                Assert.That(details.Any(detail => detail.Contains("多个根")), Is.True);
                Assert.That(details.Any(detail => detail.Contains("必须使用 m")), Is.True);
                Assert.That(details.Any(detail => detail.Contains("循环")), Is.True);
            });
        }

        [Test]
        public void DetectsOutOfBounds()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(300, "M", dlc: 1, signals: new[] { Sig("Z", startBit: 0, length: 16) }),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "越界"), Is.EqualTo(1));
        }

        [Test]
        public void DetectsDanglingReceiver()
        {
            // 接收节点 ECU 不在 Nodes（只声明了 OTHER）
            var dbc = MakeDbc(new[] { Node("OTHER") }, new[]
            {
                Msg(400, "M", dlc: 8, transmitter: "OTHER", signals: new[] { Sig("S") }),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "悬空节点"), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void DetectsDanglingAdditionalTransmitter()
        {
            var message = Msg(401, "M", transmitter: "ECU", signals: new[] { MakeRecvSig("S", 0, 8, "ECU") });
            message.AdditionalTransmitters = new[] { "MISSING" };
            var dbc = MakeDbc(new[] { Node("ECU") }, new[] { message });

            var issue = DbcChecker.Check(dbc).Issues.Single(i => i.Category == "悬空节点");
            Assert.That(issue.Detail, Does.Contain("MISSING"));
        }

        [Test]
        public void DetectsCorruptedCommentsOnNodeMessageAndSignal()
        {
            var node = Node("ECU");
            node.Comment = "坏�节点";
            var signal = MakeRecvSig("S", 0, 8, "ECU");
            signal.Comment = "坏�信号";
            var message = Msg(402, "M", transmitter: "ECU", signals: new[] { signal });
            message.Comment = "坏�报文";
            var dbc = MakeDbc(new[] { node }, new[] { message });

            Assert.That(CountCat(DbcChecker.Check(dbc), "注释损坏"), Is.EqualTo(3));
        }

        [Test]
        public void DetectsFactorZero()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(500, "M", dlc: 8, signals: new[] { Sig("S", factor: 0) }),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "可疑值"), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void UnsignedWithNegativeOffset_IsNotFlagged()
        {
            // 温度信号 unsigned + Offset=-40，物理最小值 -40 是正常的，不该报可疑
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(600, "M", dlc: 8, signals: new[]
                {
                    Sig("Temp", startBit: 0, length: 8, factor: 1, offset: -40, min: -40, max: 215),
                }),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "可疑值"), Is.EqualTo(0));
        }

        [Test]
        public void SkipsSignalContainer_NoFalseBoundsError()
        {
            // VECTOR__INDEPENDENT_SIG_MSG / DLC=0 容器里的信号不该报越界
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(0xC0000000, "VECTOR__INDEPENDENT_SIG_MSG", dlc: 0, transmitter: "Vector__XXX",
                    signals: new[] { Sig("Indep", startBit: 0, length: 16) }),
            });
            Assert.That(CountCat(DbcChecker.Check(dbc), "越界"), Is.EqualTo(0));
        }

        [Test]
        public void CleanMessage_HasNoIssues()
        {
            var dbc = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(700, "M", dlc: 8, transmitter: "ECU", signals: new[]
                {
                    MakeRecvSig("A", 0, 8, "ECU"),
                    MakeRecvSig("B", 8, 8, "ECU"),
                }),
            });
            var report = DbcChecker.Check(dbc);
            Assert.That(report.Issues, Is.Empty);
        }

        // Sig 的 Receiver 默认是 {"ECU"}；这里显式构造以匹配 Nodes，避免悬空噪音
        private static Signal MakeRecvSig(string name, ushort start, ushort len, string recv)
        {
            var s = Sig(name, startBit: start, length: len);
            s.Receiver = new[] { recv };
            return s;
        }
    }
}
