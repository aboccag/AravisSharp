using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisSharp.Utilities;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #28 (docs/buffer-allocation-bound-spec.md): the data accessors of
/// <see cref="AravisBuffer"/> bound the received size by the size the binding allocated.
/// Aravis does not cap the received size by the allocation (GigE multipart counts repeated
/// blocks, arvgvstream.c:610-622), so an over-received buffer is refused, and so is a buffer
/// whose allocated size the binding does not know. Buffers are forged as in
/// <see cref="ForgedBuffer"/> (0.8.36 layout, LP64). With the bound in place no test reads past
/// an allocation; without it (the red run), the over-received tests read up to 48 bytes of heap
/// past it.
/// </summary>
[Collection("CameraAcquisition")]
public class BufferAllocationBoundTests
{
    private const int Allocated = 16;

    /// <summary>A 4x4 Mono8 image fills the 16 bytes allocated.</summary>
    private const int Side = 4;

    /// <summary>Received sizes past the allocation: one byte, and four times it.</summary>
    private static readonly long[] OverReceived = { Allocated + 1, 4 * Allocated };

    /// <summary>The accessors of #28, each reading the whole data of the buffer.</summary>
    private static readonly (string Name, Action<AravisBuffer> Read)[] Accessors =
    {
        ("GetData", b => b.GetData()),
        ("GetDataSpan", b => b.GetDataSpan()),
        ("CopyData", b => b.CopyData()),
        ("CopyDataTo", b => b.CopyDataTo(new byte[8 * Allocated])),
        ("ReadData", b => b.ReadData(static data => data.Length)),
        ("ReadImage", b => b.ReadImage(static view => view.Data.Length)),
    };

    // --- AC-2: over-received ---

    [SixtyFourBitFact]
    public void EveryAccessor_OverReceived_RefusesNamingBothSizes()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (long received in OverReceived)
        {
            foreach (var (name, read) in Accessors)
            {
                using var buffer = ForgedBuffer.Create(Allocated, Side, Side, receivedSize: received);

                var thrown = Record.Exception(() => read(buffer));

                var refused = Assert.IsType<InvalidOperationException>(thrown);
                Assert.True(refused.Message.Contains(received.ToString(), StringComparison.Ordinal) &&
                            refused.Message.Contains(Allocated.ToString(), StringComparison.Ordinal),
                    $"{name}, {received} bytes received: the message does not name both sizes: {refused.Message}");
            }
        }
    }

    [SixtyFourBitFact]
    public void CopyDataTo_OverReceived_LeavesTheDestinationUntouched()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (long received in OverReceived)
        {
            using var buffer = ForgedBuffer.Create(Allocated, Side, Side, receivedSize: received);
            WritePattern(buffer);
            var destination = new byte[8 * Allocated];
            Array.Fill(destination, (byte)0xA5);

            Assert.Throws<InvalidOperationException>(() => buffer.CopyDataTo(destination));

            Assert.All(destination, b => Assert.Equal(0xA5, b));
        }
    }

    [SixtyFourBitFact]
    public void ReadImage_OverReceived_NeverCallsTheReader()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (long received in OverReceived)
        {
            // Part 0 declared as large as the received size, as a GigE multipart leader may.
            using var buffer = ForgedBuffer.Create(Allocated, Side, Side, payloadType: ForgedBuffer.Multipart,
                partSize: received, receivedSize: received);
            int calls = 0;

            var refused = Assert.Throws<InvalidOperationException>(() => buffer.ReadImage(view => ++calls));

            // The bound refused it, not one of the other checks of ReadImage.
            Assert.Contains($"more than the {Allocated} bytes allocated", refused.Message, StringComparison.Ordinal);
            Assert.Equal(0, calls);
        }
    }

    // --- AC-3: within the allocation ---

    [SixtyFourBitFact]
    public void EveryAccessor_ReceivedTheWholeAllocation_HandsOutTheReceivedBytes() =>
        AssertWithinAllocationUnchanged(received: Allocated, height: Side);

    [SixtyFourBitFact]
    public void EveryAccessor_ReceivedLessThanTheAllocation_HandsOutTheReceivedBytes() =>
        AssertWithinAllocationUnchanged(received: Allocated / 2, height: Side / 2);

    private static void AssertWithinAllocationUnchanged(int received, int height)
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        using var buffer = ForgedBuffer.Create(Allocated, Side, height, partSize: received, receivedSize: received);
        byte[] expected = WritePattern(buffer).AsSpan(0, received).ToArray();

        var (data, size) = buffer.GetData();
        Assert.Equal(received, size);
        Assert.Equal(NativeData(buffer), data);
        Assert.Equal(expected, buffer.GetDataSpan().ToArray());
        Assert.Equal(expected, buffer.CopyData());
        Assert.Equal(expected, buffer.ReadData(static d => d.ToArray()));
        var destination = new byte[Allocated];
        buffer.CopyDataTo(destination);
        Assert.Equal(expected, destination.AsSpan(0, received).ToArray());
        Assert.Equal(expected, buffer.ReadImage(static view => view.Data.ToArray()));
    }

    // --- AC-4: the allocated size survives a stream round trip ---

    [SixtyFourBitFact]
    public void PoppedBuffer_IsKnown_AndRefusedOnceOverReceived()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        using var camera = CameraTestHelpers.OpenTestCamera();
        CameraTestHelpers.ConfigureForAcquisition(camera);
        camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        int payload = checked((int)camera.GetPayloadSize());
        using var stream = camera.CreateStream();
        var pushed = new AravisBuffer(payload);
        IntPtr native = pushed.Handle;
        stream.PushBuffer(pushed);

        AravisBuffer? popped;
        camera.StartAcquisition();
        try
        {
            popped = stream.PopBuffer(timeoutMs: 5000);
        }
        finally
        {
            camera.StopAcquisition();
        }

        Assert.NotNull(popped);
        using (popped)
        {
            // A new wrapper of the same native buffer.
            Assert.Equal(native, popped.Handle);
            Assert.Equal(ArvBufferStatus.Success, popped.Status);

            // Known: read as before, within the allocation.
            var (_, received) = popped.GetData();
            Assert.InRange(received, 1, payload);
            Assert.Equal(received, popped.CopyData().Length);

            ForgedBuffer.SetReceivedSize(popped, payload, payload + 1L);
            var refused = Assert.Throws<InvalidOperationException>(() => popped.GetData());
            Assert.Contains((payload + 1L).ToString(), refused.Message, StringComparison.Ordinal);
            Assert.Contains(payload.ToString(), refused.Message, StringComparison.Ordinal);
            Assert.Throws<InvalidOperationException>(() => popped.CopyData());
            refused = Assert.Throws<InvalidOperationException>(() => popped.ReadImage(static view => view.Width));
            Assert.Contains($"more than the {payload} bytes allocated", refused.Message, StringComparison.Ordinal);

            // Leave it as Aravis filled it before the stream finalizes it.
            ForgedBuffer.SetReceivedSize(popped, payload, received);
        }
    }

    // --- AC-5: a native buffer the binding did not allocate ---

    [SixtyFourBitFact]
    public void EveryAccessor_BufferTheBindingDidNotAllocate_Refuses()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (var (name, read) in Accessors)
        {
            // Received exactly the allocation: only the unknown allocated size is wrong.
            using var buffer = ForgedBuffer.Create(Allocated, Side, Side, allocatedByTheBinding: false);

            var thrown = Record.Exception(() => read(buffer));

            Assert.True(thrown is InvalidOperationException,
                $"{name} on a buffer the binding did not allocate: {thrown?.GetType().Name ?? "no exception"}");
            Assert.Contains("allocated size is unknown", thrown!.Message, StringComparison.Ordinal);
        }
    }

    // --- The exports of ImageHelper inherit the bound ---

    [SixtyFourBitFact]
    public void Exports_OverReceivedOrUnknownAllocation_RefuseAndLeaveNoFile()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        var exports = new (string Name, Action<AravisBuffer, string> Save)[]
        {
            ("raw", ImageHelper.SaveToRawFile),
            ("pgm", ImageHelper.SaveToPgm),
            ("png", ImageHelper.SaveToPng),
        };
        foreach (var (name, save) in exports)
        {
            foreach (bool known in new[] { true, false })
            {
                using var buffer = ForgedBuffer.Create(Allocated, Side, Side,
                    receivedSize: known ? Allocated + 1 : Allocated, allocatedByTheBinding: known);
                string path = Path.Combine(Path.GetTempPath(), $"aravissharp-{Guid.NewGuid():N}.{name}");
                try
                {
                    var refused = Assert.Throws<InvalidOperationException>(() => save(buffer, path));
                    Assert.Contains(known ? $"more than the {Allocated} bytes allocated" : "allocated size is unknown",
                        refused.Message, StringComparison.Ordinal);
                    Assert.False(File.Exists(path), $"{name}: a refused buffer left a file");
                }
                finally
                {
                    File.Delete(path);
                }
            }
        }
    }

    /// <summary>Fills the allocation with 1, 2, 3...; returns what was written.</summary>
    private static byte[] WritePattern(AravisBuffer buffer)
    {
        var pattern = new byte[Allocated];
        for (int i = 0; i < pattern.Length; i++)
            pattern[i] = (byte)(i + 1);
        Marshal.Copy(pattern, 0, NativeData(buffer), pattern.Length);
        return pattern;
    }

    private static IntPtr NativeData(AravisBuffer buffer) => AravisNative.arv_buffer_get_data(buffer.Handle, out _);
}
