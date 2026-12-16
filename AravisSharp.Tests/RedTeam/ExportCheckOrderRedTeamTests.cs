using AravisSharp.Utilities;

namespace AravisSharp.Tests.RedTeam;

/// <summary>
/// Red team of #24, pass 2 (RT-3), with the expectation set by spec addendum B (alex,
/// 2026-12-16): on a buffer that holds no image, <see cref="ImageHelper.SaveToPng"/>,
/// <see cref="ImageHelper.SaveToJpeg"/> and <see cref="ImageHelper.SaveToPgm"/> throw
/// <see cref="NotSupportedException"/> naming why (the payload type, part 0's data type, or no
/// part), write no file, and log no GLib critical: they check before reading the pixel format,
/// whose getter logs one on such a buffer (arv_buffer_part_is_image, arvbuffer.c:36).
/// <see cref="Buffer.ReadImage{TResult}"/> throws <see cref="InvalidOperationException"/>.
/// The red team first expected <see cref="InvalidOperationException"/> from the exports too;
/// addendum B kept <see cref="NotSupportedException"/> for them (AC-6).
/// </summary>
public class ExportCheckOrderRedTeamTests
{
    /// <summary>Export, the forged buffer's kind, and what the message must name.</summary>
    public static TheoryData<string, string, string> Exports
    {
        get
        {
            var data = new TheoryData<string, string, string>();
            foreach (var export in new[] { "png", "jpeg", "pgm" })
            {
                data.Add(export, "jpeg-payload", "Jpeg");
                data.Add(export, "image-payload-jpeg-part", "0x000B");
                data.Add(export, "multipart-jpeg-part", "0x000B");
                data.Add(export, "no-part", "no part");
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(Exports))]
    // ForgedBuffer pins the 64-bit layout: a 32-bit process returns early.
    public void Export_NonImagePayload_ThrowsNotSupported_NamingThePayloadType_WithoutAGLibCritical(string export, string kind, string named)
    {
        if (!NativeTestEnvironment.IsAravisAvailable || !Environment.Is64BitProcess)
            return;
        using var buffer = kind switch
        {
            "jpeg-payload" => ForgedBuffer.Create(64, width: 8, height: 8, payloadType: ForgedBuffer.Jpeg, partDataType: ForgedBuffer.PartJpeg),
            "image-payload-jpeg-part" => ForgedBuffer.Create(64, width: 8, height: 8, partDataType: ForgedBuffer.PartJpeg),
            "multipart-jpeg-part" => ForgedBuffer.Create(64, width: 8, height: 8, payloadType: ForgedBuffer.Multipart, partDataType: ForgedBuffer.PartJpeg),
            _ => ForgedBuffer.Create(64, width: 8, height: 8, noPart: true),
        };
        string file = Path.Combine(Path.GetTempPath(), $"rt3-{Guid.NewGuid():N}.{export}");
        try
        {
            Action save = export switch
            {
                "png" => () => ImageHelper.SaveToPng(buffer, file),
                "jpeg" => () => ImageHelper.SaveToJpeg(buffer, file),
                _ => () => ImageHelper.SaveToPgm(buffer, file),
            };

            // libaravis logs its criticals in the default domain (built without G_LOG_DOMAIN).
            using var log = new GObjectLogCapture(domain: null);

            var readImage = Record.Exception(() => buffer.ReadImage(_ => 0));
            Assert.IsType<InvalidOperationException>(readImage);

            var thrown = Record.Exception(save);
            Assert.IsType<NotSupportedException>(thrown);
            Assert.Contains(named, thrown.Message);
            Assert.False(File.Exists(file));
            // Neither the pixel format nor any other image getter was reached.
            Assert.Empty(log.Criticals);

            // The capture does see the critical of the getter the exports used to call first.
            _ = buffer.PixelFormat;
            Assert.NotEmpty(log.Criticals);
        }
        finally
        {
            File.Delete(file);
        }
    }
}
