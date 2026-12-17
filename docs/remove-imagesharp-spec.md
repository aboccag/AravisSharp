# Remove SixLabors.ImageSharp from the package; JPEG becomes a sample (#26)

Level: standard (a public method and the package's only NuGet dependency are removed: a
breaking change for consumers, no critical zone). Base: `origin/main` at `cd8f94e`, which
contains #24 (`ImageView`, `PixelConversion`) and #25 (`PngEncoder`). Part of the ImageSharp
decoupling (#24 → #25 → #26 + #27, released together in 0.8.36.1). Closes #23.

## What exists (checked on `cd8f94e`)

- `AravisSharp.csproj:50` is the package's only `PackageReference`: `SixLabors.ImageSharp`
  3.1.12, which restores with NU1903 and NU1902 (#23).
- ImageSharp is called in one place: the JPEG branch of the private `ImageHelper.Encode`, used
  only by the public `ImageHelper.SaveToJpeg`. PNG goes through `PngEncoder` since #25.
- Tests: `BayerExportFakeCameraTests` loads its JPEG with ImageSharp (the test project gets it
  through the project reference, it has no `PackageReference` of its own);
  `RedTeam.ExportCheckOrderRedTeamTests` has three `jpeg` rows calling `SaveToJpeg`.
- `AravisSharp.Examples` has no imaging sample (no OpenCvSharp sample yet either), and no
  README of its own. It is in `AravisSharp.slnx`; CI does not build it (#27).
- ImageSharp 3.2.0 (first patched 3.x) adds an MSBuild task, `SixLabors_ValidateLicense`,
  before `CoreCompile`: without `SixLaborsLicenseKey` or a `sixlabors.lic`, a Debug build
  warns and a Release build fails (`build/SixLabors.ImageSharp.targets` of the 3.2.0 package).

## Design

- `AravisSharp.csproj`: the `PackageReference` and its `ItemGroup` are removed. The package has
  no NuGet dependency.
- `ImageHelper`: `SaveToJpeg` is removed, no `[Obsolete]` step (decided in #26). `Encode` keeps
  only the PNG path; the `using SixLabors.*` lines go. `SaveToRawFile`, `SaveToPgm`,
  `SaveToPng`, `DemosaicBayer8` and the pixel-format helpers are unchanged.
- `AravisSharp.Examples` gains two samples, both on the public seam only
  (`Camera.AcquireSingleFrame`, `Buffer.ReadImage`, `PixelConversion.GetDisplayLayout` /
  `ToGray8` / `ToRgb24`), with no adapter type in the library:
  - `ImageSharpJpegExample`: one frame to `Image<L8>` or `Image<Rgb24>`
    (`Image.LoadPixelData`), saved with `SaveAsJpeg` and a quality, the drop-in for
    `ImageHelper.SaveToJpeg(buffer, path, quality)`;
  - `OpenCvSharpMatExample`: one frame copied into a `Mat` (`CV_8UC1` or `CV_8UC3`, converted
    from RGB to OpenCV's BGR order), shown by its size and mean; the sample references the
    managed `OpenCvSharp4` package only, and says which runtime package the application adds.
  - Menu entries 15 and 16 in `Program.cs`.
- Docs: CHANGELOG *Unreleased* gets a *Removed* entry with the migration; README (l. 192, 239,
  260), `CLAUDE.md`, `docs/PROJECT_SUMMARY.md`, `docs/QUICKSTART.md` and
  `AravisSharp.Tests/README.md` stop presenting ImageSharp as a dependency; the README shows
  both samples and says that the imaging library, its version, its license (Six Labors Split
  License; Apache-2.0 for OpenCvSharp) and its native runtime packages are the application's
  choice.

## Acceptance criteria

- AC-1: `AravisSharp.csproj` has no `PackageReference`; the packed `.nuspec` lists no
  dependency group with a dependency. Test: the `AravisSharp` assembly references no
  `SixLabors.*` assembly. Must not happen: ImageSharp still restored by a consumer.
- AC-2: `ImageHelper` has no `SaveToJpeg`; its other public members are those of `main`
  (reflection test). Must not happen: a PNG, PGM or raw export changed.
- AC-3: the two samples compile (`dotnet build AravisSharp.Examples`, Debug) and run against
  the fake camera (JPEG written and opened by ImageSharp; `Mat` of the buffer's size), checked
  once by hand and reported; the README shows both.
- AC-4: CHANGELOG and docs as above.
- AC-5: the test project restores no ImageSharp; the JPEG half of
  `BayerExportFakeCameraTests` and the `jpeg` rows of the red-team test are removed (a test of
  the sample would bring ImageSharp back into the test project). `dotnet test
  AravisSharp.Tests/` green on net8.0 and net10.0, restore without NU1902/NU1903.

## Test plan (red first)

1. `PackageDependencyTests`: the `AravisSharp` assembly references no `SixLabors` assembly,
   and `ImageHelper` exposes exactly its expected public static methods. Red on `main`, run.
2. Remove the reference, `SaveToJpeg`, the JPEG test code; green on both frameworks.
3. Samples built in Debug, run once against the fake camera.

## Decisions (gate 1, 17.12.2026, alex)

- Level standard; spec and plan approved.
- The JPEG sample references ImageSharp 3.2.0: patched for the #23 advisories. The Examples
  build in Debug without a key (as #27 plans for CI); a Release build needs the application's
  Six Labors license key. Replaces: 3.1.12, rejected (vulnerable version shown in a sample).
- Both samples live in `AravisSharp.Examples` (issue AC-3), not in projects of their own.
