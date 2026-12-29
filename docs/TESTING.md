# Verification
> Android GeckoView-specific sections below describe the historical implementation through v0.8.3. For current Android architecture and test requirements, see [WEBVIEW_MIGRATION.md](WEBVIEW_MIGRATION.md).

## Automated checks
- `cargo test --manifest-path core/Cargo.toml`: URL safety, profile scoping, backup roundtrip/wrong password, advanced network/cosmetic matching, subscription isolation; run on GitHub Actions (not run locally in authoring environment).
- `node --test sync-worker/src/index.test.mjs`: token enforcement, slot separation, plaintext rejection, retired sync endpoint rejection.
- `node --test android/app/src/main/assets/blocker/rules.test.cjs`: domain, URL path, resource type, scoped cosmetics and exception matching.
- `dotnet run --project tests/WindowsFilters/WindowsFilters.csproj`: equivalent Windows matcher behavior (configured in CI).
- `node --check android/app/src/main/assets/blocker/background.js`.
- Android assembleDebug/lintDebug and Windows publish plus installer build run in CI. No actual native results are asserted here.

## Runtime test workflow

After pushing the source, open **Actions → Native runtime smoke tests → Run workflow**. This runs the Android emulator instrumentation test and the Windows app smoke mode with a temporary data directory. It publishes test reports. The tests are not a replacement for physical-device, extension, download, privacy, and performance acceptance testing. A Windows runner with sufficient WebView2 runtime/UI access is required.

## Native integration smoke tests (pending)
1. Install the ARM64 APK, run the Windows portable folder and installer with runtime prerequisites. Check light/dark/system theme; Android dynamic colors and top/bottom address layout.
2. Navigate HTTPS/HTTP pages, search engines and custom template, back/forward/reload; test HTTPS-only mode, pop-up windows, JS dialogs, file input and websites with protected media.
3. Create, rename, delete non-default profiles. Sign into a test account, write test cookie/localStorage, install extension in only one profile, switch to other, inspect storage and extension list. On Android, verify the runtime process and custom profile directory change and switching is reliable on repeated runs. Check v0.1.0 migration.
4. Create normal/private tabs; browse, bookmark, close, restart; no private URLs in tab/home/history SQLite pages. Test private cookie separation, credential suppression, explicit private downloads (files may remain), and switching profiles.
5. Pin/group tabs, change live limit, open five pages and verify tab restore (Android in-memory state, Windows URL). Active regular tab should restore following restart. Verify background tabs not leaking engine instances.
6. Test Android signed XPI install, permission dialog, denial, enable/disable/remove, options pages, action clicks and popup. Windows unpacked add-on, per-profile enable/disable/remove, dedicated popup page and ordinary options page. Unsupported extension popup/browser APIs should be documented, not hidden.
7. Install a trusted test extension with request blocking; compare built-in domain blocker on/off and engine tracking prevention. Confirm normal websites remain usable.
8. Test Android camera/microphone/location permission grant and denial, JS choices, file picker, password prompts and saved-login delete. Verify vault encryption, no plaintext files, private mode suppression and profile deletion. Test Windows permissions and password settings.
9. Download from authenticated and public endpoints; cancel and check incomplete files. Verify Android sharing and Windows save picker, pause/resume, interrupted record handling, and profile list separation.
10. Export backup in Android, import in Windows and reverse. Wrong password/tamper must fail without import. Check duplicate merging, private exclusion, history/password exclusion and settings updates. Deploy your Worker with a private token and verify upload/download between devices. Verify invalid token and slot separation.
11. Upgrade a sync-enabled profile; verify local records remain, sync controls and credentials are removed, and manual backups still work.
12. Test Android foreground service when Home is pressed; verify pause and resume with a strong ETag and matching Content-Range, server refusing ranges, changed ETag, expired links, interrupted process and private downloads.
13. Test filter lists in both profiles, domain exceptions, subdomains, unsupported options, and extension page buttons.
14. Verify default-browser selection and external link handling; Windows registry entries removed when uninstalled. Test debug/release signatures if configured.
15. Run sustained browsing, memory, startup and APK/installer size measurements on target devices. Test offline, network failure, engine crash, multiple windows, process recreation and screen rotation.

No manual integration or security audit has been completed.

## v0.5.0 acceptance additions
- Enable content blocking and Advanced Rust blocker. Test third-party and domain-scoped exceptions, regex and wildcard rules, generic and URL-specific cosmetic selectors; compare with lightweight mode and verify pages still load when advanced matching is unavailable.
- Add a trusted HTTPS test subscription, refresh, remove, and verify another profile cannot access it. Test non-200 responses, oversized input, and failed refresh retaining the previous rules. Verify no refresh starts with private tabs open.
- Use a trusted unpacked extension that declares both popup and side-panel page. Verify quick launcher, same-profile storage, closing the panel on private tab/profile switch, and disabled/removed extension handling. Browser action event/context compatibility is engine-limited.
- Change Windows accent/theme/high-contrast while open and verify the shell follows the new state. Check small window sizing and native keyboard navigation.

## v0.6.0 cross-profile workspace acceptance

1. Upgrade an existing v0.5.0 installation: existing profile IDs, tabs, settings, bookmarks, extension data and cookies remain intact.
2. With only Personal available, tap + (or Ctrl+T on Windows); a tab opens directly. Create Work in Settings; now + opens a profile chooser. Cancel without creating any tab; select Work and verify it opens in Work.
3. Log in to the same test site with different accounts in Personal and Work. Open several pages per profile. All tabs shows cards from both profiles; search and profile filter narrow the list; each card identifies its owner. Select a Personal card while in Work and verify correct URL and session. Android will automatically restart its isolated runtime; Windows opens the named profile.
4. Close a card from the inactive profile, confirm only that tab is deleted. Pin/group a tab and verify metadata remains after switching. The website opening a new window and extension options must inherit their source profile.
5. Force-stop Android (adb shell am force-stop com.mooncell) and reopen via launcher. On Windows end Mooncell.exe via Task Manager, then relaunch. Verify all regular tabs, last selected regular profile/tab, URLs and custom profile names remain. Repeat after creating a tab, before the page completes loading. Confirm private tabs do not return, and switching with open private tabs is blocked with a message.
6. Preview images are best effort: never expect a thumbnail for a newly created, never-rendered or private tab. Check cache deletion on close/profile removal. The full in-page DOM/form state and cross-restart engine navigation history are not promised.

## v0.7.0 interface acceptance

- Launch into a blank tab in light, dark and system themes. Verify the native start page, branded mark, compact toolbar, keyboard search, and no web page surface bleeding through the start page. Check short/narrow phone layouts and resizing on Windows, text scaling, and high contrast on Windows.
- Add a site shortcut; add the same URL with a new name; remove it. Verify it loads in its owning profile and survives force-stop. Another profile and private start pages must not show these shortcuts.
- Check the Android menu sheet and full-screen grouped settings navigation, including hardware back. Check the Windows menu and category dialogs, and that all settings still save and apply.
- Test bookmarks, history, downloads, extensions, profile management, privacy settings, data clear and encrypted backup from their new entry points. Confirm navigation, private and regular tab creation, OS links, and page popups still follow profile ownership.
- Open regular and private tabs, filter and search the overview, close a non-active card, switch profiles, and force-stop/restart. Repeat previous v0.6.0 tests; profile data and regular tabs should remain intact. Actual native builds and visual acceptance are required.

## v0.7.1 Mooncell profile-switch regression

The manual Native runtime smoke tests workflow runs tests/android_profile_switch.py externally after Android instrumentation, because switching intentionally kills the old Gecko process. It creates a profile, switches back, and opens a new tab in the other profile; each step must observe Mooncell automatically return to the foreground with the correct profile and a new PID, without manually relaunching. On physical devices, repeat from the launcher, profile settings and global tab grid; verify isolated cookies/extensions and regular tab persistence. Android package change means the previous application remains separate; test encrypted backup import for supported data if migrating manually.

## v0.8.0 acceptance
- Verify every search engine and custom template with a query containing spaces and Unicode, separately per profile.
- Test UI motion, disabled OS animations, scrolling, opening/closing cards and repeated profile switches on actual devices.
- Test AMO listing installation and rejected incompatible add-ons; verify permission prompts and profile isolation.
- On Windows, install a trusted extension in Chrome, import it from Mooncell, verify the original is untouched, test removal and confirm the imported extension has no automatic store updates. Direct Chrome store installation is unsupported.

## v0.8.1 profile switching acceptance

The external profile test now asserts that creating and switching between native blank tabs keeps the same browser PID. Once navigation has started Gecko, switching profiles must instead change PID, preserve the target tab and resume Mooncell without launcher interaction. Test repeated blank switches, first URL entry, opening extensions from a start page, and forced-stop restore. Measure actual latency on a target phone; the build environment has no emulator.

## v0.8.2 keyboard layout acceptance

- On a fresh native start page, tap the address field with the bottom toolbar enabled. The address bar must remain completely visible and sit one normal toolbar padding above the docked keyboard; no large gap, top-edge panning or status-bar overlap. The start page should compact and scroll if needed.
- Type a URL or search, dismiss the keyboard using system Back, and reopen it; verify the full-size start page returns and focus/keyboard action navigation works.
- Repeat in light and dark mode, landscape, gesture and three-button navigation, with densely populated quick sites, private start page, top toolbar, and website HTML input fields.
- A signed ARM64 APK is built locally; keyboard geometry still requires emulator or device acceptance.

## v0.8.3 restore acceptance

- Load different web pages in two profiles, scroll and navigate several times. Switch between profile cards; confirm destination URL never changes to a transient about:blank, the previous destination preview is displayed only for its exact URL, and the website becomes interactive after first paint. Verify back/forward and supported scroll/form restoration when Gecko has emitted valid state. Running page scripts/live media cannot survive a cold engine handoff.
- Choose Allow or Deny for audible autoplay, switch profiles and return; the explicit choice should be remembered only for that origin/profile. Reset the choice from Privacy & security, then test the prompt again. Private tabs must not persist the choice.
- Verify session files are encrypted, URL/profile bound and removed on close, profile deletion and clear-website-data. Force-stop and restore the regular tab list; corrupt/delete restore files and confirm URL fallback works.
- Repeat same-profile tab selection, new blank tabs, permissions, and the v0.8.2 keyboard test. Measure actual latency and verify end-to-end on a device. No device/emulator was available for local runtime acceptance.


## v0.8.18 extension acceptance

- Windows: select a regular profile, open Settings → Extensions → Install from Chrome Web Store. Paste a real store listing, open in Chrome, install there, return and select Import installed extensions. Review the permission preview, cancel once, then install. Check the Chrome installation is unchanged.
- Restart Mooncell, open the same profile, verify the extension remains present. Switch profiles: it must not be present in the other profile. Verify enable, disable, remove, declared popup/options/side pages with a compatible extension. Verify InPrivate does not automatically enable extensions. Verify ordinary tabs remain on restart.
- Install a trusted unpacked folder and a ZIP with root manifest or one wrapper directory. Check source removal does not break the app-managed copy. Verify invalid ZIP paths, links, duplicate entries and absent manifest fail safely; no extracted content escapes the staging root. Test update by reimporting; extensions with unstable IDs may require manually removing the old version.
- Android: Settings → Extensions displays the actual engine limit and profile-specific filtering controls. No fake extension install action is provided.
- The existing CI WindowsFilters .NET test project covers ZIP extraction and Chrome URL validation. A Windows WebView2 runtime smoke test and manual acceptance remain required for real extension behavior.


## v0.8.19 download manager acceptance

- Queue three large public direct downloads on Android and Windows. Only two managed transfers run at a time, the third is queued. Check filtered lists, search, throughput, progress, ETA and cancellation.
- Use a test HTTPS server with a strong ETag, Accept-Ranges and a known large length. Verify contiguous range offsets, correct output SHA-256, pause/resume and app force-stop recovery. Confirm server changes or malformed range responses never append unvalidated bytes. Verify fallback for servers that ignore ranges on the first batch.
- Test HTTP, authenticated links and redirects; website downloads use only their owner's cookies, with no multiconnection requests for authenticated/private transfers. Explicit download files remain untouched on record removal. Profile-scoped direct jobs can coexist independently on Windows; native WebView2 transfer/profile switching remains engine-constrained.
- Download histories, completed files and regular tabs remain after restart. Queued transfers that had not started become interrupted; no private session history is added to the database. Verify private download scratch data is cleaned on Android after a force stop.
- CI range-planner tests cover bounded batches, offsets and the final byte. Native end-to-end transfer, throughput, integrity and device behavior require the platform runners.


## v0.8.20 address editor

- Android: tap a nonempty address once; verify full selection, typing/pasting replaces it, and a second tap can place the caret. Repeat with top/bottom toolbar, a private tab, and after switching profiles. The native keyboard layout test also checks selection through accessibility.
- Windows: click an unfocused URL once and verify full selection; click again to place the caret. Check Ctrl+L, keyboard focus and typing/replacement. Blank start page remains empty.


## v0.8.21 download metadata and settings

- Download a file from a website; verify link, filename, reported size and host in the confirmation. Copy/paste, edit link, check size, rename and confirm. Unchanged website requests must use the original engine/profile cookies; an edited link must never inherit those cookies. HEAD previews are anonymous and may be refused.
- Verify persisted source and final redirected URL, MIME type, host, server header where available, size, copy actions, search and sorting in the manager, including after restarting. Older records show unavailable link when not recorded. Retry/edit must create a new task without changing an existing partial or finished file.
- Test profile-scoped connection settings 1–4 and per-transfer speed limits including 0 (unlimited). Verify output hash against test fixture under cap/uncapped, pause/resume, changed validator rejection and range fallback. Native Windows website operations retain engine behavior; private Windows website source editing is unavailable.
- Upgrade a v4 database with old download rows, verify additive v5 migration; export/restore new details and old backup without details, check profile isolation and cascade removal. Private metadata must never enter SQLite. Explicitly copied URLs may remain in the OS clipboard.
- Native SDK and device checks remain necessary for popup UI, network behavior and measured throughput.

## v0.8.22 lockout and content protection

- Rust tests: new policy delay, authentication, lockout attempts, backup exclusion, curated cache and independent profile opt-outs, rule sanitization and picked cosmetic rules.
- Workspace SQLite persistence test: v5 → v6 additive schema, preserve credentials, lockout deadline and preferences after abrupt process exit.
- Device acceptance: enable lock with three tries and 10 minutes, fail three times, force-stop and reopen, verify countdown; after expiry fail another batch, verify 20-minute lockout; authenticate and verify next lockout resets. Change only lockout settings using current credential. Reject changes while locked.
- Start regular profiles A/B, refresh built-in lists (check list cache status), toggle protection and pause one website independently, reload and inspect blocked request count. Pick an element and check it is hidden after reload only in that profile. Switch live tabs and verify correct rules. Disable protection, reload, and check page is restored. Private tabs must not write rules or visit statistics. Compare memory and load times with protection off/on. Native device checks remain required.

## v0.8.23 profile drag

- Geometry tests cover midpoint transitions, bounds, multi-position moves, reverse moves and invalid IDs on Android and Windows.
- Manual native acceptance: create four profiles, hold a drag handle, move slowly across half a slot (the held card tracks the finger with no position easing; the neighboring card changes slots), then move across multiple slots and back. Release and verify the card settles and the order persists after restart. Cancel the gesture and verify original order remains. Long-press the row body for Rename/Delete, check profile switching and accessibility Move up/down actions. Test a long list near both scroll edges; Windows mouse/touch and reduced motion; Android large font sizes and device animation settings.
