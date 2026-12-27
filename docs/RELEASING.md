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

## First release
Run builds and manual tests before tagging. Then create a tag (e.g. `git tag v0.2.0 && git push origin v0.2.0`). The release job publishes a pre-release, not a stable daily-use browser. Do not overwrite a published version; bump the version and tag for fixes.
