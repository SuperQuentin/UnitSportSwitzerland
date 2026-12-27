using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// Which leaves are no longer what they were when somebody read them (#3062): a region's changed, or the game laid something on them.
/// Who builds on leaves asks for a <see cref="LeafRead"/> and builds again once that is <see cref="LeafRead.Outdated"/>. Any thread.
/// </summary>
public sealed class LeafChanges
{
    private readonly ConcurrentDictionary<CubeKey, int> _at = new();
    private volatile int _count, _all;

    /// <summary>How often leaves changed: taken before the first of them is read.</summary>
    public int Count => _count;

    /// <summary>These are read anew from now on. Told after whoever keeps them let go of the old ones.</summary>
    public void Mark(IReadOnlyCollection<CubeKey> leaves)
    {
        if (leaves.Count == 0) return;
        int n = Interlocked.Increment(ref _count);
        foreach (var key in leaves) _at[key] = n;
    }

    /// <summary>Every leaf may have changed: what is under all of them did.</summary>
    public void MarkAll() => _all = Interlocked.Increment(ref _count);

    public bool Since(int count, IReadOnlyList<CubeKey> leaves)
    {
        if (_count == count) return false;
        if (_all > count) return true;
        for (int i = 0; i < leaves.Count; i++) if (_at.TryGetValue(leaves[i], out int at) && at > count) return true;
        return false;
    }
}

/// <summary>The leaves something was built on, and when they were read.</summary>
public sealed record LeafRead(LeafChanges Changes, int Count, IReadOnlyList<CubeKey> Leaves)
{
    /// <summary>One of them has changed since.</summary>
    public bool Outdated => Changes.Since(Count, Leaves);
}
