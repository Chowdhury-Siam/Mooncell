using Microsoft.UI.Xaml;
namespace NativeBrowser;
public partial class App : Application
{
    private Window? window;
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => StartupDiagnostics.Log("WinUI unhandled exception", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var arguments = StartupDiagnostics.Arguments;
            var report = StartupDiagnostics.IsTestLaunch ? Path.GetFullPath(arguments[1]) : null;
            window = new BrowserWindow(report == null ? arguments.FirstOrDefault() : null, report,
                arguments.FirstOrDefault() == "--startup-report");
            window.Activate();
            StartupDiagnostics.Log("Main window activated");
        }
        catch (Exception error)
        {
            StartupDiagnostics.Failure("Create main window", error);
            Exit();
        }
    }
}
