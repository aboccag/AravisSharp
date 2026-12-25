# Silent-failure and test review: refused buffer allocation (#34), 25.12.2026

Scope: `git diff 4507c61...242ea17`, against `docs/buffer-allocation-failure-spec.md`. Line numbers
are those of `242ea17`. Uncommitted edits appeared in the worktree during the review (`Buffer.cs`,
`Camera.cs`, `CHANGELOG.md`): read, not tested.

**Verdict: no High or Medium finding. The tests prove AC-1 to AC-4 on Linux x64. Five Low findings.**

## Method

Copy of `242ea17` in a scratchpad, net10.0 only, fake camera, system libaravis 0.8.36, Linux x64.
Baseline: 81 of 81 passed (the ownership, bound and RT-4 tests, plus the lease, header and public
surface tests). Mutants ran against the first three classes (15 tests).

## Silent failures

- **Refusal**: NULL from `g_try_malloc` throws, with the size. Size 0 is told apart from a failure.
- **No swallowed exception**: `CreateNative` has a `finally` and no `catch`; `FreeFunction` throws
  when GLib or `g_free` is missing, before anything is allocated.
- **No leak or double free found**: Aravis takes the memory only when it returns a buffer
  (`arvbuffer.c:78-104`), and calls the destroy function once (`:973-974`). `is_preallocated` keeps
  its own `g_free` away (`:967`).
- **Masking, size 0 only**: the `finally` called `g_free(NULL)`; if GLib could not be loaded, that
  error would replace the first one. The uncommitted edit of `Buffer.cs` removes this.
- **Remaining**: finding L1.

## Mutations

| # | Mutant | Caught by |
|---|---|---|
| M1 | User data NULL (leak) | 4 ownership tests |
| M2 | Destroy function NULL (leak) | the same 4 |
| M3 | Memory freed right after creation, then again | test host crash |
| M4 | Back to `arv_buffer_new_allocate` | the same 4, and RT-4 |
| M5 | Size 0 treated as a failure | `Constructor_SizeZero` |
| M6 | Size not attached to the native buffer | `PoppedBuffer_IsKnown`, ownership stream test |
| M7 | Size not kept in the wrapper | 5 bound tests, `Constructor_SizeZero` |
| M8 | Size + 1 passed to Aravis | 12 tests |
| M9 | Half the size allocated, full size declared | test host crash only (heap corruption) |
| M10 | Message without the size | `Constructor_AllocationRefused` |
| M11 | NULL not checked | test host abort (GLib-ERROR) |
| M12 | `OutOfMemoryException` instead | `Constructor_AllocationRefused` |
| M13 | Memory not freed when the creation fails | **survives** (L3) |
| M14 | Wrong function as destroy function | 4 ownership tests |
| M15 | Extra native reference (never freed) | 3 release tests |
| M16 | `preallocated` NULL: Aravis allocates too | 4 ownership tests |
| M17 | NULL from `arv_buffer_new_full` not reported | **survives** (L3) |
| M18 | `Dispose` frees the memory as well | test host crash (double free) |
| M19 | One byte less allocated than declared | **survives** (L2) |
| M20 | No default lookup when the resolver finds no GLib | **survives** (L4) |

16 of 20 caught. M3, M9, M11 and M18 end the test host instead of failing an assertion: the run is
red, but no test is reported as failed.

## Acceptance criteria

| AC | State |
|---|---|
| AC-1 | Proven. RT-4 passes without its `Skip`, assertions unchanged, and fails on M4. It accepts three exception types; the ownership test pins `AravisException` and the size. |
| AC-2 | Proven for dispose, finalizer, popped wrapper and stream. "The pointer `g_try_malloc` returned" is inferred from data = user data and `g_free` as destroy function. |
| AC-3 | Proven. The bound tests are unchanged and pass; the native size is checked. |
| AC-4 | Proven, including that the size is known to be 0. |
| AC-5 | Header, lease and public surface tests pass on net10.0. `dotnet pack` and the full suites: NON VÉRIFIÉ here. |

## Flakiness

No cause found. The ownership class passed 20 runs out of 20, on a workstation at a load of about 130.

- Test parallelization is disabled for the assembly (`TestSettings.cs:4`), so the static queue is
  not shared between running tests.
- Each test clears the queue before the release it counts, and the counted buffers are alive
  together, so a reused address cannot be counted twice.
- The finalizer test abandons the buffer in a `NoInlining` method and retries up to 20 collections.
- Under heavy load, the time limits to watch are RT-4's 3 minutes and the 5 s of `PopBuffer`.

## Findings

**High, Medium**: none.

**L1 (Low), `AravisSharp/Camera.cs:1849`: a payload above 2 GiB throws `OverflowException`.**
`GetPayloadSize()` is a `uint` and goes through `checked((int)...)`, so the "absurd payload" of the
changelog does not give `AravisException` there. Already present before #34, but the new text
suggested otherwise. The uncommitted edits document it, which is enough; from reading, not run.

**L2 (Low), `AravisSharp/Buffer.cs:87`: no test ties the allocated size to the declared one.**
M19 passes all 15 tests and M9 is caught only by a crash. The code is right today; a regression would
be a heap overflow by the stream thread. Suggestion: on Linux, assert `malloc_usable_size(data) >=
size` with a size of 4105 bytes (on glibc x64, one byte less gives only 4104 usable), or accept the gap
in writing.

**L3 (Low), `AravisSharp/Buffer.cs:99-106`: the path where the creation fails is untested**
(M13, M17). Aravis 0.8.36 does not return NULL there, so only a missing entry point reaches it. A
test would need a seam; I would accept the gap.

**L4 (Low), `AravisSharp/Native/GLibNative.cs:94`: the default lookup is untested** (M20). It only
runs when none of the resolver's names loads. A failure there throws; it is not silent.

**L5 (Low), `AravisSharp.Tests/RedTeam/BufferAllocationAbortRedTeamTests.cs:7-15`: stale comment.**
It still says the constructor uses `arv_buffer_new_allocate` and that a refused size kills the
application. Put it in the past tense, with a reference to #34.

## Not verified (NON VÉRIFIÉ)

- Windows, macOS, Linux arm64, and the GLib bundled in the package.
- net8.0, the full suites, `dotnet pack`.
- A real camera (none opened), and real memory exhaustion (only 2^63 - 1 bytes was tried).
- The uncommitted edits, beyond reading them.

## Disposition (25.12.2026, orchestrator)

- 1: documented (`AcquireSingleFrame`, changelog).
- 2: fixed, `Constructor_AllocatesAtLeastTheSizeGivenToAravis`.
- 3 and 4: accepted, neither path can be reached with a working Aravis and GLib.
- 5: set aside, see L2 of the C# review.
- Size 0: `g_free` is called only when there is memory to free.
