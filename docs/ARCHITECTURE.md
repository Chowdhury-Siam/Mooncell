# Architecture
> Android GeckoView-specific sections below describe the historical implementation through v0.8.3. For current Android architecture and test requirements, see [WEBVIEW_MIGRATION.md](WEBVIEW_MIGRATION.md).

- `core/`: Rust/SQLite store for profile-scoped preferences, tabs, active tab, groups/pins, history, bookmarks, downloads, URI resolution and authenticated backup encryption. JNI and C ABI expose the same command schema. Schema additions are created idempotently, preserving old database tables.
- `android/`: Compose Material 3 Expressive shell, GeckoRuntime/GeckoSession lifecycle, engine private mode, download body streaming, web prompts, encrypted Android Keystore vault, bundled indexed network and cosmetic blocker. Runtime for profile 1 preserves the prior default Gecko storage. Newly selected non-default profiles use a dedicated directory passed as the Gecko profile argument. Switching commits the selected tab, starts a separate foreground restart activity, then shuts down the old runtime after the helper acknowledges resume. The helper waits for old PID exit before launching the browser. Requires device verification.
- `windows/`: WinUI 3 shell, WebView2 named profiles and in-private controllers, native permission/download integration, native extension manager, scheme status and default browser setup via Inno installer.
- `sync-worker/`: optional token-protected encrypted snapshot storage. No server sees backup passwords. no multi-user account system, no endpoint redirects followed by clients.
- `.github/workflows/build.yml`: Rust/Worker tests, Android APK/lint, Windows portable build/installer, optional signing and pre-releases.

## Data handling
Private tabs receive ephemeral negative IDs, are never inserted into SQLite, and cannot become persisted selected tabs. Explicit download saves can create lasting files. The Android vault encrypts per-profile login data with an OS-managed AES key; passwords are never included in portable backups. Windows delegates password management to WebView2. Do not treat platform profile isolation as validated until tested.

Small store calls currently execute synchronously on UI threads; backup encryption and network I/O run on background threads. Larger future queries should use paginated async store commands. Engine tab state is bounded via an LRU live cap; Android holds in-memory session snapshots for discarded tabs. Windows discarded tabs re-navigate to their stored URL. The basic blocker list is shared from the Android asset JSON and read by Rust/Windows; it blocks listed ad hosts on subresource requests only.

## v0.3.0 additions
- Rust SQLite tables `filter_lists` and `download_resume` are created non-destructively on open. Foreign keys cascade on profile/download deletion.
- The Rust filter compiler supports domain-only ABP syntax, hosts lists and explicit exceptions, with unsupported syntax skipped. Windows uses cached sets; Gecko's built-in extension requests compiled rules via native messaging. Nothing is sent to an outside blocking service.
- Android transfers use a process foreground service. Resumption is conservative: ordinary HTTPS only, strong ETag, identity encoding, byte ranges, exact matching Content-Range. The original request body/cookies are not replayed. Resume is intentionally unavailable for private downloads.

## v0.4.0 additions
- Rust compiles a bounded ABP-style subset into indexed network and cosmetic rules. Android uses Gecko extension background matching and content scripts with constructed stylesheets. Windows uses a C# host-suffix index for network resource events, with per-document and frame cosmetic injection. Only selected selectors are injected, not the entire user filter file.
- The Windows extension popup renderer uses a separate same-profile WebView2 control with navigation restricted to the extension's origin; it denies host objects, messages, permission and download access. It is not a native Chromium browser-action context.
- Windows Material-inspired chrome uses tonal surface/container/selected color roles derived from the OS accent, rounded native controls and dialogs, theme-aware text, and high-contrast fallback. This is not the Jetpack Compose Material 3 component library.
- Native smoke workflow: Android emulator uses an x86_64 Rust target and local loopback HTML fixture; Windows runs a self-contained smoke build with isolated data and an unpacked extension fixture. The regular production APK stays ARM64 and normal Windows distribution remains runtime-dependent.

## v0.5.0 additions
- Optional advanced content blocking uses the open-source adblock-rust library. The engine is thread-local, configured once per profile and called directly through the existing JNI/C ABI without opening SQLite for request matching. Android serializes calls on a bounded single worker and falls back to the lightweight matcher if unavailable. Windows configures the engine on its UI thread. Browser request context is limited to what each engine exposes.
- Rust stores filter subscriptions per profile, merges their cached content with custom lists, and keeps data on failed refresh. Each app fetches user-selected HTTPS URLs with bounded bytes and no automatic redirects; foreground scheduling checks every 15 minutes and refreshes lists older than 24 hours.
- Windows declared extension sidebar pages have a dedicated same-profile webview, closed on private tab selection or profile change; no artificial chrome.action or chrome.tabs API is exposed. Live OS accent and high contrast events update the native Material-inspired color roles.
- Native runtime tests cover the new engine through the JNI/C ABI and subscription isolation. The actual emulator and Windows smoke workflows remain to be executed.

## v0.6.0 global tab workspace

The Rust core adds a read-only across-profile tab catalog and a singleton workspace selection referencing an existing tab. The owner is derived by JOIN, not duplicated. A tab creation can atomically insert its initial URL and select it; selection checks ownership and updates both the per-profile and global pointers inside a single transaction. WAL with synchronous FULL protects committed records on abrupt process exit. Existing databases migrate with an additive table; the previously selected profile remains a fallback until a regular tab is selected. Private IDs are negative and never sent to persistent tab operations. Profile-specific backup continue to read the scoped catalog. Cached thumbnails are local, optional and independent of tab persistence. Engine instances stay profile-scoped, and Android retains the single isolated GeckoRuntime restart mechanism.

## v0.7.0 interface layer and start page

Android renders about:blank with an opaque native Compose start page above its existing GeckoView, retaining native engine navigation. Windows uses a native XAML/WinUI start page and hides the existing WebView host while the selected tab is blank, avoiding web content overlap. Both keep actual websites in their existing engines. The additive shortcuts table is profile scoped, capped at 24 entries, validates HTTP(S) URLs and nonempty names, upserts by profile and URL, and cascades on profile deletion. Private mode does not display or modify shortcut data. Shortcuts are independent of bookmarks and deliberately local-only in this release.

## v0.8.0
The core publishes one search provider catalog to both shells. A versioned migration drops only retired sync metadata. Manual backup wire format stays unchanged. Android System WebView does not implement a general browser extension runtime. Windows guides users to install in desktop Chrome, then copies an explicitly selected Chrome extension installation (or a local ZIP/folder) into profile-owned local storage and uses the supported unpacked-extension API. Neither shell implements direct Chrome Web Store installation. Native UI motion leaves live webviews untouched.

## v0.8.1

Compose owns the native start page without a Gecko session. The runtime is initialized lazily before real navigation or engine-specific operations, with an explicit runtime-owner check. Until that point profile switches only load the selected profile's persisted tabs/settings and keep the same Android process. Active Gecko runtimes remain isolated and still use the independent foreground handoff.

## v0.8.3: isolated profile handoff continuity

ProfileSessionCache saves only verified current-URL regular tab state with a per-profile AES-GCM Keystore key and authenticated profile/tab/URL identity. Save requests are serialized, with 2 MiB per state and 32 MiB per profile; encrypted files are local no-backup cache data. A bounded handoff wait permits queued state writes before Gecko shutdown. Invalid, missing or oversize state falls back to the persisted tab URL. Closed tabs, deleted profiles and website-data clearing remove their restore state; private tabs are excluded. ProfilePreview supplies URL-verified thumbnails during handoff and until the destination Gecko view paints. These are not live website content. Gecko must still load the restored document, because its stock Android build cannot safely run fully isolated production runtimes concurrently. See Mozilla bug 1844829.
