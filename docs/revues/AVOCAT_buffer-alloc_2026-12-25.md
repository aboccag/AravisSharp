# Devil's advocate: refused buffer allocation (#34), 2026-12-25

Range `4507c61...b1a878f`, delta since the reviews `242ea17..b1a878f`. Trials ran in a scratch copy:
Linux x64, net10.0, system Aravis, fake camera.

**Verdict: favourable.** No High finding. One Medium, in a test and not in the library, is worth
fixing before the merge. Three Low.

## Findings

### Medium

**A1. RT-4, now active, fails when the .NET CLI is not in English.**
`AravisSharp.Tests/RedTeam/BufferAllocationAbortRedTeamTests.cs:63`.

- The test requires the text `Passed!` in the output of a child `dotnet test`, which is localised.
- Proof: with `DOTNET_CLI_UI_LANGUAGE=en` it passes. With `fr` it fails: "the child test host did not
  pass the allocation (exit 0)", although the child printed `Réussi!` with 1 test passed.
- The `Skip` hid this. Removing it makes the suite red on a non-English workstation. It is the only
  test that looks for this text, and nothing in the tests or in `.github` sets the language.
- Suggestion: `start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en"` for the child. The assertions
  stay unchanged (AC-1), but the edit goes beyond removing the marker, so record it.

### Low

**A2. The "absurd payload" example overstates the benefit.** `CHANGELOG.md:205-207`, and Q1 of the spec.

- `GetPayloadSize()` is a `uint` (`arv_camera_get_payload` returns `guint`), so a camera can ask for
  4 GiB at most. A 64-bit machine usually grants that: the red team measured a refusal limit of about
  69 GiB here. The old abort needed a machine short of memory or a 32-bit process.
- On other machines the case is the one the entry gives as not covered: memory granted, then missing.
- No review reproduced the abort with a camera payload; only sizes far above 4 GiB were tried.
- Suggestion: "for example a payload size larger than a small machine can provide".

**A3. The constructors document one exception out of two.** `AravisSharp/Buffer.cs:48-51,67`. A
negative size throws `ArgumentOutOfRangeException` (`Buffer.cs:642`). This predates #34, but the new
`<exception>` list now looks complete. It matters because `new Buffer((int)payload)`, common in the
tests, gives a negative size above 2 GiB.

**A4. The comment of RT-4 describes removed code in the present tense** (same file, `:7-18`). Two
reviews reported it. The reason given for setting it aside is a workflow rule that I did not check
(NON VÉRIFIÉ). It is harmless, but it misleads a reader of a test that now passes. If A1 is fixed,
fix both in the same commit.

## Spec, path by path

| Path | Result |
|---|---|
| Negative size | refused before any native call |
| Size 0 | `arv_buffer_new_full (0, NULL, NULL, NULL)`, the same native call as before |
| Refused | `AravisException` with the size, no native object |
| Granted | user data = data, destroy function = `g_free`; `arv_buffer_finalize` leaves the data alone and calls it once |
| Creation throws or returns NULL | memory freed once in the `finally` (by reading) |
| A later step of the constructor throws | the safe handle owns the native buffer, which frees the memory (by reading) |
| `AcquireSingleFrame`, refused | nothing is started and the camera mode is untouched; the stream is released by `using` |

## Second pass on the delta

- `Buffer.cs`, `data != IntPtr.Zero` before `g_free`: correct. It fixes L-1 for size 0. No test covers
  it, and the red team's shim was not run again.
- `Constructor_AllocatesAtLeastTheSizeGivenToAravis`: effective. With one byte less allocated it fails
  with "4104 bytes allocated, 4105 declared".
- `OverflowException` on `AcquireSingleFrame`: accurate (`Camera.cs:1850`).
- README: 713 tests listed, as stated. 695 run and 18 skipped follows from the diff, not measured here.

## Findings of the reviews

| Finding | State |
|---|---|
| C# M1, silent failures 1 (`OverflowException`) | closed by documentation; the behaviour is unchanged |
| Silent failures 2 (allocated against declared size) | closed, mutant checked |
| C# L1, silent failures 3 and 4 (untestable paths) | acceptance justified: Aravis 0.8.36 cannot return NULL there |
| Red team L-1 | closed for size 0; acceptance justified above 0 |
| C# L2, silent failures 5 (comment) | open, see A4 |
| Red team P-1, P-2 (USB3 stream) | older than #34 and outside its scope. They are High and only "proposed": open an issue once alex agrees, or they will be lost |

## Could a user of 0.8.36 be worse off?

I found no such case. The allocator, the release function and the public signatures are the same, and
the new imports are internal. Code that caught `AravisException` now gets it where the process died.

## Tests run here

- Ownership, `BufferAllocation*` and `LeaseCoverageTests`: 59 passed, 0 failed.
- Header, signature, public surface and ownership tests: 136 passed, 0 failed.

## NON VÉRIFIÉ

- net8.0, the full suites, Release mode, `dotnet pack` and its API baseline (AC-5 depends on them).
- Windows, macOS, arm64, 32-bit processes; the GLib bundled in the package.
- Real cameras; P-1 and P-2; memory granted and then missing.

## Disposition (25.12.2026, orchestrator)

- A1: fixed, the child runs in English; recorded in the spec, addendum A.
- A2, A3, A4: fixed (changelog and addendum A, XML documentation, comment of the test).
- P-1 and P-2: proposed to alex as a separate subject.
- The full suite the report left open ran on `b1a878f`: 695 passed, 18 skipped, 0 failed on net8.0
  and on net10.0; `dotnet pack` passed against 0.8.36 of nuget.org without a new suppression.
