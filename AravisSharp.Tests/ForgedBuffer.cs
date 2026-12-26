using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Gives a buffer allocated by the test the metadata of a filled image, by writing the private
/// fields of the native buffer with the Aravis 0.8.36 and 0.8.37 layout on a 64-bit process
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

    public const int Multipart = 0x000A;       // ARV_BUFFER_PAYLOAD_TYPE_MULTIPART

    /// <summary>
    /// A new buffer of <paramref name="allocated"/> bytes, forged as a successful image. Part 0
    /// starts <paramref name="partOffset"/> bytes into the data and declares
    /// <paramref name="partSize"/> bytes (the allocation when negative); the received size is
    /// <paramref name="receivedSize"/> (the allocation when negative). With
    /// <paramref name="noPart"/>, the part count is then set to 0, after every check: the parts
    /// array stays allocated, and the finalizer frees it as usual (arv_buffer_finalize).
    /// With <paramref name="allocatedByTheBinding"/> false, the native buffer is allocated with
    /// <c>arv_buffer_new_allocate</c> directly and wrapped by <c>Buffer.FromOwnedHandle</c>, as
    /// a buffer the binding did not allocate would be (#28).
    /// </summary>
    public static AravisBuffer Create(int allocated, int width, int height, uint pixelFormat = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8,
        int payloadType = Image, int partDataType = Part2DImage, long partSize = -1, long partOffset = 0,
        long receivedSize = -1, int xPadding = 0, bool noPart = false, bool allocatedByTheBinding = true)
    {
        var buffer = allocatedByTheBinding
            ? new AravisBuffer(allocated)
            : AravisBuffer.FromOwnedHandle(NativeAllocation(allocated));
        try
        {
            IntPtr handle = buffer.Handle;
            IntPtr priv = Marshal.ReadIntPtr(handle, PrivOffset);

            Assert.Equal(allocated, Marshal.ReadInt64(priv, AllocatedSize));
            Assert.Equal((uint)1, AravisNative.arv_buffer_get_n_parts(handle));
            Assert.Equal(1, Marshal.ReadInt32(priv, NParts));
            IntPtr data = Marshal.ReadIntPtr(priv, Data);
            Assert.NotEqual(IntPtr.Zero, data);

            Marshal.WriteInt32(priv, Status, 0);                 // ARV_BUFFER_STATUS_SUCCESS
            Marshal.WriteInt64(priv, ReceivedSize, receivedSize < 0 ? allocated : receivedSize);
            Marshal.WriteInt32(priv, PayloadType, payloadType);

            IntPtr part = Marshal.ReadIntPtr(priv, Parts);
            Marshal.WriteInt64(part, PartDataOffset, partOffset);
            Marshal.WriteInt64(part, PartSize, partSize < 0 ? allocated : partSize);
            Marshal.WriteInt32(part, PartDataType, partDataType);
            Marshal.WriteInt32(part, PartPixelFormat, unchecked((int)pixelFormat));
            Marshal.WriteInt32(part, PartWidth, width);
            Marshal.WriteInt32(part, PartHeight, height);
            Marshal.WriteInt32(part, PartXPadding, xPadding);

            Assert.Equal(ArvBufferStatus.Success, buffer.Status);
            Assert.Equal((ArvBufferPayloadType)payloadType, buffer.PayloadType);
            // The image getters answer 0, with a GLib critical, for anything else
            // (arv_buffer_part_is_image, arvbuffer.c:36).
            if (payloadType is Image or 0x0005 or Multipart or 0x000B && partDataType == Part2DImage)
            {
                Assert.Equal(width, buffer.Width);
                Assert.Equal(height, buffer.Height);
                Assert.Equal(pixelFormat, buffer.PixelFormat);
                Assert.Equal((xPadding, 0), buffer.GetImagePadding());
                IntPtr image = AravisNative.arv_buffer_get_image_data(handle, out UIntPtr size);
                Assert.Equal(data + (nint)partOffset, image);
                Assert.Equal((ulong)(partSize < 0 ? allocated : partSize), size.ToUInt64());
            }
            // Read natively: the accessors of Buffer refuse a received size past the allocation (#28).
            IntPtr start = AravisNative.arv_buffer_get_data(handle, out UIntPtr received);
            Assert.Equal(data, start);
            Assert.Equal((ulong)(receivedSize < 0 ? allocated : receivedSize), received.ToUInt64());

            if (noPart)
            {
                Marshal.WriteInt32(priv, NParts, 0);
                Assert.Equal((uint)0, AravisNative.arv_buffer_get_n_parts(handle));
            }
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Sets the received size of <paramref name="buffer"/> (a buffer of <paramref name="allocated"/>
    /// bytes, whichever wrapper holds it), after checking the allocated size, and checks it reads
    /// back natively.
    /// </summary>
    public static void SetReceivedSize(AravisBuffer buffer, long allocated, long receivedSize)
    {
        IntPtr handle = buffer.Handle;
        IntPtr priv = Marshal.ReadIntPtr(handle, PrivOffset);
        Assert.Equal(allocated, Marshal.ReadInt64(priv, AllocatedSize));

        Marshal.WriteInt64(priv, ReceivedSize, receivedSize);

        AravisNative.arv_buffer_get_data(handle, out UIntPtr received);
        Assert.Equal((ulong)receivedSize, received.ToUInt64());
    }

    /// <summary>A native buffer of <paramref name="allocated"/> bytes the binding did not allocate; the caller owns it.</summary>
    private static IntPtr NativeAllocation(int allocated)
    {
        IntPtr handle = AravisNative.arv_buffer_new_allocate((UIntPtr)(uint)allocated);
        Assert.NotEqual(IntPtr.Zero, handle);
        return handle;
    }
}
