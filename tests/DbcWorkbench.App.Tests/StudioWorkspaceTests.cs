using DbcWorkbench.Core.Editing;
using DbcWorkbench.App.Services;
using EasyDbc.Models;

namespace DbcWorkbench.App.Test;

public sealed class StudioWorkspaceTests
{
    private readonly List<string> _temporaryFiles = new();

    [TearDown]
    public void TearDown()
    {
        foreach (string path in _temporaryFiles)
            if (File.Exists(path)) File.Delete(path);
    }

    [Test]
    public void NewDocument_StartsWithDefaultNodeAndNoMessages()
    {
        var workspace = new StudioWorkspace();

        workspace.NewDocument();

        Assert.Multiple(() =>
        {
            Assert.That(workspace.Document.Nodes.Select(node => node.Name), Is.EqualTo(new[] { "ECU" }));
            Assert.That(workspace.Messages, Is.Empty);
            Assert.That(workspace.SelectedMessage, Is.Null);
            Assert.That(workspace.FilePath, Is.Null);
            Assert.That(workspace.IsDirty, Is.False);
        });
    }

    [Test]
    public void AddMessageAndSignal_SelectsRebuiltMessageAndMaintainsParent()
    {
        var workspace = new StudioWorkspace();
        workspace.NewDocument();

        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x120,
            Name = "VehicleStatus",
            Dlc = 8,
            Transmitter = "ECU",
        });
        workspace.AddSignal(new DbcSignalDefinition
        {
            Name = "VehicleSpeed",
            StartBit = 0,
            Length = 16,
            ByteOrder = 1,
            ValueType = DbcValueType.Unsigned,
            Factor = 0.01,
            Maximum = 655.35,
            Unit = "km/h",
            Receivers = new[] { "ECU" },
        });

        Message selected = workspace.SelectedMessage!;
        Signal signal = selected.Signals.Single();
        Assert.Multiple(() =>
        {
            Assert.That(selected.Name, Is.EqualTo("VehicleStatus"));
            Assert.That(signal.Name, Is.EqualTo("VehicleSpeed"));
            Assert.That(signal.Parent, Is.SameAs(selected));
            Assert.That(workspace.IsDirty, Is.True);
        });
    }

    [Test]
    public void SaveOpenAndDecode_FormsCompleteRoundTrip()
    {
        string path = TemporaryPath("roundtrip.dbc");
        var workspace = BuildVehicleWorkspace();

        SaveOutcome outcome = workspace.Save(path);

        Assert.Multiple(() =>
        {
            Assert.That(outcome.ErrorCount, Is.Zero);
            Assert.That(workspace.IsDirty, Is.False);
            Assert.That(workspace.FilePath, Is.EqualTo(path));
            Assert.That(File.Exists(path), Is.True);
        });

        var reopened = new StudioWorkspace();
        reopened.Open(path);
        var decoded = reopened.Decode("0x120", false, "10 27 00 00 00 00 00 00");

        Assert.Multiple(() =>
        {
            Assert.That(reopened.Messages.Single().Name, Is.EqualTo("VehicleStatus"));
            Assert.That(decoded.Signals.Single().Name, Is.EqualTo("VehicleSpeed"));
            Assert.That(decoded.Signals.Single().PhysicalValue, Is.EqualTo(100.0).Within(1e-9));
        });
    }

    [Test]
    public void Open_RejectsAnyLineLevelParseFailure()
    {
        string path = TemporaryPath("invalid.dbc");
        File.WriteAllText(path, "BO_ broken\n");
        var workspace = new StudioWorkspace();

        Assert.That(() => workspace.Open(path),
            Throws.TypeOf<FormatException>().With.Message.Contains("DBC 解析失败"));
    }

    [Test]
    public void Save_BlocksDocumentsWithDrcErrors()
    {
        string source = TemporaryPath("overlap.dbc");
        string output = TemporaryPath("blocked.dbc");
        File.WriteAllText(source, """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 256 Broken: 1 ECU
             SG_ A : 0|8@1+ (1,0) [0|255] "" ECU
             SG_ B : 0|8@1+ (1,0) [0|255] "" ECU
            """);
        var workspace = new StudioWorkspace();
        workspace.Open(source);

        Assert.That(() => workspace.Save(output),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("DRC Error"));
        Assert.That(File.Exists(output), Is.False);
    }

    [Test]
    public void Save_BlocksUnsupportedEnvironmentVariablesInsteadOfDroppingThem()
    {
        string source = TemporaryPath("environment.dbc");
        string output = TemporaryPath("environment-saved.dbc");
        const string originalOutput = "existing target must remain intact";
        File.WriteAllText(source, """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            EV_ Ambient: 0 [0|100] "degC" 20 1 DUMMY_NODE_VECTOR0 ECU;
            """);
        File.WriteAllText(output, originalOutput);
        var workspace = new StudioWorkspace();
        workspace.Open(source);
        Assert.That(workspace.Document.EnvironmentVariables.Count(), Is.EqualTo(1));

        Assert.That(() => workspace.Save(output),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("无法无损保存"));
        Assert.That(File.ReadAllText(output), Is.EqualTo(originalOutput));
    }

    [Test]
    public void Save_BlocksNodeCommentsInsteadOfDroppingThem()
    {
        string source = TemporaryPath("node-comment.dbc");
        string output = TemporaryPath("node-comment-saved.dbc");
        File.WriteAllText(source, """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            CM_ BU_ ECU "powertrain controller";
            """);
        var workspace = new StudioWorkspace();
        workspace.Open(source);
        Assert.That(workspace.Document.Nodes.Single().Comment, Is.EqualTo("powertrain controller"));

        Assert.That(() => workspace.Save(output),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("节点注释"));
        Assert.That(File.Exists(output), Is.False);
    }

    [Test]
    public void ApplyOpenedDocument_RejectsStaleResultAndKeepsLaterEdit()
    {
        string source = TemporaryPath("opened.dbc");
        File.WriteAllText(source, """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 512 LoadedMessage: 8 ECU
            """);
        var workspace = BuildVehicleWorkspace();
        WorkspaceSnapshot snapshot = workspace.CaptureSnapshot();
        Dbc loaded = StudioWorkspace.LoadDocument(source);

        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x121,
            Name = "LaterEdit",
            Dlc = 8,
            Transmitter = "ECU",
        });

        Assert.That(() => workspace.ApplyOpenedDocument(loaded, source, snapshot.Revision),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("已发生更改"));
        Assert.That(workspace.Messages.Select(message => message.Name),
            Is.EquivalentTo(new[] { "VehicleStatus", "LaterEdit" }));
    }

    [Test]
    public void ApplySavedDocument_RejectsStaleResultAndKeepsLaterEdit()
    {
        string output = TemporaryPath("stale-save.dbc");
        var workspace = BuildVehicleWorkspace();
        WorkspaceSnapshot snapshot = workspace.CaptureSnapshot();
        PreparedSave prepared = StudioWorkspace.SaveDocument(snapshot, output);

        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x121,
            Name = "LaterEdit",
            Dlc = 8,
            Transmitter = "ECU",
        });

        Assert.That(() => workspace.ApplySavedDocument(prepared),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("已发生更改"));
        Assert.Multiple(() =>
        {
            Assert.That(workspace.Messages.Select(message => message.Name),
                Is.EquivalentTo(new[] { "VehicleStatus", "LaterEdit" }));
            Assert.That(workspace.IsDirty, Is.True);
        });
    }

    [Test]
    public void ApplyMaintenanceDocument_CommitsOnlyMatchingRevisionAsDirtyUntitledDocument()
    {
        var workspace = BuildVehicleWorkspace();
        WorkspaceSnapshot snapshot = workspace.CaptureSnapshot();
        Dbc replacement = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
            new DbcMessageDefinition { Id = 0x321, Name = "Imported", Dlc = 8, Transmitter = "ECU" });

        workspace.ApplyMaintenanceDocument(replacement, snapshot.Revision);

        Assert.Multiple(() =>
        {
            Assert.That(workspace.Messages.Select(message => message.Name), Is.EqualTo(new[] { "Imported" }));
            Assert.That(workspace.SelectedMessage?.Name, Is.EqualTo("Imported"));
            Assert.That(workspace.FilePath, Is.Null);
            Assert.That(workspace.IsDirty, Is.True);
            Assert.That(workspace.CaptureSnapshot().Revision, Is.EqualTo(snapshot.Revision + 1));
        });
    }

    [Test]
    public void ApplyMaintenanceDocument_RejectsStaleResultWithoutOverwritingLaterEdit()
    {
        var workspace = BuildVehicleWorkspace();
        WorkspaceSnapshot snapshot = workspace.CaptureSnapshot();
        Dbc replacement = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
            new DbcMessageDefinition { Id = 0x321, Name = "Imported", Dlc = 8, Transmitter = "ECU" });
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x121, Name = "LaterEdit", Dlc = 8, Transmitter = "ECU",
        });

        Assert.That(() => workspace.ApplyMaintenanceDocument(replacement, snapshot.Revision),
            Throws.TypeOf<InvalidOperationException>());
        Assert.That(workspace.Messages.Select(message => message.Name),
            Is.EquivalentTo(new[] { "VehicleStatus", "LaterEdit" }));
    }

    [Test]
    public void SaveOpenDecode_RoundTripsStandardAndExtendedFramesWithSameNumericId()
    {
        string output = TemporaryPath("same-id-frame-formats.dbc");
        var workspace = new StudioWorkspace();
        workspace.NewDocument();
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x123, IsExtended = false, Name = "Standard", Dlc = 1, Transmitter = "ECU",
        });
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x123, IsExtended = true, Name = "Extended", Dlc = 1, Transmitter = "ECU",
        });

        workspace.Save(output);
        var reopened = new StudioWorkspace();
        reopened.Open(output);

        Assert.Multiple(() =>
        {
            Assert.That(reopened.Messages.Select(message => (message.ID, message.IsExtID)),
                Is.EquivalentTo(new[] { (0x123u, false), (0x123u, true) }));
            Assert.That(reopened.Decode("0x123", false, "00").MessageName, Is.EqualTo("Standard"));
            Assert.That(reopened.Decode("0x123", true, "00").MessageName, Is.EqualTo("Extended"));
        });
    }

    [Test]
    public void Save_RoundTripsSignalGroupRepetitions()
    {
        string source = TemporaryPath("signal-group.dbc");
        string output = TemporaryPath("signal-group-saved.dbc");
        File.WriteAllText(source, """
            VERSION ""

            NS_ :

            BS_:

            BU_: ECU

            BO_ 256 Grouped: 1 ECU
             SG_ S : 0|8@1+ (1,0) [0|255] "" ECU

            SIG_GROUP_ 256 Samples 2 : S;
            """);
        var workspace = new StudioWorkspace();
        workspace.Open(source);

        workspace.Save(output);

        var reopened = new StudioWorkspace();
        reopened.Open(output);
        SignalGroup group = reopened.Messages.Single().SignalGroups.Single();
        Assert.Multiple(() =>
        {
            Assert.That(group.Name, Is.EqualTo("Samples"));
            Assert.That(group.Repetitions, Is.EqualTo(2));
            Assert.That(group.SignalNames, Is.EqualTo(new[] { "S" }));
        });
    }

    private StudioWorkspace BuildVehicleWorkspace()
    {
        var workspace = new StudioWorkspace();
        workspace.NewDocument();
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = 0x120,
            Name = "VehicleStatus",
            Dlc = 8,
            Transmitter = "ECU",
        });
        workspace.AddSignal(new DbcSignalDefinition
        {
            Name = "VehicleSpeed",
            StartBit = 0,
            Length = 16,
            ByteOrder = 1,
            ValueType = DbcValueType.Unsigned,
            Factor = 0.01,
            Maximum = 655.35,
            Unit = "km/h",
            Receivers = new[] { "ECU" },
        });
        return workspace;
    }

    private string TemporaryPath(string fileName)
    {
        string path = Path.Combine(TestContext.CurrentContext.WorkDirectory,
            $"{Guid.NewGuid():N}_{fileName}");
        _temporaryFiles.Add(path);
        return path;
    }
}
