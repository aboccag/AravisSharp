using System.Runtime.InteropServices;
using AravisSharp.Imaging;
using AravisSharp.Native;

namespace AravisSharp;

/// <summary>
/// Represents an image buffer from a camera stream
/// </summary>
/// <remarks>
/// Members may be called from several threads; calls are not serialised. Once
/// <see cref="Dispose()"/> has returned, or the buffer has been pushed to a stream, every
/// member throws <see cref="ObjectDisposedException"/>; a call already in progress on another
/// thread completes normally, and the native buffer is released when it returns. A buffer that
/// is never disposed is released by the garbage collector.
/// </remarks>
public class Buffer : IDisposable
{
    private readonly GObjectSafeHandle _safeHandle;

    /// <summary>
    /// The GObject data key under which <see cref="Buffer(IntPtr)"/> attaches the allocated size
    /// to the native buffer, as size + 1 so that NULL (0) means unknown (#28): it travels with
    /// the buffer through a stream and dies with it.
    /// </summary>
    private const string AllocatedSizeKey = "aravissharp-allocated-size";

    /// <summary>
    /// The size the binding allocated for the native buffer, or null when it did not allocate it
    /// (unknown): the bound of every data accessor (#28). Read once, when the wrapper is created.
    /// </summary>
    private readonly ulong? _allocatedSize;

    /// <summary>The native buffer pointer, for tests. Library code takes a lease instead.</summary>
    internal IntPtr Handle
    {
        get
        {
            using var lease = AcquireHandle();
            return lease.Handle;
        }
    }

    /// <summary>
    /// Creates a new buffer with the specified size in bytes. Its memory is freed with the native
    /// buffer, once neither this wrapper nor a stream holds it.
    /// </summary>
    /// <exception cref="AravisException">
    /// The system refused the memory. Linux can also grant more memory than it has: a buffer
    /// created without an exception is no proof that the memory is there.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative.</exception>
    public Buffer(IntPtr size)
    {
        UIntPtr allocated = ToUIntPtr(size);
        _safeHandle = new GObjectSafeHandle(CreateNative(allocated));

        // Size + 1: NULL (0) is what g_object_get_data answers for a buffer the binding did not
        // allocate. ToUIntPtr caps the size at IntPtr.MaxValue, so + 1 does not wrap.
        using (var lease = AcquireHandle())
            GLibNative.g_object_set_data(lease.Handle, AllocatedSizeKey, unchecked((IntPtr)(nint)((nuint)allocated + 1)));
        _allocatedSize = allocated.ToUInt64();
    }

    /// <summary>
    /// Creates a new buffer with the specified size in bytes.
    /// </summary>
    /// <exception cref="AravisException">The system refused the memory, see <see cref="Buffer(IntPtr)"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="size"/> is negative.</exception>
    public Buffer(int size)
        : this(new IntPtr(size))
    {
    }

    /// <summary>
    /// Creates a native buffer that owns <paramref name="size"/> bytes from <c>g_try_malloc</c>
    /// and frees them with <c>g_free</c> when it is finalized. Aravis would allocate them with
    /// <c>g_malloc</c>, which aborts the process on failure (#34).
    /// </summary>
    private static IntPtr CreateNative(UIntPtr size)
    {
        IntPtr data = IntPtr.Zero;
        IntPtr free = IntPtr.Zero;
        // For 0 bytes NULL is not a failure: Aravis makes an empty buffer.
        if (size != UIntPtr.Zero)
        {
            // Resolved first: if it throws, there is nothing to free.
            free = GLibNative.FreeFunction;
            data = GLibNative.g_try_malloc(size);
            if (data == IntPtr.Zero)
                throw new AravisException($"Failed to allocate a buffer of {size} bytes.");
        }

        IntPtr buffer = IntPtr.Zero;
        try
        {
            // The data is also the user data: Aravis skips the destroy function when that is NULL.
            buffer = AravisNative.arv_buffer_new_full(size, data, data, free);
        }
        finally
        {
            // No native buffer took the memory over. An empty buffer has none, and a g_free that
            // cannot be loaded would hide the first error.
            if (buffer == IntPtr.Zero && data != IntPtr.Zero)
                GLibNative.g_free(data);
        }

        if (buffer == IntPtr.Zero)
            throw new AravisException($"Failed to create a buffer of {size} bytes.");
        return buffer;
    }

    private Buffer(GObjectSafeHandle safeHandle, ulong? allocatedSize)
    {
        _safeHandle = safeHandle;
        _allocatedSize = allocatedSize;
    }

    /// <summary>
    /// Wraps a buffer popped from a stream. Its allocated size is known when
    /// <see cref="Buffer(IntPtr)"/> allocated it, whichever wrapper did; otherwise every data
    /// accessor refuses it (#28).
    /// </summary>
    /// <param name="handle">A buffer the caller owns a reference on (<c>transfer full</c>); the wrapper takes it over.</param>
    /// <exception cref="ArgumentException"><paramref name="handle"/> is null.</exception>
    internal static Buffer FromOwnedHandle(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
            throw new ArgumentException("A null native buffer cannot be wrapped.", nameof(handle));
        var safeHandle = new GObjectSafeHandle(handle);
        nuint stored;
        using (var lease = safeHandle.Acquire(nameof(Buffer)))
            stored = unchecked((nuint)(nint)GLibNative.g_object_get_data(lease.Handle, AllocatedSizeKey));
        return new Buffer(safeHandle, stored == 0 ? null : (ulong)(stored - 1));
    }

    /// <summary>
    /// Queues this buffer on <paramref name="streamHandle"/> and closes the wrapper: the stream
    /// gets a reference of its own, and the wrapper's reference is dropped once the calls in
    /// progress on other threads have returned, whatever the stream does with the buffer
    /// meanwhile.
    /// </summary>
    /// <param name="streamHandle">A stream pointer the caller holds a lease on.</param>
    /// <param name="pushedBuffers">What was pushed to that stream, or null when it accepts any buffer.</param>
    /// <param name="paramName">The caller's parameter that holds this buffer.</param>
    /// <exception cref="ArgumentException">See <see cref="PushedBufferRecord.ThrowIfRefused"/>: this wrapper stays open.</exception>
    /// <exception cref="InvalidOperationException">See <see cref="PushedBufferRecord.ThrowIfRefused"/>: this wrapper stays open.</exception>
    /// <exception cref="ObjectDisposedException">
    /// The buffer was already disposed or pushed (only one of several concurrent pushes wins).
    /// </exception>
    internal void PushTo(IntPtr streamHandle, PushedBufferRecord? pushedBuffers, string paramName)
    {
        using var lease = AcquireHandle();
        IntPtr data = IntPtr.Zero;
        if (pushedBuffers != null)
        {
            // The size it returns is the received one, not the allocated one.
            data = AravisNative.arv_buffer_get_data(lease.Handle, out _);
            pushedBuffers.ThrowIfRefused(lease.Handle, data, _allocatedSize, paramName);
        }

        if (!_safeHandle.BeginClose())
            throw new ObjectDisposedException(nameof(Buffer));

        try
        {
            // Before the buffer is queued: from then on another thread can pop it, dispose it and
            // push a new one at its address.
            pushedBuffers?.Add(lease.Handle, data, _allocatedSize);

            // arv_stream_push_buffer takes over a reference (transfer full): give it a new
            // one, so that the wrapper's own reference is still released exactly once, below.
            GLibNative.g_object_ref(lease.Handle);
            try
            {
                AravisNative.arv_stream_push_buffer(streamHandle, lease.Handle);
            }
            catch
            {
                // Not queued (the call itself failed, a missing entry point for example):
                // the stream did not take the new reference.
                GLibNative.g_object_unref(lease.Handle);
                throw;
            }
        }
        finally
        {
            // Closed either way: the wrapper's reference goes once the leases are returned.
            _safeHandle.Dispose();
        }
    }

    /// <summary>
    /// Gets the buffer status
    /// </summary>
    public ArvBufferStatus Status
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_status(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the image width in pixels
    /// </summary>
    public int Width
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_image_width(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the image height in pixels
    /// </summary>
    public int Height
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_image_height(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the pixel format
    /// </summary>
    public uint PixelFormat
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_image_pixel_format(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the buffer timestamp in nanoseconds
    /// </summary>
    /// <remarks>
    /// It comes from the clock of the camera. The fake camera, and a GigE Vision camera that gives no
    /// tick frequency or sends another payload than images, chunks or multipart, have none: this is
    /// then <see cref="SystemTimestamp"/>, whose clock depends on the version of Aravis.
    /// </remarks>
    public ulong Timestamp
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_timestamp(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the frame ID
    /// </summary>
    public ulong FrameId
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_frame_id(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the image origin X offset within the sensor
    /// </summary>
    public int ImageX
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_image_x(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the image origin Y offset within the sensor
    /// </summary>
    public int ImageY
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_image_y(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the row padding (extra bytes at end of each row)
    /// </summary>
    public (int XPadding, int YPadding) GetImagePadding()
    {
        using var lease = AcquireHandle();
        AravisNative.arv_buffer_get_image_padding(lease.Handle, out int x, out int y);
        return (x, y);
    }

    /// <summary>
    /// Gets the payload type (Image, ChunkData, RawData, etc.)
    /// </summary>
    public ArvBufferPayloadType PayloadType
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_payload_type(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the time at which this computer started to receive the frame, in nanoseconds.
    /// </summary>
    /// <remarks>
    /// From Aravis 0.8.37 on, the bundled one included, this is a monotonic clock whose origin is
    /// not specified: use it to compare frames or to measure the time between them, never as a
    /// date. For a date, read <see cref="DateTime.UtcNow"/> when the frame arrives. An older
    /// Aravis (a system one) gives the time of day, in nanoseconds since 1 January 1970 UTC, which
    /// can go backwards when the clock is set. <see cref="AravisSharp.Native.AravisLibrary.GetNativeVersion"/>
    /// tells which Aravis is loaded.
    /// </remarks>
    public ulong SystemTimestamp
    {
        get
        {
            using var lease = AcquireHandle();
            return AravisNative.arv_buffer_get_system_timestamp(lease.Handle);
        }
    }

    /// <summary>
    /// Gets the image region
    /// </summary>
    public (int X, int Y, int Width, int Height) GetImageRegion()
    {
        using var lease = AcquireHandle();
        AravisNative.arv_buffer_get_image_region(lease.Handle, out int x, out int y, out int width, out int height);
        return (x, y, width, height);
    }

    /// <summary>
    /// Gets the raw buffer data.
    /// </summary>
    /// <returns>Pointer to buffer data and size</returns>
    /// <remarks>
    /// <para>
    /// The pointer refers to native memory owned by this Buffer, and nothing pins it once this
    /// method has returned: it is valid only while this Buffer is reachable and has been
    /// neither disposed nor pushed back to a stream, by any thread. Once the Buffer is no
    /// longer referenced, the garbage collector may release the memory even while the pointer
    /// is still in use: in <c>stream.PopBuffer()!.GetData()</c>, for example, nothing keeps the
    /// Buffer alive. Keep it in a variable (a <c>using</c> declaration) and call
    /// <see cref="GC.KeepAlive(object)"/> on it after the last read.
    /// </para>
    /// <para>
    /// Prefer <see cref="CopyData"/> or <see cref="CopyDataTo"/>, which hold the buffer for the
    /// whole copy.
    /// </para>
    /// <para>
    /// The size is the one Aravis reports as received, checked against the size this binding
    /// allocated for the buffer. A frame refused by that check can still have the status
    /// <see cref="ArvBufferStatus.Success"/>; its buffer stays valid: push it back to the stream
    /// as any other, or the stream runs out of buffers.
    /// </para>
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The buffer was disposed or pushed to a stream.</exception>
    /// <exception cref="InvalidOperationException">The received size exceeds the size the binding
    /// allocated for the buffer (Aravis does not cap it on GigE multipart), the buffer was not
    /// allocated by the binding (its allocated size is unknown), or the received size exceeds
    /// <see cref="int.MaxValue"/> bytes. The message names the received size, and the
    /// allocated one when it is known; nothing is read.</exception>
    public (IntPtr Data, int Size) GetData()
    {
        using var lease = AcquireHandle();
        var dataPtr = AravisNative.arv_buffer_get_data(lease.Handle, out UIntPtr sizePtr);
        ulong nativeSize = sizePtr.ToUInt64();
        EnsureWithinAllocation(nativeSize);
        if (nativeSize > int.MaxValue)
        {
            throw new InvalidOperationException($"Buffer data is too large for a managed span or array: {nativeSize} bytes.");
        }

        int size = (int)nativeSize;
        return (dataPtr, size);
    }

    /// <summary>
    /// Copies the buffer data to a byte array
    /// </summary>
    /// <remarks>
    /// The buffer is held for the whole copy: disposing or pushing it on another thread
    /// meanwhile cannot free the memory being read. Pushing it gives it back to the stream
    /// thread, though, which may start filling it with the next frame while the copy runs:
    /// the copy then holds a mix of two frames. Do not push a buffer that is still being read.
    /// The size copied is the received size of <see cref="GetData"/>, refused as there.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The buffer was disposed or pushed to a stream.</exception>
    /// <exception cref="InvalidOperationException">The received size exceeds the size the binding
    /// allocated for the buffer (Aravis does not cap it on GigE multipart), the buffer was not
    /// allocated by the binding (its allocated size is unknown), or the received size exceeds
    /// <see cref="int.MaxValue"/> bytes. The message names the received size, and the
    /// allocated one when it is known; nothing is read.</exception>
    public byte[] CopyData() => ReadData(static data => data.ToArray());

    /// <summary>
    /// Copies the buffer data to a provided span
    /// </summary>
    /// <remarks>Held for the whole copy, with the same limit as <see cref="CopyData"/>: do not push a buffer that is still being read.</remarks>
    /// <exception cref="ObjectDisposedException">The buffer was disposed or pushed to a stream.</exception>
    /// <exception cref="InvalidOperationException">As <see cref="GetData"/>; <paramref name="destination"/> is left untouched.</exception>
    /// <exception cref="ArgumentException"><paramref name="destination"/> is shorter than the received data.</exception>
    public unsafe void CopyDataTo(Span<byte> destination)
    {
        // The lease holds the buffer until the copy is done.
        using var lease = AcquireHandle();
        var (dataPtr, size) = GetData();

        if (dataPtr == IntPtr.Zero || size <= 0)
        {
            return;
        }

        if (destination.Length < size)
        {
            throw new ArgumentException($"Destination buffer is too small. Required: {size}, Available: {destination.Length}");
        }

        new ReadOnlySpan<byte>((void*)dataPtr, size).CopyTo(destination);
    }

    /// <summary>
    /// Gets a read-only span of the buffer data (zero-copy access).
    /// </summary>
    /// <returns>Read-only span of the buffer data</returns>
    /// <remarks>
    /// The span points into native memory that nothing pins once this method has returned,
    /// with the limits of <see cref="GetData"/>: it is valid only while this Buffer is
    /// reachable and has been neither disposed nor pushed back to a stream. In
    /// <c>stream.PopBuffer()!.GetDataSpan()</c> nothing keeps the Buffer alive, and the
    /// garbage collector may release the memory while the span is still read. Keep the Buffer
    /// in a variable (a <c>using</c> declaration) and call <see cref="GC.KeepAlive(object)"/>
    /// on it after the last read, or use <see cref="CopyData"/> / <see cref="CopyDataTo"/>.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">The buffer was disposed or pushed to a stream.</exception>
    /// <exception cref="InvalidOperationException">As <see cref="GetData"/>.</exception>
    public unsafe ReadOnlySpan<byte> GetDataSpan()
    {
        var (dataPtr, size) = GetData();

        if (dataPtr == IntPtr.Zero || size <= 0)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return new ReadOnlySpan<byte>((void*)dataPtr, size);
    }

    /// <summary>
    /// Runs <paramref name="read"/> once on a view of the image in this buffer, while holding
    /// the buffer: neither <see cref="Dispose()"/>, nor a push to a stream, nor the finalizer
    /// can free its memory before <paramref name="read"/> returns, whatever the thread.
    /// </summary>
    /// <typeparam name="TResult">What <paramref name="read"/> returns, for example a copy of the pixels
    /// converted by <see cref="PixelConversion"/>.</typeparam>
    /// <param name="read">Reads the view. It is called at most once, on the calling thread; an exception
    /// it throws propagates unchanged, and the buffer is let go either way.</param>
    /// <returns>What <paramref name="read"/> returned.</returns>
    /// <remarks>
    /// <para>
    /// The view, and every span taken from it, are valid only inside <paramref name="read"/>:
    /// <see cref="ImageView"/> is a <c>ref struct</c>, so it cannot be stored or returned.
    /// The view is part 0 of the buffer, the image that <see cref="Width"/>,
    /// <see cref="Height"/>, <see cref="PixelFormat"/> and <see cref="GetImagePadding"/>
    /// describe, all read under the same hold as the pixels. Its pixel format is an
    /// <c>ArvPixelFormat</c> value (GenICam PFNC), the constants of <c>ArvPixelFormat</c>.
    /// </para>
    /// <para>
    /// As with <see cref="CopyData"/>: pushing the buffer to a stream from another thread
    /// while <paramref name="read"/> runs does not free the memory, but gives the buffer back
    /// to the stream thread, which may start writing the next frame into it; the view then
    /// shows a mix of two frames. Do not push a buffer that is still being read.
    /// </para>
    /// <para>
    /// The view is bounded by the size Aravis reports as received, which is checked first
    /// against the size this binding allocated for the buffer, as in <see cref="GetData"/>:
    /// every byte handed out lies inside the allocation. A refused buffer stays valid: push it
    /// back to the stream as any other.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="read"/> is null (checked first).</exception>
    /// <exception cref="ObjectDisposedException">The buffer was disposed or pushed to a stream.</exception>
    /// <exception cref="InvalidOperationException">The buffer status is not <see cref="ArvBufferStatus.Success"/>; the buffer has no part;
    /// its payload type is not an image one (Image, ExtendedChunkData, Multipart, GenDCContainer) or its part 0 is not a 2D image;
    /// the received size exceeds the size the binding allocated for the buffer, or the buffer was not allocated by the binding
    /// (the message names the received size, and the allocated one when it is known; <paramref name="read"/> is not called); part 0 lies outside the data the buffer received; or its width or height is not positive, its row padding is negative, or its data, bounded by what was received, is shorter than the whole image or larger than <see cref="int.MaxValue"/> bytes.</exception>
    /// <exception cref="NotSupportedException">The pixel format does not have a whole number of bytes per pixel (0 bits, or a packed
    /// format such as Mono12Packed).</exception>
    public unsafe TResult ReadImage<TResult>(ImageViewReader<TResult> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        // One lease for the metadata, the pixels and the callback; native calls on its handle
        // only: the public properties take leases of their own, and would throw
        // ObjectDisposedException halfway through a concurrent Dispose() (K5).
        using var lease = AcquireHandle();

        var status = AravisNative.arv_buffer_get_status(lease.Handle);
        if (status != ArvBufferStatus.Success)
            throw new InvalidOperationException($"Cannot read the image of a buffer with status: {status}");

        // With no part, arv_buffer_get_image_data returns NULL with a GLib critical (K1).
        if (AravisNative.arv_buffer_get_n_parts(lease.Handle) == 0)
            throw new InvalidOperationException("The buffer has no image part.");

        // A buffer that holds no image is refused first: on it the image getters answer 0 with
        // a GLib critical (arv_buffer_part_is_image, arvbuffer.c:36).
        var payloadType = AravisNative.arv_buffer_get_payload_type(lease.Handle);
        int partDataType = IsImagePayloadType(payloadType) ? AravisNative.arv_buffer_get_part_data_type(lease.Handle, 0) : 0;
        if (NonImageReason(payloadType, partDataType) is string reason)
            throw new InvalidOperationException($"The buffer holds no image: {reason}.");

        int width = AravisNative.arv_buffer_get_image_width(lease.Handle);
        int height = AravisNative.arv_buffer_get_image_height(lease.Handle);
        uint pixelFormat = AravisNative.arv_buffer_get_image_pixel_format(lease.Handle);
        AravisNative.arv_buffer_get_image_padding(lease.Handle, out int xPadding, out _);
        // Part 0, not arv_buffer_get_data: a multipart or chunk payload does not start with the image (K1).
        IntPtr part = AravisNative.arv_buffer_get_image_data(lease.Handle, out UIntPtr partSize);
        // Aravis does not bound part 0 by the buffer (RT-1): the received data does.
        IntPtr start = AravisNative.arv_buffer_get_data(lease.Handle, out UIntPtr receivedSize);
        // Nor the received size by the allocation (#28): refused past it, before any view.
        EnsureWithinAllocation(receivedSize.ToUInt64());

        return read(ViewOfPart(part, partSize.ToUInt64(), start, receivedSize.ToUInt64(), width, height, xPadding, pixelFormat));
    }

    /// <summary><c>ARV_BUFFER_PART_DATA_TYPE_2D_IMAGE</c> (arvbuffer.h:95).</summary>
    private const int PartDataType2DImage = 0x0001;

    /// <summary>
    /// Why the buffer holds no image that <see cref="ReadImage{TResult}"/> reads, or null: the
    /// payload type is not one that <c>arv_buffer_part_is_image</c> accepts (arvbuffer.c:36),
    /// or part 0 is not a 2D image. The one rule of ReadImage and of the exports of
    /// <c>ImageHelper</c> (spec addendum B). <paramref name="partDataType"/> (part 0's
    /// <c>ArvBufferPartDataType</c>) is looked at only for an image payload type.
    /// </summary>
    private static string? NonImageReason(ArvBufferPayloadType payloadType, int partDataType)
    {
        if (!IsImagePayloadType(payloadType))
            return $"its payload type is {payloadType}";
        return partDataType == PartDataType2DImage
            ? null
            : $"its payload type is {payloadType}, and part 0 is not a 2D image: its data type is 0x{partDataType:X4} (ArvBufferPartDataType)";
    }

    private static bool IsImagePayloadType(ArvBufferPayloadType payloadType) =>
        payloadType is ArvBufferPayloadType.Image or ArvBufferPayloadType.ExtendedChunkData
                    or ArvBufferPayloadType.Multipart or ArvBufferPayloadType.GenDCContainer;

    /// <summary>
    /// For the exports of <c>ImageHelper</c>, before they read the pixel format: why the buffer
    /// holds no image, or null: it has no part, or <see cref="NonImageReason"/> refuses it.
    /// No part getter is called on a buffer with no part (each logs a GLib critical there).
    /// </summary>
    /// <exception cref="ObjectDisposedException">The buffer was disposed or pushed to a stream.</exception>
    internal string? DescribeNonImage()
    {
        using var lease = AcquireHandle();
        if (AravisNative.arv_buffer_get_n_parts(lease.Handle) == 0)
            return "it has no part";
        var payloadType = AravisNative.arv_buffer_get_payload_type(lease.Handle);
        return NonImageReason(payloadType, AravisNative.arv_buffer_get_part_data_type(lease.Handle, 0));
    }

    /// <summary>
    /// The view of part 0 that <see cref="ReadImage{TResult}"/> hands out, from what Aravis
    /// reported: the part (<paramref name="part"/>, <paramref name="partSize"/> bytes) must
    /// start inside the received data (<paramref name="dataStart"/>,
    /// <paramref name="receivedSize"/> bytes), and only the bytes of the part that lie in it
    /// are used: Aravis does not bound a part's size by the buffer (RT-1: a GigE multipart
    /// leader declares it, arvgvstream.c:504-520; USB3 GenDC gives part 0 the size of the
    /// whole transfer past a non-zero offset, arvuvstream.c:252, :328). Then
    /// <see cref="ImageView.FromPayload"/>. Separate from the native reads so that it can be
    /// tested on managed memory; the caller holds the buffer.
    /// </summary>
    /// <exception cref="InvalidOperationException">The part starts outside the received data, or what
    /// FromPayload refuses.</exception>
    /// <exception cref="NotSupportedException">The pixel format, as FromPayload.</exception>
    internal static unsafe ImageView ViewOfPart(IntPtr part, ulong partSize, IntPtr dataStart, ulong receivedSize,
        int width, int height, int xPadding, uint pixelFormat)
    {
        ulong first = (ulong)(nuint)dataStart;
        ulong at = (ulong)(nuint)part;
        if (part == IntPtr.Zero || dataStart == IntPtr.Zero || at < first || at - first > receivedSize)
            throw new InvalidOperationException(
                $"Part 0 of the buffer lies outside its data: offset {(long)(at - first)}, {receivedSize} bytes received.");

        // The caller has checked the received size against the allocation (#28): Aravis does
        // not cap it (GigE multipart counts repeated blocks, arvgvstream.c:610-622).
        ulong available = receivedSize - (at - first);
        // A whole image never exceeds int.MaxValue bytes (FromPayload checks it): a larger part
        // is read as its first int.MaxValue bytes.
        int length = (int)Math.Min(Math.Min(partSize, available), int.MaxValue);
        var payload = length == 0 ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>((void*)part, length);
        return ImageView.FromPayload(payload, width, height, xPadding, pixelFormat);
    }

    /// <summary>Reads the data of <see cref="ReadData{TResult}"/>, while the buffer is held.</summary>
    internal delegate TResult DataReader<TResult>(ReadOnlySpan<byte> data);

    /// <summary>
    /// Runs <paramref name="read"/> on the buffer data while holding the buffer, so that no
    /// Dispose(), push or finalizer can free the memory before it returns. The span must not
    /// escape <paramref name="read"/>.
    /// </summary>
    internal unsafe TResult ReadData<TResult>(DataReader<TResult> read)
    {
        using var lease = AcquireHandle();
        var (dataPtr, size) = GetData();
        var data = dataPtr == IntPtr.Zero || size <= 0
            ? ReadOnlySpan<byte>.Empty
            : new ReadOnlySpan<byte>((void*)dataPtr, size);
        return read(data);
    }

    /// <summary>
    /// The bound of every data accessor (#28): <paramref name="receivedSize"/>, the size
    /// <c>arv_buffer_get_data</c> reported under the caller's lease, must not exceed the size
    /// the binding allocated, and that size must be known. Aravis does not cap the received size
    /// by the allocation (GigE multipart, arvgvstream.c:610-622) and has no getter for it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The received size exceeds the allocation, or the
    /// allocated size is unknown.</exception>
    private void EnsureWithinAllocation(ulong receivedSize)
    {
        if (_allocatedSize is not ulong allocated)
            throw new InvalidOperationException(
                $"The buffer's allocated size is unknown (AravisSharp did not allocate it), so its received size of {receivedSize} bytes cannot be checked against it.");
        if (receivedSize > allocated)
            throw new InvalidOperationException(
                $"The buffer received {receivedSize} bytes, more than the {allocated} bytes allocated for it: Aravis miscounted the frame.");
    }

    // Not serialised: a buffer's accessors only read it. The stream thread writes into a
    // buffer once it has been pushed, which closes this wrapper first; a read already in
    // progress then sees a mix of two frames (see CopyData).
    internal GObjectLease AcquireHandle() => _safeHandle.Acquire(nameof(Buffer));

    /// <summary>
    /// Releases the native buffer. Safe to call more than once and from any thread: from the
    /// moment it is called every member throws <see cref="ObjectDisposedException"/>, and the
    /// native buffer is released once the calls already in progress have returned. Does
    /// nothing to a buffer that was pushed to a stream: the stream owns it.
    /// </summary>
    /// <remarks>
    /// Do not dispose a popped buffer to push a new one in its place while the stream is in use:
    /// push it back, see <see cref="Stream.PushBuffer"/>.
    /// </remarks>
    public void Dispose()
    {
        // No catch: g_object_unref reports nothing to catch, and an exception here (a missing
        // native library) is a real failure, not a clean-up detail to hide.
        _safeHandle.BeginClose();
        _safeHandle.Dispose();
        GC.SuppressFinalize(this);
    }

    private static UIntPtr ToUIntPtr(IntPtr size)
    {
        long value = size.ToInt64();
        if (value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Buffer size must be non-negative.");
        }

        return new UIntPtr((ulong)value);
    }
}
