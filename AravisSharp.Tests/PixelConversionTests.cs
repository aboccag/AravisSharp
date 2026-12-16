using AravisSharp.Imaging;
using AravisSharp.Native;
using AravisSharp.Utilities;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #24, AC-4 and AC-8: <see cref="PixelConversion"/> on managed views. Expected bytes
/// are written out here; only the Mono scaling and the channel orders are computed, from
/// their definitions, never by calling the library or ImageSharp.
/// </summary>
public class PixelConversionTests
{
    private const uint Mono8 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8;
    private const uint Mono10 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10;
    private const uint Mono12 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12;
    private const uint Mono14 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14;
    private const uint Mono16 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16;
    private const uint Rgb8 = ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED;
    private const uint Bgr8 = ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED;
    private const uint Rgba8 = ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED;
    private const uint Bgra8 = ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED;
    private const uint BayerRG8 = ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8;
    private const uint BayerGR8 = ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8;
    private const uint BayerGB8 = ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8;
    private const uint BayerBG8 = ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8;
    private const uint Yuv422 = ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_PACKED;
    private const uint BayerRG16 = 0x0110002F;    // arvenums.h:161
    private const uint Mono12Packed = 0x010C0006; // arvenums.h:134

    private const byte Pad = 0xEE; // padding bytes: must never reach the output

    /// <summary>Lays <paramref name="rows"/> out with <paramref name="padding"/> bytes after each row but the last.</summary>
    private static byte[] Padded(int padding, params byte[][] rows)
    {
        var data = new List<byte>();
        for (int y = 0; y < rows.Length; y++)
        {
            data.AddRange(rows[y]);
            if (y < rows.Length - 1)
                data.AddRange(Enumerable.Repeat(Pad, padding));
        }
        return data.ToArray();
    }

    #region GetDisplayLayout (Definitions table)

    [Theory]
    [InlineData(Mono8, PixelLayout.Gray8)]
    [InlineData(Mono10, PixelLayout.Gray8)]
    [InlineData(Mono12, PixelLayout.Gray8)]
    [InlineData(Mono14, PixelLayout.Gray8)]
    [InlineData(Mono16, PixelLayout.Gray8)]
    [InlineData(Rgb8, PixelLayout.Rgb24)]
    [InlineData(Bgr8, PixelLayout.Rgb24)]
    [InlineData(BayerRG8, PixelLayout.Rgb24)]
    [InlineData(BayerGR8, PixelLayout.Rgb24)]
    [InlineData(BayerGB8, PixelLayout.Rgb24)]
    [InlineData(BayerBG8, PixelLayout.Rgb24)]
    [InlineData(Rgba8, PixelLayout.Rgba32)]
    [InlineData(Bgra8, PixelLayout.Rgba32)]
    [InlineData(Yuv422, PixelLayout.Unsupported)]
    [InlineData(ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_YUYV_PACKED, PixelLayout.Unsupported)]
    [InlineData(BayerRG16, PixelLayout.Unsupported)]
    [InlineData(Mono12Packed, PixelLayout.Unsupported)]
    [InlineData(0u, PixelLayout.Unsupported)]
    public void GetDisplayLayout_FollowsTheDefinitions(uint pixelFormat, PixelLayout expected)
    {
        Assert.Equal(expected, PixelConversion.GetDisplayLayout(pixelFormat));
    }

    #endregion

    #region ToGray8

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void ToGray8_Mono8_CopiesTheRows(int padding)
    {
        var data = Padded(padding, new byte[] { 1, 2, 3 }, new byte[] { 4, 5, 6 });
        var view = new ImageView(data, 3, 2, 3 + padding, Mono8);
        var destination = new byte[6];

        Assert.Equal(6, PixelConversion.ToGray8(view, destination));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, destination);
    }

    [Theory]
    [InlineData(Mono10, 10, 0)]
    [InlineData(Mono12, 12, 1)]
    [InlineData(Mono14, 14, 0)]
    [InlineData(Mono16, 16, 5)]
    public void ToGray8_Mono10To16_ScalesLittleEndianSamplesTo8Bits(uint pixelFormat, int bits, int padding)
    {
        int max = (1 << bits) - 1;
        // 0, 1, max / 2, max - 1, max, and a value above max (clamped), little-endian.
        ushort[] samples = { 0, 1, (ushort)(max / 2), (ushort)(max - 1), (ushort)max, 0xFFFF };
        byte[] Row(ushort[] s) => s.SelectMany(v => new[] { (byte)(v & 0xFF), (byte)(v >> 8) }).ToArray();
        var data = Padded(padding, Row(samples[..3]), Row(samples[3..]));
        var view = new ImageView(data, 3, 2, 6 + padding, pixelFormat);

        var expected = samples.Select(v => (byte)(Math.Min((int)v, max) * 255 / max)).ToArray();
        var destination = new byte[6];
        Assert.Equal(6, PixelConversion.ToGray8(view, destination));
        Assert.Equal(expected, destination);
        Assert.Equal(new byte[] { 0, 0 }, destination[..2]);
        Assert.Equal(255, destination[4]);
        Assert.Equal(255, destination[5]);
    }

    #endregion

    #region ToRgb24 and ToRgba32

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void ToRgb24_Rgb8_CopiesTheRows(int padding)
    {
        var data = Padded(padding, new byte[] { 1, 2, 3, 4, 5, 6 }, new byte[] { 7, 8, 9, 10, 11, 12 });
        var view = new ImageView(data, 2, 2, 6 + padding, Rgb8);
        var destination = new byte[12];

        Assert.Equal(12, PixelConversion.ToRgb24(view, destination));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 }, destination);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ToRgb24_Bgr8_SwapsRedAndBlue(int padding)
    {
        var data = Padded(padding, new byte[] { 1, 2, 3, 4, 5, 6 }, new byte[] { 7, 8, 9, 10, 11, 12 });
        var view = new ImageView(data, 2, 2, 6 + padding, Bgr8);
        var destination = new byte[12];

        Assert.Equal(12, PixelConversion.ToRgb24(view, destination));
        Assert.Equal(new byte[] { 3, 2, 1, 6, 5, 4, 9, 8, 7, 12, 11, 10 }, destination);
    }

    [Theory]
    [InlineData(Rgba8, 0, new byte[] { 1, 2, 3, 5, 6, 7, 9, 10, 11, 13, 14, 15 })]
    [InlineData(Rgba8, 3, new byte[] { 1, 2, 3, 5, 6, 7, 9, 10, 11, 13, 14, 15 })]
    [InlineData(Bgra8, 0, new byte[] { 3, 2, 1, 7, 6, 5, 11, 10, 9, 15, 14, 13 })]
    [InlineData(Bgra8, 3, new byte[] { 3, 2, 1, 7, 6, 5, 11, 10, 9, 15, 14, 13 })]
    public void ToRgb24_Rgba8AndBgra8_DropAlpha(uint pixelFormat, int padding, byte[] expected)
    {
        var data = Padded(padding, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, new byte[] { 9, 10, 11, 12, 13, 14, 15, 16 });
        var view = new ImageView(data, 2, 2, 8 + padding, pixelFormat);
        var destination = new byte[12];

        Assert.Equal(12, PixelConversion.ToRgb24(view, destination));
        Assert.Equal(expected, destination);
    }

    [Theory]
    [InlineData(Rgba8, 0, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 })]
    [InlineData(Rgba8, 2, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16 })]
    [InlineData(Bgra8, 0, new byte[] { 3, 2, 1, 4, 7, 6, 5, 8, 11, 10, 9, 12, 15, 14, 13, 16 })]
    [InlineData(Bgra8, 2, new byte[] { 3, 2, 1, 4, 7, 6, 5, 8, 11, 10, 9, 12, 15, 14, 13, 16 })]
    public void ToRgba32_Rgba8CopiesAndBgra8SwapsRedAndBlue(uint pixelFormat, int padding, byte[] expected)
    {
        var data = Padded(padding, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }, new byte[] { 9, 10, 11, 12, 13, 14, 15, 16 });
        var view = new ImageView(data, 2, 2, 8 + padding, pixelFormat);
        var destination = new byte[16];

        Assert.Equal(16, PixelConversion.ToRgba32(view, destination));
        Assert.Equal(expected, destination);
    }

    #endregion

    #region Bayer (K7, K11)

    // One 3 x 3 mosaic, rows 10 20 30 / 40 50 60 / 70 80 90, demosaiced in each CFA order.
    // Worked by hand from the definition (own sample kept; each other colour the mean, rounded
    // half up, of the 3 x 3 window's pixels of that colour, clipped at the border). Examples:
    // RG centre is blue 50, red = (10+30+70+90)/4 = 50, green = (20+40+60+80)/4 = 50; RG corner
    // (0,0) is red 10, green = (20+40)/2 = 30, blue 50; GR pixel (0,1) is blue 40, red =
    // (20+80)/2 = 50, green = (10+50+70)/3 = 43.33, rounded to 43.
    private static readonly byte[] Mosaic = { 10, 20, 30, 40, 50, 60, 70, 80, 90 };

    public static TheoryData<uint, byte[]> BayerGolden => new()
    {
        { BayerRG8, new byte[] { 10, 30, 50, 20, 20, 50, 30, 40, 50, 40, 40, 50, 50, 50, 50, 60, 60, 50, 70, 60, 50, 80, 80, 50, 90, 70, 50 } },
        { BayerGR8, new byte[] { 20, 10, 40, 20, 30, 50, 20, 30, 60, 50, 43, 40, 50, 50, 50, 50, 57, 60, 80, 70, 40, 80, 70, 50, 80, 90, 60 } },
        { BayerGB8, new byte[] { 40, 10, 20, 50, 30, 20, 60, 30, 20, 40, 43, 50, 50, 50, 50, 60, 57, 50, 40, 70, 80, 50, 70, 80, 60, 90, 80 } },
        { BayerBG8, new byte[] { 50, 30, 10, 50, 20, 20, 50, 40, 30, 50, 40, 40, 50, 50, 50, 50, 60, 60, 50, 60, 70, 50, 80, 80, 50, 70, 90 } },
    };

    [Theory]
    [MemberData(nameof(BayerGolden))]
    public void ToRgb24_Bayer8_MatchesTheHandWorkedImage_WithAndWithoutPadding(uint pixelFormat, byte[] expected)
    {
        foreach (int padding in new[] { 0, 4 })
        {
            var data = Padded(padding, Mosaic[0..3], Mosaic[3..6], Mosaic[6..9]);
            var view = new ImageView(data, 3, 3, 3 + padding, pixelFormat);
            var destination = new byte[27];

            Assert.Equal(27, PixelConversion.ToRgb24(view, destination));
            Assert.Equal(expected, destination);
        }
    }

    [Theory]
    [MemberData(nameof(BayerGolden))]
    public void ImageHelperDemosaicBayer8_MatchesTheHandWorkedImage(uint pixelFormat, byte[] expected)
    {
        Assert.Equal(expected, ImageHelper.DemosaicBayer8(Mosaic, 3, 3, pixelFormat));
    }

    [Theory]
    [InlineData(BayerRG8)]
    [InlineData(BayerGR8)]
    [InlineData(BayerGB8)]
    [InlineData(BayerBG8)]
    public void ToRgb24_Bayer8_OnAPaddedView_EqualsThePackedDemosaic(uint pixelFormat)
    {
        const int width = 7, height = 5, padding = 3;
        var random = new Random(24);
        var packed = new byte[width * height];
        random.NextBytes(packed);
        var rows = Enumerable.Range(0, height).Select(y => packed[(y * width)..((y + 1) * width)]).ToArray();
        var view = new ImageView(Padded(padding, rows), width, height, width + padding, pixelFormat);
        var destination = new byte[width * height * 3];

        PixelConversion.ToRgb24(view, destination);
        Assert.Equal(ImageHelper.DemosaicBayer8(packed, width, height, pixelFormat), destination);
    }

    #endregion

    #region Checks and their order (K4, K8, AC-8)

    [Fact]
    public void Conversions_OnAnEmptyView_ThrowArgumentException()
    {
        var destination = new byte[16];
        AssertArgumentException(() => PixelConversion.ToGray8(default, destination));
        AssertArgumentException(() => PixelConversion.ToRgb24(default, destination));
        AssertArgumentException(() => PixelConversion.ToRgba32(default, destination));
    }

    [Fact]
    public void Conversions_OnAnEmptyView_ReportEmptinessBeforeTheDestination()
    {
        // default(ImageView) has Width 0, so "empty" comes first even with no destination.
        AssertArgumentException(() => PixelConversion.ToGray8(default, Span<byte>.Empty));
    }

    [Theory]
    [InlineData(Rgb8)]       // ToGray8 takes Gray8 only
    [InlineData(BayerRG8)]
    [InlineData(Rgba8)]
    [InlineData(Yuv422)]
    [InlineData(BayerRG16)]
    public void ToGray8_OtherLayouts_ThrowNotSupported(uint pixelFormat)
    {
        var data = new byte[64];
        Assert.Throws<NotSupportedException>(() => PixelConversion.ToGray8(new ImageView(data, 2, 2, 8, pixelFormat), new byte[64]));
    }

    [Theory]
    [InlineData(Mono8)]      // ToRgb24 takes Rgb24 and Rgba32
    [InlineData(Mono16)]
    [InlineData(Yuv422)]
    [InlineData(BayerRG16)]
    public void ToRgb24_OtherLayouts_ThrowNotSupported(uint pixelFormat)
    {
        var data = new byte[64];
        Assert.Throws<NotSupportedException>(() => PixelConversion.ToRgb24(new ImageView(data, 2, 2, 8, pixelFormat), new byte[64]));
    }

    [Theory]
    [InlineData(Mono8)]      // ToRgba32 takes Rgba32 only
    [InlineData(Rgb8)]
    [InlineData(Bgr8)]
    [InlineData(BayerBG8)]
    [InlineData(Yuv422)]
    public void ToRgba32_OtherLayouts_ThrowNotSupported(uint pixelFormat)
    {
        var data = new byte[64];
        Assert.Throws<NotSupportedException>(() => PixelConversion.ToRgba32(new ImageView(data, 2, 2, 8, pixelFormat), new byte[64]));
    }

    [Fact]
    public void LayoutMismatch_IsReportedBeforeTheDestinationLength()
    {
        var data = new byte[4];
        Assert.Throws<NotSupportedException>(() => PixelConversion.ToRgb24(new ImageView(data, 2, 2, 2, Mono8), Span<byte>.Empty));
    }

    [Fact]
    public void Conversions_DestinationTooShort_ThrowArgumentException()
    {
        var mono = new byte[6];
        var rgba = new byte[16];
        AssertArgumentException(() => PixelConversion.ToGray8(new ImageView(mono, 3, 2, 3, Mono8), new byte[5]));
        AssertArgumentException(() => PixelConversion.ToRgb24(new ImageView(rgba, 2, 2, 8, Rgba8), new byte[11]));
        AssertArgumentException(() => PixelConversion.ToRgba32(new ImageView(rgba, 2, 2, 8, Rgba8), new byte[15]));
    }

    [Fact]
    public void Conversions_DestinationOverlappingTheSource_ThrowArgumentException()
    {
        var shared = new byte[64];
        AssertArgumentException(() => PixelConversion.ToGray8(new ImageView(shared.AsSpan(0, 8), 2, 2, 2, Mono8), shared.AsSpan(2, 8)));
        AssertArgumentException(() => PixelConversion.ToRgb24(new ImageView(shared.AsSpan(0, 16), 2, 2, 8, Bgra8), shared.AsSpan(8, 20)));
        AssertArgumentException(() => PixelConversion.ToRgba32(new ImageView(shared.AsSpan(20, 16), 2, 2, 8, Rgba8), shared.AsSpan(0, 30)));
    }

    [Fact]
    public void DestinationTooShortAndOverlapping_ReportsTheLengthFirst()
    {
        var shared = new byte[64];
        var ex = Assert.Throws<ArgumentException>(() => PixelConversion.ToGray8(new ImageView(shared.AsSpan(0, 16), 4, 4, 4, Mono8), shared.AsSpan(4, 8)));
        Assert.Contains("too small", ex.Message);
    }

    [Fact]
    public void Conversions_DestinationOverlappingOnlyBytesPastTheWholeImage_IsAccepted()
    {
        // Only source.Data (the whole image) is checked, as the remarks say.
        var shared = new byte[] { 1, 2, 3, 4, 0, 0, 0, 0 };
        var view = new ImageView(shared.AsSpan(0, 8), 2, 2, 2, Mono8); // Data = bytes 0..3
        Assert.Equal(4, PixelConversion.ToGray8(view, shared.AsSpan(4, 4)));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 1, 2, 3, 4 }, shared);
    }

    [Fact]
    public void Conversions_LeaveTheDestinationTailUntouched()
    {
        var mono = new byte[] { 1, 2, 3, 4 };
        var gray = Enumerable.Repeat((byte)0xAB, 10).ToArray();
        Assert.Equal(4, PixelConversion.ToGray8(new ImageView(mono, 2, 2, 2, Mono8), gray));
        Assert.Equal(new byte[] { 1, 2, 3, 4, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB, 0xAB }, gray);

        var bayer = new byte[] { 10, 20, 30, 40 };
        var rgb = Enumerable.Repeat((byte)0xAB, 15).ToArray();
        Assert.Equal(12, PixelConversion.ToRgb24(new ImageView(bayer, 2, 2, 2, BayerRG8), rgb));
        Assert.Equal(new byte[] { 0xAB, 0xAB, 0xAB }, rgb[12..]);

        var rgba = new byte[] { 1, 2, 3, 4 };
        var rgbaOut = Enumerable.Repeat((byte)0xAB, 6).ToArray();
        Assert.Equal(4, PixelConversion.ToRgba32(new ImageView(rgba, 1, 1, 4, Bgra8), rgbaOut));
        Assert.Equal(new byte[] { 3, 2, 1, 4, 0xAB, 0xAB }, rgbaOut);
    }

    private delegate int Conversion();

    /// <summary>An <see cref="ArgumentException"/> that is not one of its out-of-range subtypes.</summary>
    private static void AssertArgumentException(Conversion conversion)
    {
        var ex = Assert.ThrowsAny<ArgumentException>(() => conversion());
        Assert.IsNotType<ArgumentOutOfRangeException>(ex);
        Assert.IsNotType<ArgumentNullException>(ex);
    }

    #endregion
}
