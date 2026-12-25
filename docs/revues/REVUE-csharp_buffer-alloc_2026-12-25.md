# C# review: refused buffer allocation (#34)

Range `4507c61...242ea17`, spec `docs/buffer-allocation-failure-spec.md`. Trials ran in a scratch
copy, on Linux x64 with the system libaravis 0.8.36 (file name) of `/usr/local/lib` and the fake camera.

**Verdict: no Critical or High finding. The interop change is sound; one Medium (documented
behaviour of `AcquireSingleFrame`) to settle before integration.**

## OCR

`ocr delegate preview --from 4507c61 --to HEAD` ran in delegation mode only: 7 files kept of 10.

- Kept: `AravisSharp/Buffer.cs`, `AravisSharp/Camera.cs`, `AravisSharp/Native/AravisNative.cs`,
  `AravisSharp/Native/GLibNative.cs`, `AravisSharp.Tests/BufferMemoryOwnershipTests.cs`,
  `AravisSharp.Tests/LeaseCoverageTests.cs`,
  `AravisSharp.Tests/RedTeam/BufferAllocationAbortRedTeamTests.cs`.
- Excluded (`unsupported_ext`), read by hand: `AravisSharp.Tests/README.md`, `CHANGELOG.md`,
  `docs/buffer-allocation-failure-spec.md`.
- Rules: requested for the three interop files; they got the generic default group. The skill's
  auto-fix step was not applied (review only).

## Findings

### Medium

**M1. `AcquireSingleFrame` throws `OverflowException`, not `AravisException`, for a payload above
2 GiB.** `AravisSharp/Camera.cs:1849`, documentation at `:1838-1841`, `CHANGELOG.md:205-210`.

- Evidence (by reading): `GetPayloadSize()` returns a `uint`; `checked((int)GetPayloadSize())`
  throws before the `Buffer` constructor runs. The cast is older than this change, but the new text
  is not accurate: the changelog gives "an absurd payload size reported by a faulty camera" as the
  example and says `AcquireSingleFrame` allocates the same way, and Q1 of the spec chose
  `AravisException` so that an application handling camera errors catches that case. The most absurd
  payloads escape that handler, with an exception that is not documented.
- Suggestion: `new Buffer(new IntPtr((long)GetPayloadSize()))`, which sends every payload through
  the new refusal path on 64-bit. On a 32-bit process that `IntPtr` constructor still overflows
  above `int.MaxValue`, so convert that case to `AravisException`. Or keep the cast and document
  `OverflowException`. The first changes behaviour beyond the frozen spec: it needs an addendum.

### Low

**L1. The release on a failed native creation is not tested.** `AravisSharp/Buffer.cs:92-103`.
Removing the `g_free(data)` of the `finally` leaves the 15 buffer tests I ran green. The code is
correct by reading, and the path needs `arv_buffer_new_full` to be missing or to return NULL, which
the 0.8.36 source never does (`g_object_new` aborts instead). Suggestion: accept it and say so
under AC-2, rather than add a seam for it.

**L2. The red-team test's summary describes the old code in the present tense.**
`AravisSharp.Tests/RedTeam/BufferAllocationAbortRedTeamTests.cs:7-18` still says that the
constructor calls `arv_buffer_new_allocate`, kills the application and has an unreachable branch.
The test now runs and proves the opposite. Suggestion: past tense, "fixed by #34".

## Checked, no finding

- **Signatures.** `arv_buffer_new_full (size_t, void *, void *, GDestroyNotify)` and
  `g_try_malloc (gsize)` match the imports; `g_free` has the `GDestroyNotify` prototype. Both
  imports are internal: no public API added.
- **Ownership.** `arv_buffer_finalize` (`arvbuffer.c:959-977`) leaves preallocated data alone and
  calls the destroy function once with the user data. `is_preallocated` is read nowhere else in
  `aravis/src`; streams use `data` and `allocated_size`, set as before. `g_free` is resolved before
  the allocation; no path frees twice. After creation, the safe handle owns the object if a later
  step of the constructor throws.
- **Threads.** No managed code runs on release. The race on `_freeFunction` writes the same
  pointer-sized value twice.
- **Library resolution.** `FreeFunction` uses the resolver of the P/Invokes, whose handles are never
  freed, so the pointer stays valid. The fallback matches a P/Invoke: in a trial with a custom
  `AssemblyLoadContext`, `NativeLibrary.Load(name, assembly, null)` honoured both the
  `LoadUnmanagedDll` override and the `ResolvingUnmanagedDll` event, on .NET 10.
- **Tests.** 231 passed, 0 failed, 0 skipped on net10.0 (filter: Buffer, LeaseCoverage, Signature,
  Header). Mutations of `CreateNative`: NULL user data (4 failures), no destroy function (4), size 0
  treated as refused (1), other exception type (1) are caught; the fifth is L1.
- **README counts** agree with the diff: 5 tests added, 1 no longer skipped.

## NON VÉRIFIÉ

- Windows, macOS, Linux arm64, 32-bit processes: by reading only.
- net8.0, the whole suite, Release mode, `dotnet pack` and its API baseline: not run here.
- M1 was not reproduced with a camera reporting more than 2 GiB.
- Real cameras (USB3, GigE) and the overcommit case (memory granted, then missing).

## Disposition (25.12.2026, orchestrator)

- M1: the behaviour predates #34 and stays; `AcquireSingleFrame` now documents `OverflowException`
  above `int.MaxValue`, and the changelog states the limit.
- L1: accepted. Aravis 0.8.36 never returns NULL there, so the path cannot be reached in a test.
- L2: set aside. The workflow lets the implementer only remove the marker of a red-team test; its
  comment describes the code it was written against.
