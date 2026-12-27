namespace NativeBrowser;

// System appearance is optional: only calls into the OS notification/settings
// providers use this boundary, not browser initialization or rendering.
internal static class OptionalAppearance
{
    internal static bool Try(Action operation, Action<Exception> onFailure)
    {
        try { operation(); return true; }
        catch (Exception error) { onFailure(error); return false; }
    }

    internal static T Read<T>(Func<T> operation, Func<T> fallback, Action<Exception> onFailure)
    {
        try { return operation(); }
        catch (Exception error) { onFailure(error); return fallback(); }
    }
}
