namespace AravisSharp.Imaging;

/// <summary>
/// The packed 8-bit layout a pixel format is displayed in, as
/// <see cref="PixelConversion.GetDisplayLayout(uint)"/> returns it.
/// </summary>
/// <remarks>
/// Members may be added in later versions, as more pixel formats become displayable: handle
/// values you do not know as <see cref="Unsupported"/>.
/// </remarks>
public enum PixelLayout
{
    /// <summary>No conversion of <see cref="PixelConversion"/> accepts the pixel format.</summary>
    Unsupported,

    /// <summary>One byte per pixel, grey (<see cref="PixelConversion.ToGray8"/>): Mono8, Mono10, Mono12, Mono14 and Mono16.</summary>
    Gray8,

    /// <summary>
    /// Three bytes per pixel, R, G, B (<see cref="PixelConversion.ToRgb24"/>): RGB8, BGR8 and
    /// the 8-bit Bayer formats BayerRG8, BayerGR8, BayerGB8 and BayerBG8.
    /// </summary>
    Rgb24,

    /// <summary>
    /// Four bytes per pixel, R, G, B, A (<see cref="PixelConversion.ToRgba32"/>): RGBA8 and
    /// BGRA8. <see cref="PixelConversion.ToRgb24"/> also accepts these formats and drops the
    /// alpha byte.
    /// </summary>
    Rgba32,
}
