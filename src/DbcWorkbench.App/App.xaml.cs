using System.Windows;
using System.Windows.Threading;
using DbcWorkbench.App.Services;

namespace DbcWorkbench.App;

public partial class App : Application
{
    public App()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("windir")))
        {
            string windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Environment.SetEnvironmentVariable("windir", windowsDirectory);
        }
    }

    private async void OnStartup(object sender, StartupEventArgs e)
    {
        int captureIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--capture-previews", StringComparison.OrdinalIgnoreCase));
        if (captureIndex >= 0 && captureIndex + 1 < e.Args.Length)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            try
            {
                await VisualPreviewCapture.RunAsync(e.Args[captureIndex + 1]);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.ToString());
                Shutdown(1);
            }
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(
            $"发生未处理错误：{e.Exception.GetBaseException().Message}",
            "DBC Workbench",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
