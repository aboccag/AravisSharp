using System.Buffers.Binary;
using AravisSharp.Native;

namespace AravisSharp.Imaging;

/// <summary>
/// Converts an <see cref="ImageView"/> to packed 8-bit pixels for display: grey, RGB or RGBA,
/// rows written one after the other with no padding. Managed code with no dependency, meant for
/// previews and exports rather than for a high frame rate.
/// </summary>
/// <remarks>
/// <para>
/// Each conversion accepts the pixel formats of its layout (<see cref="GetDisplayLayout(uint)"/>)
/// and nothing else: there is no colour to grey or grey to colour conversion. They check, in
/// order: an empty view (<c>default(ImageView)</c>) → <see cref="ArgumentException"/>; a pixel
/// format of another layout → <see cref="NotSupportedException"/>; a destination too short, or
/// overlapping the view's data → <see cref="ArgumentException"/>. Only the view's
/// <see cref="ImageView.Data"/>, the whole image, is checked for overlap: a destination may
/// overlap bytes of the same memory past the whole image. Only the first
/// <c>Width * Height * channels</c> bytes of the destination are written; the rest is left
/// unchanged.
/// </para>
/// <para>
/// On a view handed out by <see cref="Buffer.ReadImage{TResult}"/>, call them inside the
/// callback: the view is not valid after it.
/// </para>
/// </remarks>
public static class PixelConversion
{
    /// <summary>
    /// The layout <paramref name="pixelFormat"/> is displayed in: <see cref="PixelLayout.Gray8"/>
    /// for Mono8 and Mono10, Mono12, Mono14, Mono16; <see cref="PixelLayout.Rgb24"/> for RGB8,
    /// BGR8 and BayerRG8, BayerGR8, BayerGB8, BayerBG8; <see cref="PixelLayout.Rgba32"/> for
    /// RGBA8 and BGRA8; <see cref="PixelLayout.Unsupported"/> for any other value.
    /// </summary>
    /// <param name="pixelFormat">An <c>ArvPixelFormat</c> value (GenICam PFNC).</param>
    /// <returns>The layout. Later versions may return members added to <see cref="PixelLayout"/>.</returns>
    public static PixelLayout GetDisplayLayout(uint pixelFormat) => pixelFormat switch
    {
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16 => PixelLayout.Gray8,

        ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED or
        ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED or
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8 or
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8 => PixelLayout.Rgb24,

        ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED or
        ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED => PixelLayout.Rgba32,

        _ => PixelLayout.Unsupported,
    };

    /// <summary>
    /// Writes the image as packed grey bytes, one per pixel. Mono8 is copied; Mono10, Mono12,
    /// Mono14 and Mono16 are read as little-endian 16-bit samples and scaled to 8 bits:
    /// <c>min(sample, max) * 255 / max</c>, truncated, with <c>max = 2^bits - 1</c>.
    /// </summary>
    /// <remarks>
    /// A Mono10, Mono12 or Mono14 sample above the declared depth (a camera that does not
    /// clear the unused high bits) is not an error: it is clamped, so it and every value
    /// above it saturate to 255.
    /// </remarks>
    /// <param name="source">A view in the <see cref="PixelLayout.Gray8"/> layout.</param>
    /// <param name="destination">At least <c>Width * Height</c> bytes, not overlapping <paramref name="source"/>.</param>
    /// <returns>The number of bytes written, <c>Width * Height</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> is empty, or <paramref name="destination"/> is too short or overlaps it.</exception>
    /// <exception cref="NotSupportedException">The pixel format of <paramref name="source"/> is not in the <see cref="PixelLayout.Gray8"/> layout.</exception>
    public static int ToGray8(ImageView source, Span<byte> destination)
    {
        var layout = CheckSource(source, nameof(ToGray8));
        if (layout != PixelLayout.Gray8)
            throw LayoutNotSupported(source, nameof(ToGray8), "the Gray8 layout");
        int written = CheckDestination(source, destination, 1);

        int width = source.Width;
        int max = source.PixelFormat switch
        {
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10 => (1 << 10) - 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12 => (1 << 12) - 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14 => (1 << 14) - 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16 => (1 << 16) - 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8 => 0, // copied
            _ => throw UnhandledFormat(source),
        };

        for (int y = 0; y < source.Height; y++)
        {
            var row = source.GetRow(y);
            var output = destination.Slice(y * width, width);
            if (max == 0)
            {
                row.CopyTo(output);
                continue;
            }

            for (int x = 0; x < width; x++)
            {
                int sample = BinaryPrimitives.ReadUInt16LittleEndian(row.Slice(2 * x));
                output[x] = (byte)(Math.Min(sample, max) * 255 / max);
            }
        }

        return written;
    }

    /// <summary>
    /// Writes the image as packed R, G, B bytes, three per pixel. RGB8 is copied; BGR8 has red
    /// and blue swapped; RGBA8 and BGRA8 lose their alpha byte; BayerRG8, BayerGR8, BayerGB8 and
    /// BayerBG8 are demosaiced bilinearly, as <c>ImageHelper.DemosaicBayer8</c> does: each pixel
    /// keeps its own sample, and each other colour is the mean, rounded half up, of the pixels
    /// of that colour in the 3x3 window, clipped at the image border (0 when the window has
    /// none, on an image one pixel wide or high).
    /// </summary>
    /// <param name="source">A view in the <see cref="PixelLayout.Rgb24"/> or <see cref="PixelLayout.Rgba32"/> layout.</param>
    /// <param name="destination">At least <c>Width * Height * 3</c> bytes, not overlapping <paramref name="source"/>.</param>
    /// <returns>The number of bytes written, <c>Width * Height * 3</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> is empty, or <paramref name="destination"/> is too short or overlaps it.</exception>
    /// <exception cref="NotSupportedException">The pixel format of <paramref name="source"/> is in neither layout.</exception>
    public static int ToRgb24(ImageView source, Span<byte> destination)
    {
        var layout = CheckSource(source, nameof(ToRgb24));
        if (layout is not (PixelLayout.Rgb24 or PixelLayout.Rgba32))
            throw LayoutNotSupported(source, nameof(ToRgb24), "the Rgb24 or Rgba32 layout");
        int written = CheckDestination(source, destination, 3);

        if (TryGetBayerRed(source.PixelFormat, out int redX, out int redY))
        {
            DemosaicCore(source.Data, source.Width, source.Height, source.Stride, redX, redY, destination);
            return written;
        }

        (bool swap, int inBytes) = source.PixelFormat switch
        {
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED => (false, 3),
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED => (true, 3),
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED => (false, 4),
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED => (true, 4),
            _ => throw UnhandledFormat(source),
        };
        int width = source.Width;
        for (int y = 0; y < source.Height; y++)
        {
            var row = source.GetRow(y);
            var output = destination.Slice(y * width * 3, width * 3);
            if (inBytes == 3 && !swap)
            {
                row.CopyTo(output);
                continue;
            }

            for (int x = 0; x < width; x++)
            {
                int i = x * inBytes, o = x * 3;
                output[o] = row[swap ? i + 2 : i];
                output[o + 1] = row[i + 1];
                output[o + 2] = row[swap ? i : i + 2];
            }
        }

        return written;
    }

    /// <summary>
    /// Writes the image as packed R, G, B, A bytes, four per pixel: RGBA8 is copied, BGRA8 has
    /// red and blue swapped. The alpha byte is passed through as the camera sent it.
    /// </summary>
    /// <param name="source">A view in the <see cref="PixelLayout.Rgba32"/> layout.</param>
    /// <param name="destination">At least <c>Width * Height * 4</c> bytes, not overlapping <paramref name="source"/>.</param>
    /// <returns>The number of bytes written, <c>Width * Height * 4</c>.</returns>
    /// <exception cref="ArgumentException"><paramref name="source"/> is empty, or <paramref name="destination"/> is too short or overlaps it.</exception>
    /// <exception cref="NotSupportedException">The pixel format of <paramref name="source"/> is not in the <see cref="PixelLayout.Rgba32"/> layout.</exception>
    public static int ToRgba32(ImageView source, Span<byte> destination)
    {
        var layout = CheckSource(source, nameof(ToRgba32));
        if (layout != PixelLayout.Rgba32)
            throw LayoutNotSupported(source, nameof(ToRgba32), "the Rgba32 layout");
        int written = CheckDestination(source, destination, 4);

        bool swap = source.PixelFormat switch
        {
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED => false,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED => true,
            _ => throw UnhandledFormat(source),
        };
        int rowBytes = source.RowLength;
        for (int y = 0; y < source.Height; y++)
        {
            var row = source.GetRow(y);
            var output = destination.Slice(y * rowBytes, rowBytes);
            row.CopyTo(output);
            if (!swap)
                continue;
            for (int i = 0; i < rowBytes; i += 4)
                (output[i], output[i + 2]) = (output[i + 2], output[i]);
        }

        return written;
    }

    /// <summary>
    /// Bilinear demosaic of an 8-bit Bayer mosaic into packed R, G, B: the one kernel of
    /// <see cref="ToRgb24"/> and <c>ImageHelper.DemosaicBayer8</c> (K7). Pixel (x, y) is
    /// <c>source[y * stride + x]</c>; packed data has <c>stride == width</c>. The caller has
    /// checked that <paramref name="source"/> holds the whole mosaic and that
    /// <paramref name="rgb"/> holds <c>width * height * 3</c> bytes, all indices within int.
    /// </summary>
    internal static void DemosaicCore(ReadOnlySpan<byte> source, int width, int height, int stride, int redX, int redY, Span<byte> rgb)
    {
        Span<int> sum = stackalloc int[3];
        Span<int> count = stackalloc int[3];

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                sum.Clear();
                count.Clear();

                for (int ny = Math.Max(y - 1, 0); ny <= Math.Min(y + 1, height - 1); ny++)
                {
                    for (int nx = Math.Max(x - 1, 0); nx <= Math.Min(x + 1, width - 1); nx++)
                    {
                        int channel = BayerChannel(nx, ny, redX, redY);
                        sum[channel] += source[ny * stride + nx];
                        count[channel]++;
                    }
                }

                int ownChannel = BayerChannel(x, y, redX, redY);
                byte own = source[y * stride + x];
                int o = (y * width + x) * 3;
                for (int c = 0; c < 3; c++)
                {
                    rgb[o + c] = c == ownChannel
                        ? own
                        : count[c] == 0 ? (byte)0 : (byte)((sum[c] + count[c] / 2) / count[c]);
                }
            }
        }
    }

    /// <summary>Position of the red pixel inside the 2x2 cell of an 8-bit Bayer format; false for any other format.</summary>
    internal static bool TryGetBayerRed(uint pixelFormat, out int redX, out int redY)
    {
        (bool bayer, redX, redY) = pixelFormat switch
        {
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8 => (true, 0, 0),
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8 => (true, 1, 0),
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8 => (true, 0, 1),
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8 => (true, 1, 1),
            _ => (false, 0, 0),
        };
        return bayer;
    }

    /// <summary>0 = red, 1 = green, 2 = blue: the colour the Bayer pixel at (x, y) measures.</summary>
    private static int BayerChannel(int x, int y, int redX, int redY)
    {
        bool redRow = (y & 1) == redY;
        bool redColumn = (x & 1) == redX;
        return redRow == redColumn ? (redRow ? 0 : 2) : 1;
    }

    private static PixelLayout CheckSource(ImageView source, string conversion)
    {
        if (source.Width == 0)
            throw new ArgumentException($"{conversion} cannot convert an empty view (default(ImageView)).", nameof(source));
        return GetDisplayLayout(source.PixelFormat);
    }

    private static NotSupportedException LayoutNotSupported(ImageView source, string conversion, string accepted) =>
        new($"{conversion} accepts the pixel formats of {accepted}; pixel format 0x{source.PixelFormat:X8} " +
            $"is in the {GetDisplayLayout(source.PixelFormat)} layout.");

    // A format of the layout that the conversion does not handle: a table out of step with
    // GetDisplayLayout, never a silent fallback.
    private static NotSupportedException UnhandledFormat(ImageView source) =>
        new($"Pixel format 0x{source.PixelFormat:X8} has no conversion.");

    private static int CheckDestination(ImageView source, Span<byte> destination, int bytesPerPixel)
    {
        long needed = (long)source.Width * source.Height * bytesPerPixel;
        if (destination.Length < needed)
            throw new ArgumentException(
                $"Destination is too small for a {source.Width}x{source.Height} image. Required: {needed}, available: {destination.Length}.",
                nameof(destination));
        if (source.Data.Overlaps(destination))
            throw new ArgumentException("Destination overlaps the source image.", nameof(destination));
        return (int)needed;
    }
}
