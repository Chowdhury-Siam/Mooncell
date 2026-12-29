"""Integrity manifest for unsigned Windows publish cache (never shipped)."""
import hashlib
import json
from pathlib import Path
import sys


def manifest(root):
    root = Path(root)
    files = {}
    for p in sorted(root.rglob("*")):
        if p.is_file():
            with p.open("rb") as f:
                files[p.relative_to(root).as_posix()] = hashlib.file_digest(f, "sha256").hexdigest()
    required = {"Mooncell.exe", "browser_core.dll", "Mooncell.pri", "resources.pri", "Microsoft.UI.Xaml.dll"}
    if not required <= files.keys():
        raise ValueError("Incomplete Windows publish")
    return files


def main():
    mode, root, output = sys.argv[1:]
    output = Path(output)
    actual = manifest(root)
    if mode == "write":
        output.write_text(json.dumps(actual, sort_keys=True), encoding="utf-8")
    elif mode == "verify":
        if actual != json.loads(output.read_text(encoding="utf-8")):
            raise ValueError("Cached Windows publish failed integrity verification")
    else:
        raise ValueError(mode)


if __name__ == "__main__":
    main()
