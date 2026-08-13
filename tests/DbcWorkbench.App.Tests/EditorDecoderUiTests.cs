using System.Threading;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using DbcWorkbench.App.Services;
using DbcWorkbench.Core.Editing;
using EasyDbc.Models;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
public sealed class EditorDecoderUiTests
{
    [Test]
    [Apartment(ApartmentState.STA)]
    public void BusyState_DisablesWorkspaceAndBlocksDocumentEdits()
    {
        var window = new MainWindow(() => true);
        try
        {
            MethodInfo setBusy = typeof(MainWindow).GetMethod(
                "SetBusy",
                BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new AssertionException("MainWindow 缺少统一 busy 状态");
            var workspaceHost = Find<Grid>(window, "WorkspaceHost");
            Find<TextBox>(window, "MessageNameTextBox").Text = "BlockedEdit";
            Find<TextBox>(window, "MessageIdTextBox").Text = "0x120";

            setBusy.Invoke(window, new object[] { true });
            Click(Find<Button>(window, "AddMessageButton"));

            Assert.Multiple(() =>
            {
                Assert.That(workspaceHost.IsEnabled, Is.False);
                Assert.That(Find<ListBox>(window, "MessagesList").Items, Is.Empty);
            });

            setBusy.Invoke(window, new object[] { false });
            Assert.That(workspaceHost.IsEnabled, Is.True);
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void EditorAndDecoderButtons_FormACompleteUiWorkflow()
    {
        var window = new MainWindow(() => true);
        try
        {
            TextBox messageName = Find<TextBox>(window, "MessageNameTextBox");
            TextBox messageId = Find<TextBox>(window, "MessageIdTextBox");
            messageName.Text = "VehicleStatus";
            messageId.Text = "0x120";
            Click(Find<Button>(window, "AddMessageButton"));

            var messages = Find<ListBox>(window, "MessagesList");
            Assert.That(messages.Items.Count, Is.EqualTo(1));
            Assert.That(messages.SelectedIndex, Is.EqualTo(0));

            Find<TextBox>(window, "SignalNameTextBox").Text = "VehicleSpeed";
            Find<TextBox>(window, "SignalStartBitTextBox").Text = "0";
            Find<TextBox>(window, "SignalLengthTextBox").Text = "16";
            Find<TextBox>(window, "SignalFactorTextBox").Text = "0.01";
            Find<TextBox>(window, "SignalMaximumTextBox").Text = "655.35";
            Find<TextBox>(window, "SignalUnitTextBox").Text = "km/h";
            Click(Find<Button>(window, "AddSignalButton"));

            var signals = Find<DataGrid>(window, "SignalsGrid");
            Assert.That(signals.Items.Count, Is.EqualTo(1));

            Find<ListBox>(window, "NavigationList").SelectedIndex = 1;
            Find<TextBox>(window, "DecodeIdTextBox").Text = "0x120";
            Find<TextBox>(window, "DecodeDataTextBox").Text = "10 27 00 00 00 00 00 00";
            Click(Find<Button>(window, "DecodeButton"));

            var decoded = Find<DataGrid>(window, "DecodeResultsGrid");
            Assert.That(decoded.Items.Count, Is.EqualTo(1));
            Assert.That(Find<TextBlock>(window, "DecodeMessageSummary").Text,
                Does.Contain("VehicleStatus").And.Contain("1 个活动信号"));
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void EditorNodeSelectors_FollowOpenedDocumentNodesInsteadOfStaleEcuDefault()
    {
        var window = new MainWindow(() => true);
        try
        {
            var workspace = (StudioWorkspace)typeof(MainWindow)
                .GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Dbc document = DbcDocumentEditor.AddMessage(
                new Dbc(new[] { new Node { Name = "VCU" } }, Array.Empty<Message>(),
                    Array.Empty<EnvironmentVariable>(), Array.Empty<CustomProperty>()),
                new DbcMessageDefinition { Id = 0x100, Name = "Existing", Dlc = 8, Transmitter = "VCU" });
            typeof(StudioWorkspace).GetMethod("ApplyMaintenanceDocument")!
                .Invoke(workspace, new object[] { document, workspace.CaptureSnapshot().Revision });
            typeof(MainWindow).GetMethod("RefreshDocument", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);

            ComboBox transmitter = Find<ComboBox>(window, "MessageTransmitterComboBox");
            ComboBox receiver = Find<ComboBox>(window, "SignalReceiverComboBox");

            Assert.Multiple(() =>
            {
                Assert.That(transmitter.Text, Is.EqualTo("VCU"));
                Assert.That(receiver.Text, Is.EqualTo("VCU"));
                Assert.That(transmitter.Items.Cast<string>(), Is.EqualTo(new[] { "VCU" }));
                Assert.That(receiver.Items.Cast<string>(), Is.EqualTo(new[] { "VCU" }));
            });

            Find<TextBox>(window, "MessageNameTextBox").Text = "AddedMessage";
            Find<TextBox>(window, "MessageIdTextBox").Text = "0x101";
            Click(Find<Button>(window, "AddMessageButton"));
            Find<TextBox>(window, "SignalNameTextBox").Text = "AddedSignal";
            Find<TextBox>(window, "SignalStartBitTextBox").Text = "0";
            Find<TextBox>(window, "SignalLengthTextBox").Text = "8";
            Click(Find<Button>(window, "AddSignalButton"));

            Message added = workspace.Document.Messages.Single(message => message.Name == "AddedMessage");
            Assert.Multiple(() =>
            {
                Assert.That(added.Transmitter, Is.EqualTo("VCU"));
                Assert.That(added.Signals.Single().Receiver, Is.EqualTo(new[] { "VCU" }));
            });
        }
        finally
        {
            window.Close();
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void EditorNodeSelectors_PreserveExistingSelectionAcrossDocumentRefresh()
    {
        var window = new MainWindow(() => true);
        try
        {
            var workspace = (StudioWorkspace)typeof(MainWindow)
                .GetField("_workspace", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Dbc document = new(
                new[] { new Node { Name = "VCU" }, new Node { Name = "HCU" } },
                Array.Empty<Message>(),
                Array.Empty<EnvironmentVariable>(),
                Array.Empty<CustomProperty>());
            typeof(StudioWorkspace).GetMethod("ApplyMaintenanceDocument")!
                .Invoke(workspace, new object[] { document, workspace.CaptureSnapshot().Revision });
            typeof(MainWindow).GetMethod("RefreshDocument", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);

            ComboBox transmitter = Find<ComboBox>(window, "MessageTransmitterComboBox");
            ComboBox receiver = Find<ComboBox>(window, "SignalReceiverComboBox");
            transmitter.SelectedItem = "HCU";
            receiver.Text = "VCU, HCU";

            typeof(MainWindow).GetMethod("RefreshDocument", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(window, null);

            Assert.Multiple(() =>
            {
                Assert.That(transmitter.Text, Is.EqualTo("HCU"));
                Assert.That(receiver.Text, Is.EqualTo("VCU, HCU"));
            });
        }
        finally
        {
            window.Close();
        }
    }

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        (T)(root.FindName(name) ?? throw new AssertionException($"找不到控件 {name}"));

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
