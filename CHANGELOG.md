# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).
Package versions mirror the native Aravis version they target (`0.8.36` targets
`libaravis-0.8` at 0.8.36; managed-only fixes use a fourth component such as
`0.8.36.1`), so this project does not follow plain Semantic Versioning. See the
*Versioning* section of the README.

## [Unreleased]

### Added
- `ImageHelper.DemosaicBayer8`, and PNG export of `BayerRG8`, `BayerGR8`,
  `BayerGB8` and `BayerBG8` buffers (bilinear demosaicing, a diagnostics path) (#6).
- XML documentation file shipped in the package (#9).
- Symbol package (`.snupkg`) and Source Link metadata.
- Third-party notices, license texts and `aravis-native-versions.txt` in every
  `runtimes/{rid}/native/` folder; the corresponding sources are attached to each release.
- `CHANGELOG.md` and `.editorconfig`; the guides moved to `docs/` (#9).
- `AravisException.Domain` and `AravisException.Code`: the domain (the string of its
  GQuark, such as `arv-device-error-quark`) and code of the native `GError`; both are
  `null` on an exception that does not come from a `GError` (#10).
- `Stream.IsGigEVision`: true on a GigE Vision stream, the one on which the GigE members of
  `Stream` can be used (#10).
- `Stream.GetSocketBufferSizeLimit()`: the largest GigE socket receive buffer the system
  grants, `net.core.rmem_max` on Linux and `null` on Windows and macOS. A size requested
  with `SetSocketBufferSize` or `ConfigureGigEDefaults` above it is reduced to it without
  an error (#17).
- `Buffer.ReadImage` and the namespace `AravisSharp.Imaging`: a public view of a buffer's
  image (`ImageView`: width, height, stride, row length, pixel format, bytes per pixel, the
  rows), valid inside a callback that holds the buffer, and managed conversions to packed
  8-bit pixels (`PixelConversion.ToGray8`, `ToRgb24`, `ToRgba32`, `GetDisplayLayout`,
  `PixelLayout`), with no ImageSharp type. Pixel formats of less than a whole byte per pixel
  (Mono12Packed, Mono10p...) throw `NotSupportedException` (#24).

### Changed
- The Aravis bundled with the application is loaded before a system one.
- `ImageHelper.SaveToPng` and `SaveToPgm` refuse, with `NotSupportedException`,
  a buffer whose payload type is an image one (Image, Multipart...) but whose part 0 is not
  a 2D image (a JPEG part, for example); they used to export its bytes as pixels (#24).
- `ImageHelper.SaveToPgm` creates its file only once the buffer's image has been checked: a
  refused buffer (short, not an image) leaves no file, where it used to leave an empty or
  header-only one (#24).
- `ImageHelper.SaveToPng` writes its PNG with an encoder of the binding (`ZLibStream` from
  the framework, CRC-32 in the binding), no longer with ImageSharp. Accepted formats, colour
  types (greyscale, RGB, RGB with alpha for RGBA8 and BGRA8), pixels and exceptions are
  unchanged; the file has no ancillary chunk (ImageSharp wrote `pHYs`) and every row uses
  filter type None, so a greyscale file can be larger than before (#25).
- `Buffer.ReadImage` and the PGM and PNG exports need libaravis 0.8.25 or later
  (`arv_buffer_get_image_data`; `arv_buffer_get_n_parts` and
  `arv_buffer_get_part_data_type` date from 0.8.23). The package bundles 0.8.36; an
  application on an older system Aravis gets `EntryPointNotFoundException` there (#24).
- Linux natives are built on Ubuntu 20.04 with libxml2 linked in statically; only
  `libaravis-0.8.so.0` ships, GLib and libusb come from the distribution.
- win-x64 natives are built with MSYS2 UCRT64 and need the Universal C Runtime (Windows 10
  and later) (#16).
- The binding is licensed under MPL-2.0; packages are published through nuget.org
  Trusted Publishing.
- Tests open real hardware only when `ARAVIS_TEST_DEVICE_ID` names a device; CI runs the
  whole suite on the Fake camera and smoke-tests the packed NuGet on every platform.
- CI fails when the packed `.nuspec` declares a NuGet dependency, or when the package-smoke
  app gets any package other than AravisSharp through it; it builds `AravisSharp.Examples`
  (Debug: ImageSharp 3.2 refuses a Release build without a license key) before packing (#27).
- Packing compares the public API with AravisSharp 0.8.36 on nuget.org and fails on a member
  removed or changed, or a parameter renamed. The breaks since 0.8.36 are listed in
  `AravisSharp/CompatibilitySuppressions.xml` and described as breaking in this file (#33).
- The test suite gives a real camera its settings back when it ends (image region, pixel
  format, acquisition mode, exposure, gain, triggers, GigE packet size, USB3 bandwidth
  limit); it used to leave `Width` at its minimum and `AcquisitionMode` on `SingleFrame` (#21).
- The GObject property helpers of `GLibNative` (`SetIntProperty`, `SetUIntProperty`,
  `SetEnumProperty`, `GetIntProperty`, `GetUIntProperty`, `GetEnumProperty`), never
  released, are internal. The v0.8.36 entry points `g_object_set_int`, `g_object_set_uint`,
  `g_object_set_bool`, `g_object_get_int`, `g_object_get_uint` and `g_object_get_bool` are
  back as `[Obsolete]` managed methods with the same signatures, forwarding to the checked
  helpers instead of calling the variadic `g_object_set` / `g_object_get`. They are strict:
  where v0.8.36's variadic calls converted between int and uint or only logged a GLib
  warning, they throw `ArgumentException` on an unknown property or a type mismatch and
  `ArgumentOutOfRangeException` on a refused value (#14).
- The GigE members of `Stream` throw `NotSupportedException` on a stream that is not GigE
  Vision (see `Stream.IsGigEVision`), instead of the unreleased `InvalidOperationException`
  (#10).
- `NodeMap.GetFeatureDetails`, `NodeMap.GetFeaturesInCategory` and
  `FeatureDetails.FromNode` no longer swallow every exception: they absorb an Aravis error,
  and a missing entry point of an older system libaravis where they read optional feature
  metadata; anything else, such as `ObjectDisposedException` on a disposed `Device`,
  propagates. `NodeMap.GetNode` no longer catches anything (#10).
- The `NodeMap` feature accessors keep throwing `InvalidOperationException`, now with the
  native error message and an `AravisException` inner exception carrying its domain and
  code (#10).
- `Camera`, `Device`, `NodeMap`, `Stream` and `Buffer` may be used from several threads.
  Calls on one camera and on the `Device` and `NodeMap` objects obtained from it are
  serialised by a lock of the camera (single calls, not
  sequences); `Stream` and `Buffer` calls are not serialised. `Dispose()` is atomic and may
  be called from any thread: from that moment every member throws
  `ObjectDisposedException`, calls waiting for the camera's lock give up with it, and the
  native object is released once the native calls already in progress have returned. A
  member made of several native calls (`Stream.ConfigureGigEDefaults`, the `Gv*` members,
  `NodeMap.GetFeaturesInCategory`) can throw `ObjectDisposedException` part-way (#7).
- `Device` and `NodeMap` belong to their `Camera`: they hold no native reference and throw
  `ObjectDisposedException` once the camera is disposed, so an undisposed `Device` no longer
  keeps the camera's connection open. `Device.Dispose()` only closes that wrapper, and
  `NodeMap.Dispose()` does nothing: a node map stays usable until its camera or `Device`
  is disposed. This
  replaces the unreleased change that kept a `Device` usable after its camera was disposed;
  in v0.8.36 such a `Device` used a released native device (#7).
- `Stream.PopBuffer()` and `Stream.PopBuffer(ulong)` wait in timed native pops of at most
  100 ms: a buffer is still returned as soon as it is ready, and `Stream.Dispose()` called
  on another thread ends the wait with `ObjectDisposedException` within about 100 ms. The
  rule documented in #12, not to dispose a stream while a thread waits in a pop, is gone (#7).
- Of several threads pushing the same `Buffer` with `Stream.PushBuffer`, one queues it and
  the others get `ObjectDisposedException` (#7). A read in progress on another thread when
  the buffer is pushed keeps valid memory but may return a mix of two frames.
- `Camera.AcquireSingleFrame` no longer calls `arv_camera_acquisition`: it does the same
  steps itself (own stream and buffer, SingleFrame mode or Continuous, start, wait, stop),
  holding the camera's lock only for the setup, start and stop calls. Other threads can use
  the camera while it waits, and `Camera.Dispose()` ends the wait with
  `ObjectDisposedException`. With `timeoutUs = 0` and the camera's lock held for the whole
  wait, a `SoftwareTrigger()` sent from another thread used to block for good. A frame that
  does not arrive in time still throws `AravisException` (#7).
- The XML documentation of `Buffer.GetData` and `Buffer.GetDataSpan` states that the memory
  is not pinned once they return: keep the `Buffer` referenced (for example
  `GC.KeepAlive`) until the last read, or use `CopyData` / `CopyDataTo` (#7).
- `Camera`, `Stream`, `Buffer` and `Device` no longer declare finalizers: an internal
  `SafeHandle` releases the native reference of an abandoned wrapper. A `Stream` that is
  never disposed is therefore released on the finalizer thread, where Aravis stops its
  stream thread (#7).
- `Buffer.Dispose()` no longer swallows exceptions (#7).

### Removed
- **Breaking:** the package's dependency on SixLabors.ImageSharp, and
  `ImageHelper.SaveToJpeg`, with no `[Obsolete]` step. AravisSharp has no NuGet dependency
  any more: an application no longer restores ImageSharp 3.1.12 and its advisories
  (NU1902, NU1903) through it, and chooses its imaging library, its version and its license
  itself (ImageSharp 3.2 and later need a Six Labors license key). PNG, PGM and raw export
  stay in `ImageHelper`. Migration: reference SixLabors.ImageSharp in the application and
  copy `SaveToJpeg` from `AravisSharp.Examples/Examples/ImageSharpJpegExample.cs` in place
  of `ImageHelper.SaveToJpeg(buffer, path, quality)`; it accepts every format
  `PixelConversion.GetDisplayLayout` maps to a layout and writes grey frames as one-channel
  JPEGs. `OpenCvSharpMatExample.cs` shows the same seam for an OpenCV `Mat` (#26, #23).
- **Breaking** for code that names `GenICamNode` or `GenICamNodeType` (a compile error; an
  assembly built against 0.8.36 fails when it loads the type): `GenICam.GenICamNode` is
  internal, and `GenICam.GenICamNodeType` is deleted with the `GenICamNode.NodeType`
  property, which was always `Unknown`. No user could obtain a
  `GenICamNode`: its only constructor was internal and no public member returned one.
  `NodeMap.GetFeatureDetails` (with `FeatureType`) and the typed accessors of `NodeMap`
  read and write features. Only code that names these types, such as `typeof(GenICamNode)`,
  has to change (#22; the unreleased #7 and #20 changes to this class are now internal).

### Fixed
- The declarations of `arv_camera_gv_get_packet_size` and `arv_camera_gv_auto_packet_size`
  return `uint`, as the `guint` of Aravis; `Camera.GvGetPacketSize` still returns `int`
  (a checked conversion) and `Camera.GvAutoPacketSize` still returns nothing. A test now
  compares every P/Invoke declaration of the assembly with its C prototype in the Aravis
  and GLib headers, the pointee of `out`/`ref` and array parameters and the `ARV_API`
  export of each Aravis function included (#11).
- **Breaking for direct callers of the public `AravisNative` class:**
  `AravisNative.arv_camera_gv_get_packet_size` and
  `AravisNative.arv_camera_gv_auto_packet_size` now return `uint` (they returned `int` and
  `void`); recompile, and prefer `Camera.GvGetPacketSize` (#11).
- **Breaking:** `Camera.UvGetBandwidth` returns `uint`, `Camera.UvSetBandwidth` takes a `uint`
  and `Camera.UvGetBandwidthBounds` returns `(uint Min, uint Max)`, as the `guint` of Aravis;
  they used `int`. `AravisNative.arv_camera_uv_get_bandwidth`, `arv_camera_uv_set_bandwidth`
  and `arv_camera_uv_get_bandwidth_bounds` change alike. Recompile, and adapt code that stores
  these values in an `int` (#33).
- **Breaking:** enum members that did not have the value of the Aravis headers are corrected:
  `ArvBufferPayloadType.H264` (13 to 8), `MultizoneImage` (18 to 9) and `Multipart` (42 to 10),
  and `ArvGvIpConfigurationMode.Lla` (4 to 3). Recompile: the compiler copies enum values into
  the calling assembly. Code that stores or compares the numbers has to change (#33).
- **Breaking for direct callers of the public `AravisNative` class:**
  `AravisNative.arv_camera_gv_get_n_network_interfaces` takes the `out IntPtr error` argument
  of the C function; prefer `Camera.GvGetNetworkInterfaceCount` (#33).
- Native signatures, ownership and object lifetimes in the binding; the `dup_*` arrays
  are freed once.
- The `Camera` members that take a feature name throw `ArgumentNullException` on `null`
  instead of calling Aravis with it (#12).
- `Stream.PopBuffer(ulong)` caps its timeout conversion and documents the cap and the
  disposal rule (#12).
- A double free of the `GError` when `arv_camera_new` returns null.
- A native camera, stream or buffer released twice when `Dispose()` ran on several threads
  at once, and released under a native call still running on another thread (#7).
- One buffer queued, and later released, twice by concurrent `Stream.PushBuffer` calls,
  which crashed the process (#7).
- `Device.NodeMap` read from several threads at once could create several node maps (#7).
- `ImageHelper` holds the buffer while it reads its memory, so a `Dispose()` on another
  thread can no longer free the pixels it is converting (#7).
- GObject property access throws `ArgumentException` on an unknown property or one of
  another type, instead of a GLib warning and a silent no-op or 0, and reads back each
  write: a value Aravis refuses (outside the property's range, not an enum member) throws
  `ArgumentOutOfRangeException` from the GigE setters of `Stream`, naming the setter's
  parameter (#14).
- The eleven `Gv*` members of `Camera` throw `NotSupportedException` on a camera that is
  not GigE Vision (see `Camera.IsGigEVisionDevice`). They used to call Aravis anyway, which
  logged a GLib CRITICAL and returned 0 or did nothing (#10).
- `Camera.UvGetBandwidth`, `UvSetBandwidth` and `UvGetBandwidthBounds` throw
  `NotSupportedException` on a camera that is not USB3 Vision (see
  `Camera.IsUSB3VisionDevice`), and `UvIsBandwidthControlAvailable` returns `false` there
  without calling Aravis. They used to call Aravis anyway, which logged a GLib CRITICAL
  and returned 0, or did nothing for the setter (#19).
- The XML documentation of `Stream.SetSocketBufferSize` and `Stream.ConfigureGigEDefaults`
  states that Linux silently caps the socket buffer at `net.core.rmem_max` (#10).
- `NodeMap.GetNode` returns `null` for a node the device does not have, checked through
  `arv_device_get_feature`. It used to return a `FeatureInfo` for any name, because a
  failed string read returns `null` rather than throwing; an existing node that is not a
  string (such as `Width`) still gives a `FeatureInfo` with a `null` `Value` (#10).
- `ImageHelper.SaveToPgm` and `SaveToPng` read the image of part 0
  (`arv_buffer_get_image_data`), the image that the width, height and pixel format
  describe, instead of the start of the payload: on a multipart or chunk-data buffer they
  used to read the wrong bytes. A buffer with no part is refused. They also read the
  width, height, pixel format and row padding while holding the buffer, together with the
  pixels (#24).
- The exports read part 0 only up to the data the buffer received: Aravis does not bound a
  part's declared size by the buffer (GigE multipart leaders, USB3 GenDC), and a part that
  does not lie in the received data is refused. On a buffer whose payload is not an image
  (JPEG, chunk data only...), `SaveToPng` and `SaveToPgm` throw
  `NotSupportedException` as before, now naming the payload type, and check it before the
  pixel format, so no GLib critical is logged; the same for a buffer with no part.
  `Buffer.ReadImage` throws `InvalidOperationException` naming the reason (#24).
- Known limit, not fixed (#28): the received size that bounds `ReadImage`, as it bounds
  `GetData` and `CopyData`, is not capped by Aravis at the buffer's allocation on GigE
  multipart, so a faulty device can make them read past the buffer.

## [0.8.36] - 2026-08-21

First package version derived from the native Aravis version.

### Added
- `CLAUDE.md` with build, test and architecture notes.

### Changed
- The package version is derived from `AravisNativeVersion` and
  `AravisSharpPatchVersion` in `AravisSharp.csproj`.

### Fixed
- CI check that the `aravis/` submodule matches `AravisNativeVersion` failed
  because of a `sed` delimiter clash.
- Tests turn auto exposure off before setting an exposure time.

## [0.1.0] - 2026-05-27

### Added
- Initial C# binding for Aravis: `Camera`, `CameraDiscovery`, `Stream`, `Buffer`,
  `Device`, zero-copy buffer access and acquisition statistics.
- GenICam node map access and feature introspection (`NodeMap`, `FeatureDetails`),
  with feature browser examples.
- Cross-platform native library resolver (`AravisLibrary`) and Windows setup guide.
- GigE Vision support: stream tuning, diagnostics, IP configuration and a
  network configurator example.

[Unreleased]: https://github.com/aboccag/AravisSharp/compare/v0.8.36...HEAD
[0.8.36]: https://github.com/aboccag/AravisSharp/compare/v0.1.0...v0.8.36
[0.1.0]: https://github.com/aboccag/AravisSharp/releases/tag/v0.1.0
