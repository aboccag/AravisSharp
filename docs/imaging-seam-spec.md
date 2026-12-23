# Spec: public image view of a Buffer and managed pixel conversions

Issue #24, level complet (proposed), type feature, zones stream and utilities, critical zone
interop (`Buffer.ReadImage` holds native buffer memory). Written on 2026-12-16 against `main`
at `983ce66`, before any change. Part of the ImageSharp decoupling (#24 → #25 → #26 + #27,
released together in 0.8.36.1). `NON VÉRIFIÉ` marks what was not checked.

## Premises checked on `983ce66`

- **Confirmed.** `Buffer.ReadData<TResult>` and its `DataReader<TResult>` delegate are
  `internal` (`AravisSharp/Buffer.cs:338-354`). They take a lease (`AcquireHandle`) for the
  whole callback, so `Dispose()`, a push or the finalizer cannot release the native buffer
  before the callback returns.
- **Confirmed.** The public ways to read the payload are `GetData()` / `GetDataSpan()`
  (`:265`, `:326`), which nothing holds once they return (their remarks say so), and
  `CopyData()` / `CopyDataTo()` (`:288`, `:294`), which copy the whole payload.
- **Confirmed.** The conversions are private or tied to ImageSharp types in
  `AravisSharp/Utilities/ImageHelper.cs`: `GetPackedPixels` (`:187-206`, padding removal and
  the whole-image check), the Mono10-16 scaling (`:133-154`, `min(raw, max) * 255 / max` on
  little-endian `uint16`), RGB8/RGBA8/BGR8/BGRA8 through `L8`, `Rgb24`, `Rgba32`, `Bgr24`,
  `Bgra32` (`:155-170`), and `DemosaicBayer8` (`:229-287`, public).
- **Partly false: "the pixels `SaveToPng` writes today" for RGBA8 and BGRA8.** Measured with
  ImageSharp 3.1.12 (the version the package references, `AravisSharp.csproj:50`) in a
  throw-away probe: an image loaded as `Rgba32` or `Bgra32` is written as a PNG of colour type
  `RgbWithAlpha`, 8 bits; `L8` as `Grayscale`; `Bgr24` as `Rgb`. `SaveToPng` therefore keeps
  the alpha channel of RGBA8 and BGRA8, and `ToRgb24` (3 bytes per pixel) cannot equal it byte
  for byte on those two formats. See question 1.
- **False in its wording: "the existing `ReadData` concurrency tests".** No test calls
  `ReadData`. The pattern that exists is `HandleLifetimeTests.Buffer_DisposedWhileALeaseIsHeld_ShouldReleaseOnlyWhenTheLeaseIsReturned`
  (`AravisSharp.Tests/HandleLifetimeTests.cs:267-280`), with `GObjectReleaseProbe`, and
  `ConcurrencyTests.Buffer_ReadWhilePushedAndTheStreamDisposed_ShouldOnlyEverThrowObjectDisposed`
  (`ConcurrencyTests.cs:378`). The AC-1 test follows the first one.
- **Constraint found.** The Aravis fake camera always sets `x_padding = 0`
  (`aravis/src/arvfakecamera.c:798`) and the binding has no way to set the padding of a
  native buffer: AC-3 cannot be exercised through a real `Buffer`. It is tested on the managed
  view (an internal factory that `ReadImage` itself uses) and on hardware only if a named
  camera pads its rows (`NON VÉRIFIÉ` otherwise).
- **Fact used for `BytesPerPixel`.** PFNC pixel formats carry their bits per pixel in bits
  16-23 (`ARV_PIXEL_FORMAT_BIT_PER_PIXEL`, `aravis/src/arvenums.h:121`). Every format
  `ImageHelper.GetBytesPerPixel` knows agrees with `bits / 8` (Mono10-16 are 16-bit unpacked:
  `0x0110...`).
- **Guard already in place.** `LeaseCoverageTests.TheLibrary_ReadsBufferMemoryOnlyInsideBuffer`
  (`LeaseCoverageTests.cs:94-107`) forbids `GetData`/`GetDataSpan` outside `Buffer.cs`: the
  new `ReadImage` lives in `Buffer.cs`, and `ImageHelper` must go through it.
- No earlier work: no commit or branch mentions `ReadImage`, `ImageView` or `PixelConversion`.

## Definitions

- **Row bytes**: `Width * BytesPerPixel`, the pixels of one row.
- **Stride**: row bytes plus the X padding (`arv_buffer_get_image_padding`), the distance
  between the starts of two rows.
- **Whole image**: `Stride * (Height - 1) + row bytes` bytes. The last row's padding may be
  missing; the Y padding (after the image) is ignored.
- **Display layout**: `Gray8` (1 byte per pixel) for Mono8 and Mono10/12/14/16; `Rgb24`
  (R, G, B) for RGB8, BGR8, RGBA8, BGRA8 and the four Bayer 8 formats; `Unsupported` for
  everything else.

## Public surface (additive, namespace `AravisSharp.Imaging`)

```csharp
public readonly ref struct ImageView
{
    // Validating constructor, so that conversions can run on data that is not a Buffer
    // (and be tested without a camera). Throws ArgumentOutOfRangeException / ArgumentException.
    public ImageView(ReadOnlySpan<byte> data, int width, int height, int stride, uint pixelFormat);

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }          // row bytes + X padding
    public uint PixelFormat { get; }    // ArvPixelFormat value
    public int BytesPerPixel { get; }   // PFNC bits / 8
    public ReadOnlySpan<byte> Data { get; }       // exactly the whole image (definition above)
    public ReadOnlySpan<byte> GetRow(int y);      // row bytes, padding excluded; ArgumentOutOfRangeException outside [0, Height)
}

public delegate TResult ImageViewReader<TResult>(ImageView view);

public enum PixelLayout { Unsupported, Gray8, Rgb24 }

public static class PixelConversion
{
    public static PixelLayout GetDisplayLayout(uint pixelFormat);
    public static void ToGray8(ImageView source, Span<byte> destination);   // Width*Height bytes, packed
    public static void ToRgb24(ImageView source, Span<byte> destination);   // Width*Height*3 bytes, packed
    public static byte[] DemosaicBayer8(ReadOnlySpan<byte> data, int width, int height, uint pixelFormat);
}

// AravisSharp.Buffer
public TResult ReadImage<TResult>(ImageViewReader<TResult> read);
```

The constructor of `ImageView` is not in the issue: it is proposed here (question 2).

## Behaviour

- `ReadImage` takes one lease and reads status, width, height, pixel format, X padding and the
  data pointer under it, then calls `read` once, still under the lease. Checks, in order:
  `read` null → `ArgumentNullException` (before the lease); disposed or pushed →
  `ObjectDisposedException`; status not `Success` → `InvalidOperationException`; bits per
  pixel not a multiple of 8 (packed 10/12-bit formats such as Mono12Packed) →
  `NotSupportedException` (question 3); width or height not positive, or payload shorter than
  the whole image → `InvalidOperationException`. The messages name the status, the sizes and
  the padding, as `EnsureSuccess` / `GetPackedPixels` do today.
- An exception thrown by `read` propagates unchanged and the lease is returned.
- `ReadImage` works on any format whose bits per pixel are a multiple of 8, displayable or
  not (YUV422, Bayer16, RGB16…): the view does not interpret pixels, the conversions do.
- The view cannot outlive the callback: it is a `ref struct`, and `TResult` cannot be a
  `ref struct` (no `allows ref struct` on the delegate). The remarks also say what
  `CopyData` says: pushing the buffer from another thread during the callback does not free
  the memory, but the stream may start writing the next frame into it.
- `ToGray8`: Mono8 copies the rows; Mono10/12/14/16 read little-endian `uint16` and write
  `min(raw, max) * 255 / max` with `max = 2^bits - 1`, as today.
- `ToRgb24`: RGB8 copies; BGR8 swaps R and B; RGBA8 drops A; BGRA8 swaps and drops A; Bayer 8
  uses the bilinear demosaic of `DemosaicBayer8`, reading rows through the stride (no
  intermediate packed copy).
- Both conversions write packed rows, `destination` may be longer than needed (the rest is
  untouched), and they throw: `NotSupportedException` when the format's display layout is not
  theirs (`ToGray8` on RGB8, `ToRgb24` on Mono8, either on an `Unsupported` format)
  (question 4); `ArgumentException` when `destination` is too short or the view is empty
  (`default(ImageView)`). `source` and `destination` must not overlap.
- `PixelConversion.DemosaicBayer8` has the signature, checks, exception order and output of
  today's `ImageHelper.DemosaicBayer8`; `ImageHelper.DemosaicBayer8` delegates to it.
- `ImageHelper` keeps its public API and outputs. `SaveToPgm`, `SaveToPng` and `SaveToJpeg`
  read pixels through `ReadImage` and the conversions; RGBA8 and BGRA8 keep their alpha in
  `SaveToPng` (read from the view's rows, not through `ToRgb24`) until #25 decides otherwise
  (question 1). `EnsureSuccess` and the `NotSupportedException` checks stay first, so the
  exception types and their order do not change.

## Acceptance criteria

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | `ReadImage` holds the buffer for the whole callback: `Dispose()` called inside the callback, from the same thread and from another thread, leaves the native buffer unreleased (`GObjectReleaseProbe` count 0) and the payload readable and unchanged until the callback returns; the count is 1 after it. Same when `read` throws. | The native buffer released, or released twice, while or after the callback runs. |
| AC-2 | `InvalidOperationException` when the status is not `Success` (an allocated, never-filled `Buffer`) or the payload holds less than a whole image (the internal factory with a short span); `NotSupportedException` for a sub-byte packed format; `ObjectDisposedException` on a disposed buffer; `ArgumentNullException` for a null callback. The callback is not called in any of these cases. | A view handed out over a short payload; a silent empty view. |
| AC-3 | `Stride` = row bytes + X padding; `GetRow(y)` starts at `y * Stride` and is row bytes long; `Data` is exactly the whole image; `GetRow` outside `[0, Height)` throws `ArgumentOutOfRangeException`. Tested on views with and without padding. | A row read across the padding; a last row that requires padding the payload does not have. |
| AC-4 | `ToGray8` / `ToRgb24` give, byte for byte, the pixels `SaveToPng` writes today for Mono8, Mono10/12/14/16, RGB8, BGR8 and the four Bayer 8 formats, and its R, G, B channels for RGBA8 and BGRA8 (subject to question 1); with and without padding. `GetDisplayLayout` returns `Unsupported` for any other format and both conversions throw `NotSupportedException` for it. Expected values are computed in the test, independently of ImageSharp and of `ImageHelper`. | A conversion checked only against itself or against the code it replaced. |
| AC-5 | `ImageHelper.DemosaicBayer8` keeps its signature and behaviour and delegates to `PixelConversion.DemosaicBayer8`. `BayerDemosaicTests` passes unchanged (no diff to the file). | — |
| AC-6 | `ImageHelper` uses `ReadImage` and `PixelConversion` and no longer has `GetPackedPixels` or its own Mono scaling. Its exports are unchanged: `MonoExportFakeCameraTests`, `BayerExportFakeCameraTests` and `ImageAcquisitionTests` pass unchanged. `LeaseCoverageTests` passes. Whole suite green on the Fake camera, net8.0 and net10.0. | A change to the ImageSharp version, to `aravis/` or to any existing public signature. |
| AC-7 | XML docs on every new public member (exceptions, lifetime of the view, the push caveat), checked by a test on the generated XML documentation (K17); CHANGELOG *Unreleased* has an *Added* entry (and *Fixed* for K1 and K12); the `CLAUDE.md` architecture tree lists `Imaging/`. | — |
| AC-8 | The `ImageView` constructor and `ReadImage` share one validation (K3): width or height ≤ 0 and stride < row bytes → `ArgumentOutOfRangeException`; bits per pixel 0 or not a multiple of 8 → `NotSupportedException`; data shorter than the whole image, or a whole image above `int.MaxValue` → `ArgumentException` (constructor) / `InvalidOperationException` (`ReadImage`), with int-boundary cases. `GetDisplayLayout` is checked format by format against the Definitions table. A destination longer than needed keeps its tail unchanged. | An overflowed size accepted; a view whose `Data` is shorter than `Height` rows. |

## Open questions (gate 1)

1. **RGBA8 / BGRA8 and the alpha channel.** Today `SaveToPng` writes RGBA. The seam of the
   issue has no RGBA layout.
   - (a) Keep the issue's API. `ToRgb24` drops alpha; AC-4 compares R, G, B only for these
     two formats. `ImageHelper` keeps writing RGBA in #24 (reads the view rows itself).
     Whether the dependency-free PNG encoder of #25 keeps alpha (colour type 6) is decided
     in #25; this spec records the fact for it.
   - (b) Add `PixelLayout.Rgba32` and `PixelConversion.ToRgba32` now; `GetDisplayLayout`
     returns `Rgba32` for RGBA8 and BGRA8; `ToRgb24` still accepts them. A larger public
     surface, but the seam then covers everything `SaveToPng` writes, and #25 has what it
     needs.

   Recommendation: (a). RGBA8/BGRA8 machine-vision cameras are rare and their alpha is
   padding, not transparency; #25 can keep alpha internally from the view if alex wants
   `SaveToPng` unchanged. The public surface stays as small as the issue proposes.
2. **A public `ImageView` constructor.** Not in the issue. It lets a caller convert data
   that does not come from a `Buffer` (a copy, a file) and lets the conversions be tested
   without a camera. (a) Public and validating. (b) Internal only (tests through
   `InternalsVisibleTo`). Recommendation: (a); it adds no risk, the view holds only a span.
3. **Sub-byte packed formats** (Mono10p, Mono12Packed, Bayer12p…). (a) `ReadImage` throws
   `NotSupportedException`; a later issue can add a `BitsPerPixel` property and bit-level
   row lengths. (b) Support them now with `BitsPerPixel` and `RowLength =
   ceil(Width * bits / 8)`. Recommendation: (a), out of the decoupling's scope.
4. **Layout mismatch.** (a) Strict: `ToGray8` only for the `Gray8` layout, `ToRgb24` only
   for `Rgb24`, `NotSupportedException` otherwise. (b) Lenient: `ToRgb24` also expands gray
   to R=G=B, `ToGray8` reduces colour by luminance. Recommendation: (a): no conversion that
   `SaveToPng` does not do today, and no luminance formula to agree on.
5. **Level.** Proposed `niveau::complet` (the label on the issue): a new public API in the
   `interop` critical zone (`ReadImage` hands out native memory). Council, red team, silent
   failure hunter and test analyst follow. No bench: hardware tests only if
   `ARAVIS_TEST_DEVICE_ID` names a camera.

## Council (2026-12-16)

Three fresh voices (skeptic, pragmatic, critic) on this spec alone, plus the blueprint. The
orchestrator checked the findings that change the interop surface against the Aravis source.
Each line: finding, voice, proposed resolution. Questions 6 to 8 below are new.

- **K1, High (skeptic), checked.** `arv_buffer_get_data` returns the start of the whole
  payload (`aravis/src/arvbuffer.c:156-164`), but the image getters read part 0
  (`arv_buffer_get_image_width` → `arv_buffer_get_part_width (buffer, 0)`, `:866`). On a
  multipart, GenDC or extended-chunk buffer the view would start at the wrong byte and the
  size check would still pass. `arv_buffer_get_image_data` (since 0.8.25) returns part 0's
  pointer and size (`:551-559`); the fake, GigE and USB3 streams all set part 0's size
  (`arvfakecamera.c:811`, `arvgvstream.c:815`, `arvuvstream.c:328`, `:729`). A buffer can have
  zero parts (`arvbuffer.c:937`, `:964`), and then `arv_buffer_get_part_data` returns NULL
  with a GLib critical. **Resolution:** `ReadImage` reads `arv_buffer_get_n_parts` and
  `arv_buffer_get_image_data` (two new P/Invokes, interop zone), and throws
  `InvalidOperationException` when there is no part. `ImageHelper`'s exports read part 0 too:
  a fix for multipart and chunk payloads, in the CHANGELOG.
- **K2, High (skeptic).** Pixel format 0, or any format with 0 bits per pixel, gives an empty
  "whole image" that passes the size check. **Resolution:** bits per pixel 0 or not a
  multiple of 8 → `NotSupportedException`, in `ReadImage` and the constructor.
- **K3, Medium (skeptic, critic, blueprint).** Size arithmetic and validation unspecified.
  **Resolution:** one validation core for the constructor and `ReadImage`; all arithmetic in
  `long`; negative padding, stride below row bytes, and any whole image or destination size
  above `int.MaxValue` rejected. AC-8 pins it.
- **K4, Medium (skeptic, blueprint).** Exception order of the conversions. **Resolution:**
  empty view (`ArgumentException`), then layout (`NotSupportedException`), then destination
  length and overlap (`ArgumentException`).
- **K5, Medium (skeptic).** `ReadImage` must read status, sizes and data through
  `lease.Handle` with direct native calls, not the public properties (each takes its own
  lease and would throw `ObjectDisposedException` halfway through a concurrent `Dispose`).
  **Resolution:** written into Behaviour.
- **K6, Medium (skeptic).** AC-1 on a never-filled buffer would pass with the callback never
  running. **Resolution:** AC-1 uses a frame popped from the Fake stream and asserts the
  callback ran exactly once. The other-thread `Dispose` is joined (`Task.Run(...).Wait()`),
  no sleep (pragmatic: no timing flake on ARM64).
- **K7, Medium (skeptic, pragmatic, critic).** Two demosaic implementations could diverge.
  **Resolution:** one internal kernel that takes a stride; packed means stride = width.
  Test: `ToRgb24` on a padded view equals the packed demosaic of the same pixels.
- **K8, Low (skeptic, pragmatic).** Overlap unchecked. **Resolution:** `Overlaps` →
  `ArgumentException`.
- **K9, Low (skeptic).** Alpha in `SaveToPng` untested. **Resolution:** a test decodes the
  PNG written for RGBA8 and BGRA8 and checks colour type `RgbWithAlpha` and the pixels.
- **K10, Low (skeptic).** The no-escape claim depends on the language version. **Resolution:**
  a reflection test: `ImageView` is by-ref-like, and no public member returns a pointer.
- **K11, Medium (pragmatic).** A Bayer oracle written in the test would duplicate the
  algorithm. **Resolution:** hand-worked golden arrays (one small image per CFA order), plus
  the padded = packed equality; computed expectations only for Mono scaling and channel
  order.
- **K12, Low (pragmatic).** `ImageHelper` reads width, height, format and padding before it
  takes the lease today (`ImageHelper.cs:34-44`, `:115-122`). **Resolution:** through
  `ReadImage` they are read under it; listed as a fix in the CHANGELOG.
- **K13, Low (pragmatic).** For #25: `ImageHelper` keeps its ImageSharp calls in one private
  encode method that takes packed rows, so #25 replaces one function.
- **K14, Medium (critic).** `RowLength` should exist now so that sub-byte formats can come
  later without changing `GetRow`. **Resolution:** add `int RowLength` (row bytes).
- **K15, Medium (critic).** The constructor's validation, the `GetDisplayLayout` table and
  "destination tail untouched" were not pinned. **Resolution:** AC-8 below, and AC-4 gets the
  table.
- **K16, Medium (critic).** `uint` pixel formats are spelled only in `AravisSharp.Native`.
  **Resolution:** keep `uint` (it is `Buffer.PixelFormat`'s type); the docs name
  `ArvPixelFormat` and the PFNC values. Public constants: a follow-up, not here.
- **K17, Medium (critic).** AC-7 cannot be checked: `CS1591` is suppressed
  (`AravisSharp.csproj:13`). **Resolution:** a test reads the generated XML documentation and
  requires an entry for every public member of `AravisSharp.Imaging` and for
  `Buffer.ReadImage`. A public API analyzer package is out of scope (a follow-up, with #27).
- **K18, Low (critic).** `PixelLayout` may gain members: the docs say callers must handle
  unknown values.
- **Rejected, critic C2:** a `ReadImage<TState, TResult>` overload and a void form. `TState`
  cannot be a `Span<byte>` on net8.0 either, so it does not solve writing into a caller's
  span; both can be added later without a break.
- **Rejected, critic C9:** renaming `PixelLayout` or `GetDisplayLayout`. The issue's names
  stay; the docs define the layout as what `GetDisplayLayout` returns.
- **Noted, pragmatic P5:** Avalonia wants 32-bit pixels; a sample belongs in #26.

Positions on the open questions: all three voices agree on 2a, 3a, 4a and on level complet.
On question 1 they split: skeptic and pragmatic (a), critic (b), because once
`GetDisplayLayout(RGBA8)` has returned `Rgb24`, changing it to `Rgba32` later changes behaviour
for existing callers. The orchestrator now recommends (b), see below.

New questions:

6. **The public `PixelConversion.DemosaicBayer8`.** Pragmatic and critic: it duplicates the
   public `ImageHelper.DemosaicBayer8`, which stays after #26, allocates, cannot take
   padding, and `ToRgb24` already demosaics. (a) Drop it from the public surface: the kernel
   is internal and `ImageHelper.DemosaicBayer8` calls it (AC-5 unchanged in substance).
   (b) Keep it as the issue lists it. Recommendation: (a).
7. **Return type of the conversions** (critic, High). Changing `void` to `int` later breaks
   binary compatibility. (a) `ToGray8` / `ToRgb24` (and `ToRgba32`) return the number of
   bytes written. (b) `void`, as the issue. Recommendation: (a). A separate length helper is
   not added: the docs give the sizes.
8. **Question 1, revised recommendation: (b).** `PixelLayout.Rgba32`, `ToRgba32` (RGBA8
   copies, BGRA8 swaps R and B); `GetDisplayLayout` returns `Rgba32` for RGBA8 and BGRA8;
   `ToRgb24` also accepts the `Rgba32` layout and drops alpha. The seam then covers every
   pixel `SaveToPng` writes, and #25 keeps `SaveToPng`'s RGBA output through the public seam.

## Addendum A: gate 1 decision (2026-12-16, alex)

Level complet. Questions 1 and 8: (b), `PixelLayout.Rgba32` and `ToRgba32` are added;
`GetDisplayLayout` returns `Rgba32` for RGBA8 and BGRA8, and `ToRgb24` accepts the `Rgba32`
layout too (alpha dropped). Question 2: (a), public validating constructor. Question 3: (a),
sub-byte formats throw `NotSupportedException`, `RowLength` added. Question 4: (a), strict.
Question 6: (a), no public `PixelConversion.DemosaicBayer8`: one internal stride-aware kernel,
called by `ToRgb24` and by `ImageHelper.DemosaicBayer8`, whose signature, checks, exception
order and output do not change. Question 7: (a), the conversions return the number of bytes
written. K1-K18 as resolved above. These answers supersede the public surface, the Behaviour
section, AC-4 and AC-5 where they differ:

```csharp
public enum PixelLayout { Unsupported, Gray8, Rgb24, Rgba32 }

public static class PixelConversion
{
    public static PixelLayout GetDisplayLayout(uint pixelFormat);
    public static int ToGray8(ImageView source, Span<byte> destination);   // Gray8 layout
    public static int ToRgb24(ImageView source, Span<byte> destination);   // Rgb24 and Rgba32 layouts
    public static int ToRgba32(ImageView source, Span<byte> destination);  // Rgba32 layout
}
// ImageView gains: public int RowLength { get; }
```

AC-4 for RGBA8 and BGRA8: `ToRgba32` equals, byte for byte, the RGBA pixels `SaveToPng` writes
today, and `ToRgb24` their R, G, B channels.

## Addendum B: red team pass 2 decisions (2026-12-16, alex)

- **RT-2, residual risk, not fixed in #24.** On GigE multipart, Aravis adds every block to
  `received_size`, repeated blocks included, after checking each block against the
  allocation only (`aravis/src/arvgvstream.c:613-622`). A faulty device can therefore complete
  a `Success` frame whose received size exceeds the allocation, and `ReadImage`, like
  `GetData`, `CopyData` and `SaveToRawFile` before #24, would read past the buffer. Aravis has
  no public allocated-size getter. Not a regression of #24: it is recorded here and in the
  docs of `ReadImage` as a residual risk, the RT-2 test stays skipped with the follow-up
  issue in its reason, and a follow-up issue tracks it. Reporting it to Aravis upstream is
  alex's decision.
- **RT-3, the exports keep `NotSupportedException`.** AC-6 stands: on a buffer whose payload
  is not an image (JPEG, chunk-only…), `SaveToPng`, `SaveToJpeg` and `SaveToPgm` throw
  `NotSupportedException`, as before #24. They now check the payload type (and part 0's data
  type) before reading the pixel format, so no GLib critical is logged, and the message names
  the payload type. `ReadImage` keeps `InvalidOperationException`. The RT-3 test is aligned
  with this decision; the docs and the CHANGELOG say which method throws which.

## Plan (to be refined by the blueprint)

1. Red: `ImageViewTests` (constructor, stride, rows, data), `PixelConversionTests`
   (expected bytes per format, with padding, unsupported formats, destination checks),
   `ReadImageTests` (AC-1 hold with `GObjectReleaseProbe`, AC-2 failures, a Fake camera frame
   read through the view equal to `CopyData`). Commit `test(stream): …`.
2. Green: `Imaging/ImageView.cs`, `Imaging/PixelLayout.cs`, `Imaging/PixelConversion.cs`,
   `Buffer.ReadImage`. Commit `feat(stream): …`.
3. `ImageHelper` on the seam (`refactor(utilities): …`); existing export tests unchanged.
4. Docs: XML docs, CHANGELOG, `CLAUDE.md` tree.
5. Whole suite, net8.0 and net10.0.
6. Reviews: OCR, `ecc:csharp-reviewer`, silent failure hunter, test analyst; red team.
7. Devil's advocate, CI green, merge `--no-ff` with `Closes #24`.

## Verification (2026-12-16, TDD implementer)

Whole suite on the Fake camera, `dotnet test AravisSharp.Tests/`: net8.0 and net10.0 each
627 passed, 19 skipped, 0 failed (baseline on `8ed9306`: 496 / 19 / 0). The P/Invoke header
check, skipped in this worktree (submodule not initialised), was run with
`ARAVIS_SOURCE_DIR` on the Aravis 0.8.36 source: 232 declarations checked, the two new ones
included, no problem.

| Criterion | Proven by |
|---|---|
| AC-1, K6 | `ReadImageTests`: a frame of the test camera; reader called once; `Dispose` inside the callback on the same thread and on another one (`Task.Run(...).Wait()`): release count 0 inside, payload unchanged, 1 after; a throwing reader propagates, released once; the buffer stays usable after a throwing reader. |
| AC-2 | `ReadImageTests` (never filled buffer, disposed buffer, null reader, null before the lease; reader not called), `ImageViewTests.FromPayload_*` (short payload with today's message, bad geometry, negative padding, sizes above `int.MaxValue`, NotSupported before any size check). |
| AC-3 | `ImageViewTests` geometry tests, with and without padding, last row's padding missing, `GetRow` out of range, `default(ImageView)`. |
| AC-4, K11 | `PixelConversionTests`: expected bytes written out per format, with and without padding; Bayer: hand-worked 3x3 images per CFA order (checked against an independent script written from the definition, and against today's `ImageHelper.DemosaicBayer8`); RGBA8/BGRA8 through `ToRgb24` and `ToRgba32`. |
| AC-5, K7 | `BayerDemosaicTests` unchanged and green; `ToRgb24_Bayer8_OnAPaddedView_EqualsThePackedDemosaic`. |
| AC-6, K12, K13 | `MonoExportFakeCameraTests`, `BayerExportFakeCameraTests`, `ImageAcquisitionTests`, `CameraLifecycleTests.SaveToPgm_*` unchanged and green; `LeaseCoverageTests` green with no allow-list entry added; `ImagingSeamTests.ImageHelper_HasNoPixelCodeOfItsOwnLeft`. |
| AC-7, K17 | `ImagingSeamTests.EveryPublicMemberOfTheSeam_HasADocumentedSummary` (reads `AravisSharp.xml`; shown to fail when two summaries are removed); CHANGELOG *Added* and *Fixed*; `CLAUDE.md` tree. |
| AC-8, K3, K4, K8 | `ImageViewTests` constructor validation with int-boundary cases (wrap at 2^31 + 1); `PixelConversionTests` layout table, check order, short destination, overlap, tail untouched, byte counts. |
| K9 | `ImagingSeamTests.SaveToPng_Rgba8AndBgra8_WriteRgbWithAlpha` (through the internal `ImageHelper.SaveToPng(ImageView, string)`, the path a held buffer takes). |
| K10 | `ImageViewTests.ImageView_IsByRefLike_AndExposesNoPointer`. |

Behaviour note: `SaveToPgm` writes its header inside `ReadImage`, from the view, so that
the sizes are read under the same hold as the rows (K12), and since fix round 1 it creates
the file there too: a refused buffer leaves no file.

### Fix round 1 (red team RT-1 and reviews)

Whole suite after the round: net8.0 and net10.0 each 656 passed, 19 skipped, 0 failed. Header
check with `ARAVIS_SOURCE_DIR`: green, `arv_buffer_get_part_data_type` included.

| Finding | Proven by |
|---|---|
| RT-1: part 0 bounded by the received data | `RedTeam.ReadImagePartBoundsRedTeamTests` (both, unskipped, unchanged), `ReadImageBoundsTests` (`Buffer.ViewOfPart` on pinned managed memory: both RT-1 shapes, part outside the data, null part, part at the end, received size below the allocation). |
| Non-image payload or part 0 not a 2D image | `ReadImageRefusalTests.ReadImage_PayloadNotAnImage_*`, `*_PartZeroNotA2DImage_*`, `*_ImagePayloadTypes_AreAccepted` (forged buffers, `ForgedBuffer`, 0.8.36 LP64 layout checked before writing). |
| Padding passed through to the stride | `ReadImageBoundsTests.ViewOfPart_PassesThePaddingThroughToTheStride`; fails with `xPadding` replaced by 0 (mutant run). |
| FromPayload messages | `ImageViewTests.FromPayload_BadGeometry_NamesWhatIsWrong`, `FromPayload_StrideAboveIntMaxValue_*`. |
| `int.MaxValue` stride | `Constructor_StrideOfIntMaxValue_IsAccepted` fails with `>=`; `FromPayload_StrideAboveIntMaxValue_ThrowsExactlyInvalidOperation_*` fails with the check dropped (both mutants run). |
| K5 by behaviour | `ReadImageRefusalTests.ReadImage_WhileAnotherThreadDisposes_*`: 4 readers, 5 rounds, only `ObjectDisposedException` after `Dispose()`, released once, no callback on a released buffer. |
| Pushed back to the stream | `ReadImage_BufferPushedBackToTheStream_*`. |
| SaveToPgm leaves no file | `SaveToPgm_ShortBuffer_LeavesNoFile` (red before the fix), `SaveToPgm_BufferNotFilled_LeavesNoFile`. |
| K4 length before overlap; overlap past the whole image | `PixelConversionTests.DestinationTooShortAndOverlapping_ReportsTheLengthFirst`, `Conversions_DestinationOverlappingOnlyBytesPastTheWholeImage_IsAccepted`. |
| Docs of exceptions, lifetime, limits | `ImagingSeamTests.EveryPublicMemberOfTheSeam_HasADocumentedSummary`. |
| AC-1 throw path, payload unchanged | `ReadImageTests.ReadImage_ReaderThrows_PropagatesTheException_AndReleasesTheBufferOnce`. |

Part 0 must be exactly `ARV_BUFFER_PART_DATA_TYPE_2D_IMAGE`: the planar and 3D types that
`arv_buffer_part_is_image` also accepts are refused (decision of the round).

### Fix round 2 (red team pass 2, addendum B)

Whole suite after the round: net8.0 and net10.0 each 660 passed, 20 skipped (RT-2 is the new
skip), 0 failed. No P/Invoke changed.

| Item | Proven by |
|---|---|
| RT-3: exports throw `NotSupportedException` naming the payload type, before the pixel format | `RedTeam.ExportCheckOrderRedTeamTests` (png, jpeg, pgm), unskipped and aligned with addendum B (the one red-team assertion changed, by the decider): red before the fix (messages named pixel format 0); it also requires that no GLib critical is logged during the export (default-domain capture, shown in the same test to see the pixel format getter's critical) and that no file is written. One rule (`Buffer.NonImageReason`) for `ReadImage` and the exports. |
| RT-2: residual risk, open | `RedTeam.ReadImageReceivedSizeRedTeamTests` stays skipped, reason citing #28; run unskipped after the refactor below, it still fails ("the view extends 48 bytes past the buffer's allocation"). Documented in `ReadImage`, `GetData`, `CopyData`, at the bound in `ViewOfPart`, and in the CHANGELOG. |
| R3: padding through `ReadImage` | `ReadImageRefusalTests.ReadImage_RowPaddingOfTheBuffer_IsTheViewsStrideMinusItsRowLength` (forged padded buffer); fails when `ReadImage` passes 0 instead of the padding (mutant run). |
| RedTeam tests on `ForgedBuffer` | RT-1 and RT-2 tests forge through `ForgedBuffer` (now with part offset, received size, padding, and the checks of `arv_buffer_get_image_data` / `arv_buffer_get_data` the RT-1 forge made); assertions unchanged; RT-1 tests pass, RT-2 still fails unskipped. |

Set aside (Low): a buffer with no part reaches the exports' pixel format getter (a GLib
critical) before `ReadImage` refuses it; `Buffer(int)` allocates one part, and no stream was
seen to deliver a successful buffer with none.

### Fix round 3

A buffer with no part is a refusal reason of `Buffer.DescribeNonImage`: the exports throw
`NotSupportedException` naming it, with no GLib critical, and their docs say so; `ReadImage`
keeps `InvalidOperationException`. Proven by `RedTeam.ExportCheckOrderRedTeamTests` rows
`no-part` (forged with `ForgedBuffer(noPart: true)`, part count written to 0 after the layout
checks; red before the fix) and rows `image-payload-jpeg-part` / `multipart-jpeg-part` (a
guard: already refused since round 2, a change from `8ed9306`, in the CHANGELOG). Whole suite:
net8.0 and net10.0 each 669 passed, 20 skipped, 0 failed.

NON VÉRIFIÉ:
- Row padding and multipart / chunk payloads on a real `Buffer` (K1): the fake camera never
  pads and sends single-part images; padding is proven on managed views only, part 0 by
  reading the Aravis source (`arvbuffer.c`).
- The `n_parts == 0` refusal: no way to produce such a buffer from the binding.
- Real hardware: no `ARAVIS_TEST_DEVICE_ID` set; the `ReadImageTests` comparison with
  `CopyData` assumes part 0 starts the payload, true on the fake camera.
- RGBA8 / BGRA8 from a camera: driven through a synthetic view (the fake camera has neither).
- The new entry points (`arv_buffer_get_image_data`, 0.8.25+; `arv_buffer_get_n_parts` and
  `arv_buffer_get_part_data_type`, 0.8.23+) on CI: checked locally on 0.8.36; CI's test job
  builds Aravis 0.8.36 from the submodule (`.github/workflows/build-and-publish.yml:210-221`),
  and CI on the PR will confirm it.
- RT-1 and the payload-type refusals on real GigE multipart or USB3 GenDC frames: shown on
  forged buffers and managed memory only. The forged layout is that of 0.8.36 on LP64.
- K5 test: the release probe can only count a release after it happened, so a callback on a
  released buffer is detected only if the release lands before the callback's check.

## Addendum: RT-2 closed by #28 (2026-12-23)

The residual risk of addendum B (RT-2) no longer holds: #28 bounds every data accessor by the size
the binding allocated, and the RT-2 test runs without its Skip. See
`docs/buffer-allocation-bound-spec.md`.
