using System.Collections.Concurrent;

namespace AravisSharp;

internal sealed class PushedBufferRecord
{
    private readonly ConcurrentDictionary<IntPtr, (IntPtr Data, ulong? Size)> _first = new();

    internal IReadOnlyDictionary<IntPtr, (IntPtr Data, ulong? Size)> Entries => _first;

    internal void ThrowIfRefused(IntPtr buffer, IntPtr data, ulong? size, string paramName) { }

    internal void Add(IntPtr buffer, IntPtr data, ulong? size) => _first.TryAdd(buffer, (data, size));
}
