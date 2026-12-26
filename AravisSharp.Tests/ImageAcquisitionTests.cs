using System;
using System.IO;
using AravisSharp;
using AravisSharp.Native;
using AravisSharp.Utilities;
using Xunit;

namespace AravisSharp.Tests;

/// <summary>
/// Integration tests that acquire frames from the test camera: the fake camera, or the
/// device named by ARAVIS_TEST_DEVICE_ID. Skipped only when native Aravis is missing.
/// </summary>
[Collection("CameraAcquisition")]
public class ImageAcquisitionTests : IDisposable
{
    private readonly Camera _camera;

    // Open and configure failures propagate: a camera that cannot be set up must fail the
    // test, not turn it into a silent pass.
    public ImageAcquisitionTests()
    {
        _camera = CameraTestHelpers.OpenTestCamera();
        try
        {
            CameraTestHelpers.ConfigureForAcquisition(_camera);
        }
        catch
        {
            _camera.Dispose();
            throw;
        }
    }

    public void Dispose() => _camera.Dispose();

    private static Stream CreateStreamWithBuffers(Camera camera, int numBuffers, out uint payloadSize)
    {
        payloadSize = camera.GetPayloadSize();
        var stream = camera.CreateStream();
        for (int i = 0; i < numBuffers; i++)
            stream.PushBuffer(new Buffer((int)payloadSize));
        return stream;
    }

    [NativeFact]
    public void AcquireSingleFrame_StatusShouldBeSuccess()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        _camera.StartAcquisition();
        try
        {
            var buffer = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buffer);
            using (buffer)
            {
                Assert.Equal(ArvBufferStatus.Success, buffer.Status);
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }

    [NativeFact]
    public void AcquireSingleFrame_DimensionsShouldBePositive()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        _camera.StartAcquisition();
        try
        {
            var buffer = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buffer);
            using (buffer)
            {
                Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                Assert.True(buffer.Width > 0, $"Expected positive width, got {buffer.Width}");
                Assert.True(buffer.Height > 0, $"Expected positive height, got {buffer.Height}");
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }

    [NativeFact]
    public void AcquireSingleFrame_DataShouldBeNonEmpty()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        _camera.StartAcquisition();
        try
        {
            var buffer = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buffer);
            using (buffer)
            {
                Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                var (dataPtr, size) = buffer.GetData();
                Assert.NotEqual(IntPtr.Zero, dataPtr);
                Assert.True(size > 0, $"Expected non-empty data, got size={size}");
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }

    [NativeFact]
    public void AcquireSingleFrame_DataSizeMatchesDimensions()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out var payloadSize);

        _camera.StartAcquisition();
        try
        {
            var buffer = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buffer);
            using (buffer)
            {
                Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                var (_, size) = buffer.GetData();
                var imageSize = ImageHelper.CalculateBufferSize(buffer.Width, buffer.Height, buffer.PixelFormat);
                if (CameraTestHelpers.UsesFakeCamera)
                {
                    Assert.Equal(imageSize, size);
                }
                else
                {
                    // A real camera may pad its payload: the Opto Engineering ITA32 rounds it
                    // up to a multiple of 512 bytes (issue #21). The data holds at least the
                    // image, and never more than the payload the camera announced.
                    Assert.True(payloadSize >= imageSize, $"The camera announces a payload of {payloadSize} bytes for an image of {imageSize}.");
                    Assert.InRange(size, imageSize, (int)payloadSize);
                }
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }

    [NativeFact]
    public void AcquireAndSavePng_ShouldCreateValidFile()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        var path = Path.Combine(Path.GetTempPath(), $"aravis_test_{Guid.NewGuid():N}.png");
        try
        {
            _camera.StartAcquisition();
            try
            {
                var buffer = stream.PopBuffer(timeoutMs: 5000);
                Assert.NotNull(buffer);
                using (buffer)
                {
                    Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                    ImageHelper.SaveToPng(buffer, path);
                }
            }
            finally
            {
                _camera.StopAcquisition();
            }

            Assert.True(File.Exists(path), "PNG file was not created");
            var info = new FileInfo(path);
            Assert.True(info.Length > 0, "PNG file is empty");

            // Verify it is a valid PNG (starts with PNG magic bytes)
            var header = new byte[8];
            using var fs = File.OpenRead(path);
            _ = fs.Read(header, 0, 8);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, header);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [NativeFact]
    public void AcquireMultipleFrames_AllShouldSucceed()
    {
        const int framesToAcquire = 5;

        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, framesToAcquire + 2, out _);

        int successCount = 0;

        _camera.StartAcquisition();
        try
        {
            for (int i = 0; i < framesToAcquire; i++)
            {
                var buffer = stream.PopBuffer(timeoutMs: 5000);
                Assert.NotNull(buffer);
                if (buffer.Status == ArvBufferStatus.Success)
                    successCount++;
                stream.PushBuffer(buffer);
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }

        Assert.Equal(framesToAcquire, successCount);
    }

    [NativeFact]
    public void AcquireFrames_StreamStatisticsShouldShowNoFailures()
    {
        const int framesToAcquire = 3;

        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, framesToAcquire + 2, out _);

        _camera.StartAcquisition();
        try
        {
            for (int i = 0; i < framesToAcquire; i++)
            {
                var buffer = stream.PopBuffer(timeoutMs: 5000);
                if (buffer != null)
                    stream.PushBuffer(buffer);
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }

        var (completed, failures, _) = stream.GetStatistics();
        Assert.True(completed > 0, "No frames completed");
        Assert.Equal(0UL, failures);
    }

    [NativeFact]
    public void AcquireFrame_FrameIdShouldIncrement()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out var payloadSize);

        ulong firstId = 0, secondId = 0;

        _camera.StartAcquisition();
        try
        {
            var buf1 = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buf1);
            using (buf1)
            {
                Assert.Equal(ArvBufferStatus.Success, buf1.Status);
                firstId = buf1.FrameId;
                stream.PushBuffer(new Buffer((int)payloadSize));
            }

            var buf2 = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buf2);
            using (buf2)
            {
                Assert.Equal(ArvBufferStatus.Success, buf2.Status);
                secondId = buf2.FrameId;
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }

        Assert.True(secondId > firstId, $"Frame IDs did not increment: {firstId} -> {secondId}");
    }

    [NativeFact]
    public void AcquireFrame_TimestampShouldBeNonZero()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        _camera.StartAcquisition();
        try
        {
            var buffer = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buffer);
            using (buffer)
            {
                Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                Assert.True(buffer.Timestamp > 0, $"Timestamp was zero");
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }

    // #41: Aravis 0.8.37 replaced the time of day by a monotonic clock. An application that takes
    // SystemTimestamp for a date is only warned by the documentation, which this test pins.
    [NativeFact]
    public void AcquireFrame_SystemTimestamp_ShouldComeFromTheDocumentedClock()
    {
        const long marginUs = 50_000; // the time of day can be adjusted between two readings
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        long before = CameraTestHelpers.AravisClockUs();
        _camera.StartAcquisition();
        try
        {
            using var buffer = stream.PopBuffer(timeoutMs: 5000);
            long after = CameraTestHelpers.AravisClockUs();
            Assert.NotNull(buffer);
            Assert.Equal(ArvBufferStatus.Success, buffer.Status);
            Assert.InRange((long)(buffer.SystemTimestamp / 1000), before - marginUs, after + marginUs);
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }

    [NativeFact]
    public void AcquireFrame_CopyDataShouldMatchSpanData()
    {
        _camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateStreamWithBuffers(_camera, 5, out _);

        _camera.StartAcquisition();
        try
        {
            var buffer = stream.PopBuffer(timeoutMs: 5000);
            Assert.NotNull(buffer);
            using (buffer)
            {
                Assert.Equal(ArvBufferStatus.Success, buffer.Status);

                var copied = buffer.CopyData();
                var span = buffer.GetDataSpan();

                Assert.Equal(copied.Length, span.Length);
                Assert.True(copied.AsSpan().SequenceEqual(span), "CopyData and GetDataSpan returned different bytes");
            }
        }
        finally
        {
            _camera.StopAcquisition();
        }
    }
}
