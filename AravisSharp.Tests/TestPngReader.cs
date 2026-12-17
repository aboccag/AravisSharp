using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace AravisSharp.Tests;

/// <summary>
/// A small, strict PNG reader for the tests of #25 (AC-2), with no ImageSharp and no code
/// shared with the library's encoder: it checks the signature, the chunk order and every CRC
/// (with its own bitwise CRC-32), inflates the image data with <see cref="ZLibStream"/> and
/// undoes the five filter types of PNG. It reads 8-bit, non-interlaced greyscale, RGB and
/// RGBA images only, the three kinds <c>ImageHelper.SaveToPng</c> writes.
/// </summary>
internal static class TestPngReader
{
    internal static readonly byte[] Signature = { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A };

    internal sealed record Chunk(string Type, byte[] Data, uint Crc);

    internal sealed record Png(int Width, int Height, byte BitDepth, byte ColorType, int Channels, byte[] Pixels, IReadOnlyList<Chunk> Chunks, byte[] RowFilters);

    internal static Png Read(string path) => Read(File.ReadAllBytes(path));

    /// <summary>Splits a file into chunks, checking the signature, each length and each CRC.</summary>
    internal static List<Chunk> ReadChunks(byte[] file)
    {
        if (file.Length < Signature.Length || !file.AsSpan(0, Signature.Length).SequenceEqual(Signature))
            throw new InvalidDataException("Not a PNG: bad signature.");

        var chunks = new List<Chunk>();
        int offset = Signature.Length;
        while (offset < file.Length)
        {
            if (file.Length - offset < 12)
                throw new InvalidDataException($"Truncated chunk at offset {offset}.");
            uint length = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(offset));
            if (length > int.MaxValue || length > file.Length - offset - 12)
                throw new InvalidDataException($"Chunk length {length} at offset {offset} runs past the file.");
            string type = Encoding.ASCII.GetString(file, offset + 4, 4);
            byte[] data = file.AsSpan(offset + 8, (int)length).ToArray();
            uint crc = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(offset + 8 + (int)length));
            uint expected = BitwiseCrc32(file.AsSpan(offset + 4, 4 + (int)length));
            if (crc != expected)
                throw new InvalidDataException($"Bad CRC on chunk {type}: 0x{crc:X8}, expected 0x{expected:X8}.");
            chunks.Add(new Chunk(type, data, crc));
            offset += 12 + (int)length;
        }
        return chunks;
    }

    internal static Png Read(byte[] file)
    {
        var chunks = ReadChunks(file);
        if (chunks.Count < 3 || chunks[0].Type != "IHDR" || chunks[^1].Type != "IEND")
            throw new InvalidDataException("A PNG starts with IHDR and ends with IEND.");
        if (chunks[^1].Data.Length != 0)
            throw new InvalidDataException("IEND carries data.");

        var ihdr = chunks[0].Data;
        if (ihdr.Length != 13)
            throw new InvalidDataException($"IHDR is {ihdr.Length} bytes, not 13.");
        int width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(ihdr));
        int height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(ihdr.AsSpan(4)));
        byte bitDepth = ihdr[8], colorType = ihdr[9];
        if (width <= 0 || height <= 0)
            throw new InvalidDataException($"Bad size {width}x{height}.");
        if (ihdr[10] != 0 || ihdr[11] != 0 || ihdr[12] != 0)
            throw new InvalidDataException("Compression, filter method and interlace must all be 0.");
        if (bitDepth != 8)
            throw new InvalidDataException($"Bit depth {bitDepth} not read by this reader.");
        int channels = colorType switch
        {
            0 => 1,
            2 => 3,
            6 => 4,
            _ => throw new InvalidDataException($"Colour type {colorType} not read by this reader."),
        };

        // IDAT chunks must be consecutive; their concatenation is one zlib stream.
        int firstIdat = chunks.FindIndex(c => c.Type == "IDAT");
        int lastIdat = chunks.FindLastIndex(c => c.Type == "IDAT");
        if (firstIdat < 0)
            throw new InvalidDataException("No IDAT chunk.");
        if (chunks.Skip(firstIdat).Take(lastIdat - firstIdat + 1).Any(c => c.Type != "IDAT"))
            throw new InvalidDataException("IDAT chunks are not consecutive.");

        var compressed = new MemoryStream();
        foreach (var chunk in chunks.Where(c => c.Type == "IDAT"))
            compressed.Write(chunk.Data);
        compressed.Position = 0;

        int rowBytes = checked(width * channels);
        var raw = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionMode.Decompress))
            zlib.CopyTo(raw);
        var filtered = raw.ToArray();
        if (filtered.Length != checked((long)height * (rowBytes + 1)))
            throw new InvalidDataException($"Inflated data is {filtered.Length} bytes, expected {(long)height * (rowBytes + 1)}.");

        var pixels = new byte[checked(height * rowBytes)];
        var rowFilters = new byte[height];
        for (int y = 0; y < height; y++)
        {
            byte filter = filtered[y * (rowBytes + 1)];
            rowFilters[y] = filter;
            var src = filtered.AsSpan(y * (rowBytes + 1) + 1, rowBytes);
            var row = pixels.AsSpan(y * rowBytes, rowBytes);
            var prior = y == 0 ? ReadOnlySpan<byte>.Empty : pixels.AsSpan((y - 1) * rowBytes, rowBytes);
            for (int x = 0; x < rowBytes; x++)
            {
                int a = x >= channels ? row[x - channels] : 0;
                int b = prior.IsEmpty ? 0 : prior[x];
                int c = x >= channels && !prior.IsEmpty ? prior[x - channels] : 0;
                int predictor = filter switch
                {
                    0 => 0,
                    1 => a,
                    2 => b,
                    3 => (a + b) / 2,
                    4 => Paeth(a, b, c),
                    _ => throw new InvalidDataException($"Bad filter type {filter} on row {y}."),
                };
                row[x] = (byte)(src[x] + predictor);
            }
        }

        return new Png(width, height, bitDepth, colorType, channels, pixels, chunks, rowFilters);
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
    }

    /// <summary>CRC-32 of ISO 3309 / PNG annex D, bit by bit (no table), independent of the library's.</summary>
    internal static uint BitwiseCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return crc ^ 0xFFFFFFFF;
    }
}
