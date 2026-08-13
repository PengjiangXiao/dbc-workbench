using DbcWorkbench.Core;
using DbcWorkbench.Core.Editing;
using DbcWorkbench.App.Presentation;

namespace DbcWorkbench.App.Test;

public sealed class DiffDisplayBuilderTests
{
    [Test]
    public void Build_ExpandsAddedSignalIntoAColoredTableRow()
    {
        var baseline = DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
            new DbcMessageDefinition { Id = 0x100, Name = "Status", Dlc = 1, Transmitter = "ECU" });
        var revised = DbcDocumentEditor.AddSignal(baseline, 0x100, false,
            new DbcSignalDefinition { Name = "Mode", StartBit = 0, Length = 8, Maximum = 255 });
        var diff = DbcComparer.Compare(baseline, revised);

        var rows = DiffDisplayBuilder.Build(diff);

        Assert.That(rows, Has.Count.EqualTo(1));
        Assert.Multiple(() =>
        {
            Assert.That(rows[0].Kind, Is.EqualTo(ChangeKind.Added));
            Assert.That(rows[0].Change, Is.EqualTo("新增"));
            Assert.That(rows[0].Scope, Is.EqualTo("信号"));
            Assert.That(rows[0].Message, Is.EqualTo("Status"));
            Assert.That(rows[0].Signal, Is.EqualTo("Mode"));
        });
    }
}
