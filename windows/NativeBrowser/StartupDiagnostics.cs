using System.Runtime.InteropServices;
using System.Text.Json;

namespace NativeBrowser;

internal static class StartupDiagnostics
{
    internal static readonly string[] Arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
    internal static bool IsTestLaunch => Arguments.Length == 2 && (Arguments[0] is "--smoke-report" or "--startup-report");
    internal static string LogPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NativeBrowser", "diagnostics", "startup.log");

    private static readonly object logLock = new();
    private static string lastStage = "Before managed entry point";
    internal static string LastStage => Volatile.Read(ref lastStage);

    internal static void Mark(string stage)
    {
        Volatile.Write(ref lastStage, stage);
        Log(stage);
        if (IsTestLaunch)
            try { WriteJson(Path.GetFullPath(Arguments[1]) + ".stage.json", new { stage, time = DateTimeOffset.Now }); }
            catch { }
    }

    private static void WriteJson(string path, object value)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value));
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void WriteTestReport(string path, object result) => WriteJson(path, result);

    internal static void Log(string stage, Exception? error = null)
    {
        try
        {
            lock (logLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length > 256 * 1024)
                    File.Move(LogPath, LogPath + ".old", true);
                File.AppendAllText(LogPath, $"{DateTimeOffset.Now:O} | {stage}{(error == null ? "" : $" | {error}")}{Environment.NewLine}");
            }
        }
        catch { } // Diagnostics must not prevent the browser from opening.
    }

    private static int failureShown, testFailureWritten;

    internal static void Failure(string stage, Exception error)
    {
        Log(stage, error);
        if (IsTestLaunch)
        {
            try
            {
                var report = Path.GetFullPath(Arguments[1]);
                if (Interlocked.Exchange(ref testFailureWritten, 1) == 0)
                    WriteTestReport(report, new { passed = false, error = error.ToString(), stage, lastStage = LastStage, hresult = $"0x{error.HResult:X8}" });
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
