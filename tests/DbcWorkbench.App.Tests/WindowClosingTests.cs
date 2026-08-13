using System.ComponentModel;
using System.Reflection;
using System.Threading;
using System.Windows;
using DbcWorkbench.App.Services;

namespace DbcWorkbench.App.Test;

[NonParallelizable]
public sealed class WindowClosingTests
{
    [Test]
    [Apartment(ApartmentState.STA)]
    public void Closing_UntouchedBlankDocumentDoesNotPromptOrCancel()
    {
        int promptCount = 0;
        var window = CreateWindow(() =>
        {
            promptCount++;
            return false;
        });
        try
        {
            CancelEventArgs args = InvokeClosing(window);

            Assert.Multiple(() =>
            {
                Assert.That(args.Cancel, Is.False);
                Assert.That(promptCount, Is.Zero);
                Assert.That(Workspace(window).IsDirty, Is.False);
                Assert.That(Find<System.Windows.Controls.TextBlock>(window, "EditorDocumentState").Text,
                    Is.EqualTo("空白文档"));
            });
        }
        finally
        {
            CloseWindow(window);
        }
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    [Apartment(ApartmentState.STA)]
    public void Closing_DirtyDocumentUsesConfirmationResult(bool confirmDiscard, bool expectedCancel)
    {
        int promptCount = 0;
        var window = CreateWindow(() =>
        {
            promptCount++;
            return confirmDiscard;
        });
        Workspace(window).AddMessage(new DbcWorkbench.Core.Editing.DbcMessageDefinition
        {
            Id = 0x100,
            Name = "Changed",
            Dlc = 8,
            Transmitter = "ECU",
        });

        try
        {
            CancelEventArgs args = InvokeClosing(window);

            Assert.Multiple(() =>
            {
                Assert.That(args.Cancel, Is.EqualTo(expectedCancel));
                Assert.That(promptCount, Is.EqualTo(1));
            });
        }
        finally
        {
            CloseWindow(window);
        }
    }

    [Test]
    [Apartment(ApartmentState.STA)]
    public void Closing_BusyWindowCancelsWithoutPromptingForDirtyDocument()
    {
        int promptCount = 0;
        var window = CreateWindow(() =>
        {
            promptCount++;
            return true;
        });

        try
        {
            typeof(MainWindow).GetField("_isBusy", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, true);
            CancelEventArgs args = InvokeClosing(window);

            Assert.Multiple(() =>
            {
                Assert.That(args.Cancel, Is.True);
                Assert.That(promptCount, Is.Zero);
            });
        }
        finally
        {
            typeof(MainWindow).GetField("_isBusy", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(window, false);
            CloseWindow(window);
        }
    }

    private static MainWindow CreateWindow(Func<bool> confirmDiscard)
    {
        return new MainWindow(confirmDiscard);
    }

    private static StudioWorkspace Workspace(MainWindow window) =>
        (StudioWorkspace)(typeof(MainWindow).GetField(
            "_workspace",
            BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(window)
            ?? throw new AssertionException("找不到工作区"));

    private static T Find<T>(FrameworkElement root, string name) where T : FrameworkElement =>
        root.FindName(name) as T ?? throw new AssertionException($"找不到控件 {name}");

    private static CancelEventArgs InvokeClosing(MainWindow window)
    {
        var args = new CancelEventArgs();
        MethodInfo method = typeof(MainWindow).GetMethod(
            "Window_Closing",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new AssertionException("窗口缺少 Closing 处理器");
        method.Invoke(window, new object[] { window, args });
        return args;
    }

    private static void CloseWindow(MainWindow window)
    {
        typeof(MainWindow).GetField("_confirmDiscardDirty", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(window, (Func<bool>)(() => true));
        window.Close();
    }
}
