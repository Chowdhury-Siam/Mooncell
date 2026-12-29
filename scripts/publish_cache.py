"""Integrity manifest for unsigned Windows publish cache (never shipped)."""
import hashlib
import json
from pathlib import Path
import sys


def manifest(root):
    root = Path(root)
    if not root.is_dir():
        raise ValueError(f"Windows publish directory missing: {root}")
    files = {}
    nonempty = set()
    for p in sorted(root.rglob("*")):
        if p.is_file():
            # Windows resolves payload paths case-insensitively. Normalize the
            # manifest consistently on both write and restore, including on
            # case-sensitive hosts used by the regression tests.
            key = p.relative_to(root).as_posix().casefold()
            if key in files:
                raise ValueError(f"Ambiguous case-insensitive Windows path: {key}")
            with p.open("rb") as f:
                files[key] = hashlib.file_digest(f, "sha256").hexdigest()
            if p.stat().st_size:
                nonempty.add(key)
    required = {
        "mooncell.exe", "browser_core.dll", "hostfxr.dll", "coreclr.dll",
        "microsoft.ui.xaml.dll", "mooncell.pri", "resources.pri",
        "vcruntime140.dll", "assets/mooncell.ico",
    }
    missing = required - files.keys()
    empty = (required & files.keys()) - nonempty
    if missing or empty:
        details = []
        if missing:
            details.append("missing: " + ", ".join(sorted(missing)))
        if empty:
            details.append("empty: " + ", ".join(sorted(empty)))
        raise ValueError("Incomplete Windows publish (" + "; ".join(details) + ")")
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
