using System.Runtime.InteropServices;
using Windows.UI;

namespace NativeBrowser;

internal readonly record struct AppearanceSnapshot(Color Accent, bool HighContrast, bool AnimationsEnabled);

/// <summary>Read desktop appearance via Win32; avoid shell-dependent WinRT notification services.</summary>
internal sealed class SystemAppearance : IDisposable
{
    private readonly HashSet<string> reportedFailures = new();
    private readonly SubclassProc callback;
    private IntPtr windowHandle;
    private Action? changed;
    private bool attached;
    private static readonly Color DefaultAccent = Color.FromArgb(255, 112, 129, 215);

    internal SystemAppearance() { callback = OnWindowMessage; }

    private void Report(string operation, Exception error)
    {
        if (reportedFailures.Add(operation))
            StartupDiagnostics.Log(operation, error);
    }

    // The HWND belongs to our UI thread. The subclass forwards every message.
    // If unavailable, Window.Activated and ActualThemeChanged still refresh appearance.
    internal void Subscribe(IntPtr hwnd, Action onChanged)
    {
        changed = onChanged;
        if (attached || hwnd == IntPtr.Zero) return;
        windowHandle = hwnd;
        attached = OptionalAppearance.Read(() => SetWindowSubclass(hwnd, callback, new UIntPtr(1), UIntPtr.Zero),
            () => false, e => Report("Appearance notifications unavailable", e));
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data)
    {
        // WM_SETTINGCHANGE, WM_SYSCOLORCHANGE, WM_THEMECHANGED, WM_DWMCOLORIZATIONCOLORCHANGED.
        if (message is 0x001A or 0x0015 or 0x031A or 0x0320)
            try { changed?.Invoke(); }
            catch (Exception e) { Report("Queue appearance notification", e); }
        if (message == 0x0082) // WM_NCDESTROY
        {
            if (attached) RemoveWindowSubclass(hwnd, callback, new UIntPtr(1));
            attached = false;
            windowHandle = IntPtr.Zero;
            changed = null;
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    internal AppearanceSnapshot Read()
    {
        var accent = OptionalAppearance.Read(() =>
        {
            if (DwmGetColorizationColor(out uint color, out _) < 0) return DefaultAccent;
            return Color.FromArgb(255, (byte)(color >> 16), (byte)(color >> 8), (byte)color);
        }, () => DefaultAccent, e => Report("Desktop accent unavailable", e));
        return new AppearanceSnapshot(accent, ReadNativeContrast(), ReadNativeAnimations());
    }

    public void Dispose()
    {
        changed = null;
        if (attached && windowHandle != IntPtr.Zero)
        {
            // Keep the callback rooted until native teardown, even if removal fails.
            if (OptionalAppearance.Read(() => RemoveWindowSubclass(windowHandle, callback, new UIntPtr(1)),
                    () => false, e => Report("Appearance notification cleanup", e)))
            {
                attached = false;
                windowHandle = IntPtr.Zero;
            }
        }
    }

    private bool ReadNativeContrast() => OptionalAppearance.Read(() =>
    {
        var setting = new HighContrastInfo { Size = (uint)Marshal.SizeOf<HighContrastInfo>() };
        // Unknown contrast preference: use the native XAML theme to style controls.
        return !GetHighContrast(0x0042, setting.Size, ref setting, 0) || (setting.Flags & 1u) != 0;
    }, () => true, e => Report("Desktop contrast unavailable", e));

    private bool ReadNativeAnimations() => OptionalAppearance.Read(() =>
        GetAnimations(0x1042, 0, out int setting, 0) && setting != 0,
        () => false, e => Report("Desktop animation preference unavailable", e));

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrastInfo
    {
        internal uint Size, Flags;
        internal IntPtr DefaultScheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetHighContrast(uint action, uint size, ref HighContrastInfo setting, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetAnimations(uint action, uint size, out int setting, uint flags);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmGetColorizationColor(out uint color, [MarshalAs(UnmanagedType.Bool)] out bool opaque);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr SubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id, UIntPtr data);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, UIntPtr id);

    [DllImport("comctl32.dll", ExactSpelling = true)]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
