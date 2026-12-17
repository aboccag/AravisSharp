using System.Buffers.Binary;
using System.IO.Compression;

namespace AravisSharp.Imaging;

/// <summary>
/// Writes packed 8-bit pixels as a PNG (ISO/IEC 15948) with code of the binding only (#25):
/// signature, <c>IHDR</c>, one or more <c>IDAT</c> and <c>IEND</c>, no ancillary chunk. Bit
/// depth 8; colour type 0 (greyscale), 2 (RGB) or 6 (RGB with alpha); no interlace. Every row
/// carries filter type 0 (None) and the rows are compressed with the framework's
/// <see cref="ZLibStream"/>.
/// </summary>
internal static class PngEncoder
{
    /// <summary>The most data one <c>IDAT</c> chunk carries.</summary>
    internal const int MaxIdatLength = 64 * 1024;

    private static ReadOnlySpan<byte> Signature => new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>
    /// Writes <paramref name="pixels"/>, rows of <c>width * channels</c> bytes with no padding,
    /// as a PNG to <paramref name="output"/>. Bytes past the image are ignored.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="layout"/> is not Gray8, Rgb24 or Rgba32, or a size is not positive.</exception>
    /// <exception cref="ArgumentException"><paramref name="pixels"/> holds less than a whole image.</exception>
    internal static void Write(System.IO.Stream output, ReadOnlySpan<byte> pixels, int width, int height, PixelLayout layout)
    {
        ArgumentNullException.ThrowIfNull(output);
        (byte colorType, int channels) = layout switch
        {
            PixelLayout.Gray8 => ((byte)0, 1),
            PixelLayout.Rgb24 => ((byte)2, 3),
            PixelLayout.Rgba32 => ((byte)6, 4),
            _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "PNG is written from Gray8, Rgb24 or Rgba32 pixels only."),
        };
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);

        long rowBytes = (long)width * channels;
        if (pixels.Length < rowBytes * height)
            throw new ArgumentException($"{pixels.Length} bytes hold less than a {width}x{height} image of {channels} byte(s) per pixel.", nameof(pixels));

        output.Write(Signature);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], height);
        ihdr[8] = 8;          // bit depth
        ihdr[9] = colorType;
        ihdr[10] = 0;         // compression method: deflate
        ihdr[11] = 0;         // filter method: adaptive, five filter types
        ihdr[12] = 0;         // no interlace
        WriteChunk(output, "IHDR"u8, ihdr);

        var idat = new IdatStream(output);
        using (var zlib = new ZLibStream(idat, CompressionLevel.Optimal, leaveOpen: true))
        {
            ReadOnlySpan<byte> filterNone = stackalloc byte[] { 0 };
            for (int y = 0; y < height; y++)
            {
                zlib.Write(filterNone);
                zlib.Write(pixels.Slice((int)(y * rowBytes), (int)rowBytes));
            }
        }
        // Only once the zlib stream has written its end: on an exception nothing more is written.
        idat.Complete();

        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
    }

    private static void WriteChunk(System.IO.Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
        output.Write(word);
        output.Write(type);
        output.Write(data);
        // The CRC covers the chunk type and data, not the length.
        uint crc = Crc32.Append(Crc32.Append(0xFFFFFFFF, type), data) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(word, crc);
        output.Write(word);
    }

    /// <summary>
    /// A write-only stream that cuts what is written to it into <c>IDAT</c> chunks of at most
    /// <see cref="MaxIdatLength"/> bytes, so the compressed image is never held whole. The last,
    /// shorter chunk is written by <see cref="Complete"/>.
    /// </summary>
    private sealed class IdatStream : System.IO.Stream
    {
        private readonly System.IO.Stream _output;
        private readonly byte[] _chunk = new byte[MaxIdatLength];
        private int _length;
        private bool _completed;

        public IdatStream(System.IO.Stream output) => _output = output;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => !_completed;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_completed)
                throw new InvalidOperationException("The IDAT chunks are complete.");
            while (!buffer.IsEmpty)
            {
                int take = Math.Min(buffer.Length, _chunk.Length - _length);
                buffer[..take].CopyTo(_chunk.AsSpan(_length));
                _length += take;
                buffer = buffer[take..];
                if (_length == _chunk.Length)
                    EmitChunk();
            }
        }

        // Flush is called by ZLibStream; a chunk is emitted only when full or at the end, so
        // flushing never produces short chunks in the middle of the image.
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        /// <summary>Writes the last chunk, if any data is left. Nothing can be written after.</summary>
        public void Complete()
        {
            if (_completed)
                return;
            _completed = true;
            if (_length > 0)
                EmitChunk();
        }

        private void EmitChunk()
        {
            WriteChunk(_output, "IDAT"u8, _chunk.AsSpan(0, _length));
            _length = 0;
        }
    }
}
