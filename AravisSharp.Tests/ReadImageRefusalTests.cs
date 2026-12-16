using AravisSharp.Native;
using AravisSharp.Utilities;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #24, fix round 1: what <see cref="AravisBuffer.ReadImage{TResult}"/> refuses
/// (findings 2, 9), how it behaves against a concurrent Dispose() (finding 6, K5), and
/// <see cref="ImageHelper.SaveToPgm"/> leaving no file for a refused buffer (finding 7).
/// Buffers that no camera produces (a JPEG payload, a short image) are forged with
/// <see cref="ForgedBuffer"/>.
/// </summary>
[Collection("CameraAcquisition")]
public class ReadImageRefusalTests
{
    #region Payload type and part data type (finding 2)

    [SixtyFourBitFact]
    public void ReadImage_PayloadNotAnImage_ThrowsInvalidOperation_NamingIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (var payloadType in new[] { ArvBufferPayloadType.RawData, ArvBufferPayloadType.ChunkData, ArvBufferPayloadType.Jpeg,
                     ArvBufferPayloadType.H264, ArvBufferPayloadType.MultizoneImage, ArvBufferPayloadType.GenDCComponentData })
        {
            using var buffer = ForgedBuffer.Create(16, 4, 4, payloadType: (int)payloadType);
            int calls = 0;
            var ex = Assert.Throws<InvalidOperationException>(() => buffer.ReadImage(_ => ++calls));
            Assert.Contains(payloadType.ToString(), ex.Message);
            Assert.Equal(0, calls);
        }
    }

    [SixtyFourBitFact]
    public void ReadImage_PartZeroNotA2DImage_ThrowsInvalidOperation_NamingIt()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (int partType in new[] { ForgedBuffer.PartJpeg, 0x0002 /* 2D biplanar */, 0x0005 /* 3D image */, 0x000A /* chunk */ })
        {
            using var buffer = ForgedBuffer.Create(16, 4, 4, partDataType: partType);
            int calls = 0;
            var ex = Assert.Throws<InvalidOperationException>(() => buffer.ReadImage(_ => ++calls));
            Assert.Contains($"0x{partType:X4}", ex.Message);
            Assert.Equal(0, calls);
        }
    }

    [SixtyFourBitFact]
    public void ReadImage_ImagePayloadTypes_AreAccepted()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        foreach (var payloadType in new[] { ArvBufferPayloadType.Image, ArvBufferPayloadType.ExtendedChunkData,
                     ArvBufferPayloadType.Multipart, ArvBufferPayloadType.GenDCContainer })
        {
            using var buffer = ForgedBuffer.Create(16, 4, 4, payloadType: (int)payloadType);
            Assert.Equal(16, buffer.ReadImage(view => view.Data.Length));
        }
    }

    [SixtyFourBitFact]
    public void ReadImage_RowPaddingOfTheBuffer_IsTheViewsStrideMinusItsRowLength()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        // 4 x 3 Mono8 with 2 bytes of padding per row: stride 6, rows at 0, 6, 12.
        using var buffer = ForgedBuffer.Create(32, 4, 3, xPadding: 2);
        var pattern = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        System.Runtime.InteropServices.Marshal.Copy(pattern, 0, buffer.GetData().Data, pattern.Length);

        var (stride, rowLength, row1, length) = buffer.ReadImage(view =>
            (view.Stride, view.RowLength, view.GetRow(1).ToArray(), view.Data.Length));

        Assert.Equal(4, rowLength);
        Assert.Equal(rowLength + 2, stride);
        Assert.Equal(new byte[] { 7, 8, 9, 10 }, row1);
        Assert.Equal(16, length); // 6 * 2 + 4
    }

    #endregion

    #region Pushed back to the stream (finding 9)

    [NativeFact]
    public void ReadImage_BufferPushedBackToTheStream_ThrowsObjectDisposed_WithoutCallingTheReader()
    {
        using var camera = CameraTestHelpers.OpenTestCamera();
        CameraTestHelpers.ConfigureForAcquisition(camera);
        using var buffer = camera.AcquireSingleFrame();
        Assert.Equal(ArvBufferStatus.Success, buffer.Status);
        using var stream = camera.CreateStream();

        stream.PushBuffer(buffer);

        int calls = 0;
        Assert.Throws<ObjectDisposedException>(() => buffer.ReadImage(_ => ++calls));
        Assert.Equal(0, calls);
    }

    #endregion

    #region Dispose() from other threads during ReadImage (finding 6, K5)

    [NativeFact]
    public void ReadImage_WhileAnotherThreadDisposes_OnlyEverSucceedsOrThrowsObjectDisposed()
    {
        const int Workers = 4;
        using var camera = CameraTestHelpers.OpenTestCamera();
        CameraTestHelpers.ConfigureForAcquisition(camera);

        // Several rounds: the dispose lands at a different point of the readers' loops each time.
        for (int round = 0; round < 5; round++)
        {
            var buffer = camera.AcquireSingleFrame();
            long id = GObjectReleaseProbe.Watch(buffer.Handle);
            int expectedLength = buffer.CopyData().Length;
            int callbacksOnAReleasedBuffer = 0;
            using var started = new CountdownEvent(Workers);
            using var giveUp = new CancellationTokenSource();

            var workers = Enumerable.Range(0, Workers).Select(_ => Task.Run(() =>
            {
                bool signalled = false;
                try
                {
                    while (!giveUp.IsCancellationRequested)
                    {
                        buffer.ReadImage(view =>
                        {
                            if (GObjectReleaseProbe.ReleaseCount(id) != 0)
                                Interlocked.Increment(ref callbacksOnAReleasedBuffer);
                            // Touch the first and the last byte: memory that must still be there.
                            return view.Data[0] + view.Data[view.Data.Length - 1] + view.Data.Length;
                        });
                        if (!signalled)
                        {
                            signalled = true;
                            started.Signal();
                        }
                    }
                    return (Exception?)null; // never refused: reported below
                }
                catch (Exception ex)
                {
                    return ex;
                }
                finally
                {
                    if (!signalled)
                        started.Signal();
                }
            })).ToArray();

            Assert.True(started.Wait(TimeSpan.FromSeconds(30)), "the readers did not start");
            buffer.Dispose();
            // A reader that has not been refused 10 s after Dispose() returned is a failure.
            giveUp.CancelAfter(TimeSpan.FromSeconds(10));
            Assert.True(Task.WaitAll(workers, TimeSpan.FromSeconds(60)), "the readers did not stop");

            Assert.All(workers.Select(w => w.Result), outcome => Assert.IsType<ObjectDisposedException>(outcome));
            Assert.Equal(0, callbacksOnAReleasedBuffer);
            Assert.Equal(1, GObjectReleaseProbe.ReleaseCount(id));
            Assert.True(expectedLength > 0);
        }
    }

    #endregion

    #region SaveToPgm leaves no file for a refused buffer (finding 7)

    [SixtyFourBitFact]
    public void SaveToPgm_ShortBuffer_LeavesNoFile()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        // 16 bytes for an 8 x 8 Mono8 image.
        using var buffer = ForgedBuffer.Create(16, 8, 8);
        string path = Path.Combine(Path.GetTempPath(), $"aravis_short_{Guid.NewGuid():N}.pgm");
        try
        {
            Assert.Throws<InvalidOperationException>(() => ImageHelper.SaveToPgm(buffer, path));
            Assert.False(File.Exists(path), "a refused buffer left a file");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [NativeFact]
    public void SaveToPgm_BufferNotFilled_LeavesNoFile()
    {
        using var buffer = new AravisBuffer(1024);
        string path = Path.Combine(Path.GetTempPath(), $"aravis_empty_{Guid.NewGuid():N}.pgm");
        try
        {
            Assert.Throws<InvalidOperationException>(() => ImageHelper.SaveToPgm(buffer, path));
            Assert.False(File.Exists(path), "a refused buffer left a file");
        }
        finally
        {
            File.Delete(path);
        }
    }

    #endregion
}
