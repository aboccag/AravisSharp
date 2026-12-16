# Red team: imaging seam (#24), 2026-12-16

Branch `claude/clever-grothendieck-ad7156`, diff `8ed9306...1aaaaba`. Spec
`docs/imaging-seam-spec.md` (Addendum A and K1-K18 binding). Run in a copy of the worktree,
net8.0 and net10.0, native Aravis 0.8.36 (the NuGet 0.8.36 `runtimes/linux-x64/native`
copied into the copy). No camera opened, `ARAVIS_TEST_DEVICE_ID` not set.

## Expectations written before reading the implementation

- `ImageView` constructor: format checked first (0 bits or not a multiple of 8 →
  `NotSupportedException`), then width/height ≤ 0 and stride < row length →
  `ArgumentOutOfRangeException`, then whole image above `int.MaxValue` or data too short →
  `ArgumentException`; all size arithmetic in `long`; `Data` exactly
  `Stride * (Height - 1) + RowLength`; `GetRow` never crosses padding, throws outside
  `[0, Height)`, also on `default(ImageView)`.
- `ReadImage`: null reader before the lease; one lease for metadata, pointer and callback;
  status, then part count, then format, then sizes; the view must never extend past memory
  the buffer owns; reader exceptions propagate, lease returned.
- Conversions: empty view → `ArgumentException`, wrong layout → `NotSupportedException`,
  short or overlapping destination → `ArgumentException`; tail untouched; Mono10-16
  `min(raw, max) * 255 / max` little-endian; Bayer identical to the base
  `ImageHelper.DemosaicBayer8`, including 1-pixel-wide/high images (missing colour = 0);
  BGR/BGRA swaps; RGBA alpha kept by `ToRgba32`, dropped by `ToRgb24`.
- `ImageHelper`: same public API, same exception types and order, same pixels as on
  `8ed9306` (BGR8 via `Bgr24`, BGRA8 via `Bgra32` → RGBA PNG).
- Most likely to break: int overflow at 2^31 (stride × height, width × bpp), negative
  padding, 1×N / N×1 Bayer, odd padding with 16-bit samples, and the new trust in
  `arv_buffer_get_image_data`'s size (K1), which Aravis fills from camera-declared values.

## Findings

### RT-1, High: `ReadImage` can hand out a view past the buffer's memory

`Buffer.ReadImage` (`AravisSharp/Buffer.cs:393-400`) builds the payload span from
`arv_buffer_get_image_data` (part 0 pointer and `parts[0].size`) and `FromPayload` checks the
image against that size only. Aravis does not bound part 0 by the buffer's allocation or
received data:

- GigE multipart: each part's size comes from the leader packet, unchecked
  (`aravis/src/arvgvstream.c:504-520`), while data blocks past the allocation are silently
  dropped (`:610-617`) and the frame can still complete with status `Success` (`:808-816`).
- USB3 GenDC: part 0's `data_offset` is the component's data offset
  (`arvuvstream.c:254`) but its `size` is the whole transfer (`:328`), so
  `offset + size` exceeds the received data by `offset` bytes. (Aravis also writes
  `parts[0].width` twice there, `:258-259`, leaving the height from the leader: a wrong
  geometry makes the overrun reachable.)

The view then covers memory past the buffer: `ToGray8`/`ToRgb24`/`SaveToPng`/`SaveToPgm`
read heap memory the buffer does not own (garbage pixels, or an access violation that kills
the process). Before #24 the exports read `arv_buffer_get_data`, bounded by `received_size`,
itself clamped to the allocation; this is a regression introduced with K1.

Proof: `AravisSharp.Tests/RedTeam/ReadImagePartBoundsRedTeamTests.cs`, a 16-byte buffer
whose private fields are forged with the 0.8.36 LP64 layout (checked before writing:
allocated size, part count, data pointer, and the getters read back the forged values):

- `ReadImage_PartSizeLargerThanTheBuffer_DoesNotHandOutMemoryPastIt` (part 0 declares
  64 bytes, 8×8 Mono8): the view ends 48 bytes past the buffer.
- `ReadImage_PartOffsetPlusSizePastTheReceivedData_DoesNotHandOutMemoryPastIt` (offset 8,
  size 16, 4×4 Mono8): the view ends 8 bytes past the buffer.

Both fail with the Skip removed ("the view extends past the buffer's memory"), on the copy;
the reader measures pointers and never reads the forged memory.

Suggestion: bound the payload by what the buffer holds. Under the same lease read
`arv_buffer_get_data` (start, `received_size`), require `start <= partPtr <= start + received`
and use `min(partSize, start + received - partPtr)` as the payload length; otherwise throw
`InvalidOperationException`. Unskip the two tests. Optionally report the GenDC
`size`/`width` slips upstream (a decider gate, not done here).

### Notes (not defects against the spec, no test)

- Low: a buffer whose part 0 is not an image (payload JPEG/H264/… with stale parts, or a
  part type other than 2D image) reaches `ReadImage` with format 0 from
  `arv_buffer_get_image_pixel_format` (which logs a GLib critical) and throws
  `NotSupportedException` "0 bits per pixel", not an `InvalidOperationException` "no image".
  Same criticals as before #24 (the properties call the same getters). Suggestion: check
  `arv_buffer_get_payload_type` / `arv_buffer_get_part_data_type(0)` first and throw
  `InvalidOperationException`.
- Low: `FromPayload` rejects a 1-row image whose padding makes the stride exceed
  `int.MaxValue`, with the message "is larger than 2147483647 bytes" although the whole image
  is 1 byte. Matches its XML doc; unreachable on real cameras.
- `SaveToPgm` leaves an empty file when `ReadImage` throws (header-only before #24); already
  recorded in the spec's verification.

## Checked and found sound

- Differential fuzz (4000 random views, all 13 display formats, width/height 1-6, padding
  0-4, random tail): `ToGray8`/`ToRgb24`/`ToRgba32` equal an independent reference written
  from the base `8ed9306` semantics (packed copy, Mono scaling, swaps, bilinear demosaic with
  clipped window), the destination tail stays untouched, `ToRgb24` on RGBA/BGRA equals the
  RGB channels, and `ImageHelper.DemosaicBayer8` on the packed copy equals the padded
  `ToRgb24`. 0 mismatches.
- Constructor and `FromPayload` boundaries: wrap at 65536 × 32769, width × 3 above
  `int.MaxValue`, negative stride/padding, format 0, `default(ImageView)` in conversions and
  `GetRow`, overlap (whole and adjacent-but-disjoint): types and order as specified.
- Lifetime: one lease from the metadata to the end of the callback, native calls on
  `lease.Handle` only (K5); push takes its own reference (`Buffer.cs:77-105`), so a push or
  `Dispose` inside the callback cannot free the memory.
- `ImageHelper` public API unchanged; exception order (status, format, then `ReadImage`)
  unchanged; layouts map to the same ImageSharp pixel types as the base.

NON VÉRIFIÉ: RT-1 on real hardware (no GigE multipart or USB3 GenDC camera; shown by reading
the Aravis source and by forging a buffer); 32-bit processes (the forged layout is LP64, the
tests are `SixtyFourBitFact`); macOS and Windows.

## Pass 2: the fix round (`0c12ebd...2a5ecb3`)

Run in a copy of the worktree (no `bin/`, `obj/`, `aravis/`), net8.0 and net10.0, system
Aravis 0.8.36. No camera opened, `ARAVIS_TEST_DEVICE_ID` not set. Whole suite in the copy with
the tests below skipped: 656 passed, 21 skipped, 0 failed on each TFM.

### RT-1: closed as specified

Both `ReadImagePartBoundsRedTeamTests` pass, unskipped and unchanged. `Buffer.ViewOfPart` at
the edges, by reading and by the round's `ReadImageBoundsTests`: part equal to the data start
(accepted), equal to start + received (accepted, empty payload, then `FromPayload`'s "too few"
message), before the start or wrapped below it (`at < first`, refused), null part or null data
(refused), received size 0 (empty payload, refused by `FromPayload`), part or received size
above `int.MaxValue` (`Math.Min` in `ulong`, then capped; `FromPayload` refuses a whole image
above `int.MaxValue`). 32-bit: all arithmetic is `ulong` from `nuint`, no truncation
(NON VÉRIFIÉ by a run: no 32-bit runtime). ExtendedChunkData: GigE gives part 0 the whole
received size, chunks included (`arvgvstream.c:813-816`); the view slices to the whole image
(`ImageView` ctor, `_data.Slice(0, wholeImage)`), so chunk bytes never reach `Data`. The
payload-type list equals `arv_buffer_part_is_image` (`arvbuffer.c:36-55`); only 2D_IMAGE parts
are accepted, a documented decision (spec, after the verification table), so 3D and
confidence-map parts that worked before #24's round are now refused.

But the bound is only as good as `received_size`, see RT-2.

### RT-2, Medium: the received size is not bounded by the allocation either

`ViewOfPart` trusts `arv_buffer_get_data`'s size as readable memory. On the GigE multipart
path Aravis does not bound it: `_process_multipart_block` (`arvgvstream.c:589-624`) drops a
block only when it ends past the allocation, and otherwise adds its size to `received_size`
whatever its offset, so blocks sent at one offset under distinct packet ids are all counted
(duplicates of one packet id are ignored, :929-937). The number of packets the frame waits for
comes from the part sizes the leader declares (:285-298), and the frame closes as a success
once they all arrived (:808-811). A malformed or hostile device can therefore complete a frame
whose received size and part 0 size both exceed the allocation; `ReadImage` then hands out a
view past the buffer's memory, as in RT-1. Not a regression of #24: `GetData`, `CopyData`,
`ReadData` and `SaveRaw` read the same size (in the test below `GetData().Size` is 64 for a
16-byte buffer).

Proof: `RedTeam.ReadImageReceivedSizeRedTeamTests.ReadImage_ReceivedSizeLargerThanTheAllocation_DoesNotHandOutMemoryPastIt`
(16-byte buffer forged as multipart, part 0 8x8 Mono8 of 64 bytes, received size 64). Without
the Skip: fails, "the view extends 48 bytes past the buffer's allocation". Skipped in the
commit.

Suggestion: bound by the allocation as well. Aravis has no public getter for
`allocated_size`, and popped buffers are rewrapped from the handle (`Buffer.cs:64`), so the
binding would have to record the size it allocated (`Buffer(int)`, `Camera.cs:1848`) per
native handle, or refuse a received size above the payload size it configured. At least
document it as a residual risk; an upstream report to Aravis is a decision-maker gate.
NON VÉRIFIÉ on a real GigE multipart device (shown by reading the source and forging).

### RT-3, Low: the exports check the pixel format before the payload type

`SaveToPng`, `SaveToJpeg` and `SaveToPgm` read `buffer.PixelFormat` before `ReadImage`. On a
buffer that holds no image, `arv_buffer_get_image_pixel_format` answers 0 with a GLib critical
(which aborts the process under `G_DEBUG=fatal-criticals`), and the export throws
`NotSupportedException` for pixel format 0x00000000, where `ReadImage` throws
`InvalidOperationException` "holds no image" and the exports' docs promise
`InvalidOperationException` for a buffer with no image part. No file is written.

Proof: `RedTeam.ExportCheckOrderRedTeamTests.Export_NonImagePayload_ThrowsInvalidOperation_AsReadImage`
(png, jpeg, pgm; forged JPEG payload). Without the Skip: all three fail, actual
`NotSupportedException`. Skipped in the commit.

Suggestion: check the payload type (or let `ReadImage` run) before reading the pixel format,
e.g. read the format from the view inside the callback.

### Other observations, no test

- `ViewOfPart`'s message on a null part or null data prints `at - first` as an offset, i.e. a
  raw address or its negation: misleading, harmless.
- `SaveToPgm` now creates the file inside the callback: every refusal comes before it, so a
  refused buffer leaves no file (and an existing file is no longer truncated). An I/O error
  midway (disk full) still leaves a partial file, as before #24, and the buffer stays held for
  the whole disk write, delaying a concurrent `Dispose`. NON VÉRIFIÉ by a run.
