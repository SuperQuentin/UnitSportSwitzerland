namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;

public static partial class TileRewriter
{
    // ---- motorway signs (#2196, docs/notes/tools/motorway-signs.md) ----------------------------------------------------------

    /// <summary>What the motorway signs' placement did, for the region's report.</summary>
    public sealed class MotorwaySignStats
    {
        public int Sites, Placed, NoCarriageway, OffStructures, GoreBlocked, Overhead, AtTaper;
        public readonly SortedDictionary<MotorwaySignal, int> BySignal = new();

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"  motorway signs (#2196): {Placed:N0} placed of {Sites:N0} sites in the blocks ({Overhead:N0} over the carriageway; {NoCarriageway:N0} with no carriageway near, {OffStructures:N0} moved off a bridge or out of a tunnel, {GoreBlocked:N0} gores with no clear spot; {AtTaper:N0} 4.62 moved to their exit lane's taper, #2192): ")
            + string.Join(", ", BySignal.Select(kv => string.Create(CultureInfo.InvariantCulture, $"4.{(int)kv.Key:00} {kv.Value:N0}")));
    }

    /// <summary>A site snaps to a carriageway whose centre line passes within this (m): OSM's line and TLM's differ by a few metres.</summary>
    private const double MotorwayReach = 22;
    /// <summary>A roadside panel's near edge this far past the carriageway's edge (m; SSV Art. 103: 0.50-2.00 m outside towns, past the guardrail).</summary>
    private const double PanelPastEdge = 1.6;
    /// <summary>A gantry's posts this far past the carriageway's edges (m).</summary>
    private const double GantryPastEdge = 1.4;
    /// <summary>Panel lower edges above the road (m): roadside (SSV Art. 103 al. 3: 1.50 m min. on motorways; the large panels stand higher), over the carriageway (4.50 m min.), a ramp's pole.</summary>
    private const float RoadsideBottom = 2.0f, OverheadBottom = 5.2f, PoleBottom = 1.8f;
    /// <summary>A gore sign: how far down the exit its clear spot is looked for, the offsets across tried, the room it needs round its post (m).</summary>
    private const double GoreReach = 160, GoreMargin = 1.1;
    private static readonly double[] GoreAcross = [0, -2, 2, -4, 4, -6, 6, -8, 8];

    /// <summary>Where the site lies on a bridge or in a tunnel, the sign moves upstream (then downstream) by these steps up to this far (m).</summary>
    private const double StructureStep = 10, StructureReach = 200;

    /// <summary>A 4.62 waiting for the exits' lanes (#2192): its foot and the traffic's way on the block's plane, the road height.</summary>
    private sealed record ExitSignPending(MotorwaySign Sign, Vec2 Foot, float Y, Vec2 Traffic);

    /// <summary>A 4.62 moves to the taper of an exit lane this far ahead of it (or behind) and this far across (m).</summary>
    private const double TaperAhead = 250, TaperBehind = 150, TaperAcross = 20;

    /// <summary>The carriageway at a site: its centre point, the traffic's way, the edges right and left of the traffic, the road height.</summary>
    private readonly record struct MotorwayAt(Vec2 Centre, Vec2 Dir, Vec2 Right, Vec2 Left, float Height, int Layer);

    /// <summary>
    /// The motorway signs of the block (#2196): each site of <c>motorway_signs.tsv</c> in the block's tiles snapped onto the
    /// carriageway it is on (a motorway or expressway; a ramp for the ramp's own signs) running the traffic's way, and stood beside
    /// its edge on the site's side (a roadside panel), over it (a gantry), in the gore (on the clear ground between the two
    /// carriageways), or by the ramp (a pole). A site on a bridge or in a tunnel moves along the carriageway to the ground.
    /// </summary>
    private static void EmitMotorwaySigns(List<MotorwaySite> sites, RoadGenResult result, HashSet<TileId> block,
        Dictionary<TileId, List<MotorwaySign>> into, Cantons? cantons, MotorwaySignStats stats, List<ExitSignPending> pending)
    {
        if (sites.Count == 0) return;
        var clear = new PriorityPlanner.Clearance(result.Ribbons.Where(r => result.Network.Links[r.LinkId].Tag is Source src && PriorityPlanner.IsCarRoad(src.Segment.Class)),
            result.Junctions);
        foreach (var site in sites)
        {
            var at = new Vec2(site.E, site.N);
            var home = Plane.TileAt(at.X, at.Y);
            if (!block.Contains(home)) continue;
            stats.Sites++;
            var dir = new Vec2(site.DirE, site.DirN);
            bool ramp = site.Kind is MotorwaySiteKind.Start or MotorwaySiteKind.End;
            // the cantons are on the run's plane (RegionData.On)
            var language = MotorwaySign.LanguageOf(cantons?.CodeAt(site.E, site.N));
            if (site.Kind == MotorwaySiteKind.Gore)
            {
                // the gore: the site's point, else on down the carriageway, where no carriageway is within the panel's reach
                // (OSM's split and TLM's differ by some metres along and across: the clear gap is looked for both ways)
                Vec2? spot = null;
                for (double d = 0; d <= GoreReach && spot is null; d += 4)
                    foreach (double across in GoreAcross)
                        if (clear.IsClear(at + dir * d + dir.Perp * across, GoreMargin)) { spot = at + dir * d + dir.Perp * across; break; }
                if (spot is not { } g || Carriageway(result, g, dir, ramp: false) is not { } c) { stats.GoreBlocked++; continue; }
                var branch = site.Branch;
                Add(new MotorwaySign
                {
                    Signal = branch ? MotorwaySignal.Split : MotorwaySignal.ExitGore, Language = language, Side = 0, Bottom = RoadsideBottom,
                    Number = site.Number, Name = site.Name, Exit = [.. site.Destinations.Take(3)], ExitRefs = [.. site.Refs.Take(2)],
                    Through = [.. site.Through.Take(3)], ThroughRefs = [.. site.ThroughRefs.Take(2)],
                }, g, g, c.Height, dir);
                continue;
            }
            // on the ground: the carriageway here, else along it off a bridge or out of a tunnel
            MotorwayAt? found = null;
            for (double d = 0; d <= StructureReach && found is null; d += StructureStep)
                foreach (double s in d == 0 ? new[] { 0.0 } : new[] { -d, d })
                    if (Carriageway(result, at + dir * s, dir, ramp) is { Layer: 0 } c0) { found = c0; if (d > 0) stats.OffStructures++; break; }
            if (found is not { } cw)
            {
                if (Carriageway(result, at, dir, ramp) is null) stats.NoCarriageway++; else stats.OffStructures++;
                continue;
            }
            var signal = site.Kind switch
            {
                MotorwaySiteKind.Start => site.Expressway ? MotorwaySignal.Expressway : MotorwaySignal.Motorway,
                MotorwaySiteKind.End => site.Expressway ? MotorwaySignal.ExpresswayEnd : MotorwaySignal.MotorwayEnd,
                MotorwaySiteKind.Exit => site.Branch ? MotorwaySignal.LaneSigns : MotorwaySignal.ExitDirection,
                _ when site.Branch => site.Distance >= 1500 ? MotorwaySignal.Branch : site.Distance >= 1000 ? MotorwaySignal.BranchFirst : MotorwaySignal.BranchSecond,
                _ => site.Distance >= 1000 ? MotorwaySignal.NextExit : MotorwaySignal.ExitAdvance,
            };
            int side = site.Side >= 0 ? 1 : -1;
            var sideEdge = side > 0 ? cw.Right : cw.Left;
            var outward = (sideEdge - cw.Centre).Normalized();
            if (double.IsNaN(outward.X)) outward = side > 0 ? -cw.Dir.Perp : cw.Dir.Perp;
            var sign = new MotorwaySign
            {
                Signal = signal, Language = language, Side = (sbyte)side, Distance = (ushort)Math.Clamp(site.Distance, 0, ushort.MaxValue),
                Bottom = ramp ? PoleBottom : signal == MotorwaySignal.LaneSigns ? OverheadBottom : RoadsideBottom,
                Number = site.Number, Name = site.Name, Exit = [.. site.Destinations.Take(3)], ExitRefs = [.. site.Refs.Take(2)],
                Through = [.. site.Through.Take(3)], ThroughRefs = [.. site.ThroughRefs.Take(2)],
            };
            if (signal == MotorwaySignal.LaneSigns)
            {
                // a gantry over the carriageway, foot A past its right edge, B past its left; the exit's panel over the lane on the exit's side
                var right = cw.Right + (cw.Right - cw.Centre).Normalized() * GantryPastEdge;
                var left = cw.Left + (cw.Left - cw.Centre).Normalized() * GantryPastEdge;
                double span = (left - right).Length, width = (cw.Left - cw.Right).Length;
                // the exit's panel over the outer lane on its side, the carriageway's over the lanes left of it (3.75 m lanes)
                double exitAlong = GantryPastEdge + Math.Min(1.9, width * 0.25);
                double throughAlong = GantryPastEdge + 3.75 + Math.Max(width - 3.75, 3.0) * 0.5;
                if (side < 0) { exitAlong = span - exitAlong; throughAlong = span - throughAlong; }
                sign = new MotorwaySign
                {
                    Signal = sign.Signal, Language = sign.Language, Side = sign.Side, Distance = sign.Distance, Bottom = sign.Bottom,
                    Number = sign.Number, Name = sign.Name, Exit = sign.Exit, ExitRefs = sign.ExitRefs, Through = sign.Through, ThroughRefs = sign.ThroughRefs,
                    ExitAlong = (float)exitAlong, ThroughAlong = (float)throughAlong,
                };
                stats.Overhead++;
                Add(sign, right, left, cw.Height, cw.Dir);
                continue;
            }
            var foot = sideEdge + outward * (ramp ? 0.8 : PanelPastEdge);
            // where the exit lane starts: placed once the ramps' lanes are planned (PlaceExitSigns)
            if (signal == MotorwaySignal.ExitDirection && side > 0) { pending.Add(new ExitSignPending(sign, foot, cw.Height, cw.Dir)); continue; }
            Add(sign, foot, foot, cw.Height, cw.Dir);
        }

        void Add(MotorwaySign sign, Vec2 a, Vec2 b, float y, Vec2 traffic) => AddMotorwaySign(into, block, stats, sign, a, b, y, traffic);
    }

    /// <summary>
    /// The 4.62s where their exit's deceleration lane starts (SSV Art. 86 Abs. 2; the lane as <see cref="RampPlanner"/> built it,
    /// #2192), beside the carriageway's edge there: OSM's split puts them some tens of metres off, and beside the added lane
    /// they would stand on it. One with no planned lane near stays where the site put it.
    /// </summary>
    private static void PlaceExitSigns(List<ExitSignPending> pending, List<RampPlanner.ExitLane> exits, HashSet<TileId> block,
        Dictionary<TileId, List<MotorwaySign>> into, MotorwaySignStats stats)
    {
        // the exits' points on the block's plane (theirs is the lines' tile frame: x east, z south)
        double west = Plane.West(BlockFrame.Lines), north = Plane.North(BlockFrame.Lines);
        var lanes = exits.Select(e => (Edge: new Vec2(e.Edge.X + west, north - e.Edge.Z), Y: (float)e.Edge.Y,
            Dir: new Vec2(e.Fx, -e.Fz), Right: new Vec2(e.Nx, -e.Nz))).ToList();
        foreach (var p in pending)
        {
            (Vec2 Edge, float Y, Vec2 Dir, Vec2 Right)? best = null;
            double bestAlong = double.MaxValue;
            foreach (var l in lanes)
            {
                if (l.Dir.Dot(p.Traffic) < 0.8) continue;
                var d = l.Edge - p.Foot;
                double along = d.Dot(p.Traffic), across = Math.Abs(d.Dot(p.Traffic.Perp));
                if (along < -TaperBehind || along > TaperAhead || across > TaperAcross || Math.Abs(along) >= bestAlong) continue;
                bestAlong = Math.Abs(along);
                best = l;
            }
            if (best is { } b)
            {
                stats.AtTaper++;
                var foot = b.Edge + b.Right * PanelPastEdge;
                AddMotorwaySign(into, block, stats, p.Sign, foot, foot, b.Y, b.Dir);
            }
            else AddMotorwaySign(into, block, stats, p.Sign, p.Foot, p.Foot, p.Y, p.Traffic);
        }
    }

    private static void AddMotorwaySign(Dictionary<TileId, List<MotorwaySign>> into, HashSet<TileId> block, MotorwaySignStats stats,
        MotorwaySign sign, Vec2 a, Vec2 b, float y, Vec2 traffic)
    {
        var home = Plane.TileAt(a.X, a.Y);
        if (!block.Contains(home)) return;
        // the panel faces the arriving drivers: against their way
        var f = Plane.DirectionToTile(home, a, -traffic);
        sign.X = (float)(a.X - Plane.West(home));
        sign.Y = y;
        sign.Z = (float)(Plane.North(home) - a.Y);
        sign.EndX = (float)(b.X - Plane.West(home));
        sign.EndY = y;
        sign.EndZ = (float)(Plane.North(home) - b.Y);
        sign.Heading = (float)Math.Atan2(-f.X, f.Y);
        Get(into, home).Add(sign);
        stats.Placed++;
        stats.BySignal[sign.Signal] = stats.BySignal.GetValueOrDefault(sign.Signal) + 1;
    }

    /// <summary>
    /// The motorway or expressway carriageway (a ramp's, with <paramref name="ramp"/>) nearest <paramref name="p"/> within
    /// <see cref="MotorwayReach"/> running <paramref name="dir"/>'s way (a one-way carriageway may be drawn either way): its point
    /// there, the edges right and left of the traffic, the road's height, its layer (0 on the ground).
    /// </summary>
    private static MotorwayAt? Carriageway(RoadGenResult result, Vec2 p, Vec2 dir, bool ramp)
    {
        double bestD = MotorwayReach;
        MotorwayAt? best = null;
        foreach (var ribbon in result.Ribbons)
        {
            if (ribbon.Stations.Count < 2 || result.Network.Links[ribbon.LinkId].Tag is not Source s) continue;
            bool want = ramp ? s.Segment.Class == RoadClass.Ramp : s.Segment.Class is RoadClass.Motorway or RoadClass.Expressway;
            if (!want || ribbon.Left.Count != ribbon.Stations.Count || ribbon.Right.Count != ribbon.Stations.Count) continue;
            for (int i = 0; i + 1 < ribbon.Stations.Count; i++)
            {
                var a = ribbon.Stations[i].Position;
                var ab = ribbon.Stations[i + 1].Position - a;
                double l2 = ab.LengthSquared;
                if (l2 < 1e-9) continue;
                double cos = (ab / Math.Sqrt(l2)).Dot(dir);
                if (Math.Abs(cos) < 0.8) continue;
                double t = Math.Clamp((p - a).Dot(ab) / l2, 0, 1);
                var q = a + ab * t;
                double d = q.DistanceTo(p);
                if (d >= bestD) continue;
                var r = ribbon.Right[i] + (ribbon.Right[i + 1] - ribbon.Right[i]) * t;
                var l = ribbon.Left[i] + (ribbon.Left[i + 1] - ribbon.Left[i]) * t;
                bestD = d;
                // the ribbon's right is the traffic's right where it runs their way
                best = cos > 0 ? new MotorwayAt(q, dir, r, l, s.SampleHeight(q), ribbon.Layer) : new MotorwayAt(q, dir, l, r, s.SampleHeight(q), ribbon.Layer);
            }
        }
        return best;
    }
}
