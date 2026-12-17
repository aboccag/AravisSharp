namespace AravisSharp.Imaging;

/// <summary>
/// The CRC-32 of ISO 3309 and PNG (ISO/IEC 15948, annex D): reflected polynomial
/// <c>0xEDB88320</c>, initial value and final XOR <c>0xFFFFFFFF</c>. Written here because
/// <c>System.IO.Hashing</c> is a NuGet package and the core package adds no dependency (#25).
/// </summary>
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    /// <summary>The CRC-32 of <paramref name="data"/>.</summary>
    internal static uint Compute(ReadOnlySpan<byte> data) => Append(0xFFFFFFFF, data) ^ 0xFFFFFFFF;

    /// <summary>
    /// Continues a running CRC: start from <c>0xFFFFFFFF</c>, append each span, and XOR the
    /// result with <c>0xFFFFFFFF</c> at the end.
    /// </summary>
    internal static uint Append(uint crc, ReadOnlySpan<byte> data)
    {
        var table = Table;
        foreach (byte value in data)
            crc = table[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
