"""Validate the APK certificate reported by apksigner against an owner-pinned digest."""
import hmac
import os
import re
import sys


def normalize(value):
    result = value.strip().replace(":", "").lower()
    if not re.fullmatch(r"[0-9a-f]{64}", result):
        raise ValueError("Expected one SHA-256 certificate fingerprint (64 hex characters)")
    return result


def verify(report, expected):
    expected = normalize(expected)
    found = re.findall(r"^Signer #([0-9]+) certificate SHA-256 digest:\s*([^\r\n]+)$", report, re.M)
    if len(found) != 1 or found[0][0] != "1":
        raise ValueError("Expected exactly one APK signing certificate")
    actual = normalize(found[0][1])
    if not hmac.compare_digest(actual, expected):
        raise ValueError("APK signing certificate differs from ANDROID_SIGNING_CERT_SHA256")
    return actual


if __name__ == "__main__":
    try:
        print(verify(sys.stdin.read(), os.environ.get("EXPECTED_SIGNER", "")))
    except ValueError as error:
        print(f"Android release blocked: {error}", file=sys.stderr)
        sys.exit(1)
