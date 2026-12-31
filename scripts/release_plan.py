"""Validate a stable version and plan an immutable GitHub release."""
import os
import re
import subprocess
import tomllib
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]


def read_tag(root=ROOT):
    version = tomllib.loads((root / "core/Cargo.toml").read_text())["package"]["version"]
    if not re.fullmatch(r"(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)", version):
        raise ValueError("A stable release requires a numeric X.Y.Z version")
    android = re.search(r'versionName\s*=\s*"([^"]+)"', (root / "android/app/build.gradle.kts").read_text())
    windows = ET.parse(root / "windows/NativeBrowser/NativeBrowser.csproj").findtext(".//Version")
    installer = re.search(r'^#define AppVersion "([^"]+)"', (root / "windows/installer/NativeBrowser.iss").read_text(), re.M)
    linux = re.search(r'^VERSION = "([^"]+)"', (root / "linux/mooncell.py").read_text(), re.M)
    appstream = ET.parse(root / "linux/com.mooncell.Mooncell.metainfo.xml").find("./releases/release")
    if not android or not installer or not linux or appstream is None or any(v != version for v in (android.group(1), windows, installer.group(1), linux.group(1), appstream.get("version"))):
        raise ValueError("Android, Windows, Linux, installer and Rust versions must match")
    return f"v{version}"


def release_exists(tag):
    request = Request(
        f"{os.environ['GITHUB_API_URL']}/repos/{os.environ['GITHUB_REPOSITORY']}/releases/tags/{tag}",
        headers={"Authorization": f"Bearer {os.environ['GH_TOKEN']}", "Accept": "application/vnd.github+json"},
    )
    try:
        with urlopen(request, timeout=30) as response:
            return response.status == 200
    except HTTPError as exc:
        if exc.code == 404:
            return False
        raise


def plan(tag, ref, sha, event, exists, remote_tag):
    if event == "pull_request" or (ref != "refs/heads/main" and ref != f"refs/tags/{tag}"):
        raise ValueError("Ref does not match the stable release version or main")
    if exists(tag):
        return False
    existing_commit = remote_tag(tag)
    if existing_commit and existing_commit != sha:
        raise ValueError(f"Existing tag {tag} points to a different commit; refusing to replace it")
    return True


def tag_commit(tag):
    ref = f"refs/tags/{tag}"
    raw = subprocess.check_output(["git", "ls-remote", "origin", ref, ref + "^{}"], text=True, cwd=ROOT)
    refs = dict((name, sha) for sha, name in (line.split() for line in raw.splitlines()))
    return refs.get(ref + "^{}", refs.get(ref))


def main():
    tag = read_tag()
    publish = plan(tag, os.environ["GITHUB_REF"], os.environ["GITHUB_SHA"],
                   os.environ["GITHUB_EVENT_NAME"], release_exists, tag_commit)
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"tag={tag}", file=output)
        print(f"publish={str(publish).lower()}", file=output)
    print(f"{tag}: {'ready to publish' if publish else 'already released; preserving existing release'}")


if __name__ == "__main__":
    main()
