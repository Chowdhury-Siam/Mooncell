# Windows responsiveness — Mooncell v0.8.28

This update builds on v0.8.27 and keeps WebView2, WinUI, all existing browser features, and UI animations. It does not change global tab limits or suspend background pages more aggressively.

## Changes

- Network filtering snapshots WebView2 request metadata on its UI apartment, awaits a bounded request on the existing Rust filter worker, then completes the WebView2 deferral on the dispatcher. A 60 ms timeout or unavailable matcher retains the existing indexed local-rule fallback. Policy ownership is checked again before completing an asynchronous response. This eliminates synchronous per-request dispatcher waits without disabling the blocker. Cosmetic filtering still runs at document load and advanced navigation completion; the loading indicator updates before the latter pass.
- The initial/new profile rule bundle is built on a background task, and existing profiles reuse their installed policies during switching. Subscription downloads, database writes, and policy rebuilds do not intentionally block the UI dispatcher. Rebuilt policies replace their original only if still current, preventing a delayed refresh from overwriting a changed profile policy. Unchanged preference and custom-rule writes are skipped. Non-filter settings no longer unnecessarily rebuild filter lists.
- Selection and overview opening no longer wait for preview capture. Recent previews are reused with a 2.5 s per-tab throttle, one in-flight capture per tab, a 3 MiB limit, and validated temporary-file replacement. Private tabs are excluded. Disposed tabs, changed URLs, cleared data and deleted profiles cannot publish stale in-flight previews. A preview may show its last captured state until a later capture completes.
- Title and URL events still persist changes in the core, but the strip updates the affected card on a coalesced low-priority dispatcher callback rather than loading all tabs and restyling every card. Structural changes retain full refresh and appearance changes still restyle cards. Existing tab selection animations remain.
- Retained controllers avoid repeated COM settings calls if values are unchanged. New or already selected target tabs skip duplicate selection transactions. Normal URL, history, tab order and active tab persistence retain their durable behavior.

## Validation

The Python CI contract tests verify use of deferrals, absence of synchronous worker waits, nonblocking preview selection, incremental tab updates and preserved persistence calls. The WindowsFilters .NET console test links the production blocking worker with a synthetic native-call fixture and checks that a delayed request yields asynchronously, times out with the existing fallback, and then recovers with profile-specific decisions. The existing CI also builds the Windows installer and runs installed startup smoke tests.

Actual Windows rendering, CPU/RAM and frame-rate performance must be verified on a Windows machine. No frame-rate, memory or latency benchmark is claimed from the source-only environment.
