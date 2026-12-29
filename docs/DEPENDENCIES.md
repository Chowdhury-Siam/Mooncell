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

## Built-in upstream list catalog (v0.8.22)

- uBlock Origin's uAssets lists: https://github.com/uBlockOrigin/uAssets — GPL-3.0, upstream license https://github.com/uBlockOrigin/uAssets/blob/master/LICENSE . Attribution to uBlock Origin contributors. The app downloads original public list text directly from upstream at runtime and compiles a supported subset locally; original uBO extension code, scriptlets and redirect resources are not distributed.
- EasyList and EasyPrivacy: The EasyList authors (https://easylist.to/), dual GPLv3-or-later / CC BY-SA 3.0-or-later: https://easylist.to/pages/licence.html . Lists are downloaded from their published HTTPS URLs. The shared public cache contains no browser account or site activity.
- Any redistribution of downloaded or modified list assets must comply with the independent upstream licenses. This source archive contains only list URLs, original integration code and the previous small domain set, not upstream list copies.
