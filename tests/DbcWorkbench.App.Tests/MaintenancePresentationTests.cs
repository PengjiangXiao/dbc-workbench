using DbcWorkbench.App.Presentation;
using DbcWorkbench.Core.Maintenance;
using EasyUDE;

namespace DbcWorkbench.App.Test;

public sealed class MaintenancePresentationTests
{
    [Test]
    public void MergeFiles_FilterDuplicatesAndMoveInExplicitOrder()
    {
        var presentation = new MaintenancePresentation();

        int added = presentation.AddMergeFiles(new[]
        {
            @"C:\data\first.dbc", @"C:\data\ignore.xlsx", @"C:\data\second.DBC", @"C:\data\first.dbc",
        });
        presentation.MoveMergeFile(1, -1);

        Assert.Multiple(() =>
        {
            Assert.That(added, Is.EqualTo(2));
            Assert.That(presentation.MergeFiles.Select(item => item.FileName),
                Is.EqualTo(new[] { "second.DBC", "first.dbc" }));
            Assert.That(presentation.MoveMergeFile(0, -1), Is.False);
            Assert.That(presentation.RemoveMergeFileAt(0), Is.True);
            Assert.That(presentation.MergeFiles.Select(item => item.FileName), Is.EqualTo(new[] { "first.dbc" }));
        });
    }

    [Test]
    public void ConflictSummary_BlocksBlockingConflictsAndRequiresConfirmationForNonBlocking()
    {
        var nonBlocking = new MergeAnalysis(new[]
        {
            Conflict(MergeConflictKind.DuplicateNodeName, false),
            Conflict(MergeConflictKind.DuplicateMessageName, false),
        });
        var blocking = new MergeAnalysis(new[]
        {
            Conflict(MergeConflictKind.GlobalPropertyValue, true),
        });

        MergeConflictSummary warning = MaintenancePresentation.Summarize(nonBlocking);
        MergeConflictSummary rejected = MaintenancePresentation.Summarize(blocking);

        Assert.Multiple(() =>
        {
            Assert.That(warning.CanExecute, Is.True);
            Assert.That(warning.RequiresConfirmation, Is.True);
            Assert.That(warning.Text, Does.Contain("2").And.Contain("确认"));
            Assert.That(warning.Text, Does.Contain("节点").And.Contain("报文"));
            Assert.That(rejected.CanExecute, Is.False);
            Assert.That(rejected.RequiresConfirmation, Is.False);
            Assert.That(rejected.Text, Does.Contain("阻止").And.Contain("全局属性值"));
            Assert.That(MaintenancePresentation.CanProceed(warning, confirmed: false), Is.False);
            Assert.That(MaintenancePresentation.CanProceed(warning, confirmed: true), Is.True);
            Assert.That(MaintenancePresentation.CanProceed(rejected, confirmed: true), Is.False);
        });
    }

    [Test]
    public void ConflictRows_ExposeEveryConflictWithSourcesAndBlockingState()
    {
        var analysis = new MergeAnalysis(new[]
        {
            new MergeConflict(
                MergeConflictKind.DuplicateMessageName,
                "VehicleStatus",
                1,
                "baseline.dbc",
                2,
                "revised.dbc"),
            new MergeConflict(
                MergeConflictKind.GlobalPropertyDefinition,
                "BusType",
                1,
                "baseline.dbc",
                3,
                "third.dbc",
                IsBlocking: true,
                Detail: "definition differs"),
        });

        IReadOnlyList<MergeConflictRow> rows = MaintenancePresentation.BuildConflictRows(analysis);
        MergeConflictSummary summary = MaintenancePresentation.Summarize(analysis);

        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(rows[0].Type, Is.EqualTo("同名报文"));
            Assert.That(rows[0].Identity, Is.EqualTo("VehicleStatus"));
            Assert.That(rows[0].FirstSource, Is.EqualTo("1. baseline.dbc"));
            Assert.That(rows[0].ConflictingSource, Is.EqualTo("2. revised.dbc"));
            Assert.That(rows[0].Status, Is.EqualTo("非阻塞"));
            Assert.That(rows[1].Status, Is.EqualTo("阻塞"));
            Assert.That(rows[1].Detail, Is.EqualTo("属性定义不同，无法安全自动合并"));
            Assert.That(summary.Text, Does.Contain("共 2 项").And.Contain("其中 1 项阻塞"));
        });
    }

    [Test]
    public void EncodingOptions_PreserveCatalogOrderAndExposeUnsupportedReason()
    {
        IReadOnlyList<EncodingChoice> choices = MaintenancePresentation.EncodingChoices;
        EncodingChoice iso2022Cn = choices.Single(choice => choice.Value.ToString() == "ISO_2022_CN");

        Assert.Multiple(() =>
        {
            Assert.That(choices.Select(choice => choice.Value),
                Is.EqualTo(EncodingCatalog.Options.Select(option => option.Value)));
            Assert.That(choices[0].DisplayText, Does.StartWith("UTF-8"));
            Assert.That(iso2022Cn.IsEnabled, Is.False);
            Assert.That(iso2022Cn.DisplayText, Does.Contain("不支持"));
            Assert.That(iso2022Cn.UnsupportedReason, Is.Not.Empty);
        });
    }

    [Test]
    public void DbcOutputEncodingOptions_PrioritizeVectorCompatibleGbk()
    {
        IReadOnlyList<DbcOutputEncodingChoice> choices = MaintenancePresentation.DbcOutputEncodingChoices;

        Assert.Multiple(() =>
        {
            Assert.That(choices[0].Value, Is.EqualTo(TargetEncoding.GBK));
            Assert.That(choices[0].DisplayText, Does.Contain("Vector CANdb++ 3.1").And.Contain("推荐"));
            Assert.That(choices.Single(choice => choice.Value is null).DisplayText,
                Does.Contain("有源编码记录时恢复"));
        });
    }

    [Test]
    public void EnsureDistinctPaths_RejectsSourceOverwriteCaseInsensitively()
    {
        Assert.That(
            () => MaintenancePresentation.EnsureDistinctPaths(
                @"C:\data\source.dbc",
                @"c:\DATA\SOURCE.DBC"),
            Throws.TypeOf<InvalidOperationException>().With.Message.Contains("不能覆盖源文件"));
        Assert.That(
            () => MaintenancePresentation.EnsureDistinctPaths(
                @"C:\data\source.dbc",
                @"C:\data\export.xlsx"),
            Throws.Nothing);
    }

    private static MergeConflict Conflict(MergeConflictKind kind, bool blocking) =>
        new(kind, "Identity", 1, "first.dbc", 2, "second.dbc", blocking);
}
