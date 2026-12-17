using AravisSharp.Imaging;
using AravisSharp.Native;
using OpenCvSharp;

namespace AravisSharp.Examples;

/// <summary>
/// A frame handed to OpenCV as a <see cref="Mat"/> with OpenCvSharp, on the binding's public
/// imaging seam (<see cref="AravisSharp.Buffer.ReadImage{TResult}"/> and
/// <see cref="PixelConversion"/>).
/// </summary>
/// <remarks>
/// <para>
/// AravisSharp has no imaging dependency: copy <see cref="ToMat(AravisSharp.Buffer)"/> into the
/// application, which references OpenCvSharp itself (Apache-2.0) and chooses its version. This
/// project references the managed <c>OpenCvSharp4</c> package only: OpenCV's native library
/// comes from a runtime package the application adds for its platform, for example
/// <c>OpenCvSharp4.runtime.win</c> or <c>OpenCvSharp4.official.runtime.linux-x64</c>.
/// Without one, the first <see cref="Mat"/> throws and <see cref="Run"/> says so.
/// </para>
/// <para>
/// The <see cref="Mat"/> owns a copy of the pixels: it stays valid after the buffer is pushed
/// back to the stream or disposed. Mono8 to Mono16 give a <c>CV_8UC1</c> (Mono10 to Mono16
/// scaled to 8 bits); RGB8, BGR8, RGBA8, BGRA8 and the 8-bit Bayer formats give a
/// <c>CV_8UC3</c> in OpenCV's B, G, R order.
/// </para>
/// </remarks>
public static class OpenCvSharpMatExample
{
    public static void Run()
    {
        Console.WriteLine("=== Frame to an OpenCV Mat with OpenCvSharp ===\n");

        var deviceId = CameraPicker.Choose();
        if (deviceId == null)
            return;

        using var camera = new Camera(deviceId);
        Console.WriteLine($"Connected to: {camera.GetVendorName()} {camera.GetModelName()}");
        Console.WriteLine($"Pixel format: {camera.GetPixelFormat()}\n");

        using var buffer = camera.AcquireSingleFrame();
        Mat mat;
        try
        {
            mat = ToMat(buffer);
        }
        catch (NotSupportedException ex)
        {
            // A pixel format with no 8-bit display layout (Mono12Packed, Mono10p...).
            Console.WriteLine($"No Mat: {ex.Message}");
            return;
        }
        catch (Exception ex) when (ex is DllNotFoundException or TypeInitializationException { InnerException: DllNotFoundException })
        {
            Console.WriteLine("OpenCV's native library was not found. Add the OpenCvSharp4 runtime package of");
            Console.WriteLine("your platform to the application (OpenCvSharp4.runtime.win,");
            Console.WriteLine("OpenCvSharp4.official.runtime.linux-x64, ...).");
            Console.WriteLine($"  {ex.GetType().Name}: {ex.InnerException?.Message ?? ex.Message}");
            return;
        }

        using (mat)
        {
            var mean = mat.Mean();
            Console.WriteLine($"Mat: {mat.Cols} x {mat.Rows}, type {mat.Type()}, {mat.Channels()} channel(s)");
            Console.WriteLine(mat.Channels() == 1
                ? $"  mean grey level: {mean.Val0:F1}"
                : $"  mean B, G, R: {mean.Val0:F1}, {mean.Val1:F1}, {mean.Val2:F1}");
        }
    }

    /// <summary>
    /// Copies the image of <paramref name="buffer"/> into a new <see cref="Mat"/>:
    /// <c>CV_8UC1</c> for the grey layout, <c>CV_8UC3</c> in B, G, R order for the colour ones.
    /// The caller disposes it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The buffer status is not success, or it holds no whole image (thrown by <see cref="AravisSharp.Buffer.ReadImage{TResult}"/>).</exception>
    /// <exception cref="NotSupportedException">The pixel format has no display layout.</exception>
    public static Mat ToMat(AravisSharp.Buffer buffer)
    {
        if (buffer.Status != ArvBufferStatus.Success)
            throw new InvalidOperationException($"Cannot read buffer with status: {buffer.Status}");

        return buffer.ReadImage(ToMat);
    }

    /// <summary>Copies a view into a new <see cref="Mat"/>, as <see cref="ToMat(AravisSharp.Buffer)"/>.</summary>
    public static Mat ToMat(ImageView view)
    {
        var layout = PixelConversion.GetDisplayLayout(view.PixelFormat);
        var type = layout switch
        {
            PixelLayout.Gray8 => MatType.CV_8UC1,
            PixelLayout.Rgb24 or PixelLayout.Rgba32 => MatType.CV_8UC3,
            _ => throw new NotSupportedException($"No Mat for pixel format 0x{view.PixelFormat:X8}."),
        };

        // A Mat created with its size is continuous: rows of Width * channels bytes, no
        // padding, the packed layout PixelConversion writes. The pixels go straight into it.
        var mat = new Mat(view.Height, view.Width, type);
        try
        {
            Span<byte> pixels;
            unsafe
            {
                pixels = new Span<byte>((void*)mat.Data, checked((int)(mat.Total() * mat.ElemSize())));
            }

            if (layout == PixelLayout.Gray8)
            {
                PixelConversion.ToGray8(view, pixels);
            }
            else
            {
                PixelConversion.ToRgb24(view, pixels);
                Cv2.CvtColor(mat, mat, ColorConversionCodes.RGB2BGR);
            }

            return mat;
        }
        catch
        {
            mat.Dispose();
            throw;
        }
    }
}
