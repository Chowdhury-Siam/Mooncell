#!/usr/bin/env bash
# GitHub-hosted Linux runners already include the Android command-line tools.
set -euo pipefail
sdk_root="${ANDROID_HOME:-${ANDROID_SDK_ROOT:-}}"
if [[ -z "$sdk_root" || ! -d "$sdk_root" ]]; then
  echo "Android SDK not installed on this runner." >&2
  exit 1
fi
sdkmanager="$sdk_root/cmdline-tools/latest/bin/sdkmanager"
if [[ ! -x "$sdkmanager" ]]; then
  sdkmanager="$(find "$sdk_root/cmdline-tools" -type f -path '*/bin/sdkmanager' | sort -V | tail -n 1)"
fi
if [[ ! -x "$sdkmanager" ]]; then
  echo "Android SDK command-line tools not found." >&2
  exit 1
fi
echo "Using installed SDK manager: $sdkmanager"
# sdkmanager can close its stdin after accepting all licenses. Ignore only
# the writer's SIGPIPE, not a non-zero exit from sdkmanager itself.
{ yes || true; } | "$sdkmanager" --sdk_root="$sdk_root" --licenses
# A restored or image-provided package needs no repeated installation.
missing=()
[[ -f "$sdk_root/platforms/android-37.2/android.jar" ]] || missing+=("platforms;android-37.2")
[[ -x "$sdk_root/build-tools/36.0.0/apksigner" ]] || missing+=("build-tools;36.0.0")
[[ -x "$sdk_root/ndk/28.2.13676358/toolchains/llvm/prebuilt/linux-x86_64/bin/clang" ]] || missing+=("ndk;28.2.13676358")
if (( ${#missing[@]} )); then
  "$sdkmanager" --sdk_root="$sdk_root" "${missing[@]}"
else
  echo "All pinned SDK packages already installed."
fi
if [[ -n "${GITHUB_ENV:-}" ]]; then
  printf 'ANDROID_HOME=%s\nANDROID_SDK_ROOT=%s\n' "$sdk_root" "$sdk_root" >> "$GITHUB_ENV"
fi
if [[ -n "${GITHUB_PATH:-}" ]]; then
  printf '%s\n' "$(dirname "$sdkmanager")" "$sdk_root/platform-tools" >> "$GITHUB_PATH"
fi
