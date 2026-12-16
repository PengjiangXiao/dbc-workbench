using System.Windows;
using System.Windows.Controls;
using DbcWorkbench.App.Controls;
using DbcWorkbench.App.Presentation;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
public sealed class EditorV2UiTests
{
    [Test]
    [Apartment(ApartmentState.STA)]
    public void EditorV2_SupportsCrudUndoRedoAndBitLayoutPrefill()
    {
        var window = new MainWindow(() => true);
        try
        {
            // Add node
            Find<TextBox>(window, "NodeNameTextBox").Text = "VCU";
            Find<TextBox>(window, "NodeCommentTextBox").Text = "Vehicle Control";
            Click(Find<Button>(window, "AddNodeButton"));
            Assert.That(Find<ListBox>(window, "NodesList").Items.Count, Is.EqualTo(2));

            // Add message with cycle time
            Find<TextBox>(window, "MessageNameTextBox").Text = "StatusMsg";
            Find<TextBox>(window, "MessageIdTextBox").Text = "0x150";
            Find<TextBox>(window, "MessageCycleTimeTextBox").Text = "20";
            Find<ComboBox>(window, "MessageTransmitterComboBox").SelectedItem = "VCU";
            Click(Find<Button>(window, "AddMessageButton"));
            Assert.That(Find<ListBox>(window, "MessagesList").Items.Count, Is.EqualTo(1));

            // Empty bit click on EditorBitLayout fills StartBit
            var bitLayout = Find<BitLayoutMatrixControl>(window, "EditorBitLayout");
            typeof(MainWindow).GetMethod("EditorBitLayout_EmptyBitClicked",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(window, new object[] { (ushort)16 });
            Assert.That(Find<TextBox>(window, "SignalStartBitTextBox").Text, Is.EqualTo("16"));

            // Add signal with value table
            Find<TextBox>(window, "SignalNameTextBox").Text = "Gear";
            Find<TextBox>(window, "SignalLengthTextBox").Text = "4";
            Find<TextBox>(window, "SignalValueTableTextBox").Text = "0 = P\n1 = R\n2 = N\n3 = D";
            Click(Find<Button>(window, "AddSignalButton"));
            Assert.That(Find<DataGrid>(window, "SignalsGrid").Items.Count, Is.EqualTo(1));

            // Undo & Redo buttons
            Button undo = Find<Button>(window, "UndoButton");
            Button redo = Find<Button>(window, "RedoButton");
            Assert.That(undo.IsEnabled, Is.True);
            Click(undo);
            Assert.That(Find<DataGrid>(window, "SignalsGrid").Items.Count, Is.EqualTo(0));
            Assert.That(redo.IsEnabled, Is.True);
            Click(redo);
            Assert.That(Find<DataGrid>(window, "SignalsGrid").Items.Count, Is.EqualTo(1));

            // Reverse Encoding -> Send to Decoder -> Decode loop
            Find<ListBox>(window, "NavigationList").SelectedIndex = 1;
            var encodeGrid = Find<DataGrid>(window, "EncodeSignalsGrid");
            var row = encodeGrid.Items.Cast<EncodeSignalRow>().Single();
            row.PhysicalValueText = "3";
            Click(Find<Button>(window, "EncodeButton"));

            string hex = Find<TextBox>(window, "EncodeHexOutputTextBox").Text;
            Assert.That(hex, Is.Not.Empty);

            Click(Find<Button>(window, "SendToDecoderButton"));
            var decoded = Find<DataGrid>(window, "DecodeResultsGrid");
            Assert.That(decoded.Items.Count, Is.EqualTo(1));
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
