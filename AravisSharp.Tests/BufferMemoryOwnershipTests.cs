using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AravisSharp.Native;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #34 (docs/buffer-allocation-failure-spec.md): <see cref="AravisBuffer(IntPtr)"/>
/// allocates with <c>g_try_malloc</c>, throws when the memory is refused, and gives the memory
/// to the native buffer with <c>g_free</c> as its destroy function. Aravis calls that function
/// once, when the last reference goes (arv_buffer_finalize). The tests read it at its 0.8.36
/// offset (LP64, aravis/src/arvbufferprivate.h) and put a function in its place that records
/// the pointer, then frees it with <c>g_free</c>.
/// </summary>
[Collection("CameraAcquisition")]
public class BufferMemoryOwnershipTests
{
    // GObject (24 bytes on LP64), then ArvBufferPrivate *priv.
    private const int PrivOffset = 24;
    // ArvBufferPrivate, LP64.
    private const int AllocatedSize = 0, IsPreallocated = 8, Data = 16, UserData = 24, DestroyFunction = 32;

    private const int Size = 4096;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyNotifyFn(IntPtr data);

    // size_t malloc_usable_size (void *ptr), malloc.h
    [DllImport("libc", CallingConvention = CallingConvention.Cdecl)]
    private static extern nuint malloc_usable_size(IntPtr ptr);

    private static readonly ConcurrentQueue<IntPtr> Freed = new();

    // Rooted for the life of the process: a native buffer may call it at any later time.
    private static readonly DestroyNotifyFn Recorder = data =>
    {
        Freed.Enqueue(data);
        GLibNative.g_free(data);
    };
    private static readonly IntPtr RecorderPointer = Marshal.GetFunctionPointerForDelegate(Recorder);

    // --- AC-1: a refused allocation ---

    [SixtyFourBitFact]
    public void Constructor_AllocationRefused_ThrowsAravisExceptionNamingTheSize()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        // Fails here, instead of aborting the test host below, when Aravis allocates the memory.
        using (var small = new AravisBuffer(Size))
            AssertOwnsItsMemory(small, Size);

        var thrown = Assert.Throws<AravisException>(() => new AravisBuffer(new IntPtr(long.MaxValue)));

        Assert.Contains(long.MaxValue.ToString(), thrown.Message, StringComparison.Ordinal);
    }

    // Aravis writes up to the size it was given: the allocation must be at least that large.
    [SixtyFourBitFact]
    public void Constructor_AllocatesAtLeastTheSizeGivenToAravis()
    {
        if (!NativeTestEnvironment.IsAravisAvailable || !OperatingSystem.IsLinux())
            return;
        // glibc gives a 4104-byte request exactly 4104 bytes: one byte too few would show.
        const int size = 4105;
        using var buffer = new AravisBuffer(size);

        IntPtr data = AssertOwnsItsMemory(buffer, size);

        Assert.True(malloc_usable_size(data) >= size, $"{malloc_usable_size(data)} bytes allocated, {size} declared");
    }

    // --- AC-2: freed exactly once, by g_free ---

    [SixtyFourBitFact]
    public void Memory_BufferDisposed_IsFreedOnce()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        var buffer = new AravisBuffer(Size);
        IntPtr data = RecordRelease(buffer, Size);
        Freed.Clear();

        buffer.Dispose();
        buffer.Dispose();

        Assert.Equal(1, FreedCount(data));
    }

    [SixtyFourBitFact]
    public void Memory_BufferNeverDisposed_IsFreedOnceByTheFinalizer()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        Freed.Clear();
        IntPtr data = AbandonABuffer();

        for (int i = 0; i < 20 && FreedCount(data) == 0; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        Assert.Equal(1, FreedCount(data));
    }

    [SixtyFourBitFact]
    public void Memory_BuffersOfAStream_AreFreedOnceByThePopperAndByTheStream()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        using var camera = CameraTestHelpers.OpenTestCamera();
        int payload = checked((int)camera.GetPayloadSize());
        var stream = camera.CreateStream();
        var pushed = new IntPtr[3];
        IntPtr poppedData;
        try
        {
            for (int i = 0; i < pushed.Length; i++)
            {
                var buffer = new AravisBuffer(payload);
                pushed[i] = RecordRelease(buffer, payload);
                stream.PushBuffer(buffer);
            }
            Freed.Clear();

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
            poppedData = popped.GetData().Item1;
            Assert.Contains(poppedData, pushed);
            Assert.All(pushed, data => Assert.Equal(0, FreedCount(data)));

            popped.Dispose();
            Assert.All(pushed, data => Assert.Equal(data == poppedData ? 1 : 0, FreedCount(data)));
        }
        finally
        {
            stream.Dispose();
        }

        // The stream released the buffers left in its queues.
        Assert.All(pushed, data => Assert.Equal(1, FreedCount(data)));
    }

    // --- AC-4: an empty buffer ---

    [SixtyFourBitFact]
    public void Constructor_SizeZero_GivesAnEmptyBufferOfKnownSize()
    {
        if (!NativeTestEnvironment.IsAravisAvailable)
            return;
        using var buffer = new AravisBuffer(0);

        Assert.Equal(0, Marshal.ReadInt64(Private(buffer), AllocatedSize));
        // Known: the accessors read it (0 bytes received) instead of refusing it (#28).
        Assert.Empty(buffer.CopyData());
        ForgedBuffer.SetReceivedSize(buffer, allocated: 0, receivedSize: 1);
        Assert.Throws<InvalidOperationException>(() => buffer.CopyData());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IntPtr AbandonABuffer() => RecordRelease(new AravisBuffer(Size), Size);

    /// <summary>
    /// Checks that <paramref name="buffer"/> owns its memory through <c>g_free</c>, then records
    /// its release. Returns the data pointer.
    /// </summary>
    private static IntPtr RecordRelease(AravisBuffer buffer, long size)
    {
        IntPtr data = AssertOwnsItsMemory(buffer, size);
        Marshal.WriteIntPtr(Private(buffer), DestroyFunction, RecorderPointer);
        return data;
    }

    private static IntPtr AssertOwnsItsMemory(AravisBuffer buffer, long size)
    {
        IntPtr priv = Private(buffer);
        Assert.Equal(size, Marshal.ReadInt64(priv, AllocatedSize));
        IntPtr data = Marshal.ReadIntPtr(priv, Data);
        Assert.NotEqual(IntPtr.Zero, data);
        // Preallocated: arv_buffer_finalize leaves the data to the destroy function.
        Assert.Equal(1, Marshal.ReadInt32(priv, IsPreallocated));
        Assert.Equal(data, Marshal.ReadIntPtr(priv, UserData));
        Assert.Equal(GFree(), Marshal.ReadIntPtr(priv, DestroyFunction));
        return data;
    }

    private static IntPtr Private(AravisBuffer buffer) => Marshal.ReadIntPtr(buffer.Handle, PrivOffset);

    /// <summary><c>g_free</c> of the GLib the binding loads.</summary>
    private static IntPtr GFree()
    {
        IntPtr glib = AravisLibrary.ResolveDllImport(GLibNative.GLibLibraryName, typeof(GLibNative).Assembly, null);
        Assert.NotEqual(IntPtr.Zero, glib);
        return NativeLibrary.GetExport(glib, "g_free");
    }

    private static int FreedCount(IntPtr data) => Freed.Count(freed => freed == data);
}
