namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;

public static partial class TileRewriter
{
    // ---- stop furniture (#2071) ----------------------------------------------------------------

    /// <summary>A stop takes the carriageway whose centre passes within this of its route point (m).</summary>
    private const double StopReach = 12;

    /// <summary>The totem's foot this far behind the sidewalk's inner edge (m): its column clear of a bus's mirror.</summary>
    private const double TotemBack = 0.45;

    /// <summary>Where there is no sidewalk, the totem this far past the carriageway's edge (m).</summary>
    private const double TotemPastEdge = 0.8;

    /// <summary>The walkway a shelter or bench leaves free between it and the kerb (m): the SIA 500 / VSS 1.5 m.</summary>
    private const double StopWalkway = 1.5;

    /// <summary>Two stop points of one stop place this close on one side are one stop (m): a pattern per line and way.</summary>
    private const double StopMerge = 15;

    /// <summary>Furniture keeps this far from a zebra's bars (m).</summary>
    private const double StopZebraClear = 2.0;

    /// <summary>A stop this busy (departures an hour at the place) is "busy": a long shelter where it fits, else a glass one in a village too.</summary>
    private const int StopBusy = 12, StopTown = 4;

    /// <summary>
    /// A stop's furniture (#2071) at every timetabled stop: the totem (<see cref="PointPropType.BusStop"/>) on the sidewalk just
    /// behind the kerb on the stop's side, facing the arriving buses (they stop with their front level with it); behind it, at the
    /// back of the sidewalk and facing the road, a shelter (OSM <c>shelter=yes</c>; unknown: where the sidewalk leaves
    /// <see cref="StopWalkway"/> free beside one, glass in town or at a busy stop, timber elsewhere) or else a bench (OSM
    /// <c>bench=yes</c>, or room for one), and a bin beside it (<see cref="PointPropType.StopFurniture"/>). Every piece clear of
    /// buildings, of every carriageway and junction core and of zebras, slid along the kerb (upstream first) where its place is not.
    /// <paramref name="sideAt"/>: the street's side (its sidewalk) on a link at a point, right or left of the link's way.
    /// </summary>
    private static void EmitStops(List<BusStop> stops, RoadGenResult result, HashSet<TileId> block, Dictionary<TileId, List<RoadPointProp>> signs,
        Func<int, Vec2, bool, RoadSide> sideAt, Func<Vec2, bool> inBuilding, Dictionary<TileId, List<RoadPaint>> paint, LayoutWriteStats stats)
    {
        var off = new PriorityPlanner.Clearance(result.Ribbons.Where(r => result.Network.Links[r.LinkId].Tag is not Source { Segment.Class: RoadClass.Railway }),
            result.Junctions);
        var zebras = Zebras(paint, block);
        // what is already placed (every stop's totem and furniture): a circle each, round its footprint
        var taken = new List<(Vec2 At, double Radius)>();
        bool Clear(Vec2 p, double margin) => !inBuilding(p) && off.IsClear(p, margin) && !zebras.Any(z => z.At.DistanceTo(p) < z.Radius + StopZebraClear)
            && !taken.Any(t => t.At.DistanceTo(p) < t.Radius + margin);
        void Take(Vec2 at, double length, double depth)
        {
            // a long piece as circles along its length, so its ends are kept and the walkway beside it is not
            double r = depth * 0.5 + 0.1;
            int n = Math.Max(1, (int)Math.Ceiling(length / depth));
            for (int i = 0; i < n; i++) taken.Add((at + (n == 1 ? new Vec2(0, 0) : _takeDir * ((i + 0.5) / n - 0.5) * length), Math.Max(r, length / n * 0.5 + 0.1)));
        }
        var placed = new List<(string Id, int Side, Vec2 At)>();
        foreach (var stop in stops)
        {
            if (!block.Contains(Plane.TileAt(stop.At.X, stop.At.Y))) continue;
            // one stop per place and side: each line and pattern lists it again
            if (placed.Any(p => p.Id == stop.Id && p.Side == stop.Side && p.At.DistanceTo(stop.At) < StopMerge)) continue;
            if (Kerb(stop, result) is not { } k) { stats.BusStopsUnplaced++; continue; }
            placed.Add((stop.Id, stop.Side, stop.At));

            var side = sideAt(k.LinkId, k.Road, k.RightOfLink);
            double kerbH = side.KerbCm / 100.0;
            double inner = side.ShiftAt(0.5) + (side.HasTrack && side.KerbCm > 0 ? (side.VergeDm + side.BikeDm + side.BufferDm) / 10.0 : 0);
            double walk = side.SidewalkDm / 10.0;
            bool sidewalk = walk > 0.5;
            Vec2 At(double along, double outward) => k.Kerb + k.Dir * along + k.Out * outward;

            // the totem: behind the kerb, slid along it up to 6 m where that spot is taken
            double totemOut = sidewalk ? inner + TotemBack : TotemPastEdge;
            double? totemAlong = Slide(0, a => Clear(At(a, totemOut), 0.25), 6);
            if (totemAlong is not { } ta) { stats.BusStopsUnplaced++; continue; }
            float y = k.Height + (float)(sidewalk ? kerbH : 0);
            Emit(signs, block, At(ta, totemOut), y, -k.Dir, PointPropType.BusStop, 0, StopPieces.TotemHeight);
            _takeDir = k.Dir;
            Take(At(ta, totemOut), StopPieces.TotemWidth, StopPieces.TotemWidth);
            stats.BusStops++;

            // a shelter, else a bench, at the back of the sidewalk behind the totem (the bus's doors are behind its front)
            bool busy = stop.DeparturesPerHour >= StopBusy, town = stop.DeparturesPerHour >= StopTown || side.KerbCm > 0;
            StopPiece? shelter = Want(stop.Shelter) switch
            {
                false => null,
                true => town ? (busy ? StopPiece.ShelterGlassLong : StopPiece.ShelterGlass) : StopPiece.ShelterWood,
                null => sidewalk && town ? (busy ? StopPiece.ShelterGlassLong : StopPiece.ShelterGlass) : null,
            };
            bool placedShelter = false;
            foreach (var piece in shelter is { } sp ? (sp == StopPiece.ShelterGlassLong ? [sp, StopPiece.ShelterGlass] : new[] { sp }) : [])
            {
                var (length, depth, height) = StopPieces.Footprint(piece);
                // on the sidewalk where it leaves the walkway free, else just behind it (OSM says there is one) if that is clear
                double outward = sidewalk && walk - depth >= StopWalkway ? inner + walk - depth * 0.5 - 0.1
                    : Want(stop.Shelter) == true ? inner + walk + depth * 0.5 + 0.2 : double.NaN;
                if (double.IsNaN(outward)) continue;
                double start = ta - 1.0 - length * 0.5;
                if (Slide(start, a => Footprint(At, a, outward, length, depth).All(q => Clear(q, 0.15)), 10, upstreamFirst: true) is not { } sa) continue;
                Emit(signs, block, At(sa, outward), y, -k.Out, PointPropType.StopFurniture, (byte)piece, height);
                Take(At(sa, outward), length, depth);
                stats.StopShelters++;
                placedShelter = true;
                // the bin at its downstream end, by the walkway
                TryBin(sa + length * 0.5 + 0.5, outward - depth * 0.5 + 0.2);
                break;
            }
            if (placedShelter) continue;
            bool bench = Want(stop.Bench) ?? (sidewalk && walk - 0.5 >= StopWalkway);
            if (!bench) continue;
            {
                double outward = sidewalk && walk - 0.5 >= StopWalkway ? inner + walk - 0.35 : inner + walk + 0.4;
                if (Slide(ta - 3.0, a => Footprint(At, a, outward, 1.9, 0.5).All(q => Clear(q, 0.1)), 8, upstreamFirst: true) is { } ba)
                {
                    Emit(signs, block, At(ba, outward), y, -k.Out, PointPropType.StopFurniture, (byte)StopPiece.Bench, 0.9f);
                    Take(At(ba, outward), 1.9, 0.5);
                    stats.StopBenches++;
                    TryBin(ba + 1.4, outward);
                }
            }

            void TryBin(double along, double outward)
            {
                if (!Clear(At(along, outward), 0.2)) return;
                Emit(signs, block, At(along, outward), y, -k.Out, PointPropType.StopFurniture, (byte)StopPiece.Bin, 1.0f);
                Take(At(along, outward), 0.4, 0.4);
                stats.StopBins++;
            }
        }
    }

    /// <summary>A tram's boarding platform (#2071): its edge this far from the track's centre (the car's half width and a hand), its width, height and lengths tried (m).</summary>
    private const double PlatformEdge = 1.4, PlatformWidth = 2.0;
    private const float PlatformHeight = 0.25f;
    private static readonly double[] PlatformLengths = [30, 20];

    /// <summary>
    /// A raised platform beside a tram track at a stop (#2071): along the track behind the stop point (the tram stops with its
    /// front at the sign), on the sign's side, as a paved island (<see cref="AreaPropType.Island"/> variant 2) where every edge
    /// point is <paramref name="clear"/> (no car carriageway, junction core or building: a stop in the middle of a street gets its
    /// island where the street has room for it; a boarding kerb along a sidewalk is its own later step). Returns the height a sign
    /// on it stands up by, 0 when there is none.
    /// </summary>
    private static float TramPlatform(Vec2 q, Vec2 dir, float y, HashSet<TileId> block, Dictionary<TileId, List<RoadAreaProp>> areas,
        Func<Vec2, bool> clear, LayoutWriteStats stats)
    {
        var outward = -dir.Perp;   // the sign's side: right of the trams
        foreach (double length in PlatformLengths)
        {
            Vec2 P(double back, double o) => q - dir * back + outward * o;
            bool ok = true;
            for (double b = 0; b <= length + 1e-9 && ok; b += 2)
                ok = clear(P(b, PlatformEdge)) && clear(P(b, PlatformEdge + PlatformWidth));
            if (!ok) continue;
            var ring = new List<Vec2> { P(0, PlatformEdge), P(0, PlatformEdge + PlatformWidth), P(length, PlatformEdge + PlatformWidth), P(length, PlatformEdge) };
            var home = Plane.TileAt(q.X, q.Y);
            if (!block.Contains(home)) return 0f;
            Get(areas, home).Add(new RoadAreaProp
            {
                Type = AreaPropType.Island, Variant = 2, Flags = PropFlags.Solid, Height = PlatformHeight,
                Vertices = Local(home, ring, _ => y, 0f), Indices = [0, 1, 2, 0, 2, 3],
            });
            stats.TramPlatforms++;
            return PlatformHeight;
        }
        stats.TramPlatformsNoRoom++;
        return 0f;
    }

    // the stop being placed's way along the kerb, for Take's circles (one pass at a time: RoadGen runs a block per thread)
    [ThreadStatic] private static Vec2 _takeDir;

    /// <summary>OSM's yes / no, null when unknown.</summary>
    private static bool? Want(string tag) => tag.Trim().ToLowerInvariant() switch
    {
        "yes" or "true" or "1" => true,
        "no" or "false" or "0" => false,
        _ => null,
    };

    /// <summary>The first along-kerb offset from <paramref name="start"/> (0, then ±0.5 m steps to <paramref name="reach"/>; upstream, the negative way, first or alternating) where <paramref name="ok"/> holds.</summary>
    private static double? Slide(double start, Func<double, bool> ok, double reach, bool upstreamFirst = false)
    {
        if (ok(start)) return start;
        for (double d = 0.5; d <= reach + 1e-9; d += 0.5)
        {
            if (ok(start - d)) return start - d;
            if (!upstreamFirst && ok(start + d)) return start + d;
        }
        if (upstreamFirst)
            for (double d = 0.5; d <= reach + 1e-9; d += 0.5)
                if (ok(start + d)) return start + d;
        return null;
    }

    /// <summary>A piece's footprint corners and middle, <paramref name="length"/> along the kerb and <paramref name="depth"/> out.</summary>
    private static Vec2[] Footprint(Func<double, double, Vec2> at, double along, double outward, double length, double depth)
    {
        // its two long edges and its middle line, every half metre: a totem or post between the corners is found too
        double l = length * 0.5, d = depth * 0.5;
        int n = Math.Max(2, (int)Math.Ceiling(length / 0.5) + 1);
        var points = new Vec2[n * 3];
        for (int i = 0; i < n; i++)
        {
            double a = along - l + length * i / (n - 1);
            points[i * 3] = at(a, outward - d);
            points[i * 3 + 1] = at(a, outward);
            points[i * 3 + 2] = at(a, outward + d);
        }
        return points;
    }

    /// <summary>A stop's carriageway: the kerb point nearest it on the stop's side, the buses' way, out of the road, the road height there.</summary>
    private readonly record struct StopKerb(int LinkId, bool RightOfLink, Vec2 Road, Vec2 Kerb, Vec2 Dir, Vec2 Out, float Height);

    /// <summary>
    /// The nearest car carriageway running the buses' way (either way for a two-way street) within <see cref="StopReach"/>: its edge
    /// on the stop's side at the point nearest the stop (#2064's placement).
    /// </summary>
    private static StopKerb? Kerb(BusStop stop, RoadGenResult result)
    {
        double bestD = StopReach;
        StopKerb? best = null;
        foreach (var ribbon in result.Ribbons)
        {
            if (ribbon.Stations.Count < 2 || result.Network.Links[ribbon.LinkId].Tag is not Source s || !PriorityPlanner.IsCarRoad(s.Segment.Class)) continue;
            for (int i = 0; i + 1 < ribbon.Stations.Count; i++)
            {
                var a = ribbon.Stations[i].Position;
                var ab = ribbon.Stations[i + 1].Position - a;
                double l2 = ab.LengthSquared;
                if (l2 < 1e-9) continue;
                var along = ab / Math.Sqrt(l2);
                double cos = along.Dot(stop.Dir);
                if (Math.Abs(cos) < 0.7) continue;
                double t = Math.Clamp((stop.At - a).Dot(ab) / l2, 0, 1);
                var q = a + ab * t;
                double d = q.DistanceTo(stop.At);
                if (d >= bestD) continue;
                // the edge on the stop's side of the buses: the ribbon's right where it runs their way
                bool right = (cos > 0) == (stop.Side > 0);
                var edge = right ? ribbon.Right : ribbon.Left;
                if (edge.Count != ribbon.Stations.Count) continue;
                var kerb = edge[i] + (edge[i + 1] - edge[i]) * t;
                var outward = kerb - q;
                if (outward.Length < 1e-6) continue;
                bestD = d;
                best = new StopKerb(ribbon.LinkId, right, q, kerb, stop.Dir, outward / outward.Length, s.SampleHeight(q));
            }
        }
        return best;
    }

    /// <summary>
    /// Where the timetabled totems stand, on the plane (#3047), for the street look's mapped stops: every totem
    /// <see cref="EmitStops"/> wrote, whatever tile it is filed under, and for each stop of the halo (another block writes its
    /// totem) its kerb point, the totem within <c>6</c> m of it. So an OSM stop just across the block's edge sees its totem too.
    /// </summary>
    private static void TotemSpots(List<BusStop> stops, RoadGenResult result, HashSet<TileId> block, HashSet<TileId> context,
        Dictionary<TileId, List<RoadPointProp>> signs, List<Vec2> into)
    {
        foreach (var (tile, list) in signs)
            foreach (var p in list)
                if (p.Type == PointPropType.BusStop) into.Add(new Vec2(Plane.West(tile) + p.X, Plane.North(tile) - p.Z));
        foreach (var stop in stops)
        {
            var home = Plane.TileAt(stop.At.X, stop.At.Y);
            if (block.Contains(home) || !context.Contains(home)) continue;
            if (Kerb(stop, result) is { } k) into.Add(k.Kerb);
        }
    }

    /// <summary>A point prop at <paramref name="at"/> (the run's plane) in its tile if the block writes it, its front along <paramref name="facing"/>.</summary>
    private static void Emit(Dictionary<TileId, List<RoadPointProp>> signs, HashSet<TileId> block, Vec2 at, float y, Vec2 facing,
        PointPropType type, byte variant, float height)
    {
        var home = Plane.TileAt(at.X, at.Y);
        if (!block.Contains(home)) return;
        // a prop's heading: 0 faces -Z (north)
        var f = Plane.DirectionToTile(home, at, facing);
        float heading = (float)Math.Atan2(-f.X, f.Y);
        Get(signs, home).Add(new RoadPointProp(type, variant, PropFlags.Solid,
            (float)(at.X - Plane.West(home)), y, (float)(Plane.North(home) - at.Y), heading, height));
    }

    /// <summary>The zebras painted so far in the block's tiles: their bars' middle and reach (yellow bar triangles, as the walkers read them).</summary>
    private static List<(Vec2 At, double Radius)> Zebras(Dictionary<TileId, List<RoadPaint>> paint, HashSet<TileId> block)
    {
        var list = new List<(Vec2, double)>();
        foreach (var (tile, marks) in paint)
        {
            if (!block.Contains(tile)) continue;
            foreach (var m in marks)
            {
                if (m.Type != PaintType.YellowSolid || m.Shape != PaintShape.Triangles || m.Vertices.Length < 36 || m.Vertices.Length % 12 != 0) continue;
                var pts = new List<Vec2>(m.Vertices.Length / 3);
                for (int i = 0; i + 2 < m.Vertices.Length; i += 3)
                    pts.Add(new Vec2(Plane.West(tile) + m.Vertices[i], Plane.North(tile) - m.Vertices[i + 2]));
                var mid = new Vec2(pts.Average(p => p.X), pts.Average(p => p.Y));
                list.Add((mid, pts.Max(p => p.DistanceTo(mid))));
            }
        }
        return list;
    }
}
