# Build and release

Push the source to GitHub. GitHub Actions downloads dependencies and builds the Android ARM64 APK and Windows x64 app. The Windows Inno Setup installer registers browser capabilities but does not change the user's chosen default browser. Optional Windows signing does not install or use a certificate on your local computer.

## Optional Android signing
Set these repository Actions secrets to generate a signed release APK in addition to the debug APK:
- ANDROID_KEYSTORE_BASE64: base64 of your own JKS/PKCS12 file, with no extra text
- ANDROID_KEYSTORE_PASSWORD
- ANDROID_KEY_ALIAS
- ANDROID_KEY_PASSWORD

Keep the original keystore and passwords backed up securely. A release signed with a different key cannot update the existing debug-signed app in place.

## Windows setup and startup

The Windows x64 installer embeds the .NET 8 and Windows App SDK runtimes plus app-local Visual C++ runtime DLLs. It retains the previous install path and user-data directory to preserve profiles, tabs and settings. The package has a multi-resolution Mooncell icon and setup branding. The shared Evergreen WebView2 runtime is checked at install time; if missing, setup invokes Microsoft's signed bootstrapper (internet required). The portable ZIP includes the application runtimes but requires WebView2 to be installed separately.

The unpackaged WinUI build explicitly publishes the generated application PRI (package resource index) as Mooncell.pri and supplies a resources.pri fallback if the SDK did not already produce one. It preserves compiled XAML files from the build output. This avoids the missing application PRI failure described in WindowsAppSDK issue #6720. CI requires a nonempty app index and verifies installed files against the publish tree by SHA-256 before launch.

CI installs the generated installer in a temporary location and checks the actual installed executable on a synthetic local page with an isolated test profile. Packaging or startup failure blocks publishing and uploads diagnostic artifacts. The failing CI step prints the last startup stage, application log and associated Windows crash events; an optional minidump may be collected from the isolated CI test process and decoded using the Windows SDK debugger when available. Treat dumps as diagnostic files and share them only with trusted developers. If Mooncell fails to launch on a user's PC, check `%LOCALAPPDATA%\NativeBrowser\diagnostics\startup.log`; no browsing data is deliberately included, and the log remains local to the user's PC. Installing over the existing version is supported; setup does not delete the browser's data.

## Optional Windows signing
- WINDOWS_PFX_BASE64: base64 of your own Authenticode signing PFX
- WINDOWS_PFX_PASSWORD

Signing requires a valid certificate compatible with SignTool file-based signing. Certain hardware-protected certificates need a different workflow. If no secrets are configured, CI uploads unsigned Windows binaries/installer and the debug Android APK; Windows may warn about unsigned packages.

## Automatic stable releases

Push to `main` or manually run **Build Mooncell** on `main`. Once the core, Android and Windows jobs pass, the release job reads the stable version from `core/Cargo.toml`, checks the Android and Windows version strings, and publishes a normal (non-prerelease) GitHub Release with the APK, Windows installer and Windows application ZIP. It creates the matching `vX.Y.Z` tag at the exact tested commit if needed. Explicit matching version tags are still supported.

Published releases are never modified or replaced. Further commits with the same version still build artifacts but skip publishing. Increase the application version for the next stable release. A tag pointing at a different commit or a mismatched version is rejected rather than overwritten. Pull requests and other branches cannot publish. The repository must allow its Actions token to create releases and tags.

Without signing secrets, the Android asset is a debug-signed APK and Windows binaries are unsigned; a stable GitHub release classification does not certify runtime quality or code-signing status.
