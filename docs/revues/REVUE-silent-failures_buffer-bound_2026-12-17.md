# Silent-failure review: buffer allocation bound (#28)

Date: 17.12.2026. Branch `claude/fix-28-buffer-bound-604c63`, diff `origin/main...HEAD`
(commits ef5e302..093a92f). Spec: `docs/buffer-allocation-bound-spec.md` (gate 1, Q1-Q4 as recommended).

## Verdict

No High finding. The change does not swallow an error and falls back silently on no path: every
accessor the spec names (`GetData`, `GetDataSpan`, `CopyData`, `CopyDataTo`, `ReadData`,
`ReadImage`) and every `ImageHelper` export (`SaveToRawFile`, `SaveToPgm`, `SaveToPng`) refuses an
over-received buffer and a buffer of unknown allocated size with `InvalidOperationException`,
before any data byte is read, and no file is created. The gaps are in documentation and test
precision.

## What was checked

- Read: `AravisSharp/Buffer.cs` (whole), `AravisSharp/Native/GLibNative.cs` (diff),
  `AravisSharp/Utilities/ImageHelper.cs:1-140`, `CHANGELOG.md` (diff), the tests of the diff.
- Every reader of buffer data in `AravisSharp/`: `grep` finds `arv_buffer_get_data` and
  `arv_buffer_get_image_data` only in `Buffer.cs`; no chunk accessor (`arv_buffer_get_chunk_data`,
  chunk parser), no GenDC accessor is bound. Every `new Buffer` / `FromOwnedHandle` in
  `AravisSharp/` goes through `Buffer(IntPtr)` (`Camera.cs:1848`) or a pop (`Stream.cs:482`, `:497`),
  so no legitimate path yields an unknown size.
- Aravis 0.8.36 sources (main checkout's submodule, read only): `arv_buffer_get_image_width`,
  `get_part_data_type`, `get_image_data` read `priv->parts[]` metadata, not data bytes
  (`arvbuffer.c:551-559`, `:697-701`, `:784`, `:866`), so the checks `ReadImage` makes before
  `EnsureWithinAllocation` read no data byte. `allocated_size` is set only at construction and
  finalize (`arvbuffer.c:84`, `:970`): the recorded size cannot go stale while the object lives.
- Experiments, in a copy of the worktree in the scratchpad (no write in the worktree):
  - `BufferAllocationBoundTests` + `ReadImageReceivedSizeRedTeamTests` on net8.0: 8/8 passed,
    native library loaded (the fake-camera round trip took 1 s, so the tests did not return early).
  - A scratch theory, `ImageHelper.SaveToRawFile` / `SaveToPgm` / `SaveToPng` on a forged buffer
    over-received (16 allocated, 64 received) and on one the binding did not allocate: 6/6 throw
    `InvalidOperationException`, no file left. Messages observed:
    "The buffer received 64 bytes, more than the 16 bytes allocated for it: Aravis miscounted the
    frame." and "The buffer's allocated size is unknown (AravisSharp did not allocate it), so its
    received size of 16 bytes cannot be checked against it."
  - `PInvokeHeaderTests` on net8.0: `EveryDeclaration_MatchesItsCPrototype` **skipped** locally
    (no GLib/Aravis headers; it skips only outside CI by design).
- NON VÉRIFIÉ: net10.0 run; the whole suite; any real GigE multipart device (as the spec says);
  the header prototype check of the two new GLib imports (CI only, see L5).

## Findings

### Medium

**M1. The `ImageHelper` exports do not document the new refusal.**
`AravisSharp/Utilities/ImageHelper.cs:11-14`, `:28`, `:63`.
Evidence: `SaveToPgm` and `SaveToPng` list their `InvalidOperationException` causes as a closed
enumeration ("The buffer status is not success, its image lies outside its data, or it holds less
than a whole image"); neither the over-received nor the unknown-size refusal is in it.
`SaveToRawFile` has no `<exception>` at all, though it now throws through `CopyData` (verified by
experiment). Meanwhile `CHANGELOG.md` states "the exports of `ImageHelper` now check the received
size ... and throw `InvalidOperationException`". The refusal happens; the public documentation a
caller reads to decide what to catch says it does not. Spec item 6 names only the accessors, so
this is a gap of the spec as much as of the implementation.
Suggestion: add to both `InvalidOperationException` lists "the received size exceeds the size the
binding allocated for the buffer, or the buffer was not allocated by the binding (see
`Buffer.GetData`)"; give `SaveToRawFile` `<exception>` entries (status not success; the #28
refusal; no file is created in either case).

### Low

**L1. "The message names the sizes" is not true of the unknown-size refusal.**
`AravisSharp/Buffer.cs:300-303`, `:330-333`, `:424-425` (docs) vs `:565-567` (message).
Evidence: the unknown-size message names only the received size (observed above). The CHANGELOG
says "naming both sizes" for the over-received case only, which is correct.
Suggestion: "The message names the received size, and the allocated size when it is known."

**L2. The tests of the unknown-size refusal and of RT-2 accept any `InvalidOperationException`.**
`AravisSharp.Tests/BufferAllocationBoundTests.cs:189-192`, `:92`;
`AravisSharp.Tests/RedTeam/ReadImageReceivedSizeRedTeamTests.cs:51-54`.
Evidence: AC-5 asserts `thrown is InvalidOperationException` only. For `ReadImage` the bound is the
last of six `InvalidOperationException` checks (status, no part, payload type, then the bound, then
part outside data / short image in `ViewOfPart`): if a later change to `ForgedBuffer` broke the
status or the part, the test would stay green with the bound removed for `ReadImage`. (The
`EveryAccessor_OverReceived` test does check the message, so the over-received bound is pinned;
RT-2's assertion is frozen by the spec, Q3.)
Suggestion: in AC-5, assert the message contains "allocated size is unknown"; in
`ReadImage_OverReceived_NeverCallsTheReader`, assert both sizes as the sibling test does.

**L3. The new tests report Passed, not Skipped, when libaravis is missing.**
`AravisSharp.Tests/BufferAllocationBoundTests.cs:44-45`, `:65-66`, `:83-84`, `:110-111`,
`:132-133`, `:182-183`.
Evidence: `[SixtyFourBitFact]` skips only on 32-bit; the body then `return`s when
`NativeTestEnvironment.IsAravisAvailable` is false, so a machine without the native library counts
seven green tests that ran nothing. Pre-existing pattern (`ReadImageRefusalTests`, the RedTeam
tests), copied here; CI installs Aravis, so CI is not affected.
Suggestion: a `[SixtyFourBitNativeFact]` that sets `Skip` for either reason (follow-up, not #28).

**L4. A refused Success buffer is easily lost from the stream pool; the docs do not say it can be
pushed back.**
`AravisSharp/Buffer.cs:300-303` (docs); callers
`AravisSharp.Examples/Examples/ContinuousAcquisitionExample.cs:100`,
`AravisSharp.Examples/Examples/GigEDiagnosticExample.cs:219` (push after `GetData`, no
`try/finally`); `docs/QUICKSTART.md:225`.
Evidence: an over-received frame has status `Success` (`arvgvstream.c:810-811`), so code that
checks `Status == Success` and then reads data now meets a new exception. In the examples it
escapes the loop (loud, not silent). In application code that catches per frame and continues,
the buffer is never pushed back: after as many over-received frames as there are buffers,
`PopBuffer` returns null on timeout with no further error, a silent stall far from its cause.
The wrapper stays usable (status, frame id, `PushBuffer` all work), but nothing says so.
NON VÉRIFIÉ on hardware (needs a faulty GigE multipart device).
Suggestion: one sentence in the `GetData` / `ReadImage` remarks: "The buffer itself stays valid:
push it back to its stream (or dispose it) as for any other frame." Optionally, in the examples,
push in a `finally`.

**L5. The two new GLib imports are checked against their C prototypes only in CI.**
`AravisSharp/Native/GLibNative.cs` (`g_object_set_data`, `g_object_get_data`).
Evidence: `PInvokeHeaderTests.EveryDeclaration_MatchesItsCPrototype` skipped locally (no headers).
By reading: `void g_object_set_data (GObject *object, const gchar *key, gpointer data)` and
`gpointer g_object_get_data (GObject *object, const gchar *key)` match `(IntPtr, LPUTF8Str,
IntPtr)` and `IntPtr (IntPtr, LPUTF8Str)`, Cdecl, from `gobject-2.0`. NON VÉRIFIÉ by the test.
Suggestion: none in code; confirm the CI run shows that test as passed, not skipped.

**L6. A frozen spec still calls RT-2 an open residual risk with its test skipped.**
`docs/imaging-seam-spec.md:301-307`, `:386`.
Evidence: those lines describe `ReadImageReceivedSizeRedTeamTests` as skipped and the risk as open;
both stopped being true with this branch. A reader of that spec is told the protection is absent.
Suggestion: a dated addendum line in that spec pointing to `docs/buffer-allocation-bound-spec.md`
(its frozen text unchanged).

### Information (no action)

- `Buffer(IntPtr)` (`Buffer.cs:57-61`): if `g_object_set_data` threw (missing entry point), the
  constructor would throw after allocating; the native buffer is released by the
  `GObjectSafeHandle` finalizer and the exception propagates. Not silent.
- Size + 1 encoding (`Buffer.cs:60`, `:92-93`): cannot wrap, since `ToUIntPtr` caps the size at
  `long.MaxValue` on 64-bit and `int.MaxValue` on 32-bit.
- The pre-existing `dataPtr == IntPtr.Zero && size > 0` → empty span / no-op branches
  (`Buffer.cs:349-352`, `:381-384`, `:549-551`) are now unreachable for a known buffer: a positive
  received size within a positive allocation implies `g_malloc` returned non-NULL.
- Ordering in `GetData` (`Buffer.cs:309-313`): the bound comes before the `int.MaxValue` check, and
  in `CopyDataTo` before the destination-length check, so an over-received buffer gets the #28
  message, not "Destination buffer is too small".
