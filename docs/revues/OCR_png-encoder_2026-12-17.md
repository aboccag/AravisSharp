# OCR review (delegation mode), #25 dependency-free PNG encoder, 17.12.2026

Range `origin/main` (`1402034`) to `6ddd642`, branch `feat/25-png-encoder`. OCR selected 8
reviewable files (the 5 Markdown files are out of its scope) and gave the default checklist
(correctness, security, performance, maintainability, test coverage). The review itself was
done by the host agent on the `+` lines.

## Findings

- High: none.
- Medium: none.
- Low (kept as notes, not fixed):
  - `PngEncoder.IdatStream` is a `Stream` that is never disposed; it owns no handle (its
    buffer is managed and the output stream belongs to the caller), so nothing leaks.
  - `docs/png-encoder-spec.md` named a `Crc32Tests` class; the CRC tests live in
    `PngEncoderTests`. Fixed in the spec.

## Independent decoder check (AC-2)

Pillow 12.1.1 (`python3 -I`, local, not in CI) opened PNGs written by `PngEncoder.Write` for
Gray8, Rgb24 and Rgba32 (333 x 211 random pixels, seed 3; temporary test, not committed):
modes `L`, `RGB` and `RGBA`, size (333, 211), pixels equal to the input for all three.

# Devil's advocate reading, 17.12.2026

Independent reader (fresh agent, no history), range `origin/main` to `83d78a9`. Verdict:
favourable with remarks, no High or Medium. Every AC of #25 and AC-5 is met by code and
named tests; `SaveToPng` keeps its signature, formats, pixels and exceptions; the docs are
accurate; no NuGet dependency added. Low remarks, all fixed in the following commit:

1. RGB8 and Mono10 to Mono14 never went through `SaveToPng` with distinct bytes: added
   `SaveToPng_Rgb8_KeepsChannelOrderAndDropsPadding` and `SaveToPng_Mono12_HoldsThePixelConversionGrey`.
2. No `SaveToPng` test of a failed or short buffer: added `SaveToPng_BufferNotFilled_ThrowsAndCreatesNoFile`
   and `SaveToPng_ShortBuffer_ThrowsAndCreatesNoFile`.
3. `AravisSharp.Tests/README.md` had no row for `PngEncoderTests.cs`: added. Its totals (407)
   were already stale on `main` and are left for a separate refresh.
