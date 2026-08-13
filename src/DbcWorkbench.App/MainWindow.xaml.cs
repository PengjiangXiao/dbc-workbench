using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DbcWorkbench.Core;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.Decode;
using DbcWorkbench.Core.Editing;
using DbcWorkbench.App.Presentation;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Maintenance;
using DbcWorkbench.Core.Reporters;
using EasyDbc.Models;
using EasyUDE;
using Microsoft.Win32;

namespace DbcWorkbench.App;

public partial class MainWindow : Window
{
    private const string ConversionExcelFilter =
        "Excel 工作簿 (*.xlsx;*.xls)|*.xlsx;*.xls|Excel 2007+ (*.xlsx)|*.xlsx|Excel 97-2003 (*.xls)|*.xls";
    private const string ConversionExcelDefaultExtension = ".xlsx";

    private readonly StudioWorkspace _workspace = new();
    private readonly StudioToolService _tools = new();
    private readonly MaintenanceService _maintenanceService = new();
    private readonly FileConversionService _fileConversionService = new();
    private readonly MaintenancePresentation _maintenance = new();
    private Func<bool>? _confirmDiscardDirty;
    private Func<string, bool>? _confirmMaintenance;
    private readonly Action<string>? _errorPresenter;
    private MergeAnalysis? _analyzedMergeAnalysis;
    private IReadOnlyList<string>? _analyzedMergePaths;
    private MergeConflictSummary? _mergeSummary;
    private DiffResultSnapshot? _lastDiffResult;
    private CheckReport? _lastCheckReport;
    private string _generatedC = string.Empty;
    private string _exportMarkdown = string.Empty;
    private string? _lastConvertedDbcPath;
    private bool _refreshingDocument;
    private bool _refreshingConversionPaths;
    private string? _suggestedExcelTargetPath;
    private string? _suggestedDbcTargetPath;
    private bool _isBusy;

    public MainWindow() : this(null, null, null)
    {
    }

    public MainWindow(Func<bool>? confirmDiscardDirty) : this(confirmDiscardDirty, null, null)
    {
    }

    public MainWindow(
        Func<bool>? confirmDiscardDirty,
        Func<string, bool>? confirmMaintenance,
        Action<string>? errorPresenter)
    {
        _confirmDiscardDirty = confirmDiscardDirty;
        _confirmMaintenance = confirmMaintenance;
        _errorPresenter = errorPresenter;
        InitializeComponent();
        MergeFilesList.ItemsSource = _maintenance.MergeFiles;
        EncodingTargetComboBox.ItemsSource = MaintenancePresentation.EncodingChoices;
        EncodingTargetComboBox.SelectedItem = MaintenancePresentation.EncodingChoices.First(choice => choice.IsEnabled);
        ConversionDbcEncodingComboBox.ItemsSource = MaintenancePresentation.DbcOutputEncodingChoices;
        ConversionDbcEncodingComboBox.SelectedIndex = 0;
        _workspace.NewDocument();
        RefreshDocument();
        if (NavigationList.SelectedItem is NavigationItem selected)
            ApplyNavigation(selected);
    }

    private void NavigationList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavigationList.SelectedItem is not NavigationItem selected) return;

        if (EditorPage == null || DecoderPage == null || DiffPage == null
            || CheckPage == null || CgenPage == null || ExportPage == null || ConversionPage == null
            || MergePage == null || EncodingPage == null)
            return;

        ApplyNavigation(selected);
    }

    private void ApplyNavigation(NavigationItem selected)
    {

        EditorPage.Visibility = selected.Id == "editor" ? Visibility.Visible : Visibility.Collapsed;
        DecoderPage.Visibility = selected.Id == "decoder" ? Visibility.Visible : Visibility.Collapsed;
        DiffPage.Visibility = selected.Id == "diff" ? Visibility.Visible : Visibility.Collapsed;
        CheckPage.Visibility = selected.Id == "check" ? Visibility.Visible : Visibility.Collapsed;
        CgenPage.Visibility = selected.Id == "cgen" ? Visibility.Visible : Visibility.Collapsed;
        ExportPage.Visibility = selected.Id == "export" ? Visibility.Visible : Visibility.Collapsed;
        ConversionPage.Visibility = selected.Id == "conversion" ? Visibility.Visible : Visibility.Collapsed;
        MergePage.Visibility = selected.Id == "merge" ? Visibility.Visible : Visibility.Collapsed;
        EncodingPage.Visibility = selected.Id == "encoding" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = selected.Title;
        PageSubtitle.Text = selected.Subtitle;
        StatusText.Text = "就绪";
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SidebarColumn == null || MessageColumn == null || InspectorColumn == null) return;
        bool compact = e.NewSize.Width < 1200;
        SidebarColumn.Width = new GridLength(compact ? 170 : 210);
        MessageColumn.Width = new GridLength(compact ? 200 : 230);
        InspectorColumn.Width = new GridLength(compact ? 300 : 330);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isBusy)
        {
            e.Cancel = true;
            SetStatus("后台操作完成前不能关闭窗口", true);
            return;
        }

        e.Cancel = !ConfirmDiscardDirty();
    }

    private void NewDocumentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!ConfirmDiscardDirty()) return;
        _workspace.NewDocument();
        RefreshDocument();
        SetStatus("已创建空白 DBC", false);
    }

    private async void OpenDocumentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!ConfirmDiscardDirty()) return;
        string? path = SelectDbcFile();
        if (path == null) return;
        await OpenDocumentAsync(path);
    }

    private async void OpenDecoderDbcButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (!ConfirmDiscardDirty()) return;
        string? path = SelectDbcFile();
        if (path == null) return;
        await OpenDocumentAsync(path);
    }

    private async Task OpenDocumentAsync(string path)
    {
        WorkspaceSnapshot snapshot = _workspace.CaptureSnapshot();
        await RunUiCommandAsync(async () =>
        {
            Dbc loaded = await Task.Run(() => StudioWorkspace.LoadDocument(path));
            _workspace.ApplyOpenedDocument(loaded, path, snapshot.Revision);
            RefreshDocument();
            SetStatus($"已打开 {Path.GetFileName(path)}", false);
        });
    }

    private async void SaveDocumentButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        string? path = _workspace.FilePath;
        if (path == null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存 DBC",
                Filter = "DBC 文件 (*.dbc)|*.dbc|所有文件 (*.*)|*.*",
                FileName = "Untitled.dbc",
                AddExtension = true,
                DefaultExt = ".dbc",
            };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }

        WorkspaceSnapshot snapshot = _workspace.CaptureSnapshot();
        await RunUiCommandAsync(async () =>
        {
            PreparedSave prepared = await Task.Run(() => StudioWorkspace.SaveDocument(snapshot, path));
            _workspace.ApplySavedDocument(prepared);
            SaveOutcome outcome = prepared.Outcome;
            RefreshDocument();
            string warning = outcome.WarningCount > 0 ? $"，Warning {outcome.WarningCount}" : string.Empty;
            SetStatus($"已保存 {Path.GetFileName(outcome.Path)}{warning}", outcome.WarningCount > 0);
        });
    }

    private void MessagesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingDocument || _isBusy) return;
        if (MessagesList.SelectedItem is MessageListItem item)
            _workspace.SelectMessage(item.Model);
        else
            _workspace.SelectMessage(null);
        RefreshSignals();
    }

    private void AddMessageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            bool extended = MessageExtendedCheckBox.IsChecked == true;
            uint id = FrameDecoder.ParseCanId(MessageIdTextBox.Text, extended);
            _workspace.AddMessage(new DbcMessageDefinition
            {
                Id = id,
                IsExtended = extended,
                Name = MessageNameTextBox.Text.Trim(),
                Dlc = ParseUShort(MessageDlcTextBox.Text, "DLC"),
                Transmitter = MessageTransmitterComboBox.Text.Trim(),
                Comment = MessageCommentTextBox.Text,
            });
            RefreshDocument();
            SetStatus($"已新增报文 {MessageNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void AddSignalButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            var selectedOrder = (ComboBoxItem)SignalByteOrderComboBox.SelectedItem;
            var selectedType = (ComboBoxItem)SignalValueTypeComboBox.SelectedItem;
            _workspace.AddSignal(new DbcSignalDefinition
            {
                Name = SignalNameTextBox.Text.Trim(),
                StartBit = ParseUShort(SignalStartBitTextBox.Text, "起始位"),
                Length = ParseUShort(SignalLengthTextBox.Text, "位长"),
                ByteOrder = byte.Parse(selectedOrder.Tag.ToString()!, CultureInfo.InvariantCulture),
                ValueType = Enum.Parse<DbcValueType>(selectedType.Content.ToString()!, ignoreCase: false),
                Factor = ParseDouble(SignalFactorTextBox.Text, "Factor"),
                Offset = ParseDouble(SignalOffsetTextBox.Text, "Offset"),
                Minimum = ParseDouble(SignalMinimumTextBox.Text, "最小值"),
                Maximum = ParseDouble(SignalMaximumTextBox.Text, "最大值"),
                Unit = SignalUnitTextBox.Text,
                Receivers = SplitNames(SignalReceiverComboBox.Text),
                Multiplexing = SignalMultiplexingTextBox.Text.Trim(),
            });
            RefreshDocument();
            SetStatus($"已新增信号 {SignalNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DecodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            var frame = _workspace.Decode(
                DecodeIdTextBox.Text,
                DecodeExtendedCheckBox.IsChecked == true,
                DecodeDataTextBox.Text);
            DecodeResultsGrid.ItemsSource = frame.Signals;
            DecodeMessageSummary.Text = $"{frame.MessageName} · {frame.Signals.Count} 个活动信号 · DLC {frame.Data.Length}";
            SetStatus($"已解码 {frame.MessageName}", false);
        }
        catch (Exception exception)
        {
            DecodeResultsGrid.ItemsSource = null;
            DecodeMessageSummary.Text = "解码失败";
            ShowError(exception);
        }
    }

    private void BrowseDiffBaselineButton_Click(object sender, RoutedEventArgs e) => BrowseInto(DiffBaselinePathTextBox);

    private void BrowseDiffRevisedButton_Click(object sender, RoutedEventArgs e) => BrowseInto(DiffRevisedPathTextBox);

    private void BrowseCheckButton_Click(object sender, RoutedEventArgs e) => BrowseInto(CheckPathTextBox);

    private void BrowseCgenButton_Click(object sender, RoutedEventArgs e) => BrowseInto(CgenPathTextBox);

    private void BrowseExportButton_Click(object sender, RoutedEventArgs e) => BrowseInto(ExportPathTextBox);

    private void BrowseConversionDbcSourceButton_Click(object sender, RoutedEventArgs e)
    {
        string? path = SelectDbcFile();
        if (path != null)
        {
            ConversionDbcSourcePathTextBox.Text = path;
            ApplySuggestedTarget(
                ConversionExcelTargetPathTextBox,
                ref _suggestedExcelTargetPath,
                SuggestConvertedPath(path, ".xlsx"));
        }
    }

    private void BrowseConversionExcelTargetButton_Click(object sender, RoutedEventArgs e)
    {
        string source = ConversionDbcSourcePathTextBox.Text.Trim();
        string defaultName = string.IsNullOrWhiteSpace(source)
            ? "converted.xlsx"
            : Path.GetFileNameWithoutExtension(source) + ".xlsx";
        string? path = SelectSavePath(
            "保存 Excel",
            ConversionExcelFilter,
            ConversionExcelDefaultExtension,
            defaultName);
        if (path != null) ConversionExcelTargetPathTextBox.Text = path;
    }

    private void BrowseConversionExcelSourceButton_Click(object sender, RoutedEventArgs e)
    {
        string? path = SelectExcelFile();
        if (path != null)
        {
            ConversionExcelSourcePathTextBox.Text = path;
            ApplySuggestedTarget(
                ConversionDbcTargetPathTextBox,
                ref _suggestedDbcTargetPath,
                SuggestConvertedPath(path, ".dbc"));
        }
    }

    private void BrowseConversionDbcTargetButton_Click(object sender, RoutedEventArgs e)
    {
        string source = ConversionExcelSourcePathTextBox.Text.Trim();
        string defaultName = string.IsNullOrWhiteSpace(source)
            ? "converted.dbc"
            : Path.GetFileNameWithoutExtension(source) + ".dbc";
        string? path = SelectSavePath("保存 DBC", "DBC 文件 (*.dbc)|*.dbc", ".dbc", defaultName);
        if (path != null) ConversionDbcTargetPathTextBox.Text = path;
    }

    private async void ConvertDbcToExcelButton_Click(object sender, RoutedEventArgs e) =>
        await ConvertDbcToExcelAsync(
            ConversionDbcSourcePathTextBox.Text.Trim(),
            ConversionExcelTargetPathTextBox.Text.Trim());

    private async void ConvertExcelToDbcButton_Click(object sender, RoutedEventArgs e) =>
        await ConvertExcelToDbcAsync(
            ConversionExcelSourcePathTextBox.Text.Trim(),
            ConversionDbcTargetPathTextBox.Text.Trim());

    private async Task ConvertDbcToExcelAsync(string sourcePath, string targetPath)
    {
        if (!ConfirmTargetOverwrite(targetPath)) return;
        ClearConvertedDbcAction();
        await RunUiCommandWithFailureAsync(async () =>
        {
            FileConversionResult result = await Task.Run(() =>
                _fileConversionService.ConvertDbcToExcel(sourcePath, targetPath));
            ShowConversionResult(result);
            SetStatus($"已转换 {Path.GetFileName(result.OutputPath)}", false);
        }, ShowConversionFailure);
    }

    private async Task ConvertExcelToDbcAsync(string sourcePath, string targetPath)
    {
        if (!ConfirmTargetOverwrite(targetPath)) return;
        ClearConvertedDbcAction();
        await RunUiCommandWithFailureAsync(async () =>
        {
            TargetEncoding? outputEncoding =
                (ConversionDbcEncodingComboBox.SelectedItem as DbcOutputEncodingChoice)?.Value;
            FileConversionResult result = await Task.Run(() =>
                _fileConversionService.ConvertExcelToDbc(sourcePath, targetPath, outputEncoding));
            _lastConvertedDbcPath = result.OutputPath;
            OpenConvertedDbcButton.IsEnabled = true;
            ShowConversionResult(result);
            SetStatus($"已转换 {Path.GetFileName(result.OutputPath)}", false);
        }, ShowConversionFailure);
    }

    private async void OpenConvertedDbcButton_Click(object sender, RoutedEventArgs e) =>
        await OpenConvertedDbcAsync();

    private async Task OpenConvertedDbcAsync()
    {
        if (_lastConvertedDbcPath is null || _isBusy) return;
        if (!ConfirmDiscardDirty()) return;
        await OpenDocumentAsync(_lastConvertedDbcPath);
    }

    private void ClearConvertedDbcAction()
    {
        _lastConvertedDbcPath = null;
        if (OpenConvertedDbcButton is not null) OpenConvertedDbcButton.IsEnabled = false;
        if (ConversionResultSummaryText is not null) ConversionResultSummaryText.Text = "等待本次转换结果。";
    }

    private void ShowConversionResult(FileConversionResult result)
    {
        int errors = result.Issues.Count(issue => issue.Severity == IssueSeverity.Error);
        int warnings = result.Issues.Count(issue => issue.Severity == IssueSeverity.Warning);
        string encoding = result.OutputEncoding is not null
            ? $"\n输出编码：{result.OutputEncoding}"
            : result.SourceEncoding is not null
                ? $"\n检测到源 DBC 编码：{EncodingDisplayName(result.SourceEncoding)}"
                : string.Empty;
        ConversionResultSummaryText.Text = $"输出：{result.OutputPath}{encoding}\n报文：{result.MessageCount}  信号：{result.SignalCount}  DRC：Error {errors} / Warning {warnings}";
    }

    private void ShowConversionFailure()
    {
        ClearConvertedDbcAction();
        ConversionResultSummaryText.Text = "本次转换未成功，未生成可打开结果。";
    }

    private void AddMergeFileButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "添加待合并 DBC",
            Filter = "DBC 文件 (*.dbc)|*.dbc",
            CheckFileExists = true,
            Multiselect = true,
        };
        if (dialog.ShowDialog(this) == true)
        {
            _maintenance.AddMergeFiles(dialog.FileNames);
            InvalidateMergeAnalysis();
        }
    }

    private void RemoveMergeFileButton_Click(object sender, RoutedEventArgs e)
    {
        if (_maintenance.RemoveMergeFileAt(MergeFilesList.SelectedIndex)) InvalidateMergeAnalysis();
    }

    private void MoveMergeFileUpButton_Click(object sender, RoutedEventArgs e) => MoveSelectedMergeFile(-1);

    private void MoveMergeFileDownButton_Click(object sender, RoutedEventArgs e) => MoveSelectedMergeFile(1);

    private async void AnalyzeMergeButton_Click(object sender, RoutedEventArgs e) => await AnalyzeMergeAsync();

    private async void RunMergeButton_Click(object sender, RoutedEventArgs e) => await ExecuteMergeAsync();

    private void BrowseEncodingSourceButton_Click(object sender, RoutedEventArgs e)
    {
        string? path = SelectDbcFile();
        if (path != null) EncodingSourcePathTextBox.Text = path;
    }

    private void BrowseEncodingTargetButton_Click(object sender, RoutedEventArgs e)
    {
        string source = EncodingSourcePathTextBox.Text.Trim();
        string defaultName = string.IsNullOrWhiteSpace(source)
            ? "converted.dbc"
            : Path.GetFileNameWithoutExtension(source) + "-converted.dbc";
        string? path = SelectSavePath("保存转换后的 DBC", "DBC 文件 (*.dbc)|*.dbc", ".dbc", defaultName);
        if (path != null) EncodingTargetPathTextBox.Text = path;
    }

    private async void RunEncodingConversionButton_Click(object sender, RoutedEventArgs e)
    {
        if (EncodingTargetComboBox.SelectedItem is not EncodingChoice choice || !choice.IsEnabled) return;
        string source = EncodingSourcePathTextBox.Text.Trim();
        string target = EncodingTargetPathTextBox.Text.Trim();
        await RunUiCommandAsync(async () =>
        {
            MaintenancePresentation.EnsureDistinctPaths(source, target);
            await Task.Run(() => _maintenanceService.ConvertEncoding(source, target, choice.Value));
            SetStatus($"已转换 {Path.GetFileName(target)}", false);
        });
    }

    private async Task AnalyzeMergeAsync()
    {
        string[] paths = _maintenance.MergeFiles.Select(item => item.FullPath).ToArray();
        await RunUiCommandAsync(async () =>
        {
            if (paths.Length < 2) throw new InvalidOperationException("DBC 合并至少需要两个输入文件");
            IReadOnlyList<MergeInput> inputs = await Task.Run(() => paths
                .Select(path => new MergeInput(Path.GetFileName(path), StrictDbcParser.ParsePath(path)))
                .ToArray());
            MergeAnalysis analysis = await Task.Run(() => _maintenanceService.AnalyzeMerge(inputs));
            _analyzedMergeAnalysis = analysis;
            _analyzedMergePaths = paths;
            _mergeSummary = MaintenancePresentation.Summarize(analysis);
            MergeConflictSummaryText.Text = _mergeSummary.Text;
            MergeConflictsGrid.ItemsSource = MaintenancePresentation.BuildConflictRows(analysis);
            RunMergeButton.IsEnabled = _mergeSummary.CanExecute;
            SetStatus("合并冲突分析完成", !_mergeSummary.CanExecute || _mergeSummary.RequiresConfirmation);
        });
    }

    private async Task ExecuteMergeAsync()
    {
        if (_analyzedMergeAnalysis is null || _analyzedMergePaths is null || _mergeSummary is null) return;
        bool confirmed = !_mergeSummary.RequiresConfirmation || ConfirmMaintenance(_mergeSummary.Text);
        if (!MaintenancePresentation.CanProceed(_mergeSummary, confirmed)) return;
        if (!ConfirmDiscardDirty()) return;

        WorkspaceSnapshot snapshot = _workspace.CaptureSnapshot();
        IReadOnlyList<string> paths = _analyzedMergePaths;
        MergeAnalysis analyzedAnalysis = _analyzedMergeAnalysis;
        MergeConflictSummary analyzedSummary = _mergeSummary;
        await RunUiCommandAsync(async () =>
        {
            IReadOnlyList<MergeInput> inputs = await Task.Run(() => paths
                .Select(path => new MergeInput(Path.GetFileName(path), StrictDbcParser.ParsePath(path)))
                .ToArray());
            MergeAnalysis currentAnalysis = await Task.Run(() => _maintenanceService.AnalyzeMerge(inputs));
            MergeConflictSummary currentSummary = MaintenancePresentation.Summarize(currentAnalysis);
            if (currentSummary != analyzedSummary
                || !currentAnalysis.Conflicts.SequenceEqual(analyzedAnalysis.Conflicts))
            {
                InvalidateMergeAnalysis();
                throw new InvalidOperationException("输入 DBC 在冲突分析后已发生变化，请重新分析冲突后再执行合并。");
            }

            MergeResult result = await Task.Run(() => _maintenanceService.Merge(inputs));
            _workspace.ApplyMaintenanceDocument(result.Dbc, snapshot.Revision);
            RefreshDocument();
            SetStatus("DBC 合并完成，工作区有未保存更改", false);
        });
    }

    private void MoveSelectedMergeFile(int offset)
    {
        int selected = MergeFilesList.SelectedIndex;
        if (!_maintenance.MoveMergeFile(selected, offset)) return;
        MergeFilesList.SelectedIndex = selected + offset;
        InvalidateMergeAnalysis();
    }

    private void InvalidateMergeAnalysis()
    {
        _analyzedMergeAnalysis = null;
        _analyzedMergePaths = null;
        _mergeSummary = null;
        RunMergeButton.IsEnabled = false;
        MergeConflictsGrid.ItemsSource = null;
        MergeConflictSummaryText.Text = "文件列表已变化，请重新分析冲突。";
    }

    private bool ConfirmMaintenance(string message)
    {
        if (_confirmMaintenance is not null) return _confirmMaintenance(message);
        return MessageBox.Show(
            this,
            message + Environment.NewLine + "是否仍按当前文件顺序执行合并？",
            "确认 DBC 合并",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private bool ConfirmTargetOverwrite(string targetPath)
    {
        if (!File.Exists(targetPath)) return true;
        string message = $"目标文件已存在：{Path.GetFullPath(targetPath)}{Environment.NewLine}确定覆盖吗？";
        bool confirmed = _confirmMaintenance?.Invoke(message)
            ?? MessageBox.Show(
                this,
                message,
                "确认覆盖文件",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) == MessageBoxResult.Yes;
        if (!confirmed)
        {
            SetStatus("已取消转换，目标文件未修改。", true);
        }
        return confirmed;
    }

    private async void RunDiffButton_Click(object sender, RoutedEventArgs e)
    {
        string baseline = DiffBaselinePathTextBox.Text.Trim();
        string revised = DiffRevisedPathTextBox.Text.Trim();
        await RunUiCommandAsync(async () =>
        {
            var diff = await Task.Run(() => _tools.Compare(baseline, revised));
            CaptureDiffResult(diff, baseline, revised);
            DiffRowsGrid.ItemsSource = DiffDisplayBuilder.Build(diff);
            var summary = diff.Summary;
            DiffSummaryText.Text = $"报文 +{summary.MessagesAdded} / -{summary.MessagesRemoved} / 改 {summary.MessagesModified + summary.MessagesRenamed}  ·  "
                + $"信号 +{summary.SignalsAdded} / -{summary.SignalsRemoved} / 改 {summary.SignalsModified}  ·  "
                + $"破坏性 {summary.BreakingChanges}  ·  损坏注释 {summary.CorruptedComments}";
            SaveDiffMarkdownButton.IsEnabled = true;
            SaveDiffExcelButton.IsEnabled = true;
            SetStatus("版本对比完成", summary.BreakingChanges > 0 || summary.CorruptedComments > 0);
        });
    }

    private void SaveDiffMarkdownButton_Click(object sender, RoutedEventArgs e)
    {
        DiffResultSnapshot? result = _lastDiffResult;
        if (result == null) return;
        string? path = SelectSavePath("保存对比报告", "Markdown (*.md)|*.md", ".md", "dbc-diff.md");
        if (path == null) return;
        try
        {
            string content = new MarkdownDiffReporter(true).Render(
                result.Diff,
                result.BaselineName,
                result.RevisedName);
            WriteUtf8(path, content);
            SetStatus($"已保存 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void SaveDiffExcelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastDiffResult == null) return;
        string? path = SelectSavePath("保存 Excel 对比报告", "Excel 工作簿 (*.xlsx)|*.xlsx", ".xlsx", "dbc-diff.xlsx");
        if (path == null) return;
        await ExportDiffExcelAsync(path);
    }

    private async Task ExportDiffExcelAsync(string path)
    {
        DiffResultSnapshot? result = _lastDiffResult;
        if (result == null) return;

        await RunUiCommandAsync(async () =>
        {
            await Task.Run(() => new ExcelDiffReporter(true).WriteToFile(
                result.Diff,
                path,
                result.BaselineName,
                result.RevisedName));
            SetStatus($"已保存 {Path.GetFileName(path)}", false);
        });
    }

    private void CaptureDiffResult(DbcDiff diff, string baselinePath, string revisedPath)
    {
        _lastDiffResult = new DiffResultSnapshot(
            diff,
            Path.GetFileName(baselinePath),
            Path.GetFileName(revisedPath));
    }

    private sealed record DiffResultSnapshot(
        DbcDiff Diff,
        string BaselineName,
        string RevisedName);

    private async void RunCheckButton_Click(object sender, RoutedEventArgs e)
    {
        string path = CheckPathTextBox.Text.Trim();
        await RunUiCommandAsync(async () =>
        {
            var report = await Task.Run(() => _tools.Check(path));
            _lastCheckReport = report;
            CheckIssuesGrid.ItemsSource = report.Issues;
            CheckSummaryText.Text = $"Error {report.ErrorCount}  ·  Warning {report.WarningCount}  ·  共 {report.Issues.Count} 项";
            SaveCheckReportButton.IsEnabled = true;
            SetStatus("DBC 体检完成", report.ErrorCount > 0 || report.WarningCount > 0);
        });
    }

    private void SaveCheckReportButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastCheckReport == null) return;
        string? path = SelectSavePath("保存体检报告", "Markdown (*.md)|*.md", ".md", "dbc-check.md");
        if (path == null) return;
        try
        {
            WriteUtf8(path, CheckReporter.RenderMarkdown(_lastCheckReport, Path.GetFileName(CheckPathTextBox.Text)));
            SetStatus($"已保存 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void RunCgenButton_Click(object sender, RoutedEventArgs e)
    {
        string path = CgenPathTextBox.Text.Trim();
        bool includePhysical = CgenPhysicalCheckBox.IsChecked == true;
        await RunUiCommandAsync(async () =>
        {
            _generatedC = await Task.Run(() => _tools.GenerateC(path, includePhysical));
            CgenPreviewTextBox.Text = _generatedC;
            CgenSummaryText.Text = $"{Path.GetFileNameWithoutExtension(path)}.h · {_generatedC.Length:N0} 字符";
            SaveCgenButton.IsEnabled = true;
            SetStatus("C 代码生成完成", false);
        });
    }

    private void SaveCgenButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_generatedC)) return;
        string defaultName = Path.GetFileNameWithoutExtension(CgenPathTextBox.Text) + ".h";
        string? path = SelectSavePath("保存 C 头文件", "C 头文件 (*.h)|*.h", ".h", defaultName);
        if (path == null) return;
        try
        {
            WriteUtf8(path, _generatedC);
            SetStatus($"已保存 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void RunExportButton_Click(object sender, RoutedEventArgs e)
    {
        string path = ExportPathTextBox.Text.Trim();
        string? node = string.IsNullOrWhiteSpace(ExportNodeTextBox.Text) ? null : ExportNodeTextBox.Text.Trim();
        await RunUiCommandAsync(async () =>
        {
            _exportMarkdown = await Task.Run(() => _tools.Export(path, node));
            ExportPreviewTextBox.Text = _exportMarkdown;
            ExportSummaryText.Text = node == null ? "矩阵总览" : $"节点视角 · {node}";
            SaveExportButton.IsEnabled = true;
            SetStatus("Markdown 预览生成完成", false);
        });
    }

    private void SaveExportButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_exportMarkdown)) return;
        string? path = SelectSavePath("保存 Markdown", "Markdown (*.md)|*.md", ".md", "dbc-matrix.md");
        if (path == null) return;
        try
        {
            WriteUtf8(path, _exportMarkdown);
            SetStatus($"已保存 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void RefreshDocument()
    {
        uint? selectedId = _workspace.SelectedMessage?.ID;
        bool selectedExtended = _workspace.SelectedMessage?.IsExtID ?? false;
        var items = _workspace.Messages.Select(message => new MessageListItem(message)).ToList();
        _refreshingDocument = true;
        try
        {
            MessagesList.ItemsSource = items;
            if (selectedId.HasValue)
            {
                MessagesList.SelectedItem = items.SingleOrDefault(item =>
                    item.Model.ID == selectedId.Value && item.Model.IsExtID == selectedExtended);
            }
        }
        finally
        {
            _refreshingDocument = false;
        }

        string name = _workspace.FilePath == null ? "Untitled.dbc" : Path.GetFileName(_workspace.FilePath);
        EditorDocumentName.Text = name;
        DecodeDocumentName.Text = name;
        EditorDocumentState.Text = _workspace.IsDirty
            ? "有未保存更改"
            : _workspace.FilePath == null ? "空白文档" : "已保存";
        MessageCountText.Text = $"{items.Count} 条";
        RefreshNodeSelectors();
        RefreshSignals();
        UpdatePageSubtitle();
    }

    private void RefreshNodeSelectors()
    {
        string previousTransmitter = MessageTransmitterComboBox.Text.Trim();
        string previousReceiver = SignalReceiverComboBox.Text.Trim();
        string[] nodes = _workspace.Document.Nodes
            .Select(node => node.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        string? defaultNode = nodes.FirstOrDefault();
        MessageTransmitterComboBox.ItemsSource = nodes;
        SignalReceiverComboBox.ItemsSource = nodes;
        MessageTransmitterComboBox.SelectedItem = nodes.Contains(previousTransmitter, StringComparer.Ordinal)
            ? previousTransmitter
            : defaultNode;
        IReadOnlyList<string> receivers = SplitNames(previousReceiver);
        SignalReceiverComboBox.Text = receivers.Count > 0
                                      && receivers.All(receiver => nodes.Contains(receiver, StringComparer.Ordinal))
            ? previousReceiver
            : defaultNode ?? string.Empty;
        AddMessageButton.IsEnabled = defaultNode is not null;
    }

    private void ConversionPaths_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_refreshingConversionPaths || ConvertDbcToExcelButton is null) return;
        _refreshingConversionPaths = true;
        try
        {
            SuggestTargetFromTypedSource(
                ConversionDbcSourcePathTextBox,
                ConversionExcelTargetPathTextBox,
                ref _suggestedExcelTargetPath,
                ".xlsx");
            SuggestTargetFromTypedSource(
                ConversionExcelSourcePathTextBox,
                ConversionDbcTargetPathTextBox,
                ref _suggestedDbcTargetPath,
                ".dbc");
            RefreshConversionButtons();
        }
        finally
        {
            _refreshingConversionPaths = false;
        }
    }

    private void RefreshConversionButtons()
    {
        ConvertDbcToExcelButton.IsEnabled = IsValidConversionPair(
            ConversionDbcSourcePathTextBox.Text,
            ConversionExcelTargetPathTextBox.Text,
            new[] { ".dbc" },
            new[] { ".xlsx", ".xls" });
        ConvertExcelToDbcButton.IsEnabled = IsValidConversionPair(
            ConversionExcelSourcePathTextBox.Text,
            ConversionDbcTargetPathTextBox.Text,
            new[] { ".xlsx", ".xls" },
            new[] { ".dbc" });
    }

    private static bool IsValidConversionPair(
        string source,
        string target,
        IReadOnlyCollection<string> sourceExtensions,
        IReadOnlyCollection<string> targetExtensions)
    {
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target)) return false;
        try
        {
            string fullSource = Path.GetFullPath(source.Trim());
            string fullTarget = Path.GetFullPath(target.Trim());
            return sourceExtensions.Contains(Path.GetExtension(fullSource), StringComparer.OrdinalIgnoreCase)
                && targetExtensions.Contains(Path.GetExtension(fullTarget), StringComparer.OrdinalIgnoreCase)
                && File.Exists(fullSource)
                && !string.Equals(fullSource, fullTarget, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static string SuggestConvertedPath(string sourcePath, string targetExtension)
    {
        string fullSource = Path.GetFullPath(sourcePath.Trim());
        string directory = Path.GetDirectoryName(fullSource)
            ?? throw new ArgumentException("源文件路径必须包含目录。", nameof(sourcePath));
        string stem = Path.GetFileNameWithoutExtension(fullSource) + "-converted";
        string candidate = Path.Combine(directory, stem + targetExtension);
        for (int index = 2; File.Exists(candidate); index++)
        {
            candidate = Path.Combine(directory, $"{stem}-{index}{targetExtension}");
        }
        return candidate;
    }

    private static void SuggestTargetFromTypedSource(
        TextBox source,
        TextBox target,
        ref string? previousSuggestion,
        string targetExtension)
    {
        if (string.IsNullOrWhiteSpace(source.Text)) return;
        if (!string.IsNullOrWhiteSpace(target.Text)
            && !string.Equals(target.Text.Trim(), previousSuggestion, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            ApplySuggestedTarget(target, ref previousSuggestion, SuggestConvertedPath(source.Text, targetExtension));
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
        }
    }

    private static void ApplySuggestedTarget(TextBox target, ref string? previousSuggestion, string suggestion)
    {
        if (string.IsNullOrWhiteSpace(target.Text)
            || string.Equals(target.Text.Trim(), previousSuggestion, StringComparison.OrdinalIgnoreCase))
        {
            previousSuggestion = suggestion;
            target.Text = suggestion;
        }
    }

    private static string EncodingDisplayName(string encodingName)
        => EncodingCatalog.TryResolve(encodingName, out TargetEncoding encoding)
            ? EncodingCatalog.GetDisplayName(encoding)
            : encodingName;

    private void RefreshSignals()
    {
        Message? message = _workspace.SelectedMessage;
        SignalsGrid.ItemsSource = message?.Signals.Select(signal => new SignalDisplayRow(signal)).ToList();
        SelectedMessageTitle.Text = message == null ? "未选择报文" : $"{message.Name} · 0x{message.ID:X}";
        SignalCountText.Text = message == null ? "0 个信号" : $"{message.Signals.Count} 个信号 · DLC {message.DLC}";
        AddSignalButton.IsEnabled = message != null;
    }

    private void UpdatePageSubtitle()
    {
        if (NavigationList.SelectedItem is not NavigationItem selected) return;
        PageSubtitle.Text = selected.Id is "editor" or "decoder"
            ? (_workspace.FilePath == null ? "Untitled.dbc" : Path.GetFileName(_workspace.FilePath))
            : selected.Subtitle;
    }

    private bool ConfirmDiscardDirty()
    {
        if (!_workspace.IsDirty) return true;
        if (_confirmDiscardDirty != null) return _confirmDiscardDirty();
        return MessageBox.Show(
            this,
            "当前 DBC 有未保存更改，确定放弃吗？",
            "DBC Workbench",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    private string? SelectDbcFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "打开 DBC",
            Filter = "DBC 文件 (*.dbc)|*.dbc|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private string? SelectExcelFile()
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 Excel",
            Filter = ConversionExcelFilter,
            CheckFileExists = true,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private void BrowseInto(TextBox target)
    {
        string? path = SelectDbcFile();
        if (path != null) target.Text = path;
    }

    private string? SelectSavePath(string title, string filter, string extension, string fileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            Filter = filter,
            DefaultExt = extension,
            AddExtension = true,
            FileName = fileName,
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private Task RunUiCommandAsync(Func<Task> action) =>
        RunUiCommandWithFailureAsync(action, null);

    private async Task RunUiCommandWithFailureAsync(Func<Task> action, Action? onFailure)
    {
        if (_isBusy) return;
        SetBusy(true);
        SetStatus("处理中...", false);
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            onFailure?.Invoke();
            ShowError(exception);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool value)
    {
        _isBusy = value;
        WorkspaceHost.IsEnabled = !value;
    }

    private void SetStatus(string text, bool warning)
    {
        StatusText.Text = text;
        StatusDot.Fill = (System.Windows.Media.Brush)FindResource(warning ? "WarningBrush" : "SuccessBrush");
    }

    private void ShowError(Exception exception)
    {
        StatusText.Text = exception.Message;
        StatusDot.Fill = (System.Windows.Media.Brush)FindResource("DangerBrush");
        if (_errorPresenter is not null)
            _errorPresenter(exception.Message);
        else
            MessageBox.Show(this, exception.Message, "DBC Workbench", MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private static ushort ParseUShort(string text, string field)
    {
        if (!ushort.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort value))
            throw new ArgumentException($"{field} 必须是 0..65535 的整数");
        return value;
    }

    private static double ParseDouble(string text, string field)
    {
        if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value))
            throw new ArgumentException($"{field} 必须是有限数");
        return value;
    }

    private static IReadOnlyList<string> SplitNames(string text) => text
        .Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void WriteUtf8(string path, string content) =>
        File.WriteAllText(path, content, new UTF8Encoding(false));
}
