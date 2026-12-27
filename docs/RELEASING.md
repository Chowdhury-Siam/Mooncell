# Build and release

Push the source to GitHub. GitHub Actions downloads dependencies and builds the Android ARM64 APK and Windows x64 app. The Windows Inno Setup installer registers browser capabilities but does not change the user's chosen default browser. Optional Windows signing does not install or use a certificate on your local computer.

## Optional Android signing
Set these repository Actions secrets to generate a signed release APK in addition to the debug APK:
- ANDROID_KEYSTORE_BASE64: base64 of your own JKS/PKCS12 file, with no extra text
- ANDROID_KEYSTORE_PASSWORD
- ANDROID_KEY_ALIAS
- ANDROID_KEY_PASSWORD

Keep the original keystore and passwords backed up securely. A release signed with a different key cannot update the existing debug-signed app in place.

## Optional Windows signing
- WINDOWS_PFX_BASE64: base64 of your own Authenticode signing PFX
- WINDOWS_PFX_PASSWORD

Signing requires a valid certificate compatible with SignTool file-based signing. Certain hardware-protected certificates need a different workflow. If no secrets are configured, CI uploads unsigned Windows binaries/installer and the debug Android APK; Windows may warn about unsigned packages.

## Automatic stable releases

Push to `main` or manually run **Build Mooncell** on `main`. Once the core, Android and Windows jobs pass, the release job reads the stable version from `core/Cargo.toml`, checks the Android and Windows version strings, and publishes a normal (non-prerelease) GitHub Release with the APK, Windows installer and Windows application ZIP. It creates the matching `vX.Y.Z` tag at the exact tested commit if needed. Explicit matching version tags are still supported.

Published releases are never modified or replaced. Further commits with the same version still build artifacts but skip publishing. Increase the application version for the next stable release. A tag pointing at a different commit or a mismatched version is rejected rather than overwritten. Pull requests and other branches cannot publish. The repository must allow its Actions token to create releases and tags.

Without signing secrets, the Android asset is a debug-signed APK and Windows binaries are unsigned; a stable GitHub release classification does not certify runtime quality or code-signing status.
