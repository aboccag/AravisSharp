using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests.RedTeam;

/// <summary>
/// Red team of #24, pass 2 (RT-2): the RT-1 fix bounds part 0 by the received size
/// (<c>arv_buffer_get_data</c>), but Aravis does not bound the received size by the buffer's
/// allocation on the GigE multipart path. <c>_process_multipart_block</c>
/// (aravis/src/arvgvstream.c:589-624) drops a block only when it ends past the allocation, then
/// adds its size to <c>received_size</c> whatever its offset: blocks at the same offset are
/// all counted. The number of packets the frame waits for comes from the part sizes the
/// leader declares (arvgvstream.c:285-298), and the frame closes as a success once they all
/// arrived (:808-811). A device can then complete a frame whose received size, and part 0's
/// declared size, exceed the allocation; <see cref="AravisBuffer.ReadImage{TResult}"/> hands
/// out a view past the buffer's memory.
/// </summary>
/// <remarks>
/// Forged as in <see cref="ReadImagePartBoundsRedTeamTests"/> (0.8.36 layout, LP64, checked
/// before writing). The reader never touches the pixels.
/// </remarks>
public class ReadImageReceivedSizeRedTeamTests
{
    private const int PrivOffset = 24;
    private const int AllocatedSize = 0, Data = 16, ReceivedSize = 48;
    private const int Multipart = 0x000a;    // ARV_BUFFER_PAYLOAD_TYPE_MULTIPART
    private const int Allocated = 16;

    [SixtyFourBitFact(Skip = "RT-2: ReadImage bounds part 0 by the received size, which Aravis does not bound by the allocation (GigE multipart blocks at one offset are all counted, arvgvstream.c:589-624)")]
    public unsafe void ReadImage_ReceivedSizeLargerThanTheAllocation_DoesNotHandOutMemoryPastIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        // A multipart leader declaring an 8x8 part 0 (64 bytes) in a 16-byte buffer, and 64
        // bytes counted as received: blocks sent again and again at offset 0.
        using var buffer = ForgedBuffer.Create(Allocated, width: 8, height: 8, payloadType: Multipart, partSize: 64);
        IntPtr priv = Marshal.ReadIntPtr(buffer.Handle, PrivOffset);
        Assert.Equal(Allocated, Marshal.ReadInt64(priv, AllocatedSize));
        Assert.Equal(Allocated, Marshal.ReadInt64(priv, ReceivedSize));
        Marshal.WriteInt64(priv, ReceivedSize, 64);
        IntPtr data = Marshal.ReadIntPtr(priv, Data);
        Assert.Equal(64, buffer.GetData().Size);

        long pastTheAllocation = 0;
        var thrown = Record.Exception(() => pastTheAllocation = buffer.ReadImage(view =>
        {
            fixed (byte* p = view.Data)
                return (long)(nint)p + view.Data.Length - ((long)data + Allocated);
        }));

        // Either refused, or a view that stays inside the allocation.
        if (thrown is null)
            Assert.True(pastTheAllocation <= 0, $"the view extends {pastTheAllocation} bytes past the buffer's allocation");
        else
            Assert.IsType<InvalidOperationException>(thrown);
    }
}
