using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using DbcWorkbench.App.Presentation;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
[Apartment(ApartmentState.STA)]
public sealed class MaintenanceWindowTests
{
    [Test]
    public void Navigation_ShowsThreeIndependentMaintenancePages()
    {
        var window = new MainWindow(() => true);
        try
        {
            var navigation = Find<ListBox>(window, "NavigationList");
            var conversion = Find<Border>(window, "ConversionPage");
            var merge = Find<Border>(window, "MergePage");
            var encoding = Find<Border>(window, "EncodingPage");

            navigation.SelectedItem = NavigationCatalog.All.Single(item => item.Id == "conversion");
            Assert.Multiple(() =>
            {
                Assert.That(conversion.Visibility, Is.EqualTo(Visibility.Visible));
                Assert.That(merge.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(encoding.Visibility, Is.EqualTo(Visibility.Collapsed));
            });

            navigation.SelectedItem = NavigationCatalog.All.Single(item => item.Id == "merge");
            Assert.Multiple(() =>
            {
                Assert.That(conversion.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(merge.Visibility, Is.EqualTo(Visibility.Visible));
                Assert.That(encoding.Visibility, Is.EqualTo(Visibility.Collapsed));
            });

            navigation.SelectedItem = NavigationCatalog.All.Single(item => item.Id == "encoding");
            Assert.Multiple(() =>
            {
                Assert.That(conversion.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(merge.Visibility, Is.EqualTo(Visibility.Collapsed));
                Assert.That(encoding.Visibility, Is.EqualTo(Visibility.Visible));
            });
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void ConversionPage_ContainsBothDirectionsAndExplicitOpenAction()
    {
        var window = new MainWindow(() => true);
        try
        {
            Assert.Multiple(() =>
            {
                Assert.That(Find<TextBox>(window, "ConversionDbcSourcePathTextBox"), Is.Not.Null);
                Assert.That(Find<TextBox>(window, "ConversionExcelTargetPathTextBox"), Is.Not.Null);
                Assert.That(Find<TextBox>(window, "ConversionExcelSourcePathTextBox"), Is.Not.Null);
                Assert.That(Find<TextBox>(window, "ConversionDbcTargetPathTextBox"), Is.Not.Null);
                Assert.That(Find<Button>(window, "ConvertDbcToExcelButton").IsEnabled, Is.False);
                Assert.That(Find<Button>(window, "ConvertExcelToDbcButton").IsEnabled, Is.False);
                Assert.That(
                    ((DbcOutputEncodingChoice)Find<ComboBox>(window, "ConversionDbcEncodingComboBox").SelectedItem).Value,
                    Is.EqualTo(EasyUDE.TargetEncoding.GBK));
                Assert.That(Find<Button>(window, "OpenConvertedDbcButton").IsEnabled, Is.False);
                Assert.That(window.FindName("MaintenanceTabs"), Is.Null);
            });
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void ConversionPaths_EnableOnlyValidPairsAndSuggestNonDestructiveTargets()
    {
        var window = new MainWindow(() => true);
        string directory = Path.Combine(Path.GetTempPath(), $"dbc-workbench-ui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        string dbcSourcePath = Path.Combine(directory, "CAN1.dbc");
        string excelSourcePath = Path.Combine(directory, "CAN1.xlsx");
        File.WriteAllText(dbcSourcePath, "source");
        File.WriteAllText(excelSourcePath, "source");
        try
        {
            var dbcSource = Find<TextBox>(window, "ConversionDbcSourcePathTextBox");
            var excelTarget = Find<TextBox>(window, "ConversionExcelTargetPathTextBox");
            var dbcToExcel = Find<Button>(window, "ConvertDbcToExcelButton");
            var excelSource = Find<TextBox>(window, "ConversionExcelSourcePathTextBox");
            var dbcTarget = Find<TextBox>(window, "ConversionDbcTargetPathTextBox");
            var excelToDbc = Find<Button>(window, "ConvertExcelToDbcButton");

            dbcSource.Text = dbcSourcePath;
            excelTarget.Text = Path.Combine(directory, "CAN1-converted.xlsx");
            excelSource.Text = excelSourcePath;
            dbcTarget.Text = Path.Combine(directory, "CAN1-converted.dbc");

            Assert.Multiple(() =>
            {
                Assert.That(dbcToExcel.IsEnabled, Is.True);
                Assert.That(excelToDbc.IsEnabled, Is.True);
                Assert.That(InvokeStatic<string>("SuggestConvertedPath", dbcSourcePath, ".xlsx"),
                    Is.EqualTo(Path.Combine(directory, "CAN1-converted.xlsx")));
                Assert.That(InvokeStatic<string>("SuggestConvertedPath", excelSourcePath, ".dbc"),
                    Is.EqualTo(Path.Combine(directory, "CAN1-converted.dbc")));
            });

            File.WriteAllText(Path.Combine(directory, "CAN1-converted.xlsx"), "existing");
            File.WriteAllText(Path.Combine(directory, "CAN1-converted-2.xlsx"), "existing");
            Assert.That(InvokeStatic<string>("SuggestConvertedPath", dbcSourcePath, ".xlsx"),
                Is.EqualTo(Path.Combine(directory, "CAN1-converted-3.xlsx")));

            string customExcelTarget = Path.Combine(directory, "my-output.xlsx");
            string customDbcTarget = Path.Combine(directory, "my-output.dbc");
            excelTarget.Text = customExcelTarget;
            dbcTarget.Text = customDbcTarget;
            string secondDbcSource = Path.Combine(directory, "CAN2.dbc");
            string secondExcelSource = Path.Combine(directory, "CAN2.xlsx");
            File.WriteAllText(secondDbcSource, "source");
            File.WriteAllText(secondExcelSource, "source");
            dbcSource.Text = secondDbcSource;
            excelSource.Text = secondExcelSource;
            Assert.Multiple(() =>
            {
                Assert.That(excelTarget.Text, Is.EqualTo(customExcelTarget));
                Assert.That(dbcTarget.Text, Is.EqualTo(customDbcTarget));
            });

            excelTarget.Text = Path.Combine(directory, "CAN1.txt");
            dbcTarget.Text = excelSourcePath;
            Assert.Multiple(() =>
            {
                Assert.That(dbcToExcel.IsEnabled, Is.False);
                Assert.That(excelToDbc.IsEnabled, Is.False);
            });

            dbcSource.Text = Path.Combine(directory, "missing.dbc");
            excelTarget.Text = Path.Combine(directory, "missing-converted.xlsx");
            Assert.That(dbcToExcel.IsEnabled, Is.False);
        }
        finally
        {
            window.Close();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Test]
    public void MergeConflictGrid_UsesFlexibleDetailColumnsAndFullTextTooltips()
    {
        var window = new MainWindow(() => true);
        try
        {
            DataGrid grid = Find<DataGrid>(window, "MergeConflictsGrid");
            const string fullDetail =
                "这是一条用于验证完整提示文本的很长冲突说明，包含来源文件、冲突对象和处理建议，不能因为列宽有限而截断。";
            grid.ItemsSource = new[]
            {
                new MergeConflictRow(
                    "需确认",
                    "重复报文名称",
                    "VehicleStatus",
                    "1. baseline-with-a-very-long-file-name.dbc",
                    "2. revised-with-a-very-long-file-name.dbc",
                    fullDetail),
            };
            Find<ListBox>(window, "NavigationList").SelectedItem =
                NavigationCatalog.All.Single(item => item.Id == "merge");
            window.Show();
            window.UpdateLayout();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
            grid.ScrollIntoView(grid.Items[0]);
            grid.UpdateLayout();
            var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromIndex(0);
            FrameworkElement detailContent = grid.Columns[5].GetCellContent(row);
            DataGridCell detailCell = FindVisualParent<DataGridCell>(detailContent);
            Assert.Multiple(() =>
            {
                Assert.That(grid.Columns[3].Width.IsStar, Is.True);
                Assert.That(grid.Columns[4].Width.IsStar, Is.True);
                Assert.That(grid.Columns[5].Width.IsStar, Is.True);
                Assert.That(grid.CellStyle, Is.Not.Null);
                Assert.That(detailCell.ToolTip, Is.EqualTo(fullDetail));
            });
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void ConversionExcelDialogs_ListBothWorkbookFormatsAndDefaultToXlsx()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        string filter = (string)typeof(MainWindow).GetField("ConversionExcelFilter", flags)!.GetRawConstantValue()!;
        string defaultExtension = (string)typeof(MainWindow).GetField("ConversionExcelDefaultExtension", flags)!.GetRawConstantValue()!;

        Assert.Multiple(() =>
        {
            Assert.That(filter, Does.Contain("Excel 工作簿 (*.xlsx;*.xls)|*.xlsx;*.xls"));
            Assert.That(filter, Does.Contain("Excel 2007+ (*.xlsx)|*.xlsx"));
            Assert.That(filter, Does.Contain("Excel 97-2003 (*.xls)|*.xls"));
            Assert.That(defaultExtension, Is.EqualTo(".xlsx"));
        });
    }

    [Test]
    public void MergeAndEncodingPages_KeepExistingControls()
    {
        var window = new MainWindow(() => true);
        try
        {
            var add = Find<Button>(window, "AddMergeFileButton");
            var remove = Find<Button>(window, "RemoveMergeFileButton");
            var up = Find<Button>(window, "MoveMergeFileUpButton");
            var down = Find<Button>(window, "MoveMergeFileDownButton");
            var combo = Find<ComboBox>(window, "EncodingTargetComboBox");

            Assert.Multiple(() =>
            {
                foreach (Button button in new[] { add, remove, up, down })
                {
                    Assert.That(button.Width, Is.GreaterThanOrEqualTo(34));
                    Assert.That(button.Height, Is.GreaterThanOrEqualTo(34));
                    Assert.That(button.ToolTip?.ToString(), Is.Not.Empty);
                }
                Assert.That(combo.Items.Count, Is.GreaterThan(0));
            });
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    public void IndependentPages_KeepCoreControlsInsideAtMinimumWindowSize()
    {
        var window = new MainWindow(() => true)
        {
            Width = 1040,
            Height = 700,
        };
        window.Show();
        try
        {
            var navigation = Find<ListBox>(window, "NavigationList");
            (string Page, string[] Controls)[] pages =
            {
                ("conversion", new[] { "ConversionDbcSourcePathTextBox", "ConvertDbcToExcelButton", "ConversionDbcTargetPathTextBox", "ConvertExcelToDbcButton", "OpenConvertedDbcButton" }),
                ("merge", new[] { "MergeFilesList", "MergeConflictSummaryText", "MergeConflictsGrid", "AnalyzeMergeButton", "RunMergeButton" }),
                ("encoding", new[] { "EncodingSourcePathTextBox", "EncodingTargetPathTextBox", "EncodingTargetComboBox", "RunEncodingConversionButton" }),
            };

            foreach ((string pageId, string[] controls) in pages)
            {
                navigation.SelectedItem = NavigationCatalog.All.Single(item => item.Id == pageId);
                window.UpdateLayout();
                window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
                Border page = Find<Border>(window, pageId switch
                {
                    "conversion" => "ConversionPage",
                    "merge" => "MergePage",
                    _ => "EncodingPage",
                });
                foreach (string controlName in controls)
                {
                    FrameworkElement control = Find<FrameworkElement>(window, controlName);
                    Point topLeft = control.TranslatePoint(new Point(0, 0), page);
                    Assert.Multiple(() =>
                    {
                        Assert.That(control.ActualWidth, Is.GreaterThan(0), controlName);
                        Assert.That(control.ActualHeight, Is.GreaterThan(0), controlName);
                        Assert.That(topLeft.X, Is.GreaterThanOrEqualTo(-0.5), controlName);
                        Assert.That(topLeft.Y, Is.GreaterThanOrEqualTo(-0.5), controlName);
                        Assert.That(topLeft.X + control.ActualWidth, Is.LessThanOrEqualTo(page.ActualWidth + 0.5), controlName);
                        Assert.That(topLeft.Y + control.ActualHeight, Is.LessThanOrEqualTo(page.ActualHeight + 0.5), controlName);
                    });
                }
            }
        }
        finally
        {
            window.Close();
        }
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        root.FindName(name) as T ?? throw new AssertionException($"找不到控件 {name}");

    private static T FindVisualParent<T>(DependencyObject child) where T : DependencyObject
    {
        DependencyObject? current = child;
        while (current is not null)
        {
            if (current is T match) return match;
            current = System.Windows.Media.VisualTreeHelper.GetParent(current);
        }
        throw new AssertionException($"找不到可视父元素 {typeof(T).Name}");
    }

    private static T InvokeStatic<T>(string method, params object[] arguments) =>
        (T)(typeof(MainWindow).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, arguments) ?? throw new AssertionException($"{method} 没有返回值"));
}
