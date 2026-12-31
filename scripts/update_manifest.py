"""Create release metadata from the exact final, signed assets."""
import hashlib
import json
from pathlib import Path
import sys
from release_plan import read_tag

NAME = "Mooncell-update.json"
REPO = "Chowdhury-Siam/Mooncell"

def manifest(root, tag, notes=""):
    version = tag.removeprefix("v")
    names = ("Mooncell-Android-arm64-release.apk",
             f"Mooncell-{version}-Windows-x64-Setup.exe",
             "Mooncell-linux-x64.flatpak")
    assets = []
    for name in names:
        path = root / name
        if not path.is_file() or path.stat().st_size == 0:
            raise ValueError(f"Missing release installer: {name}")
        with path.open("rb") as file:
            digest = hashlib.file_digest(file, "sha256").hexdigest()
        assets.append(dict(name=name, size=path.stat().st_size, digest="sha256:"+digest,
                           state="uploaded", browser_download_url=f"https://github.com/{REPO}/releases/download/{tag}/{name}"))
    return dict(tag_name=tag, draft=False, prerelease=False, body=notes[:12000], assets=assets)

def main():
    root = Path(sys.argv[1])
    tag = read_tag()
    readme = Path(__file__).resolve().parents[1] / "README.md"
    text = readme.read_text()
    section = text.partition("\n## "+tag+" —")[2].partition("\n## ")[0].strip()
    (root / NAME).write_text(json.dumps(manifest(root, tag, section), ensure_ascii=False, indent=2)+"\n", encoding="utf-8")

if __name__ == "__main__":
    main()
