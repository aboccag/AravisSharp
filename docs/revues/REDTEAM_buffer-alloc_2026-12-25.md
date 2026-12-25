# Red team: refused buffer allocation (#34), 2026-12-25

Branch `claude/fix-34-buffer-alloc-abort-da3b54` (head `242ea17`) against `4507c61`. Spec:
`docs/buffer-allocation-failure-spec.md`. The source was not modified and no test was added.

**Verdict: the change holds.** No High or Medium defect comes from it. One Low comes from it (L-1).
Two High risks in Aravis' USB3 stream predate it (P-1, P-2). They were found by reading the source
and by partial native reproductions, and are NON VÉRIFIÉ on a camera.

## Expectations (written after the spec, before the implementation)

1. A negative size is rejected before any native call. Size 0 gives an empty buffer of known size 0.
2. A refused size throws `AravisException` with the size, repeatedly, with no leak.
3. A granted size: user data = data pointer, destroy function = `g_free`, allocated size = size asked.
4. The memory is freed exactly once: dispose (also concurrent), finalizer, stream, native thread.
5. `g_free` is resolved before the allocation, from the library of `g_try_malloc`, also when several
   threads construct at once.
6. If `arv_buffer_new_full` fails, the constructor frees the memory. If a later step of the
   constructor throws, the native buffer frees it, once.
7. After a refusal in `AcquireSingleFrame`, the camera still works.

## Findings caused by this change

### Low

**L-1: when GLib and Aravis are both missing, the error names `glib-2.0` instead of `aravis-0.8`.**

- For a size above 0, `Buffer.CreateNative` resolves `g_free` before it calls Aravis
  (`AravisSharp/Buffer.cs`). For size 0, `arv_buffer_new_full` throws for `aravis-0.8`, then the
  `finally` calls `g_free(NULL)`, whose own `DllNotFoundException` replaces the first one.
- Proof: with an `LD_PRELOAD` shim that makes `dlopen` fail for the three libraries, HEAD reports
  `Unable to load shared library 'glib-2.0'` for sizes 100 and 0. The base reports `'aravis-0.8'`.
- Impact: diagnosis only. The exception type is unchanged, and it needs a `Buffer` built before any
  other Aravis call. No RT test: the suite cannot hide a system library from its own process.
- Suggestion: call `g_free` in the `finally` only when `data` is not NULL. This fixes size 0. For the
  other sizes, accept it.

## Findings that predate this change

Both are in Aravis' **asynchronous USB3 stream**, the default mode (`arvenums.h:102`), and the binding
exposes both. The fake camera does not use this code and no real camera was opened, so there is no RT
test. Suggestion for both: track them in a separate issue, and check them on the USB camera.

### High (NON VÉRIFIÉ on hardware)

**P-1: a new buffer at the address of a disposed one can make USB transfers write to freed memory.**

- The stream thread caches one transfer context per `ArvBuffer` address and never removes it while
  the thread runs (`arvuvstream.c`, `ctx_lookup` in `arv_uv_stream_thread_async`). The context keeps
  the data pointers of the first buffer (`arv_uv_stream_buffer_context_new`), and
  `arv_uv_stream_buffer_context_submit` does not refresh them.
- Pattern at risk: pop, `Dispose()`, then `PushBuffer(new Buffer(size))` during acquisition. Pushing
  the popped buffer back is safe.
- Partial proof, with the real libaravis and no camera, 4 buffers in rotation, 2000 replacements: the
  object address was reused in at least 1997 cases. With other allocations in between, 1785 to 1876
  of the new buffers had another data address than the cached one.
- Effect of this change: the order is now data then object. The risk with other allocations in
  between is the same (HEAD 1785 to 1862, base 1821 to 1876). Without them, dispose-then-new at
  307200 and 5000000 bytes went from 2000 stale to 0. This is luck of the allocator, not a fix.
- Suggestion: document that buffers must be pushed back, not replaced, while a USB3 stream runs, and
  report it upstream (decider gate).

**P-2: `new Buffer(0)` pushed to that stream can abort the process.**

- `num_payload_transfers = (allocated_size - 1) / payload_size + 1` (`arvuvstream.c:375`) wraps for
  size 0 and is then cut to an `int`. The result sizes a `g_malloc` (`:376`).
- Partial proof, the same arithmetic in a child process: payload 480000 gives -650544379, then
  `GLib-ERROR: failed to allocate 18446744068505196584 bytes`, exit 134. Payload 307200 gives
  57266231 transfers to allocate. A 1 MiB transfer size gives 0, which is harmless.
- AC-4 calls the empty buffer "usable": true on the fake camera, not shown for USB3.
- Suggestion: refuse a zero-size buffer in `PushBuffer`, or at least document it.

## Attacks that failed (the change holds)

Probe program on a copy, on net10.0 and net8.0 unless noted, system Aravis 0.8.36, GLib 2.88. A
`malloc`/`free` shim counted the releases of the buffers' memory. A control run showed that it
detects a leak and a double free.

| Attack | Result |
|---|---|
| Sizes 0, 1, `int.MaxValue`, `int.MaxValue` + 1 | granted, native allocated size = size asked |
| Sizes -1, `long.MinValue` | `ArgumentOutOfRangeException` |
| Sizes 2^40, 2^46, 2^47, 2^62, `long.MaxValue` - 1, `long.MaxValue` | `AravisException` with the size |
| Refusal limit by bisection, memory untouched (about 69 GiB here) | clean switch from granted to refused |
| 32 threads, first construction at once, refusals mixed in, double concurrent `Dispose` | 8224 allocated, 8224 freed, 0 double, 1376 refusals |
| 200 buffers left to the finalizer, then 4 in an abandoned stream | 204 / 204, 0 double |
| 5 streams with push, pop, re-push, dispose, one buffer kept past the stream | 25 / 25, 0 double, kept data readable |
| Last reference dropped on a native GLib thread, 100 times | 100 / 100, 0 double |
| Native buffer abandoned right after creation (models a throw later in the constructor) | 50 / 50, 0 double |
| Process exit during acquisition, by return (net10.0) and by `Environment.Exit` | exit 0 |
| `AcquireSingleFrame` refused 3 times, then allowed | 3 `AravisException`, then a Success frame |
| Buffers of 0, 1 and 100 bytes filled by the fake camera | `Size_mismatch`, 0 bytes received, exit 0 |
| Two GLib copies (one in the application folder, net10.0) | `g_try_malloc` and `g_free` from the same copy, 25 / 25 |
| glibc heap checks (`malloc.check=3`, perturb, net10.0) on five scenarios | no error |
| 800000 refusals, 800000 create/dispose cycles (net10.0) | resident memory levels off; same curve as the base for the cycles |

By reading:

- `arv_buffer_finalize` is the only caller of the destroy function. Nothing else in Aravis reads
  `is_preallocated`.
- The size recorded for #28 is still set from the size asked, `+ 1` cannot wrap, and #28's tests pass.
- The race on `_freeFunction` is harmless: both threads write the same address.

`BufferMemoryOwnershipTests`, the `BufferAllocation*` tests and `LeaseCoverageTests`, on the copy: 58
passed, 0 failed, on each framework. The full suite was not run here.

## NON VÉRIFIÉ

- Windows, macOS, arm64 and 32-bit processes; `vm.overcommit_memory=2`.
- Real GigE and USB3 streams: source read only.
- `arv_buffer_new_full` returning NULL or throwing after a successful allocation: code read only.
- Two GLib copies built on different allocators: both copies tried here use the libc `malloc`.

## Disposition (25.12.2026, orchestrator)

- L-1: fixed for size 0. For a size above 0, the message names GLib when both libraries are
  missing: accepted, it is still a `DllNotFoundException` and GLib is missing too.
- P-1 and P-2: in Aravis, older than #34, outside its scope. The cached context of P-1 was read
  again in `arvuvstream.c:564-570`. Proposed to alex as a separate subject.
