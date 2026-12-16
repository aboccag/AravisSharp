using AravisSharp.Utilities;

namespace AravisSharp.Tests.RedTeam;

/// <summary>
/// Red team of #24, pass 2 (RT-3): the exports read <see cref="Buffer.PixelFormat"/> before
/// <see cref="Buffer.ReadImage{TResult}"/> checks the payload type. On a buffer that holds no
/// image (a JPEG payload here), <c>arv_buffer_get_image_pixel_format</c> answers 0 with a GLib
/// critical (arv_buffer_part_is_image, arvbuffer.c:36), and the export throws
/// <see cref="NotSupportedException"/> naming pixel format 0x00000000 instead of the
/// <see cref="InvalidOperationException"/> "holds no image" that ReadImage gives and that the
/// exports document for a buffer with no image part.
/// </summary>
public class ExportCheckOrderRedTeamTests
{
    public static TheoryData<string> Exports => new() { "png", "jpeg", "pgm" };

    [Theory(Skip = "RT-3: the exports check the pixel format before the payload type, so a non-image buffer gets NotSupportedException for format 0 after a GLib critical")]
    [MemberData(nameof(Exports))]
    // ForgedBuffer pins the 64-bit layout: a 32-bit process returns early.
    public void Export_NonImagePayload_ThrowsInvalidOperation_AsReadImage(string export)
    {
        if (!NativeTestEnvironment.IsAravisAvailable || !Environment.Is64BitProcess)
            return;
        using var buffer = ForgedBuffer.Create(64, width: 8, height: 8,
            payloadType: ForgedBuffer.Jpeg, partDataType: ForgedBuffer.PartJpeg);
        string file = Path.Combine(Path.GetTempPath(), $"rt3-{Guid.NewGuid():N}.{export}");
        try
        {
            Action save = export switch
            {
                "png" => () => ImageHelper.SaveToPng(buffer, file),
                "jpeg" => () => ImageHelper.SaveToJpeg(buffer, file),
                _ => () => ImageHelper.SaveToPgm(buffer, file),
            };

            var readImage = Record.Exception(() => buffer.ReadImage(_ => 0));
            Assert.IsType<InvalidOperationException>(readImage);

            var thrown = Record.Exception(save);
            Assert.IsType<InvalidOperationException>(thrown);
            Assert.False(File.Exists(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
