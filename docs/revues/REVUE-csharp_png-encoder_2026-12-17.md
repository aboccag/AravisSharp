# C# review (`ecc:csharp-reviewer`), #25 dependency-free PNG encoder, 17.12.2026

Range `origin/main` (`1402034`) to `6ddd642`. Verdict: approve. No Critical, High or Medium
finding. Checked as correct: signature, IHDR layout, IEND, the CRC over type and data,
overflow bounds (`rowBytes` in `long`, the length check before any slice), the `IdatStream`
contract `ZLibStream` uses, exceptions thrown before any byte or file is written, and the
independence of `TestPngReader` (own bitwise CRC and chunk parsing; it shares only the
framework's inflate).

## Low findings and what was done

1. `ImageHelper.cs`: an I/O error during the write (disk full) leaves a truncated file. The
   documented contract ("no file" on the validation paths) holds, and ImageSharp behaved the
   same. Not changed.
2. `PngEncoder.cs`: an exception from the output during a write can be followed by a second
   one from `ZLibStream.Dispose`. Not changed (both are I/O exceptions of the same output).
3. `CompressionLevel.Optimal` is slower than `Fastest` on large frames. Kept: the choice was
   approved at gate 1.
4. `Crc32.Append` leaves the initial value and final XOR to the caller. Kept: one caller.
5. Test gaps, fixed in the following commit: every IDAT but the last is exactly
   `MaxIdatLength` bytes; filter type 0 on every row (the reader now reports each row's
   filter); one-column and one-row images; guards for a size that is not positive (nothing
   written) and a null stream; the reader refuses a bad CRC, a bad signature and a truncated
   file. 30 passed on net8.0 and net10.0 for the PNG tests.
6. Fully qualified `System.IO.Stream` (needed: `AravisSharp.Stream` exists). No change.
