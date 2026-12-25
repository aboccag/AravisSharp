# A buffer that cannot be allocated throws instead of aborting (#34)

Level: complete (critical zone `interop`: ownership of native memory). Spec frozen at gate 1; any
later change is a dated addendum at the end of this document.

## Premises checked on `origin/main` `4507c61`, submodule at 0.8.36

- `Buffer(IntPtr)` passes any non-negative size to `arv_buffer_new_allocate`
  (`AravisSharp/Buffer.cs:47-50`), which calls `arv_buffer_new_full (size, NULL, NULL, NULL)`, hence
  `g_malloc (size)` (`aravis/src/arvbuffer.c:97,140`). Confirmed: the native call with 2^63 - 1 bytes
  ends the process with exit code 134 (Linux x64, default overcommit). The `AravisException`
  "Failed to allocate buffer" (`Buffer.cs:54`) cannot be reached that way.
- `Camera.AcquireSingleFrame` allocates through the same constructor, capped at `int.MaxValue`
  (`Camera.cs:1848`). It is the only allocation inside the library.
- **`g_free` can be the native destroy function.** `arv_buffer_new_full` takes a `user_data` and a
  `GDestroyNotify`, `void (*)(gpointer)`, the prototype of `g_free`. `arv_buffer_finalize` calls it
  once with `user_data` (`arvbuffer.c:973-974`), and leaves preallocated data alone (`:967`). Tried
  natively: with `user_data` = the data pointer, the memory is unmapped when the last reference goes.
- Two traps, both tried natively:
  - `user_data` must be the data pointer. When it is NULL, the destroy function is not called and
    the memory leaks.
  - `g_try_malloc (0)` returns NULL, which is not a failure. `arv_buffer_new_full (0, NULL, NULL,
    NULL)` gives the same empty buffer as today.
- Nothing else in Aravis reads `is_preallocated` or the user data, and the binding does not import
  `arv_buffer_get_user_data`. Streams use only the data pointer and the allocated size, which
  `arv_buffer_new_full` sets in the same way.

## Options

| | A. `g_try_malloc` + `g_free` (recommended) | B. `NativeMemory.Alloc` + callback |
|---|---|---|
| Failure | returns NULL, the constructor throws | throws `OutOfMemoryException` |
| Freed by | `g_free`, native code given directly to Aravis | `NativeMemory.Free`, which has no native pointer to hand out: a managed `[UnmanagedCallersOnly]` callback |
| Thread | any, no runtime involved | enters the runtime from whichever thread drops the last reference, the stream's or the finalizer's, and possibly while the process shuts down |
| Allocator | the one Aravis uses today | another one |

A also keeps allocation and release in one library: both functions come from the GLib that the
binding's resolver loads, so they match even if Aravis were linked to another copy.

## Behaviour

1. **Allocation.** For a size above 0, `Buffer(IntPtr)` allocates with `g_try_malloc`, then calls
   `arv_buffer_new_full (size, data, data, g_free)`. For 0 it calls `arv_buffer_new_full (0, NULL,
   NULL, NULL)`.
2. **Refusal.** When `g_try_malloc` returns NULL, the constructor throws (type: Q1) with the size in
   the message. No native object is created.
3. **Ownership.** From the return of `arv_buffer_new_full`, the native buffer owns the memory and
   frees it when its last reference goes, whoever drops it. If that call throws or returns NULL, the
   constructor frees the memory itself.
4. **`g_free` pointer.** Read once with `NativeLibrary.GetExport` on the library that
   `AravisLibrary.ResolveDllImport` returns for `glib-2.0`, with the runtime's default lookup as
   fallback, as for a P/Invoke. It is resolved before the allocation, so that a failure there leaks
   nothing.
5. **Unchanged.** The allocated size recorded for #28, the negative-size check, the public API.

## Exposure that remains

- **Overcommit.** Linux can grant memory it does not have. A large size that is granted can still get
  the process killed when the frame is written. No allocator call can detect that.
- **Small GLib allocations.** `g_object_new` and `g_new0` inside Aravis still abort when the system
  has no memory left at all.
- **Other allocations of Aravis**, such as its packet buffers, are not covered.
- **Windows and macOS**: only what the branch CI runs will be verified there.

## Acceptance criteria

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | `BufferAllocationAbortRedTeamTests` passes without its `Skip`, assertions unchanged | the process aborts |
| AC-2 | The memory is freed exactly once, by `g_free`, with the pointer `g_try_malloc` returned: on dispose, on finalization, and when a stream releases the buffer | a leak, a second release, another allocator |
| AC-3 | `BufferAllocationBoundTests` passes unchanged; the native allocated size equals the size asked for | a buffer of the binding treated as unknown |
| AC-4 | `new Buffer(0)` still gives a usable, disposable buffer with a known size of 0 | size 0 reported as a failed allocation |
| AC-5 | New imports pass the header and lease checks; `dotnet pack` passes without a new suppression; suite green on net8.0 and net10.0 | a public API change, a NuGet dependency |

**Proof of AC-2** (64-bit, layout already used by `ForgedBuffer`): the test checks that the buffer's
destroy function is `g_free` and its user data is the data pointer. It then replaces the function
with one that records the call and forwards to `g_free`, and counts one call on each of the three
paths.

## Questions for gate 1

- **Q1, exception type.** Recommended: `AravisException`, with the size in the message. The
  constructor already meant to throw it, `AcquireSingleFrame` documents it for a failed native call,
  and an application that handles camera errors catches it when a faulty camera reports an absurd
  payload. The alternative is `OutOfMemoryException`, the .NET convention for a failed allocation,
  which many handlers let through on purpose.
- **Q2, allocator.** Recommended: option A.

No council is planned unless a question stays open after gate 1, as for #28.

## Plan (one implementer, TDD)

1. Red, `test(interop)`: remove the `Skip` of RT-4; add `BufferMemoryOwnershipTests` (AC-2, AC-4).
2. Green, `fix(interop)`: import `g_try_malloc` (internal) and `arv_buffer_new_full` (internal), add
   the `g_free` pointer to `GLibNative`, change `Buffer(IntPtr)`. In `LeaseCoverageTests`, add
   `g_try_malloc` to the functions that take no object, and update the reason and count of the
   constructor's entry.
3. `docs(docs)`: XML documentation of both constructors and of `AcquireSingleFrame`,
   `CHANGELOG.md` (Fixed), `AravisSharp.Tests/README.md`.
4. Reviews (OCR, C#, silent failures, tests), red team, devil's advocate, branch CI, local merge.

## Gate 1 (25.12.2026)

alex approved the spec and the plan as written, Q1 and Q2 as recommended: a refused allocation
throws `AravisException` with the size in its message, and the memory comes from `g_try_malloc` and
is freed by `g_free`. No council: no question left open.

## Addendum A: after the reviews (25.12.2026)

- The setup of the RT-4 test changes beyond its `Skip`: its child process runs `dotnet test` in
  English, because the test looks for the text "Passed!", which is localised (devil's advocate, A1).
  Its comment says it describes the code before the fix. The assertions are unchanged.
- Q1 and an absurd payload size: `Camera.GetPayloadSize` is a `uint`, so at most 4 GiB, which a
  64-bit machine usually grants. The refusal concerns a machine short of memory or a size the
  application computes. The decision on the exception type stands.
