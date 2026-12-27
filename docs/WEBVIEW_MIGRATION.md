# Android System WebView migration

The Android engine is external and updateable. The Compose shell owns a bound WebView pool; each view is assigned its named profile with WebViewCompat.setProfile before setting clients/settings or loading any URL. No fallback to the shared default cookie jar is used.

Regular SQLite tab records remain authoritative. Switching changes the active profile and foreground WebView without destroying warm views. Cold tabs use saved URL or bounded in-memory WebView state. A force stop destroys the pool; persistent regular tab records are restored on launch. Screenshots are URL-bound and never written for private tabs.

The browser retains previous Gecko files to avoid destructive migration, but they cannot supply WebView cookies. Legacy saved-login labels/deletion remain available; the old integration cannot autofill WebView. Private WebView profiles have unique names, are cleared on close, and orphan profiles are deleted on next startup. WebView profile deletion may be deferred until the provider is restarted. Clear website data rotates the named profile, preventing reuse of the old storage.

CI should use a sufficiently recent multiprocess WebView. Tests should confirm that separate profiles use separate cookies/storage, warm pages preserve live DOM while switching, profile switches do not restart the process, and force-stop restores every regular tab. Actual device RAM, switch latency and private-storage deletion require verification.

Windows WebView2 engine and Windows UI remain untouched.

When updating an existing checkout, remove the retired Android source files `AdvancedBlocker.kt`, `ExtensionStore.kt`, `ProfileSessionCache.kt` and `ProfileSwitchActivity.kt` under `android/app/src/main/java/com/mooncell/` before building. Prefer replacing the old source tree with a clean extraction of this archive rather than overwriting it in place.
