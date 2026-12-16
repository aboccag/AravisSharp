using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests.RedTeam;

/// <summary>
/// Red team of #24 (RT-1): <see cref="AravisBuffer.ReadImage{TResult}"/> trusts the size of
/// part 0 (<c>arv_buffer_get_image_data</c>) as readable memory. Aravis does not bound it by
/// the buffer's allocation: a GigE multipart leader declares each part's size, unchecked
/// (aravis/src/arvgvstream.c:504-520, while data blocks past the allocation are dropped,
/// :610-617), and the USB3 GenDC path sets part 0's offset to the component's data offset
/// but its size to the whole transfer (arvuvstream.c:254, :328). The view can then extend
/// past the buffer's memory, and pixels are read from memory the buffer does not own.
/// Before #24 the exports read <c>arv_buffer_get_data</c>, bounded by the received size.
/// </summary>
/// <remarks>
/// No camera or stream is needed: the test forges the private fields of a buffer it
/// allocated, with the Aravis 0.8.36 layout on a 64-bit process (arvbufferprivate.h), and
/// checks the layout before writing. The reader never touches the pixels, so the forged
/// view is not read.
/// </remarks>
public class ReadImagePartBoundsRedTeamTests
{
    // GObject (24 bytes on LP64), then ArvBufferPrivate *priv.
    private const int PrivOffset = 24;
    // ArvBufferPrivate (arvbufferprivate.h), LP64.
    private const int AllocatedSize = 0, Data = 16, Status = 40, ReceivedSize = 48, PayloadType = 56, NParts = 96, Parts = 104;
    // ArvBufferPartInfos, LP64.
    private const int PartDataOffset = 0, PartSize = 8, PartDataType = 20, PartPixelFormat = 24, PartWidth = 28, PartHeight = 32, PartXPadding = 44;

    private const int Allocated = 16;

    /// <summary>Makes <paramref name="buffer"/> a successful Mono8 image whose part 0 is described by the arguments.</summary>
    private static void Forge(AravisBuffer buffer, long partOffset, long partSize, int width, int height)
    {
        IntPtr handle = buffer.Handle;
        IntPtr priv = Marshal.ReadIntPtr(handle, PrivOffset);

        // The layout is the one assumed: fail loudly rather than write at the wrong place.
        Assert.Equal(Allocated, Marshal.ReadInt64(priv, AllocatedSize));
        Assert.Equal((uint)1, AravisNative.arv_buffer_get_n_parts(handle));
        Assert.Equal(1, Marshal.ReadInt32(priv, NParts));
        IntPtr data = Marshal.ReadIntPtr(priv, Data);
        Assert.NotEqual(IntPtr.Zero, data);

        Marshal.WriteInt32(priv, Status, 0);                 // ARV_BUFFER_STATUS_SUCCESS
        Marshal.WriteInt64(priv, ReceivedSize, Allocated);   // the whole allocation was received
        Marshal.WriteInt32(priv, PayloadType, 1);            // ARV_BUFFER_PAYLOAD_TYPE_IMAGE

        IntPtr part = Marshal.ReadIntPtr(priv, Parts);
        Marshal.WriteInt64(part, PartDataOffset, partOffset);
        Marshal.WriteInt64(part, PartSize, partSize);
        Marshal.WriteInt32(part, PartDataType, 1);           // ARV_BUFFER_PART_DATA_TYPE_2D_IMAGE
        Marshal.WriteInt32(part, PartPixelFormat, unchecked((int)ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8));
        Marshal.WriteInt32(part, PartWidth, width);
        Marshal.WriteInt32(part, PartHeight, height);
        Marshal.WriteInt32(part, PartXPadding, 0);

        // Sanity: Aravis now reports what was forged.
        Assert.Equal(ArvBufferStatus.Success, buffer.Status);
        Assert.Equal(width, buffer.Width);
        Assert.Equal(height, buffer.Height);
        IntPtr image = AravisNative.arv_buffer_get_image_data(handle, out UIntPtr size);
        Assert.Equal(data + (nint)partOffset, image);
        Assert.Equal((ulong)partSize, size.ToUInt64());
    }

    /// <summary>
    /// Bytes of the view's data that lie past the buffer's received data (the allocation here),
    /// measured with pointers, without reading the pixels.
    /// </summary>
    private static unsafe long BytesPastTheBuffer(AravisBuffer buffer)
    {
        var (start, received) = buffer.GetData();
        return buffer.ReadImage(view =>
        {
            fixed (byte* p = view.Data)
            {
                long end = (long)(nint)p + view.Data.Length;
                return end - ((long)start + received);
            }
        });
    }

    [SixtyFourBitFact(Skip = "RT-1: ReadImage trusts part 0's declared size; a GigE multipart part larger than the buffer gives a view past its memory")]
    public void ReadImage_PartSizeLargerThanTheBuffer_DoesNotHandOutMemoryPastIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        using var buffer = new AravisBuffer(Allocated);
        // A multipart leader declaring an 8x8 part 0 (64 bytes) in a 16-byte buffer.
        Forge(buffer, partOffset: 0, partSize: 64, width: 8, height: 8);

        var thrown = Record.Exception(() => BytesPastTheBuffer(buffer));

        // Either refused, or a view that stays inside the buffer.
        if (thrown is null)
            Assert.True(BytesPastTheBuffer(buffer) <= 0, "the view extends past the buffer's memory");
        else
            Assert.IsType<InvalidOperationException>(thrown);
    }

    [SixtyFourBitFact(Skip = "RT-1: ReadImage trusts part 0's size; USB3 GenDC sets it to the whole transfer past a non-zero offset, the view overruns the buffer")]
    public void ReadImage_PartOffsetPlusSizePastTheReceivedData_DoesNotHandOutMemoryPastIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        using var buffer = new AravisBuffer(Allocated);
        // arvuvstream.c:254 and :328: part 0 at the component's data offset (8), with the size
        // of the whole transfer (16); a 4x4 image then claims 8 bytes past the buffer.
        Forge(buffer, partOffset: 8, partSize: Allocated, width: 4, height: 4);

        var thrown = Record.Exception(() => BytesPastTheBuffer(buffer));

        if (thrown is null)
            Assert.True(BytesPastTheBuffer(buffer) <= 0, "the view extends past the buffer's memory");
        else
            Assert.IsType<InvalidOperationException>(thrown);
    }
}
