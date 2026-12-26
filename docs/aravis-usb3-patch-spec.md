# The package ships an Aravis with the USB3 stream defects fixed (#39)

Level: complete (native code, critical zone `interop`; build of every shipped binary; LGPL).
Status: **approved by alex at gate 1 on 26.12.2026**, with the recommendations of Q1 to Q4. Frozen: any later change is a
dated addendum.

Part F of `docs/usb3-push-refusal-spec.md` (#38). Decided there by alex: F after the refusal, under its own
issue, as a patch file in this repository.

## Premises checked on `origin/main` `ffc1881`, submodule at 0.8.36 (`97ff5e330`)

- **Three defects**, all in `src/arvuvstream.c`, asynchronous mode. D1: a replaced buffer is written through the
  transfers of the freed one. D2: an empty buffer wraps the number of transfers. D3: a buffer pushed back at once
  is forgotten. The refusal of #38 covers D1 and D2, only the fix covers D3.
- **Upstream has a fix for D3 only.** Its open pull requests 1153 (`main`) and 1155 (0.8 branch), by JaVD054
  (Javeed Ahmad), clear the context before the buffer is given back. Neither is merged on 26.12.2026. Two open
  changes for the 0.8 branch touch other lines: 1157 aligns the transfer size at start, 1156 stops the stream
  interface before the transfers are cancelled. Neither concerns D1 or D2, neither is taken here.
- **The fix of #38 becomes a series** of three patches, simpler than the version run in #38: with 1155 applied,
  the wait that we had before every frame is only needed when the memory changed. libusb does not promise the
  order of its callbacks: without that wait, a late one would read a transfer that was freed (reproduced by the
  reviewer with a modified emulator, 12 of 12 runs; none with the wait). Measured below.
- **Five places compile Aravis**, all from `aravis/`: the macOS and Windows steps of the workflow,
  `build-native-linux.sh` (two Linux architectures, and `build-native-linux-local.sh`), and `test-dotnet`,
  which installs a build of the submodule in `/usr/local`. The #38 spec said that this job uses the system
  libaravis of the distribution: that was wrong.
- **`git apply` can do nothing and succeed.** Run in a folder inside a repository, it ignores paths outside
  that folder: exit code 0, file unchanged. Reproduced with this patch. With `GIT_CEILING_DIRECTORIES` set to
  the repository, it applies, and a second run fails with exit code 1.
- **A patch with CRLF line endings does not apply.** `.gitattributes` protects `*.sh` only.
- **`check-aravis-version.sh`** reads the version in `meson.build`: it cannot see the patch.
- **`fetch-release-sources.sh`** ignores lines it does not know in `aravis-native-versions.txt`. A patch
  recorded there would be dropped without an error.
- **An exported function works as a marker of the file.** Declared with `ARV_API` (the build hides the rest), it
  is exported on Linux, also after `strip`, and is absent from an unpatched build. Windows and macOS: NON VÉRIFIÉ.
- **It does not tell which code runs.** With an unpatched libaravis already in the global scope of the process,
  the patched one answers 1 while the stream class comes from the unpatched one. Reproduced on Linux.
- **Versions.** The README already gives `0.8.36.N` to "native security backports"; `CLAUDE.md` says
  "managed-only". The next release is `0.8.36.N` anyway.

## Measurements (26.12.2026, Linux x64, emulated USB3 camera, C program without the binding)

Payload 5013504 bytes, 40 frames, 400 for D3 (5 runs). D2 at payloads 307200 and 480000: at 5013504 the wrapped
count happens to be 0 and nothing shows.

| Build | D1, same size | D1, smaller buffer | D2 | D3 |
|---|---|---|---|---|
| 0.8.36 | 4 good, 180 writes outside | 180 writes outside | crash, abort | stops after 2 |
| 0.8.36 + 1155 | 4 good, 180 outside | 180 outside | crash, abort | 400 of 400 |
| **0.8.36 + the series** | **40 good, 0 outside** | **0 outside** | **no crash** | **400 of 400** |
| `main` `4d614c374` | 4 good, 180 outside | 180 outside | crash, abort | stops after 2 |
| `main` + D1 and D2 only | 40 good, 0 outside | 0 outside, can stop (D3) | no crash, can stop (D3) | stops after 2 |
| `main` + 1153, D1 and D2 | 40 good, 0 outside | 0 outside | no crash | 400 of 400 |

The tests of Aravis pass, 7 of 7, on 0.8.36, 0.8.36 + the series, `main`, and `main` with each version.
The USB3 camera runs of #38 used the first version of the fix: **the series has not run on a camera.**

## Origin and license of the patches

- **D3:** the commit of pull request 1155, unchanged, with its author. It is a contribution to an
  LGPL-2.1-or-later file.
- **D1:** skbarber proposed on 16.12.2026, in the public bug report about it, to point each transfer at the
  current buffer at every submission. We read and ran that proposal before writing ours. Ours contains none of its
  lines and also handles another size, where the proposal writes past the end of a smaller buffer. The patch
  header credits it.
- **D2:** ours.
- **License.** The patches modify an LGPL-2.1-or-later file and are under the same license; this repository is
  under MPL-2.0, so each file says it.
- **LGPL-2.1, section 2(b):** the modified file must carry a prominent notice that it was changed, with the
  date. The patch adds it at the top of the file.
- This is the reading of the developers, not legal advice.

## Design

### The patches
`patches/aravis/`, in `git format-patch` form, each with its reason, its origin and its license.
`.gitattributes` gets `*.patch -text`.

| File | Content | Removed when |
|---|---|---|
| `0001-…` | D3, pull request 1155 | upstream merges it |
| `0002-…` | D2 | upstream has a fix |
| `0003-…` | D1 | upstream has a fix |
| `0004-…` | dated change notice, and the two markers | the last of the others is removed |

0001 can be removed alone (checked). 0002 and 0003 touch the same line: removing 0002 alone needs a refresh of
0003, and the build stops until it is done.

Two markers, with two uses:
- **an exported function**, `ARV_API int aravissharp_patch_level (void)`, returns 1: it tells which file was
  built, for the checks of the build and of the package;
- **a value on the GObject type of the USB3 stream**, set in its class initialisation: it tells which code runs,
  for the binding. It is the only one that lifts the refusal.
### One script prepares the sources
`.github/scripts/prepare-aravis-source.sh` writes `_aravis-src/` (ignored by git), and all five builds compile
that folder:

1. it deletes `_aravis-src/` and exports the submodule commit with `git archive`, with
   `-c core.autocrlf=false` (Windows) and `-c safe.directory='*'` (container, as
   `record-native-versions.sh` does);
2. it applies every patch in name order with `git apply`, isolated from this repository by
   `GIT_CEILING_DIRECTORIES="$(pwd)"`: a relative path or a `D:\` path does not isolate. Any failure stops the
   build. There is no option to skip the patches;
3. it checks that each patch changed the tree and that the function is in the result;
4. it writes the list of what it applied, with the SHA-256 of each file, for the record.

`build-native-linux-local.sh` gives the folder back to the user, like the others it creates.
`aravis/` is never written to.

### Checks, from the source to the package
| Where | Check |
|---|---|
| `prepare-aravis-source.sh` | every patch applied and changed the tree |
| `verify-native-*.sh` | the shipped binary exports the function: `nm -D --defined-only` (Linux), `nm -gU` (macOS), the export table of `objdump -p` (Windows) |
| `pack`, every run | the four platforms recorded the same patches, with the hashes of the repository |
| `package-smoke`, every platform and image | the function, called by the app through its own import, answers 1 |
| emulated camera (Q1) | the shipped Linux x64 binary behaves: a marker alone does not prove a fix |

### The refusal of `PushBuffer`
- `Stream` already looks at the GObject type of the native stream to recognise USB3. It now also reads the value
  on that type (`g_type_get_qdata`).
- **Value 1 or more:** a replaced buffer is accepted, and nothing is recorded.
- **No value:** the refusal of #38, unchanged. This is the case of a system libaravis, including one that has a
  fix of its own: the binding cannot know it, and a refusal that was not needed is the safe side.
- **An empty buffer** is refused in both cases. A patched library survives it, but the frame can only fail.
- The value can be given to the constructor that the tests use, so they cover both cases with any library. The
  hardware tests of #38, which require a refusal, are split by value.
- `PushBuffer` documents that a buffer must have the size of the payload. A buffer of another size is safe, but on
  the emulated camera it shifted the transfers and later frames failed too.
- No public API change.

### Release sources
- `aravis-native-versions.txt` keeps its first line. One line per patch follows it directly: elsewhere, the parser
  of `fetch-release-sources.sh` loses the source that comes next or takes the patch for one (tried).
- `fetch-release-sources.sh` fails if a platform records no patch, if two platforms differ, or if a hash is not that
  of the repository. It adds the patches as an archive whose name does not start with `aravis-`, since
  `attach-release-sources.sh` calls `aravis-*.tar.gz` the source of Aravis; its text is updated.
- `THIRD-PARTY-NOTICES.md` and `README.md` say that the bundled Aravis is modified, where, why, and in which file.

### Regression test of the native code (Q1)
CI has no USB3 camera, so nothing would ever run the changed code. The emulated camera used for #38 is a small
C library preloaded in front of libusb. Cleaned up, with the C program that shows the three defects, it runs on
Linux x64 against the binary that will be shipped, which must pass. A second build, made from `aravis/` in that
job only and never installed or uploaded, must fail, which proves that the test sees the defects. D2 is tested at
payload 480000. One case delivers a payload callback after that of the trailer: it is the only test of the wait in
0003. After a buffer of a wrong size, no exact number of good frames is required.

### End of life
- Each patch goes when upstream has its fix (table above). A new Aravis version where one no longer applies stops
  the build (AC-4); the unpatched build of the emulated test says whether the defects are still there.
- When all are gone, decide with #38 what the refusal needs: without the value on the type, replacements would be
  refused again, although the library is right.

## Options

| | For | Against |
|---|---|---|
| **Patch file, applied to a copy** (decided in #38) | submodule intact, one file to review and delete | five builds to change |
| Value on the GObject type (recommended) | tells which code runs, no lookup of the library | set by our patch only |
| Exported function as the only marker | one marker | wrong when two libaravis are loaded (reproduced) |
| Our own fix of D3 instead of 1155 | already run on a camera | a second fix of the same defect, to drop later |
| Hash or path of the library instead | no symbol | fails for a user who rebuilds or moves the library |
| Lift the refusal when the library comes from the package folder | no symbol | an unpatched library copied there would corrupt memory in silence |
| Keep the refusal with the patched library too | no detection | a needless breaking change for every user of the package |

## What remains

- **A read after free when a stream is destroyed**, in Aravis before and after the patches: the last callback
  still reads its context after the counter that lets the stream free it. Seen by the reviewer with an address
  checker and a 3 ms delay added in that window, never without the delay. Separate subject (Q4).
- **Windows and macOS:** the same C code, compiled and smoke-tested on the fake camera; its USB3 path is not
  run there.
- **A user can replace the library,** as the LGPL provides: without the marker they get the refusal.
- **Third defect with a system libaravis:** nothing in the binding prevents it. Documented in `PushBuffer`.
- **`osx-x64`** has no bundled library: always level 0.

## Acceptance criteria

| # | Must happen | Must NOT happen |
|---|---|---|
| AC-1 | The five existing builds compile `_aravis-src/`; the shipped binaries of the four platforms export the marker | `aravis/` is modified; a build goes on when the patch fails, applies to nothing, or is missing |
| AC-2 | Patched code running: a replaced buffer is accepted on a USB3 stream. Otherwise: every criterion of #38 still holds | a needless refusal with the package; a wrong transfer queued with another library, even when a patched one is loaded too |
| AC-3 | An empty buffer is refused in both cases | the process aborts |
| AC-4 | A patch that does not apply exactly stops the build with its name | fuzz, or a partly patched tree |
| AC-5 | The release assets hold the unmodified source and the patch, with the same hash on every platform; the modified file and the notices state the change | a release without the patch |
| AC-6 | The smoke test fails on a package whose library lacks the marker | an unpatched library ships |
| AC-7 | (Q1) The emulated camera test passes with the patch, and fails without it | a test that passes on both |
| AC-8 | Suite green on net8.0 and net10.0 with a patched and with an unpatched library; `dotnet pack` needs no new suppression | a public API change, a NuGet dependency |

Each "must fail" is checked once by breaking it on purpose: patch emptied, patch with a wrong context, build
from `aravis/`, two libaravis in one process, a package with an unpatched library, a recorded hash changed.

## Questions for gate 1

- **Q1, emulated camera in CI.** Recommended: yes, on Linux x64. It is the only automatic test of the change we
  ship. Cost: about 300 lines of C to maintain, for tests only.
- **Q2, version.** Recommended: ship the refusal and the patches in the same release, as decided in #38, and
  change the sentence of `CLAUDE.md` on the fourth component. Publishing stays a separate decision.
- **Q3, camera run.** Recommended: one run on the USB3 camera with the library taken from the package built by CI:
  replaced buffers, buffer pushed back at once, one buffer of a wrong size, empty buffer refused. It is needed:
  the series has not run on a camera.
- **Q4, read after free at the end of a stream.** Recommended: not in this patch. It was never seen without an added
  delay, and each patch we carry is a cost. Record it in its own issue.

## Plan (one implementer)

1. `build`: the four patches, `.gitattributes`, `.gitignore`, `prepare-aravis-source.sh`; prove its failures.
2. `ci`: the five builds, the checks of the binaries, the record, the release sources (run locally on the
   artifacts of a CI run, without publishing).
3. Red then green, `stream`: the value on the type, the two modes of the record.
4. (Q1) `tests`: the emulated camera and its program, with and without the patches.
5. `docs`: `PushBuffer`, notices, README, `docs/WINDOWS_SETUP.md` (its build of Aravis is unpatched), `CLAUDE.md`,
   changelog. The entry of #38 changes: its refusal of a replaced buffer no longer concerns the bundled library.
6. Suite, OCR, C, C# and shell reviews, silent-failure hunt, red team, devil's advocate, branch CI, camera run if
   approved, local merge. The push of `main` stays with alex.
