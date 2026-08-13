using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using DbcWorkbench.Core.Editing;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Maintenance;
using EasyDbc.Generators;
using EasyDbc.Models;
using EasyUDE;
using NPOI.XSSF.UserModel;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
[Apartment(ApartmentState.STA)]
public sealed class MaintenanceWorkflowTests
{
    private readonly List<string> _temporaryPaths = new();
    private readonly List<MainWindow> _windows = new();

    [TearDown]
    public void TearDown()
    {
        foreach (MainWindow window in _windows)
        {
            typeof(MainWindow).GetField("_confirmDiscardDirty", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, (Func<bool>)(() => true));
            window.Dispatcher.Invoke(window.Close);
        }
        foreach (string path in _temporaryPaths)
            if (File.Exists(path)) File.Delete(path);
    }

    [Test]
    public async Task ConvertExcelToDbcAsync_DoesNotPromptOrModifyDirtyWorkspace()
    {
        string excel = TemporaryPath("import.xlsx");
        string target = TemporaryPath("converted.dbc");
        Dbc imported = DbcDocumentEditor.AddSignal(
            Document("Imported", 0x301),
            0x301,
            false,
            new DbcSignalDefinition { Name = "Value", StartBit = 0, Length = 8, Maximum = 255 });
        new MaintenanceService().ExportExcel(imported, excel);
        int discardPromptCount = 0;
        var errors = new List<string>();
        var window = CreateWindow(errors: message =>
        {
            errors.Add(message);
            TestContext.Progress.WriteLine(message);
        }, confirmDiscard: () =>
        {
            discardPromptCount++;
            return false;
        });
        StudioWorkspace workspace = Workspace(window);
        MakeWorkspaceDirty(workspace, 0x401, "ExistingEdit");
        WorkspaceSnapshot before = workspace.CaptureSnapshot();

        await InvokeTask(window, "ConvertExcelToDbcAsync", excel, target);
        WorkspaceSnapshot after = workspace.CaptureSnapshot();

        Assert.Multiple(() =>
        {
            Assert.That(discardPromptCount, Is.Zero);
            Assert.That(after.Revision, Is.EqualTo(before.Revision));
            Assert.That(after.Document, Is.SameAs(before.Document));
            Assert.That(after.FilePath, Is.EqualTo(before.FilePath));
            Assert.That(workspace.IsDirty, Is.True);
            Assert.That(File.Exists(target), Is.True);
            Assert.That(errors, Is.Empty);
            Assert.That(Find<System.Windows.Controls.Button>(window, "OpenConvertedDbcButton").IsEnabled, Is.True);
            Assert.That(Find<System.Windows.Controls.Grid>(window, "WorkspaceHost").IsEnabled, Is.True);
        });
    }

    [Test]
    public async Task ConvertExcelToDbcAsync_UsesSelectedOutputEncodingAndReportsIt()
    {
        string excel = TemporaryPath("encoding-source.xlsx");
        string target = TemporaryPath("encoding-target.dbc");
        Dbc imported = Document("ChineseMessage", 0x305);
        imported.Messages.Single().Comment = "DCDC散热器温度";
        new MaintenanceService().ExportExcel(imported, excel);
        var errors = new List<string>();
        var window = CreateWindow(errors: errors.Add);
        var encoding = Find<System.Windows.Controls.ComboBox>(window, "ConversionDbcEncodingComboBox");
        encoding.SelectedItem = encoding.Items.Cast<object>()
            .Single(item => item.ToString()!.Contains("GB18030", StringComparison.Ordinal));

        await InvokeTask(window, "ConvertExcelToDbcAsync", excel, target);

        string output = EncodingCatalog.GetStrictEncoding(TargetEncoding.GB18030)
            .GetString(File.ReadAllBytes(target));
        Assert.Multiple(() =>
        {
            Assert.That(errors, Is.Empty);
            Assert.That(output, Does.Contain("DCDC散热器温度"));
            Assert.That(Find<System.Windows.Controls.TextBlock>(window, "ConversionResultSummaryText").Text,
                Does.Contain("输出编码：GB18030"));
        });
    }

    [Test]
    public async Task ConvertExcelToDbcAsync_AutomaticRestoresRecordedSourceEncodingAndReportsIt()
    {
        string excel = TemporaryPath("automatic-source.xlsx");
        string target = TemporaryPath("automatic-target.dbc");
        Dbc imported = Document("ChineseMessage", 0x306);
        imported.Messages.Single().Comment = "DCDC散热器温度";
        new MaintenanceService().ExportExcel(imported, excel, TargetEncoding.GB18030.ToString());
        var errors = new List<string>();
        var window = CreateWindow(errors: errors.Add);
        var encoding = Find<System.Windows.Controls.ComboBox>(window, "ConversionDbcEncodingComboBox");
        encoding.SelectedItem = encoding.Items.Cast<object>()
            .Single(item => item.ToString()!.Contains("自动", StringComparison.Ordinal));

        await InvokeTask(window, "ConvertExcelToDbcAsync", excel, target);

        byte[] bytes = File.ReadAllBytes(target);
        string output = EncodingCatalog.GetStrictEncoding(TargetEncoding.GB18030).GetString(bytes);
        Assert.Multiple(() =>
        {
            Assert.That(errors, Is.Empty);
            Assert.That(output, Does.Contain("DCDC散热器温度"));
            Assert.Throws<DecoderFallbackException>(() => new UTF8Encoding(false, true).GetString(bytes));
            Assert.That(Find<System.Windows.Controls.TextBlock>(window, "ConversionResultSummaryText").Text,
                Does.Contain("输出编码：GB18030"));
        });
    }

    [Test]
    public async Task ConvertExcelToDbcAsync_AutomaticRejectsLegacyChineseWorkbookWithClearError()
    {
        string excel = TemporaryPath("legacy-chinese.xlsx");
        string target = TemporaryPath("legacy-chinese.dbc");
        Dbc imported = Document("ChineseMessage", 0x307);
        imported.Messages.Single().Comment = "中文注释";
        new MaintenanceService().ExportExcel(imported, excel);
        var errors = new List<string>();
        var window = CreateWindow(errors: errors.Add);
        var encoding = Find<System.Windows.Controls.ComboBox>(window, "ConversionDbcEncodingComboBox");
        encoding.SelectedItem = encoding.Items.Cast<object>()
            .Single(item => item.ToString()!.Contains("自动", StringComparison.Ordinal));

        await InvokeTask(window, "ConvertExcelToDbcAsync", excel, target);

        Assert.Multiple(() =>
        {
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0], Does.Contain("没有记录源 DBC 编码")
                .And.Contain("GBK")
                .And.Contain("UTF-8"));
            Assert.That(File.Exists(target), Is.False);
            Assert.That(Find<System.Windows.Controls.Button>(window, "OpenConvertedDbcButton").IsEnabled, Is.False);
        });
    }

    [Test]
    public async Task ConvertDbcToExcelAsync_DoesNotPromptOrModifyDirtyWorkspace()
    {
        int discardPromptCount = 0;
        string source = WriteDbc("source.dbc", DbcDocumentEditor.AddSignal(
            Document("Source", 0x301),
            0x301,
            false,
            new DbcSignalDefinition { Name = "Value", StartBit = 0, Length = 8, Maximum = 255 }));
        string target = TemporaryPath("converted.xlsx");
        var errors = new List<string>();
        var window = CreateWindow(
            confirmDiscard: () =>
            {
                discardPromptCount++;
                return false;
            },
            errors: errors.Add);
        StudioWorkspace workspace = Workspace(window);
        MakeWorkspaceDirty(workspace, 0x402, "ExistingEdit");
        WorkspaceSnapshot before = workspace.CaptureSnapshot();

        await InvokeTask(window, "ConvertDbcToExcelAsync", source, target);

        WorkspaceSnapshot after = workspace.CaptureSnapshot();
        Assert.Multiple(() =>
        {
            Assert.That(discardPromptCount, Is.Zero);
            Assert.That(errors, Is.Empty);
            Assert.That(after.Revision, Is.EqualTo(before.Revision));
            Assert.That(after.Document, Is.SameAs(before.Document));
            Assert.That(after.FilePath, Is.EqualTo(before.FilePath));
            Assert.That(workspace.IsDirty, Is.True);
            Assert.That(File.Exists(target), Is.True);
        });
    }

    [Test]
    public async Task ConvertDbcToExcelAsync_ExistingTargetRequiresConfirmationBeforeReplacement()
    {
        string source = WriteDbc("overwrite-source.dbc", Document("Source", 0x321));
        string target = TemporaryPath("existing.xlsx");
        byte[] sentinel = Encoding.UTF8.GetBytes("existing workbook");
        File.WriteAllBytes(target, sentinel);
        int confirmationCount = 0;
        var window = CreateWindow(confirmMaintenance: message =>
        {
            confirmationCount++;
            Assert.That(message, Does.Contain("目标文件已存在").And.Contain(target));
            return false;
        });

        await InvokeTask(window, "ConvertDbcToExcelAsync", source, target);

        Assert.Multiple(() =>
        {
            Assert.That(confirmationCount, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(target), Is.EqualTo(sentinel));
        });
    }

    [Test]
    public async Task ConvertExcelToDbcAsync_ReplacesExistingTargetOnlyAfterConfirmation()
    {
        string excel = TemporaryPath("overwrite-source.xlsx");
        string target = TemporaryPath("existing.dbc");
        new MaintenanceService().ExportExcel(Document("Imported", 0x322), excel);
        File.WriteAllText(target, "sentinel");
        int confirmationCount = 0;
        var window = CreateWindow(confirmMaintenance: message =>
        {
            confirmationCount++;
            Assert.That(message, Does.Contain("目标文件已存在").And.Contain(target));
            return true;
        });

        await InvokeTask(window, "ConvertExcelToDbcAsync", excel, target);

        Assert.Multiple(() =>
        {
            Assert.That(confirmationCount, Is.EqualTo(1));
            Assert.That(File.ReadAllText(target), Does.Not.Contain("sentinel"));
            Assert.That(StrictDbcParser.ParsePath(target).Messages.Single().Name, Is.EqualTo("Imported"));
        });
    }

    [Test]
    public async Task MergeAsync_RequiresExplicitConfirmationAndCommitsOnlySuccessfulResult()
    {
        string first = WriteDbc("first.dbc", Document("First", 0x101));
        string second = WriteDbc("second.dbc", Document("Second", 0x102));
        int confirmationCount = 0;
        var window = CreateWindow(confirmMaintenance: _ =>
        {
            confirmationCount++;
            return false;
        });
        AddMergeFiles(window, first, second);
        StudioWorkspace workspace = Workspace(window);
        WorkspaceSnapshot before = workspace.CaptureSnapshot();

        await InvokeTask(window, "AnalyzeMergeAsync");
        await InvokeTask(window, "ExecuteMergeAsync");

        Assert.Multiple(() =>
        {
            Assert.That(confirmationCount, Is.EqualTo(1));
            Assert.That(workspace.CaptureSnapshot().Revision, Is.EqualTo(before.Revision));
            Assert.That(workspace.Messages, Is.Empty);
        });

        SetConfirmation(window, _ => true);
        await InvokeTask(window, "ExecuteMergeAsync");

        Assert.Multiple(() =>
        {
            Assert.That(workspace.Messages.Select(message => message.Name),
                Is.EquivalentTo(new[] { "First", "Second" }));
            Assert.That(workspace.IsDirty, Is.True);
            Assert.That(workspace.FilePath, Is.Null);
        });
    }

    [Test]
    public async Task MergeAsync_DirtyWorkspaceRejectionIsIndependentFromConflictConfirmation()
    {
        string first = WriteDbc("first-discard.dbc", Document("First", 0x111));
        string second = WriteDbc("second-discard.dbc", Document("Second", 0x112));
        int conflictPromptCount = 0;
        int discardPromptCount = 0;
        var errors = new List<string>();
        var window = CreateWindow(
            confirmDiscard: () =>
            {
                discardPromptCount++;
                return false;
            },
            confirmMaintenance: _ =>
            {
                conflictPromptCount++;
                return true;
            },
            errors: errors.Add);
        AddMergeFiles(window, first, second);
        StudioWorkspace workspace = Workspace(window);
        MakeWorkspaceDirty(workspace, 0x403, "ExistingEdit");
        WorkspaceSnapshot before = workspace.CaptureSnapshot();

        await InvokeTask(window, "AnalyzeMergeAsync");
        await InvokeTask(window, "ExecuteMergeAsync");

        WorkspaceSnapshot after = workspace.CaptureSnapshot();
        Assert.Multiple(() =>
        {
            Assert.That(conflictPromptCount, Is.EqualTo(1), "非阻塞冲突必须独立确认");
            Assert.That(discardPromptCount, Is.EqualTo(1), "冲突确认通过后必须再确认丢弃脏工作区");
            Assert.That(errors, Is.Empty);
            Assert.That(after.Revision, Is.EqualTo(before.Revision));
            Assert.That(after.Document, Is.SameAs(before.Document));
            Assert.That(after.FilePath, Is.EqualTo(before.FilePath));
            Assert.That(workspace.IsDirty, Is.True);
        });
    }

    [Test]
    public async Task MergeAsync_ReReadsInputsWhenFilesChangeWithoutChangingConflictSummary()
    {
        string first = WriteDbc("first-refresh.dbc", Document("First", 0x121));
        string second = WriteDbc("second-refresh.dbc", Document("Second", 0x122));
        var window = CreateWindow(confirmMaintenance: _ => true);
        AddMergeFiles(window, first, second);

        await InvokeTask(window, "AnalyzeMergeAsync");
        DbcGenerator.WriteToFile(Document("Updated", 0x123), second);
        await InvokeTask(window, "ExecuteMergeAsync");

        Assert.That(Workspace(window).Messages.Select(message => message.Name),
            Is.EquivalentTo(new[] { "First", "Updated" }));
    }

    [Test]
    public async Task MergeAsync_RejectsExecutionWhenCurrentConflictSummaryDiffersFromAnalysis()
    {
        string first = WriteDbc("first-drift.dbc", Document("First", 0x131));
        string second = WriteDbc("second-drift.dbc", Document("Second", 0x132));
        var errors = new List<string>();
        var window = CreateWindow(confirmMaintenance: _ => true, errors: errors.Add);
        AddMergeFiles(window, first, second);
        WorkspaceSnapshot before = Workspace(window).CaptureSnapshot();

        await InvokeTask(window, "AnalyzeMergeAsync");
        DbcGenerator.WriteToFile(Document("First", 0x131), second);
        await InvokeTask(window, "ExecuteMergeAsync");

        Assert.Multiple(() =>
        {
            Assert.That(Workspace(window).CaptureSnapshot().Revision, Is.EqualTo(before.Revision));
            Assert.That(Workspace(window).Messages, Is.Empty);
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0], Does.Contain("重新分析"));
            Assert.That(Find<System.Windows.Controls.Button>(window, "RunMergeButton").IsEnabled, Is.False);
        });
    }

    [Test]
    public async Task AnalyzeMergeAsync_BindsEveryConflictToTheDetailsGrid()
    {
        string first = WriteDbc("first-conflicts.dbc", Document("Shared", 0x141));
        string second = WriteDbc("second-conflicts.dbc", Document("Shared", 0x141));
        var window = CreateWindow();
        AddMergeFiles(window, first, second);

        await InvokeTask(window, "AnalyzeMergeAsync");

        var rows = Find<System.Windows.Controls.DataGrid>(window, "MergeConflictsGrid")
            .ItemsSource.Cast<object>().ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Length.EqualTo(3));
            Assert.That(rows.Select(row => row.GetType().GetProperty("Identity")!.GetValue(row)),
                Is.EquivalentTo(new object[] { "ECU", "Shared", "0x141 (标准帧)" }));
            Assert.That(rows.All(row =>
                row.GetType().GetProperty("FirstSource")!.GetValue(row)!.ToString()!.Contains("first-conflicts.dbc")),
                Is.True);
            Assert.That(rows.All(row =>
                row.GetType().GetProperty("ConflictingSource")!.GetValue(row)!.ToString()!.Contains("second-conflicts.dbc")),
                Is.True);
        });
    }

    [Test]
    public async Task MergeAsync_RejectsWhenConflictObjectsChangeButSummaryCountsStayEqual()
    {
        string first = WriteDbc("first-identity-drift.dbc", Document("Original", 0x151));
        string second = WriteDbc("second-identity-drift.dbc", Document("Original", 0x151));
        var errors = new List<string>();
        var window = CreateWindow(confirmMaintenance: _ => true, errors: errors.Add);
        AddMergeFiles(window, first, second);
        WorkspaceSnapshot before = Workspace(window).CaptureSnapshot();

        await InvokeTask(window, "AnalyzeMergeAsync");
        DbcGenerator.WriteToFile(Document("Changed", 0x152), first);
        DbcGenerator.WriteToFile(Document("Changed", 0x152), second);
        await InvokeTask(window, "ExecuteMergeAsync");

        Assert.Multiple(() =>
        {
            Assert.That(Workspace(window).CaptureSnapshot().Revision, Is.EqualTo(before.Revision));
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0], Does.Contain("重新分析"));
            Assert.That(Find<System.Windows.Controls.Button>(window, "RunMergeButton").IsEnabled, Is.False);
            Assert.That(Find<System.Windows.Controls.DataGrid>(window, "MergeConflictsGrid").ItemsSource, Is.Null);
        });
    }

    [Test]
    public async Task OpenConvertedDbcButton_PromptsBeforeReplacingDirtyWorkspace()
    {
        string excel = TemporaryPath("open-source.xlsx");
        string target = TemporaryPath("open-target.dbc");
        Dbc converted = DbcDocumentEditor.AddSignal(
            Document("Converted", 0x302),
            0x302,
            false,
            new DbcSignalDefinition { Name = "Value", StartBit = 0, Length = 8, Maximum = 255 });
        new MaintenanceService().ExportExcel(converted, excel);
        int discardPromptCount = 0;
        var errors = new List<string>();
        var window = CreateWindow(
            confirmDiscard: () =>
            {
                discardPromptCount++;
                return false;
            },
            errors: errors.Add);
        StudioWorkspace workspace = Workspace(window);
        MakeWorkspaceDirty(workspace, 0x404, "ExistingEdit");
        WorkspaceSnapshot before = workspace.CaptureSnapshot();

        await InvokeTask(window, "ConvertExcelToDbcAsync", excel, target);
        await InvokeTask(window, "OpenConvertedDbcAsync");

        WorkspaceSnapshot after = workspace.CaptureSnapshot();
        Assert.Multiple(() =>
        {
            Assert.That(discardPromptCount, Is.EqualTo(1));
            Assert.That(after.Revision, Is.EqualTo(before.Revision));
            Assert.That(after.Document, Is.SameAs(before.Document));
            Assert.That(after.FilePath, Is.EqualTo(before.FilePath));
            Assert.That(errors, Is.Empty);
        });
    }

    [Test]
    public async Task ConversionFailure_ClearsPreviousSuccessSummaryAndOpenAction()
    {
        string source = WriteDbc("success-source.dbc", DbcDocumentEditor.AddSignal(
            Document("Source", 0x303),
            0x303,
            false,
            new DbcSignalDefinition { Name = "Value", StartBit = 0, Length = 8, Maximum = 255 }));
        string target = TemporaryPath("success.xlsx");
        var errors = new List<string>();
        var window = CreateWindow(errors: errors.Add);

        await InvokeTask(window, "ConvertDbcToExcelAsync", source, target);
        Assert.That(Find<System.Windows.Controls.TextBlock>(window, "ConversionResultSummaryText").Text,
            Does.Contain("报文：1"));

        await InvokeTask(window, "ConvertDbcToExcelAsync", TemporaryPath("missing.dbc"), TemporaryPath("failed.xlsx"));

        Assert.Multiple(() =>
        {
            Assert.That(Find<System.Windows.Controls.TextBlock>(window, "ConversionResultSummaryText").Text,
                Is.EqualTo("本次转换未成功，未生成可打开结果。"));
            Assert.That(Find<System.Windows.Controls.Button>(window, "OpenConvertedDbcButton").IsEnabled, Is.False);
            Assert.That(errors, Has.Count.EqualTo(1));
        });
    }

    [Test]
    public async Task RunUiCommandAsync_DisablesWorkspaceAndRestoresItAfterUnifiedError()
    {
        var errors = new List<string>();
        var window = CreateWindow(errors: errors.Add);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task running = InvokeTask(window, "RunUiCommandAsync", (Func<Task>)(async () =>
        {
            await release.Task;
            throw new InvalidOperationException("maintenance failed");
        }));

        Assert.That(Find<System.Windows.Controls.Grid>(window, "WorkspaceHost").IsEnabled, Is.False);
        release.SetResult();
        await running;

        Assert.Multiple(() =>
        {
            Assert.That(Find<System.Windows.Controls.Grid>(window, "WorkspaceHost").IsEnabled, Is.True);
            Assert.That(errors, Is.EqualTo(new[] { "maintenance failed" }));
        });
    }

    private MainWindow CreateWindow(
        Func<bool>? confirmDiscard = null,
        Func<string, bool>? confirmMaintenance = null,
        Action<string>? errors = null)
    {
        var window = new MainWindow(
            confirmDiscard ?? (() => true),
            confirmMaintenance,
            errors);
        _windows.Add(window);
        return window;
    }

    private static void AddMergeFiles(MainWindow window, params string[] paths)
    {
        object presentation = typeof(MainWindow).GetField("_maintenance", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
        presentation.GetType().GetMethod("AddMergeFiles")!.Invoke(presentation, new object[] { paths });
    }

    private static void SetConfirmation(MainWindow window, Func<string, bool> confirmation) =>
        typeof(MainWindow).GetField("_confirmMaintenance", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(window, confirmation);

    private static StudioWorkspace Workspace(MainWindow window) =>
        (StudioWorkspace)typeof(MainWindow).GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static void MakeWorkspaceDirty(StudioWorkspace workspace, uint id, string name) =>
        workspace.AddMessage(new DbcMessageDefinition
        {
            Id = id,
            Name = name,
            Dlc = 8,
            Transmitter = "ECU",
        });

    private static async Task InvokeTask(MainWindow window, string method, params object[] arguments)
    {
        Task task = (Task)(typeof(MainWindow).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(window, arguments) ?? throw new AssertionException($"{method} did not return Task"));
        await task;
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        root.FindName(name) as T ?? throw new AssertionException($"找不到控件 {name}");

    private string WriteDbc(string name, Dbc dbc)
    {
        string path = TemporaryPath(name);
        DbcGenerator.WriteToFile(dbc, path);
        return path;
    }

    private static Dbc Document(string messageName, uint id) =>
        DbcDocumentEditor.AddMessage(DbcDocumentEditor.CreateNew(),
            new DbcMessageDefinition { Id = id, Name = messageName, Dlc = 8, Transmitter = "ECU" });

    private string TemporaryPath(string name)
    {
        string path = Path.Combine(TestContext.CurrentContext.WorkDirectory, $"{Guid.NewGuid():N}_{name}");
        _temporaryPaths.Add(path);
        return path;
    }
}
