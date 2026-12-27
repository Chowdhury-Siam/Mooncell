using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace NativeBrowser;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        StartupDiagnostics.Log("Process started");
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception error) StartupDiagnostics.Failure("Unhandled process error", error);
        };
        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            Application.Start(initialization =>
            {
                var context = new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread());
                SynchronizationContext.SetSynchronizationContext(context);
                _ = new App();
            });
        }
        catch (Exception error) { StartupDiagnostics.Failure("Launch WinUI", error); Environment.ExitCode = 1; }
    }
}
