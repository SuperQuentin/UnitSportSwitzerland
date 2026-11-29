namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// <c>--switch-check</c> (#2063 phase 4): the tiles' switches (<c>RNOD</c>) against OSM's (<c>osm_rail_nodes.tsv</c>). Every OSM
/// switch inside the tiles is matched to the nearest record's toe or node within <see cref="Reach"/>; the share matched, and of
/// those the share of the same kind (<see cref="RailSwitches.KindOf"/>), the records OSM has none for, the leg roles, the
/// distances. Fails under <c>--min</c> percent matched (default 95).
/// </summary>
public static class SwitchCheck
{
    public const double Reach = 10;

    public static int Run(string chunks, List<TileId> ids, string nodesPath, double minPercent, Action<string> log)
    {
        var osm = OsmRailNodesReader.TryLoad(nodesPath);
        if (osm is null) { log($"switch check: no {nodesPath}"); return 2; }
        var records = new List<(double E, double N, double ToeE, double ToeN, RoadSwitch S, TileId Tile)>();
        var tiles = new HashSet<TileId>();
        int legsResolved = 0, legs = 0;
        foreach (var id in ids)
        {
            string path = Path.Combine(chunks, $"roads_{id.E}_{id.N}.road");
            if (!File.Exists(path)) continue;
            RoadTile tile;
            using (var fs = File.OpenRead(path)) tile = RoadCodec.Decode(fs);
            tiles.Add(id);
            foreach (var s in tile.Switches)
            {
                double e = id.MinE + s.X, n = id.MaxN - s.Z;
                records.Add((e, n, e - s.DirX * s.ToeM, n + s.DirZ * s.ToeM, s, id));
                legs += s.Legs.Length;
                legsResolved += s.Legs.Count(l => l.Segment >= 0);
            }
        }
        var inside = osm.Nodes.Where(x => x.Kind == "switch" && tiles.Contains(new TileId((int)Math.Floor(x.E / 1000), (int)Math.Floor(x.N / 1000)))).ToList();
        int matched = 0, sameKind = 0, onRow = 0;
        var distances = new List<double>();
        var used = new HashSet<int>();
        var missed = new List<(double E, double N)>();
        foreach (var x in inside)
        {
            if (x.Uuid.Length > 0) onRow++;
            int best = -1;
            double bestD = Reach;
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i].S.Kind == SwitchKind.BufferStop) continue;
                double d = Math.Min(Dist(x.E, x.N, records[i].E, records[i].N), Dist(x.E, x.N, records[i].ToeE, records[i].ToeN));
                if (d < bestD) (bestD, best) = (d, i);
            }
            if (best < 0) { if (missed.Count < 20) missed.Add((x.E, x.N)); continue; }
            matched++;
            used.Add(best);
            distances.Add(bestD);
            if (RailSwitches.KindOf(x.Value) == records[best].S.Kind) sameKind++;
        }
        distances.Sort();
        double P(double q) => distances.Count == 0 ? 0 : distances[Math.Min(distances.Count - 1, (int)(q * distances.Count))];
        double share = inside.Count == 0 ? 100 : 100.0 * matched / inside.Count;
        var byKind = records.GroupBy(r => r.S.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count():N0}");
        log(string.Create(CultureInfo.InvariantCulture,
            $"switch check (#2063): {tiles.Count} tiles, {records.Count:N0} records ({string.Join(", ", byKind)}), legs tied to a segment {legsResolved:N0} of {legs:N0}"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  OSM switches in the tiles: {inside.Count:N0} ({onRow:N0} on a TLM row); matched within {Reach} m of a node or toe: {matched:N0} ({share:F1}%), of the same kind {sameKind:N0} ({(matched == 0 ? 0 : 100.0 * sameKind / matched):F1}%); distance p50 {P(0.5):F1} m, p90 {P(0.9):F1} m"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  records with no OSM switch near: {records.Count(r => r.S.Kind != SwitchKind.BufferStop) - used.Count:N0}"));
        if (missed.Count > 0) log("  missed at " + string.Join(" ", missed.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.E:F0},{m.N:F0}"))));
        bool ok = share >= minPercent;
        log(ok ? "switch check passed" : string.Create(CultureInfo.InvariantCulture, $"switch check FAILED: {share:F1}% < {minPercent}%"));
        return ok ? 0 : 1;
    }

    private static double Dist(double ae, double an, double be, double bn) => Math.Sqrt((ae - be) * (ae - be) + (an - bn) * (an - bn));
}
