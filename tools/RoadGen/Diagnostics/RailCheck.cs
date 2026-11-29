namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// <c>--rail-check</c> (#2063): the tracks a region's tiles draw, against each other. Every heavy-rail segment (not tram, not
/// funicular, not embedded in a road) is drawn as its centreline, or as two tracks <see cref="RoadFormat.TrackOffset"/> either side
/// where it still carries <see cref="RoadFlags.DoubleTrack"/>. Sampled every 5 m away from the segment's ends (switches), a drawn
/// track with another one parallel within <see cref="Overlap"/> lies on top of it: no real pair of tracks is that close (TLM's are
/// 3.5-4.6 m apart), so it is a phantom. Prints km of rail, km still doubled, km generated, km with a direction of running, and
/// the overlap, against the same tiles with every source row as one track (TLM's own close tracks: station throats,
/// slow turnouts); fails when the drawing has more than <c>--max-overlap</c> percentage points more (default 0.5).
/// </summary>
public static class RailCheck
{
    public const double Overlap = 2.8, Step = 5, EndClear = 30;

    public static int Run(string chunks, List<TileId> ids, double maxPoints, Action<string> log)
    {
        double km = 0, doubled = 0, generated = 0, running = 0;
        var drawnTally = new Tally();
        var rowTally = new Tally();
        int tiles = 0, records = 0;
        var worst = new List<(double Excess, TileId Tile)>();
        foreach (var id in ids)
        {
            string path = Path.Combine(chunks, $"roads_{id.E}_{id.N}.road");
            if (!File.Exists(path)) continue;
            RoadTile tile;
            using (var fs = File.OpenRead(path)) tile = RoadCodec.Decode(fs);
            tiles++;
            var drawn = new List<(float[] X, float[] Z)>();
            var rows = new List<(float[] X, float[] Z)>();
            foreach (var seg in tile.Segments)
            {
                if (seg.Class != RoadClass.Railway || (seg.Flags & (RoadFlags.Tramway | RoadFlags.Funicular)) != 0 || seg.PointCount < 2) continue;
                if (seg.Attributes.Has(RoadAttrFlags.Embedded)) continue;
                double len = Length(seg.Points);
                km += len / 1000;
                if (seg.Rail is { } r)
                {
                    records++;
                    if (r.Has(RailFlags.Generated)) generated += len / 1000;
                    if (r.Running != 0) running += len / 1000;
                }
                var centre = Shift(seg.Points, 0);
                if (seg.Rail is not { } gen || !gen.Has(RailFlags.Generated)) rows.Add(centre);   // a source row, as one track
                float off = RoadFormat.TrackOffset(seg.Flags);
                if (off > 0)
                {
                    doubled += len / 1000;
                    drawn.Add(Shift(seg.Points, off));
                    drawn.Add(Shift(seg.Points, -off));
                }
                else drawn.Add(centre);
            }
            var (ds, dov) = drawnTally.Add(drawn, id);
            var (rs, rov) = rowTally.Add(rows, id);
            if (ds > 0 && rs > 0) worst.Add((dov / ds - rov / rs, id));
        }
        double drawnShare = drawnTally.Share, rowShare = rowTally.Share;
        log(string.Create(CultureInfo.InvariantCulture,
            $"rail check (#2063): {tiles} tiles, {km:F1} km of heavy rail, {records:N0} segments with a rail record; {doubled:F2} km still drawn doubled, {generated:F2} km generated, {running:F1} km with a direction of running"));
        log(string.Create(CultureInfo.InvariantCulture,
            $"  tracks on top of another (parallel within {Overlap} m; 5 m samples {EndClear} m clear of segment ends): as drawn {drawnTally.Over * Step / 1000:F2} km of {drawnTally.Sampled * Step / 1000:F1} km ({drawnShare:F2}%); TLM's rows as one track each {rowTally.Over * Step / 1000:F2} km of {rowTally.Sampled * Step / 1000:F1} km ({rowShare:F2}%, close tracks in the data: throats, turnouts)"));
        foreach (var (e, id) in worst.OrderByDescending(w => w.Excess).Take(5).Where(w => w.Excess > 0.001))
            log(string.Create(CultureInfo.InvariantCulture, $"    {id.E}_{id.N}: {100 * e:F1} points more drawn than in the rows"));
        // where the drawing has overlaps the rows do not: one point per 50 m run, for a look
        var shown = new List<(double E, double N)>();
        foreach (var p in drawnTally.At.Except(rowTally.At))
            if (shown.Count < 25 && shown.All(q => Math.Abs(q.E - p.E) + Math.Abs(q.N - p.N) > 50)) shown.Add(p);
        if (shown.Count > 0)
            log("    at " + string.Join(" ", shown.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.E:F0},{p.N:F0}"))));
        bool ok = drawnShare - rowShare <= maxPoints;
        log(ok ? "rail check passed: the tiles draw the tracks TLM has"
            : string.Create(CultureInfo.InvariantCulture, $"rail check FAILED: {drawnShare - rowShare:F2} points more track drawn on top of another than in TLM's rows (> {maxPoints})"));
        return ok ? 0 : 1;
    }

    private sealed class Tally
    {
        public double Sampled, Over;
        public readonly HashSet<(double E, double N)> At = new();
        public double Share => Sampled > 0 ? 100 * Over / Sampled : 0;

        public (double Sampled, double Over) Add(List<(float[] X, float[] Z)> tracks, TileId id)
        {
            double sampled = 0, over = 0;
            foreach (var t in tracks)
            {
                double total = 0;
                for (int i = 1; i < t.X.Length; i++) total += Math.Sqrt(Sq(t.X[i] - t.X[i - 1]) + Sq(t.Z[i] - t.Z[i - 1]));
                double along = 0;
                for (int i = 1; i < t.X.Length; i++)
                {
                    double dx = t.X[i] - t.X[i - 1], dz = t.Z[i] - t.Z[i - 1], l = Math.Sqrt(dx * dx + dz * dz);
                    if (l < 1e-6) continue;
                    for (double u = 0; u < l; u += Step)
                    {
                        double a = along + u;
                        if (a < EndClear || total - a < EndClear) continue;
                        double px = t.X[i - 1] + dx * u / l, pz = t.Z[i - 1] + dz * u / l;
                        sampled++;
                        foreach (var o in tracks)
                            if (!ReferenceEquals(o.X, t.X) && Near(o, px, pz, dx / l, dz / l))
                            {
                                over++;
                                At.Add((Math.Round((id.MinE + px) / 10) * 10, Math.Round((id.MaxN - pz) / 10) * 10));
                                break;
                            }
                    }
                    along += l;
                }
            }
            Sampled += sampled;
            Over += over;
            return (sampled, over);
        }
    }

    private static bool Near((float[] X, float[] Z) o, double px, double pz, double tx, double tz)
    {
        for (int i = 1; i < o.X.Length; i++)
        {
            double ax = o.X[i - 1], az = o.Z[i - 1], vx = o.X[i] - ax, vz = o.Z[i] - az, l2 = vx * vx + vz * vz;
            if (l2 < 1e-9) continue;
            if (Math.Min(Math.Abs(px - ax), Math.Abs(px - o.X[i])) > 60 + Math.Abs(vx)) continue;
            if (Math.Abs(vx * tx + vz * tz) < 0.96 * Math.Sqrt(l2)) continue;
            double u = ((px - ax) * vx + (pz - az) * vz) / l2;
            if (u <= 0 || u >= 1) continue;
            double d = Math.Sqrt(Sq(ax + u * vx - px) + Sq(az + u * vz - pz));
            if (d < Overlap) return true;
        }
        return false;
    }

    /// <summary>The segment's plan moved <paramref name="by"/> to the right of its drawing (tile-local x east, z south).</summary>
    private static (float[] X, float[] Z) Shift(float[] p, float by)
    {
        int n = p.Length / 3;
        var x = new float[n];
        var z = new float[n];
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(n - 1, i + 1);
            double fx = p[b * 3] - p[a * 3], fz = p[b * 3 + 2] - p[a * 3 + 2], l = Math.Sqrt(fx * fx + fz * fz);
            double rx = l < 1e-9 ? 0 : -fz / l, rz = l < 1e-9 ? 0 : fx / l;
            x[i] = (float)(p[i * 3] + rx * by);
            z[i] = (float)(p[i * 3 + 2] + rz * by);
        }
        return (x, z);
    }

    private static double Length(float[] p)
    {
        double s = 0;
        for (int i = 3; i < p.Length; i += 3) s += Math.Sqrt(Sq(p[i] - p[i - 3]) + Sq(p[i + 2] - p[i - 1]));
        return s;
    }

    private static double Sq(double v) => v * v;
}
