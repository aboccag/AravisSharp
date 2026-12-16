using AravisSharp.Imaging;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #24, AC-1 and AC-2: <see cref="AravisBuffer.ReadImage{TResult}"/> holds the native
/// buffer for the whole callback, and refuses to hand out a view it cannot vouch for. The
/// frames come from the test camera (the fake one unless ARAVIS_TEST_DEVICE_ID names another),
/// so the callback really runs on a filled buffer (K6). Release counts come from
/// <see cref="GObjectReleaseProbe"/>.
/// </summary>
[Collection("CameraAcquisition")]
public class ReadImageTests
{
    /// <summary>A frame of the test camera; the caller owns (and disposes) it.</summary>
    private static AravisBuffer AcquireFrame()
    {
        using var camera = CameraTestHelpers.OpenTestCamera();
        CameraTestHelpers.ConfigureForAcquisition(camera);
        var buffer = camera.AcquireSingleFrame();
        Assert.Equal(ArvBufferStatus.Success, buffer.Status);
        return buffer;
    }

    [NativeFact]
    public void ReadImage_OnAFrame_CallsTheReaderOnce_WithTheBuffersImage()
    {
        using var buffer = AcquireFrame();
        var payload = buffer.CopyData();
        var (xPadding, _) = buffer.GetImagePadding();
        int calls = 0;

        var (width, height, stride, rowLength, format, data) = buffer.ReadImage(view =>
        {
            calls++;
            return (view.Width, view.Height, view.Stride, view.RowLength, view.PixelFormat, view.Data.ToArray());
        });

        Assert.Equal(1, calls);
        Assert.Equal(buffer.Width, width);
        Assert.Equal(buffer.Height, height);
        Assert.Equal(buffer.PixelFormat, format);
        Assert.Equal(rowLength + xPadding, stride);
        Assert.Equal(stride * (height - 1) + rowLength, data.Length);
        // A single-part payload: part 0 starts at the payload's first byte.
        Assert.True(data.AsSpan().SequenceEqual(payload.AsSpan(0, data.Length)), "the view differs from CopyData");
    }

    [NativeFact]
    public void ReadImage_DisposedInsideTheCallback_OnTheSameThread_KeepsTheBufferUntilItReturns()
    {
        var buffer = AcquireFrame();
        long id = GObjectReleaseProbe.Watch(buffer.Handle);
        var payload = buffer.CopyData();
        int calls = 0;

        bool unchanged = buffer.ReadImage(view =>
        {
            calls++;
            buffer.Dispose();
            Assert.Equal(0, GObjectReleaseProbe.ReleaseCount(id));
            Assert.Throws<ObjectDisposedException>(() => buffer.Status);
            return view.Data.SequenceEqual(payload.AsSpan(0, view.Data.Length));
        });

        Assert.Equal(1, calls);
        Assert.True(unchanged, "the payload changed while the callback held it");
        Assert.Equal(1, GObjectReleaseProbe.ReleaseCount(id));
    }

    [NativeFact]
    public void ReadImage_DisposedInsideTheCallback_FromAnotherThread_KeepsTheBufferUntilItReturns()
    {
        var buffer = AcquireFrame();
        long id = GObjectReleaseProbe.Watch(buffer.Handle);
        var payload = buffer.CopyData();
        int calls = 0;

        bool unchanged = buffer.ReadImage(view =>
        {
            calls++;
            // Joined, no sleep: Dispose() has returned on the other thread before the reads below.
            Task.Run(buffer.Dispose).Wait();
            Assert.Equal(0, GObjectReleaseProbe.ReleaseCount(id));
            return view.Data.SequenceEqual(payload.AsSpan(0, view.Data.Length));
        });

        Assert.Equal(1, calls);
        Assert.True(unchanged, "the payload changed while the callback held it");
        Assert.Equal(1, GObjectReleaseProbe.ReleaseCount(id));
    }

    private sealed class ReaderFailure : Exception;

    [NativeFact]
    public void ReadImage_ReaderThrows_PropagatesTheException_AndReleasesTheBufferOnce()
    {
        var buffer = AcquireFrame();
        long id = GObjectReleaseProbe.Watch(buffer.Handle);
        var payload = buffer.CopyData();
        var thrown = new ReaderFailure();
        int calls = 0;
        bool unchanged = false;

        var caught = Assert.Throws<ReaderFailure>(() => buffer.ReadImage<int>(view =>
        {
            calls++;
            buffer.Dispose();
            Assert.Equal(0, GObjectReleaseProbe.ReleaseCount(id));
            unchanged = view.Data.SequenceEqual(payload.AsSpan(0, view.Data.Length));
            throw thrown;
        }));

        Assert.Same(thrown, caught);
        Assert.Equal(1, calls);
        Assert.True(unchanged, "the payload changed while the throwing reader held it");
        Assert.Equal(1, GObjectReleaseProbe.ReleaseCount(id));
    }

    [NativeFact]
    public void ReadImage_ReaderThrows_TheBufferStaysUsable()
    {
        using var buffer = AcquireFrame();
        Assert.Throws<ReaderFailure>(() => buffer.ReadImage<int>(_ => throw new ReaderFailure()));
        Assert.Equal(ArvBufferStatus.Success, buffer.Status);
        Assert.Equal(buffer.Width, buffer.ReadImage(view => view.Width));
    }

    [NativeFact]
    public void ReadImage_NeverFilledBuffer_ThrowsInvalidOperation_WithoutCallingTheReader()
    {
        using var buffer = new AravisBuffer(1024);
        int calls = 0;

        var ex = Assert.Throws<InvalidOperationException>(() => buffer.ReadImage(_ => ++calls));

        Assert.Equal(0, calls);
        Assert.Contains(buffer.Status.ToString(), ex.Message);
    }

    [NativeFact]
    public void ReadImage_DisposedBuffer_ThrowsObjectDisposed_WithoutCallingTheReader()
    {
        var buffer = new AravisBuffer(1024);
        buffer.Dispose();
        int calls = 0;

        Assert.Throws<ObjectDisposedException>(() => buffer.ReadImage(_ => ++calls));
        Assert.Equal(0, calls);
    }

    [NativeFact]
    public void ReadImage_NullReader_ThrowsArgumentNull()
    {
        using var buffer = new AravisBuffer(1024);
        var ex = Assert.Throws<ArgumentNullException>(() => buffer.ReadImage<int>(null!));
        Assert.Equal("read", ex.ParamName);
    }

    [NativeFact]
    public void ReadImage_NullReaderOnADisposedBuffer_ThrowsArgumentNull_BeforeTheLease()
    {
        var buffer = new AravisBuffer(1024);
        buffer.Dispose();
        Assert.Throws<ArgumentNullException>(() => buffer.ReadImage<int>(null!));
    }
}
