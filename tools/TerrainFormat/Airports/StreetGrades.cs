namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The streets to a terminal's kerb at a height a car climbs (#2999). A survey sees no ground under a deck: the lane that runs in
/// under it follows the slope drawn there, up 4 m in 5 and down again. So where the streets that lead to a kerb on the ground have
/// such a <see cref="Cliff"/>, they are laid on the lowest line that rises no steeper than <see cref="Grade"/> from what lies round them.
/// They are only ever lowered. A street that meets a bridge up there, itself or by others, is really that high and stays, and so does
/// one that is steep but no cliff.
/// </summary>
public static class StreetGrades
{
    /// <summary>A lane is laid no steeper than the first; steeper than the second is no street, a rise a metre.</summary>
    public const double Grade = 0.12, Cliff = 0.25;
    /// <summary>How far from the kerb along the streets, metres.</summary>
    public const double Reach = 120;
    /// <summary>Beside a lane's edge the ground is as low as it this far, and then rises as a bank does, metres and a rise a metre.</summary>
    public const double Beside = 0.5, Bank = 2.0 / 3;
    /// <summary>Two ends this near and at one height are joined; a joint this far off the kerb's height is on another floor, metres.</summary>
    private const double Join = 3, Same = 1, Floor = 1.5;
    private const double Step = 1, AtKerb = 8;

    /// <param name="Line">The middle, with its height over the airport's plane at each point.</param>
    /// <param name="Other">A bridge or a tunnel.</param>
    public sealed record Street(IReadOnlyList<SitePoint> Line, IReadOnlyList<double> Up, double Half, bool Other = false);

    /// <summary>Where streets meet: they end at its edge, this far from its middle at most.</summary>
    public sealed record Meeting(SitePoint At, double Reach, double Up);

    /// <summary>The lanes that lie lower than the streets have them, one a stretch.</summary>
    public static List<SiteLane> Of(IReadOnlyList<Street> streets, IReadOnlyList<Meeting> meetings, IEnumerable<SiteKerb> kerbs)
    {
        var starts = kerbs.Where(k => k.Layer <= 0 && k.Line.Count > 1 && double.IsFinite(k.Ground)).ToList();
        var lanes = new List<SiteLane>();
        if (starts.Count == 0) return lanes;

        // a point a metre of every street, joined to the next and, at its ends, to the street it opens on
        var (at, up, of) = (new List<SitePoint>(), new List<double>(), new List<int>());
        var ends = new List<int>();
        for (int s = 0; s < streets.Count; s++)
        {
            var (line, h) = (streets[s].Line, streets[s].Up);
            ends.Add(at.Count);
            for (int i = 0; i < line.Count; i++)
            {
                int n = i == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(line[i].DistanceTo(line[i - 1]) / Step));
                for (int k = i == 0 ? 0 : 1; k <= (i == 0 ? 0 : n); k++)
                {
                    at.Add(i == 0 ? line[0] : line[i - 1] + (line[i] - line[i - 1]) * ((double)k / n));
                    up.Add(i == 0 ? h[0] : h[i - 1] + (h[i] - h[i - 1]) * k / n);
                    of.Add(s);
                }
            }
        }
        ends.Add(at.Count);
        var grid = Enumerable.Range(0, at.Count).ToLookup(i => ((int)Math.Floor(at[i].X / Join), (int)Math.Floor(at[i].Y / Join)));
        var next = new List<(int To, double Far)>[at.Count];
        for (int i = 0; i < at.Count; i++) next[i] = [];
        for (int i = 1; i < at.Count; i++) if (of[i] == of[i - 1]) Link(i, i - 1);
        for (int s = 0; s < streets.Count; s++)
            if (ends[s + 1] > ends[s])
                foreach (int e in new[] { ends[s], ends[s + 1] - 1 })
                    foreach (var near in Around(at[e], Join).Where(o => of[o] != s && Math.Abs(up[o] - up[e]) < Same).GroupBy(o => of[o])) Link(e, near.MinBy(o => at[o].DistanceTo(at[e])));

        foreach (var m in meetings)
        {
            var mouths = Enumerable.Range(0, streets.Count).Where(s => ends[s + 1] > ends[s]).SelectMany(s => new[] { ends[s], ends[s + 1] - 1 })
                .Where(e => at[e].DistanceTo(m.At) < m.Reach + 1 && Math.Abs(up[e] - m.Up) < Same).ToList();
            for (int a = 0; a < mouths.Count; a++) for (int b = 0; b < a; b++) if (of[mouths[a]] != of[mouths[b]]) Link(mouths[a], mouths[b]);
        }

        // what meets a bridge off the kerb's own height is on that floor
        double Off(int i) { var k = starts.MinBy(k => SiteGeometry.NearestOnLine(k.Line, at[i]).Distance)!; return Math.Abs(up[i] - k.Ground); }
        var other = streets.Select(s => s.Other).ToArray();
        var open = new Queue<int>(Enumerable.Range(0, streets.Count).Where(s => other[s]));
        while (open.TryDequeue(out int s))
            for (int i = ends[s]; i < ends[s + 1]; i++)
                foreach (var (o, _) in next[i])
                    if (!other[of[o]] && Off(o) > Floor) { other[of[o]] = true; open.Enqueue(of[o]); }

        // along the streets from the kerb
        double[] far = [];
        far = Spread(i => !other[of[i]] && Off(i) < Floor + Same && starts.Any(k => SiteGeometry.NearestOnLine(k.Line, at[i]).Distance < AtKerb) ? 0 : double.PositiveInfinity, 1, Reach);
        var low = Spread(i => double.IsFinite(far[i]) ? up[i] : double.PositiveInfinity, Grade, double.PositiveInfinity);

        // each piece that comes down, where there is a cliff in it
        var piece = new int[at.Count];
        for (int i = 0; i < at.Count; i++)
        {
            if (piece[i] != 0 || !Down(i)) continue;
            var (all, todo, cliff) = (new List<int>(), new Queue<int>([i]), false);
            piece[i] = 1;
            while (todo.TryDequeue(out int p))
            {
                all.Add(p);
                foreach (var (o, d) in next[p])
                {
                    cliff |= of[o] == of[p] && Math.Abs(up[o] - up[p]) > Cliff * Math.Max(d, 0.01) && double.IsFinite(far[o]);
                    if (piece[o] == 0 && Down(o)) { piece[o] = 1; todo.Enqueue(o); }
                }
            }
            if (cliff) foreach (int p in all) piece[p] = 2;
        }
        for (int i = 0; i < at.Count; i++)
        {
            if (piece[i] != 2) continue;
            int from = i;
            while (i + 1 < at.Count && of[i + 1] == of[from] && piece[i + 1] == 2) i++;
            // (and the point it starts and ends at)
            int a = from > 0 && of[from - 1] == of[from] ? from - 1 : from, b = i + 1 < at.Count && of[i + 1] == of[from] ? i + 1 : i;
            if (b == a) continue;
            var lane = new SiteLane { Half = streets[of[from]].Half };
            for (int p = a; p <= b; p++)
            {
                lane.Line.Add(new(Math.Round(at[p].X, 2), Math.Round(at[p].Y, 2)));
                lane.Was.Add(Math.Round(up[p], 2));
                lane.Up.Add(Math.Round(piece[p] == 2 ? low[p] : up[p], 2));
            }
            lanes.Add(lane);
        }
        return lanes;

        bool Down(int i) => double.IsFinite(far[i]) && low[i] < up[i] - 0.05;
        void Link(int a, int b) { double d = at[a].DistanceTo(at[b]); next[a].Add((b, d)); next[b].Add((a, d)); }
        IEnumerable<int> Around(SitePoint p, double r)
        {
            var (x, y) = ((int)Math.Floor(p.X / Join), (int)Math.Floor(p.Y / Join));
            for (int j = -1; j <= 1; j++) for (int i = -1; i <= 1; i++) foreach (int o in grid[(x + i, y + j)]) if (at[o].DistanceTo(p) < r) yield return o;
        }
        // the least over all points of theirs and so much a metre on the way from them
        double[] Spread(Func<int, double> start, double perMetre, double most)
        {
            var best = Enumerable.Range(0, at.Count).Select(start).ToArray();
            var queue = new PriorityQueue<int, double>(Enumerable.Range(0, at.Count).Where(i => double.IsFinite(best[i])).Select(i => (i, best[i])));
            while (queue.TryDequeue(out int i, out double had))
            {
                if (had > best[i]) continue;
                foreach (var (o, d) in next[i])
                {
                    double v = had + d * perMetre;
                    if (other[of[o]] || v > most || v >= best[o] || (perMetre != 1 && !double.IsFinite(far[o]))) continue;
                    best[o] = v;
                    queue.Enqueue(o, v);
                }
            }
            return best;
        }
    }

    /// <summary>The highest the ground may stand beside the lanes; infinite away from them.</summary>
    public static double Most(IEnumerable<SiteLane> lanes, SitePoint p, double own)
    {
        double most = double.PositiveInfinity;
        foreach (var l in lanes)
            if (l.Near(p) is var (far, up, _)) most = Math.Min(most, up + Bank * Math.Max(0, far - l.Half - Beside));
        return Math.Min(own, most);
    }
}

/// <summary><see cref="StreetGrades.Most"/> for many points: a lane too far off to hold a point down is not measured.</summary>
public sealed class LaneCaps(IEnumerable<SiteLane> lanes)
{
    private readonly (SiteLane Lane, double X0, double X1, double Y0, double Y1, double Low)[] _lanes =
        [.. lanes.Where(l => l.Line.Count > 1).Select(l => (l, l.Line.Min(p => p.X), l.Line.Max(p => p.X), l.Line.Min(p => p.Y), l.Line.Max(p => p.Y), l.Up.Min()))];

    public double Most(SitePoint p, double own)
    {
        double most = own;
        foreach (var (lane, x0, x1, y0, y1, low) in _lanes)
        {
            double dx = Math.Max(0, Math.Max(x0 - p.X, p.X - x1)), dy = Math.Max(0, Math.Max(y0 - p.Y, p.Y - y1));
            if (low + StreetGrades.Bank * Math.Max(0, Math.Sqrt(dx * dx + dy * dy) - lane.Half - StreetGrades.Beside) >= most) continue;
            most = StreetGrades.Most([lane], p, most);
        }
        return most;
    }
}

/// <summary>A stretch of a street to the kerb that lies lower than the region's roads have it (<see cref="StreetGrades"/>).</summary>
public sealed class SiteLane
{
    public List<SitePoint> Line { get; set; } = new();
    /// <summary>Its height at each point, and the one it had, m over the airport's plane.</summary>
    public List<double> Up { get; set; } = new();
    public List<double> Was { get; set; } = new();
    /// <summary>Half its width, m.</summary>
    public double Half { get; set; }

    /// <summary>How far a point is from its middle, and its two heights there.</summary>
    public (double Far, double Up, double Was) Near(SitePoint p)
    {
        var (best, up, was) = (double.MaxValue, 0.0, 0.0);
        for (int i = 1; i < Line.Count; i++)
        {
            var (q, t) = SiteGeometry.Project(p, Line[i - 1], Line[i]);
            if (q.DistanceTo(p) is var d && d < best) (best, up, was) = (d, Up[i - 1] + (Up[i] - Up[i - 1]) * t, Was[i - 1] + (Was[i] - Was[i - 1]) * t);
        }
        return (best, up, was);
    }
}
