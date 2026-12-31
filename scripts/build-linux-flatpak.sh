#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
target=x86_64-unknown-linux-gnu
core=".ci-native/$target/libbrowser_core.so"
if [[ ! -s "$core" ]]; then
  cargo build --locked --manifest-path core/Cargo.toml --release --target "$target"
  core="core/target/$target/release/libbrowser_core.so"
fi
python3 scripts/verify_native_binary.py "$core" "$target"
mkdir -p linux/payload artifacts/linux
cp "$core" linux/payload/
cp linux/mooncell linux/mooncell.py linux/app_updates.py linux/com.mooncell.Mooncell.{desktop,metainfo.xml} linux/payload/
cp windows/NativeBrowser/Assets/Mooncell.png linux/payload/
chmod +x linux/payload/mooncell
flatpak remote-add --user --if-not-exists flathub https://flathub.org/repo/flathub.flatpakrepo
flatpak-builder --user --disable-rofiles-fuse --force-clean --install-deps-from=flathub --repo=linux/repo --install --default-branch=stable linux/build linux/com.mooncell.Mooncell.json
flatpak build-bundle --arch=x86_64 --runtime-repo=https://dl.flathub.org/repo/flathub.flatpakrepo linux/repo artifacts/linux/Mooncell-linux-x64.flatpak com.mooncell.Mooncell stable
test -s artifacts/linux/Mooncell-linux-x64.flatpak
flatpak run --user com.mooncell.Mooncell --self-test
