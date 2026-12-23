# Bounding the buffer data accessors by the allocation (#28)

Level: complete (critical zone `interop`: native memory reads). Spec frozen at gate 1; any later
change is a dated addendum at the end of this document.

## Premises checked on `origin/main` `4fd2d03`

- Aravis does not cap `received_size` by the allocation on GigE multipart: `_process_multipart_block`
  drops a block only when it ends past `allocated_size` (`aravis/src/arvgvstream.c:610-620`), then
  adds its size to `received_size` whatever its offset (`:622`). Confirmed (submodule at 0.8.36).
  The bound below does not depend on the transport: it also covers USB3, which sets the received
  size from the bytes transferred (`arvuvstream.c:327`).
- Aravis has no public getter for the allocated size (`allocated_size` is in `ArvBufferPrivate`).
  Confirmed.
- Every accessor trusts the received size: `GetData` (`AravisSharp/Buffer.cs:267-279`), and through
  it `GetDataSpan` (`:329-339`), `CopyDataTo` (`:297-314`), `ReadData` (`:496-504`), hence `CopyData`
  (`:291`) and `ImageHelper.SaveToRawFile`; `ReadImage` bounds part 0 by the received size
  (`ViewOfPart`, `:468-486`). Confirmed: no other reader of `arv_buffer_get_data`,
  `arv_buffer_get_image_data` or part data in `AravisSharp/`.
- The red-team test `AravisSharp.Tests/RedTeam/ReadImageReceivedSizeRedTeamTests` is skipped (RT-2,
  `docs/revues/REDTEAM_imaging-seam_2026-12-16.md:131-155`). Confirmed.
- Where native buffers come from: `Buffer(IntPtr)` / `Buffer(int)` allocate with
  `arv_buffer_new_allocate` (`Buffer.cs:34-50`); `Stream.PushBuffer(Buffer)` (`Stream.cs:394`) is the
  only push of the binding, and `Camera.AcquireSingleFrame` pushes a `new Buffer(payload)`
  (`Camera.cs:1848`); popped buffers are rewrapped from the handle (`Buffer.FromOwnedHandle`,
  `Buffer.cs:60-65`; `Stream.cs:482`, `:497`). No public API wraps a native buffer the binding did
  not allocate. Only a test pushes one natively (`StreamFinalizationDuringPopTests.cs:260`, never
  read).

## Definitions

- **Allocated size**: the size the binding passed to `arv_buffer_new_allocate` for this native
  buffer.
- **Known / unknown**: a buffer's allocated size is known when the binding allocated it, whichever
  wrapper (the allocating one, or one rewrapped after a pop) looks at it; unknown otherwise.
- **Received size**: the size `arv_buffer_get_data` reports.
- **Over-received**: received size > allocated size.

## Behaviour

1. **Recording.** When `Buffer(IntPtr)` allocates, it attaches the allocated size to the native
   object itself (GObject data), so that it travels with the buffer through push and pop and dies
   with it. A wrapper reads it once, when it is created.
2. **Bound.** `GetData`, `GetDataSpan`, `CopyData`, `CopyDataTo`, `ReadImage` and the internal
   `ReadData` (so `ImageHelper`'s exports) check the received size against the allocated size,
   under the same lease as the read, before any byte is read or written.
3. **Over-received** (Q1): the accessor **refuses** with `InvalidOperationException`, whose message
   names both sizes. Nothing is handed out, copied or written (`CopyDataTo` leaves the destination
   untouched). Received size equal to the allocation is accepted.
4. **Unknown allocated size** (Q2): the accessor **refuses** with `InvalidOperationException`.
5. **Part sizes declared in the leader.** Once the received size is within the allocation,
   `ViewOfPart` keeps its RT-1 rule: part 0 must start inside the received data and only its bytes
   inside the received data are read. Every byte `ReadImage` hands out is therefore inside the
   allocation, whatever size the leader declares for the part. No new rule for parts.
6. **XML docs.** The "#28 residual risk" notes go; each accessor documents the refusal under
   `<exception cref="InvalidOperationException">`. CHANGELOG entry under Unreleased.

## Exposure that remains (stated honestly)

- A native buffer the binding did not allocate never reaches a wrapper through the public API
  today. If one did (a future API, native code pushing into the binding's stream), Q2 makes it
  refused, not trusted.
- The bound is the allocation the binding asked for. It does not make the bytes correct: an
  over-received frame is refused, but a device that repeats blocks without exceeding the
  allocation still yields a `Success` frame with wrong content. That is Aravis's accounting and
  stays as it is (possible follow-up: an upstream report, alex's decision).
- Not checked on a real GigE multipart device (forged buffers, as RT-1 and RT-2): NON VÉRIFIÉ on
  hardware.

## Rejected options

- Reading `ArvBufferPrivate.allocated_size` at its 0.8.36 offset: private ABI, and the resolver can
  fall back to a system libaravis of another version (`AravisLibrary.GetProbeOrder`).
- A managed table keyed by native pointer: the address is reused once the buffer is freed, while
  the stream may hold it past every wrapper; a stale entry would give a wrong bound.
- Truncating to the allocation (Q1): silently hands out a frame Aravis miscounted.
- Refusing a received size above the configured payload size: the payload size changes with the
  camera settings, the allocation does not.

## Acceptance criteria

- **AC-1**: `ReadImageReceivedSizeRedTeamTests` passes without its `Skip`. Its final assertion is
  unchanged. Q3: its setup line `buffer.GetData()` (which now refuses) reads the received size
  natively instead. Must not happen: a view extending past the allocation.
- **AC-2**: on a forged over-received buffer (received = allocated + 1, and 4 × allocated),
  `GetData`, `GetDataSpan`, `CopyData`, `CopyDataTo` and `ReadImage` each throw
  `InvalidOperationException` naming both sizes; `CopyDataTo`'s destination is left untouched and
  `ReadImage`'s callback is never called. Must not happen: a pointer, span, array or view past the
  allocation.
- **AC-3**: received size equal to, and below, the allocation: each accessor behaves as before
  (same size, same bytes). The whole fake-camera suite stays green on net8.0 and net10.0.
- **AC-4**: the allocated size survives a stream round trip: a buffer pushed to a fake-camera
  stream and popped (new wrapper) is known, and refused once forged over-received. Must not
  happen: a popped buffer treated as unknown.
- **AC-5**: a native buffer the binding did not allocate (`arv_buffer_new_allocate` wrapped by
  `FromOwnedHandle`): each accessor refuses with `InvalidOperationException`. Must not happen: its
  received size trusted.
- **AC-6**: the new P/Invoke declarations pass the header prototype and interop pin tests; no
  GObject reference is added or lost (lease and ownership tests green).

## Questions for gate 1

- **Q1, over-received: refuse or truncate?** Recommended: refuse (`InvalidOperationException`, as
  `GetData` already does above `int.MaxValue` and `ReadImage` for a short part). Truncating would
  hand out a frame Aravis miscounted, a silent fallback.
- **Q2, unknown allocated size: refuse or trust?** Recommended: refuse. No public path produces one
  today, so refusing costs no user anything and keeps the critical zone fail-closed.
- **Q3, RT-2 test setup.** The red-team test reads `buffer.GetData()` to check the forged received
  size (line 35-36); with Q1 that call throws. Recommended: read it with `arv_buffer_get_data`
  instead, the final assertion untouched (the same change in the `ForgedBuffer` fixture, `:82-84`).
  The workflow lets the implementer only remove the `Skip`: this needs alex's approval.
- **Q4, mechanism.** Recommended: GObject data (`g_object_set_data` / `g_object_get_data`, new
  P/Invoke in `GLibNative`, key `"aravissharp-allocated-size"`, value size + 1 so that 0 means
  absent), read once per wrapper. Lifetime exact, thread-safe in GLib, no table to clean.

## Plan (thin slices, one implementer, TDD)

1. Tests red: AC-2, AC-4, AC-5 in `AravisSharp.Tests/BufferAllocationBoundTests.cs`; `ForgedBuffer`
   reads the received size natively; RT-2 setup per Q3 and `Skip` removed. Commit `test(interop)`.
2. `GLibNative.g_object_set_data` / `g_object_get_data` with header prototypes; `Buffer` records the
   size in `Buffer(IntPtr)`, reads it in `FromOwnedHandle`, keeps it in a field.
3. One private check, `BoundedData(lease)`, used by `GetData` (hence `GetDataSpan`, `CopyDataTo`,
   `ReadData`) and `ReadImage` (received size passed to `ViewOfPart` after the check). Commit
   `fix(interop)`.
4. XML docs, CHANGELOG, `AravisSharp.Tests/README.md`. Commit `docs(docs)`.

## Gate 1 (17.12.2026)

alex approved the spec and the plan as written, Q1-Q4 as recommended: an over-received buffer and a
buffer of unknown allocated size are refused with `InvalidOperationException`; the RT-2 test and
the `ForgedBuffer` fixture read the received size with `arv_buffer_get_data`, the final assertion
unchanged; the allocated size is GObject data on the native buffer. No council: no question left
open.

## Addendum A: RT-4 tracked separately (2026-12-23, alex)

The red team found no defect in the bound. Its one High finding, RT-4, was already present on
`main`: `new Buffer(size)` aborts the process when `g_malloc` cannot provide the memory. alex
decided to track it in a separate issue, #34, and to integrate #28 with it open; the RT-4 test
stays skipped with that issue in its reason.
