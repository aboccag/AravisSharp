namespace AravisSharp.Imaging;

/// <summary>Facts read from an <c>ArvPixelFormat</c> (GenICam PFNC) value.</summary>
internal static class PixelFormatInfo
{
    /// <summary>
    /// Bits per pixel, from bits 16-23 of the PFNC value
    /// (<c>ARV_PIXEL_FORMAT_BIT_PER_PIXEL</c>, aravis/src/arvenums.h:121). 0 for a value that
    /// carries none, such as 0.
    /// </summary>
    public static int BitsPerPixel(uint pixelFormat) => (int)((pixelFormat >> 16) & 0xFF);
}
