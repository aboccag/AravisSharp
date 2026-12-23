# C# language review: buffer allocation bound (#28), 23.12.2026

> Stand-in reviewer: the dedicated `ecc:csharp-reviewer` agent was not available. This review was
> done by a general-purpose Opus agent acting as the C# reviewer.

Scope: `git diff origin/main...HEAD` on `claude/fix-28-buffer-bound-604c63` (7 commits), read
against `docs/buffer-allocation-bound-spec.md` (Gate 1 of 17.12.2026), the Aravis 0.8.36 sources
(`aravis/src/arvbuffer.c`) and the GLib headers. Question: is the code robust and safe?

## Verdict

**Yes, robust and safe as designed.** No Critical, High or Medium finding. Every managed path that
hands out buffer bytes is bounded by the allocation, fail-closed for an unknown allocation, and the
tests kill every mutant tried. Low and informational remarks only.

## What was verified

| Check | Result |
|---|---|
| Every reader of native buffer bytes in `AravisSharp/` | Only `GetData` (`Buffer.cs:307`) and `ReadImage` (`Buffer.cs:457-459`) call `arv_buffer_get_data` / `arv_buffer_get_image_data`; `GetDataSpan`, `CopyData`, `CopyDataTo`, `ReadData` (and so `ImageHelper`) go through `GetData`. Both call `EnsureWithinAllocation` under the lease, before any pointer/span/view exists. No chunk or part-data accessor is bound in `AravisNative`. |
| Origin of every `Buffer` wrapper | `Buffer(IntPtr)` (records the size), `FromOwnedHandle` from `Stream.WaitForBuffer`/`WrapBuffer` (reads it). `Camera.AcquireSingleFrame` pushes `new Buffer(...)`, known. No public `Handle` on `Stream`/`Camera`/`Buffer` (all `internal`), so user code cannot push a foreign native buffer into a binding stream: the CHANGELOG claim "none reaches a `Buffer` through the public API" holds. |
| `allocated_size` semantics in Aravis | `arv_buffer_new_full` sets `allocated_size = size` and `g_malloc(size)` (`arvbuffer.c:84,97`); only `finalize` resets it (`:970`). `arv_buffer_get_data` returns `priv->data` and `received_size` (`:156-164`): the bound and the data pointer refer to the same allocation. |
| P/Invoke signatures | `g_object_set_data(GObject*, const gchar*, gpointer)` / `g_object_get_data(GObject*, const gchar*) -> gpointer` (`gobject.h:594-597`) match `(IntPtr, LPUTF8Str string, IntPtr)` / `IntPtr`. Cdecl, no ref-count change, no destroy notify needed (plain integer). `PInvokeHeaderTests` covers non-public imports (`HeaderPrototypes.cs:741`) and passes with headers present: 15/15 on net10.0. |
| Size encoding | `size + 1` in a `gpointer`; 0 = absent. On LP64 no wrap is reachable; on 32-bit an allocation of `UIntPtr.MaxValue` would wrap to 0, i.e. unknown, i.e. refused (fail-closed). `g_malloc` aborts long before. |
| Comparison | `receivedSize > allocated` (equality accepted, AC-3), both `ulong`: no sign issue. Checked before the `int.MaxValue` cap. |
| Thread safety | `_allocatedSize` is `readonly`, set in the constructor. `g_object_set_data` runs before the buffer is shared; `g_object_get_data` runs on a freshly popped buffer under a lease on a fresh `GObjectSafeHandle`. GObject qdata is lock-protected in GLib (NON VÉRIFIÉ in GLib sources, only headers available; standard GLib guarantee). |
| Lease discipline | Constructor and `FromOwnedHandle` take a lease around the native call; no extra `g_object_ref`/`unref`. |
| Mutation testing (scratch copy, net10.0, filter `BufferAllocationBound` + `ReadImageReceivedSize`, 8 tests) | All 7 mutants killed: M1 no check in `ReadImage` (4 fail), M2 `>`→`>=` (2), M3 `stored-1`→`stored` (1), M4 popped always unknown (1), M5 unknown trusted (1), M6 no check in `GetData` (4), M7 no `g_object_set_data` (1). Unmutated: 22 pass, 1 skipped (header test, headers absent in that run; passed once the submodule was linked). |
| Full suite (scratch copy, both TFMs, fake camera, `ARAVIS_TEST_DEVICE_ID` unset) | See the result line at the end of this report. |

## Findings

### Low

**L1. The unknown-size refusal does not "name the sizes" as the XML docs say.**
`Buffer.cs` docs of `GetData`/`CopyData` (≈ lines 300-302, 334-336) and `ReadImage` ("the message
names the sizes") state that the message names the sizes; for the unknown case
(`EnsureWithinAllocation`, ≈ line 566) it names only the received size, because there is no
allocated size. Evidence: message text `"The buffer's allocated size is unknown ... its received
size of {receivedSize} bytes ..."`. Suggestion: "the message names the received size, and the
allocated size when it is known", or leave the code as is and adjust only the wording.

**L2. AC-5 test checks only the exception type.**
`AravisSharp.Tests/BufferAllocationBoundTests.cs`, `EveryAccessor_BufferTheBindingDidNotAllocate_Refuses`:
asserts `thrown is InvalidOperationException`. `ReadImage` throws `InvalidOperationException` for
about ten other reasons, so for that accessor the test would also pass if the refusal came from
another check. Mutant M5 is still killed (through `GetData` and friends), so the gap is narrow.
Suggestion: also assert the message contains `"unknown"` (or another stable marker of that
refusal).

### Informational

**I1. Cast asymmetry in `FromOwnedHandle`.** `Buffer.cs:92`:
`(nuint)(nint)GLibNative.g_object_get_data(...)` is outside `unchecked`, while the constructor's
encoding is inside it. The project does not enable `CheckForOverflowUnderflow`, and a stored value
≥ 2^63 is unreachable, so no behaviour issue; wrapping it in `unchecked(...)` (or `(nuint)ptr`
via `IntPtr`→`nuint` directly) would make the intent explicit and robust to a future checked
build.

**I2. Constructor failure path.** `Buffer.cs:50-61`: if `AcquireHandle()` or `g_object_set_data`
threw after the native buffer was created, the `GObjectSafeHandle` would be left to its finalizer
instead of being disposed. Practically unreachable (`libgobject` is already bound and used for
`g_object_ref`/`unref`). A `try { ... } catch { _safeHandle.Dispose(); throw; }` would make it
deterministic; optional.

**I3. Trust boundary of the key.** Any native code in the process can set
`"aravissharp-allocated-size"` on an `ArvBuffer`; the bound trusts it. Same trust level as the
process itself, consistent with the spec's choice (Q4); no action.

**I4. 32-bit.** All bound tests are `[SixtyFourBitFact]` (forged LP64 layout). The mechanism is
pointer-size neutral and fail-closed on wrap, but untested on 32-bit (NON VÉRIFIÉ). The package
ships only 64-bit RIDs, so no exposure today.

**I5. Out of scope, pre-existing.** `new Buffer(hugeSize)` reaches `g_malloc`, which aborts the
process on failure instead of throwing (the constructor's comment relies on it). Not introduced
by this change; a candidate for a separate issue (e.g. `g_try_malloc` is not reachable through
`arv_buffer_new_allocate`, so it would need a managed upper bound).

## Not verified

- Behaviour on a real GigE multipart device (same limit as the spec states): NON VÉRIFIÉ.
- GLib qdata locking read from GLib sources (headers only): NON VÉRIFIÉ, relies on the documented
  GLib guarantee.
- 32-bit runtime: NON VÉRIFIÉ.

## Full suite result

Scratch copy of the branch (unmutated `Buffer.cs`, aravis headers linked, fake camera,
`ARAVIS_TEST_DEVICE_ID` unset), `dotnet test AravisSharp.Tests/`:

- net8.0: 702 passed, 0 failed, 18 skipped (720).
- net10.0: 702 passed, 0 failed, 18 skipped (720).

The 18 skips were not inspected individually (NON VÉRIFIÉ: presumably hardware-only and
platform-gated tests).
