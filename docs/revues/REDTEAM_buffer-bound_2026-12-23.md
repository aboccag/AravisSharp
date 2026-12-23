# Red team: buffer allocation bound (#28), 2026-12-23

Branch `claude/fix-28-buffer-bound-604c63` (head `730df37` when the review started), against
`origin/main`. Spec: `docs/buffer-allocation-bound-spec.md` (Gate 1, 17.12.2026). The source was not
modified. The only test added is RT-4, commit `c7b0de0`.

## Expectations (written after the spec, before the implementation)

What must hold:

1. Every public path that hands out native bytes (`GetData`, `GetDataSpan`, `CopyData`, `CopyDataTo`,
   `ReadImage`, and `ImageHelper.SaveToRawFile` / `SaveToPgm` / `SaveToPng` through `ReadData` /
   `ReadImage`) checks the received size against a recorded allocation, under the lease of the read,
   before any byte is read or written (files included).
2. The record is set at the single allocation point (`Buffer(IntPtr)`), survives push and pop
   (GObject data), is read once per wrapper, and cannot be forged or lost through the public API.
3. A wrapper of a buffer the binding did not allocate is refused (fail-closed).
4. The size arithmetic holds at 0, `int.MaxValue`, above `int.MaxValue`, and in the `size + 1`
   encoding (wrap to 0 at `UIntPtr.MaxValue`).
5. The `ReadImage` view never goes past `start + received` (RT-1), so past the allocation.

Planned attacks: other wrapper constructors or native buffer sources (`arv_stream_create_buffers`,
callbacks, public handles); a key collision or overwrite; `size + 1` overflow; huge sizes; check order
in `CopyDataTo` (destination untouched) and in the exports (no file written); a race of push or
Dispose with a read; part offset and size past the received data; Aravis code that changes
`allocated_size` or `data` after allocation; misleading messages.

## Findings

### High

**RT-4: `Buffer(IntPtr)` aborts the process on a size `g_malloc` cannot provide.** Pre-existing:
`origin/main` has the same constructor. It is in the code #28 touches, and the new comment relies
on the abort.

- `AravisSharp/Buffer.cs:47-62`: any non-negative size goes to `arv_buffer_new_allocate`. That calls
  `g_malloc` (`aravis/src/arvbuffer.c:97`), which never returns NULL: a failed allocation calls
  `g_error` and aborts. The `"Failed to allocate buffer"` branch (`:52-55`) can never be reached. The
  new comment (`:57-58`) says "g_malloc aborts first".
- Proof: `AravisSharp.Tests/RedTeam/BufferAllocationAbortRedTeamTests.cs`, test
  `Buffer_SizeTheMachineCannotAllocate_Throws_ProcessSurvives` (it runs the allocation in a child
  test host). With the Skip removed, net8.0 gave `Failed: 1`, and the child reported
  `Test host process crashed : (process:85830): GLib-ERROR **: ... gmem.c:106: failed to allocate
  9223372036854775807 bytes`. A console probe gave exit 134 (`Aborted (core dumped)`). The Skip is
  back in place, and RedTeam is green on net8.0 and net10.0 (12 passed, 1 skipped each).
- Reach: an application that sizes the buffer from a device value
  (`new Buffer(new IntPtr((long)payloadSize))`) crashes when the camera declares an absurd payload.
  `Camera.AcquireSingleFrame` caps the size at `int.MaxValue` (`checked((int)...)`, `Camera.cs:1848`).
  At 2 GiB, the allocation succeeded on this machine (overcommit), so that path is not affected here.
  NON VÉRIFIÉ on Windows/macOS, and on Linux with `vm.overcommit_memory=2`.
- Suggestion: allocate on the managed side and hand the memory over with a destroy notify. Use
  `NativeMemory.Alloc` (it throws `OutOfMemoryException`) with `arv_buffer_new_full(size, data, data,
  free)`, which needs a new P/Invoke plus header and pin tests. The other option is `g_try_malloc`
  with `arv_buffer_new_full`. Either way, keep recording the size given. A plain size cap would only
  move the threshold. The issue predates #28: track it separately if alex wants.

### Medium

None found.

### Low

None found that calls for a test. Observations:

- **L-1 (NON VÉRIFIÉ, outside #28):** if `gobject-2.0` resolves to a different libgobject from the
  one libaravis links against, `g_object_set_data` fails its `G_IS_OBJECT` check silently (only a
  GLib critical). The allocating wrapper still works, because `_allocatedSize` is set directly, but
  the popped wrapper refuses the buffer with "AravisSharp did not allocate it", which is misleading.
  In that setup `g_object_ref` / `unref` break as well, so this adds no new failure mode. Today Linux
  bundles only libaravis.
- **L-2 (NON VÉRIFIÉ, pre-existing, documented misuse):** `ReadImage` on one thread while another
  thread pushes the same buffer. On GigE multipart, the stream thread can call
  `arv_buffer_set_n_parts` → `g_realloc_n` / `g_free` on `priv->parts` (`arvbuffer.c:932-946`) while
  `arv_buffer_get_image_data` reads `parts[0]`. The lease keeps the buffer alive but not the parts
  array. The docs already say not to push a buffer that is still being read. The #28 bound is not
  affected: the received size is read and checked once, and the view is bounded by that value.

## Attacks that failed (the change holds)

- **Every data accessor is bounded.** `GetData` checks before the `int.MaxValue` test
  (`Buffer.cs:307-309`). `GetDataSpan`, `CopyDataTo`, `ReadData` (so `CopyData` and
  `SaveToRawFile`) go through `GetData`. `ReadImage` checks after reading the received size, under
  the same lease, before `ViewOfPart` (`:459-463`). `CopyDataTo` checks before touching the
  destination, and the allocation refusal comes before the "destination too small" one. The exports
  create the file only after `ReadData` / `ReadImage` return (`ImageHelper.cs:22, 46-48, 141`). The
  other public members of `Buffer` (`Status`, `Width`, …, `GetImageRegion`) read metadata only.
- **Wrapper sources.** `FromOwnedHandle` is internal, and only the pops use it
  (`Stream.cs:482, 497`). Nothing calls `arv_stream_create_buffers`. No stream handle is public, so a
  raw `arv_stream_push_buffer` from user code cannot reach a binding stream. `Buffer` has no virtual
  member and no public handle constructor. `g_object_set_data` is internal.
- **Record lifetime.** In Aravis, `allocated_size` and `data` are written only in
  `arv_buffer_new_full` and in finalize (`arvbuffer.c:84-97, 965-970`), so the recorded size cannot
  go stale while a wrapper holds a reference. The fake stream and the fake camera never exceed the
  allocation (`arvfakecamera.c:530-560`, `arvfakestream.c:88`). The key is a quark, a copy that GLib
  keeps. Aravis itself sets no data on buffers.
- **Arithmetic.** `Buffer(0)`: `g_malloc(0)` gives NULL data, and every accessor returns empty
  without refusing (probe: `zero ok 0 0 span=0 copy=0`). `Buffer(int.MaxValue)` and a 3 GiB buffer
  allocate and record correctly (probe). `size + 1` would wrap only at `UIntPtr.MaxValue`, which the
  allocation can never reach (see RT-4). A received size above `int.MaxValue` but within the
  allocation is refused by the existing "too large" check. `ViewOfPart` caps the view at
  `int.MaxValue`.
- **ReadImage part offsets.** A part pointer below the data start, or past `start + received`, is
  refused. The part size is capped by `received - offset`, so with received ≤ allocated the view
  stays inside the allocation (RT-1 tests green).
- **Concurrency.** `Dispose` or push during a read: the lease holds the buffer, and the check and the
  read use one value of the received size. `_allocatedSize` is `readonly`.
- **Existing suites.** RedTeam, `BufferAllocationBoundTests`, `PInvokeHeaderTests` and
  `InteropPinTests` (with `ARAVIS_SOURCE_DIR`): 43 passed, 0 failed on net8.0 and net10.0. The whole
  suite was not run: NON VÉRIFIÉ here.

## Not verified

- Real GigE multipart over-received frames: forged only, as in the spec.
- RT-4 on platforms other than Linux x64 with default overcommit.
- L-1 and L-2: reasoning only.
