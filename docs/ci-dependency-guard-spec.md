# CI: guard a dependency-free package and build the samples (#27)

Level: standard (CI only, three jobs touched, no critical zone, no library code). Base:
`origin/main` at `d1268fc`, which contains #24, #25 and #26. Part of the ImageSharp decoupling
(#24 → #25 → #26 + #27, released together in 0.8.36.1).

## What exists (checked on `d1268fc`)

- `AravisSharp.csproj` has no `PackageReference` since #26. `PackageDependencyTests` checks the
  project file (`PackageReference`, `PackageVersion`, `GlobalPackageReference`) and the built
  assembly's references; nothing checks the packed `.nuspec`, which is what consumers restore.
- `build-and-publish.yml`: `test-dotnet` builds and tests `AravisSharp.Tests` only (l. 227);
  `AravisSharp.Examples` (in `AravisSharp.slnx`) is never compiled in CI.
- `pack` (l. 335) packs with `dotnet pack` into `_packages/`; `package-smoke` runs
  `.github/package-smoke` with `dotnet run -c Release` against the packed version on four
  runners; nothing reads its `deps.json`.
- The Examples reference `SixLabors.ImageSharp` 3.2.0 and `OpenCvSharp4`. Locally, on `d1268fc`:
  `dotnet build AravisSharp.Examples/ -c Debug` succeeds with Six Labors license warnings;
  `-c Release` fails with `No Six Labors license found`. Debug was decided in #26 (17.12.2026).
- CI runs on pushes to `main`, tags `v*`, pull requests to `main` and `workflow_dispatch`.

## Design

1. **`.github/scripts/verify-package-dependencies.sh <nupkg>`**: reads the `.nuspec` inside
   the `.nupkg` (`unzip -p`) and fails, listing each offender, if it holds any `<dependency>`
   element, in any `<group>`. Empty `<group targetFramework="…"/>` elements, which `dotnet
   pack` writes for each TFM, are allowed. Fails as well if the archive has no `.nuspec` or if
   it is not given exactly one `.nupkg`. The allowed list is empty: AravisSharp has no NuGet
   dependency (#26).
2. **`pack`**: a step after `Pack` runs the script on `_packages/AravisSharp.*.nupkg` (the
   `.snupkg` excluded), before the artifact is uploaded.
3. **`package-smoke`**: after the run, a step reads
   `.github/package-smoke/bin/Release/<tfm>/PackageSmoke.deps.json` for each TFM and fails
   unless the only library of type `package` is `AravisSharp/<packed version>`. This covers
   SixLabors and OpenCvSharp and any other package that would come in through AravisSharp,
   transitive ones included.
4. **New job `build-examples`** (ubuntu-22.04, no native build needed):
   `dotnet build AravisSharp.Examples/ -c Debug` for net8.0 and net10.0. Debug, because
   ImageSharp 3.2 refuses a Release build without a license key; pinning the samples to a
   version without the check would mean a vulnerable 3.1.x (#23). It runs on every CI trigger
   above. `pack` gets it in `needs`, so a release is never cut from a tree whose samples do not
   compile.
5. `release-sources` and `publish` are not touched.
6. Docs: CLAUDE.md (CI pipeline list) and CHANGELOG *Unreleased* mention the two guards and
   the Examples build.

## Acceptance criteria

- AC-1: with a test `PackageReference` added to `AravisSharp.csproj` (checked once on a
  throwaway commit, not committed), the `pack` step fails and names the dependency. Also
  checked locally: the script fails on a `.nupkg` packed with that reference and passes on the
  clean one. Must not happen: an empty TFM group fails the check.
- AC-2: `build-examples` runs on every CI run and fails on a compile error in a sample (checked
  once on a throwaway commit that breaks a sample). Must not happen: the license warnings of a
  Debug build fail it.
- AC-3: `release-sources` and `publish` are byte-identical to `d1268fc`; the package content is
  unchanged (one package, natives only).
- AC-4: on the clean tree, the whole workflow is green, the two checks included.

## Decisions

- 17.12.2026, gate 1, alex: level standard and this spec approved; `build-examples` is in
  `pack`'s `needs` (a sample that does not compile blocks a release). Replaces: a standalone job,
  rejected.

## Addendum A (17.12.2026, after the devil's advocate)

- `verify-smoke-deps.sh` also checks assemblies, as the issue asks: in every target of the
  smoke app's `deps.json`, AravisSharp's `runtime` assets and its non-native `runtimeTargets`
  must be `lib/<tfm>/AravisSharp.dll` only. A SixLabors or OpenCvSharp DLL packed inside the
  AravisSharp package would not show up as a package of its own. Native assets (Aravis and its
  dependencies) are expected.
- The nuspec guard's hint no longer suggests `PrivateAssets="all"` for a runtime dependency.
