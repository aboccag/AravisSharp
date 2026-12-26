# AravisSharp — Cross-Platform .NET Bindings for Aravis

[![NuGet](https://img.shields.io/nuget/v/AravisSharp.svg)](https://www.nuget.org/packages/AravisSharp)

**AravisSharp** is a C# binding for the [Aravis](https://github.com/AravisProject/aravis) industrial camera library, targeting the stable **Aravis 0.8.37 / libaravis-0.8** ABI and supporting **USB3 Vision** and **GigE Vision** cameras on Windows, Linux, and macOS.

> Think of it as an open-source alternative to vendor SDKs like Basler Pylon — one library, any GenICam camera.

## Platform Support

| Platform | Runtime ID | Status |
|----------|-----------|--------|
| **Linux x64** | `linux-x64` | ✅ Bundled, tested with hardware |
| **Linux ARM64** | `linux-arm64` | ✅ Bundled, CI smoke-tested |
| **Windows x64** | `win-x64` | ✅ Bundled, tested with hardware |
| **macOS ARM64** | `osx-arm64` | ✅ Bundled, CI smoke-tested |
| **macOS x64** | `osx-x64` | ⚠️ Not built — use a Homebrew Aravis |

On every bundled runtime, CI restores the packed `.nupkg` and acquires frames from the Aravis fake camera through it; on Linux it also runs the whole test suite against the fake camera and the Aravis GigE Vision simulator.

### Tested cameras

The test suite (`AravisSharp.Tests`, pointed at a camera with `ARAVIS_TEST_DEVICE_ID`) has been run against:

| Camera | Interface | Platform | Result |
|--------|-----------|----------|--------|
| Basler acA1920-40gm | GigE Vision | Windows 11 x64 | All tests pass (0.8.36) |
| Opto Engineering ITA24-GM-10C | GigE Vision | Windows 11 x64 | All tests pass (0.8.36) |
| Basler acA2040-90um | USB3 Vision, WinUSB driver | Windows 11 x64 | All tests pass (0.8.36) |
| Cognex CIC-300 | GigE Vision (PoE) | Linux x64 | All tests pass (0.8.36) |
| Basler acA2040-90uc | USB3 Vision | Linux x64 | All tests pass (0.8.37) |
| Basler acA720-520um | USB3 Vision | Linux x64, Windows x64 | Used during development |

Any GenICam-compliant GigE Vision or USB3 Vision camera that Aravis supports should work; reports for other models are welcome.

## Quick Start

### 1. Install Dependencies

<details>
<summary><strong>🐧 Linux (Ubuntu / Debian)</strong></summary>

**Option A — System package** (easiest for development):
```bash
sudo apt update
sudo apt install -y libaravis-0.8-0
```

**Option B — NuGet package** (bundles Aravis itself):
```bash
dotnet add package AravisSharp
sudo apt install -y libglib2.0-0 libusb-1.0-0   # usually already present
```

**Option C — Build the packaged Aravis 0.8.37 from the submodule** (the CI steps, in an `ubuntu:20.04` container when docker is available):
```bash
./build-native-linux-local.sh   # into AravisSharp/runtimes/linux-<arch>/native/, which dotnet pack bundles
# A project reference does not copy it to the output: point the loader at it
LD_LIBRARY_PATH=$PWD/AravisSharp/runtimes/linux-x64/native dotnet run --project <your app>
```

**Check the runtime requirements** (.NET, the libraries below, glibc / GLib floors, udev rules):
```bash
./check-setup.sh
```

The NuGet package's `libaravis-0.8.so.0` has libxml2 linked in and needs glibc 2.31 and GLib 2.64 or later (Ubuntu 20.04, Debian 11 and newer). It loads these distribution libraries, usually pre-installed on desktop Ubuntu:

| Library | Package (apt) |
|---------|---------------|
| `libglib-2.0.so.0`, `libgobject-2.0.so.0`, `libgio-2.0.so.0` | `libglib2.0-0` (`libglib2.0-0t64` from Ubuntu 24.04) |
| `libusb-1.0.so.0` | `libusb-1.0-0` (libaravis depends on it, so GigE cameras need it too) |
| `libz.so.1` | `zlib1g` |

A system-wide `libaravis-0.8-0` pulls in its own dependencies, libxml2 included.

**USB3 Vision cameras — udev permissions:**
```bash
./setup-usb-permissions.sh
# Installs the udev rules shipped with Aravis; then unplug and replug the camera
```

</details>

<details>
<summary><strong>🪟 Windows</strong></summary>

```powershell
dotnet add package AravisSharp
```

The NuGet package bundles **all** required native DLLs (`libaravis-0.8-0.dll`, GLib, GObject, libxml2, libusb, zlib, …) — no system-wide install necessary.

**USB3 Vision cameras require the WinUSB driver** (one-time setup via [Zadig](https://zadig.akeo.ie/)), with or without a vendor SDK installed. A USB camera switched to WinUSB is no longer visible to the vendor SDK (pylon, …); other cameras are not affected. GigE cameras work without driver changes and alongside vendor SDKs. See [WINDOWS_SETUP.md](https://github.com/aboccag/AravisSharp/blob/main/docs/WINDOWS_SETUP.md#using-aravissharp-alongside-a-vendor-sdk-pylon-spinnaker-) for step-by-step instructions and what can coexist.

</details>

<details>
<summary><strong>🍎 macOS</strong></summary>

On Apple Silicon the NuGet package bundles Aravis and every non-system dylib it needs:

```bash
dotnet add package AravisSharp
```

Intel Macs are not covered by the package (`osx-x64` is not built); install Aravis with Homebrew instead:

```bash
brew install aravis
```

</details>

### 2. Build & Run the Examples

`AravisSharp` is a library; the interactive demo menu is the [`AravisSharp.Examples`](https://github.com/aboccag/AravisSharp/tree/main/AravisSharp.Examples) project. From a clone of the repository:

```bash
dotnet run --project AravisSharp.Examples -f net10.0
```

The examples never pick a camera on their own: they list the cameras and ask which one to open, since on a shared network the first camera Aravis finds may belong to another application. To skip the prompt, name the device ID with `--device`, or set `ARAVIS_EXAMPLE_DEVICE_ID`:

```bash
dotnet run --project AravisSharp.Examples -f net10.0 -- --device "<device id>"
```

## Example Code

```csharp
using AravisSharp;
using AravisSharp.Native;

// Optional: the native library resolver registers itself when AravisSharp loads
AravisLibrary.RegisterResolver();

// Discover cameras
CameraDiscovery.UpdateDeviceList();
var cameras = CameraDiscovery.DiscoverCameras();
foreach (var cam in cameras)
    Console.WriteLine(cam);

// Open the first camera Aravis finds; on a shared network, pass a DeviceId from
// the list instead, as another application's camera may enumerate first
using var camera = new Camera();

// Read device info
Console.WriteLine(camera.GetVendorName());
Console.WriteLine(camera.GetModelName());

// Configure
camera.SetExposureTime(10000);   // 10 ms
camera.SetGain(5.0);
camera.SetRegion(0, 0, 640, 480);

// Access GenICam features via the NodeMap
using var device = camera.GetDevice();
var nodeMap = device.NodeMap;
nodeMap.SetStringFeature("PixelFormat", "Mono8");
long width = nodeMap.GetIntegerFeature("Width");

// Acquire a single frame: starts and stops acquisition itself (timeout in µs)
using var buffer = camera.AcquireSingleFrame(5_000_000);
if (buffer.Status == ArvBufferStatus.Success)
{
    var data = buffer.GetDataSpan();   // zero-copy
    Console.WriteLine($"Frame {buffer.FrameId}: {buffer.Width}x{buffer.Height}, {data.Length} bytes");
}
```

### Imaging libraries

AravisSharp has no NuGet dependency. `ImageHelper` writes PNG (with the binding's own encoder), PGM and raw files; for anything else, `Buffer.ReadImage` hands out a view of the frame and `PixelConversion` packs it into 8-bit grey, RGB or RGBA pixels that any imaging library loads. The application references that library itself, so the library, its version, its license and its native runtime packages are the application's choice. Two samples in [`AravisSharp.Examples/Examples`](https://github.com/aboccag/AravisSharp/tree/main/AravisSharp.Examples/Examples) show it, menu entries 15 and 16:

- [`ImageSharpJpegExample.cs`](https://github.com/aboccag/AravisSharp/blob/main/AravisSharp.Examples/Examples/ImageSharpJpegExample.cs): JPEG export with [SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) (Six Labors Split License). Its `SaveToJpeg` replaces `ImageHelper.SaveToJpeg`, removed in 0.8.37. ImageSharp 3.2 and later check for a Six Labors license key at build time: without one, a Debug build warns and a Release build fails.
- [`OpenCvSharpMatExample.cs`](https://github.com/aboccag/AravisSharp/blob/main/AravisSharp.Examples/Examples/OpenCvSharpMatExample.cs): a frame copied into an OpenCV `Mat` (B, G, R order) with [OpenCvSharp](https://github.com/shimat/opencvsharp) (Apache-2.0). The application adds the runtime package of its platform (`OpenCvSharp4.runtime.win`, `OpenCvSharp4.official.runtime.linux-x64`, ...).

```csharp
using AravisSharp.Imaging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

// Copy the frame into an ImageSharp image while the buffer is held, then encode the copy
using var buffer = camera.AcquireSingleFrame();
using Image image = buffer.ReadImage(view =>
{
    if (PixelConversion.GetDisplayLayout(view.PixelFormat) == PixelLayout.Gray8)
    {
        var grey = new byte[view.Width * view.Height];
        PixelConversion.ToGray8(view, grey);
        return (Image)Image.LoadPixelData<L8>(grey, view.Width, view.Height);
    }
    var rgb = new byte[view.Width * view.Height * 3];
    PixelConversion.ToRgb24(view, rgb);   // Bayer 8 demosaiced, BGR swapped, alpha dropped
    return Image.LoadPixelData<Rgb24>(rgb, view.Width, view.Height);
});
image.SaveAsJpeg("frame.jpg");
```

## Architecture

```
AravisSharp/
├── Native/
│   ├── AravisNative.cs        # Audited hand-written P/Invoke bindings (aravis-0.8)
│   ├── GLibNative.cs          # GLib / GObject P/Invoke (gobject-2.0, glib-2.0)
│   ├── AravisLibrary.cs       # Cross-platform DllImportResolver
│   └── GErrorStructure.cs     # GError marshalling
├── GenICam/
│   ├── NodeMap.cs             # GenICam feature access (read/write/browse)
│   ├── GenICamNode.cs         # Individual node wrapper (internal)
│   ├── FeatureDetails.cs      # Feature introspection (type, range, choices)
│   └── FeatureAccessMode.cs   # RO / RW / WO / NA enums
├── Camera.cs                  # High-level camera wrapper
├── CameraDiscovery.cs         # Device enumeration
├── Stream.cs                  # Video stream management
├── Buffer.cs                  # Image buffer (zero-copy via Span<byte>)
├── Device.cs                  # Low-level GenICam device access
├── AravisException.cs         # Aravis-specific exceptions
├── Utilities/
│   ├── ImageHelper.cs         # PNG (own encoder), PGM and raw export
│   └── AcquisitionStats.cs    # Real-time FPS & throughput monitor
AravisSharp.Examples/          # Interactive demo menu (Program.cs + Examples/), imaging library samples
AravisSharp.Tests/             # xUnit suite, runs against the Aravis fake camera
```

### Native Library Resolution

AravisSharp uses a `NativeLibrary.SetDllImportResolver` to map logical library names to platform-specific files at runtime:

| Logical Name | Windows | Linux | macOS |
|-------------|---------|-------|-------|
| `aravis-0.8` | `libaravis-0.8-0.dll` | `libaravis-0.8.so.0` | `libaravis-0.8.0.dylib` |
| `gobject-2.0` | `libgobject-2.0-0.dll` | `libgobject-2.0.so.0` | `libgobject-2.0.0.dylib` |
| `glib-2.0` | `libglib-2.0-0.dll` | `libglib-2.0.so.0` | `libglib-2.0.0.dylib` |
| `gio-2.0` | `libgio-2.0-0.dll` | `libgio-2.0.so.0` | `libgio-2.0.0.dylib` |

The resolver tries the copies shipped with the application first — its directory, then `runtimes/{rid}/native/` (NuGet layout) — and falls back to the system search path, so a system-wide Aravis never silently replaces the bundled one.

The bundled Aravis 0.8.37 carries fixes for its USB3 Vision stream that the upstream release does not have ([`patches/aravis/`](https://github.com/aboccag/AravisSharp/tree/main/patches/aravis)). With another Aravis, `Stream.PushBuffer` refuses on a USB3 camera a new buffer that this Aravis would fill in the memory of a freed one.

## NuGet Packages

A single `AravisSharp` package carries the managed library and the native runtimes under `runtimes/{rid}/native/`:

| RID | Bundled | Expected from the system |
|-----|---------|--------------------------|
| `win-x64` | `libaravis-0.8-0.dll` + all transitive DLLs (GLib, libxml2, libusb, …) | — |
| `osx-arm64` | `libaravis-0.8.0.dylib` + all non-system dylibs | — |
| `linux-x64`, `linux-arm64` | `libaravis-0.8.so.0`, with libxml2 linked in | GLib, libusb, zlib (distribution packages) |

On **Linux**, only `libaravis` is bundled: a second GLib next to the system one (loaded by GStreamer or GTK, for example) would put two GObject type systems in one process. libxml2 is linked into it, with its symbols hidden, because distributions disagree on its soname (`libxml2.so.2` up to Ubuntu 24.04, `libxml2.so.16` from 26.04). The Linux build needs glibc 2.29 and GLib 2.64 or later: Ubuntu 20.04, Debian 11, JetPack 5 and newer; CI runs it on Ubuntu 20.04, 22.04 and 26.04.

The bundled libraries keep their own licenses: see [THIRD-PARTY-NOTICES.md](https://github.com/aboccag/AravisSharp/blob/main/THIRD-PARTY-NOTICES.md). Each `runtimes/{rid}/native/aravis-native-versions.txt` records the exact versions shipped.

### Versioning

AravisSharp package versions intentionally start with the target native Aravis release. A package or tag named `v0.8.37` targets Aravis `0.8.37` / `libaravis-0.8`; same-native fixes use a fourth component such as `v0.8.37.1`.

Use `v0.8.37.N` for managed binding fixes, bundled dependency updates, or patches of the bundled Aravis (`patches/aravis/`) that keep the public Aravis target at `0.8.37`. If a security issue affects every supported native line, release one patched package per supported line, for example `v0.8.37.1` and `v0.8.36.1`, so consumers can update without changing native ABI expectations. When the upstream Aravis version changes, start a new line such as `v0.8.38`.

## Features

- **Camera discovery** — enumerate USB3 Vision and GigE Vision devices
- **High-level API** — `Camera`, `Stream`, `Buffer` with `IDisposable` and proper GObject ref-counting
- **GenICam feature browser** — introspect features with type, access mode, range, and enumeration choices
- **Audited native surface** — high-value 0.8.37 calls are hand checked; broad GIR generation is kept out of the public API until regenerated safely
- **Hand-crafted bindings** — curated, documented, with correct error handling
- **Zero-copy image access** — `ReadOnlySpan<byte>` via `buffer.GetDataSpan()`
- **Image export** — PNG with the binding's own encoder, raw / PGM via `ImageHelper`; JPEG and OpenCV `Mat` as samples, with no NuGet dependency in the package
- **Performance monitoring** — `AcquisitionStats` for real-time FPS and throughput
- **Cross-platform** — single codebase, platform-specific loading at runtime

## Documentation

| Guide | Description |
|-------|-------------|
| [QUICKSTART.md](https://github.com/aboccag/AravisSharp/blob/main/docs/QUICKSTART.md) | Install, connect, capture — quick reference |
| [WINDOWS_SETUP.md](https://github.com/aboccag/AravisSharp/blob/main/docs/WINDOWS_SETUP.md) | Windows installation + WinUSB driver setup |
| [CROSS_PLATFORM_GUIDE.md](https://github.com/aboccag/AravisSharp/blob/main/docs/CROSS_PLATFORM_GUIDE.md) | NuGet packaging, Docker, distribution strategies |
| [FEATURE_BROWSER_GUIDE.md](https://github.com/aboccag/AravisSharp/blob/main/docs/FEATURE_BROWSER_GUIDE.md) | GenICam feature introspection & interactive browser |
| [PROJECT_SUMMARY.md](https://github.com/aboccag/AravisSharp/blob/main/docs/PROJECT_SUMMARY.md) | Project architecture and status |
| [CHANGELOG.md](https://github.com/aboccag/AravisSharp/blob/main/CHANGELOG.md) | Changes by version |

## Build Requirements

| Requirement | Version |
|-------------|---------|
| .NET SDK | **10.0** |
| Aravis | **0.8.37 target** (`libaravis-0.8`; compatible with the 0.8 ABI) |

## License

AravisSharp is licensed under the [Mozilla Public License 2.0](https://github.com/aboccag/AravisSharp/blob/main/LICENSE): you can use it in proprietary applications, and changes to AravisSharp's own files must be published under the MPL-2.0.

The native libraries bundled in the package keep their own licenses. Aravis is licensed under [LGPL-2.1-or-later](https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html), which permits use in proprietary applications as long as the LGPL library can be replaced by the end user; the package ships it, with a few fixes, as separate files under `runtimes/`. See [THIRD-PARTY-NOTICES.md](https://github.com/aboccag/AravisSharp/blob/main/THIRD-PARTY-NOTICES.md).
