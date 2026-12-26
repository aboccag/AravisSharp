# Move to Aravis 0.8.37 (#41)

Level: standard. Type: change. Zones: build, docs, tests. No P/Invoke declaration changes, so the
critical zone (`interop`) is not touched.

## Premises checked on `origin/main` `30b3cf4`, on 26.12.2026

The submodule is at 0.8.36 (`97ff5e330`); the target is the tag 0.8.37 (`71b505a46`), a descendant.

- **No public header of Aravis changes**: in `src/`, only two private ones do (`arvgvcpprivate.h`,
  `arvgvinterfaceprivate.h`). `arvbufferprivate.h`, whose layout some tests read, does not.
- **The four patches of `patches/aravis/` apply unchanged**, without fuzz. In `arvuvstream.c`, 0.8.37
  only changes the clock of the system timestamp, so the defects of #39 are still there.
- **A trial build on Linux x64** (0.8.37 and the patches, GLib of the workstation, not the shipped
  build):
  - tests of Aravis: 7 of 7;
  - USB3 emulator: the 8 cases pass; with an unpatched 0.8.37, 7 of 8 fail;
  - our suite, unchanged, net8.0 and net10.0: 720 passed, 19 skipped, 1 failed on each. The failing
    test states that the fake camera does not list `AnalogControl` under `Root`; 0.8.37 lists it.

## What changes for an application

| Change in 0.8.37 | Effect through the binding |
| --- | --- |
| The system timestamp comes from `g_get_monotonic_time`, no longer from `g_get_real_time` | `Buffer.SystemTimestamp` is no longer a date. **Breaking**, and silent: the type is the same |
| Fake camera: same clock for `Timestamp` and for the time at which a frame is due | `Buffer.Timestamp` of the fake camera is no longer a date |
| Pending acknowledgements of GigE Vision are checked against the command | A stray packet no longer extends a timeout |
| A camera at an address of this machine is received through `lo` (Linux, packet socket) | None for a camera on the network |
| USB configuration descriptors: the result of the read is checked | No invalid read when it fails |
| A failed read of a string register returns NULL; the feature name is no longer repeated in messages | Text of `AravisException` only |

## Decision for gate 1: `Buffer.SystemTimestamp`

- **A (recommended): follow Aravis.** The documentation of the member says which clock it is, from
  which version, and that it only serves to compare or subtract. The changelog marks it as breaking
  and says how to get a date: read `DateTime.UtcNow` when the frame arrives. Aravis made this change
  because the time of day can go backwards.
- **B: a fifth patch that restores the time of day.** Nothing changes for an application, but the
  bundled library then differs from upstream for good, and from a system Aravis 0.8.37.
- Rejected: converting in the binding. The value does not say which clock it comes from, and the
  binding also runs on a system Aravis.

## Plan (with decision A)

1. Tests first: `GetFeaturesByCategory` accepts the category from 0.8.37 on; `AcquireSingleFrameTests`
   waits on the clock that the loaded Aravis uses. It passes today only when the phases of the two
   clocks happen to allow it. A new test pins the clock of `SystemTimestamp` per version.
2. Submodule on 0.8.37; `AravisNativeVersion` 0.8.37, `AravisSharpPatchVersion` stays 0.
   `PackageValidationBaselineVersion` stays 0.8.36, the last published version.
3. The notice in the last patch names 0.8.37.
4. Documentation of `SystemTimestamp`, install messages of `AravisLibrary`, README, `CLAUDE.md`,
   guides, changelog. Statements about the published 0.8.36, or measured on it, stay. Line numbers
   of Aravis sources given in comments are checked again.
5. Checks below, OCR review, C# and shell reviews, CI of the branch. Pushing `main` waits for the
   decider.

## Acceptance criteria

- AC-1: submodule, `AravisNativeVersion` and package are 0.8.37; the patches apply on every platform.
- AC-2: the suite passes with the bundled 0.8.37 and with 0.8.36; the emulator passes, and fails with
  an unpatched 0.8.37.
- AC-3: the change of clock is documented on the member and, as breaking, in the changelog.
- AC-4: the hardware tests pass on a USB3 camera and, if one is available, on a GigE camera.
- AC-5: nothing gives 0.8.36 as the current target any more.

## Not in scope

#40, new functions of Aravis (`force-ip` is private to Aravis), version tag, publication.

## Addendum A, 26.12.2026

Decision of the owner at gate 1: option A. No GigE camera is available for now, so AC-4 covers USB3.

The review corrected the table above:
- `Buffer.Timestamp` also changes on a real GigE Vision camera that gives no tick frequency, or sends
  another payload than images, chunks or multipart (`arvgvstream.c:480-528`): Aravis then copies the
  system timestamp.
- The failed read of a string register also reached `FeatureDetails.CurrentValue`, which reads the
  string without looking at the error: it could hold uninitialised text, and is now `null`.
- More cameras (three IDS models, Pleora CLTenFull) are in the list of legacy byte orders.

## Results, 26.12.2026

| Check | Result |
| --- | --- |
| Suite on the simulated cameras, net8.0 and net10.0, 0.8.37 and 0.8.36, both patched, Linux x64 | 722 passed, 19 skipped, 0 failed, four times |
| Suite on a Basler acA2040-90uc (USB3), net10.0, with the linux-x64 library built by CI | 703 passed, 33 skipped, 0 failed; settings restored |
| CI of the branch at `b4641ef` (run 51969985015) | four native builds, tests, emulator, examples, pack and seven of the eight package smokes pass; the osx-arm64 smoke was waiting for a runner when this was written |

Not covered: a real GigE camera, and a real USB3 camera on Windows, macOS or linux-arm64.
