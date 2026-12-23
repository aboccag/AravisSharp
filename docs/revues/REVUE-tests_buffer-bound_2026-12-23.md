# Test review: buffer allocation bound (#28), 23.12.2026

Reviewer: Claude, standing in for the `ecc:pr-test-analyzer` agent (not available in this session).
Scope: `git diff origin/main...HEAD` on `claude/fix-28-buffer-bound-604c63` (7 commits, head `730df37`),
against `docs/buffer-allocation-bound-spec.md` (AC-1..AC-6, gate 1 of 17.12.2026).

## Method

- Copy of the worktree (without `aravis/`, `bin/`, `obj/`, `.git`) in my scratchpad
  `/tmp/claude-1000/s/441703302029/scratchpad/wt`; every run with the scratchpad as current
  directory, `ARAVIS_TEST_DEVICE_ID` unset (fake camera only, no real camera opened),
  `ARAVIS_SOURCE_DIR` set to the repository's `aravis/` for the header tests. Nothing written in
  the worktree except this report.
- Baseline: whole suite, both TFMs.
- 18 mutants of `AravisSharp/Buffer.cs` (and 1 of `GLibNative.cs`), each in its own copy, run on
  net8.0 with the #28 tests and RT-2 (`BufferAllocationBoundTests|ReadImageReceivedSizeRedTeamTests`,
  8 tests); the reference-count and header mutants with the lifetime / lease / interop / header
  tests (143 and 25 tests).

## Baseline

| TFM | Passed | Failed | Skipped |
|---|---|---|---|
| net8.0 | 702 | 0 | 18 |
| net10.0 | 702 | 0 | 18 |

The 18 skips are hardware-only tests (USB3 bandwidth, GigE packet size, exposure auto, frame count)
and the four `StreamFinalizationDuringPopTests` skips; none is a #28 test. In a detailed run the 7
`BufferAllocationBoundTests`, RT-2 and `PInvokeHeaderTests.EveryDeclaration_MatchesItsCPrototype`
all show as Passed, and the mutants below prove they execute (they are not vacuous early returns).

## Mutation results (all 18 killed)

| # | Mutant (plausible wrong implementation) | Killed by |
|---|---|---|
| M1 | No bound in `GetData` (so none in GetDataSpan, CopyData, CopyDataTo, ReadData) | AC-2 every accessor, CopyDataTo untouched, AC-4, AC-5 |
| M2 | Bound in `GetData` but not in `ReadImage` | AC-2 every accessor, ReadImage never calls reader, AC-5, RT-2 |
| M3 | Off-by-one: `received >= allocated` refused | AC-3 whole allocation, AC-4 |
| M4 | Off-by-one: `received > allocated + 1` refused | AC-2 (both), CopyDataTo, ReadImage, AC-4 |
| M5 | Unknown allocated size trusted (check skipped) | AC-5 |
| M6 | Size lost after the round trip (`FromOwnedHandle` always unknown) | AC-4 |
| M7 | Unknown read as `ulong.MaxValue` (trusted) | AC-5 |
| M8 | `FromOwnedHandle` forgets the `- 1` | AC-4 |
| M9 | Constructor stores the size without `+ 1` | AC-4 |
| M10 | `ReadImage` checks after calling the reader | ReadImage never calls reader |
| M11 | `CopyDataTo` copies, then checks (in `finally`) | CopyDataTo destination untouched |
| M12 | `ReadImage` bound off by one (`received - 1`) | AC-2 every accessor, ReadImage never calls reader |
| M13 | Message names the received size only | AC-2 every accessor, AC-4 |
| M14 | Constructor never attaches the GObject data | AC-4 |
| M15 | `ReadImage` bounds the part size instead of the received size | AC-2 every accessor |
| M16 | Constructor keeps `allocated + 1` in its own field | AC-2 (three tests) |
| M17 | Extra `g_object_ref` in the constructor (leak) | 8 lifetime tests (`HandleLifetimeTests`, ReadImage release tests) |
| M18 | Extra `g_object_ref` in `FromOwnedHandle`, outside a lease | `EveryNativeCall_InTheLibrary_IsMadeUnderALease` + 4 ReadImage release tests |
| H1 | `g_object_get_data` declared returning `int` | `PInvokeHeaderTests.EveryDeclaration_MatchesItsCPrototype` |

A mutant declaring `g_object_set_data`'s value as `int` does not compile (the call passes `nint`).

## Per acceptance criterion

- **AC-1 — proven.** RT-2 runs unskipped and passes; the diff changes only its setup line
  (native `arv_buffer_get_data`, Q3) and the `Skip`; the final assertion is untouched. "Must not
  happen" (view past the allocation): M2 makes RT-2 fail.
- **AC-2 — proven.** Six accessors (GetData, GetDataSpan, CopyData, CopyDataTo, ReadData,
  ReadImage) × received = allocated + 1 and 4 × allocated, type and both sizes in the message
  (M13); CopyDataTo destination untouched (M11); ReadImage reader never called (M10). The "before
  any byte is read" ordering is proven for the two accessors that write or call back; for
  GetData / GetDataSpan / CopyData the throw itself means nothing is handed out.
- **AC-3 — proven.** Received = allocation and = half of it: same size, same bytes for every
  accessor, against a pattern written natively (M3 kills the equality edge). Whole suite green on
  net8.0 and net10.0 (table above).
- **AC-4 — proven, for GetData and CopyData.** Pushed then popped through a fake-camera stream,
  same native handle, new wrapper: read within the allocation, refused once forged to payload + 1
  with both sizes named. M6, M8, M9, M14 are killed only by this test. ReadImage on a popped
  buffer is not exercised here (see G2). Indirectly, the whole suite's popped-buffer reads
  (`AcquireSingleFrame`, ReadImage tests) passing shows popped buffers are known.
- **AC-5 — proven.** Native allocation wrapped by `FromOwnedHandle`, received exactly the
  allocation, every accessor throws `InvalidOperationException` (M5, M7). The message is not
  checked (G3).
- **AC-6 — proven.** Header prototype test covers the two new declarations (H1); lease coverage
  sees a native call outside a lease (M18); reference-count tests see an added reference (M17).
  An extra `g_object_unref` (lost reference) was not mutated: it would crash or be caught by the
  same release-once tests, NON VÉRIFIÉ.

## Gaps

| # | Severity | Gap | Suggestion |
|---|---|---|---|
| G1 | Low | "Under the same lease as the read" (Behaviour 2) is structural, not test-proven: a check reading the received size under a different lease than the read would pass every test. | Leave to code review; a deterministic test would need a hook into the stream thread. |
| G2 | Low | AC-4 checks GetData and CopyData on the popped wrapper, not ReadImage. All accessors share `_allocatedSize`, so no plausible mutant separates them today. | Add `Assert.Throws<InvalidOperationException>(() => popped.ReadImage(v => 0))` after the forge. |
| G3 | Low | AC-5 asserts the exception type only; a mutant that reads "unknown" as allocated = 0 still throws (with a misleading "more than the 0 bytes allocated" message) and passes. | Assert the message mentions "unknown". |
| G4 | Low | `ImageHelper` exports (SaveToRawFile / SaveToPng / PGM) are not tested on an over-received buffer ("nothing written"). They reach the data only through `CopyData` / `ReadImage` (grep: no other reader of `arv_buffer_get_data` / `get_image_data` outside `Buffer.cs`), and both are bounded. | Optional: one test that `SaveToRawFile` throws and creates no file. |
| G5 | Low | Message check is a substring match on numbers (`"16"`, `"17"`, `"64"`): weak, though M13 shows it bites. | Acceptable; or match `$"{received} bytes"` and `$"{allocated} bytes"`. |
| G6 | Low | The #28 tests return early (pass) when libaravis is missing (pre-existing `NativeTestEnvironment` pattern). CI installs Aravis, so not a gap there. | None for this PR. |
| G7 | Info | Edge allocations not covered: `new Buffer(0)` (stored as 1, known 0 bytes). | Optional. |

No High or Medium gap: every plausible wrong implementation named in the brief (bound after the
read, off-by-one at received == allocated in both directions, bound on GetData but not ReadImage,
size lost after a round trip, unknown size trusted) is killed by at least one test.

## NON VÉRIFIÉ

- Mutants run on net8.0 only; net10.0 only in the baseline.
- Windows and macOS (CI runs the suite on Ubuntu only); real GigE multipart hardware (as the spec
  states; forged buffers only).
- Skip count on `origin/main` (expected 19, RT-2 included) not run for comparison.
- A lost-reference (`g_object_unref`) mutant.
