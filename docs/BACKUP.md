# Mooncell v0.8.21 backup and restore

Profile display order is included in complete workspace backups. Existing profiles retain their order on merge; imported profiles are appended in backed-up order.

The new `.mcb` file is an authenticated encrypted snapshot, not a copy of the browser engine's user-data directories. Choose **Settings → Backup & Restore → Complete browser backup**, enter a password of at least eight characters and select data. Store the password separately; it cannot be recovered. The legacy single-profile `.nbb` workflow remains available.

## Portable sections

| Data | Android | Windows |
|---|---|---|
| Profile names and individual settings | Yes | Yes |
| Open regular tab URLs, titles, pinned state, groups, ordering and active selection | Yes | Yes |
| Bookmarks, history (timestamps), start-page shortcuts, filters and subscriptions | Yes | Yes |
| Download history, optional completed files | Yes | Yes |
| Mooncell's existing encrypted login vault entries | Yes, re-encrypted under destination Keystore | Not compatible |
| App-specific remembered autoplay choices | Yes | Not compatible |
| WebView2 cookie records | Not compatible | Supported attributes via profile CookieManager |
| Android System WebView cookies | No safe complete enumeration/export | Not compatible |
| Engine database storage (IndexedDB, localStorage, service workers, cache), OS autofill, engine password stores, device-bound credentials, engine permission grants | Not exported | Not exported |

There is no automatic cross-device sync. No private tabs or private engine profiles are exported. Private browsing and active downloads must be closed/finished before transfer. History and website account state are separate: even valid restored cookies may not reauthenticate after server-side invalidation, expiry, partitioning or device binding. Non-cookie authentication cannot be promised. Session cookies retain their session semantics. Engine storage, cookies in Android System WebView and passwords held by an OS autofill provider cannot be fully exported through the current engines. Existing supported application preferences are saved; internal engine directory identities are not portable.

## Validation, scope and rollback

The password-protected envelope uses AES-256-GCM with a random salt and nonce, PBKDF2-HMAC-SHA256 (600,000 rounds), and authenticated format identifier. Import validates authentication, row shapes, relational integrity and selected file references before confirmation. Import creates new profile IDs, remaps tabs and active selection, never merges source cookies into an existing profile. Existing names receive a unique `(restored N)` suffix on collision. The optional empty-factory replacement removes only a pristine default database profile; do not enable it if that profile has valuable engine-only site data.

Database writes are transactional. Optional completed files are stored with generated safe names in the destination's downloads directory; newly created files are cleaned up on transaction failure. Native vault/cookie restoration happens only after the DB commit and is reported separately if the receiving OS/engine rejects records; this supplemental portion is not a distributed atomic transaction. Restore does not export temporary partial download files or saved range validators. The encrypted download-history backup can contain original and redirected HTTP(S) links, which may include expiring signed tokens; treat these backups as sensitive. Older backups without link details remain restorable. Missing completed files retain history with a clear unavailable status.

For bounded memory use, the encoded envelope is limited to 64 MiB, plaintext to 32 MiB, and embedded completed download files to 12 MiB in total. Oversized backups fail explicitly, allowing the user to omit files or select fewer sections. No plaintext backup file is written.

## Verification

Run `cargo test --manifest-path core/Cargo.toml` and the **Native runtime smoke tests** workflow. Core tests check multi-profile mapping, tab order and ownership, selection, history, selective export, isolated file restoration, factory replacement across reopen, password validation, and transactional rollback. Android CI includes FFI export/preview/restore. Windows smoke includes a synthetic isolated cookie transfer. A physical device/runtime is still needed for actual website login persistence, animation quality, RAM/battery measurements and force-stop behavior after a restore.


The device-local app-lock credential is deliberately excluded from portable backups; restoring browser data cannot disable or overwrite the lock on the destination. Set up a new app lock after a fresh installation.
