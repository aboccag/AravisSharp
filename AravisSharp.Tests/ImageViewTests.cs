using System.Reflection;
using AravisSharp.Imaging;
using AravisSharp.Native;
using AravisSharp.Utilities;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #24, AC-3 and AC-8: <see cref="ImageView"/>, its validating constructor and the
/// internal <c>FromPayload</c> factory that <see cref="Buffer.ReadImage{TResult}"/> uses. No
/// camera: the fake camera never pads its rows (aravis/src/arvfakecamera.c:798), so padding is
/// tested here, on managed data.
/// </summary>
public class ImageViewTests
{
    private const uint Mono8 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8;
    private const uint Mono16 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16;
    private const uint Rgb8 = ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED;
    private const uint Rgba8 = ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED;
    private const uint Mono12Packed = 0x010C0006; // arvenums.h:134, 12 bits per pixel

    private static byte[] Sequence(int length) => Enumerable.Range(0, length).Select(i => (byte)(i + 1)).ToArray();

    #region Geometry (AC-3)

    [Fact]
    public void Constructor_WithoutPadding_ExposesTheImageAsGiven()
    {
        var data = Sequence(3 * 2 * 3); // RGB8, 3 x 2
        var view = new ImageView(data, 3, 2, 9, Rgb8);

        Assert.Equal(3, view.Width);
        Assert.Equal(2, view.Height);
        Assert.Equal(9, view.Stride);
        Assert.Equal(9, view.RowLength);
        Assert.Equal(3, view.BytesPerPixel);
        Assert.Equal(Rgb8, view.PixelFormat);
        Assert.Equal(data, view.Data.ToArray());
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, view.GetRow(0).ToArray());
        Assert.Equal(new byte[] { 10, 11, 12, 13, 14, 15, 16, 17, 18 }, view.GetRow(1).ToArray());
    }

    [Fact]
    public void Constructor_WithPadding_RowsSkipThePaddingAndTheLastRowNeedsNone()
    {
        // Mono16, 2 x 3, 4 row bytes + 3 bytes of padding: stride 7. The last row's padding
        // is missing from the data: 7 * 2 + 4 = 18 bytes are a whole image.
        var data = Sequence(18);
        var view = new ImageView(data, 2, 3, 7, Mono16);

        Assert.Equal(7, view.Stride);
        Assert.Equal(4, view.RowLength);
        Assert.Equal(2, view.BytesPerPixel);
        Assert.Equal(18, view.Data.Length);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, view.GetRow(0).ToArray());
        Assert.Equal(new byte[] { 8, 9, 10, 11 }, view.GetRow(1).ToArray());
        Assert.Equal(new byte[] { 15, 16, 17, 18 }, view.GetRow(2).ToArray());
    }

    [Fact]
    public void Data_IsExactlyTheWholeImage_WhenTheSpanIsLonger()
    {
        var data = Sequence(40);
        var view = new ImageView(data, 2, 3, 5, Mono8); // 5 * 2 + 2 = 12 bytes

        Assert.Equal(data.Take(12).ToArray(), view.Data.ToArray());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void GetRow_OutsideTheImage_Throws(int y)
    {
        var data = Sequence(9);
        Assert.Throws<ArgumentOutOfRangeException>(() => { new ImageView(data, 3, 3, 3, Mono8).GetRow(y); });
    }

    [Fact]
    public void DefaultView_IsEmpty_AndHasNoRow()
    {
        Assert.Equal(0, default(ImageView).Width);
        Assert.Equal(0, default(ImageView).Data.Length);
        Assert.Throws<ArgumentOutOfRangeException>(() => { default(ImageView).GetRow(0); });
    }

    #endregion

    #region Constructor validation (AC-8)

    [Theory]
    [InlineData(0, 2, 2)]
    [InlineData(-1, 2, 2)]
    [InlineData(2, 0, 2)]
    [InlineData(2, -5, 2)]
    [InlineData(2, 2, 1)] // stride below the row bytes
    [InlineData(2, 2, -1)]
    public void Constructor_BadGeometry_ThrowsArgumentOutOfRange(int width, int height, int stride)
    {
        var data = new byte[64];
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = new ImageView(data, width, height, stride, Mono8); });
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(Mono12Packed)]
    [InlineData(0x010A0000u)] // 10 bits
    public void Constructor_FormatNotWholeBytes_ThrowsNotSupported(uint pixelFormat)
    {
        var data = new byte[64];
        Assert.Throws<NotSupportedException>(() => { _ = new ImageView(data, 2, 2, 4, pixelFormat); });
    }

    [Fact]
    public void Constructor_FormatIsCheckedBeforeTheGeometry()
    {
        Assert.Throws<NotSupportedException>(() => { _ = new ImageView(default, 0, 0, 0, Mono12Packed); });
    }

    [Fact]
    public void Constructor_DataShorterThanTheWholeImage_ThrowsArgumentException()
    {
        var data = new byte[17]; // 18 needed (stride 7, 3 rows of 4 bytes)
        var ex = Assert.Throws<ArgumentException>(() => { _ = new ImageView(data, 2, 3, 7, Mono16); });
        Assert.IsNotType<ArgumentOutOfRangeException>(ex);
    }

    [Fact]
    public void Constructor_RowBytesAboveIntMaxValue_AreRejected()
    {
        // 600 000 000 RGBA8 pixels: 2 400 000 000 row bytes, above int.MaxValue; no int
        // stride can hold them.
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = new ImageView(new byte[16], 600_000_000, 1, int.MaxValue, Rgba8); });
    }

    [Fact]
    public void Constructor_WholeImageAboveIntMaxValue_ThrowsArgumentException_EvenWhenIntArithmeticWouldWrap()
    {
        // 65536 * 32768 + 1 = 2^31 + 1 bytes: wraps to a negative int, which a short span
        // would pass.
        var ex = Assert.Throws<ArgumentException>(() => { _ = new ImageView(new byte[16], 1, 32769, 65536, Mono8); });
        Assert.IsNotType<ArgumentOutOfRangeException>(ex);
    }

    #endregion

    #region FromPayload (ReadImage's validation)

    [Fact]
    public void FromPayload_ComputesTheStrideFromThePadding()
    {
        var payload = Sequence(18);
        var view = ImageView.FromPayload(payload, 2, 3, 3, Mono16);

        Assert.Equal(7, view.Stride);
        Assert.Equal(4, view.RowLength);
        Assert.Equal(new byte[] { 8, 9, 10, 11 }, view.GetRow(1).ToArray());
        Assert.Equal(18, view.Data.Length);
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(Mono12Packed)]
    public void FromPayload_FormatNotWholeBytes_ThrowsNotSupported_BeforeAnySizeCheck(uint pixelFormat)
    {
        // Empty payload and zero sizes: the format is still the reported problem.
        Assert.Throws<NotSupportedException>(() => { _ = ImageView.FromPayload(default, 0, 0, -1, pixelFormat); });
    }

    [Theory]
    [InlineData(0, 2, 0)]
    [InlineData(2, 0, 0)]
    [InlineData(-2, 2, 0)]
    [InlineData(2, 2, -1)] // negative padding
    public void FromPayload_BadGeometry_ThrowsInvalidOperation(int width, int height, int xPadding)
    {
        Assert.Throws<InvalidOperationException>(() => { _ = ImageView.FromPayload(new byte[64], width, height, xPadding, Mono8); });
    }

    [Fact]
    public void FromPayload_ShortPayload_ThrowsInvalidOperation_WithTheSizesAndThePadding()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => { _ = ImageView.FromPayload(new byte[17], 2, 3, 3, Mono16); });
        Assert.Equal("Buffer holds 17 bytes, too few for a 2x3 image with 3 bytes of row padding.", ex.Message);
    }

    [Theory]
    [InlineData(1, 2, int.MaxValue)]     // stride 2^31
    [InlineData(1, 32769, 65535)]       // stride 65536, whole image 2^31 + 1
    public void FromPayload_SizesAboveIntMaxValue_ThrowInvalidOperation(int width, int height, int xPadding)
    {
        Assert.Throws<InvalidOperationException>(() => { _ = ImageView.FromPayload(new byte[16], width, height, xPadding, Mono8); });
    }

    [Theory]
    [InlineData(0, 2, 0, "width")]
    [InlineData(-2, 2, 0, "width")]
    [InlineData(2, 0, 0, "height")]
    [InlineData(2, 2, -1, "padding")]
    public void FromPayload_BadGeometry_NamesWhatIsWrong(int width, int height, int xPadding, string named)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => { _ = ImageView.FromPayload(new byte[64], width, height, xPadding, Mono8); });
        Assert.Contains(named, ex.Message);
        Assert.DoesNotContain("too few", ex.Message);
    }

    [Fact]
    public void FromPayload_StrideAboveIntMaxValue_ThrowsExactlyInvalidOperation_NamingTheStride()
    {
        // A 1 x 1 image whose padding makes the stride 2^31: refused as such, not as an overflow.
        var ex = Assert.Throws<InvalidOperationException>(() => { _ = ImageView.FromPayload(new byte[1], 1, 1, int.MaxValue, Mono8); });
        Assert.Contains("stride", ex.Message);
    }

    [Fact]
    public void Constructor_StrideOfIntMaxValue_IsAccepted()
    {
        var view = new ImageView(new byte[1], 1, 1, int.MaxValue, Mono8);
        Assert.Equal(int.MaxValue, view.Stride);
        Assert.Equal(1, view.Data.Length);
    }

    [Fact]
    public void Constructor_Messages_NameWhatIsWrong()
    {
        var large = Assert.Throws<ArgumentException>(() => { _ = new ImageView(new byte[16], 1, 32769, 65536, Mono8); });
        Assert.Contains("larger than", large.Message);
        var shortData = Assert.Throws<ArgumentException>(() => { _ = new ImageView(new byte[17], 2, 3, 7, Mono16); });
        Assert.Contains("too small", shortData.Message);
    }

    #endregion

    #region Pixel format facts

    public static TheoryData<uint> FormatsImageHelperKnows => new()
    {
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8,
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_10,
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_12,
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_14,
        ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_16,
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GR_8,
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_RG_8,
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_GB_8,
        ArvPixelFormat.ARV_PIXEL_FORMAT_BAYER_BG_8,
        ArvPixelFormat.ARV_PIXEL_FORMAT_RGB_8_PACKED,
        ArvPixelFormat.ARV_PIXEL_FORMAT_BGR_8_PACKED,
        ArvPixelFormat.ARV_PIXEL_FORMAT_RGBA_8_PACKED,
        ArvPixelFormat.ARV_PIXEL_FORMAT_BGRA_8_PACKED,
        ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_PACKED,
        ArvPixelFormat.ARV_PIXEL_FORMAT_YUV_422_YUYV_PACKED,
    };

    [Theory]
    [MemberData(nameof(FormatsImageHelperKnows))]
    public void BitsPerPixel_AgreesWithImageHelper(uint pixelFormat)
    {
        Assert.Equal(ImageHelper.GetBytesPerPixel(pixelFormat) * 8, PixelFormatInfo.BitsPerPixel(pixelFormat));
        Assert.Equal(ImageHelper.GetBytesPerPixel(pixelFormat), new ImageView(new byte[4], 1, 1, 4, pixelFormat).BytesPerPixel);
    }

    #endregion

    #region The view cannot escape (K10)

    [Fact]
    public void ImageView_IsByRefLike_AndExposesNoPointer()
    {
        var type = typeof(ImageView);
        Assert.True(type.IsByRefLike);

        var exposed = type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .SelectMany(m => m switch
            {
                PropertyInfo p => new[] { (m.Name, p.PropertyType) },
                FieldInfo f => new[] { (m.Name, f.FieldType) },
                MethodInfo mi => new[] { (m.Name, mi.ReturnType) }.Concat(mi.GetParameters().Select(p => (m.Name, p.ParameterType))),
                _ => Array.Empty<(string, Type)>(),
            })
            .Where(t => t.Item2.IsPointer || t.Item2 == typeof(IntPtr) || t.Item2 == typeof(UIntPtr) || t.Item2.IsFunctionPointer)
            .Select(t => t.Item1)
            .ToList();
        Assert.Empty(exposed);
    }

    #endregion
}
