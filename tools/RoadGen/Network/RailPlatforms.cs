namespace UnitSport.Tools.RoadGen.Network;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// Railway stations and their platforms (#2063 phase 5, <c>docs/plans/rail-network.md</c> 4.6-4.7) on the written rail tracks.
/// <list type="bullet">
/// <item>Station: swissTLM3D's rail stop (<c>rail_stations.tsv</c>, <c>--rail-stations</c>) at its point, its height the nearest
/// track line's.</item>
/// <item>OSM platform (an outline, or a line: <c>platform</c>, <c>platform_edge</c>) within <see cref="StationReach"/> of a station:
/// its outline is sampled every metre; where it runs parallel (within 20°) to a track within <see cref="EdgeReach"/> of its centre
/// over at least <see cref="MinEdgeM"/> m (or a quarter of its length along the track), it has an edge there. The edge's
/// <c>From</c>/<c>To</c>: the outline projected onto the track; its offset: the median distance from the track centre to the
/// outline's near side. A line is a 4 m wide platform drawn away from its nearest track. Edges on both of its sides: an
/// island.</item>
/// <item>A station with no OSM platform: a generated 150 m side platform, 3.5 m wide, centred on the stop's projection, beside each
/// track within <see cref="GeneratedReach"/> that has a direction of running (else the nearest), on the side away from the track's
/// partner, 1.70 m off (metre gauge 1.35 m).</item>
/// </list>
/// Pure: tracks, stations and outlines come in on the plane.
/// </summary>
public static class RailPlatforms
{
    public const double StationReach = 250, EdgeReach = 2.5, MinEdgeM = 15, GeneratedReach = 60, GeneratedLength = 150;
    /// <summary>A station with no platform of its own whose tracks have one this near shares it (two stops of one station).</summary>
    public const double SharedReach = 150;
    public const double LineWidth = 4, GeneratedWidth = 3.5, StandardOffset = 1.70, MetreOffset = 1.35;
    /// <summary>
    /// The least edge offset written (m): OSM outlines are rough and some lie closer to the track than a train's half width
    /// (Lausanne's down to 1.16 m); such an edge is moved out to this, standard gauge and metre gauge.
    /// </summary>
    public const double StandardMinOffset = 1.60, MetreMinOffset = 1.25;
    public const float StandardHeight = 0.55f, MetreHeight = 0.35f;
    private const double Parallel = 0.94, Step = 1, OutlineStep = 5;

    /// <summary>A railway station on the plane (its id made from the LV95 source, <see cref="RoadStation.IdOf"/>).</summary>
    public sealed record Station(string Name, int Number, ulong Id, Vec2 At);

    /// <summary>An OSM platform way on the plane: its points (a closed ring repeats the first), height and ref as tagged.</summary>
    public sealed record OsmPlatform(string Kind, long Id, Vec2[] Points, string Height, string Ref, string Name, bool Covered)
    {
        public bool Closed => Points.Length >= 4 && Points[0].DistanceTo(Points[^1]) < 0.01;
    }

    /// <summary>A planned station: its record (tile-local in the lines' frame), where it stands, whether the block writes it.</summary>
    public sealed record PlannedStation(RoadStation Station, Vec2 At, bool Write);

    /// <summary>
    /// A planned platform: its record, its middle, each edge's two ends on its track (tile-local x, z in the lines' frame, for the
    /// edge's metres along the tile's own segment once cut), whether the block writes it.
    /// </summary>
    public sealed record PlannedPlatform(RoadPlatform Platform, Vec2 Middle, (float AX, float AZ, float BX, float BZ)[] Ends, bool Write)
    {
        /// <summary>Each edge's offset as measured on OSM's outline, before the least offset (<see cref="StandardMinOffset"/>).</summary>
        public double[] Measured { get; init; } = [];
    }

    public sealed class Stats
    {
        public int Stations, Osm, OsmNoTrack, OsmFar, Generated, Crowded, Island, Covered, Edges, NoPlatform, Shared, MovedOut;
        public readonly List<double> Offsets = new();

        public string Format()
        {
            var o = Offsets.Order().ToList();
            double P(double q) => o.Count == 0 ? 0 : o[Math.Min(o.Count - 1, (int)(q * o.Count))];
            return string.Create(CultureInfo.InvariantCulture,
                $"    stations and platforms (#2063): {Stations:N0} stations, {Osm + Generated:N0} platforms: {Osm:N0} from OSM ({Island:N0} island, {Covered:N0} covered), {Generated:N0} generated ({Crowded:N0} left out: a track on either side, or under 20 m of track); {Edges:N0} edges; OSM edge offset measured median {P(0.5):F2} m (p10 {P(0.1):F2}, p90 {P(0.9):F2}, {o.Count:N0} edges; {MovedOut:N0} moved out to {StandardMinOffset}/{MetreMinOffset} m); {NoPlatform:N0} stations with no platform, {Shared:N0} sharing a neighbour's (within {SharedReach} m); {OsmNoTrack:N0} OSM platforms with no track within {EdgeReach} m, {OsmFar:N0} farther than {StationReach} m from a station");
        }
    }

    /// <summary>A track's plan prepared for projections.</summary>
    private sealed class Line
    {
        public required RailSwitches.Track Track;
        public required double[] Arc;
        public double MinX, MinY, MaxX, MaxY;
        public double Length => Arc[^1];
        public bool Narrow => (Track.Flags & RoadFlags.NarrowGauge) != 0;

        public bool Near(Vec2 q, double d) => q.X >= MinX - d && q.X <= MaxX + d && q.Y >= MinY - d && q.Y <= MaxY + d;

        /// <summary>The nearest point: distance, metres along, signed lateral (+ left of the drawing), direction, inside its ends.</summary>
        public (double Dist, double Along, double Lateral, Vec2 Dir, bool Inside) Project(Vec2 q)
        {
            var p = Track.Plan;
            double best = double.MaxValue, along = 0, lateral = 0;
            var dir = new Vec2(1, 0);
            bool inside = false;
            for (int i = 1; i < p.Count; i++)
            {
                var a = p[i - 1];
                var d = p[i] - a;
                double l2 = d.LengthSquared;
                if (l2 < 1e-12) continue;
                double t = (q - a).Dot(d) / l2;
                double tc = Math.Clamp(t, 0, 1);
                var foot = a + d * tc;
                double dist = foot.DistanceTo(q);
                if (dist < best)
                {
                    best = dist;
                    double l = Math.Sqrt(l2);
                    dir = d / l;
                    along = Arc[i - 1] + tc * l;
                    lateral = dir.Cross(q - a);
                    inside = !(t < 0 && i == 1) && !(t > 1 && i == p.Count - 1);
                }
            }
            return (best, along, lateral, dir, inside);
        }

        public Vec2 At(double s) => Polyline.PointAt(Track.Plan, Arc, Math.Clamp(s, 0, Length));

        public Vec2 DirAt(double s)
        {
            var a = At(s - 0.5);
            var b = At(s + 0.5);
            return (b - a).Normalized();
        }
    }

    /// <param name="local">A plane point and its height into tile-local x, y, z of the frame the records are in.</param>
    /// <param name="inBlock">Whether a plane point lies in one of the block's tiles (its record is written there).</param>
    public static (List<PlannedStation> Stations, List<PlannedPlatform> Platforms) Plan(IReadOnlyList<RailSwitches.Track> tracks,
        IReadOnlyList<Station> stations, IReadOnlyList<OsmPlatform> osm, Func<Vec2, double, (float X, float Y, float Z)> local,
        Func<Vec2, bool> inBlock, Stats stats)
    {
        var lines = new List<Line>();
        foreach (var t in tracks)
        {
            if (t.Plan.Count < 2) continue;
            var line = new Line { Track = t, Arc = Polyline.ArcLengths(t.Plan) };
            if (line.Length < 1) continue;
            line.MinX = t.Plan.Min(q => q.X); line.MaxX = t.Plan.Max(q => q.X);
            line.MinY = t.Plan.Min(q => q.Y); line.MaxY = t.Plan.Max(q => q.Y);
            lines.Add(line);
        }
        var outStations = new List<PlannedStation>();
        var outPlatforms = new List<PlannedPlatform>();
        if (lines.Count == 0) return (outStations, outPlatforms);
        double minX = lines.Min(l => l.MinX), maxX = lines.Max(l => l.MaxX), minY = lines.Min(l => l.MinY), maxY = lines.Max(l => l.MaxY);
        bool InBox(Vec2 q, double d) => q.X >= minX - d && q.X <= maxX + d && q.Y >= minY - d && q.Y <= maxY + d;

        var near = stations.Where(s => InBox(s.At, StationReach + GeneratedReach)).ToList();
        foreach (var s in near)
        {
            var (line, proj) = Nearest(lines, s.At, double.MaxValue);
            double h = line is null ? 0 : line.Track.Height(line.At(proj.Along));
            var (x, y, z) = local(s.At, h);
            bool write = inBlock(s.At);
            outStations.Add(new PlannedStation(new RoadStation { Name = s.Name, Number = s.Number, X = x, Y = y, Z = z, StationId = s.Id }, s.At, write));
            if (write) stats.Stations++;
        }
        if (near.Count == 0) return (outStations, outPlatforms);

        // OSM's platforms: an edge on each track along them
        var served = new HashSet<ulong>();
        var areas = osm.Where(p => p.Closed && p.Kind == "platform").ToList();
        foreach (var p in osm)
        {
            if (p.Points.Length < 2) continue;
            var middle = Middle(p.Points, p.Closed);
            if (!InBox(middle, StationReach)) continue;
            bool counted = inBlock(middle);
            var station = StationOf(near, middle, p.Name);
            if (station is null) { if (counted) stats.OsmFar++; continue; }
            // a platform's edge drawn beside its outline: the outline has it
            if (p.Kind == "platform_edge" && areas.Any(a => !ReferenceEquals(a, p) && RingDistance(a.Points, middle) < 3)) continue;
            var planned = FromOsm(p, station, lines, local, inBlock);
            if (planned is null) { if (counted) stats.OsmNoTrack++; continue; }
            served.Add(station.Id);
            outPlatforms.Add(planned);
            if (!planned.Write) continue;
            stats.Osm++;
            if (planned.Platform.Has(PlatformFlags.Island)) stats.Island++;
            if (planned.Platform.Has(PlatformFlags.Covered)) stats.Covered++;
            stats.Edges += planned.Platform.Edges.Length;
            for (int k = 0; k < planned.Measured.Length; k++)
            {
                stats.Offsets.Add(planned.Measured[k]);
                if (planned.Measured[k] < planned.Platform.Edges[k].Offset - 1e-4) stats.MovedOut++;
            }
        }

        // the stretches of track a platform already stands by (plan metres), so a generated one never doubles one
        var taken = new Dictionary<ulong, List<(double From, double To)>>();
        void Take(PlannedPlatform pp)
        {
            foreach (var e in pp.Platform.Edges)
            {
                if (!taken.TryGetValue(e.TrackId, out var l)) taken[e.TrackId] = l = new();
                l.Add((e.From, e.To));
            }
        }
        foreach (var pp in outPlatforms) Take(pp);
        // a station OSM maps no platform at: a generated side platform beside its tracks
        for (int si = 0; si < near.Count; si++)
        {
            var (s, ps) = (near[si], outStations[si]);
            if (served.Contains(s.Id)) continue;
            var beside = lines.Select(l => (Line: l, P: l.Project(s.At))).Where(x => x.P.Dist <= GeneratedReach).ToList();
            var chosen = beside.Where(x => x.Line.Track.Rail is { Running: not 0 }).ToList();
            if (chosen.Count == 0 && beside.Count > 0) chosen = [beside.MinBy(x => x.P.Dist)];
            int made = 0;
            foreach (var (line, proj) in chosen)
            {
                var planned = Generate(line, proj, s, lines, local, inBlock);
                if (planned is null)
                {
                    if (ps.Write) stats.Crowded++;
                    continue;
                }
                var edge = planned.Platform.Edges[0];
                if (taken.TryGetValue(edge.TrackId, out var have) && have.Any(h => h.From < edge.To && h.To > edge.From)) continue;
                Take(planned);
                outPlatforms.Add(planned);
                made++;
                if (!planned.Write) continue;
                stats.Generated++;
                stats.Edges++;
            }
            if (made > 0 || !ps.Write) continue;
            bool shared = outPlatforms.Any(pp => pp.Platform.StationId != s.Id && pp.Middle.DistanceTo(s.At) <= SharedReach);
            if (shared) stats.Shared++;
            else stats.NoPlatform++;
        }
        return (outStations, outPlatforms);
    }

    private static (Line? Line, (double Dist, double Along, double Lateral, Vec2 Dir, bool Inside) P) Nearest(List<Line> lines, Vec2 q, double reach)
    {
        Line? best = null;
        (double Dist, double Along, double Lateral, Vec2 Dir, bool Inside) bp = default;
        double d = reach;
        foreach (var l in lines)
        {
            if (best is not null && !l.Near(q, d)) continue;
            var p = l.Project(q);
            if (p.Dist < d || best is null) (d, best, bp) = (p.Dist, l, p);
        }
        return (best, bp);
    }

    /// <summary>The station a platform belongs to: one of its name within reach, else the nearest within reach.</summary>
    private static Station? StationOf(List<Station> stations, Vec2 middle, string name)
    {
        var inReach = stations.Where(s => s.At.DistanceTo(middle) <= StationReach).ToList();
        if (inReach.Count == 0) return null;
        var named = name.Length > 0 ? inReach.Where(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)).ToList() : [];
        return (named.Count > 0 ? named : inReach).MinBy(s => s.At.DistanceTo(middle));
    }

    private static Vec2 Middle(Vec2[] pts, bool closed)
    {
        int n = closed ? pts.Length - 1 : pts.Length;
        double x = 0, y = 0;
        for (int i = 0; i < n; i++) { x += pts[i].X; y += pts[i].Y; }
        return new Vec2(x / n, y / n);
    }

    /// <summary>The mean of every ring point, the closing one too: where <c>TileCut</c> hands the record out.</summary>
    private static Vec2 RingMean(IReadOnlyList<Vec2> ring)
    {
        double x = 0, y = 0;
        foreach (var q in ring) { x += q.X; y += q.Y; }
        return new Vec2(x / ring.Count, y / ring.Count);
    }

    private static double RingDistance(Vec2[] ring, Vec2 q)
    {
        double d = double.MaxValue;
        for (int i = 1; i < ring.Length; i++) d = Math.Min(d, Polyline.PointSegmentDistance(q, ring[i - 1], ring[i]));
        return Inside(ring, q) ? 0 : d;
    }

    private static bool Inside(Vec2[] ring, Vec2 q)
    {
        bool c = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
            if ((ring[i].Y > q.Y) != (ring[j].Y > q.Y) && q.X < (ring[j].X - ring[i].X) * (q.Y - ring[i].Y) / (ring[j].Y - ring[i].Y) + ring[i].X) c = !c;
        return c;
    }

    /// <summary>Samples every <see cref="Step"/> m along the way's points, each with its piece's direction.</summary>
    private static List<(Vec2 At, Vec2 Dir)> Samples(Vec2[] pts)
    {
        var result = new List<(Vec2, Vec2)>();
        for (int i = 1; i < pts.Length; i++)
        {
            var d = pts[i] - pts[i - 1];
            double l = d.Length;
            if (l < 1e-6) continue;
            var u = d / l;
            int n = Math.Max(1, (int)Math.Ceiling(l / Step));
            for (int k = 0; k < n; k++) result.Add((pts[i - 1] + d * ((k + 0.5) / n), u));
        }
        return result;
    }

    private static float HeightOf(bool narrow, string tagged)
    {
        var s = tagged.Trim();
        bool cm = s.EndsWith("cm", StringComparison.OrdinalIgnoreCase);
        s = s.TrimEnd('m', 'c', 'M', 'C', ' ');
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
        {
            if (cm || v > 3) v /= 100;
            if (v is > 0.1 and < 1.5) return (float)v;
        }
        return narrow ? MetreHeight : StandardHeight;
    }

    private static PlannedPlatform? FromOsm(OsmPlatform p, Station station, List<Line> lines,
        Func<Vec2, double, (float X, float Y, float Z)> local, Func<Vec2, bool> inBlock)
    {
        var middle = Middle(p.Points, p.Closed);
        var samples = Samples(p.Points);
        double bx0 = p.Points.Min(q => q.X), bx1 = p.Points.Max(q => q.X), by0 = p.Points.Min(q => q.Y), by1 = p.Points.Max(q => q.Y);
        var found = new List<(Line Line, PlatformSide Side, double From, double To, double Offset, double Covered)>();
        foreach (var line in lines)
        {
            if (line.MaxX < bx0 - EdgeReach || line.MinX > bx1 + EdgeReach || line.MaxY < by0 - EdgeReach || line.MinY > by1 + EdgeReach) continue;
            // the near side's distance per metre along the track, per side
            var bins = new Dictionary<(int Side, long Bin), double>();
            foreach (var (q, d) in samples)
            {
                var pr = line.Project(q);
                if (!pr.Inside || pr.Dist > EdgeReach || Math.Abs(d.Dot(pr.Dir)) < Parallel) continue;
                var key = (pr.Lateral >= 0 ? 1 : -1, (long)Math.Floor(pr.Along / Step));
                bins[key] = Math.Min(bins.GetValueOrDefault(key, double.MaxValue), Math.Abs(pr.Lateral));
            }
            if (bins.Count == 0) continue;
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var q in p.Points)
            {
                double a = line.Project(q).Along;
                lo = Math.Min(lo, a);
                hi = Math.Max(hi, a);
            }
            lo = Math.Clamp(lo, 0, line.Length);
            hi = Math.Clamp(hi, 0, line.Length);
            foreach (int side in (ReadOnlySpan<int>)[1, -1])
            {
                var near = bins.Where(b => b.Key.Side == side).Select(b => b.Value).Order().ToList();
                double covered = near.Count * Step;
                if (covered < Math.Max(MinEdgeM, 0.25 * (hi - lo))) continue;
                // the platform lies on that side: an outline's middle too
                if (p.Closed && Math.Sign(line.Project(middle).Lateral) != side) continue;
                found.Add((line, side > 0 ? PlatformSide.Left : PlatformSide.Right, lo, hi, near[near.Count / 2], covered));
            }
        }
        if (found.Count == 0) return null;
        // a line: the platform away from its nearest track, LineWidth wide
        Vec2[] ring;
        if (!p.Closed)
        {
            var e = found.MinBy(f => f.Offset);
            found = [e];
            var away = new List<Vec2>();
            foreach (var q in p.Points)
            {
                var pr = e.Line.Project(q);
                var n = e.Side == PlatformSide.Left ? pr.Dir.Perp : -pr.Dir.Perp;
                away.Add(q + n * LineWidth);
            }
            ring = [.. p.Points, .. Enumerable.Reverse(away), p.Points[0]];
        }
        else ring = p.Points;
        // an island: edges whose platform sides face each other
        bool island = false;
        var normals = found.Select(f =>
        {
            var d = f.Line.DirAt((f.From + f.To) / 2);
            return f.Side == PlatformSide.Left ? d.Perp : -d.Perp;
        }).ToList();
        for (int i = 0; i < normals.Count && !island; i++)
            for (int j = i + 1; j < normals.Count; j++)
                if (normals[i].Dot(normals[j]) < -0.5) { island = true; break; }
        var flags = PlatformFlags.Osm | (island ? PlatformFlags.Island : 0) | (p.Covered ? PlatformFlags.Covered : 0);
        var edges = found.Select(f => new PlatformEdge(-1, f.Line.Track.TrackId, f.Side, (float)f.From, (float)f.To,
            (float)Math.Max(f.Offset, f.Line.Narrow ? MetreMinOffset : StandardMinOffset), f.Line.Track.Rail?.TrackRef)).ToArray();
        var ends = found.Select(f => Ends(f.Line, f.From, f.To, local)).ToArray();
        var record = new RoadPlatform
        {
            StationId = station.Id, StationName = station.Name, Ref = p.Ref.Length > 0 ? p.Ref : null,
            Height = HeightOf(found[0].Line.Narrow, p.Height), Flags = flags,
            Outline = Outline(ring, found.Select(f => f.Line).ToList(), local), Edges = edges,
        };
        var centre = RingMean(ring);
        return new PlannedPlatform(record, centre, ends, inBlock(centre)) { Measured = found.Select(f => f.Offset).ToArray() };
    }

    private static (float, float, float, float) Ends(Line line, double from, double to, Func<Vec2, double, (float X, float Y, float Z)> local)
    {
        var (ax, _, az) = local(line.At(from), 0);
        var (bx, _, bz) = local(line.At(to), 0);
        return (ax, az, bx, bz);
    }

    /// <summary>A ring's points tile-local, each at the height of the nearest of its tracks' lines.</summary>
    private static float[] Outline(IReadOnlyList<Vec2> ring, List<Line> tracks, Func<Vec2, double, (float X, float Y, float Z)> local)
    {
        var o = new float[ring.Count * 3];
        for (int i = 0; i < ring.Count; i++)
        {
            var (line, pr) = Nearest(tracks, ring[i], double.MaxValue);
            double h = line!.Track.Height(line.At(pr.Along));
            (o[i * 3], o[i * 3 + 1], o[i * 3 + 2]) = local(ring[i], h);
        }
        return o;
    }

    /// <summary>A generated side platform beside one track: 150 m centred on the stop, away from its partner.</summary>
    private static PlannedPlatform? Generate(Line line, (double Dist, double Along, double Lateral, Vec2 Dir, bool Inside) proj, Station s,
        List<Line> lines, Func<Vec2, double, (float X, float Y, float Z)> local, Func<Vec2, bool> inBlock)
    {
        double len = Math.Min(GeneratedLength, line.Length);
        if (len < 20) return null;
        double from = Math.Clamp(proj.Along - len / 2, 0, line.Length - len), to = from + len;
        double offset = line.Narrow ? MetreOffset : StandardOffset;
        var rail = line.Track.Rail;
        int side = rail is { } r && r.Has(RailFlags.PartnerLeft) ? -1 : rail is { } r2 && r2.Has(RailFlags.PartnerRight) ? 1 : proj.Lateral < 0 ? -1 : 1;
        // another track where the platform would stand: the other side if that one is free
        bool Blocked(int sd)
        {
            double mid = (from + to) / 2;
            var at = line.At(mid);
            var n = line.DirAt(mid).Perp * sd;
            foreach (double k in (ReadOnlySpan<double>)[offset + 0.5, offset + GeneratedWidth / 2, offset + GeneratedWidth])
            {
                var q = at + n * k;
                foreach (var other in lines)
                    if (!ReferenceEquals(other, line) && other.Near(q, 2.5) && other.Project(q).Dist < 2.0) return true;
            }
            return false;
        }
        if (Blocked(side))
        {
            if (Blocked(-side)) return null;   // tracks on both sides (a big station OSM maps no platform at): never one over a track
            side = -side;
        }
        var near = new List<Vec2>();
        var far = new List<Vec2>();
        var heights = new List<double>();
        int steps = Math.Max(1, (int)Math.Ceiling(len / OutlineStep));
        for (int k = 0; k <= steps; k++)
        {
            double a = from + len * k / steps;
            var c = line.At(a);
            var n = line.DirAt(a).Perp * side;
            near.Add(c + n * offset);
            far.Add(c + n * (offset + GeneratedWidth));
            heights.Add(line.Track.Height(c));
        }
        var ring = new List<Vec2>(near);
        ring.AddRange(Enumerable.Reverse(far));
        ring.Add(near[0]);
        var hs = new List<double>(heights);
        hs.AddRange(Enumerable.Reverse(heights));
        hs.Add(heights[0]);
        var outline = new float[ring.Count * 3];
        for (int i = 0; i < ring.Count; i++) (outline[i * 3], outline[i * 3 + 1], outline[i * 3 + 2]) = local(ring[i], hs[i]);
        var middle = RingMean(ring);
        var record = new RoadPlatform
        {
            StationId = s.Id, StationName = s.Name, Height = line.Narrow ? MetreHeight : StandardHeight, Flags = PlatformFlags.Generated,
            Outline = outline,
            Edges = [new PlatformEdge(-1, line.Track.TrackId, side > 0 ? PlatformSide.Left : PlatformSide.Right, (float)from, (float)to, (float)offset, rail?.TrackRef)],
        };
        return new PlannedPlatform(record, middle, [Ends(line, from, to, local)], inBlock(middle));
    }
}
