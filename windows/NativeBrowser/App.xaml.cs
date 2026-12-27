using Microsoft.UI.Xaml;
namespace NativeBrowser;
public partial class App : Application
{
    private Window? window;
    public App() { InitializeComponent(); }
    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var arguments=Environment.GetCommandLineArgs().Skip(1).ToArray();
        var report=arguments.Length==2&&arguments[0]=="--smoke-report"?Path.GetFullPath(arguments[1]):null;
        window = new BrowserWindow(report==null?arguments.FirstOrDefault():null,report);
        window.Activate();
    }
}
