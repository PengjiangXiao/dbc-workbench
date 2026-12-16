using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DbcWorkbench.Core;
using DbcWorkbench.Core.Analysis;
using DbcWorkbench.Core.Checks;
using DbcWorkbench.Core.CodeGen;
using DbcWorkbench.Core.Decode;
using DbcWorkbench.Core.Editing;
using DbcWorkbench.Core.Excel;
using DbcWorkbench.Core.Replay;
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
    private int? _editorMuxBranchFilter;
    private Signal? _selectedSignal;
    private Node? _selectedNode;
    private List<EncodeSignalRow> _encodeRows = new();
    private byte[]? _lastDecodedBytes;
    private Message? _lastDecodedMessage;
    private byte[]? _lastEncodedBytes;
    private bool _cgenUseCurrentDocument;
    private BusLoadReport? _lastBusLoadReport;
    private NetworkTopology? _lastTopology;
    private CanLogReplaySession? _lastReplaySession;
    private List<LogSignalSelectionItem> _logSignalSelections = new();
    private bool _sidebarCollapsed;
    private readonly List<OemExcelMappingTemplate> _excelTemplates = new(OemExcelMappingCatalog.BuiltIn);
    private SignalGroup? _selectedSignalGroup;
    private CustomPropertyRow? _selectedCustomProperty;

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
        SourceInitialized += (_, _) => ThemeManager.ApplyWindowTitleBarTheme(this, ThemeManager.CurrentTheme);
        MergeFilesList.ItemsSource = _maintenance.MergeFiles;
        EncodingTargetComboBox.ItemsSource = MaintenancePresentation.EncodingChoices;
        EncodingTargetComboBox.SelectedItem = MaintenancePresentation.EncodingChoices.First(choice => choice.IsEnabled);
        ConversionDbcEncodingComboBox.ItemsSource = MaintenancePresentation.DbcOutputEncodingChoices;
        ConversionDbcEncodingComboBox.SelectedIndex = 0;
        SampleComboBox.ItemsSource = SampleCatalog.All;
        SampleComboBox.SelectedIndex = 0;
        ConversionExcelTemplateComboBox.ItemsSource = _excelTemplates;
        ConversionExcelTemplateComboBox.SelectedIndex = 0;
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
            || MergePage == null || EncodingPage == null || AnalysisPage == null || LogReplayPage == null)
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
        AnalysisPage.Visibility = selected.Id == "analysis" ? Visibility.Visible : Visibility.Collapsed;
        LogReplayPage.Visibility = selected.Id == "logreplay" ? Visibility.Visible : Visibility.Collapsed;
        PageTitle.Text = selected.Title;
        UpdatePageSubtitle();
        StatusText.Text = "就绪";

        if (selected.Id == "analysis")
            RunBusAnalysis();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (SidebarColumn == null || MessageColumn == null || InspectorColumn == null) return;
        bool compact = e.NewSize.Width < 1320;
        if (!_sidebarCollapsed)
            SidebarColumn.Width = new GridLength(compact ? 172 : 210);
        MessageColumn.Width = new GridLength(compact ? 196 : 232);
        InspectorColumn.Width = new GridLength(compact ? 300 : 346);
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

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K)
        {
            OpenQuickSearch();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Escape && QuickSearchOverlay.Visibility == Visibility.Visible)
        {
            CloseQuickSearch();
            e.Handled = true;
            return;
        }

        if (_isBusy || EditorPage.Visibility != Visibility.Visible) return;
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Z)
        {
            UndoButton_Click(sender, e);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.Y)
        {
            RedoButton_Click(sender, e);
            e.Handled = true;
        }
    }

    private void SidebarToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        bool compact = ActualWidth > 0 && ActualWidth < 1320;
        SidebarColumn.Width = new GridLength(_sidebarCollapsed ? 68 : (compact ? 172 : 210));
        if (SidebarFooterBorder != null)
            SidebarFooterBorder.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;

        if (NavigationList != null)
        {
            NavigationList.ItemTemplate = (DataTemplate)FindResource(_sidebarCollapsed ? "CollapsedNavItemTemplate" : "ExpandedNavItemTemplate");
            NavigationList.ItemContainerStyle = (Style)FindResource(_sidebarCollapsed ? "CollapsedNavigationItemStyle" : "NavigationItemStyle");
            NavigationList.GroupStyle.Clear();
            NavigationList.GroupStyle.Add((GroupStyle)FindResource(_sidebarCollapsed ? "CollapsedNavGroupStyle" : "ExpandedNavGroupStyle"));
        }
    }

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        AppTheme next = ThemeManager.CurrentTheme == AppTheme.Light ? AppTheme.Dark : AppTheme.Light;
        ThemeManager.ApplyTheme(next, this);
        ThemeToggleButton.Content = next == AppTheme.Dark ? "☀ 浅色" : "☾ 深色";
        SetStatus(next == AppTheme.Dark ? "已切换至 Obsidian Dark 深色主题" : "已切换至 Daylight Slate 浅色主题", false);
    }

    private void HeaderDrcPillButton_Click(object sender, RoutedEventArgs e)
    {
        NavigationList.SelectedItem = NavigationCatalog.All.Single(item => item.Id == "check");
        RunCheckOnCurrentDocument();
    }

    private void QuickSearchTriggerButton_Click(object sender, RoutedEventArgs e) => OpenQuickSearch();
    private void CloseQuickSearchButton_Click(object sender, RoutedEventArgs e) => CloseQuickSearch();
    private void QuickSearchOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => CloseQuickSearch();
    private void QuickSearchDialog_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OpenQuickSearch()
    {
        QuickSearchOverlay.Visibility = Visibility.Visible;
        QuickSearchInputTextBox.Text = string.Empty;
        RefreshQuickSearchResults(string.Empty);
        QuickSearchInputTextBox.Focus();
    }

    private void CloseQuickSearch()
    {
        QuickSearchOverlay.Visibility = Visibility.Collapsed;
    }

    private void QuickSearchInputTextBox_TextChanged(object sender, TextChangedEventArgs e)
        => RefreshQuickSearchResults(QuickSearchInputTextBox.Text);

    private void QuickSearchInputTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && QuickSearchResultsList.Items.Count > 0)
        {
            int next = Math.Min(QuickSearchResultsList.Items.Count - 1, Math.Max(0, QuickSearchResultsList.SelectedIndex + 1));
            QuickSearchResultsList.SelectedIndex = next;
            QuickSearchResultsList.ScrollIntoView(QuickSearchResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && QuickSearchResultsList.Items.Count > 0)
        {
            int prev = Math.Max(0, QuickSearchResultsList.SelectedIndex - 1);
            QuickSearchResultsList.SelectedIndex = prev;
            QuickSearchResultsList.ScrollIntoView(QuickSearchResultsList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && QuickSearchResultsList.SelectedItem is QuickSearchResultItem hit)
        {
            ActivateQuickSearchResult(hit);
            e.Handled = true;
        }
    }

    private void QuickSearchResultsList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && QuickSearchResultsList.SelectedItem is QuickSearchResultItem hit)
        {
            ActivateQuickSearchResult(hit);
            e.Handled = true;
        }
    }

    private void QuickSearchResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (QuickSearchResultsList.SelectedItem is QuickSearchResultItem hit)
            ActivateQuickSearchResult(hit);
    }

    private void RefreshQuickSearchResults(string query)
    {
        string q = query.Trim();
        var results = new List<QuickSearchResultItem>();

        foreach (NavigationItem nav in NavigationCatalog.All)
        {
            if (string.IsNullOrEmpty(q)
                || nav.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || nav.Group.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new QuickSearchResultItem("页面", nav.Title, nav.Group, nav.Id));
            }
        }

        foreach (Message msg in _workspace.Messages)
        {
            string idHex = $"0x{msg.ID:X}";
            string pgnHint = J1939IdDecoder.TryDecode(msg.ID, msg.IsExtID, out J1939IdInfo? j1939)
                ? $" · PGN 0x{j1939!.Pgn:X4}"
                : string.Empty;
            if (string.IsNullOrEmpty(q)
                || msg.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || idHex.Contains(q, StringComparison.OrdinalIgnoreCase)
                || pgnHint.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new QuickSearchResultItem(
                    "报文",
                    $"{msg.Name} ({idHex})",
                    $"DLC {msg.DLC} · Tx {msg.Transmitter}{pgnHint}",
                    "editor",
                    msg.ID,
                    msg.IsExtID));
            }

            foreach (Signal sig in msg.Signals)
            {
                if (!string.IsNullOrEmpty(q) && (sig.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                                 || (!string.IsNullOrWhiteSpace(sig.Unit) && sig.Unit.Contains(q, StringComparison.OrdinalIgnoreCase))))
                {
                    results.Add(new QuickSearchResultItem(
                        "信号",
                        $"{msg.Name}.{sig.Name}",
                        $"Bit {sig.StartBit}|{sig.Length} {(string.IsNullOrWhiteSpace(sig.Unit) ? "" : sig.Unit)}",
                        "editor",
                        msg.ID,
                        msg.IsExtID,
                        sig.Name));
                }
            }
        }

        var capped = results.Take(40).ToList();
        QuickSearchResultsList.ItemsSource = capped;
        if (capped.Count > 0)
            QuickSearchResultsList.SelectedIndex = 0;
    }

    private void ActivateQuickSearchResult(QuickSearchResultItem item)
    {
        CloseQuickSearch();
        NavigationList.SelectedItem = NavigationCatalog.All.Single(n => n.Id == item.TargetPageId);
        if (item.MessageId.HasValue)
        {
            MessageSearchTextBox.Text = string.Empty;
            if (MessagesList.ItemsSource is IEnumerable<MessageListItem> items)
            {
                MessageListItem? targetMsg = items.FirstOrDefault(m => m.Model.ID == item.MessageId.Value && m.Model.IsExtID == item.IsExtended);
                if (targetMsg != null)
                {
                    MessagesList.SelectedItem = targetMsg;
                    MessagesList.ScrollIntoView(targetMsg);
                }
            }
            if (!string.IsNullOrEmpty(item.SignalName))
                SelectSignalRowByName(item.SignalName);
        }
    }

    private void UndoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !_workspace.Undo()) return;
        RefreshDocument();
        SetStatus("已撤销", false);
    }

    private void RedoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || !_workspace.Redo()) return;
        RefreshDocument();
        SetStatus("已重做", false);
    }

    private async void LoadSampleButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (SampleComboBox.SelectedItem is not SampleDbcEntry sample) return;
        if (!ConfirmDiscardDirty()) return;

        string path = SampleCatalog.ResolveSamplePath(sample.FileName);
        await OpenDocumentAsync(path);
    }

    private void MessageSearchTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_refreshingDocument) return;
        RefreshMessageList();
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
        {
            _workspace.SelectMessage(item.Model);
            _editorMuxBranchFilter = null;
            PopulateMessageForm(item.Model);
        }
        else
        {
            _workspace.SelectMessage(null);
            _editorMuxBranchFilter = null;
        }
        RefreshSignals();
    }

    private void AddMessageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            _workspace.AddMessage(BuildMessageDefinitionFromForm());
            RefreshDocument();
            SetStatus($"已新增报文 {MessageNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void UpdateMessageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _workspace.SelectedMessage is not { } selected) return;
        try
        {
            _workspace.UpdateMessage(selected.ID, selected.IsExtID, BuildMessageDefinitionFromForm());
            RefreshDocument();
            SetStatus($"已更新报文 {MessageNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DuplicateMessageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _workspace.SelectedMessage is not { } selected) return;
        try
        {
            _workspace.DuplicateMessage(selected.ID, selected.IsExtID);
            RefreshDocument();
            SetStatus($"已复制报文 {_workspace.SelectedMessage?.Name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DeleteMessageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _workspace.SelectedMessage is not { } selected) return;
        try
        {
            string name = selected.Name;
            _workspace.DeleteMessage(selected.ID, selected.IsExtID);
            RefreshDocument();
            SetStatus($"已删除报文 {name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void SignalsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingDocument || _isBusy) return;
        if (SignalsGrid.SelectedItem is SignalDisplayRow row)
        {
            _selectedSignal = row.Model;
            PopulateSignalForm(row.Model);
            EditorBitLayout.HighlightSignal(row.Model.Name);
        }
        else
        {
            _selectedSignal = null;
            EditorBitLayout.HighlightSignal(null);
        }
        UpdateSignalActionButtons();
        RefreshCustomProperties();
    }

    private void AddSignalButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            _workspace.AddSignal(BuildSignalDefinitionFromForm());
            RefreshDocument();
            SetStatus($"已新增信号 {SignalNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void UpdateSignalButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedSignal is null) return;
        try
        {
            string originalName = _selectedSignal.Name;
            _workspace.UpdateSignal(originalName, BuildSignalDefinitionFromForm());
            RefreshDocument();
            SelectSignalRowByName(SignalNameTextBox.Text.Trim());
            SetStatus($"已更新信号 {SignalNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DuplicateSignalButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedSignal is null) return;
        try
        {
            string sourceName = _selectedSignal.Name;
            _workspace.DuplicateSignal(sourceName);
            RefreshDocument();
            SetStatus($"已复制信号 {sourceName}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DeleteSignalButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedSignal is null) return;
        try
        {
            string name = _selectedSignal.Name;
            _workspace.DeleteSignal(name);
            _selectedSignal = null;
            RefreshDocument();
            SetStatus($"已删除信号 {name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void EditorBitLayout_SignalSelected(string signalName)
    {
        SelectSignalRowByName(signalName);
        if (EditorInspectorTabs.Items.Count > 1)
            EditorInspectorTabs.SelectedIndex = 1;
    }

    private void EditorBitLayout_EmptyBitClicked(ushort startBit)
    {
        SignalStartBitTextBox.Text = startBit.ToString(CultureInfo.InvariantCulture);
        if (EditorInspectorTabs.Items.Count > 1)
            EditorInspectorTabs.SelectedIndex = 1;
        SetStatus($"已将起始位设为 {startBit}", false);
    }

    private void EditorBitLayout_MuxBranchChanged(int? branch)
    {
        _editorMuxBranchFilter = branch;
        RefreshBitLayout();
    }

    private void NodesList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingDocument || _isBusy) return;
        if (NodesList.SelectedItem is NodeListItem item)
        {
            _selectedNode = item.Model;
            NodeNameTextBox.Text = item.Name;
            NodeCommentTextBox.Text = item.Comment;
        }
        else
        {
            _selectedNode = null;
        }
        UpdateNodeActionButtons();
        RefreshCustomProperties();
    }

    private void AddNodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            string name = NodeNameTextBox.Text.Trim();
            _workspace.AddNode(name, NodeCommentTextBox.Text);
            RefreshDocument();
            SetStatus($"已新增节点 {name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void UpdateNodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedNode is null) return;
        try
        {
            string oldName = _selectedNode.Name;
            string newName = NodeNameTextBox.Text.Trim();
            _workspace.UpdateNode(oldName, newName, NodeCommentTextBox.Text);
            RefreshDocument();
            SetStatus($"已更新节点 {newName}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DeleteNodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedNode is null) return;
        try
        {
            string name = _selectedNode.Name;
            _workspace.DeleteNode(name);
            _selectedNode = null;
            NodeNameTextBox.Clear();
            NodeCommentTextBox.Clear();
            RefreshDocument();
            SetStatus($"已删除节点 {name}", false);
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
            bool extended = DecodeExtendedCheckBox.IsChecked == true;
            var frame = _workspace.Decode(
                DecodeIdTextBox.Text,
                extended,
                DecodeDataTextBox.Text);
            DecodeResultsGrid.ItemsSource = frame.Signals;
            DecodeMessageSummary.Text = $"{frame.MessageName} · {frame.Signals.Count} 个活动信号 · DLC {frame.Data.Length}";
            _lastDecodedBytes = frame.Data;
            _lastDecodedMessage = _workspace.Document.Messages.FirstOrDefault(m =>
                m.ID == frame.CanId && m.IsExtID == frame.IsExtended);
            DecodeBitLayout.SetMatrix(
                _lastDecodedMessage != null ? BitLayoutMatrix.Build(_lastDecodedMessage) : null,
                _lastDecodedBytes);
            SetStatus($"已解码 {frame.MessageName}", false);
        }
        catch (Exception exception)
        {
            DecodeResultsGrid.ItemsSource = null;
            DecodeMessageSummary.Text = "解码失败";
            DecodeBitLayout.SetMatrix(null);
            ShowError(exception);
        }
    }

    private void EncodeMessageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshingDocument || _isBusy) return;
        RefreshEncodeGrid();
    }

    private void EncodeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (EncodeMessageComboBox.SelectedItem is not MessageListItem item) return;

        try
        {
            var values = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (EncodeSignalRow row in _encodeRows)
            {
                values[row.Name] = ParseDouble(row.PhysicalValueText, $"信号 {row.Name} 的物理值");
            }

            EncodedFrame encoded = _workspace.Encode(item.Model.ID, item.Model.IsExtID, values);
            EncodeHexOutputTextBox.Text = encoded.HexString;
            _lastEncodedBytes = encoded.Data;
            EncodeSummaryText.Text = $"{encoded.MessageName} (0x{encoded.CanId:X}) · {encoded.Signals.Count} 个活动信号 · DLC {encoded.Data.Length}";
            EncodeWarningsText.Text = encoded.Warnings.Count > 0
                ? string.Join("；", encoded.Warnings)
                : string.Empty;

            var byName = encoded.Signals.ToDictionary(s => s.Name, StringComparer.Ordinal);
            foreach (EncodeSignalRow row in _encodeRows)
            {
                row.RawPreviewText = byName.TryGetValue(row.Name, out EncodedSignalResult? res)
                    ? res.RawText
                    : "(未激活)";
            }

            EncodeBitLayout.SetMatrix(BitLayoutMatrix.Build(item.Model), _lastEncodedBytes);
            SetStatus($"已组帧 {encoded.MessageName}", encoded.Warnings.Count > 0);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void CopyEncodedHexButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(EncodeHexOutputTextBox.Text)) return;
        Clipboard.SetText(EncodeHexOutputTextBox.Text);
        SetStatus("已复制 Hex 载荷到剪贴板", false);
    }

    private void SendToDecoderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || EncodeMessageComboBox.SelectedItem is not MessageListItem item) return;
        if (string.IsNullOrWhiteSpace(EncodeHexOutputTextBox.Text))
        {
            EncodeButton_Click(sender, e);
            if (string.IsNullOrWhiteSpace(EncodeHexOutputTextBox.Text)) return;
        }

        DecodeIdTextBox.Text = $"0x{item.Model.ID:X}";
        DecodeExtendedCheckBox.IsChecked = item.Model.IsExtID;
        DecodeDataTextBox.Text = EncodeHexOutputTextBox.Text;
        DecoderModeTabs.SelectedIndex = 0;
        DecodeButton_Click(sender, e);
    }

    private void BrowseDiffBaselineButton_Click(object sender, RoutedEventArgs e) => BrowseInto(DiffBaselinePathTextBox);

    private void BrowseDiffRevisedButton_Click(object sender, RoutedEventArgs e) => BrowseInto(DiffRevisedPathTextBox);

    private void BrowseCheckButton_Click(object sender, RoutedEventArgs e) => BrowseInto(CheckPathTextBox);

    private void BrowseCgenButton_Click(object sender, RoutedEventArgs e)
    {
        BrowseInto(CgenPathTextBox);
        if (!string.IsNullOrWhiteSpace(CgenPathTextBox.Text) && File.Exists(CgenPathTextBox.Text))
        {
            _cgenUseCurrentDocument = false;
            try
            {
                Dbc loaded = StudioWorkspace.LoadDocument(CgenPathTextBox.Text.Trim());
                RefreshCgenNodeOptions(loaded);
            }
            catch { /* Ignore preview parse failures until RunCgen */ }
        }
    }

    private void CgenUseCurrentButton_Click(object sender, RoutedEventArgs e)
    {
        _cgenUseCurrentDocument = true;
        CgenPathTextBox.Text = _workspace.FilePath ?? "(当前编辑中的 DBC)";
        RefreshCgenNodeOptions(_workspace.Document);
        SetStatus("已切换到当前文档作为 C 代码生成源", false);
    }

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
            OemExcelMappingTemplate? template =
                ConversionExcelTemplateComboBox.SelectedItem as OemExcelMappingTemplate;
            FileConversionResult result = await Task.Run(() =>
                _fileConversionService.ConvertExcelToDbc(sourcePath, targetPath, outputEncoding, template));
            _lastConvertedDbcPath = result.OutputPath;
            OpenConvertedDbcButton.IsEnabled = true;
            ShowConversionResult(result);
            SetStatus($"已转换 {Path.GetFileName(result.OutputPath)}", false);
        }, ShowConversionFailure);
    }

    private void ConversionExcelTemplateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ConversionTemplateHintText == null) return;
        if (ConversionExcelTemplateComboBox.SelectedItem is OemExcelMappingTemplate tpl)
            ConversionTemplateHintText.Text = tpl.Description;
    }

    private void LoadExcelTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "导入 OEM Excel 映射模板 JSON",
            Filter = "JSON 模板 (*.json)|*.json|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            OemExcelMappingTemplate loaded = OemExcelMappingTemplate.LoadFromFile(dialog.FileName);
            int existingIdx = _excelTemplates.FindIndex(t => string.Equals(t.Id, loaded.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0) _excelTemplates[existingIdx] = loaded;
            else _excelTemplates.Add(loaded);
            ConversionExcelTemplateComboBox.ItemsSource = null;
            ConversionExcelTemplateComboBox.ItemsSource = _excelTemplates;
            ConversionExcelTemplateComboBox.SelectedItem = loaded;
            SetStatus($"已导入模板 {loaded.Name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void SaveExcelTemplateButton_Click(object sender, RoutedEventArgs e)
    {
        if (ConversionExcelTemplateComboBox.SelectedItem is not OemExcelMappingTemplate tpl) return;
        string? path = SelectSavePath("导出 OEM Excel 映射模板", "JSON (*.json)|*.json", ".json", $"{tpl.Id}.json");
        if (path == null) return;
        try
        {
            OemExcelMappingTemplate.SaveToFile(path, tpl);
            SetStatus($"已保存模板 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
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

    private void CheckUseCurrentButton_Click(object sender, RoutedEventArgs e) => RunCheckOnCurrentDocument();

    private void RunCheckOnCurrentDocument()
    {
        try
        {
            CheckReport report = DbcChecker.Check(_workspace.Document);
            _lastCheckReport = report;
            CheckIssuesGrid.ItemsSource = report.Issues;
            CheckSummaryText.Text = $"当前文档 · Error {report.ErrorCount}  ·  Warning {report.WarningCount}  ·  共 {report.Issues.Count} 项";
            SaveCheckReportButton.IsEnabled = true;
            SetStatus("当前 DBC 体检完成", report.ErrorCount > 0 || report.WarningCount > 0);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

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
        bool useCurrent = _cgenUseCurrentDocument || string.IsNullOrWhiteSpace(path) || path.StartsWith("(", StringComparison.Ordinal);
        string? selectedNode = CgenNodeComboBox.SelectedItem as string;
        if (string.Equals(selectedNode, "全部节点", StringComparison.Ordinal)) selectedNode = null;

        var options = new CGeneratorOptions
        {
            IncludePhysical = CgenPhysicalCheckBox.IsChecked == true,
            TargetNode = selectedNode,
            IncludeValueTableEnums = CgenEnumsCheckBox.IsChecked == true,
            IncludeInitHelpers = CgenInitCheckBox.IsChecked == true,
            IncludeE2EHooks = CgenE2ECheckBox.IsChecked == true,
        };

        if (useCurrent)
        {
            Dbc currentDoc = _workspace.Document;
            string currentName = _workspace.FilePath == null ? "Untitled.dbc" : Path.GetFileName(_workspace.FilePath);
            await RunUiCommandAsync(async () =>
            {
                _generatedC = await Task.Run(() => _tools.GenerateC(currentDoc, currentName, options));
                CgenPreviewTextBox.Text = _generatedC;
                string nodeSuffix = options.TargetNode == null ? string.Empty : $" · ECU {options.TargetNode}";
                CgenSummaryText.Text = $"{Path.GetFileNameWithoutExtension(currentName)}{nodeSuffix}.h · {_generatedC.Length:N0} 字符";
                SaveCgenButton.IsEnabled = true;
                SetStatus("C 代码生成完成", false);
            });
            return;
        }

        await RunUiCommandAsync(async () =>
        {
            _generatedC = await Task.Run(() => _tools.GenerateC(path, options));
            CgenPreviewTextBox.Text = _generatedC;
            string nodeSuffix = options.TargetNode == null ? string.Empty : $" · ECU {options.TargetNode}";
            CgenSummaryText.Text = $"{Path.GetFileNameWithoutExtension(path)}{nodeSuffix}.h · {_generatedC.Length:N0} 字符";
            SaveCgenButton.IsEnabled = true;
            SetStatus("C 代码生成完成", false);
        });
    }

    private void SaveCgenButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_generatedC)) return;
        string stem = string.IsNullOrWhiteSpace(CgenPathTextBox.Text) || CgenPathTextBox.Text.StartsWith("(", StringComparison.Ordinal)
            ? (_workspace.FilePath == null ? "Untitled" : Path.GetFileNameWithoutExtension(_workspace.FilePath))
            : Path.GetFileNameWithoutExtension(CgenPathTextBox.Text);
        string? selectedNode = CgenNodeComboBox.SelectedItem as string;
        if (!string.IsNullOrWhiteSpace(selectedNode) && !string.Equals(selectedNode, "全部节点", StringComparison.Ordinal))
            stem += "_" + selectedNode;
        string defaultName = stem + ".h";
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

    private void AnalysisConfig_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (AnalysisDataBitrateComboBox == null || AnalysisProtocolComboBox == null) return;
        string? tag = (AnalysisProtocolComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        AnalysisDataBitrateComboBox.IsEnabled = string.Equals(tag, "FD", StringComparison.Ordinal);
        if (AnalysisPage.Visibility == Visibility.Visible)
            RunBusAnalysis();
    }

    private void RunAnalysisButton_Click(object sender, RoutedEventArgs e) => RunBusAnalysis();

    private void RunBusAnalysis()
    {
        if (AnalysisProtocolComboBox == null) return;
        try
        {
            string? protoTag = (AnalysisProtocolComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            BusProtocolMode protocol = string.Equals(protoTag, "FD", StringComparison.Ordinal)
                ? BusProtocolMode.CanFd
                : BusProtocolMode.ClassicCan;
            int nominalBps = int.Parse((AnalysisNominalBitrateComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "500000", CultureInfo.InvariantCulture);
            int dataBps = int.Parse((AnalysisDataBitrateComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "2000000", CultureInfo.InvariantCulture);
            int? fallbackCycle = string.IsNullOrWhiteSpace(AnalysisFallbackCycleTextBox.Text)
                ? null
                : ParsePositiveInt(AnalysisFallbackCycleTextBox.Text, "假设周期");

            var options = new BusLoadOptions
            {
                Protocol = protocol,
                NominalBitrateBps = nominalBps,
                DataBitrateBps = dataBps,
                FallbackCycleTimeMs = fallbackCycle,
            };

            BusLoadReport report = BusLoadAnalyzer.Analyze(_workspace.Document, options);
            NetworkTopology topology = NetworkTopologyBuilder.Build(_workspace.Document, report);
            _lastBusLoadReport = report;
            _lastTopology = topology;

            AnalysisNominalLoadText.Text = $"{report.NominalLoadPercent:F2}%";
            AnalysisWorstLoadText.Text = $"{report.WorstCaseLoadPercent:F2}%";
            AnalysisHealthText.Text = report.HealthLabel;
            AnalysisHealthText.Foreground = (System.Windows.Media.Brush)FindResource(
                report.WorstCaseLoadPercent <= 50 ? "SuccessBrush" : report.WorstCaseLoadPercent <= 70 ? "WarningBrush" : "DangerBrush");
            AnalysisUtilizationText.Text = $"{report.AverageBitUtilizationPercent:F1}%";
            AnalysisPeriodicText.Text = $"{report.PeriodicMessageCount} / {report.AperiodicMessageCount}";

            if (AnalysisNominalLoadBar != null)
                AnalysisNominalLoadBar.Value = Math.Clamp(report.NominalLoadPercent, 0, 100);
            if (AnalysisWorstLoadBar != null)
                AnalysisWorstLoadBar.Value = Math.Clamp(report.WorstCaseLoadPercent, 0, 100);
            if (AnalysisUtilizationBar != null)
                AnalysisUtilizationBar.Value = Math.Clamp(report.AverageBitUtilizationPercent, 0, 100);

            AnalysisNodesGrid.ItemsSource = report.Nodes;
            AnalysisMessagesGrid.ItemsSource = report.Messages;
            AnalysisTopologyControl.SetTopology(topology);
            SetStatus($"已完成总线分析：最坏负载 {report.WorstCaseLoadPercent:F2}%（{report.HealthLabel}）", report.WorstCaseLoadPercent > 70);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void ExportAnalysisMarkdownButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastBusLoadReport == null || _lastTopology == null)
            RunBusAnalysis();
        if (_lastBusLoadReport == null || _lastTopology == null) return;

        string? path = SelectSavePath("导出总线分析报告", "Markdown (*.md)|*.md", ".md", "bus-analysis.md");
        if (path == null) return;
        try
        {
            string dbcName = _workspace.FilePath == null ? "Untitled.dbc" : Path.GetFileName(_workspace.FilePath);
            WriteUtf8(path, BusAnalysisReporter.RenderMarkdown(_lastBusLoadReport, _lastTopology, dbcName));
            SetStatus($"已保存 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void BrowseLogButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "打开 CAN 日志",
            Filter = "CAN 日志 (*.blf;*.asc;*.csv)|*.blf;*.asc;*.csv|BLF 二进制日志 (*.blf)|*.blf|ASC 文件 (*.asc)|*.asc|CSV 文件 (*.csv)|*.csv|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(this) == true)
            LogFilePathTextBox.Text = dialog.FileName;
    }

    private async void LoadSampleLogButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            string logPath = SampleCatalog.ResolveSamplePath("ev_drive_cycle.asc");
            if (_workspace.Messages.Count == 0 && !_workspace.IsDirty)
            {
                string sampleDbc = SampleCatalog.ResolveSamplePath("ev_powertrain_classic.dbc");
                await OpenDocumentAsync(sampleDbc);
            }
            LogFilePathTextBox.Text = logPath;
            await ReplayLogAsync(logPath);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private async void RunLogReplayButton_Click(object sender, RoutedEventArgs e)
    {
        string path = LogFilePathTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            ShowError(new ArgumentException("请先选择 CAN 日志文件或点击「加载示例日志」"));
            return;
        }
        await ReplayLogAsync(path);
    }

    private async Task ReplayLogAsync(string logPath)
    {
        Dbc currentDoc = _workspace.Document;
        await RunUiCommandAsync(async () =>
        {
            CanLogReplaySession session = await Task.Run(() =>
            {
                CanLogParseResult parsed = CanLogParser.ParseFile(logPath);
                return CanLogDecoder.Decode(currentDoc, parsed);
            });

            _lastReplaySession = session;
            LogFramesGrid.ItemsSource = session.Frames;
            var preferredKeys = session.Series
                .Where(s => s.MaxValue > s.MinValue)
                .OrderByDescending(s => s.Points.Select(p => p.PhysicalValue).Distinct().Count())
                .ThenBy(s => s.Key, StringComparer.Ordinal)
                .Take(3)
                .Select(s => s.Key)
                .ToHashSet(StringComparer.Ordinal);
            if (preferredKeys.Count == 0)
            {
                preferredKeys = session.Series
                    .Take(3)
                    .Select(s => s.Key)
                    .ToHashSet(StringComparer.Ordinal);
            }

            _logSignalSelections = session.Series
                .Select(s => new LogSignalSelectionItem(s) { IsSelected = preferredKeys.Contains(s.Key) })
                .ToList();
            RefreshLogSignalList();
            UpdateLogPlot();
            ExportLogCsvButton.IsEnabled = session.Series.Count > 0;
            LogReplaySummaryText.Text = $"{session.SourceFormat} · 匹配 {session.MatchedFrames}/{session.TotalFrames} 帧 · 时长 {session.DurationSeconds:F2}s · 解析出 {session.Series.Count} 个信号";
            SetStatus($"日志解码完成：匹配 {session.MatchedFrames} 帧", session.MatchedFrames == 0);
        });
    }

    private void LogSignalSearchTextBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshLogSignalList();

    private void LogSignalCheckBox_Changed(object sender, RoutedEventArgs e) => UpdateLogPlot();

    private void LogPlotOption_Changed(object sender, RoutedEventArgs e) => UpdateLogPlot();

    private void RefreshLogSignalList()
    {
        if (LogSignalsList == null) return;
        string filter = LogSignalSearchTextBox?.Text?.Trim() ?? string.Empty;
        var filtered = string.IsNullOrEmpty(filter)
            ? _logSignalSelections
            : _logSignalSelections.Where(item => item.Series.Key.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        LogSignalsList.ItemsSource = filtered;
    }

    private void UpdateLogPlot()
    {
        if (LogSignalPlot == null || LogNormalizedOverlayCheckBox == null) return;
        var selected = _logSignalSelections
            .Where(item => item.IsSelected)
            .Select(item => item.Series)
            .Take(6)
            .ToList();
        LogSignalPlot.SetSeries(selected, LogNormalizedOverlayCheckBox.IsChecked == true);
    }

    private void ExportLogCsvButton_Click(object sender, RoutedEventArgs e)
    {
        if (_lastReplaySession == null) return;
        var selected = _logSignalSelections
            .Where(item => item.IsSelected)
            .Select(item => item.Series)
            .ToList();
        if (selected.Count == 0) selected = _lastReplaySession.Series.Take(6).ToList();

        string? path = SelectSavePath("导出信号曲线 CSV", "CSV (*.csv)|*.csv", ".csv", "decoded-signals.csv");
        if (path == null) return;
        try
        {
            WriteUtf8(path, CanLogDecoder.ExportSeriesToCsv(selected));
            SetStatus($"已导出 {Path.GetFileName(path)}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private static int ParsePositiveInt(string text, string field)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value <= 0)
            throw new ArgumentException($"{field} 必须是大于 0 的整数");
        return value;
    }

    private sealed class LogSignalSelectionItem
    {
        public LogSignalSelectionItem(SignalTimeSeries series) => Series = series;
        public SignalTimeSeries Series { get; }
        public bool IsSelected { get; set; }
        public string StatsText => string.Create(
            CultureInfo.InvariantCulture,
            $"[{Series.MinValue:G4} .. {Series.MaxValue:G4}] {Series.Unit} ({Series.Points.Count} 点)");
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
        RefreshMessageList();

        string name = _workspace.FilePath == null ? "Untitled.dbc" : Path.GetFileName(_workspace.FilePath);
        EditorDocumentName.Text = name;
        DecodeDocumentName.Text = name;
        if (HeaderDocumentNameText != null)
            HeaderDocumentNameText.Text = name;
        if (HeaderDirtyDot != null)
            HeaderDirtyDot.Visibility = _workspace.IsDirty ? Visibility.Visible : Visibility.Collapsed;
        EditorDocumentState.Text = _workspace.IsDirty
            ? "有未保存更改"
            : _workspace.FilePath == null ? "空白文档" : "已保存";
        UndoButton.IsEnabled = _workspace.CanUndo;
        RedoButton.IsEnabled = _workspace.CanRedo;

        RefreshNodeSelectors();
        RefreshNodesList();
        if (_workspace.SelectedMessage != null)
            PopulateMessageForm(_workspace.SelectedMessage);
        RefreshCgenNodeOptions(_workspace.Document);
        RefreshSignals();
        RefreshEncodeMessageList();
        UpdatePageSubtitle();
        UpdateHeaderDrcBadge();
        if (AnalysisPage.Visibility == Visibility.Visible)
            RunBusAnalysis();
    }

    private void UpdateHeaderDrcBadge()
    {
        if (HeaderDrcPillText == null) return;
        CheckReport report = DbcChecker.Check(_workspace.Document);
        if (report.ErrorCount > 0)
        {
            HeaderDrcPillText.Text = $"✕ {report.ErrorCount} 错误";
            HeaderDrcPillText.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
        }
        else if (report.WarningCount > 0)
        {
            HeaderDrcPillText.Text = $"⚠ {report.WarningCount} 警告";
            HeaderDrcPillText.SetResourceReference(TextBlock.ForegroundProperty, "WarningBrush");
        }
        else
        {
            HeaderDrcPillText.Text = "✓ 0 问题";
            HeaderDrcPillText.SetResourceReference(TextBlock.ForegroundProperty, "SuccessBrush");
        }
    }

    private void RefreshCgenNodeOptions(Dbc dbc)
    {
        if (CgenNodeComboBox == null) return;
        string? prev = CgenNodeComboBox.SelectedItem as string;
        var items = new List<string> { "全部节点" };
        items.AddRange(dbc.Nodes.Select(n => n.Name).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal));
        CgenNodeComboBox.ItemsSource = items;
        CgenNodeComboBox.SelectedItem = prev != null && items.Contains(prev, StringComparer.Ordinal) ? prev : "全部节点";
    }

    private void RefreshMessageList()
    {
        uint? selectedId = _workspace.SelectedMessage?.ID;
        bool selectedExtended = _workspace.SelectedMessage?.IsExtID ?? false;
        string filter = MessageSearchTextBox?.Text?.Trim() ?? string.Empty;

        var allItems = _workspace.Messages.Select(message => new MessageListItem(message)).ToList();
        var filteredItems = string.IsNullOrEmpty(filter)
            ? allItems
            : allItems.Where(item =>
                item.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || item.IdText.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || item.Model.Signals.Any(s => s.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                .ToList();

        _refreshingDocument = true;
        try
        {
            MessagesList.ItemsSource = filteredItems;
            if (selectedId.HasValue)
            {
                MessagesList.SelectedItem = filteredItems.SingleOrDefault(item =>
                    item.Model.ID == selectedId.Value && item.Model.IsExtID == selectedExtended);
            }
        }
        finally
        {
            _refreshingDocument = false;
        }

        MessageCountText.Text = string.IsNullOrEmpty(filter)
            ? $"{allItems.Count} 条"
            : $"{filteredItems.Count}/{allItems.Count} 条";
    }

    private void RefreshNodesList()
    {
        string? previousNode = _selectedNode?.Name;
        var items = _workspace.Document.Nodes.Select(node => new NodeListItem(node)).ToList();
        _refreshingDocument = true;
        try
        {
            NodesList.ItemsSource = items;
            if (!string.IsNullOrEmpty(previousNode))
            {
                NodesList.SelectedItem = items.FirstOrDefault(n =>
                    string.Equals(n.Name, previousNode, StringComparison.Ordinal));
            }
            _selectedNode = (NodesList.SelectedItem as NodeListItem)?.Model;
        }
        finally
        {
            _refreshingDocument = false;
        }
        UpdateNodeActionButtons();
    }

    private void RefreshEncodeMessageList()
    {
        uint? prevId = (EncodeMessageComboBox.SelectedItem as MessageListItem)?.Model.ID;
        bool prevExt = (EncodeMessageComboBox.SelectedItem as MessageListItem)?.Model.IsExtID ?? false;
        var items = _workspace.Messages.Select(m => new MessageListItem(m)).ToList();
        _refreshingDocument = true;
        try
        {
            EncodeMessageComboBox.ItemsSource = items;
            EncodeMessageComboBox.SelectedItem = (prevId.HasValue
                ? items.FirstOrDefault(i => i.Model.ID == prevId.Value && i.Model.IsExtID == prevExt)
                : null) ?? items.FirstOrDefault();
        }
        finally
        {
            _refreshingDocument = false;
        }
        RefreshEncodeGrid();
    }

    private void RefreshEncodeGrid()
    {
        if (EncodeMessageComboBox.SelectedItem is MessageListItem item)
        {
            _encodeRows = item.Model.Signals.Select(s => new EncodeSignalRow(s)).ToList();
            EncodeSignalsGrid.ItemsSource = _encodeRows;
            EncodeButton.IsEnabled = true;
            CopyEncodedHexButton.IsEnabled = true;
            SendToDecoderButton.IsEnabled = true;
            EncodeBitLayout.SetMatrix(BitLayoutMatrix.Build(item.Model));
        }
        else
        {
            _encodeRows = new List<EncodeSignalRow>();
            EncodeSignalsGrid.ItemsSource = null;
            EncodeButton.IsEnabled = false;
            CopyEncodedHexButton.IsEnabled = false;
            SendToDecoderButton.IsEnabled = false;
            EncodeBitLayout.SetMatrix(null);
        }
        EncodeHexOutputTextBox.Clear();
        EncodeWarningsText.Text = string.Empty;
        EncodeSummaryText.Text = "选择报文后输入物理值或枚举，点击生成 Hex";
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
        string? prevSignalName = _selectedSignal?.Name;
        var rows = message?.Signals.Select(signal => new SignalDisplayRow(signal)).ToList();
        _refreshingDocument = true;
        try
        {
            SignalsGrid.ItemsSource = rows;
            if (rows != null && !string.IsNullOrEmpty(prevSignalName))
            {
                SignalsGrid.SelectedItem = rows.FirstOrDefault(r =>
                    string.Equals(r.Name, prevSignalName, StringComparison.Ordinal));
            }
            _selectedSignal = (SignalsGrid.SelectedItem as SignalDisplayRow)?.Model;
        }
        finally
        {
            _refreshingDocument = false;
        }

        SelectedMessageTitle.Text = message == null ? "未选择报文" : $"{message.Name} · 0x{message.ID:X}";
        SignalCountText.Text = message == null ? "0 个信号" : $"{message.Signals.Count} 个信号 · DLC {message.DLC}";
        AddSignalButton.IsEnabled = message != null;
        UpdateMessageButton.IsEnabled = message != null;
        DuplicateMessageButton.IsEnabled = message != null;
        DeleteMessageButton.IsEnabled = message != null;
        UpdateSignalActionButtons();
        RefreshBitLayout();
        RefreshSignalGroups();
        RefreshCustomProperties();
    }

    private void RefreshBitLayout()
    {
        Message? message = _workspace.SelectedMessage;
        EditorBitLayout.SetMatrix(message != null ? BitLayoutMatrix.Build(message, _editorMuxBranchFilter) : null);
        EditorBitLayout.HighlightSignal(_selectedSignal?.Name);
    }

    private void SelectSignalRowByName(string signalName)
    {
        if (SignalsGrid.ItemsSource is not IEnumerable<SignalDisplayRow> rows) return;
        SignalDisplayRow? match = rows.FirstOrDefault(r =>
            string.Equals(r.Name, signalName, StringComparison.Ordinal));
        if (match != null)
        {
            SignalsGrid.SelectedItem = match;
            SignalsGrid.ScrollIntoView(match);
        }
    }

    private void UpdateSignalActionButtons()
    {
        bool hasSignal = _selectedSignal != null;
        UpdateSignalButton.IsEnabled = hasSignal;
        DuplicateSignalButton.IsEnabled = hasSignal;
        DeleteSignalButton.IsEnabled = hasSignal;
    }

    private void UpdateNodeActionButtons()
    {
        bool hasNode = _selectedNode != null;
        UpdateNodeButton.IsEnabled = hasNode;
        DeleteNodeButton.IsEnabled = hasNode;
    }

    private void PopulateMessageForm(Message message)
    {
        MessageNameTextBox.Text = message.Name;
        MessageIdTextBox.Text = $"0x{message.ID:X}";
        MessageDlcTextBox.Text = message.DLC.ToString(CultureInfo.InvariantCulture);
        MessageExtendedCheckBox.IsChecked = message.IsExtID;
        if (!string.IsNullOrWhiteSpace(message.Transmitter))
            MessageTransmitterComboBox.SelectedItem = message.Transmitter;
        if (MessageAdditionalTransmittersTextBox != null)
            MessageAdditionalTransmittersTextBox.Text = message.AdditionalTransmitters != null
                ? string.Join(", ", message.AdditionalTransmitters)
                : string.Empty;
        MessageCommentTextBox.Text = message.Comment ?? string.Empty;
        MessageCycleTimeTextBox.Text = DbcPropertyHelper.TryGetCycleTimeMs(message, out int cycleMs)
            ? cycleMs.ToString(CultureInfo.InvariantCulture)
            : string.Empty;
        string format = DbcPropertyHelper.TryGetFrameFormat(message, out string fmt) ? fmt : string.Empty;
        MessageFrameFormatComboBox.SelectedItem = MessageFrameFormatComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Content?.ToString(), format, StringComparison.Ordinal))
            ?? MessageFrameFormatComboBox.Items[0];
        UpdateMessageJ1939Badge();
    }

    private void MessageIdentityInput_Changed(object sender, RoutedEventArgs e) => UpdateMessageJ1939Badge();

    private void UpdateMessageJ1939Badge()
    {
        if (MessageJ1939Badge == null || MessageJ1939Text == null) return;
        bool isExt = MessageExtendedCheckBox.IsChecked == true;
        if (!isExt)
        {
            MessageJ1939Badge.Visibility = Visibility.Collapsed;
            return;
        }
        try
        {
            uint id = FrameDecoder.ParseCanId(MessageIdTextBox.Text, isExtended: true);
            if (J1939IdDecoder.TryDecode(id, isExtended: true, out J1939IdInfo? info) && info != null)
            {
                MessageJ1939Text.Text = info.Summary;
                MessageJ1939Badge.Visibility = Visibility.Visible;
                return;
            }
        }
        catch
        {
            // Ignore partial input while typing
        }
        MessageJ1939Badge.Visibility = Visibility.Collapsed;
    }

    private void PopulateSignalForm(Signal signal)
    {
        SignalNameTextBox.Text = signal.Name;
        SignalStartBitTextBox.Text = signal.StartBit.ToString(CultureInfo.InvariantCulture);
        SignalLengthTextBox.Text = signal.Length.ToString(CultureInfo.InvariantCulture);
        SignalByteOrderComboBox.SelectedIndex = signal.ByteOrder == 0 ? 1 : 0;
        SignalValueTypeComboBox.SelectedItem = SignalValueTypeComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => string.Equals(item.Content?.ToString(), signal.ValueType.ToString(), StringComparison.Ordinal));
        SignalFactorTextBox.Text = signal.Factor.ToString("G17", CultureInfo.InvariantCulture);
        SignalOffsetTextBox.Text = signal.Offset.ToString("G17", CultureInfo.InvariantCulture);
        SignalMinimumTextBox.Text = signal.Minimum.ToString("G17", CultureInfo.InvariantCulture);
        SignalMaximumTextBox.Text = signal.Maximum.ToString("G17", CultureInfo.InvariantCulture);
        SignalUnitTextBox.Text = signal.Unit ?? string.Empty;
        SignalReceiverComboBox.Text = signal.Receiver != null ? string.Join(", ", signal.Receiver) : string.Empty;
        SignalMultiplexingTextBox.Text = signal.Multiplexing ?? string.Empty;
        SignalStartValueTextBox.Text = DbcPropertyHelper.TryGetStartValueRaw(signal, out double raw)
            ? raw.ToString("G10", CultureInfo.InvariantCulture)
            : string.Empty;
        SignalValueTableTextBox.Text = ValueTableText.Format(signal.ValueTableMap);
        SignalCommentTextBox.Text = signal.Comment ?? string.Empty;
    }

    private DbcMessageDefinition BuildMessageDefinitionFromForm()
    {
        bool extended = MessageExtendedCheckBox.IsChecked == true;
        uint id = FrameDecoder.ParseCanId(MessageIdTextBox.Text, extended);
        int? cycleTimeMs = string.IsNullOrWhiteSpace(MessageCycleTimeTextBox.Text)
            ? null
            : ParseNonNegativeInt(MessageCycleTimeTextBox.Text, "周期");
        string? frameFormat = (MessageFrameFormatComboBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        if (string.IsNullOrWhiteSpace(frameFormat)) frameFormat = null;

        string[] extraTx = (MessageAdditionalTransmittersTextBox?.Text ?? string.Empty)
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new DbcMessageDefinition
        {
            Id = id,
            IsExtended = extended,
            Name = MessageNameTextBox.Text.Trim(),
            Dlc = ParseUShort(MessageDlcTextBox.Text, "DLC"),
            Transmitter = MessageTransmitterComboBox.Text.Trim(),
            AdditionalTransmitters = extraTx,
            Comment = MessageCommentTextBox.Text,
            CycleTimeMs = cycleTimeMs,
            FrameFormat = frameFormat,
        };
    }

    private void RefreshSignalGroups()
    {
        if (SignalGroupsList == null) return;
        Message? message = _workspace.SelectedMessage;
        string? prevName = _selectedSignalGroup?.Name;
        var items = message?.SignalGroups.Select(g => new SignalGroupListItem(g)).ToList();
        SignalGroupsList.ItemsSource = items;
        if (items != null && !string.IsNullOrEmpty(prevName))
            SignalGroupsList.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Name, prevName, StringComparison.Ordinal));
        _selectedSignalGroup = (SignalGroupsList.SelectedItem as SignalGroupListItem)?.Model;

        if (AddSignalGroupButton != null) AddSignalGroupButton.IsEnabled = message != null;
        if (UpdateSignalGroupButton != null) UpdateSignalGroupButton.IsEnabled = message != null && _selectedSignalGroup != null;
        if (DeleteSignalGroupButton != null) DeleteSignalGroupButton.IsEnabled = message != null && _selectedSignalGroup != null;
    }

    private void SignalGroupsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SignalGroupsList.SelectedItem is SignalGroupListItem item)
        {
            _selectedSignalGroup = item.Model;
            SignalGroupNameTextBox.Text = item.Model.Name;
            SignalGroupRepetitionsTextBox.Text = item.Model.Repetitions.ToString(CultureInfo.InvariantCulture);
            SignalGroupSignalsTextBox.Text = string.Join(", ", item.Model.SignalNames ?? Array.Empty<string>());
        }
        else
        {
            _selectedSignalGroup = null;
        }
        UpdateSignalGroupButton.IsEnabled = _workspace.SelectedMessage != null && _selectedSignalGroup != null;
        DeleteSignalGroupButton.IsEnabled = _workspace.SelectedMessage != null && _selectedSignalGroup != null;
    }

    private void AddSignalGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _workspace.SelectedMessage == null) return;
        try
        {
            _workspace.AddSignalGroup(BuildSignalGroupDefinitionFromForm());
            RefreshDocument();
            SetStatus($"已新增信号组 {SignalGroupNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void UpdateSignalGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _workspace.SelectedMessage == null || _selectedSignalGroup == null) return;
        try
        {
            _workspace.UpdateSignalGroup(_selectedSignalGroup.Name, BuildSignalGroupDefinitionFromForm());
            RefreshDocument();
            SetStatus($"已更新信号组 {SignalGroupNameTextBox.Text.Trim()}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DeleteSignalGroupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _workspace.SelectedMessage == null || _selectedSignalGroup == null) return;
        try
        {
            string name = _selectedSignalGroup.Name;
            _workspace.DeleteSignalGroup(name);
            RefreshDocument();
            SetStatus($"已删除信号组 {name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private DbcSignalGroupDefinition BuildSignalGroupDefinitionFromForm()
    {
        int reps = ParsePositiveInt(SignalGroupRepetitionsTextBox.Text, "重复次数");
        string[] signals = (SignalGroupSignalsTextBox.Text ?? string.Empty)
            .Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new DbcSignalGroupDefinition(SignalGroupNameTextBox.Text.Trim(), reps, signals);
    }

    private DbcPropertyScope CurrentPropertyScope()
    {
        string? tag = (CustomPropertyScopeComboBox?.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        return tag switch
        {
            "Global" => DbcPropertyScope.Global,
            "Node" => DbcPropertyScope.Node,
            "Signal" => DbcPropertyScope.Signal,
            _ => DbcPropertyScope.Message,
        };
    }

    private void CustomPropertyScopeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshCustomProperties();

    private void RefreshCustomProperties()
    {
        if (CustomPropertiesGrid == null) return;
        DbcPropertyScope scope = CurrentPropertyScope();
        IReadOnlyList<DbcCustomPropertyItem> items = DbcPropertyHelper.GetProperties(
            _workspace.Document,
            scope,
            _selectedNode?.Name,
            _workspace.SelectedMessage?.ID,
            _workspace.SelectedMessage?.IsExtID,
            _selectedSignal?.Name);

        string? prevProp = _selectedCustomProperty?.Name;
        var rows = items.Select(p => new CustomPropertyRow(
            p.Name,
            p.DataType.ToString(),
            p.ValueText,
            p.DefaultText,
            p.ConstraintSummary,
            p)).ToList();

        CustomPropertiesGrid.ItemsSource = rows;
        if (!string.IsNullOrEmpty(prevProp))
            CustomPropertiesGrid.SelectedItem = rows.FirstOrDefault(r => string.Equals(r.Name, prevProp, StringComparison.Ordinal));
        _selectedCustomProperty = CustomPropertiesGrid.SelectedItem as CustomPropertyRow;
        if (SaveCustomPropertyValueButton != null)
            SaveCustomPropertyValueButton.IsEnabled = _selectedCustomProperty != null;
        if (DeleteCustomPropertyDefButton != null)
            DeleteCustomPropertyDefButton.IsEnabled = _selectedCustomProperty != null;
    }

    private void CustomPropertiesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedCustomProperty = CustomPropertiesGrid.SelectedItem as CustomPropertyRow;
        if (_selectedCustomProperty != null)
            CustomPropertyValueTextBox.Text = _selectedCustomProperty.ValueText;
        SaveCustomPropertyValueButton.IsEnabled = _selectedCustomProperty != null;
        DeleteCustomPropertyDefButton.IsEnabled = _selectedCustomProperty != null;
    }

    private void SaveCustomPropertyValueButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedCustomProperty == null) return;
        try
        {
            DbcPropertyScope scope = CurrentPropertyScope();
            _workspace.SetCustomPropertyValue(
                scope,
                _selectedCustomProperty.Name,
                CustomPropertyValueTextBox.Text,
                _selectedNode?.Name,
                _workspace.SelectedMessage?.ID,
                _workspace.SelectedMessage?.IsExtID,
                _selectedSignal?.Name);
            RefreshDocument();
            SetStatus($"已更新属性 {_selectedCustomProperty.Name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void AddCustomPropertyDefButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        try
        {
            DbcPropertyScope scope = CurrentPropertyScope();
            string typeTag = (NewPropTypeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "Integer";
            CustomPropertyDataType dataType = Enum.Parse<CustomPropertyDataType>(typeTag);
            string extra = NewPropExtraTextBox.Text.Trim();
            double? minVal = null;
            double? maxVal = null;
            IReadOnlyList<string>? enumVals = null;

            if (dataType == CustomPropertyDataType.Enum)
            {
                enumVals = extra.Split(new[] { ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            }
            else if (dataType is CustomPropertyDataType.Integer or CustomPropertyDataType.Float && extra.Contains("..", StringComparison.Ordinal))
            {
                string[] bounds = extra.Split("..", 2, StringSplitOptions.TrimEntries);
                if (double.TryParse(bounds[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double minParsed))
                    minVal = minParsed;
                if (double.TryParse(bounds[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double maxParsed))
                    maxVal = maxParsed;
            }

            var spec = new DbcCustomPropertySpec(
                NewPropNameTextBox.Text.Trim(),
                dataType,
                NewPropDefaultTextBox.Text.Trim(),
                minVal,
                maxVal,
                enumVals);
            _workspace.AddCustomPropertyDefinition(scope, spec);
            RefreshDocument();
            SetStatus($"已新增属性定义 {spec.Name}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private void DeleteCustomPropertyDefButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || _selectedCustomProperty == null) return;
        try
        {
            string propName = _selectedCustomProperty.Name;
            _workspace.RemoveCustomPropertyDefinition(CurrentPropertyScope(), propName);
            RefreshDocument();
            SetStatus($"已移除属性 {propName}", false);
        }
        catch (Exception exception)
        {
            ShowError(exception);
        }
    }

    private DbcSignalDefinition BuildSignalDefinitionFromForm()
    {
        var selectedOrder = (ComboBoxItem)SignalByteOrderComboBox.SelectedItem;
        var selectedType = (ComboBoxItem)SignalValueTypeComboBox.SelectedItem;
        double? startValueRaw = string.IsNullOrWhiteSpace(SignalStartValueTextBox.Text)
            ? null
            : ParseDouble(SignalStartValueTextBox.Text, "初始 Raw 值");
        IReadOnlyDictionary<int, string> valueTable = ValueTableText.Parse(SignalValueTableTextBox.Text);

        return new DbcSignalDefinition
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
            ValueTable = valueTable,
            Comment = SignalCommentTextBox.Text,
            StartValueRaw = startValueRaw,
        };
    }

    private static int ParseNonNegativeInt(string text, string field)
    {
        if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < 0)
            throw new ArgumentException($"{field} 必须是非负整数");
        return value;
    }

    private void UpdatePageSubtitle()
    {
        if (NavigationList.SelectedItem is not NavigationItem selected) return;
        PageSubtitle.Text = selected.Id is "editor" or "decoder" or "analysis" or "logreplay"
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
