using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #38 (docs/usb3-push-refusal-spec.md): Aravis keeps the memory of the first buffer it saw
/// at an address, so <see cref="Stream.PushBuffer"/> refuses, on a USB3 stream, a known address
/// with other memory, and an empty buffer.
/// </summary>
/// <remarks>
/// CI has no USB3 camera: the tests give a <see cref="PushedBufferRecord"/> to a fake stream, so
/// that the rules apply to it, and seed it with other memory for the address of a live buffer. No
/// luck of the allocator is involved. The last test takes the real path, on a USB3 camera.
/// </remarks>
[Collection("CameraAcquisition")]
public class Usb3PushRefusalTests
{
    private const int Size = 4096;

    private static IntPtr DataOf(AravisBuffer buffer) => AravisNative.arv_buffer_get_data(buffer.Handle, out _);

    // GObject: GTypeInstance (one pointer), then guint ref_count.
    private static int RefCount(AravisBuffer buffer) => Marshal.ReadInt32(buffer.Handle, IntPtr.Size);

    private static Stream CreateGuardedStream(Camera camera, PushedBufferRecord record) => new(CreateNativeStream(camera), record);

    private static IntPtr CreateNativeStream(Camera camera)
    {
        IntPtr handle = AravisNative.arv_camera_create_stream(camera.Handle, IntPtr.Zero, IntPtr.Zero, out IntPtr error);
        Assert.Equal(IntPtr.Zero, error);
        return handle;
    }

    // --- The record alone ---

    [Fact]
    public void Record_UnknownAddress_IsAccepted()
    {
        var record = new PushedBufferRecord();
        record.Add(0x1000, 0x2000, Size);

        record.ThrowIfRefused(0x1008, 0x3000, 2 * Size, "p");
    }

    [Fact]
    public void Record_SameAddressDataAndSize_IsAccepted()
    {
        var record = new PushedBufferRecord();
        record.Add(0x1000, 0x2000, Size);

        record.ThrowIfRefused(0x1000, 0x2000, Size, "p");
    }

    [Theory]
    [InlineData(0x3000, 4096)] // other memory
    [InlineData(0x2000, 4095)] // smaller
    [InlineData(0x2000, 8192)] // larger
    [InlineData(0x2000, null)] // unknown size
    public void Record_KnownAddressWithOtherMemory_IsRefused(int data, int? size)
    {
        var record = new PushedBufferRecord();
        record.Add(0x1000, 0x2000, Size);

        Assert.Throws<InvalidOperationException>(() => record.ThrowIfRefused(0x1000, data, (ulong?)size, "p"));
    }

    // Aravis keeps the first memory it saw: a later value must not replace it.
    [Fact]
    public void Record_KeepsTheFirstValues()
    {
        var record = new PushedBufferRecord();
        record.Add(0x1000, 0x2000, Size);

        record.Add(0x1000, 0x3000, Size);

        Assert.Equal((IntPtr)0x2000, Assert.Single(record.Entries).Value.Data);
    }

    // Issue #39: the patched Aravis follows the memory of the buffer.
    [Fact]
    public void Record_ReplacementsAllowed_AcceptsOtherMemoryAndRecordsNothing()
    {
        var record = new PushedBufferRecord(replacementsAllowed: true);
        record.Add(0x1000, 0x2000, Size);

        record.ThrowIfRefused(0x1000, 0x3000, 2 * Size, "p");
        Assert.Empty(record.Entries);
        Assert.Throws<ArgumentException>(() => record.ThrowIfRefused(0x1000, 0x3000, 0, "p"));
    }

    // --- PushBuffer on a stream with a record ---

    [FakeCameraFact]
    public void PushBuffer_AcceptedBuffer_IsRecordedExactly()
    {
        var record = new PushedBufferRecord();
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var stream = CreateGuardedStream(camera, record);
        var buffer = new AravisBuffer(Size);
        IntPtr address = buffer.Handle, data = DataOf(buffer);

        stream.PushBuffer(buffer);

        var entry = Assert.Single(record.Entries);
        Assert.Equal(address, entry.Key);
        Assert.Equal((data, (ulong?)Size), entry.Value);
        Assert.Throws<ObjectDisposedException>(() => buffer.Status);
    }

    [FakeCameraTheory]
    [InlineData(16, 0)]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    public void PushBuffer_KnownAddressWithOtherMemory_IsRefusedAndLeavesTheBufferToTheCaller(int dataShift, int sizeShift)
    {
        var record = new PushedBufferRecord();
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var stream = CreateGuardedStream(camera, record);
        var buffer = new AravisBuffer(Size);
        IntPtr address = buffer.Handle;
        long released = GObjectReleaseProbe.Watch(address);
        var seeded = (DataOf(buffer) + dataShift, (ulong?)(Size + sizeShift));
        record.Add(address, seeded.Item1, seeded.Item2);

        var thrown = Assert.Throws<InvalidOperationException>(() => stream.PushBuffer(buffer));

        Assert.IsNotType<ObjectDisposedException>(thrown);
        Assert.Contains("push", thrown.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(seeded, Assert.Single(record.Entries).Value);
        _ = buffer.Status;
        Assert.Equal(1, RefCount(buffer));
        Assert.Null(stream.TryPopBuffer());
        Assert.Equal(0, GObjectReleaseProbe.ReleaseCount(released));
        buffer.Dispose();
        Assert.Equal(1, GObjectReleaseProbe.ReleaseCount(released));
    }

    [FakeCameraFact]
    public void PushBuffer_EmptyBuffer_IsRefusedNamingTheParameter()
    {
        var record = new PushedBufferRecord();
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var stream = CreateGuardedStream(camera, record);
        using var buffer = new AravisBuffer(0);

        var thrown = Assert.Throws<ArgumentException>(() => stream.PushBuffer(buffer));

        Assert.Equal("buffer", thrown.ParamName);
        Assert.Empty(record.Entries);
        _ = buffer.Status;
        Assert.Equal(1, RefCount(buffer));
    }

    [FakeCameraFact]
    public void PushBuffer_PoppedBufferPushedBack_IsAcceptedEveryTime()
    {
        var record = new PushedBufferRecord();
        using var camera = CameraTestHelpers.OpenTestCamera();
        CameraTestHelpers.ConfigureForAcquisition(camera);
        camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        using var stream = CreateGuardedStream(camera, record);
        int payload = checked((int)camera.GetPayloadSize());
        for (int i = 0; i < 3; i++)
            stream.PushBuffer(new AravisBuffer(payload));

        camera.StartAcquisition();
        try
        {
            for (int i = 0; i < 12; i++)
            {
                var buffer = stream.PopBuffer(timeoutMs: 5000);
                Assert.NotNull(buffer);
                stream.PushBuffer(buffer);
            }
        }
        finally
        {
            camera.StopAcquisition();
        }

        Assert.Equal(3, record.Entries.Count);
    }

    [FakeCameraFact]
    public void PushBuffer_OneBufferFromSeveralThreads_IsQueuedOnce()
    {
        const int threads = 8;
        using var camera = CameraTestHelpers.OpenTestCamera();
        for (int round = 0; round < 50; round++)
        {
            var record = new PushedBufferRecord();
            using var stream = CreateGuardedStream(camera, record);
            var buffer = new AravisBuffer(Size);
            using var start = new Barrier(threads);

            var outcomes = RunThreads(threads, _ =>
            {
                start.SignalAndWait();
                return Record.Exception(() => stream.PushBuffer(buffer));
            });

            Assert.Single(outcomes, e => e is null);
            Assert.All(outcomes.Where(e => e is not null), e => Assert.IsType<ObjectDisposedException>(e));
            Assert.Single(record.Entries);
        }
    }

    [FakeCameraFact]
    public void PushBuffer_DifferentBuffersFromSeveralThreads_AreAllRecordedAndQueued()
    {
        const int threads = 4, perThread = 100;
        var record = new PushedBufferRecord();
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var stream = CreateGuardedStream(camera, record);

        var outcomes = RunThreads(threads, _ => Record.Exception(() =>
        {
            for (int i = 0; i < perThread; i++)
                stream.PushBuffer(new AravisBuffer(Size));
        }));

        Assert.All(outcomes, Assert.Null);
        Assert.Equal(threads * perThread, record.Entries.Count);
        // The fake stream thread may hold one while it waits for the next frame.
        Assert.InRange(stream.GetBufferCounts().InputBuffers, threads * perThread - 1, threads * perThread);
    }

    // A push that loses to Dispose() queues nothing: a record of it would refuse a later buffer
    // at that address for nothing.
    [FakeCameraFact]
    public void PushBuffer_LosingToDispose_RecordsNothing()
    {
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var target = new Stream(CreateNativeStream(camera));
        IntPtr stream = target.Handle;
        for (int round = 0; round < 2000; round++)
        {
            var record = new PushedBufferRecord();
            var buffer = new AravisBuffer(Size);
            using var start = new Barrier(2);

            var outcomes = RunThreads(2, thread =>
            {
                start.SignalAndWait();
                if (thread == 0)
                    return Record.Exception(() => buffer.PushTo(stream, record, nameof(buffer)));
                Thread.SpinWait(round % 60);
                buffer.Dispose();
                return null;
            });

            if (outcomes[0] != null)
            {
                Assert.IsType<ObjectDisposedException>(outcomes[0]);
                Assert.Empty(record.Entries);
            }
        }
    }

    // Threads of their own: the pool would start them one by one.
    private static T[] RunThreads<T>(int count, Func<int, T> body)
    {
        var tasks = Enumerable.Range(0, count)
            .Select(i => Task.Factory.StartNew(() => body(i), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default))
            .ToArray();
        Assert.True(Task.WaitAll(tasks, TimeSpan.FromSeconds(30)), "threads did not finish");
        return tasks.Select(t => t.Result).ToArray();
    }

    // --- Which streams ---

    [NonUsb3CameraFact]
    public void CreateStream_NotUsb3_HasNoRecordAndAcceptsAnEmptyBuffer()
    {
        // Otherwise the name is unknown, and the type of the stream is not even compared.
        Assert.NotEqual(IntPtr.Zero, RegisterUsb3StreamType());
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var stream = camera.CreateStream();

        Assert.Null(stream.PushedBuffers);
        stream.PushBuffer(new AravisBuffer(0));
    }

    // The path a USB3 stream takes, on the type of the fake one: with the test below, it covers
    // the detection without a USB3 camera.
    [FakeCameraFact]
    public void Stream_OfTheGuardedType_GetsARecordAndRefusesAnEmptyBuffer()
    {
        using var camera = CameraTestHelpers.OpenTestCamera();
        using var stream = new Stream(CreateNativeStream(camera), usb3TypeName: "ArvFakeStream");
        using var buffer = new AravisBuffer(0);

        Assert.NotNull(stream.PushedBuffers);
        Assert.Throws<ArgumentException>(() => stream.PushBuffer(buffer));
    }

    // --- Patched or not (#39) ---

    [FakeCameraTheory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public void Stream_OfTheGuardedType_AllowsReplacementsOnlyWhenTheTypeSaysItIsPatched(int level, bool allowed)
    {
        using var camera = CameraTestHelpers.OpenTestCamera();
        IntPtr native = CreateNativeStream(camera); // registers the type
        IntPtr type = GLibNative.TypeFromName("ArvFakeStream");
        uint quark = g_quark_from_string(Stream.PatchLevelKey);
        g_type_set_qdata(type, quark, level);
        try
        {
            using var stream = new Stream(native, usb3TypeName: "ArvFakeStream");

            Assert.Equal(allowed, stream.PushedBuffers!.ReplacementsAllowed);
            using var empty = new AravisBuffer(0);
            Assert.Throws<ArgumentException>(() => stream.PushBuffer(empty));
        }
        finally
        {
            g_type_set_qdata(type, quark, 0);
        }
    }

    // Both markers come from the last patch of patches/aravis/. The one on the type is set by the
    // initialisation of the class, that is by the code that runs. A library that has only one of
    // them, or a name that differs from the binding's, fails here.
    [NativeFact]
    public void PatchLevel_OfTheUsb3StreamType_IsTheOneTheLibraryExports()
    {
        IntPtr library = LoadedAravis();
        int exported = NativeLibrary.TryGetExport(library, "aravissharp_patch_level", out IntPtr function)
            ? Marshal.GetDelegateForFunctionPointer<PatchLevelFn>(function)()
            : 0;
        IntPtr type = RegisterUsb3StreamType();
        IntPtr initialised = g_type_class_ref(type);
        try
        {
            Assert.Equal(exported, GLibNative.GetTypeData(type, Stream.PatchLevelKey));
        }
        finally
        {
            g_type_class_unref(initialised);
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PatchLevelFn();

    [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_type_set_qdata(IntPtr type, uint quark, nint data);

    [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr g_type_class_ref(IntPtr type);

    [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_type_class_unref(IntPtr typeClass);

    [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern uint g_quark_from_string([MarshalAs(UnmanagedType.LPUTF8Str)] string text);

    // A wrong name would turn the refusal off without a sign. Fails too on a libaravis built
    // without USB: neither the package nor the distributions the CI uses ship one.
    [NativeFact]
    public void Usb3StreamTypeName_IsTheTypeAravisRegisters()
    {
        IntPtr expected = RegisterUsb3StreamType();

        Assert.NotEqual(IntPtr.Zero, expected);
        Assert.Equal(expected, GLibNative.TypeFromName(Stream.Usb3StreamTypeName));
    }

    // The library of the binding: NativeLibrary.Load ignores its resolver, and can find another one.
    private static IntPtr LoadedAravis()
    {
        IntPtr library = AravisLibrary.ResolveDllImport(AravisNative.LibraryName, typeof(AravisNative).Assembly, null);
        Assert.NotEqual(IntPtr.Zero, library);
        return library;
    }

    private static IntPtr RegisterUsb3StreamType()
    {
        IntPtr library = LoadedAravis();
        return Marshal.GetDelegateForFunctionPointer<GetTypeFn>(NativeLibrary.GetExport(library, "arv_uv_stream_get_type"))();
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetTypeFn();

    // --- AcquireSingleFrame ---

    [Fact]
    public void SingleFrameBufferSize_PayloadOfZero_ThrowsAravisException()
    {
        Assert.Throws<AravisException>(() => Camera.SingleFrameBufferSize(0));
        Assert.Equal(1, Camera.SingleFrameBufferSize(1));
        Assert.Throws<OverflowException>(() => Camera.SingleFrameBufferSize(uint.MaxValue));
    }

    [FakeCameraFact]
    public void AcquireSingleFrame_PayloadOfZero_ThrowsAravisExceptionNamingIt()
    {
        const ulong widthRegister = 0x100; // ARV_FAKE_CAMERA_REGISTER_WIDTH, aravis/src/arvfakecamera.h
        using var camera = CameraTestHelpers.OpenTestCamera();
        IntPtr device = AravisNative.arv_camera_get_device(camera.Handle);
        Assert.True(AravisNative.arv_device_write_register(device, widthRegister, 0, out _));
        Assert.Equal(0u, camera.GetPayloadSize());

        var thrown = Assert.Throws<AravisException>(() => camera.AcquireSingleFrame());

        Assert.Contains("payload size of 0", thrown.Message, StringComparison.Ordinal);
    }

    // --- The real path ---

    /// <summary>
    /// Replaces each popped buffer after an allocation of the application, the pattern that
    /// overwrote that allocation. With the patched Aravis (#39), every push is accepted and every
    /// image arrives in its buffer. With another one, a push is refused. Which push it is depends on
    /// the allocator: without any refusal the test proves nothing, and fails saying so.
    /// </summary>
    [Usb3CameraFact]
    public unsafe void PushBuffer_BuffersReplacedOnAUsb3Camera_NeverOverwritesOtherMemory()
    {
        const int blockCount = 4;
        const byte sentinel = 0xEE, blockFill = 0xCC;
        using var camera = CameraTestHelpers.OpenTestCamera();
        CameraTestHelpers.ConfigureForAcquisition(camera);
        camera.SetAcquisitionMode(ArvAcquisitionMode.Continuous);
        int payload = checked((int)camera.GetPayloadSize());
        var blocks = new List<IntPtr>();
        AravisBuffer NewBuffer()
        {
            var created = new AravisBuffer(payload);
            new Span<byte>((void*)DataOf(created), payload).Fill(sentinel);
            return created;
        }

        try
        {
            using var stream = camera.CreateStream();
            Assert.NotNull(stream.PushedBuffers);
            bool patched = stream.PushedBuffers.ReplacementsAllowed;
            int maxFrames = patched ? 60 : 200;
            for (int i = 0; i < 4; i++)
                stream.PushBuffer(NewBuffer());

            InvalidOperationException? refusal = null;
            int frames = 0;
            camera.StartAcquisition();
            try
            {
                for (; frames < maxFrames && refusal == null; frames++)
                {
                    using (var buffer = stream.PopBuffer(timeoutMs: 5000))
                    {
                        Assert.NotNull(buffer);
                        Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                        Assert.True(new ReadOnlySpan<byte>((void*)DataOf(buffer), payload).IndexOfAnyExcept(sentinel) >= 0,
                            $"frame {frames} has the status Success, but nothing was written into its buffer");
                    }
                    if (blocks.Count < blockCount)
                    {
                        IntPtr block = Marshal.AllocHGlobal(payload);
                        new Span<byte>((void*)block, payload).Fill(blockFill);
                        blocks.Add(block);
                    }

                    var replacement = NewBuffer();
                    try
                    {
                        stream.PushBuffer(replacement);
                    }
                    catch (InvalidOperationException ex) when (ex is not ObjectDisposedException)
                    {
                        refusal = ex;
                        _ = replacement.Status;
                        replacement.Dispose();
                    }
                }
            }
            finally
            {
                camera.StopAcquisition();
            }

            Assert.All(blocks, block => Assert.True(new ReadOnlySpan<byte>((void*)block, payload).IndexOfAnyExcept(blockFill) < 0,
                "a block of the application was overwritten"));
            if (patched)
            {
                Assert.Null(refusal);
                return;
            }
            Assert.True(refusal != null,
                $"Inconclusive: the allocator never gave a known address with other memory in {frames} frames.");

            // The recovery that the refusal advises.
            stream.Dispose();
            using var next = camera.CreateStream();
            for (int i = 0; i < 4; i++)
                next.PushBuffer(NewBuffer());
            camera.StartAcquisition();
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    var buffer = next.PopBuffer(timeoutMs: 5000);
                    Assert.NotNull(buffer);
                    Assert.Equal(ArvBufferStatus.Success, buffer.Status);
                    next.PushBuffer(buffer);
                }
            }
            finally
            {
                camera.StopAcquisition();
            }
        }
        finally
        {
            blocks.ForEach(Marshal.FreeHGlobal);
        }
    }
}
