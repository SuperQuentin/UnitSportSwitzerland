using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// A building's facades as whole runs (#2715), where its shop units look for their street wall. The door ranking
/// (<see cref="BuildingFootprint"/>) bins wall triangles by angle and by offset from the tile's corner and keeps each bin's longest
/// run: hundreds of metres out, a hundredth of a degree moves a wall to the next bin, so one facade came apart into pieces too
/// short for a shop, and a second stretch on the same line was lost. Here the longest cut leads, every cut within
/// <see cref="Flat"/> of its line joins it, and each continuous stretch is a run. Engine-free.
/// </summary>
public static class FacadeRuns
{
    /// <summary>
    /// How far off a facade's line a piece of wall may lie and still be that facade, m: a door on the line is on the wall
    /// (<c>DoorOnWall</c> allows 0.12 m), a recess or a bay (0.3 m) is another wall.
    /// </summary>
    public const float Flat = 0.1f;

    /// <summary>The widest gap in one stretch, and the shortest stretch kept, m (the door ranking's own numbers).</summary>
    public const float Gap = 0.05f, Least = 0.9f;

    /// <summary>A stretch of wall: its outward normal, its line's offset (<c>Normal.Dot(p)</c>) and its ends along (-Normal.Y, Normal.X).</summary>
    public readonly record struct Run(Vector2 Normal, float Offset, float S0, float S1)
    {
        public Vector2 Middle => Normal * Offset + new Vector2(-Normal.Y, Normal.X) * ((S0 + S1) / 2);
    }

    /// <summary>The runs of the walls cut at door height: each cut's two ends and its triangle's outward normal, tile-local.</summary>
    public static List<Run> Of(IReadOnlyList<(Vector2 A, Vector2 B, Vector2 Normal)> cuts)
    {
        var runs = new List<Run>();
        if (cuts.Count == 0) return runs;
        // from a corner of the building, not the tile's: a line's offset keeps its millimetres
        var origin = cuts[0].A;
        var order = cuts.Select(c => (A: c.A - origin, B: c.B - origin, c.Normal)).OrderByDescending(c => c.A.DistanceSquaredTo(c.B)).ToList();
        var used = new bool[order.Count];
        var on = new List<(float Lo, float Hi, int I)>();
        for (int i = 0; i < order.Count; i++)
        {
            if (used[i]) continue;
            var (a, b, facing) = order[i];
            float length = a.DistanceTo(b);
            if (length < 0.3f) break;   // the longest first: only slivers are left, no line to lead with
            var n = new Vector2(a.Y - b.Y, b.X - a.X) / length;
            if (n.Dot(facing) < 0) n = -n;
            float offset = n.Dot((a + b) / 2);
            var t = new Vector2(-n.Y, n.X);
            on.Clear();
            for (int j = i; j < order.Count; j++)
            {
                if (used[j]) continue;
                var (c, d, m) = order[j];
                if (Math.Abs(n.Dot(c) - offset) > Flat || Math.Abs(n.Dot(d) - offset) > Flat || n.Dot(m) < 0.95f) continue;
                float u0 = t.Dot(c), u1 = t.Dot(d);
                on.Add((Math.Min(u0, u1), Math.Max(u0, u1), j));
            }
            on.Sort((x, y) => x.Lo != y.Lo ? x.Lo.CompareTo(y.Lo) : x.I.CompareTo(y.I));
            // the stretch the leading cut is in; the line's other stretches lead in their own turn
            float lead = t.Dot((a + b) / 2);
            for (int k = 0; k < on.Count;)
            {
                int first = k;
                float lo = on[k].Lo, hi = on[k].Hi;
                for (k++; k < on.Count && on[k].Lo <= hi + Gap; k++) hi = Math.Max(hi, on[k].Hi);
                if (lead < lo || lead > hi) continue;
                for (int q = first; q < k; q++) used[on[q].I] = true;
                float along = t.Dot(origin);
                if (hi - lo >= Least) runs.Add(new Run(n, offset + n.Dot(origin), lo + along, hi + along));
                break;
            }
            used[i] = true;
        }
        return runs;
    }
}
