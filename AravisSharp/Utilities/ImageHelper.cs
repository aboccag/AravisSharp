using AravisSharp.Imaging;
using AravisSharp.Native;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace AravisSharp.Utilities;

/// <summary>
/// Helper utilities for working with Aravis buffers and images
/// </summary>
public static class ImageHelper
{
    /// <summary>
    /// Saves a buffer to a raw binary file
    /// </summary>
    public static void SaveToRawFile(AravisSharp.Buffer buffer, string filename)
    {
        if (buffer.Status != ArvBufferStatus.Success)
        {
            throw new InvalidOperationException($"Cannot save buffer with status: {buffer.Status}");
        }

        var data = buffer.CopyData();
        File.WriteAllBytes(filename, data);
    }

    /// <summary>
    /// Saves a buffer to a PGM file (for mono images)
    /// </summary>
    /// <exception cref="InvalidOperationException">The buffer status is not success, its image lies outside its data, or it holds less than a whole image. No file is created.</exception>
    /// <exception cref="NotSupportedException">The pixel format is not Mono8, or the buffer holds no image (it has no part, its payload type is not an image one, or its part 0 is not a 2D image). No file is created.</exception>
    public static void SaveToPgm(AravisSharp.Buffer buffer, string filename)
    {
        EnsureSuccess(buffer);
        EnsureImage(buffer, "PGM format");

        var pixelFormat = buffer.PixelFormat;

        // Only support mono 8-bit for PGM
        if (pixelFormat != ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8)
        {
            throw new NotSupportedException($"PGM format only supports MONO_8. Current format: 0x{pixelFormat:X8}");
        }

        // The buffer is held while its memory is written out; the header's sizes come from the
        // same view as the rows, read under the same hold. The file is created once the view
        // has been checked, so a refused buffer leaves no file.
        buffer.ReadImage(view =>
        {
            using var file = File.Create(filename);
            // PGM allows exactly one whitespace byte after maxval, so write "\n", never "\r\n".
            file.Write(System.Text.Encoding.ASCII.GetBytes($"P5\n{view.Width} {view.Height}\n255\n"));
            for (int y = 0; y < view.Height; y++)
                file.Write(view.GetRow(y));
            return 0;
        });
    }

    /// <summary>
    /// Saves a buffer to a PNG file. Accepted pixel formats: Mono8, Mono10, Mono12, Mono14 and
    /// Mono16 (scaled to 8 bits), RGB8, BGR8, RGBA8, BGRA8, and the 8-bit Bayer formats
    /// BayerRG8, BayerGR8, BayerGB8 and BayerBG8, which are demosaiced bilinearly to RGB
    /// (see <see cref="DemosaicBayer8"/>; a diagnostics path with no performance budget).
    /// </summary>
    /// <exception cref="InvalidOperationException">The buffer status is not success, its image lies outside its data, or it holds less than a whole image.</exception>
    /// <exception cref="NotSupportedException">Any other pixel format, or a buffer that holds no image (it has no part, its payload type is not an image one, or its part 0 is not a 2D image); <see cref="AravisSharp.Buffer.ReadImage{TResult}"/> throws <see cref="InvalidOperationException"/> for the latter.</exception>
    public static void SaveToPng(AravisSharp.Buffer buffer, string filename)
    {
        EnsureSuccess(buffer);
        EnsureImage(buffer, "PNG saving");
        var pixelFormat = buffer.PixelFormat;
        if (!IsImageSharpFormat(pixelFormat))
            throw new NotSupportedException($"PNG saving not supported for pixel format: {GetPixelFormatName(pixelFormat)} (0x{pixelFormat:X8})");

        Encode(buffer.ReadImage(Pack), filename, jpegQuality: null);
    }

    /// <summary>
    /// Saves a buffer to a JPEG file. Accepted pixel formats: Mono8, RGB8, and the 8-bit Bayer
    /// formats BayerRG8, BayerGR8, BayerGB8 and BayerBG8, which are demosaiced bilinearly to
    /// RGB (see <see cref="DemosaicBayer8"/>; a diagnostics path with no performance budget).
    /// </summary>
    /// <exception cref="InvalidOperationException">The buffer status is not success, its image lies outside its data, or it holds less than a whole image.</exception>
    /// <exception cref="NotSupportedException">Any other pixel format, or a buffer that holds no image (it has no part, its payload type is not an image one, or its part 0 is not a 2D image); <see cref="AravisSharp.Buffer.ReadImage{TResult}"/> throws <see cref="InvalidOperationException"/> for the latter.</exception>
    public static void SaveToJpeg(AravisSharp.Buffer buffer, string filename, int quality = 90)
    {
        EnsureSuccess(buffer);
        EnsureImage(buffer, "JPEG saving");
        var pixelFormat = buffer.PixelFormat;
        if (pixelFormat != ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8 &&
            pixelFormat != ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED &&
            !IsBayerFormat(pixelFormat))
            throw new NotSupportedException($"JPEG saving not supported for pixel format: {GetPixelFormatName(pixelFormat)}");

        Encode(buffer.ReadImage(Pack), filename, quality);
    }

    private static void EnsureSuccess(AravisSharp.Buffer buffer)
    {
        if (buffer.Status != ArvBufferStatus.Success)
        {
            throw new InvalidOperationException($"Cannot save buffer with status: {buffer.Status}");
        }
    }

    /// <summary>
    /// Refuses, as an unsupported format (AC-6, spec addendum B), a buffer that holds no image:
    /// a payload type that is not an image one, or a part 0 that is not a 2D image. Checked
    /// before the pixel format, whose getter logs a GLib critical on such a buffer.
    /// </summary>
    private static void EnsureImage(AravisSharp.Buffer buffer, string export)
    {
        if (buffer.DescribeNonImage() is string reason)
            throw new NotSupportedException($"{export} not supported for a buffer that holds no image: {reason}.");
    }

    private static bool IsImageSharpFormat(uint pixelFormat)
    {
        return IsMonoFormat(pixelFormat) || IsColorFormat(pixelFormat) || IsBayerFormat(pixelFormat);
    }

    /// <summary>
    /// The PNG of <see cref="SaveToPng(AravisSharp.Buffer, string)"/>, from a view: the path the
    /// buffer's pixels take once they are held, for formats the fake camera cannot produce.
    /// </summary>
    internal static void SaveToPng(ImageView view, string filename) => Encode(Pack(view), filename, jpegQuality: null);

    /// <summary>Packed 8-bit pixels in a display layout, copied out of a buffer.</summary>
    private readonly record struct PackedImage(byte[] Pixels, int Width, int Height, PixelLayout Layout);

    /// <summary>
    /// Copies the view's pixels, converted to their display layout: grey for Mono8 to Mono16
    /// (scaled to 8 bits), RGB for RGB8, BGR8 and the 8-bit Bayer formats, RGBA for RGBA8 and
    /// BGRA8. Nothing refers to the buffer once it returns.
    /// </summary>
    private static PackedImage Pack(ImageView view)
    {
        var layout = PixelConversion.GetDisplayLayout(view.PixelFormat);
        int channels = layout switch
        {
            PixelLayout.Gray8 => 1,
            PixelLayout.Rgb24 => 3,
            PixelLayout.Rgba32 => 4,
            _ => throw new NotSupportedException($"Unsupported pixel format: {GetPixelFormatName(view.PixelFormat)} (0x{view.PixelFormat:X8})"),
        };

        var pixels = new byte[checked((long)view.Width * view.Height * channels)];
        _ = layout switch
        {
            PixelLayout.Gray8 => PixelConversion.ToGray8(view, pixels),
            PixelLayout.Rgb24 => PixelConversion.ToRgb24(view, pixels),
            _ => PixelConversion.ToRgba32(view, pixels),
        };
        return new PackedImage(pixels, view.Width, view.Height, layout);
    }

    /// <summary>
    /// Writes packed pixels as a PNG with the binding's own encoder (#25), or as a JPEG when
    /// <paramref name="jpegQuality"/> is given. The JPEG branch is the only place that calls
    /// ImageSharp. The file is created only here, once the pixels are packed.
    /// </summary>
    private static void Encode(PackedImage packed, string filename, int? jpegQuality)
    {
        if (jpegQuality is null)
        {
            using var file = File.Create(filename);
            PngEncoder.Write(file, packed.Pixels, packed.Width, packed.Height, packed.Layout);
            return;
        }

        using Image image = packed.Layout switch
        {
            PixelLayout.Gray8 => Image.LoadPixelData<L8>(packed.Pixels, packed.Width, packed.Height),
            PixelLayout.Rgb24 => Image.LoadPixelData<Rgb24>(packed.Pixels, packed.Width, packed.Height),
            _ => Image.LoadPixelData<Rgba32>(packed.Pixels, packed.Width, packed.Height),
        };

        image.SaveAsJpeg(filename, new SixLabors.ImageSharp.Formats.Jpeg.JpegEncoder { Quality = jpegQuality.Value });
    }

    /// <summary>
    /// Converts an 8-bit Bayer mosaic to packed RGB (3 bytes per pixel) with bilinear
    /// interpolation: each missing colour is the mean, rounded half up, of the pixels that
    /// carry it in the 3x3 window around the pixel, the window being clipped at the image border.
    /// </summary>
    /// <param name="data">Mosaic data, one byte per pixel, rows of <paramref name="width"/> bytes with no padding.
    /// Bytes past <c>width * height</c> are ignored.</param>
    /// <param name="width">Image width in pixels</param>
    /// <param name="height">Image height in pixels</param>
    /// <param name="pixelFormat">One of the 8-bit Bayer formats: BayerRG8, BayerGR8, BayerGB8 or BayerBG8
    /// (GenICam PFNC naming, the first two letters are the top-left 2x2 cell's first row).</param>
    /// <returns>A new array of <c>width * height * 3</c> bytes, packed R, G, B.</returns>
    /// <remarks>
    /// A diagnostics helper with no performance budget: it runs in managed code, reads up to
    /// nine pixels per output pixel and allocates the whole RGB image. Each pixel keeps its own
    /// measured sample. A colour absent from the window, which happens only on images one
    /// pixel wide or one pixel high, is 0.
    /// </remarks>
    /// <exception cref="NotSupportedException"><paramref name="pixelFormat"/> is not an 8-bit Bayer format.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="data"/> holds fewer than <c>width * height</c> bytes.</exception>
    public static byte[] DemosaicBayer8(ReadOnlySpan<byte> data, int width, int height, uint pixelFormat)
    {
        // Position of the red pixel inside the 2x2 Bayer cell
        if (!PixelConversion.TryGetBayerRed(pixelFormat, out int redX, out int redY))
            throw new NotSupportedException($"Not an 8-bit Bayer format: {GetPixelFormatName(pixelFormat)}");

        if (width <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), width, "Image width must be positive.");
        if (height <= 0)
            throw new ArgumentOutOfRangeException(nameof(height), height, "Image height must be positive.");

        // In long: width * height in int can wrap and pass the length check.
        long pixelCount = (long)width * height;
        if (data.Length < pixelCount)
            throw new ArgumentException($"Bayer data is too small for a {width}x{height} image. Required: {pixelCount}, available: {data.Length}.", nameof(data));

        // pixelCount <= data.Length <= int.MaxValue, so every pixel index below fits in int,
        // and so does every RGB index once the array is allocated.
        var rgb = new byte[checked(pixelCount * 3)];
        // The one demosaic kernel, shared with PixelConversion.ToRgb24: packed rows, stride = width.
        PixelConversion.DemosaicCore(data, width, height, width, redX, redY, rgb);
        return rgb;
    }

    /// <summary>
    /// Gets a string representation of a pixel format
    /// </summary>
    public static string GetPixelFormatName(uint pixelFormat)
    {
        return pixelFormat switch
        {
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8 => "Mono8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10 => "Mono10",
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12 => "Mono12",
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14 => "Mono14",
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16 => "Mono16",
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8 => "BayerGR8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8 => "BayerRG8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8 => "BayerGB8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8 => "BayerBG8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED => "RGB8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED => "BGR8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED => "RGBA8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED => "BGRA8",
            ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_PACKED => "YUV422",
            ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_YUYV_PACKED => "YUYV",
            _ => $"Unknown (0x{pixelFormat:X8})"
        };
    }

    /// <summary>
    /// Calculates the bytes per pixel for a given pixel format
    /// </summary>
    public static int GetBytesPerPixel(uint pixelFormat)
    {
        return pixelFormat switch
        {
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8 => 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10 => 2,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12 => 2,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14 => 2,
            ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16 => 2,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8 => 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8 => 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8 => 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8 => 1,
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED => 3,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED => 3,
            ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED => 4,
            ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED => 4,
            ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_PACKED => 2,
            ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_YUYV_PACKED => 2,
            _ => throw new NotSupportedException($"Unknown pixel format: 0x{pixelFormat:X8}")
        };
    }

    /// <summary>
    /// Calculates expected buffer size for given dimensions and pixel format
    /// </summary>
    public static int CalculateBufferSize(int width, int height, uint pixelFormat)
    {
        var bytesPerPixel = GetBytesPerPixel(pixelFormat);
        return width * height * bytesPerPixel;
    }

    /// <summary>
    /// Checks if a pixel format is a Bayer pattern
    /// </summary>
    public static bool IsBayerFormat(uint pixelFormat)
    {
        return pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8;
    }

    /// <summary>
    /// Checks if a pixel format is monochrome
    /// </summary>
    public static bool IsMonoFormat(uint pixelFormat)
    {
        return pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14 ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16;
    }

    /// <summary>
    /// Checks if a pixel format is color
    /// </summary>
    public static bool IsColorFormat(uint pixelFormat)
    {
        return pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED ||
               pixelFormat == ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED;
    }
}
