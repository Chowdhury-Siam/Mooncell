using System.Runtime.InteropServices;
using System.Text.Json;

namespace NativeBrowser;

internal static class StartupDiagnostics
{
    internal static readonly string[] Arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
    internal static bool IsTestLaunch => Arguments.Length == 2 && (Arguments[0] is "--smoke-report" or "--startup-report");
    internal static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NativeBrowser", "diagnostics", "startup.log");

    internal static void Log(string stage, Exception? error = null)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 256 * 1024)
                File.Move(LogPath, LogPath + ".old", true);
            File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} | {stage}{(error == null ? "" : $" | {error}")}{Environment.NewLine}");
        }
        catch { } // Diagnostics must not prevent the browser from opening.
    }

    private static int failureShown;

    internal static void Failure(string stage, Exception error)
    {
        Log(stage, error);
        if (IsTestLaunch)
        {
            try
            {
                var report = Path.GetFullPath(Arguments[1]);
                if (!File.Exists(report))
                    File.WriteAllText(report, JsonSerializer.Serialize(new { passed = false, error = error.ToString(), stage }));
            }
            catch { }
            return;
        }
        if (Interlocked.Exchange(ref failureShown, 1) != 0) return;
        MessageBoxW(IntPtr.Zero, $"Mooncell could not start.\n\n{error.Message}\n\nDetails: {LogPath}\nTry reinstalling the latest Mooncell setup.", "Mooncell — startup error", 0x10);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr hwnd, string text, string caption, uint type);
}
