namespace AravisSharp.Imaging;

/// <summary>
/// The CRC-32 of ISO 3309 and PNG (ISO/IEC 15948, annex D): reflected polynomial
/// <c>0xEDB88320</c>, initial value and final XOR <c>0xFFFFFFFF</c>. Written here because
/// <c>System.IO.Hashing</c> is a NuGet package and the core package adds no dependency (#25).
/// </summary>
internal static class Crc32
{
    /// <summary>The CRC-32 of <paramref name="data"/>.</summary>
    internal static uint Compute(ReadOnlySpan<byte> data) => throw new NotImplementedException();

    /// <summary>
    /// Continues a running CRC: start from <c>0xFFFFFFFF</c>, append each span, and XOR the
    /// result with <c>0xFFFFFFFF</c> at the end.
    /// </summary>
    internal static uint Append(uint crc, ReadOnlySpan<byte> data) => throw new NotImplementedException();
}
