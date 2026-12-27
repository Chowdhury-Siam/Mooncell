using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace NativeBrowser;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        StartupDiagnostics.Mark("Managed process started");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) StartupDiagnostics.Failure("Unhandled process error", error);
        };
        try
        {
            StartupDiagnostics.Mark("Initialize WinRT COM wrappers");
            WinRT.ComWrappersSupport.InitializeComWrappers();
            StartupDiagnostics.Mark("Start WinUI application");
            Application.Start(initialization =>
            {
                StartupDiagnostics.Mark("Initialize UI dispatcher");
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
        }
        catch (Exception error) { StartupDiagnostics.Failure("Launch WinUI", error); Environment.ExitCode = 1; }
    }
}
