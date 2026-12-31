"""Conservative platform selection; release-capable refs always build everything."""
import json
import os
import subprocess
from pathlib import Path


def select(paths, full=False):
    if full or paths is None:
        return True, True, True
    android = windows = linux = False
    for path in paths:
        if path.startswith(("docs/", "sync-worker/")) or path == "README.md":
            continue
        if path.startswith("android/"):
            android = True
            # Windows publishes this shared JavaScript asset.
            if path == "android/app/src/main/assets/blocker/element-picker.js":
                windows = True
            elif path == "android/app/src/main/assets/blocker/hosts.json":
                windows = linux = True
        elif path.startswith("windows/"):
            windows = True
            if path == "windows/NativeBrowser/Assets/Mooncell.png":linux = True
        elif path.startswith("linux/"):
            linux = True
        elif path == "tests/android_profile_switch.py":
            android = True
        elif path.startswith("tests/WindowsFilters/"):
            windows = True
        else:
            # Core, CI, scripts, or an unknown path may affect either build.
            return True, True, True
    return android, windows, linux


def changed_paths(event, data, head):
    if event == "pull_request":
        base = data["pull_request"]["base"]["sha"]
    elif event == "push":
        base = data.get("before")
    else:
        return None
    if not base or set(base) == {"0"}:
        return None
    try:
        # Disable rename detection so moves across platforms count both paths.
        raw = subprocess.check_output(["git", "diff", "--name-only", "--no-renames", "-z", base, head])
        return [os.fsdecode(p) for p in raw.split(b"\0") if p]
    except subprocess.CalledProcessError:
        return None


def main():
    event = os.environ["GITHUB_EVENT_NAME"]
    ref = os.environ["GITHUB_REF"]
    data = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    default = data.get("repository", {}).get("default_branch", "main")
    full = (event == "workflow_dispatch" or ref in ("refs/heads/main", f"refs/heads/{default}")
            or ref.startswith("refs/tags/"))
    android, windows, linux = select(None if full else changed_paths(event, data, os.environ["GITHUB_SHA"]), full)
    with open(os.environ["GITHUB_OUTPUT"], "a") as out:
        for key, value in (("android", android), ("windows", windows), ("linux", linux)):
            print(f"{key}={str(value).lower()}", file=out)
    print(f"Core tests: always; Android: {android}; Windows: {windows}; Linux: {linux}; complete build: {full}")


if __name__ == "__main__":
    main()
