using System.Threading;
using System.Windows;

namespace DbcWorkbench.App.Test;

[SetUpFixture]
[NonParallelizable]
[Apartment(ApartmentState.STA)]
public sealed class WpfTestApplication
{
    private App? _application;

    [OneTimeSetUp]
    public void StartApplication()
    {
        Assert.That(Application.Current, Is.Null, "测试进程启动时不应已有 WPF Application");
        _application = new App
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };
        _application.InitializeComponent();
    }

    [OneTimeTearDown]
    public void StopApplication()
    {
        App? application = _application;
        _application = null;
        if (application is null || application.Dispatcher.HasShutdownStarted) return;
        application.Dispatcher.Invoke(application.Shutdown);
    }
}
