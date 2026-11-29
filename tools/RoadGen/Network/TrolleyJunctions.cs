namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// The trolleybus overhead through junctions (#1107), simplified: the written street pieces stop at the junction cores, and so do
/// their wire pairs (<see cref="CatenaryPlanner"/>); this joins each pair's end, for its direction of travel, to every onward
/// pair's start across the junction that a bus could drive (ahead or a turn of at most <see cref="MaxTurn"/> degrees, never back)
/// with a curve, its two wires <see cref="TrolleyWires.Spacing"/> apart. Where a pair goes on into two or more, or two or more
/// come into one, a switch frog hangs in the wires; where a join crosses another trolleybus pair or a tram's wire, a crossing
/// piece. The real networks string only the moves their lines make (OSM's route relations would say which): this strings every
/// drivable one between wired streets. Pure: tiles come in as a predicate.
/// </summary>
public static class TrolleyJunctions
{
    /// <summary>Ends this close are one wire already (a tile seam, a piece cut); a join reaches at most this far across a junction (m).</summary>
    public const double Seam = 1.0, Reach = 40;

    /// <summary>The sharpest turn a join takes (degrees): a right or left turn, not a U-turn.</summary>
    public const double MaxTurn = 110;

    /// <summary>A frog hangs this far into the join from the split (m); crossings closer than this are one.</summary>
    public const double FrogIn = 2.5, CrossingMerge = 3.0;

    private const int CurvePoints = 12;

    private sealed record Run(Vec2[] Points, float[] Heights, TileId Tile)
    {
        public Vec2 End => Points[^1];
        public Vec2 Start => Points[0];
        public Vec2 EndDir => Unit(Points[^1] - Points[^2]);
        public Vec2 StartDir => Unit(Points[1] - Points[0]);
    }

    /// <summary>
    /// Joins the block's trolleybus pairs through its junctions. <paramref name="rails"/>: every planned piece (the trolleybus ones
    /// read); <paramref name="inBlock"/>: the tiles this block writes; the tram wires already in <paramref name="wires"/> are crossed.
    /// </summary>
    public static void Connect(IReadOnlyList<CatenaryPlanner.Rail> rails, Func<TileId, bool> inBlock,
        Dictionary<TileId, List<CatenarySupport>> supports, Dictionary<TileId, List<CatenaryWire>> wires, CatenaryPlanner.Stats stats)
    {
        var runs = new List<Run>();
        foreach (var rail in rails)
        {
            if (!rail.Trolley || rail.Pairs is null || rail.Plan.Count < 2) continue;
            foreach (var (centre, travel) in rail.Pairs)
            {
                var pts = Offset(rail.Plan, centre);
                var h = rail.Height.Select(y => y + TrolleyWires.Height).ToArray();
                if (travel < 0) { Array.Reverse(pts); Array.Reverse(h); }
                runs.Add(new Run(pts, h, rail.Tile));
            }
        }
        if (runs.Count == 0) return;

        // an end with a start of another run on it is mid-street (a seam): it goes on there and joins nothing
        bool Continues(Run r) => runs.Any(o => !ReferenceEquals(o, r) && o.Start.DistanceTo(r.End) < Seam && o.StartDir.Dot(r.EndDir) > 0.5);
        bool Continued(Run r) => runs.Any(o => !ReferenceEquals(o, r) && o.End.DistanceTo(r.Start) < Seam && o.EndDir.Dot(r.StartDir) > 0.5);

        double cosTurn = Math.Cos(MaxTurn * Math.PI / 180);
        var joins = new List<(Run From, Run To, Vec2[] Curve, float[] Heights)>();
        foreach (var e in runs)
        {
            if (Continues(e)) continue;
            foreach (var s in runs)
            {
                if (ReferenceEquals(s, e) || Continued(s)) continue;
                var gap = s.Start - e.End;
                double d = gap.Length;
                if (d < Seam || d > Reach) continue;
                // ahead across the junction, a drivable turn, and arriving the way the onward pair runs
                if (gap.Dot(e.EndDir) <= 0 || gap.Dot(s.StartDir) <= 0 || e.EndDir.Dot(s.StartDir) < cosTurn) continue;
                var curve = Curve(e.End, e.EndDir, s.Start, s.StartDir);
                var heights = new float[curve.Length];
                for (int i = 0; i < curve.Length; i++) heights[i] = e.Heights[^1] + (s.Heights[0] - e.Heights[^1]) * i / (curve.Length - 1);
                joins.Add((e, s, curve, heights));
            }
        }

        foreach (var (from, _, curve, heights) in joins)
        {
            var tile = Plane.TileAt(curve[0].X, curve[0].Y);
            if (!inBlock(tile)) continue;
            foreach (float side in (ReadOnlySpan<float>)[-TrolleyWires.Half, TrolleyWires.Half])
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
        foreach (var group in joins.GroupBy(j => j.From).Where(g => g.Count() > 1))
            Frog(group.Key.End + group.Key.EndDir * FrogIn, group.Key.EndDir, group.Key.Heights[^1], inBlock, supports, stats);
        foreach (var group in joins.GroupBy(j => j.To).Where(g => g.Count() > 1))
            Frog(group.Key.Start - group.Key.StartDir * FrogIn, group.Key.StartDir, group.Key.Heights[0], inBlock, supports, stats);

        // crossings: a join over another join (not sharing its ends) or over a tram's wire
        var others = new List<(Vec2[] Line, object? Owner, Run? From, Run? To, Box Box)>();
        foreach (var j in joins) others.Add((j.Curve, j, j.From, j.To, Box.Of(j.Curve)));
        foreach (var (tile, list) in wires)
            foreach (var w in list.Where(w => w.Line == CatenaryLine.Tram))
            {
                var pts = new Vec2[w.Points.Length / 3];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vec2(Plane.West(tile) + w.Points[i * 3], Plane.North(tile) - w.Points[i * 3 + 2]);
                if (pts.Length >= 2) others.Add((pts, null, null, null, Box.Of(pts)));
            }
        var crossed = new List<Vec2>();
        foreach (var j in joins)
        {
            var box = Box.Of(j.Curve);
            foreach (var (line, owner, from, to, other) in others)
            {
                if (ReferenceEquals(owner, j) || !box.Meets(other)) continue;
                // joins out of one pair or into one pair meet at the frog, not a crossing
                if (owner != null && (ReferenceEquals(from, j.From) || ReferenceEquals(to, j.To))) continue;
                if (Cross(j.Curve, line) is not { } at || crossed.Any(c => c.DistanceTo(at) < CrossingMerge)) continue;
                crossed.Add(at);
                var tile = Plane.TileAt(at.X, at.Y);
                if (!inBlock(tile)) continue;
                var along = Unit(j.Curve[^1] - j.Curve[0]);
                float y = j.Heights[j.Heights.Length / 2];
                Get(supports, tile).Add(new CatenarySupport
                {
                    Kind = CatenarySupportKind.Crossing, Line = CatenaryLine.Trolley,
                    AX = (float)(at.X - Plane.West(tile)), AY = y, AZ = (float)(Plane.North(tile) - at.Y),
                    BX = (float)(at.X + along.X - Plane.West(tile)), BY = y, BZ = (float)(Plane.North(tile) - at.Y - along.Y),
                    WireY = y, Over = [],
                });
                stats.Crossings++;
            }
        }
    }

    /// <summary>A polyline's plan box, to skip the pairs that cannot cross.</summary>
    private readonly record struct Box(double MinX, double MinY, double MaxX, double MaxY)
    {
        public static Box Of(Vec2[] pts) => new(pts.Min(p => p.X), pts.Min(p => p.Y), pts.Max(p => p.X), pts.Max(p => p.Y));
        public bool Meets(Box o) => MinX <= o.MaxX && o.MinX <= MaxX && MinY <= o.MaxY && o.MinY <= MaxY;
    }

    private static void Frog(Vec2 at, Vec2 dir, float y, Func<TileId, bool> inBlock, Dictionary<TileId, List<CatenarySupport>> supports,
        CatenaryPlanner.Stats stats)
    {
        var tile = Plane.TileAt(at.X, at.Y);
        if (!inBlock(tile)) return;
        Get(supports, tile).Add(new CatenarySupport
        {
            Kind = CatenarySupportKind.Frog, Line = CatenaryLine.Trolley,
            AX = (float)(at.X - Plane.West(tile)), AY = y, AZ = (float)(Plane.North(tile) - at.Y),
            BX = (float)(at.X + dir.X - Plane.West(tile)), BY = y, BZ = (float)(Plane.North(tile) - at.Y - dir.Y),
            WireY = y, Over = [],
        });
        stats.Frogs++;
    }

    /// <summary>
    /// A curve from <paramref name="a"/> leaving along <paramref name="da"/> to <paramref name="b"/> arriving along
    /// <paramref name="db"/>: a quadratic through the meeting point of the two directions, or a straight run where they do not meet
    /// ahead of both (a straight on).
    /// </summary>
    public static Vec2[] Curve(Vec2 a, Vec2 da, Vec2 b, Vec2 db)
    {
        var control = (a + b) * 0.5;
        double den = da.X * db.Y - da.Y * db.X;
        if (Math.Abs(den) > 0.05)
        {
            var d = b - a;
            double t = (d.X * db.Y - d.Y * db.X) / den, u = (d.X * da.Y - d.Y * da.X) / den;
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
        {
            var dir = Unit(line[Math.Min(i + 1, line.Count - 1)] - line[Math.Max(i - 1, 0)]);
            pts[i] = line[i] + new Vec2(dir.Y, -dir.X) * right;
        }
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
                double den = r.X * s.Y - r.Y * s.X;
                if (Math.Abs(den) < 1e-9) continue;
                var qp = q - p;
                double t = (qp.X * s.Y - qp.Y * s.X) / den, u = (qp.X * r.Y - qp.Y * r.X) / den;
                if (t >= 0 && t <= 1 && u >= 0 && u <= 1) return p + r * t;
            }
        return null;
    }

    private static Vec2 Unit(Vec2 v) => v.Length < 1e-9 ? new Vec2(1, 0) : v / v.Length;

    private static List<T> Get<T>(Dictionary<TileId, List<T>> d, TileId id)
    {
        if (!d.TryGetValue(id, out var l)) d[id] = l = new List<T>();
        return l;
    }
}
