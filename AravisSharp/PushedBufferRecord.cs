using System.Collections.Concurrent;

namespace AravisSharp;

/// <summary>
/// The memory of the first buffer pushed at each native address, for one USB3 Vision stream (#38).
/// </summary>
/// <remarks>
/// The asynchronous USB3 stream of Aravis prepares its transfers for the first buffer it sees at an
/// address, and uses them again for any later buffer at that address, until the stream is
/// finalized. When the application replaced the buffer, they still point to the memory of the
/// freed one. This record mirrors that cache: entries are never replaced nor removed.
/// </remarks>
internal sealed class PushedBufferRecord
{
    private readonly ConcurrentDictionary<IntPtr, (IntPtr Data, ulong? Size)> _first = new();

    /// <summary>The recorded memory by native buffer address, for tests.</summary>
    internal IReadOnlyDictionary<IntPtr, (IntPtr Data, ulong? Size)> Entries => _first;

    /// <summary>
    /// Throws when Aravis would write a frame outside the memory of the buffer, and records nothing.
    /// </summary>
    /// <param name="buffer">The native buffer.</param>
    /// <param name="data">Its memory.</param>
    /// <param name="size">The size allocated for it, null when unknown.</param>
    /// <param name="paramName">The caller's parameter that holds the buffer.</param>
    /// <exception cref="ArgumentException">The buffer is empty: the number of transfers wraps in Aravis.</exception>
    /// <exception cref="InvalidOperationException">The address is known with other memory, or another size.</exception>
    internal void ThrowIfRefused(IntPtr buffer, IntPtr data, ulong? size, string paramName)
    {
        if (size == 0)
            throw new ArgumentException("An empty buffer cannot be pushed to a USB3 Vision stream: Aravis would abort the process.", paramName);

        if (_first.TryGetValue(buffer, out var first) && first != (data, size))
            throw new InvalidOperationException(
                "This buffer has the native address of a buffer that was pushed to this USB3 Vision stream and has been freed since: " +
                "Aravis would write the frame into the freed memory. Push the popped buffers back instead of replacing them. " +
                "This buffer was not queued and is still yours. To go on without the popped buffer, keep every refused buffer and allocate again until one is accepted, or create a new stream.");
    }

    /// <summary>Records a buffer that is about to be queued, unless its address is known.</summary>
    internal void Add(IntPtr buffer, IntPtr data, ulong? size) => _first.TryAdd(buffer, (data, size));
}
