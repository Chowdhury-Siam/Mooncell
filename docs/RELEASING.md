# Build and release

Push the source to GitHub. GitHub Actions downloads dependencies and builds the Android ARM64 APK and Windows x64 app. The Windows Inno Setup installer registers browser capabilities but does not change the user's chosen default browser. Optional Windows signing does not install or use a certificate on your local computer.

## Permanent Android signing (required for public releases)

Android requires the installed app and its update to have compatible signing identities. GitHub-hosted runners can generate a different debug key on each run, so debug APKs must not be distributed as updates. Mooncell now publishes only an Android release APK verified against an owner-pinned signing certificate SHA-256 fingerprint. Debug APKs remain available in Actions for testing only.

### First recover the original key, if possible

If you have the private keystore that signed your existing installation, use that same keystore, alias and passwords. You can compare the public certificate digest of the exact APK you originally installed using Android SDK Build Tools:

`apksigner verify --print-certs original.apk`

The APK contains the certificate, not the private signing key. A different keystore cannot update an app signed by an unavailable original key. Before uninstalling, export and validate a password-protected complete backup from the currently installed Mooncell. Retain the backup outside its app-private storage. Reinstall the new permanently signed APK once, then restore. Some website sessions and device-bound data cannot be restored; see BACKUP.md. Do not use a signature-check bypass.

### Recommended: one-time setup entirely in GitHub Actions

No local Java or GitHub CLI is needed. Use this only when you do not have an existing signing key/configuration. First push this source (including the new workflow) to the repository's default branch.

1. Create a short-lived **fine-grained personal access token** at Settings → Developer settings → Personal access tokens → Fine-grained tokens. Restrict it to the Mooncell repository; give the repository permissions **Secrets: Read and write** and **Variables: Read and write**. The normal workflow token cannot configure these secrets.
2. In the Mooncell repository, open Settings → Secrets and variables → Actions → Secrets. Add:
   - `ANDROID_BOOTSTRAP_TOKEN`: the temporary PAT.
   - `ANDROID_BOOTSTRAP_PASSWORD`: a strong randomly generated password **at least 32 characters long**. Save this password in your password manager before running the workflow. It protects the keystore backup.
3. Open Actions → **Setup Android Signing** → Run workflow. Select the default branch and check the confirmation that you need a new signing key.
4. Wait for completion. The workflow generates the PKCS12 key, verifies its certificate, stores the four permanent signing secrets, pins the certificate SHA-256 in the repository variable, and removes the two temporary bootstrap secrets. It refuses to overwrite an existing signing identity or partial configuration.
5. Download the **Mooncell-encrypted-signing-backup** artifact before its three-day retention expires. Store the password-protected `mooncell-release.p12` and its password separately in secure private storage; delete the artifact after downloading. Repository readers may be able to download the encrypted artifact, so a strong random password is essential. No unencrypted private key or password is uploaded.
6. Revoke the temporary PAT in your GitHub account. Delete the temporary secrets manually if the workflow reported that their deletion failed.
7. Run **Build Mooncell** on main. Install the signed release APK, not the debug artifact.

If the setup fails after writing any permanent secret, do not delete the existing configuration and generate a different key. Use the downloaded encrypted keystore from that run to complete the four permanent secrets and fingerprint manually (or use the local PowerShell helper). Original signing identity is essential for in-place updates. If you have an original signing key, configure it using the manual or local instructions instead of running this new-key workflow.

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

The Windows x64 installer embeds the .NET 8 and Windows App SDK runtimes plus app-local Visual C++ runtime DLLs. It retains the previous install path and user-data directory to preserve profiles, tabs and settings. The package uses a custom high-DPI Mooncell wizard with automatic light/dark appearance, an installation review page, and percentage progress. Inno Setup 6.6.1 or newer is required to compile it. The normal directory picker and shortcut choices are retained; silent updates bypass custom UI. The shared Evergreen WebView2 runtime is checked at install time; if missing, setup invokes Microsoft's signed bootstrapper (internet required). The portable ZIP includes the application runtimes but requires WebView2 to be installed separately.

The unpackaged WinUI build explicitly publishes the generated application PRI (package resource index) as Mooncell.pri and supplies a resources.pri fallback if the SDK did not already produce one. It preserves compiled XAML files from the build output. This avoids the missing application PRI failure described in WindowsAppSDK issue #6720. CI requires a nonempty app index and verifies installed files against the publish tree by SHA-256 before launch.

CI installs the generated installer in a temporary location, repeats installation without an explicit directory to verify path and data preservation, and checks the actual installed executable on a synthetic local page with an isolated test profile. Packaging or startup failure blocks publishing and uploads diagnostic artifacts. The failing CI step prints the last startup stage, application log and associated Windows crash events; an optional minidump may be collected from the isolated CI test process and decoded using the Windows SDK debugger when available. Treat dumps as diagnostic files and share them only with trusted developers. If Mooncell fails to launch on a user's PC, check `%LOCALAPPDATA%\NativeBrowser\diagnostics\startup.log`; no browsing data is deliberately included, and the log remains local to the user's PC. Installing over the existing version is supported; setup does not delete the browser's data.

## Optional Windows signing
- WINDOWS_PFX_BASE64: base64 of your own Authenticode signing PFX
- WINDOWS_PFX_PASSWORD

Signing requires a valid certificate compatible with SignTool file-based signing. Certain hardware-protected certificates need a different workflow. If no Windows signing secrets are configured, CI uploads unsigned Windows binaries/installer; Windows may warn about unsigned packages.

## Automatic stable releases

Push to `main` or manually run **Build Mooncell** on `main`. Once the core, Android and Windows jobs pass, the release job reads the stable version from `core/Cargo.toml`, checks the Android and Windows version strings, and publishes a normal (non-prerelease) GitHub Release with the APK, Windows installer and Windows application ZIP. It creates the matching `vX.Y.Z` tag at the exact tested commit if needed. Explicit matching version tags are still supported.

Published releases are never modified or replaced. Further commits with the same version still build artifacts but skip publishing. Increase the application version for the next stable release. A tag pointing at a different commit or a mismatched version is rejected rather than overwritten. Pull requests and other branches cannot publish. The repository must allow its Actions token to create releases and tags.

The verified permanently signed Android APK is mandatory for stable publication. Windows signing remains optional; stable classification does not certify runtime quality.

## Build caches and timing measurements

See [CI optimization](CI_OPTIMIZATION.md) for cache behavior, optional encrypted Gradle configuration caching, platform change detection and cold/warm timing comparisons. Main/tag/manual builds retain all release artifacts and verification steps.

## In-app updates (v0.8.32)

Settings → App updates checks the official public `Chowdhury-Siam/Mooncell`
repository. CI publishes `Mooncell-update.json` with exact final installer
sizes, SHA-256 hashes and release notes. The direct latest-release asset URL
avoids the API rate limit; the GitHub releases API is a fallback for older
releases. No updater account or token is required. Forks must update the
repository constants in all three frontends and scripts/update_manifest.py.

Downloads retry transient failures and preserve interrupted transfers for
resumption. If a server ignores a Range request, the transfer restarts safely.
A verified cached installer can be reused without another transfer. The
updater downloads only newer stable versions from the official repository.

Android verifies size, SHA-256, package name, version code and signing identity.
Allow installation from Mooncell when prompted; Android still requires user
confirmation in its package installer. If app lock intervenes, unlock and
reopen App updates; the verified APK remains available. Debug or differently
signed APKs cannot update in place.

Windows verifies the official installer before starting it. Registered
installations use their existing directory, silent setup after user consent,
normal Windows security checks, and relaunch after successful installation.
Portable installations use interactive setup. Authenticode signing remains
optional, and Windows security policy still applies.

Linux checks and downloads the verified Flatpak to Downloads. The host
software manager or `flatpak install --user <bundle>` performs installation.
The sandbox does not bypass host installation permissions.

Regular browser data stays in its existing location; private tabs are not
restored. Updates do not modify existing published releases.

### Installation folder branding (v0.8.27+)

Fresh installations default to `%LOCALAPPDATA%\Programs\Mooncell`. Inno Setup deliberately reuses existing install locations on upgrades, including paths ending in NativeBrowser, to avoid orphaning old installed files or breaking shortcuts. To move an existing installation to a renamed location: export an encrypted backup as a precaution, close Mooncell, uninstall the existing app, and run the new installer, selecting a Mooncell folder (for example `R:\Apps\Mooncell`). The uninstall does not remove the browser's separate profile data directory. Keep the legacy AppId, registry identifiers, and data directory unchanged so existing profiles, default-browser associations, and update identity remain compatible. Never rename the profile-data directory manually.
