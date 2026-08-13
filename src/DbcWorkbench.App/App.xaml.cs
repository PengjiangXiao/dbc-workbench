using System.Windows;
using System.Windows.Threading;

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
