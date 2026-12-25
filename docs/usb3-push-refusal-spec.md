# A USB3 stream must not write into the memory of a freed buffer (#38)

Proposed level: complete (native memory lifetime, critical zone `interop`; concurrent pushes).
Status: **approved at gate 1 by alex on 25.12.2026** and frozen; any later change is a dated addendum.

Two parts, for the decider to choose (Q1): **A**, `PushBuffer` refuses what Aravis would write wrongly;
**F**, the package ships an Aravis with the defect fixed. Recommended: both, A first.

## Premises checked on `origin/main` `c35a85e`, submodule at 0.8.36

- **The context cache.** The asynchronous USB3 stream thread keeps one transfer context per
  `ArvBuffer` address (`arvuvstream.c:540,564-570`). A context holds the data pointer and the size of
  the first buffer seen at that address (`:375-389`), and a later submit does not refresh them
  (`:477-499`).
- **Its lifetime.** The thread starts when the native stream is created (`:1060`) and stops when it is
  finalized (`:1093`). The binding imports neither `arv_stream_start_thread` nor
  `arv_stream_stop_thread`. The cache therefore lives exactly as long as the native stream, whatever
  acquisition does.
- **Size 0** wraps the number of transfers (`:375`).
- **Mode.** The binding cannot select the synchronous mode. In 0.8.36 the default is asynchronous, so
  every USB3 stream is concerned. Older versions (0.8.25 and before, read) default to synchronous,
  which has no cache. GigE and fake streams have none either.
- **Both defects are reproduced** on a physical camera and on an emulated one (#38). Pushing the popped
  buffer back showed no fault in 70 frames on the camera.
- **Address reuse alone is harmless** when the new buffer has the same data pointer and the same size:
  the cached context is then right. That happened at every replacement of one run (96000 bytes, no
  allocation in between).
- **Unsafe callers in the repository:** `ImageAcquisitionTests.cs:215` and `:244`. Line 275 replaces a
  buffer once and pushes nothing after disposing the old one, so it is safe. The library, the examples
  and the guides push buffers back; `AcquireSingleFrame` uses a new stream for one buffer.

## The defect is in Aravis

A C program that uses libaravis alone, without .NET or this binding, reproduces it on an unmodified
0.8.36 with the emulated camera. The fix is one commit on `arvuvstream.c` (+89/-21), in a local clone.

| Case, 40 frames unless stated | 0.8.36 | 0.8.36 with the fix |
|---|---|---|
| popped buffer pushed back (control) | 40 good | 40 good |
| buffer replaced, 5013504 bytes | 4 good, 36 failed, 185 writes outside any live buffer | 40 good, 0 outside |
| replaced, the application allocates in between, 100352 bytes | 40 "Success", 36 without the image; 4 of 4 application blocks overwritten | 40 good, 0 of 4 overwritten |
| replaced by a smaller buffer | process aborts, or 17 to 180 writes outside | the undersized frames fail, 0 outside |
| empty buffer | process aborts, or exhausts its memory (2 GiB cap) | the frames fail |
| pushed back at once, 2 buffers, slow stream callback (400 frames) | stops after 2 frames | 400 good |

- **The last case is a third defect,** found on the way: the stream gives the buffer back before it is
  done with its context, so a buffer pushed back at once can be forgotten. It hits applications that
  use the API correctly. **A cannot prevent it.** It was provoked with a callback of 1 ms; how often it
  happens through the binding is NON VÉRIFIÉ.
- **What the fix does:** it waits for the context to be idle, then updates the transfers when the data
  pointer or the size changed, and uses none for an empty buffer. Refreshing the pointers alone is not
  enough: with a smaller buffer it still aborts.
- **Through the binding,** the same probe goes from corruption and crashes to 40 good frames of 40 with
  the fixed library.
- **Aravis' own tests** pass, 7 of 7. They have no USB3 device.
- **The development branch of Aravis** (`4d614c374`, 0.9.4) has the same three defects. The fix applies
  to it without a conflict, with the same results and 7 tests of 7.
- **NON VÉRIFIÉ:** the fixed library on a physical camera, on Windows and on macOS.

## Options

| | Effect on the defect | Cost |
|---|---|---|
| **A. Refuse in `PushBuffer`** | no wrong transfer is ever queued, whatever libaravis is loaded | code that replaces buffers gets an exception, only when the allocator gives a known address with other memory |
| **F. Ship a fixed Aravis** | removes the cause, and the third defect | a patch to maintain until Aravis has it; no effect on a libaravis that is not ours |
| **A + F** (recommended) | F for the package, A for every other libaravis | both |
| B. Keep every pushed buffer until the stream ends | addresses are never reused, replacing becomes safe | memory grows by one buffer per replacement: 42 MB/s for 4173840 bytes at 10 frames/s |
| C. Refuse any known address that comes from another `Buffer` object | catches harmless reuse too | also refuses replacements that work, still depends on the allocator, and never sees a replacement at a new address |
| D. Synchronous USB mode | this thread has no cache, and size 0 does not wrap (read, not tested) | Aravis documents a performance issue at high frame rates |
| E. Documentation only | none | silent memory corruption stays possible |
| G. `PushBuffer` queues another buffer in place of a refused one | hides the defect | the caller's object is no longer the one that is filled |

**Why both.** F alone leaves an unprotected case: the package has no runtime for `osx-x64`, and an
application may exclude ours to use a system libaravis. A alone leaves the third defect, and an
exception that depends on the allocator. With both, the user of the package can replace buffers safely
and never sees the refusal; the user of another libaravis gets an exception instead of a corruption.

**Why A first.** It needs no native build and no decision about Aravis. F then follows as its own issue
and its own spec, in the same release if possible: then the package never ships the refusal without the
fix, and no user of the bundled library meets the breaking change.

## Part A: behaviour

On a USB3 stream only, before anything is queued:

1. **Empty buffer.** A buffer of known size 0 is refused with `ArgumentException`, which names the
   parameter `buffer` of `PushBuffer` (Q2).
2. **Changed memory.** The stream records, per native buffer address, the data pointer and allocated
   size of the first push. A buffer at a recorded address whose data pointer or size differs is refused
   with `InvalidOperationException` (Q2). The message gives the rule, push the popped buffer back, and
   the recovery below.
3. **A refused buffer is untouched** (Q3): not queued, not closed, still owned by the caller, who can
   read it or dispose it. No native reference is taken. The record keeps its first values, which are
   those of the native context.
4. **`AcquireSingleFrame`** with a payload size of 0 throws `AravisException` and disposes its buffer,
   instead of letting an `ArgumentException` about a parameter its caller never gave.
5. **Everything else is unchanged:** a buffer pushed back, a new address, other stream types, the
   exceptions for a disposed stream or buffer, the public API.

**Recovery after a refusal.** If the popped buffer is still open, push it back. If it is disposed, keep
the refused buffer open while allocating another one, which then has another address; or recreate the
stream.

## Part A: design

- **Data pointer and size.** The pointer comes from the native `arv_buffer_get_data`, already imported.
  Its size output is the received size, not the allocated one: the size used is the one the binding
  records in the native buffer since #28. No buffer of unknown size can be popped today; if one
  appears, unknown is compared like any other value.
- **Which streams.** Tested once, when the `Stream` is created: `g_type_from_name ("ArvUvStream")`,
  then `g_type_check_instance_is_a`. A libaravis built without USB lacks the symbol
  `arv_uv_stream_get_type`; with the name lookup it answers 0, and no stream is a USB3 one. A wrong
  name would disable the whole protection in silence, hence AC-9.
- **Lifetime of the record.** A field of the managed `Stream`, null on streams that are not USB3. There
  is one wrapper per native stream, and a push needs an open wrapper, so the record covers every push.
  Entries are never removed, because Aravis never removes its own. It grows by one small entry per
  distinct address.
- **Order in `Buffer.PushTo`,** under the buffer's lease:
  1. read pointer and size;
  2. check, without writing, and throw if refused;
  3. `BeginClose`, which only one of several concurrent pushes wins;
  4. record, inside the existing `try/finally`;
  5. queue.

  Recording before queueing matters: once queued, the buffer can be filled, popped, disposed and its
  address reused by another thread before the next line runs.
- **Concurrent pushes.** The record is a concurrent map. Two live buffers never share an address, and
  the lease keeps this one alive from 1 to 5, so nobody can record another value for its address
  meanwhile. Pushes of the same buffer carry the same values; the losers get
  `ObjectDisposedException`, as today, and record nothing.
- **Cost.** One extra native call and one lookup per push.

## Part F: what shipping a fixed Aravis takes

Read in the build scripts; nothing is changed yet.

- **Where the change lives (Q5).** Recommended: a patch file in this repository, applied to a copy of
  the sources at build time. The submodule stays on the upstream tag and untouched, no public fork is
  needed, and dropping the patch deletes one file. The alternative is a public fork and a new submodule
  URL: a standard mechanism, but a second repository to maintain.
- **Three builds** to change: `build-native-linux.sh`, which the local script also calls, and the macOS
  and Windows steps of the workflow. A build that skips the patch must fail, not ship.
- **Version check.** `check-aravis-version.sh` compares only the version number in `meson.build`. It
  passes with or without the fix, so it proves nothing here: the check needs the patch too.
- **LGPL.** `fetch-release-sources.sh` attaches a `git archive` of the submodule commit. With a patch
  file that archive is no longer the complete source: the patch must be attached too, and named in
  `aravis-native-versions.txt`, whose first line that script parses strictly. The modified file must
  say that it was changed and when, and `THIRD-PARTY-NOTICES.md` must say that our Aravis is modified.
  With a fork, the archive is right by itself; the notices still change.
- **Package version.** Same ABI, so `0.8.36.N`. `CLAUDE.md` calls the fourth component managed-only:
  that sentence changes.
- **Telling the libraries apart.** The binding must know that the loaded libaravis is fixed, to lift
  rule 2. The version number does not say it. Proposed: the patch exports one marker symbol, looked up
  in the loaded library; without it, A applies in full. Rule 1 always applies.
- **Tests.** The `test-dotnet` job uses the system libaravis, and `package-smoke` the fake camera: CI
  never runs the changed code. A hardware run is required before a release, and Windows and macOS
  remain without proof.
- **End of life.** The patch goes when a version of Aravis with a fix becomes the target. Proposing it
  to Aravis is a separate decision of alex.

## What remains with A alone

- **The refusal depends on the allocator.** An application that replaces buffers can run for a long
  time, then get the exception. Through the binding it never gets the corruption. The documentation
  states the rule without this nuance: push buffers back.
- **After a refusal the pool is one buffer short,** if the application already disposed the popped one.
- **`PushBuffer (new Buffer (n))`** leaves a refused buffer that nobody holds: its memory waits for the
  garbage collector. Documented.
- **A native push that fails** can leave a record for an address Aravis never cached. The cost is a
  refusal that was not needed, never a missed one.
- **An old libaravis with the synchronous default** can give refusals that were not needed.
- **Not covered:** the third defect; a buffer smaller than the payload (the frame fails, no fault seen
  in Aravis' code); code that calls Aravis without the binding; a USB3 camera that reports a payload
  size of 0, for which `CreateStream` divides by zero in Aravis (`arvuvstream.c:900-901`, read only,
  NON VÉRIFIÉ); the order of events when a camera is unplugged (NON VÉRIFIÉ).
- **Windows and macOS:** only what CI runs on the fake camera.

## Acceptance criteria (part A)

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | On a USB3 stream, a buffer at a recorded address with another data pointer, or another size, is refused | it is queued: the wrapper is closed, an extra native reference exists, or it is popped |
| AC-2 | On a USB3 stream, `new Buffer(0)` is refused with parameter name `buffer`; `AcquireSingleFrame` with a payload of 0 throws `AravisException` | the process aborts or exhausts memory |
| AC-3 | After a refusal the buffer is open, readable and disposable, and its memory is freed once | it is closed, leaked or freed twice |
| AC-4 | A popped buffer pushed back is accepted, any number of times; so is a new buffer with the same address, pointer and size | a false refusal |
| AC-5 | On fake streams, nothing changes, empty buffers included. GigE follows from the same type test, not proven in CI | a new exception there |
| AC-6 | Concurrent pushes: of one buffer, one wins and the others get `ObjectDisposedException`; of different buffers, all are queued | a wrong record, a deadlock |
| AC-7 | `ImageAcquisitionTests` pushes popped buffers back at lines 215 and 244 | those tests replace buffers during acquisition |
| AC-8 | Header and lease checks pass, `dotnet pack` needs no new suppression, suite green on net8.0 and net10.0 | a public API change, a NuGet dependency |
| AC-9 | With a libaravis built with USB, the name lookup returns the type that `arv_uv_stream_get_type` returns | the protection is off without anyone noticing |
| AC-10 | After an accepted push the record holds exactly the address, pointer and size of that buffer; after a refusal it is unchanged | a `PushTo` that checks but never records passes the tests |

**Proof without a USB3 camera.** CI has only the fake camera. The record is a small internal class,
tested directly. A test gives a fake stream a record, so that the rules apply to it, and seeds it with
another pointer or size for the address of a live buffer: no luck of the allocator is involved.

**Proof on the real path.** One `[Usb3CameraFact]` test first asserts that the stream was recognised as
USB3, then replaces buffers with an allocation in between until a refusal is seen, within a bound. It
checks that every frame before it is right and that the application's blocks are intact. Without a
refusal within the bound, the test reports itself inconclusive, not passed. It needs a hardware run,
which alex must approve (Q4). The emulated camera stays outside the repository; it is run once before
integration.

## Questions for gate 1

- **Q1, scope.** Recommended: A now under this issue, then F under its own issue before the next
  release. Alternatives: A alone; F alone.
- **Q2, exceptions.** Recommended: `ArgumentException` for an empty buffer, which is never valid there,
  and `InvalidOperationException` for changed memory, which depends on the state of the stream. Both
  are programming errors. `AravisException` is the alternative, but handlers of camera errors would
  catch it and retry.
- **Q3, refused buffer.** Recommended: it stays open and belongs to the caller. Alternative: close it,
  as after a successful push.
- **Q4, hardware runs** on the USB camera. Recommended: yes, one with the fixed library, which decides
  whether F is worth it, and one with the new test before integration.
- **Q5, if F:** a patch file (recommended) or a public fork.

## Gate 1 decisions (alex, 25.12.2026)

- **Q1:** A under this issue, then F under its own issue.
- **Q2, Q3:** as recommended.
- **Q4:** both hardware runs approved.
- **Q5:** a patch file in this repository.

## Plan for part A (one implementer, TDD)

1. Red, `test(stream)`: the record class (AC-1, AC-4, AC-6, AC-10), then `PushBuffer` on a fake stream
   with a record (AC-1 to AC-6), and the type lookup (AC-9).
2. Green, `fix(stream)`: the record class, the stream type test, the check in `Buffer.PushTo`,
   `AcquireSingleFrame`. Update the counts of `LeaseCoverageTests` if they change.
3. `test(tests)`: AC-7, and the `[Usb3CameraFact]` test.
4. `docs(docs)`: XML documentation of `PushBuffer`, the `Stream` class and `Buffer.Dispose`;
   `COMPREHENSIVE_API.md`, `QUICKSTART.md`; `CHANGELOG.md` (Fixed, marked **Breaking**: code that ran can
   get a new exception); `AravisSharp.Tests/README.md`.
5. Whole suite, OCR, C# review, silent-failure hunt, test analysis, red team, emulated camera, hardware
   run if approved, devil's advocate, branch CI, local merge. The push of `main` stays with alex.

## Addendum 1, 25.12.2026: the fixed library on the physical camera

acA2040-90uc on Linux, the binding at `c35a85e` with a libaravis 0.8.36 built with the fix (local clone,
`4a039662e`), 30 frames per run. This replaces the NON VÉRIFIÉ of the section on the defect for Linux;
Windows and macOS stay unverified.

| Run | 0.8.36 (#38) | with the fix |
|---|---|---|
| buffer pushed back, 4173840 bytes | good | 30 good |
| replaced, 4173840 bytes | frames stop after 6, `Dispose` does not return | 30 good, disposed |
| replaced, the application maps memory in between, 4173840 bytes | 18 of 24 "Success" without the image, 2 of 4 blocks overwritten | 30 good, 0 of 4 |
| replaced, the application allocates in between, 96000 bytes | 26 of 30 "Success" without the image, 4 of 4 blocks overwritten | 30 good, 0 of 4 |
| empty buffer, payload 480000 | process aborts | one failed frame |
| empty buffer, payload 307200 | memory exhausted at 2 GiB | one failed frame |

The camera settings read back identical after the runs.

## Addendum 2, 25.12.2026: review findings

- **Recovery after a refusal.** One retry can fail too: the next buffer can get the address of another
  freed one. The rule is to keep every refused buffer open and allocate again until one is accepted, or
  to recreate the stream. `ObjectDisposedException` derives from `InvalidOperationException`: such a loop
  must catch it first. The XML documentation says both.
- **`AcquireSingleFrame`** reads the payload size before it creates the stream, so that a size of 0 throws
  before Aravis divides by it. Only the size computation is tested: no test camera reports 0.
- **Direct calls** of the public `AravisNative.arv_stream_push_buffer` are not covered either.

On the emulated camera, with an unmodified 0.8.36, the branch refuses the first or second replacement and
both empty buffers, with no write outside a live buffer; the control gives 40 good frames of 40.

On the physical camera, with an unmodified 0.8.36, the `[Usb3CameraFact]` test passes 3 runs of 3: the
refusal comes, no frame before it lacks its image and no block is overwritten. The control gives 30 good
frames of 30, and the settings read back identical.

## Addendum 3, 25.12.2026: red team

38 mutants, 31 killed by the first tests. Tests were added for the ones that matter and can be killed:
detection turned off (the internal constructor takes the type name, so a fake stream goes through it),
`AcquireSingleFrame` with a payload of 0 (the fake camera reports it once its width register is 0), and a
record left by a push that lost to `Dispose`. **One gap stays:** a record written after the queueing
instead of before is not caught reliably. The comment in `Buffer.PushTo` states the order.

- **Recovery, replacing addendum 2.** Allocating again until a buffer is accepted worked at the first try
  after one replacement, but took up to 1018 buffers after thousands. The exception message now gives
  only the new stream; the XML documentation mentions the other way with its cost.
- **Held:** 9 configurations of 10000 replacements, twice, on fake streams with real reuse of addresses:
  every refusal agrees with an independent model of the cache.

## Addendum 4, 25.12.2026: devil's advocate

A new stream must be created after the refused one is disposed: releasing a USB3 stream of Aravis turns
the streaming of the camera off (`arvuvstream.c:983-985`), for a stream created meanwhile too (read, not
reproduced). The message and the XML documentation give the order, and the `[Usb3CameraFact]` test now
goes through that recovery.
