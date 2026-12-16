namespace AravisSharp.Imaging;

public delegate TResult ImageViewReader<TResult>(ImageView view);

public readonly ref struct ImageView
{
    public ImageView(ReadOnlySpan<byte> data, int width, int height, int stride, uint pixelFormat)
        => throw new NotImplementedException();

    internal static ImageView FromPayload(ReadOnlySpan<byte> payload, int width, int height, int xPadding, uint pixelFormat)
        => throw new NotImplementedException();

    public int Width => throw new NotImplementedException();
    public int Height => throw new NotImplementedException();
    public int Stride => throw new NotImplementedException();
    public int RowLength => throw new NotImplementedException();
    public uint PixelFormat => throw new NotImplementedException();
    public int BytesPerPixel => throw new NotImplementedException();
    public ReadOnlySpan<byte> Data => throw new NotImplementedException();
    public ReadOnlySpan<byte> GetRow(int y) => throw new NotImplementedException();
}
