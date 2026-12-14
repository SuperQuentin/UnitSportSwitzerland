namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// <c>--platform-check</c> (#2063 phase 5): the tiles' stations (<c>RSTN</c>) and platforms (<c>RPLT</c>).
/// <list type="bullet">
/// <item>Every station has a platform edge: one of its own platforms', or (two stops of one station, as TLM maps Lausanne-Flon twice)
/// an edge within <see cref="SharedReach"/> m. Fails under <c>--min</c> percent of stations (default 95).</item>
/// <item>Each OSM platform's edges, drawn from their track (the segment's centre line at the edge's offset, every 2 m from
/// <c>From</c> to <c>To</c>), against the platform's OSM outline: the distance to its nearest side, p50/p90, and the share of edges
/// whose median lies within <see cref="Within"/> m.</item>
/// </list>
/// </summary>
public static class PlatformCheck
{
    public const double SharedReach = 150, Within = 0.5, StepM = 2;

    public static int Run(string chunks, List<TileId> ids, double minPercent, Action<string> log, bool list = false)
    {
        var stations = new List<(RoadStation S, double E, double N)>();
        var platforms = new List<(RoadPlatform P, TileId Tile, RoadTile T)>();
        int tiles = 0;
        foreach (var id in ids)
        {
            string path = Path.Combine(chunks, $"roads_{id.E}_{id.N}.road");
            if (!File.Exists(path)) continue;
            RoadTile tile;
            using (var fs = File.OpenRead(path)) tile = RoadCodec.Decode(fs);
            tiles++;
            foreach (var s in tile.Stations) stations.Add((s, id.MinE + s.X, id.MaxN - s.Z));
            foreach (var p in tile.Platforms) platforms.Add((p, id, tile));
        }
        // each edge's line on the plane, and how far it runs from its OSM outline
        var edgeLines = new List<(double E, double N)>();
        var samples = new List<double>();
        int edges = 0, resolved = 0, osmEdges = 0, osmWithin = 0, island = 0, generated = 0, osm = 0, covered = 0;
        var offsets = new List<double>();
        foreach (var (p, id, t) in platforms)
        {
            if (p.Has(PlatformFlags.Island)) island++;
            if (p.Has(PlatformFlags.Generated)) generated++;
            if (p.Has(PlatformFlags.Osm)) osm++;
            if (p.Has(PlatformFlags.Covered)) covered++;
            var ring = Enumerable.Range(0, p.Outline.Length / 3).Select(i => (E: id.MinE + p.Outline[i * 3], N: id.MaxN - p.Outline[i * 3 + 2])).ToArray();
            foreach (var e in p.Edges)
            {
                edges++;
                if (e.Segment < 0) continue;
                resolved++;
                var seg = t.Segments[e.Segment];
                var line = Enumerable.Range(0, seg.PointCount).Select(i => (E: id.MinE + seg.Points[i * 3], N: id.MaxN - seg.Points[i * 3 + 2])).ToArray();
                var arc = new double[line.Length];
                for (int i = 1; i < line.Length; i++) arc[i] = arc[i - 1] + Math.Sqrt(Sq(line[i].E - line[i - 1].E) + Sq(line[i].N - line[i - 1].N));
                var mine = new List<double>();
                for (double s = Math.Max(0, e.From); s <= Math.Min(arc[^1], e.To) + 1e-6; s += StepM)
                {
                    var (pe, pn, de, dn) = At(line, arc, s);
                    // left of the drawing on the plane (x east, y north): the direction turned a quarter anticlockwise
                    double sign = e.Side == PlatformSide.Left ? 1 : -1;
                    double qe = pe - dn * sign * e.Offset, qn = pn + de * sign * e.Offset;
                    edgeLines.Add((qe, qn));
                    if (p.Has(PlatformFlags.Osm) && ring.Length >= 2) mine.Add(RingDistance(ring, qe, qn));
                }
                if (mine.Count == 0) continue;
                osmEdges++;
                offsets.Add(e.Offset);
                mine.Sort();
                if (mine[mine.Count / 2] <= Within) osmWithin++;
                samples.AddRange(mine);
            }
        }
        // stations: an edge of their own, or one near (shared)
        var withEdge = platforms.Where(x => x.P.Edges.Length > 0).Select(x => x.P.StationId).ToHashSet();
        int own = 0, shared = 0;
        var missing = new List<string>();
        foreach (var (s, e, n) in stations)
        {
            if (withEdge.Contains(s.StationId)) { own++; continue; }
            if (edgeLines.Any(q => Sq(q.E - e) + Sq(q.N - n) <= SharedReach * SharedReach)) { shared++; continue; }
            missing.Add(string.Create(CultureInfo.InvariantCulture, $"{s.Name} ({s.Number}) at {e:F0},{n:F0}"));
        }
        samples.Sort();
        offsets.Sort();
        double P(List<double> l, double q) => l.Count == 0 ? 0 : l[Math.Min(l.Count - 1, (int)(q * l.Count))];
        double share = stations.Count == 0 ? 100 : 100.0 * (own + shared) / stations.Count;
        log(string.Create(CultureInfo.InvariantCulture,
            $"platform check (#2063): {tiles} tiles, {stations.Count:N0} stations, {platforms.Count:N0} platforms ({osm:N0} OSM, {generated:N0} generated, {island:N0} island, {covered:N0} covered), {edges:N0} edges ({resolved:N0} tied to a segment)"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  stations with a platform edge: {own + shared:N0} of {stations.Count:N0} ({share:F1}%): {own:N0} their own, {shared:N0} a neighbour's within {SharedReach} m"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  OSM edges against their outline: {osmEdges:N0} edges, {osmWithin:N0} ({(osmEdges == 0 ? 100 : 100.0 * osmWithin / osmEdges):F1}%) with a median within {Within} m; samples p50 {P(samples, 0.5):F2} m, p90 {P(samples, 0.9):F2} m; offsets p10 {P(offsets, 0.1):F2}, median {P(offsets, 0.5):F2}, p90 {P(offsets, 0.9):F2} m"));
        foreach (var m in missing.Take(20)) log("  no platform edge: " + m);
        if (list)
            foreach (var (p, id, _) in platforms)
            {
                int n = p.Outline.Length / 3;
                double e = n == 0 ? 0 : Enumerable.Range(0, n).Average(i => id.MinE + p.Outline[i * 3]), no = n == 0 ? 0 : Enumerable.Range(0, n).Average(i => id.MaxN - p.Outline[i * 3 + 2]);
                log(string.Create(CultureInfo.InvariantCulture, $"  {p.StationName} ref {p.Ref ?? "-"} [{p.Flags}] h {p.Height:F2} at {e:F0},{no:F0}: ")
                    + string.Join("; ", p.Edges.Select(x => string.Create(CultureInfo.InvariantCulture, $"track {x.TrackId:X} #{x.Ref ?? "-"} seg {x.Segment} {x.Side} {x.From:F0}-{x.To:F0} m off {x.Offset:F2}"))));
            }
        bool ok = share >= minPercent;
        log(ok ? $"platform check passed ({share:F1}% >= {minPercent}%)" : $"platform check FAILED: {share:F1}% of stations with an edge, under {minPercent}%");
        return ok ? 0 : 1;
    }

    private static double Sq(double v) => v * v;

    private static (double E, double N, double DE, double DN) At((double E, double N)[] line, double[] arc, double s)
    {
        for (int i = 1; i < line.Length; i++)
        {
            double l = arc[i] - arc[i - 1];
            if (s > arc[i] && i < line.Length - 1) continue;
            if (l < 1e-9) continue;
            double t = Math.Clamp((s - arc[i - 1]) / l, 0, 1);
            double de = (line[i].E - line[i - 1].E) / l, dn = (line[i].N - line[i - 1].N) / l;
            return (line[i - 1].E + (line[i].E - line[i - 1].E) * t, line[i - 1].N + (line[i].N - line[i - 1].N) * t, de, dn);
        }
        return (line[0].E, line[0].N, 1, 0);
    }

    private static double RingDistance((double E, double N)[] ring, double e, double n)
    {
        double best = double.MaxValue;
        for (int i = 1; i < ring.Length; i++)
        {
            double ax = ring[i - 1].E, ay = ring[i - 1].N, dx = ring[i].E - ax, dy = ring[i].N - ay, l2 = dx * dx + dy * dy;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((e - ax) * dx + (n - ay) * dy) / l2, 0, 1);
            best = Math.Min(best, Math.Sqrt(Sq(ax + dx * t - e) + Sq(ay + dy * t - n)));
        }
        return best;
    }
}
