namespace UnitSport.Tools.TerrainPreprocessor;

/// <summary>
/// One street mapped twice (#3213): two OSM ways drawn on one line for a stretch (London's Well Road, a named service road and an unnamed
/// one within 0.14 m of each other for 196 m), which would be built as two carriageways on each other. The way with a name stays, else
/// the bigger class, else the longer; the other one loses the stretch and what hangs on it joins the one that stays.
///
/// <para>
/// Two ways that only fork leave each other steadily: within <see cref="NearM"/> for 10 m at the most over all of London (a freeway and
/// its ramp), so a stretch counts from <see cref="MinRunM"/>. Pure geometry on a plane in metres; the caller says which ways may be one
/// street at all (<see cref="Way.Kind"/>).
/// </para>
/// </summary>
public static class WaysOnTop
{
    /// <summary>On one line: this near (m), all along.</summary>
    public const double NearM = 0.5;
    /// <summary>The shortest stretch that is a street mapped twice (m).</summary>
    public const double MinRunM = 20;
    /// <summary>A dropped node this near one of the staying way's takes that one's place (m), else it is put into the staying way.</summary>
    public const double SameNodeM = 0.5;
    private const double StepM = 2, CellM = 25;

    /// <summary>A way: only ways of one <paramref name="Kind"/> (layer and structure) can be one street; a bigger <paramref name="Rank"/> is a bigger road.</summary>
    public sealed record Way(long Id, string Kind, bool Named, int Rank, long[] Refs, double[] E, double[] N);

    /// <summary>A stretch found: <paramref name="Dropped"/> lay on <paramref name="Kept"/> (indices of the ways given) over <paramref name="Metres"/>.</summary>
    public sealed record Twice(int Kept, int Dropped, double Metres, double E, double N);

    /// <summary>What a way is now: its pieces left (none when all of it lay on another), each with its nodes.</summary>
    public sealed record Piece(long[] Refs, double[] E, double[] N);

    /// <param name="Pieces">The new pieces of every way that changed, by its index.</param>
    /// <param name="Moved">Nodes of a dropped stretch still used: the node they are now (themselves, put into the staying way, or one of its own) and where.</param>
    public sealed record Result(List<Twice> Found, Dictionary<int, List<Piece>> Pieces, Dictionary<long, (long Id, double E, double N)> Moved);

    /// <summary>The ways' streets mapped twice, dropped; <paramref name="used"/> says whether a node matters beside the ways given (a signal, a path's end).</summary>
    public static Result Drop(IReadOnlyList<Way> ways, Func<long, bool> used)
    {
        var refs = ways.Select(w => w.Refs.ToList()).ToArray();
        var e = ways.Select(w => w.E.ToList()).ToArray();
        var n = ways.Select(w => w.N.ToList()).ToArray();
        var pieces = new Dictionary<int, List<Piece>>();
        var moved = new Dictionary<long, (long, double, double)>();
        var found = new List<Twice>();

        // the ways beside each other, by the cells their segments cross
        var cells = new Dictionary<(string, long, long), List<int>>();
        for (int i = 0; i < ways.Count; i++)
            for (int k = 0; k + 1 < e[i].Count; k++)
                for (long x = Cell(Math.Min(e[i][k], e[i][k + 1]) - NearM); x <= Cell(Math.Max(e[i][k], e[i][k + 1]) + NearM); x++)
                    for (long y = Cell(Math.Min(n[i][k], n[i][k + 1]) - NearM); y <= Cell(Math.Max(n[i][k], n[i][k + 1]) + NearM); y++)
                    {
                        var key = (ways[i].Kind, x, y);
                        if (!cells.TryGetValue(key, out var list)) cells[key] = list = [];
                        if (list.Count == 0 || list[^1] != i) list.Add(i);
                    }
        var pairs = new HashSet<(int Kept, int Dropped)>();
        foreach (var list in cells.Values)
            for (int a = 0; a < list.Count; a++)
                for (int b = a + 1; b < list.Count; b++)
                    if (list[a] != list[b]) pairs.Add(Stays(ways[list[a]], ways[list[b]]) ? (list[a], list[b]) : (list[b], list[a]));

        var changed = new HashSet<int>();   // a way that lost a stretch stands for no other pair: its pieces are no longer the way given
        foreach (var (kept, dropped) in pairs.OrderBy(p => ways[p.Kept].Id).ThenBy(p => p.Kept).ThenBy(p => ways[p.Dropped].Id).ThenBy(p => p.Dropped))
        {
            if (changed.Contains(kept) || changed.Contains(dropped)) continue;
            var (de, dn, dr) = (e[dropped].ToList(), n[dropped].ToList(), refs[dropped].ToList());
            // the staying way's ends on a long segment of the other cut it there, so a stretch always runs from node to node
            foreach (int end in (int[])[0, e[kept].Count - 1])
                if (!dr.Contains(refs[kept][end]) && Nearest(de, dn, e[kept][end], n[kept][end]) is var at && at.D <= NearM
                    && Math.Min(Dist(de, dn, at.Seg, at.E, at.N), Dist(de, dn, at.Seg + 1, at.E, at.N)) > SameNodeM)
                {
                    de.Insert(at.Seg + 1, e[kept][end]); dn.Insert(at.Seg + 1, n[kept][end]); dr.Insert(at.Seg + 1, refs[kept][end]);
                }
            var on = new bool[de.Count - 1];
            for (int k = 0; k < on.Length; k++) on[k] = LiesOn(de, dn, k, e[kept], n[kept]);

            var left = new List<Piece>();
            int from = 0;
            bool any = false;
            for (int k = 0; k < on.Length;)
            {
                if (!on[k]) { k++; continue; }
                int to = k;
                double run = 0;
                while (to < on.Length && on[to]) { run += Dist(de, dn, to, de[to + 1], dn[to + 1]); to++; }
                if (run >= MinRunM)
                {
                    any = true;
                    if (k > from) left.Add(Cut(dr, de, dn, from, k));
                    from = to;
                    int mid = (k + to) / 2;
                    found.Add(new Twice(kept, dropped, run, de[mid], dn[mid]));
                    for (int v = k; v <= to; v++)
                    {
                        long id = dr[v];
                        if (refs[kept].Contains(id) || moved.ContainsKey(id)) continue;
                        bool end = v == k && k > 0 || v == to && to < on.Length;   // a piece left hangs on it
                        if (!end && !used(id) && !Enumerable.Range(0, ways.Count).Any(i => i != dropped && refs[i].Contains(id))) continue;
                        var at = Nearest(e[kept], n[kept], de[v], dn[v]);
                        int near = Dist(e[kept], n[kept], at.Seg, at.E, at.N) <= Dist(e[kept], n[kept], at.Seg + 1, at.E, at.N) ? at.Seg : at.Seg + 1;
                        if (Dist(e[kept], n[kept], near, at.E, at.N) <= SameNodeM)
                        {
                            moved[id] = (refs[kept][near], e[kept][near], n[kept][near]);
                            continue;
                        }
                        e[kept].Insert(at.Seg + 1, at.E); n[kept].Insert(at.Seg + 1, at.N); refs[kept].Insert(at.Seg + 1, id);
                        moved[id] = (id, at.E, at.N);
                        pieces[kept] = [Cut(refs[kept], e[kept], n[kept], 0, refs[kept].Count - 1)];
                    }
                }
                k = to;
            }
            if (!any) continue;
            if (from < on.Length) left.Add(Cut(dr, de, dn, from, on.Length));
            pieces[dropped] = left;
            changed.Add(dropped);
            refs[dropped] = left.SelectMany(p => p.Refs).ToList();   // its nodes are looked up by the next pairs
        }
        return new Result(found, pieces, moved);
    }

    private static bool Stays(Way a, Way b)
    {
        if (a.Named != b.Named) return a.Named;
        if (a.Rank != b.Rank) return a.Rank > b.Rank;
        double la = Length(a), lb = Length(b);
        return Math.Abs(la - lb) > 0.01 ? la > lb : a.Id < b.Id;
    }

    private static double Length(Way w)
    {
        double l = 0;
        for (int i = 1; i < w.E.Length; i++) l += Math.Sqrt((w.E[i] - w.E[i - 1]) * (w.E[i] - w.E[i - 1]) + (w.N[i] - w.N[i - 1]) * (w.N[i] - w.N[i - 1]));
        return l;
    }

    private static long Cell(double v) => (long)Math.Floor(v / CellM);

    private static Piece Cut(List<long> refs, List<double> e, List<double> n, int from, int to) =>
        new(refs.GetRange(from, to - from + 1).ToArray(), e.GetRange(from, to - from + 1).ToArray(), n.GetRange(from, to - from + 1).ToArray());

    private static double Dist(List<double> e, List<double> n, int i, double x, double y) => Math.Sqrt((e[i] - x) * (e[i] - x) + (n[i] - y) * (n[i] - y));

    /// <summary>All of segment <paramref name="k"/> within <see cref="NearM"/> of the other line.</summary>
    private static bool LiesOn(List<double> e, List<double> n, int k, List<double> oe, List<double> on)
    {
        double len = Dist(e, n, k, e[k + 1], n[k + 1]);
        int steps = Math.Max(1, (int)Math.Ceiling(len / StepM));
        for (int s = 0; s <= steps; s++)
        {
            double t = (double)s / steps;
            if (Nearest(oe, on, e[k] + (e[k + 1] - e[k]) * t, n[k] + (n[k + 1] - n[k]) * t).D > NearM) return false;
        }
        return true;
    }

    private static (int Seg, double E, double N, double D) Nearest(List<double> e, List<double> n, double x, double y)
    {
        var best = (Seg: 0, E: e[0], N: n[0], D: double.PositiveInfinity);
        for (int i = 0; i + 1 < e.Count; i++)
        {
            double dx = e[i + 1] - e[i], dy = n[i + 1] - n[i], l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - e[i]) * dx + (y - n[i]) * dy) / l2, 0, 1);
            double px = e[i] + dx * t, py = n[i] + dy * t, d = Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
            if (d < best.D) best = (i, px, py, d);
        }
        return best;
    }
}
