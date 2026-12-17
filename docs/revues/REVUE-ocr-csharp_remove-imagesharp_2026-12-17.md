# Reviews of #26 (remove ImageSharp; JPEG and Mat samples), 17.12.2026

Range `cd8f94e..6e1cbba` (OCR), `cd8f94e..89107d5` (C#). Level standard: OCR review and
language review; no security trigger (a dependency is removed, nothing is added to the package).

## OCR (`open-code-review:delegate-review`, range mode)

8 reviewable files. Library diff clean: only the JPEG path and its ImageSharp calls are gone,
PNG, PGM and raw export unchanged.

| Severity | Finding | Outcome |
| --- | --- | --- |
| Medium | `ImageSharpJpegExample.ToImage` sized its arrays with unchecked `int` products | Fixed, `5d6e65a` |
| Medium | Both samples ended the menu with a stack trace on a pixel format with no display layout (`NotSupportedException`; `Program.cs` catches `AravisException` only) | Fixed, `5d6e65a` |

## C# (`ecc:csharp-reviewer`)

No Critical or High.

| Severity | Finding | Outcome |
| --- | --- | --- |
| Medium | README and CHANGELOG name 0.8.36.1 while `AravisSharpPatchVersion` is 0 | Not changed: the bump belongs to the release (decider gate); flagged in the PR |
| Medium | `LibraryProject_HasNoPackageReference` read only the `.csproj` | Fixed, `82753fb`: also `Directory.Build.*` and `Directory.Packages.props`; a probe in a root `Directory.Build.props` made it fail (not committed). The `.nuspec` check is #27 |
| Medium | The OpenCV runtime message caught any `TypeInitializationException`, around the acquisition too | Fixed, `82753fb` |
| Low | `quality` not validated in the JPEG sample | Fixed, `82753fb` |
| Low | Root lookup anchored on the `.slnx` instead of the file read | Fixed, `82753fb` |
| Low | Checked products in the JPEG sample | Already fixed, `5d6e65a` |
| Low | Comments on the unsafe span and `ReadOnlySpan\`1` signature detail | Not changed |

Found while fixing: the first version of the extended test matched the `<PackageVersion>`
property of `AravisSharp.csproj`; it now matches items only.

## Verification

- `dotnet test AravisSharp.Tests/` at `82753fb`: 693 passed, 20 skipped, 0 failed, net8.0 and
  net10.0; no NU1902/NU1903; no SixLabors in either `project.assets.json`.
- `dotnet pack` Release: the `.nuspec` has empty `net8.0` and `net10.0` dependency groups.
- Samples, scratch harness on the fake camera (Mono8, Mono16, BayerBG8, RGB8): JPEG of the
  frame size, 8 bpp for grey and 24 bpp for colour; `Mat` byte-identical to `PixelConversion`
  in B, G, R order.
- NOT VERIFIED: the OpenCV "runtime not found" message. This workstation has
  `libOpenCvSharpExtern.so` in `/usr/local/lib`, so OpenCV always loads.
