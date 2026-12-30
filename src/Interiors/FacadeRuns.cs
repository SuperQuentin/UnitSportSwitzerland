using Godot;

namespace UnitSport.Interiors;

/// <summary>
/// A building's facades as whole runs (#2715), where its shop units look for their street wall. The door ranking
/// (<see cref="BuildingFootprint"/>) bins wall triangles by angle and by offset from the tile's corner and keeps each bin's longest
/// run: hundreds of metres out, a hundredth of a degree moves a wall to the next bin, so one facade came apart into pieces too
/// short for a shop, and a second stretch on the same line was lost. Here the longest cut leads, every cut within
/// <see cref="Flat"/> of its line joins it, the line follows what it holds, and each continuous stretch is a run. Engine-free.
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

    /// <summary>How many times a run's line is refitted to the wall it has gathered.</summary>
    private const int MaxFits = 4;

    /// <summary>A stretch of wall: its outward normal, its line's offset (<c>Normal.Dot(p)</c>) and its ends along (-Normal.Y, Normal.X).</summary>
    public readonly record struct Run(Vector2 Normal, float Offset, float S0, float S1)
    {
        public Vector2 Middle => Normal * Offset + new Vector2(-Normal.Y, Normal.X) * ((S0 + S1) / 2);
    }

    /// <summary>How far a register entrance may lie from the wall it is in, m.</summary>
    public const float EntranceReach = 4f;

    /// <summary>
    /// The wall a register entrance is in (#3145), the one rule for every door that stands at one: the nearest run within
    /// <see cref="EntranceReach"/> that is long enough for a door <paramref name="doorWidth"/> wide and that the entrance lies in front of
    /// or behind, up to 1 m past its ends. Gives the run's index and the door's middle along it (its <see cref="Run.S0"/> to
    /// <see cref="Run.S1"/>), moved in from a corner so the door fits; null when no wall is there. Whether the wall then takes a door
    /// (stilts, a ramp, the ground) is the caller's to ask.
    /// </summary>
    public static (int Run, float S)? WallOf(IReadOnlyList<Run> runs, Vector2 entrance, float doorWidth)
    {
        int best = -1;
        float off = EntranceReach, s = 0f;
        for (int i = 0; i < runs.Count; i++)
        {
            var r = runs[i];
            float dist = Math.Abs(entrance.Dot(r.Normal) - r.Offset), along = entrance.Dot(new Vector2(-r.Normal.Y, r.Normal.X));
            if (r.S1 - r.S0 < doorWidth + 0.8f || dist >= off || along < r.S0 - 1f || along > r.S1 + 1f) continue;
            (best, off, s) = (i, dist, along);
        }
        if (best < 0) return null;
        float margin = doorWidth / 2 + 0.35f;
        return (best, Math.Clamp(s, runs[best].S0 + margin, runs[best].S1 - margin));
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
            var lead = (a + b) / 2;
            Vector2 t = default;
            float lo = 0, hi = 0;
            int first = 0, end = 0;
            // the line refitted to the stretch it holds while that grows: a lead a hair off the facade's line would lose its far end
            for (int fit = 0; fit < MaxFits; fit++)
            {
                t = new Vector2(-n.Y, n.X);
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
                float at = t.Dot(lead), was = hi - lo;
                first = end = 0;
                for (int k = 0; k < on.Count;)
                {
                    int from = k;
                    float l = on[k].Lo, h = on[k].Hi;
                    for (k++; k < on.Count && on[k].Lo <= h + Gap; k++) h = Math.Max(h, on[k].Hi);
                    if (at < l || at > h) continue;
                    (lo, hi, first, end) = (l, h, from, k);
                    break;
                }
                if (hi - lo <= was + Gap || fit == MaxFits - 1) break;
                Fit(first, end, ref n, ref offset);
            }
            if (end == first) { used[i] = true; continue; }
            for (int q = first; q < end; q++) used[on[q].I] = true;
            float along = t.Dot(origin);
            if (hi - lo >= Least) runs.Add(new Run(n, offset + n.Dot(origin), lo + along, hi + along));
            used[i] = true;
        }
        return runs;

        // the least-squares line through a stretch's cuts, each weighed by its length
        void Fit(int from, int to, ref Vector2 normal, ref float offset)
        {
            var mean = Vector2.Zero;
            float weight = 0;
            for (int q = from; q < to; q++)
            {
                var (a, b, _) = order[on[q].I];
                float w = a.DistanceTo(b);
                mean += (a + b) / 2 * w;
                weight += w;
            }
            if (weight <= 0) return;
            mean /= weight;
            var t = new Vector2(-normal.Y, normal.X);
            float ss = 0, sn = 0;
            for (int q = from; q < to; q++)
            {
                var (a, b, _) = order[on[q].I];
                float w = a.DistanceTo(b);
                foreach (var p in new[] { a - mean, b - mean }) { float s = t.Dot(p); ss += w * s * s; sn += w * s * normal.Dot(p); }
            }
            if (ss <= 1e-6f) return;
            var turned = (t + normal * (sn / ss)).Normalized();
            normal = new Vector2(turned.Y, -turned.X);
            offset = normal.Dot(mean);
        }
    }
}
