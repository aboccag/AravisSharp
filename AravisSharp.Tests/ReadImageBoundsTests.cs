using AravisSharp.Imaging;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #24, fix round 1 (RT-1, finding 3): the step of
/// <see cref="AravisBuffer.ReadImage{TResult}"/> between the native reads and
/// <see cref="ImageView.FromPayload"/>, on managed memory, no camera. Part 0 must lie inside the
/// buffer's received data, and its usable length is bounded by it.
/// </summary>
public class ReadImageBoundsTests
{
    private const uint Mono8 = ArvPixelFormat.ARV_PIXEL_FORMAT_MONO_8;

    /// <summary>Runs <paramref name="test"/> with the address of a pinned 32-byte block holding 1..32.</summary>
    private static unsafe void WithBlock(Action<IntPtr> test)
    {
        var block = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        fixed (byte* p = block)
            test((IntPtr)p);
    }

    [Fact]
    public void ViewOfPart_PassesThePaddingThroughToTheStride()
    {
        WithBlock(start =>
        {
            // 2 x 3 Mono8, 3 bytes of padding: stride 5, rows at 0, 5, 10.
            var view = AravisBuffer.ViewOfPart(start, 32, start, 32, 2, 3, 3, Mono8);
            Assert.Equal(5, view.Stride);
            Assert.Equal(2, view.RowLength);
            Assert.Equal(new byte[] { 6, 7 }, view.GetRow(1).ToArray());
            Assert.Equal(12, view.Data.Length);
        });
    }

    [Fact]
    public void ViewOfPart_PartAtAnOffset_StartsThere()
    {
        WithBlock(start =>
        {
            var view = AravisBuffer.ViewOfPart(start + 8, 16, start, 32, 4, 4, 0, Mono8);
            Assert.Equal(new byte[] { 9, 10, 11, 12 }, view.GetRow(0).ToArray());
        });
    }

    [Fact]
    public void ViewOfPart_PartSizePastTheReceivedData_IsCutToIt()
    {
        WithBlock(start =>
        {
            // RT-1, GigE multipart shape: part 0 declares 64 bytes in a 32-byte buffer.
            Assert.Throws<InvalidOperationException>(() => { _ = AravisBuffer.ViewOfPart(start, 64, start, 32, 8, 8, 0, Mono8); });
            // A 4 x 8 image fits in what was received: accepted.
            Assert.Equal(32, AravisBuffer.ViewOfPart(start, 64, start, 32, 4, 8, 0, Mono8).Data.Length);
        });
    }

    [Fact]
    public void ViewOfPart_OffsetPlusSizePastTheReceivedData_IsCutToIt()
    {
        WithBlock(start =>
        {
            // RT-1, USB3 GenDC shape: part 0 at offset 8 with the size of the whole transfer.
            Assert.Throws<InvalidOperationException>(() => { _ = AravisBuffer.ViewOfPart(start + 8, 32, start, 32, 5, 5, 0, Mono8); });
            Assert.Equal(24, AravisBuffer.ViewOfPart(start + 8, 32, start, 32, 4, 6, 0, Mono8).Data.Length);
        });
    }

    [Fact]
    public void ViewOfPart_ReceivedSizeBelowTheAllocation_Bounds()
    {
        WithBlock(start =>
        {
            // Only 10 bytes received: a 4 x 4 image is refused even though the part says 16.
            Assert.Throws<InvalidOperationException>(() => { _ = AravisBuffer.ViewOfPart(start, 16, start, 10, 4, 4, 0, Mono8); });
        });
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(33)]
    [InlineData(4096)]
    public void ViewOfPart_PartOutsideTheReceivedData_ThrowsInvalidOperation(int offset)
    {
        WithBlock(start =>
        {
            var ex = Assert.Throws<InvalidOperationException>(() => { _ = AravisBuffer.ViewOfPart(start + offset, 1, start, 32, 1, 1, 0, Mono8); });
            Assert.Contains("outside", ex.Message);
        });
    }

    [Fact]
    public void ViewOfPart_NullPart_ThrowsInvalidOperation()
    {
        WithBlock(start =>
        {
            Assert.Throws<InvalidOperationException>(() => { _ = AravisBuffer.ViewOfPart(IntPtr.Zero, 16, start, 32, 4, 4, 0, Mono8); });
        });
    }

    [Fact]
    public void ViewOfPart_PartAtTheEnd_IsEmptyAndRefusedAsShort()
    {
        WithBlock(start =>
        {
            var ex = Assert.Throws<InvalidOperationException>(() => { _ = AravisBuffer.ViewOfPart(start + 32, 16, start, 32, 1, 1, 0, Mono8); });
            Assert.StartsWith("Buffer holds 0 bytes", ex.Message);
        });
    }

    [Fact]
    public void ViewOfPart_FormatIsStillCheckedByFromPayload()
    {
        WithBlock(start =>
        {
            Assert.Throws<NotSupportedException>(() => { _ = AravisBuffer.ViewOfPart(start, 32, start, 32, 2, 2, 0, 0x010C0006); });
        });
    }
}
