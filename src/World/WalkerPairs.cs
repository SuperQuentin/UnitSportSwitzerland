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

    /// <summary>
    /// (#2665) Neighbours never share a look: the look to wear given <paramref name="nearest"/>, each look's nearest wearer round the
    /// spawn point (m, <see cref="float.MaxValue"/> for none). The first look from <paramref name="want"/> on whose nearest wearer is
    /// at least <paramref name="clear"/> away; with none (more people round than looks), the one whose nearest wearer is farthest.
    /// Never <paramref name="avoid"/> (the partner's, -1 none), and only looks <paramref name="usable"/> takes (null: any). One pass
    /// over the looks, no loop that can fail; -1 only when no look is usable.
    /// </summary>
    public static int Spread(int want, float[] nearest, int count, float clear, int avoid, Func<int, bool>? usable = null)
    {
        int best = -1;
        float far = float.MinValue;
        for (int i = 0; i < count; i++)
        {
            int k = (int)((uint)(want + i) % (uint)count);
            if (k == avoid || usable != null && !usable(k)) continue;
            if (nearest[k] >= clear) return k;
            if (nearest[k] > far) { far = nearest[k]; best = k; }
        }
        return best;
    }

    /// <summary>A wearer of <paramref name="look"/> <paramref name="distance"/> m from the spawn point (#2665).</summary>
    public static void Wears(float[] nearest, int look, float distance)
    {
        if ((uint)look < (uint)nearest.Length && distance < nearest[look]) nearest[look] = distance;
    }
}
