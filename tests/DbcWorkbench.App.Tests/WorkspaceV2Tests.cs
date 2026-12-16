using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Editing;
using EasyDbc.Models;

namespace DbcWorkbench.App.Test;

public sealed class WorkspaceV2Tests
{
    [Test]
    public void UndoRedo_RestoresMessageSignalAndNodeEditsCleanly()
    {
        var workspace = new StudioWorkspace();
        Assert.Multiple(() =>
        {
            Assert.That(workspace.CanUndo, Is.False);
            Assert.That(workspace.CanRedo, Is.False);
        });

        workspace.AddNode("VCU", "Vehicle Control");
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x100,
            Name = "Status",
            Dlc = 8,
            Transmitter = "VCU",
            CycleTimeMs = 20,
        });
        workspace.AddSignal(new DbcSignalDefinition
        {
            Name = "Speed",
            StartBit = 0,
            Length = 16,
            Factor = 0.01,
            Maximum = 300,
            Unit = "km/h",
            Receivers = new[] { "VCU" },
            ValueTable = new Dictionary<int, string> { [0] = "Stopped" },
        });
        workspace.DuplicateSignal("Speed");

        Assert.That(workspace.SelectedMessage!.Signals.Count, Is.EqualTo(2));
        Assert.That(workspace.CanUndo, Is.True);

        Assert.That(workspace.Undo(), Is.True);
        Assert.That(workspace.SelectedMessage!.Signals.Count, Is.EqualTo(1));
        Assert.That(workspace.CanRedo, Is.True);

        Assert.That(workspace.Redo(), Is.True);
        Assert.That(workspace.SelectedMessage!.Signals.Count, Is.EqualTo(2));
    }

    [Test]
    public void Save_PreservesCycleTimeFrameFormatStartValueAndValueTable()
    {
        var workspace = new StudioWorkspace();
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x200,
            Name = "FdMsg",
            Dlc = 16,
            Transmitter = "ECU",
            CycleTimeMs = 50,
            FrameFormat = "StandardCAN_FD",
        });
        workspace.AddSignal(new DbcSignalDefinition
        {
            Name = "Mode",
            StartBit = 0,
            Length = 4,
            Factor = 1,
            Maximum = 15,
            Receivers = new[] { "ECU" },
            StartValueRaw = 1,
            ValueTable = new Dictionary<int, string> { [0] = "Off", [1] = "On" },
        });

        string dir = Path.Combine(Path.GetTempPath(), $"dbc-ws-v2-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "saved_v2.dbc");
        try
        {
            SaveOutcome outcome = workspace.Save(path);
            Assert.That(outcome.ErrorCount, Is.EqualTo(0));

            var reopened = StudioWorkspace.LoadDocument(path);
            Message msg = reopened.Messages.Single();
            Signal sig = msg.Signals.Single();
            Assert.Multiple(() =>
            {
                Assert.That(DbcPropertyHelper.TryGetCycleTimeMs(msg, out int cycle) && cycle == 50, Is.True);
                Assert.That(DbcPropertyHelper.TryGetFrameFormat(msg, out string fmt) && fmt == "StandardCAN_FD", Is.True);
                Assert.That(DbcPropertyHelper.TryGetStartValueRaw(sig, out double startRaw) && Math.Abs(startRaw - 1) < 1e-6, Is.True);
                Assert.That(sig.ValueTableMap[1], Is.EqualTo("On"));
            });
        }
        finally
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
    }
}
