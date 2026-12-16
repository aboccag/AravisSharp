using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Gives a buffer allocated by the test the metadata of a filled image, by writing the private
/// fields of the native buffer with the Aravis 0.8.36 layout on a 64-bit process
/// (aravis/src/arvbufferprivate.h), as the red team's
/// <c>RedTeam.ReadImagePartBoundsRedTeamTests</c> does. The layout is checked before anything
/// is written, and the getters must read back what was forged. Use from a
/// <see cref="SixtyFourBitFactAttribute"/> test that returns early without the native library.
/// </summary>
internal static class ForgedBuffer
{
    // GObject (24 bytes on LP64), then ArvBufferPrivate *priv.
    private const int PrivOffset = 24;
    // ArvBufferPrivate, LP64.
    private const int AllocatedSize = 0, Data = 16, Status = 40, ReceivedSize = 48, PayloadType = 56, NParts = 96, Parts = 104;
    // ArvBufferPartInfos, LP64.
    private const int PartDataOffset = 0, PartSize = 8, PartDataType = 20, PartPixelFormat = 24, PartWidth = 28, PartHeight = 32, PartXPadding = 44;

    public const int Image = 0x0001;           // ARV_BUFFER_PAYLOAD_TYPE_IMAGE
    public const int Jpeg = 0x0006;            // ARV_BUFFER_PAYLOAD_TYPE_JPEG
    public const int Part2DImage = 0x0001;     // ARV_BUFFER_PART_DATA_TYPE_2D_IMAGE
    public const int PartJpeg = 0x000B;        // ARV_BUFFER_PART_DATA_TYPE_JPEG

    /// <summary>A new buffer of <paramref name="allocated"/> bytes, forged as a successful image.</summary>
    public static AravisBuffer Create(int allocated, int width, int height, uint pixelFormat = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8,
        int payloadType = Image, int partDataType = Part2DImage, long partSize = -1)
    {
        var buffer = new AravisBuffer(allocated);
        try
        {
            IntPtr handle = buffer.Handle;
            IntPtr priv = Marshal.ReadIntPtr(handle, PrivOffset);

            Assert.Equal(allocated, Marshal.ReadInt64(priv, AllocatedSize));
            Assert.Equal((uint)1, AravisNative.arv_buffer_get_n_parts(handle));
            Assert.Equal(1, Marshal.ReadInt32(priv, NParts));
            Assert.NotEqual(IntPtr.Zero, Marshal.ReadIntPtr(priv, Data));

            Marshal.WriteInt32(priv, Status, 0);                 // ARV_BUFFER_STATUS_SUCCESS
            Marshal.WriteInt64(priv, ReceivedSize, allocated);
            Marshal.WriteInt32(priv, PayloadType, payloadType);

            IntPtr part = Marshal.ReadIntPtr(priv, Parts);
            Marshal.WriteInt64(part, PartDataOffset, 0);
            Marshal.WriteInt64(part, PartSize, partSize < 0 ? allocated : partSize);
            Marshal.WriteInt32(part, PartDataType, partDataType);
            Marshal.WriteInt32(part, PartPixelFormat, unchecked((int)pixelFormat));
            Marshal.WriteInt32(part, PartWidth, width);
            Marshal.WriteInt32(part, PartHeight, height);
            Marshal.WriteInt32(part, PartXPadding, 0);

            Assert.Equal(ArvBufferStatus.Success, buffer.Status);
            Assert.Equal((ArvBufferPayloadType)payloadType, buffer.PayloadType);
            // The image getters answer 0, with a GLib critical, for anything else
            // (arv_buffer_part_is_image, arvbuffer.c:36).
            if (payloadType == Image && partDataType == Part2DImage)
            {
                Assert.Equal(width, buffer.Width);
                Assert.Equal(height, buffer.Height);
                Assert.Equal(pixelFormat, buffer.PixelFormat);
            }
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }
}
