# Mooncell v0.8.36

Lightweight native browser for Android, Windows and Linux. Shared Rust/SQLite core; Android package `com.mooncell`.

| Platform | UI | Engine |
|---|---|---|
| Android ARM64 (API 26+) | Kotlin / Material 3 Compose | Android System WebView + AndroidX WebKit 1.14.0 |
| Windows x64 | C# / WinUI 3 | Microsoft Edge WebView2 |
| Linux x64 | GTK 4 / Python | WebKitGTK 6.0 |

## v0.8.36 — Custom Windows installer

- Redesigned Mooncell setup with original high-DPI branding, automatic light/dark styling, an installation review screen, install/update recognition and real percentage progress.
- Native setup retains custom install locations, optional desktop shortcut, WebView2 prerequisite checks, default-browser registration, silent updates and relaunch. Existing AppId, user data and teardown behavior remain unchanged.
- GitHub Actions requires Inno Setup 6.6.1 or later and validates silent installation, repeat installation into the previous directory, data preservation, payload integrity and startup before release.

## v0.8.35 — Windows tab scrolling and drag reordering

- Windows tab overview has a dedicated vertical scroll viewport with mouse wheel and scrollbar support, fixed search/filter controls, and drag-to-reorder preview cards with edge auto-scroll.
- Drag a tab in the top strip to reorder it across profiles; the overview and strip share the existing durable Rust tab order. No tab is selected, recreated or reloaded by a reorder. Private tab ordering remains in memory and pinned tabs stay in their own section.
- Tab cards follow the pointer with drop feedback, while normal clicks and close buttons retain their existing actions.

## v0.8.34 — Permanent download deletion

- Completed download cards offer a visible Delete action on Android, Windows and Linux, with explicit confirmation. The exact saved file is removed directly from storage, then the corresponding download record is cleared. Failed deletion keeps the record available for retry. Already-missing files may be removed from history; deleting a file does not delete separate copies or backups.
- Android uses MediaStore for public Downloads and supports existing internally saved files (including private sessions). Windows and Linux delete the recorded filesystem file without sending it to the Recycle Bin or Trash. Directory and symbolic-link targets are refused; active transfers and other profile records are not eligible. Remove record only remains available where previously supported.

## v0.8.33 — Downloads, password manager and organized workspace

- Keep a bounded rolling window of validated public download ranges, reducing batch-boundary stalls; fall back to continuous validated resume, with transient retries. Speed estimates use a time-weighted average and progress writes are throttled. Network/server throughput still varies.
- Regular Android downloads publish automatically into system Downloads using MediaStore (legacy storage permission on Android 8/9). Windows uses the system known Downloads folder without save pickers; Linux uses the XDG Downloads directory. Duplicate names are handled without overwriting. A completed file remains available in Mooncell if the public destination fails. Existing downloads and temporary Android private files are retained under their original rules. Public MediaStore downloads remain eligible for the existing optional 12 MiB encrypted file backup.
- Settings groups browsing, tools, privacy/passwords, personal data and app information. Download settings are separate from the download queue. Start pages use native profile-aware layouts with useful quick actions and retained customization. Android rows and shortcut tiles morph their shape and tone on press; Windows shared chrome uses interruptible press transitions and honors motion preferences. Linux honors GTK animation preferences.
- Android provides Proton Pass system-autofill setup; Windows provides official Chrome installation and profile-scoped Proton Pass import guidance. WebView2 compatibility is not guaranteed; Linux offers the Proton Pass web vault. No Proton credentials are handled by Mooncell. Hotspot Shield is not bundled because Android WebView cannot run its browser extension.

## v0.8.32 — Reliable in-app updates

- Stable release metadata is generated from the final signed APK, Windows installer and Linux Flatpak; direct metadata downloads avoid GitHub API rate limits, with API fallback for older releases.
- Interrupted installer transfers resume, retry transient failures and reuse verified downloads. Size and SHA-256 checks precede installation; Android additionally verifies package, version code and signing identity.
- Android and Windows show progress, pause/resume and retry actions. Android proceeds to the system installer after unknown-source permission is granted when the app is unlocked.
- Installed Windows copies use the existing installation directory, close for setup and reopen on successful in-app installation. Portable copies retain interactive setup.
- Linux can check and download verified Flatpak updates in Settings; installation uses the host software manager or Flatpak command.

## v0.8.31 — Organized menus and Linux x64

- Main browser menu contains quick actions, new/private tabs, Settings, optional lock and Page tools. Backup & Restore (including remote backup), extensions and filter subscriptions remain in Settings. Existing menu presets migrate without losing other customizations.
- Windows dialogs no longer constrain their full-window popup root; native centered placement is retained.
- Introduces a Linux x64 Flatpak using GTK 4 and WebKitGTK with the shared Rust core. See [Linux support and limitations](docs/LINUX.md). The release workflow publishes the Linux bundle alongside Android and Windows.

## v0.8.30 — Windows build fix

- Use strongly typed button rows in the responsive browser menu. This fixes both CS1503 errors in the WinUI Grid.SetRow and Grid.SetColumn calls.
- Retains all v0.8.29 desktop layout changes.

## v0.8.29 — Responsive Windows interface and adaptive tabs

- Windows dialogs now use available window dimensions instead of fixed mobile-style content heights. Settings, downloads, backup and other forms share compact rows and bounded scroll areas.
- Browser menu actions use two columns where space allows; narrower windows fall back to one column.
- Tab overview keeps search and both filters above a responsive preview grid. New tab is a fixed dialog action, never part of the scrolling cards.
- Reduced chrome spacing and button sizes; text and tab previews are constrained to their own cells.
- Tabs automatically shrink as more are opened, and grow again as tabs close or the window widens.
- Compact, standard and expanded tab styles set the preferred maximum width; a 64 DIP minimum preserves clickability.
- Removed the visible horizontal scrollbar. At minimum-width overflow, use the mouse wheel or trackpad; selecting a tab automatically reveals it.
- All tabs and New tab remain fixed outside the scrolling area. Hover tooltips display full titles if shortened. Profile labels, tab titles, close buttons, customization and existing selection animations are retained.

## v0.8.28 — Windows responsiveness

- Asynchronous content-filter requests keep the WinUI dispatcher responsive while retaining advanced matching and the existing bounded fallback.
- Reuse profile filter policies and build new profile rules off the UI thread.
- Capture tab previews without delaying tab/profile selection, retaining the last valid preview when a capture is unavailable.
- Coalesce webpage title/URL updates, update only changed tab cards, and avoid redundant settings application and saved selections.
- Preserve existing features, animation behavior, browser engine, and synchronous durable page/session persistence.
- See [Windows performance notes](docs/WINDOWS_PERFORMANCE.md).

## v0.8.27 — Windows installation folder

- New installations use `%LOCALAPPDATA%\Programs\Mooncell`.
- Upgrades keep their existing installation location (including custom drives) to prevent duplicate installations.
- Existing browser data, the installer AppId, and URL association identifiers remain unchanged for compatibility.

## v0.8.26 — Advanced customization

- New profile-aware customization settings, portable presets, configurable layout and toolbar/menu actions.
- AMOLED and custom color modes, start page controls and tab overview sizing; customization travels in encrypted settings backups.
- See [customization platform support and limitations](docs/CUSTOMIZATION.md).

## v0.8.25 — In-app updates

- Settings → App updates checks the official latest stable Mooncell GitHub Release on both Android and Windows. Shows installed/available versions, release notes, size and download progress, and starts the native installer after user action.
- Requires the correct platform asset and HTTPS GitHub URL, verifies its GitHub SHA-256 digest and size, rejects prereleases and downgrades. Android additionally checks package name, version code and current signing certificate. Windows uses the official interactive installer; existing optional Authenticode signing remains unchanged.
- No automatic installation or startup networking. Closing the update page cancels a transfer. No browser engine, profile, database or signing-key changes.

## CI build optimization (v0.8.24 unchanged)

- CI hotfix: case-insensitive Windows publish manifest, detailed missing/empty file diagnostics, and non-blocking optional cache recording.

- Persistent target-specific Rust, sccache, Android SDK/Gradle and NuGet caches; exact unsigned native library and Windows publish reuse.
- Platform-aware build selection outside release refs; all main/tag/manual builds retain complete artifacts, signing, installation/startup tests and immutable releases.
- Optional cold/warm benchmark in GitHub Actions. See [CI optimization and measurement](docs/CI_OPTIMIZATION.md).

## v0.8.24 — Android build fix

- Restore the scoped Material 3 experimental API opt-in on the browser menu. This fixes the reported Kotlin compiler error for `ModalBottomSheet` and `rememberModalBottomSheetState` without removing the element picker or the new profile drag animations.
- No SDK, dependency, app-signing or database changes.

## v0.8.23 — Physical profile reordering

- Android: hold a profile's drag handle to lift the entire card. It moves directly with the finger; neighboring cards spring into new positions at midpoint crossings. A raised surface, smooth scaling, elevation and haptic feedback indicate pickup and reorder. Edge scrolling works for long profile lists; release settles the card into its new slot.
- Windows: drag a dedicated handle with mouse or touch. The held card follows the pointer, scales and moves above neighbors while their positions animate; edge scrolling and drop animation are supported. System reduced-motion settings are respected for desktop animations.
- No database writes occur during a gesture. The final order is saved on release, a canceled gesture returns to the original order, and existing profile selection, rename/delete menus, keyboard/accessibility move commands, and other browser features are preserved.

## v0.8.22 — App lock & built-in content protection

- App lock: 1–20 failed attempts, 1–1,440 minute cooldown, optional doubling after each unsuccessful batch (capped at 24 hours), live countdown and remaining attempts. Correct authentication resets escalation. The lock policy and state survive restart and are device-local, excluded from backup; a local OS user who can alter the database or clock is outside this UI lock's threat model. Existing passwords are preserved.
- Native shared Rust filtering on both platforms: automatically obtain EasyList, EasyPrivacy, uBlock filters, uBlock privacy and uBlock badware from their upstream URLs, using a device-wide cache of list text only. No browsing URLs or credentials are sent. Profile opt-out, custom lists, per-domain exceptions, page request counts and element picker. Existing explicit disabled preferences are preserved; protection is enabled by default for profiles with no preference.
- The original uBlock Origin browser extension is **not** bundled. Mooncell uses the already-existing adblock-rust matcher and a supported subset of the upstream lists. Unsupported preprocessor branches, scriptlets, redirect resources, URL rewriting and other unsupported actions are omitted rather than simulated. Cosmetic selector injection is limited to supported CSS; Android applies it after page load and cannot reliably handle every dynamically inserted element or frame. Network interception has browser engine boundaries, and a timed-out filter worker falls back to basic rules. Counts are in-memory per-page requests, not unique ads; private sessions are never added to a persistent log. The first download may fail if an upstream list is unavailable or exceeds the 2 MiB limit; last cached lists remain available.
- Use Settings → Privacy and security → Content blocking / Advanced Rust blocker / uBlock & EasyList protection. Filter subscriptions shows the cached lists and provides Refresh all. Use the browser menu to pause protection for a site, pick an element or save its CSS filter. Site exceptions and custom filters are profile-specific; the public list cache is recreated after reinstall. No browser engines or download features removed.

## v0.8.21 — Advanced download details and customization

- Website download prompts display editable HTTP(S) links, copy/paste, editable filename, reported size, server host and MIME type. Explicit public HEAD checks can fill missing metadata without forwarding website cookies. Unknown sizes remain unknown until the response or completion.
- The download manager stores regular source links, final redirected URLs, response MIME/server header where exposed, and managed transfer settings. Copy links, view details, search by URL, sort by name/size/status/newest, and edit/retry a link as a new task without modifying an existing file or partial transfer.
- Each profile has a 1–4 connection limit and optional approximate per-transfer speed limit (0–102400 KiB/s). Capped managed transfers use a single stream, with bounded buffers. Settings apply to new/resumed managed transfers; the original native Windows WebView2 download operation keeps its own engine behavior.
- Edited website links use a public request without inherited cookies. Windows private website downloads retain the original request and support copying; Android private downloads may edit links in memory. No private source history is persisted. Regular download links may contain expiring access tokens and are included in the encrypted download-history backup; remove a record if you no longer want its URL retained.
- Additive schema v5 migration preserves old download rows, app settings, profiles and tabs. Links absent from older records cannot be reconstructed. Existing native Android and Windows download engines, app lock and session retention remain.

## v0.8.20 — Address bar selection

- Android and Windows select the entire current address on entering the URL editor. Typing or pasting replaces it; ordinary caret and selection editing remains available afterwards.

## v0.8.19 — Native download manager

- New compact Android and Windows download manager pages: search, status filters, transfer counters, live throughput estimates, progress and ETA, per-item controls and bulk pause/resume. Existing open/share/save or Windows file-folder actions remain available. Removing records does not delete completed downloads.
- Add public direct HTTP(S) links to a two-transfer queue. Android keeps its existing website-download and foreground-service handling; Windows runs direct transfers separately while preserving the native WebView2 path for website authentication.
- Public HTTPS downloads with a known size and strong ETag may use up to four parallel validated ranges, committed in order to preserve a contiguous partial file. Unsupported initial range requests fall back to ordinary streaming; interrupted valid prefixes can be resumed. No range requests forward website cookies. Private Android downloads retain temporary single-stream handling; Windows private website downloads retain their existing explicit save picker.
- Regular download records and resumable partial files survive process termination; queued jobs that never started are marked interrupted rather than silently restarting unverified URLs. Resuming requires unchanged server validators. Native WebView2 operations may not be resumable after a process restart. Automatic scheduling was not included in this release. v0.8.21 adds link-based retry and managed speed limits.

## v0.8.18 — Guided Windows extension installation

- Windows Settings → Extensions guides users through official Chrome Web Store installation in desktop Chrome, then imports the selected installed extension into the current Mooncell profile. Store links can be passed directly to an installed Chrome executable. No third-party CRX download service is used.
- Install unpacked extensions from a local folder or ZIP, with bounded extraction, path validation, a permissions preview and persistent app-managed copies. Existing installed extensions, action pages, and enable/disable/remove controls are retained.
- Android Settings → Extensions explains why Android System WebView cannot run ordinary Chromium extensions, provides built-in content-blocking controls and describes the Windows alternative. No fake extension API or engine replacement.
- WebView2 cannot guarantee compatibility with every Chrome extension, native action context, direct store installation or automatic updates; reimport updated files manually. Extension files are not included in portable backups.

## v0.8.17 — App lock, responsiveness and session retention

- Optional PIN/password app lock in Android and Windows Settings; lock on startup and lock manually (Android also locks when leaving the app). Stored separately from portable backups as a salted PBKDF2-HMAC-SHA256 verifier with failed-attempt throttling. This is an application access gate, not full-disk encryption or protection from an administrator/rooted device.
- Reuse a bounded pool of SQLite connections, consolidate preference reads, avoid redundant tab/history writes and add an index for history title updates. Keep SQLite FULL durability and existing tab/profile isolation.
- Reuse Windows tab strip controls, batch title-change refreshes, keep Android page host and animation work narrowly scoped, and decode tab preview images off the UI thread. Existing animations, previews, tab ordering, settings and browser engines remain.
- Regular tabs and data remain durable on close/restart; temporary Android private downloads are isolated from regular files and removed when the private session ends or the next launch follows a force stop. Windows private records are cleared; files explicitly saved/exported by the user are not deleted. Live JavaScript, unsaved forms, and engine-only sessions cannot always be recovered after a process termination.

## v0.8.16 — Android update signing

- Public stable releases require a permanently signed Android APK and a verified pinned certificate fingerprint; temporary debug APKs remain CI-only.
- Existing APKs signed with a different key still require the original signing key, or a one-time backup, reinstall and restore. See [release signing setup](docs/RELEASING.md).
- The one-time **Setup Android Signing** workflow can generate and configure the permanent signing identity without installing local tools. It requires a temporary scoped GitHub token and strong backup password, and never overwrites an existing key.
- No browser feature changes relative to v0.8.15.

## v0.8.15 — Global tab strip

- Replaces the numeric tab counter with individually selectable tab chips across all profiles on Android and Windows.
- Shows the profile name first and the page title second, including multiple tabs from the same profile. Tap a chip to open that exact tab and switch its profile automatically.
- Follows the saved workspace order, highlights the selected tab, scrolls horizontally when needed, and keeps the full tab overview and profile-management controls accessible. Existing private browsing switch restrictions remain.
- No engine, database or dependency changes relative to v0.8.14.

## v0.8.14 — Profile organization, global tabs and live browsing

- Drag profile handles on Android; long-press a profile to rename or delete it, without switching profiles. Windows offers a context/overflow menu with move up/down. The protected default profile remains undeletable.
- Save profile order across restarts and complete backups. Global tab count at the top opens the all-profiles overview; swipe the Android address bar left/right to walk regular tabs across profiles. Private tabs stay separate; existing private-mode/profile-switch safety restrictions still apply.
- Keep a bounded pool of live pages, prioritize a recent page per profile, and avoid forced pausing during switches. Android or WebView can still reclaim or throttle background renderers.
- Place Refresh to the right of the address, expand the Android browser menu immediately, and animate chrome, tab switches, selection and loading UI.
- Android downloads follow checked HTTP(S) redirects with profile-scoped cookies, record transfers immediately, show live progress, and support Open, Save and Share. POST/blob-generated downloads are not implemented.

## v0.8.13 — WinUI publish resource repair

- Explicitly publish the generated application PRI and compiled XAML resources. Keep the existing unpackaged, self-contained installer and browser engines.
- Verify resource files and the installed payload before the real installed-app smoke test; report native failures without bypassing release gating.

## v0.8.12 — Windows startup and crash diagnostics

- Replace shell-dependent WinRT appearance subscriptions with native Win32/DWM settings and window-message notifications.
- Defer initial rendering until the Loaded callback returns; coalesce theme refreshes.
- Record startup stages, unhandled exception reports, Windows event log and optional synthetic CI crash minidumps without bypassing installed-app verification.

## v0.8.11 — Windows desktop appearance compatibility

- Guard optional system appearance event subscriptions and teardown independently.
- Read contrast and animation settings through Win32 fallbacks when Windows Runtime providers are unavailable, and refresh on activation without unnecessary UI rebuilds.

## v0.8.10 — Windows deployment and startup

- Self-contained .NET and Windows App SDK runtime, branded executable and installer, and WebView2 prerequisite installation.
- Launch diagnostics and installed-app startup verification before the Windows artifact is released.

## v0.8.9 — Android download notification permission

- Declare and request the Android 13+ notification permission when the user starts a download; decline does not prevent transfers.
- Check notification permission before progress updates; handle permission revocation without crashing the service.
- Keep Android lint enabled and print its full failure report in CI.

## v0.8.8 — Build compatibility and persistence regression fix

- Use the hosted runner's installed Android SDK manager and install only the required SDK, Build Tools and NDK; no obsolete `tools` package.
- Correct the persistence test's schema selection after the separation of database connection PRAGMAs and versioned DDL.
- Adapt WebView2 cosmetic script callbacks to WinRT asynchronous operations, and capture thumbnails through a WinRT random-access stream.
- Keep Windows installer, Android package, app About screens and Rust core version consistent.

## v0.8.7 — Portable workspace & native polish

- **Settings → Backup & Restore → Complete browser backup**: export all regular profiles, choose sections, validate/password-unlock a backup, preview counts and restore into isolated profiles. Existing populated profiles are retained, name collisions are renamed, and the empty factory profile can optionally be replaced.
- Shared authenticated AES-256-GCM workspace format with PBKDF2-HMAC-SHA256 (600,000 iterations). Restore remaps profile/tab identifiers and commits all database records transactionally; optional file restoration uses generated safe filenames and cleans created files on database failure.
- Android supports saved Mooncell vault entries and explicit app-specific site preferences; Windows uses the WebView2 cookie API for eligible cookie records. Engine-only storage and device-bound credentials are not portable.
- Compact Material 3-inspired native rows, spring press/entrance transitions, consistent Android confirmation dialogs, focus styling, improved Windows dialogs, bounded asynchronous Android thumbnail compression, reduced database initialization, and attempted suspended Windows profile caching. No engine replacement or new extension support.

See [Backup & Restore](docs/BACKUP.md) for limits and test instructions.

## v0.8.6 — Drag to reorder and navigation repair

- Long-press a tab preview, drag it to another position, and release. The order is saved atomically in SQLite for regular tabs; private tabs remain memory-only. Drag near a grid edge to scroll. Pinned and private tabs stay in their respective groups; dragging never transfers a tab to a different profile.
- Corrected an empty conditional branch that prevented full-page Settings, Profiles, History, and other native panels from rendering.
- Windows UI is unchanged; the shared Rust tab-order storage also supplies ordered regular tab lists.

## v0.8.5 — Compact Android tab overview

The oversized title, search bar and separate filter rows are replaced by a single top toolbar. All/regular/private modes, the live tab count, profile dropdown, search and return controls remain available. Search expands only when activated. The tab preview grid starts immediately below the toolbar. Windows is unchanged.

## v0.8.4 — WebView migration

- Android no longer bundles GeckoView or an add-on runtime. System WebView requires a provider exposing AndroidX WebKit `MULTI_PROFILE` (including multiprocess support). On unsupported providers Mooncell refuses to load sites instead of mixing profiles.
- Separate named WebView profiles; recently active views remain live across profile switches. No process handoff, app close or restart. Each profile has a configurable 1–12 tab limit; the global pool is bounded to 12, with additional eviction under memory pressure.
- Profiles, open URLs, titles, tab selection, settings, bookmarks and history remain in the existing Rust SQLite database. Force stop restores saved URL records, not running JavaScript, unsaved forms or all navigation history.
- Gecko cookies, passwords and extension data cannot be converted into WebView state. The old files and encrypted login vault are retained; sign in again. Android system autofill replaces Gecko-specific save/fill prompts.
- The Android extension manager is removed. Windows stays on its existing WebView2 implementation, including its optional extension manager.
- Basic native request blocking and optional Rust network matcher remain. WebView's interception is more limited than Gecko extensions: resource types are inferred, cosmetic filtering, WebSocket and service-worker interception are not guaranteed; no scriptlets.
- Downloads support direct HTTP(S) GET using the named profile's cookies. Redirected, POST and blob downloads may fail; anonymous HTTPS range resume remains validator checked. Private profiles are unique disposable on-disk WebView profiles, with cleanup at close and next startup. They are not a guarantee of disk-free private browsing.
- Existing expressive UI, top/bottom address bar, search provider settings, profile chooser, all-profile tab cards, encrypted backup and local bookmarks retained. No automatic multi-device sync.

## GitHub Actions

Extract the source into your repository root (including `.github`), commit and push. Run **Build Mooncell**. The workflow builds Android ARM64 and Windows x64 packages. For Android tests, run **Native runtime smoke tests** on a provider exposing multi-profile. Windows setup bundles .NET and Windows App SDK, and installs Evergreen WebView2 if missing. The portable ZIP needs the shared WebView2 runtime already installed. Release/signing options: [docs/RELEASING.md](docs/RELEASING.md).

## Validation boundaries

Android APK compilation and signature checks can be performed locally; runtime behavior must be tested on a physical device or suitable emulator. The CI smoke tests verify local WebView navigation, native Rust calls, isolated profile cookies, same-PID switching and force-stop restoration. Windows needs its own native CI and runtime test. This is a development release, not a security audit or performance benchmark.
