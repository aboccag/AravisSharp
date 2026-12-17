namespace AravisSharp.Imaging;

/// <summary>
/// Writes packed 8-bit pixels as a PNG (ISO/IEC 15948) with code of the binding only (#25).
/// </summary>
internal static class PngEncoder
{
    /// <summary>The most data one <c>IDAT</c> chunk carries.</summary>
    internal const int MaxIdatLength = 64 * 1024;

    /// <summary>
    /// Writes <paramref name="pixels"/>, rows of <c>width * channels</c> bytes with no padding,
    /// as a PNG to <paramref name="output"/>.
    /// </summary>
    internal static void Write(System.IO.Stream output, ReadOnlySpan<byte> pixels, int width, int height, PixelLayout layout)
        => throw new NotImplementedException();
}
