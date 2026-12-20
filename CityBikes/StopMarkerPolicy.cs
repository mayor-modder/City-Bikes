using System;

namespace Bikeshareprototype;

[Flags]
internal enum StopMarkerKind { None = 0, Loading = 1, Recovery = 2, Area = 4, Estimate = 8 }

// Only the private helper archetypes are disposable. Never infer ownership
// from a position, an old entity index, or a trip token alone.
internal static class StopMarkerPolicy
{
    internal const int BatchSize = 512;
    internal const uint AuditInterval = 16384;

    internal static bool Disposable(bool referenced, StopMarkerKind kind, bool transform,
        bool access, bool simulate, int components, bool pathRequest = false)
    {
        if (referenced) return false;
        int count = components - (simulate ? 1 : 0);
        if (pathRequest)
            return kind == StopMarkerKind.Estimate && !transform && !access && count == 4;
        if (!transform || count != (access ? 3 : 2)) return false;
        return kind == StopMarkerKind.Loading || kind == StopMarkerKind.Recovery ||
            access && (kind == StopMarkerKind.Area || kind == StopMarkerKind.Estimate);
    }
}

// The cursor is transient. A reload always snapshots the surviving handles
// from the new world, including any that moved when a chunk was compacted.
internal sealed class StopMarkerSweep<T>
{
    private T[] _markers = Array.Empty<T>();
    private int _index;
    private uint? _last;
    internal int Remaining => _markers.Length - _index;

    internal bool Due(uint frame) => Remaining == 0 &&
        (!_last.HasValue || frame - _last.Value >= StopMarkerPolicy.AuditInterval);

    internal void Reset()
    {
        _markers = Array.Empty<T>();
        _index = 0;
        _last = null;
    }

    internal void Start(uint frame, T[] markers)
    {
        _markers = markers;
        _index = 0;
        _last = frame;
    }

    internal ArraySegment<T> Take(uint frame)
    {
        int count = Math.Min(Remaining, StopMarkerPolicy.BatchSize);
        var batch = new ArraySegment<T>(_markers, _index, count);
        _index += count;
        if (Remaining == 0 && count != 0)
        {
            Reset();
            _last = frame;
        }
        return batch;
    }
}
