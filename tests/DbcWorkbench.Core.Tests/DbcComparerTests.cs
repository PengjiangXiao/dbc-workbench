using EasyDbc.Models;
using EasyDbc.Helpers;
using static DbcWorkbench.Core.Test.DbcTestData;

namespace DbcWorkbench.Core.Test
{
    public class DbcComparerTests
    {
        // 构造一对覆盖 增/删/改/重命名 全场景的 baseline / revised
        private static (Dbc baseline, Dbc revised) BuildScenario()
        {
            // ---- baseline ----
            var baseNodes = new[] { Node("A"), Node("B") };
            var baseMessages = new List<Message>
            {
                Msg(100, "MsgKeep", dlc: 8),                                  // 两版相同 → 应被过滤
                Msg(200, "MsgDlc", dlc: 6),                                   // DLC 变更(破坏)
                Msg(300, "MsgRemoved", dlc: 8),                               // 删除(破坏)
                Msg(0x1F4, "MsgRename", dlc: 8),                             // 同名不同ID → 疑似重命名
                Msg(600, "MsgSig", dlc: 8,
                    signals: new[]
                    {
                        Sig("SigKeep"),
                        Sig("SigRemoved"),
                        Sig("SigFactor", factor: 1),
                        Sig("SigUnit", unit: "V"),
                    }),
            };

            // ---- revised ----
            var revNodes = new[] { Node("B"), Node("C") };
            var revMessages = new List<Message>
            {
                Msg(100, "MsgKeep", dlc: 8),                                  // 相同
                Msg(200, "MsgDlc", dlc: 8),                                   // DLC 6→8
                Msg(400, "MsgAdded", dlc: 8),                                 // 新增
                Msg(0x1F5, "MsgRename", dlc: 8),                             // ID 0x1F4→0x1F5，同名
                Msg(600, "MsgSig", dlc: 8,
                    signals: new[]
                    {
                        Sig("SigKeep"),
                        Sig("SigAdded"),
                        Sig("SigFactor", factor: 2),   // Factor 1→2 (破坏)
                        Sig("SigUnit", unit: "mV"),    // 单位 V→mV (非破坏)
                    }),
            };

            return (MakeDbc(baseNodes, baseMessages), MakeDbc(revNodes, revMessages));
        }

        [Test]
        public void Nodes_AddedAndRemoved_AreDetected()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            Assert.That(diff.Summary.NodesAdded, Is.EqualTo(1));    // C
            Assert.That(diff.Summary.NodesRemoved, Is.EqualTo(1));  // A
            Assert.That(diff.NodeDiffs.Any(n => n.Kind == ChangeKind.Added && n.Name == "C"));
            Assert.That(diff.NodeDiffs.Any(n => n.Kind == ChangeKind.Removed && n.Name == "A"));
        }

        [Test]
        public void Messages_Add_Remove_Modify_Rename_AreClassified()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            Assert.That(diff.Summary.MessagesAdded, Is.EqualTo(1), "MsgAdded");
            Assert.That(diff.Summary.MessagesRemoved, Is.EqualTo(1), "MsgRemoved");
            Assert.That(diff.Summary.MessagesRenamed, Is.EqualTo(1), "MsgRename");
            Assert.That(diff.Summary.MessagesModified, Is.EqualTo(2), "MsgDlc + MsgSig");

            // MsgKeep 零变更应被过滤
            Assert.That(diff.MessageDiffs.Any(m => m.Name == "MsgKeep"), Is.False);
        }

        [Test]
        public void RenamedMessage_RecordsIdChangeAsBreaking()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            var rename = diff.MessageDiffs.Single(m => m.Kind == ChangeKind.Renamed);
            Assert.That(rename.BaseId, Is.EqualTo(0x1F4u));
            Assert.That(rename.RevId, Is.EqualTo(0x1F5u));
            Assert.That(rename.FieldChanges.Any(c => c.Field == "报文ID" && c.Breaking));
        }

        [Test]
        public void DlcChange_IsBreaking()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            var msg = diff.MessageDiffs.Single(m => m.Name == "MsgDlc");
            var dlcChange = msg.FieldChanges.Single(c => c.Field == "数据长度DLC");
            Assert.That(dlcChange.OldValue, Is.EqualTo("6"));
            Assert.That(dlcChange.NewValue, Is.EqualTo("8"));
            Assert.That(dlcChange.Breaking, Is.True);
        }

        [Test]
        public void StandardAndExtendedFramesWithSameNumericId_AreComparedIndependently()
        {
            var baseStandard = Msg(0x123, "Standard", dlc: 8);
            var baseExtended = Msg(0x123, "Extended", dlc: 8);
            baseExtended.IsExtID = true;
            var revisedStandard = Msg(0x123, "Standard", dlc: 8);
            var revisedExtended = Msg(0x123, "Extended", dlc: 6);
            revisedExtended.IsExtID = true;
            var baseline = MakeDbc(new[] { Node("ECU") }, new[] { baseStandard, baseExtended });
            var revised = MakeDbc(new[] { Node("ECU") }, new[] { revisedStandard, revisedExtended });

            DbcDiff diff = DbcComparer.Compare(baseline, revised);

            MessageDiff change = diff.MessageDiffs.Single();
            Assert.Multiple(() =>
            {
                Assert.That(change.Name, Is.EqualTo("Extended"));
                Assert.That(change.FieldChanges.Single(item => item.Field == "数据长度DLC").NewValue,
                    Is.EqualTo("6"));
                Assert.That(diff.Summary.MessagesModified, Is.EqualTo(1));
            });
        }

        [Test]
        public void Signals_Add_Remove_Modify_AreClassified()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            Assert.That(diff.Summary.SignalsAdded, Is.EqualTo(1), "SigAdded");
            Assert.That(diff.Summary.SignalsRemoved, Is.EqualTo(1), "SigRemoved");
            Assert.That(diff.Summary.SignalsModified, Is.EqualTo(2), "SigFactor + SigUnit");

            var msgSig = diff.MessageDiffs.Single(m => m.Name == "MsgSig");
            Assert.That(msgSig.SignalDiffs.Any(s => s.Kind == ChangeKind.Added && s.SignalName == "SigAdded"));
            Assert.That(msgSig.SignalDiffs.Any(s => s.Kind == ChangeKind.Removed && s.SignalName == "SigRemoved"));
        }

        [Test]
        public void AddedMessage_CarriesFullSignalSnapshot()
        {
            // 新增报文（带 2 个信号）应携带完整定义快照，供下游开发
            var baseline = MakeDbc(new[] { Node("A") }, System.Array.Empty<Message>());
            var revised = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(0x123, "NewMsg", dlc: 8, signals: new[]
                {
                    Sig("SigA", startBit: 0, length: 8, factor: 0.1, offset: -40, unit: "℃"),
                    Sig("SigB", startBit: 8, length: 16),
                }),
            });

            var diff = DbcComparer.Compare(baseline, revised);
            var added = diff.MessageDiffs.Single(m => m.Kind == ChangeKind.Added);

            Assert.That(added.Snapshot, Is.Not.Null);
            Assert.That(added.Snapshot!.Id, Is.EqualTo(0x123u));
            Assert.That(added.Snapshot.Dlc, Is.EqualTo((ushort)8));
            Assert.That(added.Snapshot.Signals.Count, Is.EqualTo(2));

            var sigA = added.Snapshot.Signals.Single(s => s.Name == "SigA");
            Assert.That(sigA.Length, Is.EqualTo((ushort)8));
            Assert.That(sigA.Factor, Is.EqualTo(0.1));
            Assert.That(sigA.Offset, Is.EqualTo(-40));
            Assert.That(sigA.Unit, Is.EqualTo("℃"));
        }

        [Test]
        public void AddedSignalInExistingMessage_CarriesSnapshot()
        {
            var baseline = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(0x200, "M", dlc: 8, signals: new[] { Sig("Keep") }),
            });
            var revised = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(0x200, "M", dlc: 8, signals: new[] { Sig("Keep"), Sig("Fresh", startBit: 8, length: 4) }),
            });

            var diff = DbcComparer.Compare(baseline, revised);
            var msg = diff.MessageDiffs.Single(m => m.Name == "M");
            var fresh = msg.SignalDiffs.Single(s => s.Kind == ChangeKind.Added && s.SignalName == "Fresh");

            Assert.That(fresh.Snapshot, Is.Not.Null);
            Assert.That(fresh.Snapshot!.StartBit, Is.EqualTo((ushort)8));
            Assert.That(fresh.Snapshot.Length, Is.EqualTo((ushort)4));
        }

        [Test]
        public void FactorChange_IsBreaking_UnitChange_IsNot()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            var msgSig = diff.MessageDiffs.Single(m => m.Name == "MsgSig");

            var factor = msgSig.SignalDiffs.Single(s => s.SignalName == "SigFactor");
            Assert.That(factor.FieldChanges.Single(c => c.Field == "Factor").Breaking, Is.True);

            var unit = msgSig.SignalDiffs.Single(s => s.SignalName == "SigUnit");
            Assert.That(unit.FieldChanges.Single(c => c.Field == "单位").Breaking, Is.False);
        }

        [Test]
        public void SubMicroFactorChange_IsDetectedAsBreaking()
        {
            var baseline = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", signals: new[] { Sig("S", factor: 0.0000001) }),
            });
            var revised = MakeDbc(new[] { Node("ECU") }, new[]
            {
                Msg(1, "M", signals: new[] { Sig("S", factor: 0.0000002) }),
            });

            var diff = DbcComparer.Compare(baseline, revised);
            var change = diff.MessageDiffs.Single()
                .SignalDiffs.Single()
                .FieldChanges.Single(c => c.Field == "Factor");

            Assert.That(change.Breaking, Is.True);
            Assert.That(change.OldValue, Is.EqualTo("1E-07"));
            Assert.That(change.NewValue, Is.EqualTo("2E-07"));
        }

        [Test]
        public void BreakingChangeCount_IsAccurate()
        {
            var (baseline, revised) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, revised);

            // 破坏性来源：MsgDlc(DLC)=1, MsgRemoved(删)=1, MsgRename(ID)=1,
            //             SigRemoved(删)=1, SigFactor(Factor)=1  → 共 5
            Assert.That(diff.Summary.BreakingChanges, Is.EqualTo(5));
        }

        [Test]
        public void IdenticalDbc_HasNoChange()
        {
            var (baseline, _) = BuildScenario();
            var (baseline2, _) = BuildScenario();
            var diff = DbcComparer.Compare(baseline, baseline2);

            Assert.That(diff.Summary.HasAnyChange, Is.False);
            Assert.That(diff.Summary.BreakingChanges, Is.EqualTo(0));
        }

        [Test]
        public void AddedAndRemovedMessages_IncludeContainedSignalsInSummary()
        {
            var baseline = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(1, "Removed", signals: new[] { Sig("R1"), Sig("R2", startBit: 8) }),
            });
            var revised = MakeDbc(new[] { Node("A") }, new[]
            {
                Msg(2, "Added", signals: new[] { Sig("A1") }),
            });

            var summary = DbcComparer.Compare(baseline, revised).Summary;

            Assert.That(summary.SignalsAdded, Is.EqualTo(1));
            Assert.That(summary.SignalsRemoved, Is.EqualTo(2));
        }

        [Test]
        public void CycleTime_FloatTyped_DoesNotThrow()
        {
            // 复现库 CycleTime() 扩展的空引用 bug：GenMsgCycleTime 定义为 FLOAT 时。
            // 我们的 DbcComparer 自读周期，应安全不崩。
            var def = new CustomPropertyDefinition(null!)
            {
                Name = "GenMsgCycleTime",
                DataType = CustomPropertyDataType.Float,
            };
            // 直接填 FloatCustomProperty、IntegerCustomProperty 留空 —— 精确复现真实 DBC 的形态
            var prop = new CustomProperty(def)
            {
                FloatCustomProperty = new CustomPropertyValue<double> { Value = 100 },
            };

            var msgWithCycle = Msg(700, "MsgCycle", dlc: 8);
            msgWithCycle.CustomProperties["GenMsgCycleTime"] = prop;

            var baseline = MakeDbc(new[] { Node("A") }, new[] { msgWithCycle });
            var revised = MakeDbc(new[] { Node("A") }, new[] { Msg(700, "MsgCycle", dlc: 8) });

            // 不抛异常即通过；周期 100→"" 记为一条非破坏变更
            Assert.DoesNotThrow(() => DbcComparer.Compare(baseline, revised));
        }

        [Test]
        public void CoreCycleTimeExtension_ReadsFloatTypedProperty()
        {
            var def = new CustomPropertyDefinition(null!)
            {
                Name = "GenMsgCycleTime",
                DataType = CustomPropertyDataType.Float,
            };
            var prop = new CustomProperty(def)
            {
                FloatCustomProperty = new CustomPropertyValue<double> { Value = 100 },
            };
            var message = Msg(701, "MsgCycle", dlc: 8);
            message.CustomProperties["GenMsgCycleTime"] = prop;

            var success = message.CycleTime(out var cycleTime);

            Assert.That(success, Is.True);
            Assert.That(cycleTime, Is.EqualTo(100));
        }
    }
}
