using EasyDbc.Models;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    /// <summary>第三档对比：值表 / 注释 / 多路复用 / 信号组。</summary>
    public class ThirdTierTests
    {
        // 只让一个信号 S 在两版间按 setBase/setRev 变化，返回它的 SignalDiff
        private static SignalDiff DiffOneSignal(Action<Signal> setBase, Action<Signal> setRev)
        {
            var bs = Sig("S"); setBase(bs);
            var rs = Sig("S"); setRev(rs);
            var diff = DbcComparer.Compare(
                MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", dlc: 8, signals: new[] { bs }) }),
                MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", dlc: 8, signals: new[] { rs }) }));
            return diff.MessageDiffs.SelectMany(m => m.SignalDiffs).Single(s => s.SignalName == "S");
        }

        [Test]
        public void ValueTable_AddedEnum_IsCompatible()
        {
            var sd = DiffOneSignal(
                b => b.ValueTableMap = new Dictionary<int, string> { { 0, "OFF" }, { 1, "ON" } },
                r => r.ValueTableMap = new Dictionary<int, string> { { 0, "OFF" }, { 1, "ON" }, { 2, "ERR" } });
            var fc = sd.FieldChanges.Single(c => c.Field == "值表");
            Assert.That(fc.Breaking, Is.False);
            Assert.That(fc.NewValue, Does.Contain("2=ERR"));
        }

        [Test]
        public void ValueTable_RemovedEnum_IsBreaking()
        {
            var sd = DiffOneSignal(
                b => b.ValueTableMap = new Dictionary<int, string> { { 0, "OFF" }, { 1, "ON" } },
                r => r.ValueTableMap = new Dictionary<int, string> { { 0, "OFF" } });
            Assert.That(sd.FieldChanges.Single(c => c.Field == "值表").Breaking, Is.True);
        }

        [Test]
        public void ValueTable_DelimiterCollision_DoesNotHideStructuralChange()
        {
            var sd = DiffOneSignal(
                b => b.ValueTableMap = new Dictionary<int, string> { [1] = "A; 2=B" },
                r => r.ValueTableMap = new Dictionary<int, string> { [1] = "A", [2] = "B" });

            Assert.That(sd.FieldChanges.Single(c => c.Field == "值表").Breaking, Is.True);
        }

        [Test]
        public void Comment_Change_Detected_NonBreaking()
        {
            var sd = DiffOneSignal(b => b.Comment = "旧注释", r => r.Comment = "新注释");
            var fc = sd.FieldChanges.Single(c => c.Field == "注释");
            Assert.That(fc.OldValue, Is.EqualTo("旧注释"));
            Assert.That(fc.NewValue, Is.EqualTo("新注释"));
            Assert.That(fc.Breaking, Is.False);
        }

        [Test]
        public void CorruptedComment_ShownAsMark_NotGarbage()
        {
            // 旧注释正常、新注释损坏 → 显示为损坏标记
            var sd = DiffOneSignal(b => b.Comment = "正常", r => r.Comment = "坏�了");
            var fc = sd.FieldChanges.Single(c => c.Field == "注释");
            Assert.That(fc.NewValue, Is.EqualTo(DiffFormat.CorruptedCommentMark));
        }

        [Test]
        public void Multiplexing_Change_IsBreaking()
        {
            var sd = DiffOneSignal(b => b.Multiplexing = "m0", r => r.Multiplexing = "m1");
            Assert.That(sd.FieldChanges.Single(c => c.Field == "多路复用").Breaking, Is.True);
        }

        [Test]
        public void MultiplexRanges_Change_IsBreaking()
        {
            var sd = DiffOneSignal(
                b =>
                {
                    b.Multiplexing = "m0";
                    b.MultiplexRanges.Add(new SignalMultiplexRange("Mux", new[] { new MultiplexRange(0, 3) }));
                },
                r =>
                {
                    r.Multiplexing = "m0";
                    r.MultiplexRanges.Add(new SignalMultiplexRange("Mux", new[] { new MultiplexRange(4, 7) }));
                });

            var change = sd.FieldChanges.Single(c => c.Field == "多路复用范围");
            Assert.That(change.Breaking, Is.True);
            Assert.That(change.OldValue, Is.EqualTo("Mux:0-3"));
            Assert.That(change.NewValue, Is.EqualTo("Mux:4-7"));
        }

        [Test]
        public void MultiplexRanges_SplitAndMergedEquivalentRanges_AreNotDifferent()
        {
            var bs = Sig("S");
            bs.Multiplexing = "m0";
            bs.MultiplexRanges.Add(new SignalMultiplexRange("Mux", new[] { new MultiplexRange(0, 1) }));
            bs.MultiplexRanges.Add(new SignalMultiplexRange("Mux", new[] { new MultiplexRange(2, 3) }));
            var rs = Sig("S");
            rs.Multiplexing = "m0";
            rs.MultiplexRanges.Add(new SignalMultiplexRange("Mux", new[] { new MultiplexRange(0, 3) }));

            var diff = DbcComparer.Compare(
                MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", signals: new[] { bs }) }),
                MakeDbc(new[] { Node("ECU") }, new[] { Msg(1, "M", signals: new[] { rs }) }));

            Assert.That(diff.Summary.HasAnyChange, Is.False);
        }

        [Test]
        public void SignalGroup_Change_Detected()
        {
            var bm = Msg(1, "M", dlc: 8, signals: new[] { Sig("S") });
            var rm = Msg(1, "M", dlc: 8, signals: new[] { Sig("S") });
            rm.SignalGroups.Add(new SignalGroup("grp", 1, new[] { "S" }));

            var diff = DbcComparer.Compare(
                MakeDbc(new[] { Node("ECU") }, new[] { bm }),
                MakeDbc(new[] { Node("ECU") }, new[] { rm }));
            var md = diff.MessageDiffs.Single(m => m.Name == "M");
            Assert.That(md.FieldChanges.Any(c => c.Field == "信号组"), Is.True);
        }

        [Test]
        public void SignalGroup_RepetitionsOnlyChange_IsDetected()
        {
            var bm = Msg(1, "M", dlc: 8, signals: new[] { Sig("S") });
            bm.SignalGroups.Add(new SignalGroup("grp", 1, new[] { "S" }));
            var rm = Msg(1, "M", dlc: 8, signals: new[] { Sig("S") });
            rm.SignalGroups.Add(new SignalGroup("grp", 2, new[] { "S" }));

            DbcDiff diff = DbcComparer.Compare(
                MakeDbc(new[] { Node("ECU") }, new[] { bm }),
                MakeDbc(new[] { Node("ECU") }, new[] { rm }));

            FieldChange change = diff.MessageDiffs.Single().FieldChanges
                .Single(item => item.Field == "信号组");
            Assert.Multiple(() =>
            {
                Assert.That(change.OldValue, Does.Contain("x1"));
                Assert.That(change.NewValue, Does.Contain("x2"));
                Assert.That(diff.Summary.HasAnyChange, Is.True);
            });
        }
    }
}
