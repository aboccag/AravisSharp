# Dependency-free PNG encoder behind `ImageHelper.SaveToPng` (#25)

Level: standard (two source files, a new internal module, no critical zone). Base: `origin/main`
at `1402034`, which contains #24. Part of the ImageSharp decoupling (#24 → #25 → #26 + #27,
released together in 0.8.36.1).

## Inputs and outputs

- Input: the packed 8-bit pixels `ImageHelper.Pack` already produces from an `ImageView`
  (`PixelConversion.ToGray8`, `ToRgb24` or `ToRgba32`, as `GetDisplayLayout` says), width and
  height.
- Output: a PNG file (ISO/IEC 15948, PNG 1.2) with exactly four kinds of chunk, in order:
  signature, `IHDR`, one or more `IDAT`, `IEND`. No ancillary chunk.

## Design

- `AravisSharp/Imaging/PngEncoder.cs` (internal): `Write(Stream, ReadOnlySpan<byte> pixels,
  int width, int height, PixelLayout layout)`.
  - `IHDR`: bit depth 8; colour type 0 for `Gray8`, 2 for `Rgb24`, 6 for `Rgba32`; compression
    0, filter method 0, no interlace.
  - Image data: each row is prefixed with filter type 0 (None), compressed with
    `System.IO.Compression.ZLibStream` (`CompressionLevel.Optimal`), and written as `IDAT`
    chunks of at most 64 KiB, so the whole compressed image is never held in memory.
  - Any other layout throws `ArgumentOutOfRangeException` (internal guard; `Pack` refuses it first).
- `AravisSharp/Imaging/Crc32.cs` (internal): the CRC-32 of ISO 3309 / PNG annex D (polynomial
  `0xEDB88320`, reflected, initial and final XOR `0xFFFFFFFF`), table-driven, computed over the
  chunk type and data.
- `ImageHelper.Encode` sends PNG to `PngEncoder`; JPEG keeps ImageSharp until #26. The file is
  created after the pixels are packed, as today: a refused buffer leaves no file.
- No NuGet dependency is added (`System.IO.Hashing` is a package, so it is not used).

## Acceptance criteria

- AC-1: for every format `SaveToPng` accepts (Mono8 to Mono16, RGB8, BGR8, RGBA8, BGRA8,
  Bayer 8), the PNG has bit depth 8 and colour type 0, 2 or 6 as ImageSharp wrote it on `main`,
  and its decoded pixels equal the packed pixels `PixelConversion` returns (ImageSharp's PNG is
  lossless, so they equal its decoded pixels). Must not happen: alpha dropped for RGBA8/BGRA8,
  a channel swapped, a row shifted by the stride or the filter byte.
- AC-2: a PNG reader in the test project (no ImageSharp; checks the signature, chunk order,
  every CRC with its own bitwise CRC, inflates with `ZLibStream`, undoes the five filter
  types) decodes every file. CRC-32 gives `0xCBF43926` for `"123456789"`, and the `IEND`
  chunk ends with `AE 42 60 82`. Must not happen: a file accepted only because the reader
  shares the encoder's code.
- AC-3: same exceptions as today (XML docs of `SaveToPng` on `main`), and no file is created
  when one is thrown. Must not happen: an exception type changed, or an empty file left behind.
- AC-4: `MonoExportFakeCameraTests`, the PNG half of `BayerExportFakeCameraTests` and
  `ImagingSeamTests` (`SaveToPng_Rgba8AndBgra8_WriteRgbWithAlpha`,
  `SaveToPng_OtherLayouts_KeepTheirColourType`) read the file with the test reader, not
  ImageSharp. The JPEG half stays on ImageSharp until #26. Suite green on net8.0 and net10.0.
- AC-5: an image whose compressed data exceeds 64 KiB is split over several `IDAT` chunks and
  decodes back to its pixels; a 1x1 image works for each colour type.

## Test plan (red first)

1. The test reader, then the converted tests of AC-4 run green on the ImageSharp output first:
   the reader agrees with ImageSharp before the switch (differential proof of AC-1).
2. `PngEncoderTests` (encoder and CRC-32) against stubs that throw: red, executed.
3. Implement; everything green; then break the encoder once (drop the filter byte, corrupt a
   CRC) to show the tests catch it, and restore.

## Open questions

None. Filter type 0 on every row is a choice: the files are larger than ImageSharp's adaptive
filtering would make them (measured and reported), which is acceptable on a diagnostics path.

Measured 17.12.2026 (synthetic 640x480 horizontal gradient with noise of ±4, seed 7, a
temporary test not committed): Gray8 274,396 bytes against 167,081 with ImageSharp 3.1.12
(x1.64); Rgb24 274,928 against 289,446 bytes.
