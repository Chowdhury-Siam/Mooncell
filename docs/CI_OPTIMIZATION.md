# CI build caching and benchmarks (v0.8.24, CI only)

No application code, version, package identity, signing configuration, runtime
dependencies, database schema or browser behavior changed.

## What gets reused

| Layer | Cache / reuse policy |
| --- | --- |
| Android SDK | Only cache pinned platform 37.2, build-tools 36.0.0 and NDK 28.2.13676358 when the hosted image lacks them; skip package installation when present. |
| cargo-ndk | Reuse the locked 3.5.4 executable, keyed by host OS, architecture and Rust toolchain; shared by ARM64 and emulator builds. |
| Rust | Swatinem/rust-cache caches locked Cargo dependencies and compatible compilation artifacts; sccache uses GitHub's cache for supported Rust and cc-rs C/C++ invocations. Rust incremental mode is off for sccache compatibility. |
| Exact native libraries | Unsigned DLL/ELF cache per target, toolchain, source and Cargo inputs. Windows includes runner image revision; Android includes NDK/API. Shared Windows library between main build and native smoke workflow. ELF/PE architecture, minimum size and SHA-256 are checked before use. |
| Android Gradle | Official setup-gradle caches dependencies, transforms, local task build-cache entries (including cacheable Kotlin compilation) and Gradle distributions. Parallel execution and Kotlin incremental compilation enabled; daemon reused within the job. No wholesale app/build or project .gradle cache. |
| Windows | NuGet package cache keyed by SDK, runner image and project/dependency manifests; exact unsigned publish cache keyed by source, shared JS asset, native DLL, toolchain and workflow. Case-insensitive Windows file manifest verified on restore. Cache manifest creation failures skip the optional cache save without blocking packaging; all required payload and installed-startup checks remain mandatory. No cross-source MSBuild obj/bin reuse (avoids stale XAML/PRI). |
| Artifact transfers | No extra compression for already compressed APKs/installers; level 1 for Windows directory and release ZIP. Release job downloads only the signed Android, installer and portable Windows artifacts. |

The shared native action does not compile the identical Windows release library
twice for build and smoke jobs. Host test, Android ARM64, Android emulator x64
and Windows MSVC binaries are distinct and cannot be interchanged. The exact
cache is only written on the default branch. A corrupted exact cache is
ignored and the output rebuilt, but GitHub caches are immutable; delete the
bad entry in Actions → Caches to prevent future repeated fallback.

## Build selection

Core Rust, Python, Node and .NET helper tests always run. A fast conservative
Git diff job selects application jobs on non-default branch pushes and PRs:
Android-only changes need Android; Windows-only changes need Windows; a shared
asset, Rust, workflow, script or unknown path triggers both. Documentation-only
and sync-worker-only changes skip application packaging on those refs.
New branches, missing history and renames across platforms are handled
conservatively.

**Default branch, main, version tags and manual runs always generate both
platforms' artifacts.** Exact caches can skip compilation but never skip
installer creation, signature verification, installed startup checks or
release validation. Main/tag publication still requires all three build jobs,
uses the existing release planner and never overwrites published assets.
Native smoke tests remain separately dispatchable.

## Signing and configuration cache

No private signing key, password, signed release APK or Authenticode-signed
Windows payload is deliberately saved in a cache. Signed Android release
assembly runs with configuration and build caches disabled; it still benefits
from cached dependencies and the already-running Gradle daemon. Windows
unsigned payload is cached before optional Authenticode signing; the original
installer and startup checks run on every selected Windows job.

Debug Gradle builds enable configuration caching. For persistent encrypted
configuration-cache entries, optionally add a repository Actions secret named
`GRADLE_ENCRYPTION_KEY` generated once with `openssl rand -base64 16`. Without
the secret, standard Gradle dependencies and task output caching still work;
the configuration cache is not persisted across runs. A diagnosed
configuration-cache incompatibility falls back to a build without it, while
ordinary compile/lint failures remain failures.

## Measure cold and warm CI (no additional local tools required)

1. Push this source to main. The ordinary push run populates caches.
2. On the same commit, use Actions → Build Mooncell → Run workflow,
   select `cache_mode: cold`. This run bypasses persistent cache restore/save
   and sccache; it does not remove existing caches or the preinstalled runner
   toolchains. Keep the run ID from its URL.
3. Run the workflow again on the **same commit**, choose `normal`, and
   enter the cold run ID in `cold_run_id`. If caches have not yet been seeded,
   run normal once before the measured normal run.
4. After all build jobs pass, open the optional benchmark job summary. It
   compares actual core/Android/Windows job and matching step wall durations
   in seconds and reports percentage improvements. Skipped steps are excluded
   from step-level comparisons. Job durations include setup, cache transfers
   and post steps, but not queue time. Both runs' signing setup must be the same.

Alternatively use `python scripts/compare_ci.py COLD_ID WARM_ID` in a clone with
authenticated GitHub CLI, or pass two JSON files exported with
`gh run view ID --json headSha,conclusion,jobs`.

Real performance depends on cache availability, repository cache quota, hosted
image rotation, source changes and network speed. Cold/warm durations have not
been measured in the local editing environment. Cache hits are not promised on
every commit. If cache transfer time exceeds the saved build time, inspect
Actions → Caches and the per-job durations. Existing GitHub Actions storage and
cache quota apply; no external paid cache service is configured.
