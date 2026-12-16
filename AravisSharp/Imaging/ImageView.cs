namespace AravisSharp.Imaging;

/// <summary>
/// Reads the <see cref="ImageView"/> that <see cref="Buffer.ReadImage{TResult}"/> hands out,
/// while the buffer is held.
/// </summary>
/// <typeparam name="TResult">What the reader returns. It cannot hold the view: the view is a
/// <c>ref struct</c>.</typeparam>
/// <param name="view">The image of the buffer, valid only until the reader returns.</param>
/// <returns>Anything computed from the pixels, a copy of them for example.</returns>
public delegate TResult ImageViewReader<TResult>(ImageView view);

/// <summary>
/// A read-only view of one image: its pixels in rows, with the row padding of the camera, and
/// its pixel format. It does not interpret the pixels: <see cref="PixelConversion"/> does.
/// </summary>
/// <remarks>
/// <para>
/// A <c>ref struct</c>: it lives on the stack and cannot be stored in a field, boxed or captured,
/// so a view handed out by <see cref="Buffer.ReadImage{TResult}"/> cannot outlive the callback
/// that received it.
/// </para>
/// <para>
/// Sizes: the row length is <see cref="Width"/> * <see cref="BytesPerPixel"/>; the stride, the
/// distance between the starts of two rows, is the row length plus the row padding; the whole
/// image is <c>Stride * (Height - 1) + RowLength</c> bytes, the last row's padding being
/// optional. Only pixel formats whose bits per pixel are a whole number of bytes are accepted:
/// packed formats such as Mono12Packed or Mono10p are not.
/// </para>
/// <para>
/// <c>default(ImageView)</c> is an empty view: <see cref="Width"/> and <see cref="Height"/> are
/// 0, <see cref="Data"/> is empty, and the conversions refuse it.
/// </para>
/// </remarks>
public readonly ref struct ImageView
{
    private readonly ReadOnlySpan<byte> _data;

    /// <summary>Creates a view of an image held in <paramref name="data"/>, after checking that it holds a whole image.</summary>
    /// <param name="data">The image: <paramref name="height"/> rows <paramref name="stride"/> bytes apart. Bytes past the whole image are ignored.</param>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="stride">Bytes from the start of one row to the start of the next: the row length plus any row padding.</param>
    /// <param name="pixelFormat">An <c>ArvPixelFormat</c> value (GenICam PFNC), as <see cref="Buffer.PixelFormat"/> returns it; the constants are in <c>ArvPixelFormat</c>.</param>
    /// <exception cref="NotSupportedException"><paramref name="pixelFormat"/> gives 0 bits per pixel, or bits per pixel that are not a multiple of 8 (a packed format). Checked first.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is not positive, or <paramref name="stride"/> is below the row length.</exception>
    /// <exception cref="ArgumentException"><paramref name="data"/> is shorter than the whole image, or the whole image is larger than <see cref="int.MaxValue"/> bytes.</exception>
    public ImageView(ReadOnlySpan<byte> data, int width, int height, int stride, uint pixelFormat)
    {
        var fault = Validate(data.Length, width, height, pixelFormat, stride, 0, out int bytesPerPixel, out int wholeImage);
        switch (fault)
        {
            case Fault.None:
                break;
            case Fault.Format:
                throw FormatNotSupported(pixelFormat);
            case Fault.Width:
                throw new ArgumentOutOfRangeException(nameof(width), width, "Image width must be positive.");
            case Fault.Height:
                throw new ArgumentOutOfRangeException(nameof(height), height, "Image height must be positive.");
            case Fault.Stride:
                throw new ArgumentOutOfRangeException(nameof(stride), stride,
                    $"The stride must be at least the row length, {(long)width * bytesPerPixel} bytes.");
            case Fault.TooLarge:
            case Fault.StrideTooLarge:
                throw new ArgumentException(
                    $"A {width}x{height} image with a stride of {stride} bytes is larger than {int.MaxValue} bytes.", nameof(data));
            default:
                throw new ArgumentException(
                    $"Image data is too small for a {width}x{height} image with a stride of {stride} bytes. " +
                    $"Required: {WholeImage(width, height, bytesPerPixel, stride)}, available: {data.Length}.", nameof(data));
        }

        _data = data.Slice(0, wholeImage);
        Width = width;
        Height = height;
        Stride = stride;
        BytesPerPixel = bytesPerPixel;
        PixelFormat = pixelFormat;
    }

    /// <summary>
    /// The view of a buffer's image (<see cref="Buffer.ReadImage{TResult}"/>): same checks as
    /// the constructor, the padding given instead of the stride, and
    /// <see cref="InvalidOperationException"/> for everything but the pixel format, since the
    /// sizes come from the buffer and not from the caller.
    /// </summary>
    /// <exception cref="NotSupportedException">The pixel format gives 0 bits per pixel or a packed format. Checked first.</exception>
    /// <exception cref="InvalidOperationException">Width or height not positive, negative padding, a stride or whole image larger than <see cref="int.MaxValue"/> bytes, or a payload shorter than the whole image; each with its own message.</exception>
    internal static ImageView FromPayload(ReadOnlySpan<byte> payload, int width, int height, int xPadding, uint pixelFormat)
    {
        var fault = Validate(payload.Length, width, height, pixelFormat, null, xPadding, out int bytesPerPixel, out _);
        switch (fault)
        {
            case Fault.None:
                break;
            case Fault.Format:
                throw FormatNotSupported(pixelFormat);
            case Fault.Width:
                throw new InvalidOperationException($"The buffer's image width must be positive: {width}.");
            case Fault.Height:
                throw new InvalidOperationException($"The buffer's image height must be positive: {height}.");
            case Fault.Stride:
                throw new InvalidOperationException($"The buffer's row padding must not be negative: {xPadding}.");
            case Fault.StrideTooLarge:
                throw new InvalidOperationException(
                    $"The buffer's stride, {(long)width * bytesPerPixel + xPadding} bytes ({xPadding} bytes of row padding), is larger than {int.MaxValue} bytes.");
            case Fault.TooLarge:
                throw new InvalidOperationException(
                    $"A {width}x{height} image with {xPadding} bytes of row padding is larger than {int.MaxValue} bytes.");
            default:
                // A short payload: the message of the exports before #24.
                throw new InvalidOperationException(
                    $"Buffer holds {payload.Length} bytes, too few for a {width}x{height} image with {xPadding} bytes of row padding.");
        }

        return new ImageView(payload, width, height, checked(width * bytesPerPixel + xPadding), pixelFormat);
    }

    /// <summary>Width in pixels.</summary>
    public int Width { get; }

    /// <summary>Height in pixels (rows).</summary>
    public int Height { get; }

    /// <summary>Bytes from the start of one row to the start of the next: <see cref="RowLength"/> plus the row padding.</summary>
    public int Stride { get; }

    /// <summary>Bytes of pixels in one row, padding excluded: <see cref="Width"/> * <see cref="BytesPerPixel"/>.</summary>
    public int RowLength => Width * BytesPerPixel;

    /// <summary>The <c>ArvPixelFormat</c> value (GenICam PFNC) of the pixels; the constants are in <c>ArvPixelFormat</c>.</summary>
    public uint PixelFormat { get; }

    /// <summary>Bytes per pixel: the bits per pixel of <see cref="PixelFormat"/> (PFNC bits 16-23) divided by 8.</summary>
    public int BytesPerPixel { get; }

    /// <summary>
    /// The whole image, exactly: <c>Stride * (Height - 1) + RowLength</c> bytes, row padding
    /// included between the rows, none after the last one.
    /// </summary>
    public ReadOnlySpan<byte> Data => _data;

    /// <summary>The pixels of row <paramref name="y"/>: <see cref="RowLength"/> bytes starting at <c>y * Stride</c>, padding excluded.</summary>
    /// <param name="y">The row, from 0 (top) to <see cref="Height"/> - 1.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="y"/> is outside [0, <see cref="Height"/>).</exception>
    public ReadOnlySpan<byte> GetRow(int y)
    {
        if ((uint)y >= (uint)Height)
            throw new ArgumentOutOfRangeException(nameof(y), y, $"The row must be between 0 and {Height - 1}.");
        // y * Stride + RowLength <= the whole image, checked to fit in an int.
        return _data.Slice(y * Stride, RowLength);
    }

    private enum Fault { None, Format, Width, Height, Stride, StrideTooLarge, TooLarge, TooShort }

    /// <summary>
    /// The one validation of the constructor and of <see cref="FromPayload"/> (K3), in long
    /// arithmetic: the stride is <paramref name="stride"/>, or the row length plus
    /// <paramref name="xPadding"/> when it is null.
    /// </summary>
    private static Fault Validate(int dataLength, int width, int height, uint pixelFormat, long? stride, long xPadding,
        out int bytesPerPixel, out int wholeImage)
    {
        bytesPerPixel = 0;
        wholeImage = 0;

        int bits = PixelFormatInfo.BitsPerPixel(pixelFormat);
        if (bits == 0 || bits % 8 != 0)
            return Fault.Format;
        bytesPerPixel = bits / 8;

        if (width <= 0)
            return Fault.Width;
        if (height <= 0)
            return Fault.Height;

        long rowLength = (long)width * bytesPerPixel;
        long actualStride = stride ?? rowLength + xPadding;
        if (actualStride < rowLength)
            return Fault.Stride;

        if (actualStride > int.MaxValue)
            return Fault.StrideTooLarge;
        long whole = WholeImage(width, height, bytesPerPixel, actualStride);
        if (whole > int.MaxValue)
            return Fault.TooLarge;
        if (dataLength < whole)
            return Fault.TooShort;

        wholeImage = (int)whole;
        return Fault.None;
    }

    private static long WholeImage(int width, int height, int bytesPerPixel, long stride) =>
        stride * (height - 1L) + (long)width * bytesPerPixel;

    private static NotSupportedException FormatNotSupported(uint pixelFormat) =>
        new($"Pixel format 0x{pixelFormat:X8} has {PixelFormatInfo.BitsPerPixel(pixelFormat)} bits per pixel: " +
            "only formats of whole bytes per pixel can be viewed.");
}
