namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// <c>--switch-check</c> (#2063 phase 4): the tiles' switches (<c>RNOD</c>) against OSM's (<c>osm_rail_nodes.tsv</c>). Every OSM
/// switch inside the tiles on a heavy-rail track they draw (within <see cref="OnTrack"/>: the metro and trams are #1057's, not this
/// phase's) is matched one to one, nearest pairs first, to a record's toe or node within <see cref="Reach"/>; the share matched, and of
/// those the share of the same kind (<see cref="RailSwitches.KindOf"/>), the records OSM has none for, the leg roles, the
/// distances. Fails under <c>--min</c> percent matched (default 85: TLM draws a crossover's two switches as one
/// node and leaves a few unsplit, so ~90% is what its topology holds; Lausanne 89.7%).
/// </summary>
public static class SwitchCheck
{
    public const double Reach = 35, OnTrack = 3;

    public static int Run(string chunks, List<TileId> ids, string nodesPath, double minPercent, Action<string> log)
    {
        var osm = OsmRailNodesReader.TryLoad(nodesPath);
        if (osm is null) { log($"switch check: no {nodesPath}"); return 2; }
        var records = new List<(double E, double N, double ToeE, double ToeN, RoadSwitch S, TileId Tile)>();
        var tiles = new HashSet<TileId>();
        int legsResolved = 0, legs = 0;
        var heavy = new List<(double E, double N)[]>();
        foreach (var id in ids)
        {
            string path = Path.Combine(chunks, $"roads_{id.E}_{id.N}.road");
            if (!File.Exists(path)) continue;
            RoadTile tile;
            using (var fs = File.OpenRead(path)) tile = RoadCodec.Decode(fs);
            tiles.Add(id);
            foreach (var seg in tile.Segments)
                if (seg.Class == RoadClass.Railway && (seg.Flags & (RoadFlags.Tramway | RoadFlags.Funicular)) == 0 && seg.PointCount >= 2)
                    heavy.Add(Enumerable.Range(0, seg.PointCount).Select(i => (id.MinE + seg.Points[i * 3], id.MaxN - seg.Points[i * 3 + 2])).ToArray());
            foreach (var s in tile.Switches)
            {
                double e = id.MinE + s.X, n = id.MaxN - s.Z;
                records.Add((e, n, e - s.DirX * s.ToeM, n + s.DirZ * s.ToeM, s, id));
                legs += s.Legs.Length;
                legsResolved += s.Legs.Count(l => l.Segment >= 0);
            }
        }
        bool OnHeavy(double e, double n) => heavy.Any(l => Enumerable.Range(1, l.Length - 1).Any(i => Seg(e, n, l[i - 1], l[i]) <= OnTrack));
        var all = osm.Nodes.Where(x => x.Kind == "switch" && tiles.Contains(new TileId((int)Math.Floor(x.E / 1000), (int)Math.Floor(x.N / 1000)))).ToList();
        var inside = all.Where(x => OnHeavy(x.E, x.N)).ToList();
        int onRow = inside.Count(x => x.Uuid.Length > 0);
        // one to one, nearest pairs first
        var pairs = new List<(double D, int Osm, int Rec)>();
        for (int o = 0; o < inside.Count; o++)
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i].S.Kind == SwitchKind.BufferStop) continue;
                double d = Math.Min(Dist(inside[o].E, inside[o].N, records[i].E, records[i].N), Dist(inside[o].E, inside[o].N, records[i].ToeE, records[i].ToeN));
                if (d <= Reach) pairs.Add((d, o, i));
            }
        pairs.Sort((a, b) => a.D.CompareTo(b.D));
        var osmUsed = new HashSet<int>();
        var used = new HashSet<int>();
        var distances = new List<double>();
        int matched = 0, sameKind = 0;
        foreach (var (d, o, i) in pairs)
        {
            if (osmUsed.Contains(o) || used.Contains(i)) continue;
            osmUsed.Add(o);
            used.Add(i);
            matched++;
            distances.Add(d);
            if (RailSwitches.KindOf(inside[o].Value) == records[i].S.Kind) sameKind++;
        }
        var missed = Enumerable.Range(0, inside.Count).Where(o => !osmUsed.Contains(o)).Take(20).Select(o => (inside[o].E, inside[o].N)).ToList();
        distances.Sort();
        double P(double q) => distances.Count == 0 ? 0 : distances[Math.Min(distances.Count - 1, (int)(q * distances.Count))];
        double share = inside.Count == 0 ? 100 : 100.0 * matched / inside.Count;
        var byKind = records.GroupBy(r => r.S.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count():N0}");
        log(string.Create(CultureInfo.InvariantCulture,
            $"switch check (#2063): {tiles.Count} tiles, {records.Count:N0} records ({string.Join(", ", byKind)}), legs tied to a segment {legsResolved:N0} of {legs:N0}"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  OSM switches in the tiles: {all.Count:N0}, {inside.Count:N0} on a heavy-rail track drawn ({onRow:N0} on a TLM row); matched within {Reach} m of a node or toe: {matched:N0} ({share:F1}%), of the same kind {sameKind:N0} ({(matched == 0 ? 0 : 100.0 * sameKind / matched):F1}%); distance p50 {P(0.5):F1} m, p90 {P(0.9):F1} m"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  records with no OSM switch near: {records.Count(r => r.S.Kind != SwitchKind.BufferStop) - used.Count:N0}"));
        if (missed.Count > 0) log("  missed at " + string.Join(" ", missed.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.E:F0},{m.N:F0}"))));
        bool ok = share >= minPercent;
        log(ok ? "switch check passed" : string.Create(CultureInfo.InvariantCulture, $"switch check FAILED: {share:F1}% < {minPercent}%"));
        return ok ? 0 : 1;
    }

    private static double Seg(double e, double n, (double E, double N) a, (double E, double N) b)
    {
        double vx = b.E - a.E, vy = b.N - a.N, l2 = vx * vx + vy * vy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((e - a.E) * vx + (n - a.N) * vy) / l2, 0, 1);
        return Dist(e, n, a.E + t * vx, a.N + t * vy);
    }

    private static double Dist(double ae, double an, double be, double bn) => Math.Sqrt((ae - be) * (ae - be) + (an - bn) * (an - bn));
}
