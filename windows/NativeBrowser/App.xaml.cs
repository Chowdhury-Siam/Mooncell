using Microsoft.UI.Xaml;
namespace NativeBrowser;
public partial class App : Application
{
    private Window? window;
    public App()
    {
        StartupDiagnostics.Mark("Initialize XAML resources");
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            StartupDiagnostics.Failure("WinUI unhandled exception", e.Exception ?? new InvalidOperationException(e.Message));
            // Do not mark the exception handled: a native/managed fatal error
            // must still fail the installed-browser verification.
        };
        StartupDiagnostics.Mark("XAML resources initialized");
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            var arguments = StartupDiagnostics.Arguments;
            var report = StartupDiagnostics.IsTestLaunch ? Path.GetFullPath(arguments[1]) : null;
            window = new BrowserWindow(report == null ? arguments.FirstOrDefault() : null, report,
                arguments.FirstOrDefault() == "--startup-report");
            StartupDiagnostics.Mark("Activate main window");
            window.Activate();
            StartupDiagnostics.Mark("Main window activated; awaiting first XAML layout");
        }
        catch (Exception error)
        {
            StartupDiagnostics.Failure("Create main window", error);
            Exit();
        }
    }
}
