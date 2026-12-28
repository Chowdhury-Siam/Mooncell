#!/usr/bin/env bash
# Manual GitHub Actions bootstrap. Never regenerate or overwrite an existing identity.
set -euo pipefail
umask 077
: "${RUNNER_TEMP:?GitHub runner temporary directory required}"
: "${GITHUB_REPOSITORY:?GitHub repository required}"
directory="$RUNNER_TEMP/mooncell-signing"
key="$directory/mooncell-release.p12"
fingerprint="$directory/signing-sha256.txt"

check_empty() {
  : "${GH_TOKEN:?Add the temporary ANDROID_BOOTSTRAP_TOKEN secret}"
  if [[ "${EXISTING_SIGNING:-false}" == true ]]; then
    echo "::error::Signing configuration already exists. Keep the existing key, do not generate a new one."
    exit 1
  fi
  # Paginate API results; an API/permission failure must never mean "no existing key".
  local secrets variables
  secrets="$(gh api --paginate "repos/$GITHUB_REPOSITORY/actions/secrets?per_page=100" --jq '.secrets[].name')"
  variables="$(gh api --paginate "repos/$GITHUB_REPOSITORY/actions/variables?per_page=100" --jq '.variables[].name')"
  if grep -Eq '^(ANDROID_KEYSTORE_BASE64|ANDROID_KEYSTORE_PASSWORD|ANDROID_KEY_ALIAS|ANDROID_KEY_PASSWORD)$' <<< "$secrets" ||
     grep -Fxq ANDROID_SIGNING_CERT_SHA256 <<< "$variables"; then
    echo "::error::An Android signing identity or partial configuration already exists. Refusing to overwrite it. See docs/RELEASING.md."
    exit 1
  fi
}

check_password() {
  : "${ANDROID_BOOTSTRAP_PASSWORD:?Add the ANDROID_BOOTSTRAP_PASSWORD secret}"
  if [[ "${#ANDROID_BOOTSTRAP_PASSWORD}" -lt 32 || "$ANDROID_BOOTSTRAP_PASSWORD" == *$'\n'* || "$ANDROID_BOOTSTRAP_PASSWORD" == *$'\r'* ]]; then
    echo "::error::Use a strong randomly generated password of at least 32 characters, with no line breaks."
    exit 1
  fi
}

cert_hash() {
  keytool -exportcert -keystore "$key" -alias mooncell -storepass:env ANDROID_BOOTSTRAP_PASSWORD |
    sha256sum | cut -d ' ' -f 1
}

case "${1:-}" in
  preflight)
    check_empty
    check_password
    ;;
  generate)
    check_password
    mkdir -m 700 "$directory"
    keytool -genkeypair -keystore "$key" -storetype PKCS12 -alias mooncell \
      -keyalg RSA -keysize 3072 -validity 10000 -dname "CN=Mooncell" \
      -storepass:env ANDROID_BOOTSTRAP_PASSWORD -keypass:env ANDROID_BOOTSTRAP_PASSWORD
    cert_hash > "$fingerprint"
    grep -Eq '^[0-9a-f]{64}$' "$fingerprint"
    ;;
  configure)
    check_empty
    check_password
    actual="$(cert_hash)"
    if [[ ! "$actual" =~ ^[a-f0-9]{64}$ || "$actual" != "$(cat "$fingerprint")" ]]; then
      echo "::error::Generated signing certificate verification failed."
      exit 1
    fi
    base64 -w0 "$key" | gh secret set ANDROID_KEYSTORE_BASE64 --repo "$GITHUB_REPOSITORY"
    printf '%s' "$ANDROID_BOOTSTRAP_PASSWORD" | gh secret set ANDROID_KEYSTORE_PASSWORD --repo "$GITHUB_REPOSITORY"
    printf '%s' mooncell | gh secret set ANDROID_KEY_ALIAS --repo "$GITHUB_REPOSITORY"
    printf '%s' "$ANDROID_BOOTSTRAP_PASSWORD" | gh secret set ANDROID_KEY_PASSWORD --repo "$GITHUB_REPOSITORY"
    gh variable set ANDROID_SIGNING_CERT_SHA256 --repo "$GITHUB_REPOSITORY" --body "$actual"
    # Bootstrap credentials are no longer needed. The PAT itself must be revoked by its owner.
    for name in ANDROID_BOOTSTRAP_PASSWORD ANDROID_BOOTSTRAP_TOKEN; do
      if ! gh secret delete "$name" --repo "$GITHUB_REPOSITORY"; then
        echo "::warning::Remove the temporary $name secret manually."
      fi
    done
    if [[ -n "${GITHUB_STEP_SUMMARY:-}" ]]; then
      {
        printf '## Android release signing configured\n\n'
        printf 'Public certificate SHA-256: `%s`\n\n' "$actual"
        printf 'Download the password-protected keystore backup artifact before it expires. Store it and the password privately; delete the artifact after downloading. Revoke your temporary PAT and run Build Mooncell on main.\n'
      } >> "$GITHUB_STEP_SUMMARY"
    fi
    ;;
  *) echo "Usage: $0 preflight|generate|configure" >&2; exit 2 ;;
esac
