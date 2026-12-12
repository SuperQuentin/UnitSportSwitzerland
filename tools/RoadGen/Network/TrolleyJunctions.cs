namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// The trolleybus overhead through junction cores (#1107). The written street pieces stop at the cores and so do their wire pairs
/// (<see cref="CatenaryPlanner"/>); this strings a pair from each pair's end, for its direction of travel, to an onward pair's start
/// across the core with a curve, its two wires <see cref="RoadCatenary.TrolleyGap"/> apart. Which moves: where the region's
/// trolleybus lines are known (<c>transit_lines.json</c>, their OSM <c>route=trolleybus</c> relations) the moves their routes make,
/// plus straight on for an end none of them leaves (real networks string the moves their lines drive and run the wire on along
/// its street); with no lines known, every drivable move (ahead or a turn up to <see cref="MaxTurn"/> degrees, never back).
/// Where a pair goes on into two or more, or two or more come into one, a switch frog hangs in the wires; where a join crosses
/// another join or a tram's wire, a crossing piece. Pure: everything lies in the block's frame, under its rails' tile.
/// </summary>
public static class TrolleyJunctions
{
    /// <summary>Ends this close are one wire already (a piece cut mid-street); a join reaches at most this far across a core (m).</summary>
    public const double Seam = 1.0, Reach = 45;

    /// <summary>The sharpest turn a join takes (degrees): a right or left turn, not a U-turn; a turn under <see cref="Straight"/> is straight on.</summary>
    public const double MaxTurn = 115, Straight = 30;

    /// <summary>A frog hangs this far into the join from the split or before the merge (m); crossings closer than this are one.</summary>
    public const double FrogIn = 2.5, CrossingMerge = 3.0;

    /// <summary>A route passes a road end when it comes this close to its centre line there (m), heading the end's way.</summary>
    public const double RouteNear = 4.0;

    /// <summary>A pair's end direction is read over this much of its road (m): the lines are densified to centimetres.</summary>
    private const double DirOver = 3.0;

    private const int CurvePoints = 12;

    /// <summary>One pair along one road piece, in its direction of travel: where its wires' centre and its road's centre line start and end.</summary>
    private sealed class Run
    {
        public Vec2 Start, End, StartDir, EndDir, RoadStart, RoadEnd;
        public float StartY, EndY;
        public TileId Tile;
    }

    /// <summary>
    /// Strings the block's trolleybus pairs through its junction cores. <paramref name="rails"/>: every planned piece (the
    /// trolleybus ones read); <paramref name="routes"/>: the trolleybus lines' routes in driving order on the block's plane, null
    /// when the region has none; the tram wires already in <paramref name="wires"/> are crossed.
    /// </summary>
    public static void Connect(IReadOnlyList<CatenaryPlanner.Rail> rails, IReadOnlyList<Vec2[]>? routes,
        Dictionary<TileId, List<CatenarySupport>> supports, Dictionary<TileId, List<CatenaryWire>> wires, CatenaryPlanner.Stats stats)
    {
        var runs = new List<Run>();
        foreach (var rail in rails)
        {
            if (rail.Wires is null || rail.Plan.Count < 2) continue;
            var arc = Polyline.ArcLengths(rail.Plan);
            double total = arc[^1];
            if (total < 0.5) continue;
            // the ends as the wires were sampled (CatenaryPlanner: the line's point and its local direction), the direction over a few metres
            var (a0, d0, h0) = CatenaryPlanner.At(rail.Plan, arc, rail.Height, 0);
            var (a1, d1, h1) = CatenaryPlanner.At(rail.Plan, arc, rail.Height, total);
            var back = CatenaryPlanner.At(rail.Plan, arc, rail.Height, Math.Max(0, total - DirOver)).At;
            var ahead = CatenaryPlanner.At(rail.Plan, arc, rail.Height, Math.Min(total, DirOver)).At;
            Vec2 startDir = Unit(ahead - a0), endDir = Unit(a1 - back);
            foreach (var (centre, travel) in rail.TrolleyPairs())
            {
                Vec2 p0 = a0 + Right(d0) * centre, p1 = a1 + Right(d1) * centre;
                float y0 = h0 + CatenaryPlanner.TrolleyWire, y1 = h1 + CatenaryPlanner.TrolleyWire;
                runs.Add(travel > 0
                    ? new Run { Start = p0, End = p1, StartDir = startDir, EndDir = endDir, RoadStart = a0, RoadEnd = a1, StartY = y0, EndY = y1, Tile = rail.Tile }
                    : new Run { Start = p1, End = p0, StartDir = -endDir, EndDir = -startDir, RoadStart = a1, RoadEnd = a0, StartY = y1, EndY = y0, Tile = rail.Tile });
            }
        }
        if (runs.Count < 2) return;

        // an end with another run's start on it goes on there (a piece cut mid-street): it joins nothing, nothing joins into that start
        var continues = new HashSet<Run>();
        var continued = new HashSet<Run>();
        foreach (var e in runs)
            foreach (var s in runs)
                if (!ReferenceEquals(e, s) && s.Start.DistanceTo(e.End) < Seam && s.StartDir.Dot(e.EndDir) > 0.5) { continues.Add(e); continued.Add(s); }

        // every drivable move between a free end and a free start
        double cosTurn = Math.Cos(MaxTurn * Math.PI / 180), cosStraight = Math.Cos(Straight * Math.PI / 180);
        var moves = new List<(Run From, Run To)>();
        foreach (var e in runs)
        {
            if (continues.Contains(e)) continue;
            foreach (var s in runs)
            {
                if (ReferenceEquals(s, e) || continued.Contains(s)) continue;
                var gap = s.Start - e.End;
                double d = gap.Length;
                if (d < Seam || d > Reach) continue;
                // ahead across the core, arriving the way the onward pair runs, a drivable turn, and not onto the way back
                if (gap.Dot(e.EndDir) <= 0 || gap.Dot(s.StartDir) <= 0 || e.EndDir.Dot(s.StartDir) < cosTurn) continue;
                if (e.RoadEnd.DistanceTo(s.RoadStart) < Seam && e.EndDir.Dot(s.StartDir) < 0) continue;
                moves.Add((e, s));
            }
        }

        // which moves get wire: the lines' (and straight on where no line leaves), or every one when no line is known
        var joins = new List<(Run From, Run To)>();
        if (routes is { Count: > 0 })
        {
            // where each route passes each run's road ends, heading its way: a route makes a move when it passes the one's end, then the other's start
            var ends = runs.ToDictionary(r => r, _ => new List<(int Route, double At)>());
            var starts = runs.ToDictionary(r => r, _ => new List<(int Route, double At)>());
            for (int k = 0; k < routes.Count; k++)
            {
                var route = routes[k];
                if (route.Length < 2) continue;
                var arc = Polyline.ArcLengths(route);
                foreach (var r in runs)
                {
                    if (Pass(route, arc, r.RoadEnd, r.EndDir) is { } atEnd) ends[r].Add((k, atEnd));
                    if (Pass(route, arc, r.RoadStart, r.StartDir) is { } atStart) starts[r].Add((k, atStart));
                }
            }
            bool Routed(Run e, Run s) =>
                ends[e].Any(pe => starts[s].Any(ps => ps.Route == pe.Route && ps.At > pe.At && ps.At - pe.At < Reach * 2));
            foreach (var m in moves) if (Routed(m.From, m.To)) { joins.Add(m); stats.TrolleyJoinsRouted++; }
            // an end no line leaves goes straight on, its straightest move
            foreach (var group in moves.GroupBy(m => m.From))
            {
                if (joins.Any(j => ReferenceEquals(j.From, group.Key))) continue;
                var best = group.MaxBy(m => m.From.EndDir.Dot(m.To.StartDir));
                if (best.From.EndDir.Dot(best.To.StartDir) >= cosStraight) joins.Add(best);
            }
        }
        else joins.AddRange(moves);
        if (joins.Count == 0) return;

        var curves = new List<(Run From, Run To, Vec2[] Curve, float[] Heights)>();
        foreach (var (from, to) in joins)
        {
            var curve = Curve(from.End, from.EndDir, to.Start, to.StartDir);
            var heights = new float[curve.Length];
            for (int i = 0; i < curve.Length; i++) heights[i] = from.EndY + (to.StartY - from.EndY) * i / (curve.Length - 1);
            curves.Add((from, to, curve, heights));
            var tile = from.Tile;
            foreach (double side in (ReadOnlySpan<double>)[-RoadCatenary.TrolleyGap * 0.5, RoadCatenary.TrolleyGap * 0.5])
            {
                var pts = Offset(curve, side);
                var local = new float[pts.Length * 3];
                for (int i = 0; i < pts.Length; i++)
                {
                    local[i * 3] = (float)(pts[i].X - Plane.West(tile));
                    local[i * 3 + 1] = heights[i];
                    local[i * 3 + 2] = (float)(Plane.North(tile) - pts[i].Y);
                }
                Get(wires, tile).Add(new CatenaryWire { Line = CatenaryLine.Trolley, Points = local });
            }
            stats.TrolleyJoins++;
        }

        // frogs: a pair going on into two or more, or two or more coming into one
        foreach (var group in curves.GroupBy(c => c.From).Where(g => g.Count() > 1))
            Piece(CatenarySupportKind.Frog, group.Key.End + group.Key.EndDir * FrogIn, group.Key.EndDir, group.Key.EndY, group.Key.Tile, supports);
        foreach (var group in curves.GroupBy(c => c.To).Where(g => g.Count() > 1))
            Piece(CatenarySupportKind.Frog, group.Key.Start - group.Key.StartDir * FrogIn, group.Key.StartDir, group.Key.StartY, group.Key.Tile, supports);
        stats.Frogs += curves.GroupBy(c => c.From).Count(g => g.Count() > 1) + curves.GroupBy(c => c.To).Count(g => g.Count() > 1);

        // crossings: a join over another join (one that neither leaves its pair nor comes into its pair) or over a tram's wire
        var others = new List<(Vec2[] Line, Run? From, Run? To)>();
        foreach (var c in curves) others.Add((c.Curve, c.From, c.To));
        foreach (var (tile, list) in wires)
            foreach (var w in list)
            {
                if (w.Line != CatenaryLine.Tram || w.Points.Length < 6) continue;
                var pts = new Vec2[w.Points.Length / 3];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vec2(Plane.West(tile) + w.Points[i * 3], Plane.North(tile) - w.Points[i * 3 + 2]);
                others.Add((pts, null, null));
            }
        var boxes = others.Select(o => Box.Of(o.Line)).ToArray();
        var crossed = new List<Vec2>();
        for (int ci = 0; ci < curves.Count; ci++)
        {
            var c = curves[ci];
            var box = boxes[ci];
            for (int oi = 0; oi < others.Count; oi++)
            {
                if (oi == ci || !box.Meets(boxes[oi])) continue;
                var o = others[oi];
                // joins out of one pair or into one pair part at the frog, not a crossing
                if (o.From is not null && (ReferenceEquals(o.From, c.From) || ReferenceEquals(o.To, c.To))) continue;
                if (Cross(c.Curve, o.Line) is not { } at || crossed.Any(x => x.DistanceTo(at) < CrossingMerge)) continue;
                crossed.Add(at);
                Piece(CatenarySupportKind.Crossing, at, Unit(c.Curve[^1] - c.Curve[0]), c.Heights[c.Heights.Length / 2], c.From.Tile, supports);
                stats.Crossings++;
            }
        }
    }

    /// <summary>
    /// Where along <paramref name="route"/> (m) it passes <paramref name="at"/> within <see cref="RouteNear"/> heading along
    /// <paramref name="dir"/>; null if it does not.
    /// </summary>
    private static double? Pass(Vec2[] route, double[] arc, Vec2 at, Vec2 dir)
    {
        double best = RouteNear, bestAt = -1;
        for (int i = 1; i < route.Length; i++)
        {
            var a = route[i - 1];
            var d = route[i] - a;
            double len2 = d.LengthSquared;
            if (len2 < 1e-9) continue;
            double t = Math.Clamp((at - a).Dot(d) / len2, 0, 1);
            double dist = (a + d * t).DistanceTo(at);
            if (dist >= best || d.Dot(dir) / Math.Sqrt(len2) < 0.5) continue;
            best = dist;
            bestAt = arc[i - 1] + (arc[i] - arc[i - 1]) * t;
        }
        return bestAt < 0 ? null : bestAt;
    }

    /// <summary>A polyline's plan box, to skip the lines that cannot cross.</summary>
    private readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
    {
        public static Box Of(Vec2[] pts) => new(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));
        public bool Meets(Box o) => MinX <= o.MaxX && o.MinX <= MaxX && MinY <= o.MaxY && o.MinY <= MaxY;
    }

    /// <summary>A frog or crossing at <paramref name="at"/>, lying along <paramref name="dir"/>, hung at the wires' height: no foot (both ends walls).</summary>
    private static void Piece(CatenarySupportKind kind, Vec2 at, Vec2 dir, float y, TileId tile, Dictionary<TileId, List<CatenarySupport>> supports)
    {
        Get(supports, tile).Add(new CatenarySupport
        {
            Kind = kind, Line = CatenaryLine.Trolley,
            AX = (float)(at.X - Plane.West(tile)), AY = y, AZ = (float)(Plane.North(tile) - at.Y), AWall = true,
            BX = (float)(at.X + dir.X - Plane.West(tile)), BY = y, BZ = (float)(Plane.North(tile) - at.Y - dir.Y), BWall = true,
            WireY = y, Over = [],
        });
    }

    /// <summary>
    /// A curve from <paramref name="a"/> leaving along <paramref name="da"/> to <paramref name="b"/> arriving along
    /// <paramref name="db"/>: a quadratic through the meeting point of the two directions, or straight where they do not meet
    /// ahead of both (straight on, a lane change).
    /// </summary>
    public static Vec2[] Curve(Vec2 a, Vec2 da, Vec2 b, Vec2 db)
    {
        var control = (a + b) * 0.5;
        double den = da.Cross(db);
        if (Math.Abs(den) > 0.05)
        {
            var d = b - a;
            // a + da·t = b - db·u: t ahead of a, u before b
            double t = d.Cross(db) / den, u = da.Cross(d) / den;
            if (t > 0 && u > 0 && t < Reach && u < Reach) control = a + da * t;
        }
        var pts = new Vec2[CurvePoints + 1];
        for (int i = 0; i <= CurvePoints; i++)
        {
            double s = (double)i / CurvePoints;
            pts[i] = a * ((1 - s) * (1 - s)) + control * (2 * s * (1 - s)) + b * (s * s);
        }
        return pts;
    }

    /// <summary>A polyline moved <paramref name="right"/> metres to its right (each point by its neighbours' direction).</summary>
    public static Vec2[] Offset(IReadOnlyList<Vec2> line, double right)
    {
        var pts = new Vec2[line.Count];
        for (int i = 0; i < line.Count; i++)
            pts[i] = line[i] + Right(Unit(line[Math.Min(i + 1, line.Count - 1)] - line[Math.Max(i - 1, 0)])) * right;
        return pts;
    }

    /// <summary>The first point where two polylines cross, if they do.</summary>
    private static Vec2? Cross(Vec2[] a, Vec2[] b)
    {
        for (int i = 1; i < a.Length; i++)
            for (int k = 1; k < b.Length; k++)
            {
                var p = a[i - 1]; var r = a[i] - p;
                var q = b[k - 1]; var s = b[k] - q;
                double den = r.Cross(s);
                if (Math.Abs(den) < 1e-9) continue;
                var qp = q - p;
                double t = qp.Cross(s) / den, u = qp.Cross(r) / den;
                if (t >= 0 && t <= 1 && u >= 0 && u <= 1) return p + r * t;
            }
        return null;
    }

    /// <summary>Right of a direction, as <see cref="CatenaryPlanner"/> offsets its wires.</summary>
    private static Vec2 Right(Vec2 dir) => new(dir.Y, -dir.X);

    private static Vec2 Unit(Vec2 v) => v.Length < 1e-9 ? new Vec2(1, 0) : v / v.Length;

    private static List<T> Get<T>(Dictionary<TileId, List<T>> d, TileId id)
    {
        if (!d.TryGetValue(id, out var l)) d[id] = l = new List<T>();
        return l;
    }
}
