using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DbcWorkbench.App.Controls;
using DbcWorkbench.App.Presentation;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Excel;
using DbcWorkbench.Core.Replay;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
public sealed class Milestone3AndThemeUiTests
{
    [Test]
    [Apartment(ApartmentState.STA)]
    public void ThemeSwitchSidebarCollapseQuickSearchJ1939AndAdvancedEditing_WorkCleanly()
    {
        var window = new MainWindow(() => true);
        try
        {
            var workspace = (StudioWorkspace)typeof(MainWindow)
                .GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            MethodInfo refreshDoc = typeof(MainWindow).GetMethod("RefreshDocument", BindingFlags.Instance | BindingFlags.NonPublic)!;

            // 1. Theme switch Light -> Dark -> Light
            Assert.That(ThemeManager.CurrentTheme, Is.EqualTo(AppTheme.Light));
            Click(Find<Button>(window, "ThemeToggleButton"));
            Assert.That(ThemeManager.CurrentTheme, Is.EqualTo(AppTheme.Dark));
            Click(Find<Button>(window, "ThemeToggleButton"));
            Assert.That(ThemeManager.CurrentTheme, Is.EqualTo(AppTheme.Light));

            // 2. Sidebar collapse / expand with ShortTitle rail
            Assert.That(NavigationCatalog.All.All(n => !string.IsNullOrWhiteSpace(n.ShortTitle)), Is.True);
            var sidebarCol = (ColumnDefinition)window.FindName("SidebarColumn")!;
            double expandedWidth = sidebarCol.Width.Value;
            Click(Find<Button>(window, "SidebarToggleButton"));
            Assert.That(sidebarCol.Width.Value, Is.EqualTo(68));
            Assert.That(sidebarCol.Width.Value, Is.LessThan(expandedWidth));
            Assert.That(Find<ListBox>(window, "NavigationList").ItemTemplate,
                Is.SameAs(window.FindResource("CollapsedNavItemTemplate")));
            Click(Find<Button>(window, "SidebarToggleButton"));
            Assert.That(sidebarCol.Width.Value, Is.EqualTo(expandedWidth));
            Assert.That(Find<ListBox>(window, "NavigationList").ItemTemplate,
                Is.SameAs(window.FindResource("ExpandedNavItemTemplate")));

            // 3. J1939 badge appears on 29-bit extended frame and hides on 11-bit standard frame
            workspace.Open(SampleCatalog.ResolveSamplePath("j1939_heavy_truck.dbc"));
            refreshDoc.Invoke(window, null);
            Assert.That(Find<Border>(window, "MessageJ1939Badge").Visibility, Is.EqualTo(Visibility.Visible));
            Assert.That(Find<TextBlock>(window, "MessageJ1939Text").Text, Does.Contain("PGN"));

            Find<CheckBox>(window, "MessageExtendedCheckBox").IsChecked = false;
            Assert.That(Find<Border>(window, "MessageJ1939Badge").Visibility, Is.EqualTo(Visibility.Collapsed));

            // 4. Quick Search (Ctrl+K) filters and navigates to signal
            workspace.Open(SampleCatalog.ResolveSamplePath("ev_powertrain_classic.dbc"));
            refreshDoc.Invoke(window, null);
            Click(Find<Button>(window, "QuickSearchTriggerButton"));
            var overlay = Find<Grid>(window, "QuickSearchOverlay");
            Assert.That(overlay.Visibility, Is.EqualTo(Visibility.Visible));

            Find<TextBox>(window, "QuickSearchInputTextBox").Text = "PackVoltage";
            var resultsList = Find<ListBox>(window, "QuickSearchResultsList");
            Assert.That(resultsList.Items.Count, Is.GreaterThanOrEqualTo(1));
            var hit = (QuickSearchResultItem)resultsList.Items[0]!;
            typeof(MainWindow).GetMethod("ActivateQuickSearchResult", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, new object[] { hit });
            Assert.That(overlay.Visibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(((SignalDisplayRow)Find<DataGrid>(window, "SignalsGrid").SelectedItem!).Name, Is.EqualTo("PackVoltage"));

            // 5. Advanced tab SIG_GROUP_ & CustomProperty CRUD
            Find<TabControl>(window, "EditorInspectorTabs").SelectedIndex = 3;
            Find<TextBox>(window, "SignalGroupNameTextBox").Text = "PackSafetyGrp";
            Find<TextBox>(window, "SignalGroupRepetitionsTextBox").Text = "1";
            Find<TextBox>(window, "SignalGroupSignalsTextBox").Text = "PackVoltage, PackCurrent";
            Click(Find<Button>(window, "AddSignalGroupButton"));
            Assert.That(Find<ListBox>(window, "SignalGroupsList").Items.Count, Is.EqualTo(1));

            // 6. Conversion page template selector
            var nav = Find<ListBox>(window, "NavigationList");
            nav.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "conversion");
            var tplCombo = Find<ComboBox>(window, "ConversionExcelTemplateComboBox");
            Assert.That(((OemExcelMappingTemplate)tplCombo.SelectedItem!).IsStandardWorkbench, Is.True);
            tplCombo.SelectedIndex = 1;
            Assert.That(((OemExcelMappingTemplate)tplCombo.SelectedItem!).Id, Is.EqualTo("oem-cn-flat"));

            // 7. SignalPlotControl decimation & zoom/reset
            var plot = new SignalPlotControl();
            var bigPoints = Enumerable.Range(0, 5000)
                .Select(i => new SignalSamplePoint(i * 0.001, Math.Sin(i * 0.05) * 100, string.Empty))
                .ToList();
            var decimated = SignalPlotControl.DecimateVisiblePoints(bigPoints, 0.0, 5.0, 400);
            Assert.That(decimated.Count, Is.LessThanOrEqualTo(400));
            plot.SetSeries(new[] { new SignalTimeSeries("M.S", "M", "S", "V", bigPoints, -100, 100, 0) }, true);
            plot.ResetZoom();

            // 8. NetworkTopologyControl ResetView
            var topo = Find<NetworkTopologyControl>(window, "AnalysisTopologyControl");
            topo.ResetView();
        }
        finally
        {
            ThemeManager.ApplyTheme(AppTheme.Light, window);
            window.Close();
        }
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        (T)(root.FindName(name) ?? throw new AssertionException($"找不到控件 {name}"));

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
