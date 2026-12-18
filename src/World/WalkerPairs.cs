using System;

namespace UnitSport.World;

// Plain C# (linked into the unit tests).

/// <summary>
/// Which looks a walker's people take (#2331): the two people of a pair never share one. Indices into
/// <c>StreetPeople.Adult</c> / <c>Child</c>; the traffic says which looks are built (<c>StreetPeople.HasSkin</c>).
/// </summary>
public static class WalkerPairs
{
    /// <summary>The partner's look: any of the <paramref name="count"/> looks but <paramref name="first"/>,
    /// <paramref name="pick"/> in [0, count - 1).</summary>
    public static int Partner(int first, int pick, int count) =>
        count < 2 ? first : (first + 1 + (int)((uint)pick % (uint)(count - 1))) % count;

    /// <summary>
    /// A built look to stand in for one not built yet (at most one is built a frame), searched from
    /// <paramref name="start"/>, never <paramref name="avoid"/> (the partner's look, -1 none); -1 when no other is built.
    /// </summary>
    public static int StandIn(int start, int count, Func<int, bool> built, int avoid)
    {
        for (int i = 0; i < count; i++)
        {
            int k = (start + i) % count;
            if (k != avoid && built(k)) return k;
        }
        return -1;
    }
}
