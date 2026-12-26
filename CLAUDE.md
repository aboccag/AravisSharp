# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

AravisSharp is a C# binding for the [Aravis](https://github.com/AravisProject/aravis) industrial camera library. It targets the Aravis 0.8.37 / `libaravis-0.8` ABI and supports USB3 Vision and GigE Vision cameras on Windows, Linux, and macOS.

The `aravis/` directory is a **git submodule** containing the Aravis C source. It is built into native libraries by CI — do not modify it. Fixes go in `patches/aravis/` (see "Aravis patches").

## Build & Test Commands

```bash
# Build the managed library
dotnet build AravisSharp/

# Build the entire solution
dotnet build AravisSharp.slnx

# Run all tests
dotnet test AravisSharp.Tests/

# Run tests with verbose output
dotnet test AravisSharp.Tests/ --logger "console;verbosity=detailed"

# Run a specific test class
dotnet test AravisSharp.Tests/ --filter "FullyQualifiedName~FakeCameraTests"

# Run a single test method
dotnet test AravisSharp.Tests/ --filter "FullyQualifiedName~FakeCameraTests.FakeCamera_ShouldAcquireImageBuffer"

# Pack the NuGet package (requires native runtimes/ to be present for bundling)
dotnet pack AravisSharp/AravisSharp.csproj -c Release -o _packages/
```

The test project targets `net8.0;net10.0`. Set `TestTfmsInParallel=false` is already configured to prevent parallel TFM execution (a known flakiness source on ARM64).

## Prerequisites for Running Tests

Tests require the native Aravis library to be installed. Tests decorated with `[NativeFact]` skip gracefully when `libaravis-0.8` is not available.

```bash
# Linux: install system-wide
sudo apt install libaravis-0.8-0

# Or build the packaged libaravis from the submodule, as CI does (in ubuntu:20.04 when docker
# is available), into AravisSharp/runtimes/linux-<arch>/native/, and run the tests against it
./build-native-linux-local.sh
LD_LIBRARY_PATH=$PWD/AravisSharp/runtimes/linux-x64/native dotnet test AravisSharp.Tests/

# Linux USB3 cameras: set udev permissions
./setup-usb-permissions.sh   # installs aravis/src/aravis.rules; then replug the camera

# Check the runtime requirements: .NET, GLib / zlib / libusb, glibc and GLib floors, udev rules
./check-setup.sh
```

## Architecture

### Layer structure

```
AravisSharp/
├── Native/           ← P/Invoke surface (do not call these from user code)
│   ├── AravisNative.cs     # Hand-crafted DllImport declarations (aravis-0.8 ABI)
│   ├── GLibNative.cs       # GLib/GObject P/Invoke (ref-counting, GError)
│   ├── AravisLibrary.cs    # Cross-platform DLL resolver (registered automatically by a module initializer)
│   └── GErrorStructure.cs  # GError marshalling struct
├── GenICam/          ← GenICam feature access layer
│   ├── NodeMap.cs          # Read/write/browse all camera features
│   ├── GenICamNode.cs      # Individual feature node wrapper (internal; tests reach it through InternalsVisibleTo)
│   └── FeatureDetails.cs   # Feature introspection (type, range, choices, access mode)
├── Camera.cs         ← High-level camera API (most code should use only this)
├── CameraDiscovery.cs ← Device enumeration
├── Stream.cs         ← Video stream management (PushBuffer / PopBuffer)
├── Buffer.cs         ← Image buffer with zero-copy Span<byte> access
├── Device.cs         ← Low-level device; exposes NodeMap
├── Imaging/          ← Image view and managed pixel conversions (no imaging library)
│   ├── ImageView.cs        # ref struct view of one image (Buffer.ReadImage) + ImageViewReader
│   ├── PixelConversion.cs  # ToGray8 / ToRgb24 / ToRgba32, the one Bayer demosaic kernel
│   ├── PixelLayout.cs      # Gray8, Rgb24, Rgba32, Unsupported
│   ├── PixelFormatInfo.cs  # PFNC bits per pixel (internal)
│   ├── PngEncoder.cs       # PNG writer of ImageHelper.SaveToPng: grey/RGB/RGBA 8, ZLibStream (internal)
│   └── Crc32.cs            # CRC-32 of the PNG chunks (internal; System.IO.Hashing is a NuGet package)
└── Utilities/
    ├── ImageHelper.cs      # PNG (PngEncoder), raw, and PGM export, through ReadImage
    └── AcquisitionStats.cs # Real-time FPS and throughput monitoring
```

### Key design rules

**No NuGet dependency**: the package references no NuGet package (`PackageDependencyTests` pins it, #26). Imaging libraries (ImageSharp, OpenCvSharp) appear only as samples in `AravisSharp.Examples`, built on `Buffer.ReadImage` and `PixelConversion`; the application chooses the library, its version and its license.

**GObject ownership**: Aravis objects are GObject reference-counted. `Camera`, `Stream`, and `Buffer` all implement `IDisposable` and call `g_object_unref` on dispose. Never store raw `IntPtr` handles beyond the lifetime of the owning wrapper.

**Native library resolution**: a `[ModuleInitializer]` calls `AravisLibrary.RegisterResolver()` when the assembly loads (calling it again is a no-op). It registers a `NativeLibrary.SetDllImportResolver` that maps logical names (`aravis-0.8`, `gobject-2.0`, `glib-2.0`, `gio-2.0`) to platform-specific filenames, probing the app directory and `runtimes/{rid}/native/` (NuGet layout) first and the system search path last (`AravisLibrary.GetProbeOrder`). Bundled first is deliberate: a system libaravis-0.8 has the same soname, and an older one lacks entry points the binding calls.

**GError pattern**: Every P/Invoke that can fail takes an `out IntPtr error` parameter. The wrappers check for non-zero error pointers, extract the message, and call `g_error_free` before throwing `AravisException`.

**Fake camera**: Aravis ships a software fake camera (`Protocol: "Fake"`). The whole test suite runs against it in CI, no hardware required. Always keep it passing.

**Real hardware is opt-in**: tests reconfigure and stream from the camera they open, and GigE cameras on a shared network may belong to another application. The suite opens only the fake camera unless `ARAVIS_TEST_DEVICE_ID` names a device; route every camera open in tests through `CameraTestHelpers.ResolveTestDeviceId()`, never `new Camera(null)` or "first non-fake camera".

### Versioning scheme

Package versions mirror the native Aravis target: `v0.8.37` targets `libaravis-0.8` ABI at version 0.8.37. Fixes on the same Aravis version, in the binding or in `patches/aravis/`, use a fourth component (`v0.8.37.1`). Controlled by `AravisNativeVersion` and `AravisSharpPatchVersion` properties in [AravisSharp.csproj](AravisSharp/AravisSharp.csproj). The CI pipeline validates that the `aravis/` submodule version matches `AravisNativeVersion` on every build.

### Aravis patches

The shipped Aravis is the submodule plus `patches/aravis/*.patch` (#39). `.github/scripts/prepare-aravis-source.sh` applies them, in name order and without fuzz (git accepts a shift of the lines), to a copy (`_aravis-src/`) that every build compiles; there is no option to skip them.

- **A patch** is in `git format-patch` form. Between `---` and the diff, it states its origin, its license and when to remove it. Never write the number or the URL of an upstream issue or pull request in a commit or an issue here: GitHub would show it there.
- **After a submodule update**, a patch that no longer applies stops the build: read it again, then refresh it or remove it when upstream has the fix. Update the notice in the last patch.
- **Two markers**, set by the last patch: the exported `aravissharp_patch_level` tells which file was built (checked by `verify-native-*.sh` and package-smoke); the value on the GObject type tells which code runs, and lifts the refusal of replaced buffers in `Stream.PushBuffer`. The first is wrong for that when two libaravis are loaded.
- **The code they change** runs in CI only in `.github/usb3-emulator/`: the shipped library must pass, an unpatched one must fail.

### Public API baseline

`dotnet pack` compares the public API with the version of `PackageValidationBaselineVersion` in [AravisSharp.csproj](AravisSharp/AravisSharp.csproj), and fails on a removed or changed public member or a renamed parameter (#33). It does not see behaviour changes, additions, removed finalizers, changed `const` values, default arguments or struct field order.

The baseline must be the package of nuget.org. NuGet reuses a cached 0.8.36 whatever its source, so a private build of the same version in `~/.nuget/packages` gives false results: use an empty cache and nuget.org only, as below.

- **Accepting a break** is the decider's call. Then regenerate `AravisSharp/CompatibilitySuppressions.xml` with `NUGET_PACKAGES=$(mktemp -d) dotnet pack AravisSharp/AravisSharp.csproj -c Release -p:RestoreSources=https://api.nuget.org/v3/index.json -p:ApiCompatGenerateSuppressionFile=true -o _packages/`, check that its diff holds only that break, and describe it as breaking in `CHANGELOG.md`. Never regenerate it just to make CI pass.
- **After a release**, once the version is on nuget.org: make it the baseline and delete the suppression file. Until then `verify-api-baseline.sh` fails the `pack` job. It also fails when an old tag is run again after a later release, and it counts versions unlisted on nuget.org, which its index still holds.

### CI pipeline (`.github/workflows/build-and-publish.yml`)

Jobs, in order:
1. **build-native** — builds the patched Aravis on osx-arm64 and win-x64 using Meson/Ninja; **build-native-linux** does linux-x64 and linux-arm64 in an `ubuntu:20.04` container, because Aravis picks GLib APIs at compile time (a GLib 2.72 build dies on GLib 2.66 with `undefined symbol: g_memdup2`), and links libxml2 in statically (`build-libxml2-static.sh`) because its soname is `.so.2` up to Ubuntu 24.04 and `.so.16` from 26.04. `.github/scripts/collect-native-<os>.sh` derives the payload from the built binary (ldd on MSYS2, a recursive otool walk on macOS; Linux ships `libaravis-0.8.so.0` only), `verify-native-<os>.sh` fails closed if anything is not bundled or system-provided, and `record-native-versions.sh` writes `aravis-native-versions.txt`. Never hardcode dependency lists: that is how v0.8.36 shipped without libxml2 on win-x64 and osx-arm64.
2. **test-dotnet** — installs the patched Aravis system-wide on Ubuntu and runs the whole suite against the fake camera.
   **usb3-emulator** — runs the USB3 stream of the shipped linux-x64 library on an emulated camera, and checks that an unpatched one fails there.
   **build-examples** — builds `AravisSharp.Examples` in Debug (ImageSharp 3.2 fails a Release build without a Six Labors license key), so the imaging samples cannot rot unseen; pack needs it.
3. **pack** — arranges the native artifacts under `AravisSharp/runtimes/{rid}/native/`, checks that every platform was built with the patches of the repository (`verify-aravis-patches.sh`), refuses any bundled file missing from `THIRD-PARTY-NOTICES.md`, then calls `dotnet pack`; `verify-package-dependencies.sh` fails if the `.nuspec` declares any NuGet dependency (the package has none, #26). `dotnet pack` also checks the public API against the published baseline, which `verify-api-baseline.sh` requires to be the latest stable version on nuget.org (see "Public API baseline").
4. **package-smoke** — restores the `.nupkg` on each of the four runners and acquires frames from the fake camera through it (`.github/package-smoke/`), checking libaravis loads from the app's `runtimes/` folder, and `verify-smoke-deps.sh` that AravisSharp is the only package in the app's `deps.json` and `AravisSharp.dll` the only managed assembly it brings. **package-smoke-distros** runs the self-contained app in bare `ubuntu:20.04` (the floor) and `ubuntu:26.04` (newest LTS) images on both Linux architectures.
5. **release-sources** — on release tags, `fetch-release-sources.sh` downloads every source URL that `record-native-versions.sh` resolved at build time (MSYS2 `*.src.tar.zst`; Homebrew archive, formula and patches via `brew info --json=v2`; the static libxml2 tarball) plus a `git archive` of the aravis submodule and the patches, failing if any bundled file lacks one, and `attach-release-sources.sh` attaches them to the tag's GitHub Release (a draft if missing), refusing to replace sources already attached by a build that bundled other versions. Required by publish, since MSYS2 and Homebrew drop old versions.
6. **publish** — pushes to NuGet.org on release tags, only when the `NUGET_PUBLISH` repository variable is `true`. Uses nuget.org Trusted Publishing (`NuGet/login@v1`, OIDC): no API key is stored; `NUGET_USER` is the nuget.org profile name and the policy on nuget.org names this repository and `build-and-publish.yml`. Runs in the `nuget-release` environment (required reviewer), which the nuget.org Trusted Publishing policy must also name.

Windows builds use MSYS2 UCRT64 (MinGW64 until 15.11.2026: MSYS2 dropped its libusb), so the win-x64 DLLs need the Universal C Runtime of Windows 10 and later. macOS builds use Homebrew, `install_name_tool` to rewrite dylib load paths and ad-hoc `codesign`. The scripts run off CI too (the Windows ones in an MSYS2 UCRT64 shell; they read `MINGW_PREFIX`); `build-native-linux-local.sh` runs the Linux job's steps locally.

## Development profile (Profil de développement)

Read by the `dev-fix` module of the AKAtech skill before any work on the code.

- **First step of any framing**: `git fetch origin`, then compare the local branch with
  `origin/main` and check every premise on the fetched code. A branch cut from a local `main`
  that is behind cannot be integrated.
- **Repository type**: library published on NuGet, public GitHub repository. The `tracker`
  module (GitLab) does not apply here.
- **Decider**: alex (repository owner).
- **Language** of commits, docs, issues, pull requests and their comments: English (public
  repository), the workflow's step checklists included.
- **Zones** (commit scopes): `interop`, `camera`, `stream`, `genicam`, `utilities`, `tests`,
  `ci`, `build`, `docs`.
  - **Critical** (complete level by default): `interop`: the P/Invoke declarations of `Native/`,
    ownership and lifetime of native objects (handles, GObject reference counting). A mistake
    there crashes the process of the application that uses the library.
- **Tests**:
  - suite: `dotnet test AravisSharp.Tests/` (net8.0 and net10.0), the whole suite, on the Fake
    camera by default; it is also what CI runs;
  - hardware tests: only when `ARAVIS_TEST_DEVICE_ID` names a device; every camera open in a
    test goes through `CameraTestHelpers` (see "Real hardware is opt-in" above);
  - known pre-existing failures: none on the main branch.
- **ECC language review**: C# with `ecc:csharp-reviewer`; shell, PowerShell and CI YAML with a
  general-purpose Opus agent.
- **Test bench**: no dedicated bench. A physical camera on the workstation serves as test
  hardware, one occupant at a time: two sessions never run the hardware tests at the same time.
- **Tracker**: GitHub issues of `aboccag/AravisSharp`, through the `gh` command; closing
  references: `Closes #NN`.
- **Production environment**: none. The delivery is the NuGet package, published on version
  tags when the repository variable `NUGET_PUBLISH` is `true`.
- **Decider gates** on top of the module: NuGet publication, version tag, any issue or
  contribution to a third party (upstream Aravis).
- **Confirmation before commit, merge or push**: yes for pushing `main` (public repository); no
  for local commits and merges.
- **Commit trailer**: none.
- **Project-specific prohibitions**:
  - never modify `aravis/` (submodule);
  - no native binaries or capture images in git.
- **Ops procedures**: none.
