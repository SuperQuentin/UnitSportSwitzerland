using System;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// What a search looks at next (#2915): the least cost first, among equal ones the least number, so that every peer takes them in the same
/// order. The two are one whole number in a heap, which is several times faster than a <c>PriorityQueue</c> of pairs. Costs are over nought.
/// </summary>
internal sealed class RampQueue
{
    private long[] _heap = new long[1024];
    private int _count;

    public void Clear() => _count = 0;

    public void Add(int cost, int what)
    {
        if (_count == _heap.Length) Array.Resize(ref _heap, _count * 2);
        long it = (long)cost << 32 | (uint)what;
        int i = _count++;
        while (i > 0 && _heap[(i - 1) >> 2] is var above && above > it) { _heap[i] = above; i = (i - 1) >> 2; }
        _heap[i] = it;
    }

    public bool Take(out int cost, out int what)
    {
        if (_count == 0) { (cost, what) = (0, 0); return false; }
        long first = _heap[0], it = _heap[--_count];
        (cost, what) = ((int)(first >> 32), (int)first);
        for (int i = 0; ;)
        {
            int least = 4 * i + 1;
            if (least >= _count) { _heap[i] = it; break; }
            for (int k = least + 1, end = Math.Min(4 * i + 5, _count); k < end; k++) if (_heap[k] < _heap[least]) least = k;
            if (_heap[least] >= it) { _heap[i] = it; break; }
            _heap[i] = _heap[least];
            i = least;
        }
        return true;
    }
}
