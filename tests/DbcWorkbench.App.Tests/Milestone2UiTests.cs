using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DbcWorkbench.App.Controls;
using DbcWorkbench.App.Presentation;
using DbcWorkbench.App.Services;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
public sealed class Milestone2UiTests
{
    [Test]
    [Apartment(ApartmentState.STA)]
    public void AnalysisLogReplayAndEcuCgen_WorkEndToEndInMainWindow()
    {
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(
                System.Windows.Threading.Dispatcher.CurrentDispatcher));
        var window = new MainWindow(() => true);
        try
        {
            var workspace = (StudioWorkspace)typeof(MainWindow)
                .GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            string sampleDbcPath = SampleCatalog.ResolveSamplePath("ev_powertrain_classic.dbc");
            workspace.Open(sampleDbcPath);
            typeof(MainWindow).GetMethod("RefreshDocument", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);

            var nav = Find<ListBox>(window, "NavigationList");

            // 1. Bus load & topology page
            nav.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "analysis");
            Assert.Multiple(() =>
            {
                Assert.That(Find<TextBlock>(window, "AnalysisNominalLoadText").Text, Does.EndWith("%"));
                Assert.That(Find<DataGrid>(window, "AnalysisNodesGrid").Items.Count, Is.EqualTo(5));
                Assert.That(Find<DataGrid>(window, "AnalysisMessagesGrid").Items.Count, Is.EqualTo(6));
                Assert.That(Find<NetworkTopologyControl>(window, "AnalysisTopologyControl"), Is.Not.Null);
            });

            // 2. Log replay page
            nav.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "logreplay");
            string sampleAscPath = SampleCatalog.ResolveSamplePath("ev_drive_cycle.asc");
            Find<TextBox>(window, "LogFilePathTextBox").Text = sampleAscPath;
            var replayTask = (Task)typeof(MainWindow)
                .GetMethod("ReplayLogAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, new object[] { sampleAscPath })!;
            PumpDispatcherUntil(replayTask);
            replayTask.GetAwaiter().GetResult();

            Assert.Multiple(() =>
            {
                Assert.That(Find<DataGrid>(window, "LogFramesGrid").Items.Count, Is.EqualTo(153));
                Assert.That(Find<ListBox>(window, "LogSignalsList").Items.Count, Is.GreaterThan(10));
                Assert.That(Find<Button>(window, "ExportLogCsvButton").IsEnabled, Is.True);
            });

            // 3. ECU-scoped C codegen
            nav.SelectedItem = NavigationCatalog.All.Single(i => i.Id == "cgen");
            Click(Find<Button>(window, "CgenUseCurrentButton"));
            Find<ComboBox>(window, "CgenNodeComboBox").SelectedItem = "VCU";
            Find<CheckBox>(window, "CgenEnumsCheckBox").IsChecked = true;
            Find<CheckBox>(window, "CgenInitCheckBox").IsChecked = true;
            Find<CheckBox>(window, "CgenE2ECheckBox").IsChecked = true;
            Click(Find<Button>(window, "RunCgenButton"));

            // Wait briefly for Task.Run completion via Dispatcher
            DateTime deadline = DateTime.UtcNow.AddSeconds(10);
            while (string.IsNullOrEmpty(Find<TextBox>(window, "CgenPreviewTextBox").Text)
                   && DateTime.UtcNow < deadline)
            {
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                    () => { },
                    System.Windows.Threading.DispatcherPriority.Background);
                Thread.Sleep(20);
            }

            string code = Find<TextBox>(window, "CgenPreviewTextBox").Text;
            Assert.Multiple(() =>
            {
                Assert.That(code, Does.Contain("目标 ECU：VCU"));
                Assert.That(code, Does.Contain("VCU_Status_pack("));
                Assert.That(code, Does.Contain("_init("));
                Assert.That(code, Does.Contain("VCU_TORQUECMD_DRIVEMODE_SPORT"));
            });
        }
        finally
        {
            window.Close();
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private static void PumpDispatcherUntil(Task task)
    {
        while (!task.IsCompleted)
        {
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(
                () => { },
                System.Windows.Threading.DispatcherPriority.Background);
            Thread.Sleep(15);
        }
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        (T)(root.FindName(name) ?? throw new AssertionException($"找不到控件 {name}"));

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
