# Build and release

Push the source to GitHub. GitHub Actions downloads dependencies and builds the Android ARM64 APK and Windows x64 app. The Windows Inno Setup installer registers browser capabilities but does not change the user's chosen default browser. Optional Windows signing does not install or use a certificate on your local computer.

## Permanent Android signing (required for public releases)

Android requires the installed app and its update to have compatible signing identities. GitHub-hosted runners can generate a different debug key on each run, so debug APKs must not be distributed as updates. Mooncell now publishes only an Android release APK verified against an owner-pinned signing certificate SHA-256 fingerprint. Debug APKs remain available in Actions for testing only.

### First recover the original key, if possible

If you have the private keystore that signed your existing installation, use that same keystore, alias and passwords. You can compare the public certificate digest of the exact APK you originally installed using Android SDK Build Tools:

`apksigner verify --print-certs original.apk`

The APK contains the certificate, not the private signing key. A different keystore cannot update an app signed by an unavailable original key. Before uninstalling, export and validate a password-protected complete backup from the currently installed Mooncell. Retain the backup outside its app-private storage. Reinstall the new permanently signed APK once, then restore. Some website sessions and device-bound data cannot be restored; see BACKUP.md. Do not use a signature-check bypass.

### One-time setup on Windows

Run from the extracted source folder with PowerShell 7, a JDK (keytool on PATH), and GitHub CLI (gh auth login). The script reads any existing certificate pin and refuses to replace it with a different key.

For a new signing identity only:
```powershell
pwsh -File scripts/setup-android-signing.ps1 -Create
```

For an existing key, including an original debug key if it is recoverable:
```powershell
pwsh -File scripts/setup-android-signing.ps1 -Keystore "C:\path\original.keystore" -Alias androiddebugkey
```

Use your actual alias. Supply -SeparateKeyPassword if the key password differs from the store password. To configure the default new key again, rerun without -Create. Keep the keystore and passwords backed up securely; do not send them in chat or commit them. The script stores a newly created keystore in your home directory outside the repository by default.

### Manual setup

Alternatively, generate a private PKCS12 or JKS keystore locally with Java keytool (or use your original key). Add these repository **Settings → Secrets and variables → Actions → Secrets**:

- ANDROID_KEYSTORE_BASE64: base64 of your keystore, with no extra text
- ANDROID_KEYSTORE_PASSWORD: the store password
- ANDROID_KEY_ALIAS: the signing alias
- ANDROID_KEY_PASSWORD: the private key password

Under **Variables**, add ANDROID_SIGNING_CERT_SHA256 with the SHA-256 digest of the signing certificate shown by `keytool -list -v -keystore your-key.p12 -alias mooncell`. Colon-delimited and plain hexadecimal digests both work.

For example, PowerShell can copy the keystore base64 directly to your clipboard without printing it:
```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes("C:\path\your-key.p12")) | Set-Clipboard
```

Clear the clipboard after entering the secret. Do not copy the private key into the repository. The CI verifies the signed APK using apksigner and refuses publication if the certificate does not match. It includes a public signing-sha256 text file in each release. If the signing configuration is absent or incomplete, the new stable release is blocked with instructions (the separate Windows and Android debug build artifacts may still be available).

Install the **Mooncell-Android-arm64-release.apk** from GitHub Releases, not the debug workflow artifact. Keep using the same signing key for future releases.

## Windows setup and startup

The Windows x64 installer embeds the .NET 8 and Windows App SDK runtimes plus app-local Visual C++ runtime DLLs. It retains the previous install path and user-data directory to preserve profiles, tabs and settings. The package has a multi-resolution Mooncell icon and setup branding. The shared Evergreen WebView2 runtime is checked at install time; if missing, setup invokes Microsoft's signed bootstrapper (internet required). The portable ZIP includes the application runtimes but requires WebView2 to be installed separately.

The unpackaged WinUI build explicitly publishes the generated application PRI (package resource index) as Mooncell.pri and supplies a resources.pri fallback if the SDK did not already produce one. It preserves compiled XAML files from the build output. This avoids the missing application PRI failure described in WindowsAppSDK issue #6720. CI requires a nonempty app index and verifies installed files against the publish tree by SHA-256 before launch.

CI installs the generated installer in a temporary location and checks the actual installed executable on a synthetic local page with an isolated test profile. Packaging or startup failure blocks publishing and uploads diagnostic artifacts. The failing CI step prints the last startup stage, application log and associated Windows crash events; an optional minidump may be collected from the isolated CI test process and decoded using the Windows SDK debugger when available. Treat dumps as diagnostic files and share them only with trusted developers. If Mooncell fails to launch on a user's PC, check `%LOCALAPPDATA%\NativeBrowser\diagnostics\startup.log`; no browsing data is deliberately included, and the log remains local to the user's PC. Installing over the existing version is supported; setup does not delete the browser's data.

## Optional Windows signing
- WINDOWS_PFX_BASE64: base64 of your own Authenticode signing PFX
- WINDOWS_PFX_PASSWORD

Signing requires a valid certificate compatible with SignTool file-based signing. Certain hardware-protected certificates need a different workflow. If no Windows signing secrets are configured, CI uploads unsigned Windows binaries/installer; Windows may warn about unsigned packages.

## Automatic stable releases

Push to `main` or manually run **Build Mooncell** on `main`. Once the core, Android and Windows jobs pass, the release job reads the stable version from `core/Cargo.toml`, checks the Android and Windows version strings, and publishes a normal (non-prerelease) GitHub Release with the APK, Windows installer and Windows application ZIP. It creates the matching `vX.Y.Z` tag at the exact tested commit if needed. Explicit matching version tags are still supported.

Published releases are never modified or replaced. Further commits with the same version still build artifacts but skip publishing. Increase the application version for the next stable release. A tag pointing at a different commit or a mismatched version is rejected rather than overwritten. Pull requests and other branches cannot publish. The repository must allow its Actions token to create releases and tags.

The verified permanently signed Android APK is mandatory for stable publication. Windows signing remains optional; stable classification does not certify runtime quality.
