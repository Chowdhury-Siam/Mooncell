# Mooncell for Linux (x86_64)

Install the release asset:
```sh
flatpak install --user ./Mooncell-linux-x64.flatpak
flatpak run com.mooncell.Mooncell
```

The first install needs internet access to install the GNOME 49 runtime from
Flathub. The bundle includes Mooncell and its Rust core, not the runtime.
Subsequent releases can be installed over the existing Flatpak; do not uninstall
with `--delete-data` if retaining profiles and tabs.

Build on Linux x86_64 with Rust, Python 3, flatpak and flatpak-builder:
```sh
bash scripts/build-linux-flatpak.sh
```

CI builds the Rust library with the Linux x64 target, validates it, packages
it with the GTK/WebKitGTK frontend, runs a Rust database smoke check in the
sandbox and launches the installed app under Xvfb. The release job includes
the bundle without modifying existing published releases.

## Platform support

This is the first native Linux frontend, not a Windows binary embedded in
Flatpak. It provides browsing, isolated persistent per-profile WebKit sessions,
ephemeral private sessions, global tabs, tab restoration, profile creation and
renaming, bookmarks and history, search engines, tab metadata, HTTPS/JavaScript
settings, native downloads, and encrypted portable core backup/restore.
The Flatpak sandbox allows networking, display/audio, GPU rendering and the
Downloads directory. Other filesystem locations use file chooser portals.

Linux is not yet feature-equivalent to the established Android/Windows
frontends. Advanced content filtering, extension imports, app-lock UI,
fine-grained customization, download segmentation/resume, preview cards,
remote backups, and advanced gesture/drag reorder UI are not included in this
initial Linux frontend. Existing settings imported via backup remain stored in
the Rust core even where the Linux UI does not expose them. WebKitGTK website
storage and session cookies are engine-specific, not exported in the portable
backup; expiring or device-bound login sessions cannot be guaranteed. Settings → App updates checks and downloads the verified bundle. Open it in
the host software manager or use the Flatpak install command above. Flatpak
does not automatically update an isolated bundle without a repository remote.
