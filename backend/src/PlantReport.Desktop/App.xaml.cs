using System.Windows;

namespace PlantReport.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int? developmentPort = null;
#if DEBUG
        if (e.Args.Contains("--development", StringComparer.Ordinal))
        {
            var configuredPort = Environment.GetEnvironmentVariable("PLANTREPORT_DESKTOP_DEVELOPMENT_PORT");
            developmentPort = int.TryParse(configuredPort, out var port) && port is > 0 and <= 65535 ? port : 5080;
        }
#endif
        MainWindow = new MainWindow(developmentPort);
        MainWindow.Show();
    }
}
