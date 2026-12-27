using System.Runtime.InteropServices;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace NativeBrowser;

internal readonly record struct AppearanceSnapshot(Color Accent, bool HighContrast, bool AnimationsEnabled);

/// <summary>Optional desktop settings; unavailable WinRT services must not stop an unpackaged app.</summary>
internal sealed class SystemAppearance : IDisposable
{
    private readonly UISettings? ui;
    private readonly AccessibilitySettings? accessibility;
    private readonly HashSet<string> reportedFailures = new();
    private bool colorSubscribed, contrastSubscribed;
    private Action? changed;

    internal SystemAppearance()
    {
        ui = OptionalAppearance.Read<UISettings?>(() => new UISettings(), () => null, e => Report("UISettings unavailable", e));
        accessibility = OptionalAppearance.Read<AccessibilitySettings?>(() => new AccessibilitySettings(), () => null, e => Report("AccessibilitySettings unavailable", e));
    }

    private void Report(string operation, Exception error)
    {
        if (reportedFailures.Add(operation))
            StartupDiagnostics.Log(operation, error);
    }

    // Each event is independent. Mark it subscribed only if the add accessor
    // completes; 0x80070490 is possible on unattended desktop sessions.
    internal void Subscribe(Action callback)
    {
        changed = callback;
        if (ui != null && !colorSubscribed)
            colorSubscribed = OptionalAppearance.Try(() => ui.ColorValuesChanged += OnColorChanged, e => Report("Accent notifications unavailable", e));
        if (accessibility != null && !contrastSubscribed)
            contrastSubscribed = OptionalAppearance.Try(() => accessibility.HighContrastChanged += OnContrastChanged, e => Report("High-contrast notifications unavailable", e));
    }

    private void OnColorChanged(UISettings sender, object args) => changed?.Invoke();
    private void OnContrastChanged(AccessibilitySettings sender, object args) => changed?.Invoke();

    internal AppearanceSnapshot Read()
    {
        var defaultAccent = Color.FromArgb(255, 112, 129, 215);
        var accent = ui == null ? defaultAccent :
            OptionalAppearance.Read(() => ui.GetColorValue(UIColorType.Accent), () => defaultAccent, e => Report("Accent unavailable", e));
        var highContrast = accessibility == null ? ReadNativeContrast() :
            OptionalAppearance.Read(() => accessibility.HighContrast, ReadNativeContrast, e => Report("High-contrast setting unavailable", e));
        var animations = ui == null ? ReadNativeAnimations() :
            OptionalAppearance.Read(() => ui.AnimationsEnabled, ReadNativeAnimations, e => Report("Animation setting unavailable", e));
        return new AppearanceSnapshot(accent, highContrast, animations);
    }

    public void Dispose()
    {
        changed = null;
        if (colorSubscribed && ui != null)
            OptionalAppearance.Try(() => ui.ColorValuesChanged -= OnColorChanged, e => Report("Accent notification cleanup", e));
        if (contrastSubscribed && accessibility != null)
            OptionalAppearance.Try(() => accessibility.HighContrastChanged -= OnContrastChanged, e => Report("Contrast notification cleanup", e));
        colorSubscribed = contrastSubscribed = false;
    }

    // Win32 fallbacks are read-only and do not alter the user's accessibility settings.
    private bool ReadNativeContrast() => OptionalAppearance.Read(() =>
    {
        var setting = new HighContrastInfo { Size = (uint)Marshal.SizeOf<HighContrastInfo>() };
        // Unknown contrast preference: allow the native XAML theme to style controls.
        return !GetHighContrast(0x0042, setting.Size, ref setting, 0) || (setting.Flags & 1u) != 0;
    }, () => true, e => Report("Win32 contrast fallback unavailable", e));

    private bool ReadNativeAnimations() => OptionalAppearance.Read(() =>
        GetAnimations(0x1042, 0, out int setting, 0) && setting != 0,
        () => false, e => Report("Win32 animation fallback unavailable", e));

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrastInfo
    {
        internal uint Size;
        internal uint Flags;
        internal IntPtr DefaultScheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetHighContrast(uint action, uint size, ref HighContrastInfo setting, uint flags);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetAnimations(uint action, uint size, out int setting, uint flags);
}
