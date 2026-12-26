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
/// allocated, with the Aravis 0.8.36 and 0.8.37 layout on a 64-bit process (arvbufferprivate.h), through
/// <see cref="ForgedBuffer"/>, which checks the layout before writing. The reader never
/// touches the pixels, so the forged view is not read.
/// </remarks>
public class ReadImagePartBoundsRedTeamTests
{
    private const int Allocated = 16;

    /// <summary>
    /// A successful Mono8 image whose part 0 is described by the arguments: forged by
    /// <see cref="ForgedBuffer"/> (layout checked before writing; it then checks that the getters,
    /// <c>arv_buffer_get_image_data</c> included, report the part at the forged offset and size).
    /// </summary>
    private static AravisBuffer Forge(long partOffset, long partSize, int width, int height) =>
        ForgedBuffer.Create(Allocated, width, height, partSize: partSize, partOffset: partOffset);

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

    [SixtyFourBitFact]
    public void ReadImage_PartSizeLargerThanTheBuffer_DoesNotHandOutMemoryPastIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        // A multipart leader declaring an 8x8 part 0 (64 bytes) in a 16-byte buffer.
        using var buffer = Forge(partOffset: 0, partSize: 64, width: 8, height: 8);

        var thrown = Record.Exception(() => BytesPastTheBuffer(buffer));

        // Either refused, or a view that stays inside the buffer.
        if (thrown is null)
            Assert.True(BytesPastTheBuffer(buffer) <= 0, "the view extends past the buffer's memory");
        else
            Assert.IsType<InvalidOperationException>(thrown);
    }

    [SixtyFourBitFact]
    public void ReadImage_PartOffsetPlusSizePastTheReceivedData_DoesNotHandOutMemoryPastIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        // arvuvstream.c:254 and :328: part 0 at the component's data offset (8), with the size
        // of the whole transfer (16); a 4x4 image then claims 8 bytes past the buffer.
        using var buffer = Forge(partOffset: 8, partSize: Allocated, width: 4, height: 4);

        var thrown = Record.Exception(() => BytesPastTheBuffer(buffer));

        if (thrown is null)
            Assert.True(BytesPastTheBuffer(buffer) <= 0, "the view extends past the buffer's memory");
        else
            Assert.IsType<InvalidOperationException>(thrown);
    }
}
