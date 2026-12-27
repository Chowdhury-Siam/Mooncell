# Dependencies and licenses

This source uses third-party native rendering and UI frameworks plus Rust libraries.
The project itself has no selected license yet. All dependency licenses remain applicable.

- AndroidX WebKit: Apache License 2.0; Android System WebView is provided and updated separately by the device.
- WebView2: Microsoft WebView2 Runtime distribution terms.
- WinUI / Windows App SDK: Microsoft package license and applicable redistributable terms.
- Jetpack Compose Material 3: Android Open Source Project package licenses.
- adblock-rust 0.14.0: Brave's open-source content blocking engine, obtained by Cargo. Upstream: https://github.com/brave/adblock-rust/ . Registry metadata and license files are authoritative: https://crates.io/crates/adblock . No Brave browser UI or resource/scriptlet package is copied or included in this project.
- Filter subscriptions are user-selected third-party lists; their terms apply. The application does not bundle commercial or third-party filter lists beyond its existing small built-in domain set.

Before public release, choose a project license and review the actual resolved dependency license notices (including transitive dependencies and native runtime redistributables).
