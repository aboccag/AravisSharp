using AravisSharp.Imaging;
using AravisSharp.Native;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;

namespace AravisSharp.Examples;

/// <summary>
/// JPEG export with SixLabors.ImageSharp, on the binding's public imaging seam
/// (<see cref="AravisSharp.Buffer.ReadImage{TResult}"/> and <see cref="PixelConversion"/>).
/// </summary>
/// <remarks>
/// <para>
/// AravisSharp has no imaging dependency: <c>ImageHelper.SaveToJpeg</c> was removed in
/// 0.8.36.1. <see cref="SaveToJpeg"/> below is its replacement: copy it into the application,
/// which references ImageSharp itself and so chooses its version and accepts its license
/// (Six Labors Split License). ImageSharp 3.2 and later check for a Six Labors license key at
/// build time: without one a Debug build warns and a Release build fails.
/// </para>
/// <para>
/// Accepted pixel formats: those <see cref="PixelConversion.GetDisplayLayout"/> maps to a
/// layout. Mono8 to Mono16 give a one-channel greyscale JPEG (Mono10 to Mono16 scaled to 8 bits); RGB8,
/// BGR8, RGBA8, BGRA8 and the 8-bit Bayer formats give a colour JPEG (Bayer demosaiced
/// bilinearly, alpha dropped: JPEG has none).
/// </para>
/// </remarks>
public static class ImageSharpJpegExample
{
    public static void Run()
    {
        Console.WriteLine("=== JPEG export with ImageSharp ===\n");

        var deviceId = CameraPicker.Choose();
        if (deviceId == null)
            return;

        using var camera = new Camera(deviceId);
        Console.WriteLine($"Connected to: {camera.GetVendorName()} {camera.GetModelName()}");
        Console.WriteLine($"Pixel format: {camera.GetPixelFormat()}\n");

        string path = Path.GetFullPath($"aravis_frame_{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
        using (var buffer = camera.AcquireSingleFrame())
        {
            try
            {
                SaveToJpeg(buffer, path, quality: 90);
            }
            catch (NotSupportedException ex)
            {
                // A pixel format with no 8-bit display layout (Mono12Packed, Mono10p...).
                Console.WriteLine($"Not saved: {ex.Message}");
                return;
            }
        }

        // Read the file back, to show it is a JPEG of the frame's size.
        var info = Image.Identify(path);
        Console.WriteLine($"Saved {path}");
        Console.WriteLine($"  {info.Width} x {info.Height}, {info.PixelType.BitsPerPixel} bits per pixel, {new FileInfo(path).Length} bytes");
    }

    /// <summary>
    /// Saves the image of <paramref name="buffer"/> as a JPEG: the drop-in for the removed
    /// <c>ImageHelper.SaveToJpeg(buffer, path, quality)</c>.
    /// </summary>
    /// <exception cref="InvalidOperationException">The buffer status is not success, or it holds no whole image (thrown by <see cref="AravisSharp.Buffer.ReadImage{TResult}"/>).</exception>
    /// <exception cref="NotSupportedException">The pixel format has no display layout.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="quality"/> is not between 1 and 100.</exception>
    public static void SaveToJpeg(AravisSharp.Buffer buffer, string path, int quality = 90)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(quality, 100);
        if (buffer.Status != ArvBufferStatus.Success)
            throw new InvalidOperationException($"Cannot save buffer with status: {buffer.Status}");

        // The pixels are copied out while the buffer is held; the encoding runs after, on the copy.
        using Image image = buffer.ReadImage(ToImage);
        image.SaveAsJpeg(path, new JpegEncoder
        {
            Quality = quality,
            // ImageSharp does not infer it from L8: without it, a grey frame becomes a
            // three-channel YCbCr JPEG. Null keeps the encoder's default for colour frames.
            ColorType = image is Image<L8> ? JpegEncodingColor.Luminance : null,
        });
    }

    /// <summary>
    /// Copies a view into an ImageSharp image: <see cref="L8"/> for the grey layout,
    /// <see cref="Rgb24"/> for the colour ones.
    /// </summary>
    public static Image ToImage(ImageView view)
    {
        switch (PixelConversion.GetDisplayLayout(view.PixelFormat))
        {
            case PixelLayout.Gray8:
            {
                var grey = new byte[checked(view.Width * view.Height)];
                PixelConversion.ToGray8(view, grey);
                return Image.LoadPixelData<L8>(grey, view.Width, view.Height);
            }
            case PixelLayout.Rgb24:
            case PixelLayout.Rgba32:
            {
                var rgb = new byte[checked(view.Width * view.Height * 3)];
                PixelConversion.ToRgb24(view, rgb);
                return Image.LoadPixelData<Rgb24>(rgb, view.Width, view.Height);
            }
            default:
                throw new NotSupportedException($"No JPEG for pixel format 0x{view.PixelFormat:X8}.");
        }
    }
}
