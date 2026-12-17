using System.Text;
using AravisSharp.Imaging;
using AravisSharp.Native;
using AravisSharp.Utilities;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #25: the dependency-free PNG encoder (<see cref="PngEncoder"/>, <see cref="Crc32"/>)
/// behind <see cref="ImageHelper.SaveToPng(Buffer, string)"/>. Every file is read back with
/// <see cref="TestPngReader"/>, which shares no code with the encoder.
/// </summary>
public class PngEncoderTests
{
    #region CRC-32 (AC-2)

    [Fact]
    public void Crc32_CheckValue_Is0xCBF43926()
    {
        // The check value of CRC-32/ISO-HDLC, the CRC of PNG.
        Assert.Equal(0xCBF43926u, Crc32.Compute(Encoding.ASCII.GetBytes("123456789")));
        Assert.Equal(0u, Crc32.Compute(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void Crc32_MatchesTheBitwiseReference_WholeAndAppended()
    {
        var data = new byte[1031];
        new Random(25).NextBytes(data);
        uint expected = TestPngReader.BitwiseCrc32(data);

        Assert.Equal(expected, Crc32.Compute(data));
        uint running = Crc32.Append(0xFFFFFFFF, data.AsSpan(0, 7));
        running = Crc32.Append(running, data.AsSpan(7));
        Assert.Equal(expected, running ^ 0xFFFFFFFF);
    }

    #endregion

    #region Structure and pixels (AC-1, AC-2, AC-5)

    [Theory]
    [InlineData(PixelLayout.Gray8, 0, 1)]
    [InlineData(PixelLayout.Rgb24, 2, 3)]
    [InlineData(PixelLayout.Rgba32, 6, 4)]
    public void Write_OnePixel_DecodesForEachColourType(PixelLayout layout, byte colorType, int channels)
    {
        var pixels = new byte[] { 10, 20, 30, 40 }.AsSpan(0, channels).ToArray();
        var png = TestPngReader.Read(Encode(pixels, 1, 1, layout));

        Assert.Equal((1, 1, (byte)8, colorType), (png.Width, png.Height, png.BitDepth, png.ColorType));
        Assert.Equal(pixels, png.Pixels);
    }

    [Theory]
    [InlineData(PixelLayout.Gray8, 1)]
    [InlineData(PixelLayout.Rgb24, 3)]
    [InlineData(PixelLayout.Rgba32, 4)]
    public void Write_OddSizedImage_KeepsEveryRowAndChannel(PixelLayout layout, int channels)
    {
        // 7 x 5, consecutive bytes differ, so a shifted row or swapped channel shows.
        int width = 7, height = 5;
        var pixels = new byte[width * height * channels];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = (byte)(i * 7 + 3);

        var png = TestPngReader.Read(Encode(pixels, width, height, layout));

        Assert.Equal((width, height), (png.Width, png.Height));
        Assert.Equal(pixels, png.Pixels);
    }

    [Fact]
    public void Write_HasOnlyCriticalChunks_InOrder()
    {
        var file = Encode(new byte[] { 1, 2, 3, 4, 5, 6 }, 2, 1, PixelLayout.Rgb24);

        Assert.Equal(TestPngReader.Signature, file.AsSpan(0, 8).ToArray());
        var types = TestPngReader.ReadChunks(file).Select(c => c.Type).ToList();
        Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, types);
        // IEND: length 0, type, and the CRC every PNG ends with.
        Assert.Equal(new byte[] { 0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0xAE, 0x42, 0x60, 0x82 }, file[^12..]);
    }

    [Fact]
    public void Write_LargeIncompressibleImage_SplitsIdatAndDecodes()
    {
        // Random RGBA does not compress: about 360 KB of image data, several IDAT chunks.
        int width = 300, height = 300;
        var pixels = new byte[width * height * 4];
        new Random(2512).NextBytes(pixels);

        var file = Encode(pixels, width, height, PixelLayout.Rgba32);
        var png = TestPngReader.Read(file);

        var idats = png.Chunks.Where(c => c.Type == "IDAT").ToList();
        Assert.True(idats.Count > 1, $"{idats.Count} IDAT chunk(s)");
        Assert.All(idats, c => Assert.InRange(c.Data.Length, 1, PngEncoder.MaxIdatLength));
        Assert.Equal(pixels, png.Pixels);
    }

    #endregion

    #region Guards

    [Fact]
    public void Write_UnsupportedLayout_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PngEncoder.Write(new MemoryStream(), new byte[4], 1, 1, PixelLayout.Unsupported));
    }

    [Fact]
    public void Write_TooFewPixels_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            PngEncoder.Write(new MemoryStream(), new byte[5], 2, 1, PixelLayout.Rgb24));
    }

    #endregion

    #region ImageHelper writes through the encoder (AC-1, AC-3)

    [Fact]
    public void SaveToPng_WritesTheBindingsEncoderOutput()
    {
        // The binding's encoder writes no ancillary chunk; ImageSharp's writes some.
        var data = new byte[] { 1, 2, 3, 4 };
        string png = Path.Combine(Path.GetTempPath(), $"aravis_encoder_{Guid.NewGuid():N}.png");
        try
        {
            ImageHelper.SaveToPng(new ImageView(data, 2, 2, 2, ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8), png);

            var file = File.ReadAllBytes(png);
            Assert.Equal(new[] { "IHDR", "IDAT", "IEND" }, TestPngReader.ReadChunks(file).Select(c => c.Type));
            Assert.Equal(data, TestPngReader.Read(file).Pixels);
        }
        finally
        {
            File.Delete(png);
        }
    }

    [Fact]
    public void SaveToPng_UnsupportedFormat_ThrowsAndCreatesNoFile()
    {
        string png = Path.Combine(Path.GetTempPath(), $"aravis_refused_{Guid.NewGuid():N}.png");
        try
        {
            // YUV 4:2:2 has whole bytes per pixel but no display layout.
            Assert.Throws<NotSupportedException>(() =>
                ImageHelper.SaveToPng(new ImageView(new byte[8], 2, 2, 4, ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_PACKED), png));
            Assert.False(File.Exists(png));
        }
        finally
        {
            File.Delete(png);
        }
    }

    #endregion

    private static byte[] Encode(byte[] pixels, int width, int height, PixelLayout layout)
    {
        using var stream = new MemoryStream();
        PngEncoder.Write(stream, pixels, width, height, layout);
        return stream.ToArray();
    }
}
