using DbcWorkbench.Core.Editing;
using DbcWorkbench.App.Services;
using EasyDbc.Generators;

namespace DbcWorkbench.App.Test;

public sealed class StudioToolServiceTests
{
    private readonly List<string> _temporaryFiles = new();

    [TearDown]
    public void TearDown()
    {
        foreach (string path in _temporaryFiles)
            if (File.Exists(path)) File.Delete(path);
    }

    [Test]
    public void ExistingTools_UseSharedLibraryServices()
    {
        string baseline = WriteDbc("baseline.dbc", includeSignal: false);
        string revised = WriteDbc("revised.dbc", includeSignal: true);
        var service = new StudioToolService();

        var diff = service.Compare(baseline, revised);
        var check = service.Check(revised);
        string generated = service.GenerateC(revised, includePhysical: true);
        string matrix = service.Export(revised, nodeName: null);
        string node = service.Export(revised, nodeName: "ECU");

        Assert.Multiple(() =>
        {
            Assert.That(diff.Summary.SignalsAdded, Is.EqualTo(1));
            Assert.That(check.ErrorCount, Is.Zero);
            Assert.That(generated, Does.Contain("STATUS_ID"));
            Assert.That(matrix, Does.Contain("DBC 矩阵总览"));
            Assert.That(node, Does.Contain("节点视角"));
        });
    }

    private string WriteDbc(string fileName, bool includeSignal)
    {
        var dbc = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
            new DbcMessageDefinition { Id = 0x100, Name = "Status", Dlc = 1, Transmitter = "ECU" });
        if (includeSignal)
        {
            dbc = DbcDocumentEditor.AddSignal(dbc, 0x100, false,
                new DbcSignalDefinition { Name = "Mode", StartBit = 0, Length = 8, Maximum = 255 });
        }

        string path = Path.Combine(TestContext.CurrentContext.WorkDirectory,
            $"{Guid.NewGuid():N}_{fileName}");
        _temporaryFiles.Add(path);
        DbcGenerator.WriteToFile(dbc, path);
        return path;
    }
}
