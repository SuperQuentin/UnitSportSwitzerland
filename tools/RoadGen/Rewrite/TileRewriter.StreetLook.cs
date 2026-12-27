namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// What stands along an Ontario street (#2242, P6a-2 of #2183), placed under a profile whose <see cref="RulesProfile.Street"/> is
/// <see cref="StreetLook.Ontario"/>; a Swiss block places nothing. On each written car street's final pieces, in the block's
/// lines frame (cut into tiles by <see cref="TileCut"/>):
/// <list type="bullet">
/// <item>wooden utility poles with lines on the old grid's straight local streets (every other one carrying a cobra head), steel
/// cobra-head poles elsewhere, a yellow hydrant every <see cref="HydrantSpacing"/>;</item>
/// <item>a Rb-1 MAXIMUM sign <see cref="SpeedAfter"/> past each junction where the limit is posted (an arterial, or a limit other
/// than the profile's urban default), a Rb-21 ONE WAY pair at each junction end of a one-way street;</item>
/// <item>a green name blade for each of two streets at a corner of every junction where differently named streets meet;</item>
/// <item>OSM's mapped bus stops (a pole where no timetabled stop stands) and bollards.</item>
/// </list>
/// Sources and what is unverified: <c>docs/notes/tools/ontario-street-sources.md</c>.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>An Ontario boulevard's width, m (#2242: London DSRM's local and collector sections, about 2 m; see StreetPlanner.Boulevard).</summary>
    private const double OntarioBoulevard = 2.0;

    /// <summary>A written car street of the block: its final pieces in order, what it is, its name and limits.</summary>
    internal sealed record StreetLine(List<RoadSegment> Pieces, RoadClass Class, sbyte OneWay, bool Divided, string? Name,
        int SpeedFwd, int SpeedBwd, int StartNode, int EndNode, bool StartsAtJunction, bool EndsAtJunction);

    /// <summary>The region's street names by way key (<c>osm_names.tsv</c>, #2242) and its mapped furniture on the plane.</summary>
    public sealed class StreetData
    {
        public Dictionary<string, string> Names { get; } = new(StringComparer.Ordinal);
        public List<(string Kind, Vec2 At)> Furniture { get; } = [];
        public string? FurnitureCrs { get; set; }

        /// <summary>Reads both files beside the overlay; null when neither is there (every Swiss region).</summary>
        public static StreetData? TryLoad(string dir)
        {
            string names = Path.Combine(dir, "osm_names.tsv"), furniture = Path.Combine(dir, "osm_furniture.tsv");
            if (!File.Exists(names) && !File.Exists(furniture)) return null;
            var d = new StreetData();
            if (File.Exists(names))
                foreach (var line in File.ReadLines(names))
                {
                    if (line.StartsWith('#') || line.StartsWith("uuid\t", StringComparison.Ordinal)) continue;
                    int tab = line.IndexOf('\t');
                    if (tab > 0) d.Names[line[..tab]] = line[(tab + 1)..];
                }
            if (File.Exists(furniture))
                foreach (var line in File.ReadLines(furniture))
                {
                    if (line.StartsWith('#'))
                    {
                        int at = line.IndexOf("crs=", StringComparison.Ordinal);
                        if (at >= 0) d.FurnitureCrs = line[(at + 4)..].Split(' ')[0];
                        continue;
                    }
                    var c = line.Split('\t');
                    if (c.Length < 4 || c[0] == "kind") continue;
                    d.Furniture.Add((c[0], new Vec2(double.Parse(c[2], CultureInfo.InvariantCulture), double.Parse(c[3], CultureInfo.InvariantCulture))));
                }
            return d;
        }

        /// <summary>The furniture moved onto another plane (names need no moving).</summary>
        public StreetData Moved(Func<double, double, (double X, double Y)> onto)
        {
            var d = new StreetData { FurnitureCrs = null };
            foreach (var (k, v) in Names) d.Names[k] = v;
            foreach (var (kind, at) in Furniture) { var (x, y) = onto(at.X, at.Y); d.Furniture.Add((kind, new Vec2(x, y))); }
            return d;
        }
    }

    // ---- spacing and offsets (m) ----------------------------------------------------------------

    /// <summary>
    /// A wooden distribution line's span (utility practice 35-45 m, unverified for London) and a steel cobra head's spacing on an
    /// arterial (the GTA lighting tables' order, unverified) and on a local street.
    /// </summary>
    internal const double PoleSpacing = 40, ArterialLightSpacing = 40, LocalLightSpacing = 55;

    /// <summary>Hydrants at most 170 m apart along a watermain (London DSRM ch. 7 s. 7.8): one every 150 m.</summary>
    internal const double HydrantSpacing = 150;

    /// <summary>
    /// A pole's or hydrant's face this far behind the kerb (OTM Book 12 s. 5.6 p. 160: 0.6 m absolute minimum at 40-50 km/h
    /// with a curb).
    /// </summary>
    internal const double FurnitureOut = 0.6;

    /// <summary>Nothing of a street's own furniture this close to a junction end of its pieces (the signs' and crossings' room).</summary>
    internal const double JunctionClear = 15;

    /// <summary>A Rb-1 MAXIMUM sign 25-50 m downstream of an intersection on an urban arterial (OTM Book 5 s. 7, p. 64): 35 m.</summary>
    internal const double SpeedAfter = 35;

    /// <summary>A street at least this long gets its limit posted.</summary>
    internal const double SpeedMinLength = 100;

    /// <summary>A Rb-21 ONE WAY sign this far into the one-way street (Book 5 s. 9: not closer than 1.5 m to the intersecting road's edge).</summary>
    internal const double OneWayIn = 2.5;

    /// <summary>The two name blades' lower edges on their corner pole (Book 8 s. 8.3; Book 1B s. 12.3 with pedestrians: 2-3 m).</summary>
    internal const float BladeLower = 2.7f, BladeStep = 0.25f;

    /// <summary>How far along its street a name-blade pole may stand from the junction before the corner is given up (#2440).</summary>
    internal const double BladeMaxOut = 25;

    /// <summary>
    /// An old grid street (London's pre-1970 streets carry their utilities on wooden poles overhead; its post-war subdivisions are
    /// curved and buried): a local street whose pieces run this straight (chord over length) over at least <see cref="GridMinLength"/>.
    /// No building ages exist for London (ODB's are empty): straightness is the proxy, logged in the PR.
    /// </summary>
    internal const double GridStraightness = 0.985, GridMinLength = 80;

    /// <summary>An arterial: a road of this class or above, or a carriageway this wide.</summary>
    private static bool IsArterial(StreetLine s) => s.Class <= RoadClass.Major || s.Pieces.Average(p => p.Width) >= 11;

    /// <summary>
    /// The block's written car streets (#2242): each link's final pieces in the lines frame, its name (the way's, by its key)
    /// and its limits (the overlay's row in its middle). Built where the pieces are known; empty under a profile with no street look.
    /// </summary>
    private static void CollectStreetLines(RoadNetwork net, Dictionary<int, (RoadSegment, TileId, RoadSegment)> segmentOf,
        Dictionary<RoadSegment, List<RoadSegment>> finalPieces, OsmOverlayReader? overlay, StreetData? data, List<StreetLine> into)
    {
        if (Plane.Rules(BlockFrame.Lines).Street != StreetLook.Ontario) return;
        foreach (var (linkId, (segment, _, _)) in segmentOf.OrderBy(kv => kv.Key))
        {
            var link = net.Links[linkId];
            if (link.Tag is not Source source || !source.Line.Write || !PriorityPlanner.IsCarRoad(source.Segment.Class)) continue;
            if ((source.Segment.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) continue;
            if (source.Segment.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp) continue;
            var pieces = (finalPieces.TryGetValue(segment, out var f) && f.Count > 0 ? f : [segment])
                .Where(p => p.PointCount >= 2 && !p.Attributes.Has(RoadAttrFlags.InTransition)).ToList();
            if (pieces.Count == 0) continue;
            string? name = source.Key is { } k && data?.Names.TryGetValue(k.Uuid, out var n) == true ? n : null;
            int fwd = 0, bwd = 0;
            if (overlay is not null && source.Key is { } key && source.Plan.Length >= 2)
            {
                double m = key.FromM + source.AlongOf(source.Plan[source.Plan.Length / 2]);
                var row = overlay.AtEnd(key.Uuid, key.Part, m, true);
                (fwd, bwd) = (row?.MaxSpeed(true) ?? 0, row?.MaxSpeed(false) ?? 0);
            }
            into.Add(new StreetLine(pieces, source.Segment.Class, source.Line.OneWay, (source.Segment.Flags & RoadFlags.Divided) != 0,
                name, fwd, bwd, link.StartNode, link.EndNode, EndsAtJunction(net, link.StartNode), EndsAtJunction(net, link.EndNode)));
        }
    }

    /// <summary>Counts of what the pass placed (the network report's line).</summary>
    public sealed class StreetLookStats
    {
        public int Streets, WoodPoles, Lights, Hydrants, SpeedSigns, OneWaySigns, NamePoles, BusStopPoles, Bollards, Rejected, RampSigns, GuideSigns;

        /// <summary>Adds another run's counts (the cube stage's frames).</summary>
        public void Add(StreetLookStats o)
        {
            Streets += o.Streets; WoodPoles += o.WoodPoles; Lights += o.Lights; Hydrants += o.Hydrants; SpeedSigns += o.SpeedSigns;
            OneWaySigns += o.OneWaySigns; NamePoles += o.NamePoles; BusStopPoles += o.BusStopPoles; Bollards += o.Bollards; Rejected += o.Rejected;
            RampSigns += o.RampSigns; GuideSigns += o.GuideSigns;
        }

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"street look (#2242): {Streets:N0} streets, {WoodPoles:N0} wooden poles, {Lights:N0} steel lights, {Hydrants:N0} hydrants, "
            + $"{SpeedSigns:N0} MAXIMUM, {OneWaySigns:N0} ONE WAY, {NamePoles:N0} name poles, {BusStopPoles:N0} bus-stop poles, {Bollards:N0} bollards; "
            + $"{Rejected:N0} spots refused (a carriageway or a building)")
            + (RampSigns + GuideSigns > 0 ? string.Create(CultureInfo.InvariantCulture, $"; freeway (#2488): {RampSigns:N0} ramp signs, {GuideSigns:N0} guide signs") : "");
    }

    /// <summary>A point of a street's final pieces: where, which way the drawing runs there, the piece and how far along it.</summary>
    private readonly record struct StreetPoint(double X, double Y, double Z, double DirX, double DirZ, RoadSegment Piece, double T);

    /// <summary>
    /// Places the block's street look (#2242) into <paramref name="props"/>, the lines frame's: see the class summary.
    /// <paramref name="names"/> is the lines tile's name table the blades index.
    /// </summary>
    private static void PlaceStreetLook(List<StreetLine> streets, List<RoadSegment> allSegments, List<RoadJunction> junctions,
        List<RoadPointProp> props, List<string> names, StreetData? data, Footprints buildings, RulesProfile rules, StreetLookStats stats,
        IReadOnlyList<RoadTransition>? transitions = null)
    {
        if (streets.Count == 0) return;
        // the segments stop at the junction surfaces' edges: those surfaces are carriageway too (#2440)
        var clear = new CarriagewayIndex(allSegments, junctions, transitions);
        double west = Plane.West(BlockFrame.Lines), north = Plane.North(BlockFrame.Lines);
        bool Free(double x, double z, double radius)
        {
            if (!clear.IsClear(x, z, radius) || buildings.Contains(new Vec2(west + x, north - z))) { stats.Rejected++; return false; }
            foreach (var p in props)
                if (Math.Abs(p.X - x) < 1.2 && Math.Abs(p.Z - z) < 1.2) { stats.Rejected++; return false; }
            return true;
        }
        void Add(PointPropType type, byte variant, PropFlags flags, double x, double y, double z, double fx, double fz, float height) =>
            // heading about +Y, 0 = facing -Z: the front looks along (fx, fz) in the frame (x east, z south)
            props.Add(new RoadPointProp(type, variant, flags, (float)x, (float)y, (float)z, (float)Math.Atan2(-fx, -fz), height));

        foreach (var s in streets)
        {
            stats.Streets++;
            var points = Walk(s.Pieces);
            double length = points[^1].T;
            double chord = Math.Sqrt(Sq(points[^1].X - points[0].X) + Sq(points[^1].Z - points[0].Z));
            bool arterial = IsArterial(s);
            bool grid = !arterial && length >= GridMinLength && chord / length >= GridStraightness;
            double from = s.StartsAtJunction ? JunctionClear : 0, to = s.EndsAtJunction ? length - JunctionClear : length;

            // poles and lights: on the grid's wooden poles (left of the drawing, the lines on them), else steel on the right
            double spacing = grid ? PoleSpacing : arterial ? ArterialLightSpacing : LocalLightSpacing;
            int k = 0;
            bool wired = false;
            for (double along = from + spacing * 0.5; along <= to; along += spacing, k++)
            {
                bool right = !grid;
                if (Spot(points, along, right, FurnitureOut + 0.15) is not { } at || !Free(at.X, at.Z, 0.4)) { wired = false; continue; }
                if (grid)
                {
                    byte v = (byte)((k % 2 == 1 ? StreetPieces.WoodPoleLight : StreetPieces.WoodPole) | (wired ? StreetPieces.Wired : 0));
                    Add(PointPropType.StreetFurniture, v, PropFlags.Solid, at.X, at.Y, at.Z, at.InX, at.InZ, 10.4f);
                    stats.WoodPoles++;
                    wired = true;
                }
                else
                {
                    Add(PointPropType.StreetFurniture, StreetPieces.LightSingle, PropFlags.Solid, at.X, at.Y, at.Z, at.InX, at.InZ, 9.1f);
                    stats.Lights++;
                }
            }
            // a two-way arterial wide enough lights its far side too, staggered
            if (arterial && s.OneWay == 0 && s.Pieces.Average(p => p.Width) >= 13)
                for (double along = from + spacing; along <= to; along += spacing)
                    if (Spot(points, along, false, FurnitureOut + 0.15) is { } at && Free(at.X, at.Z, 0.4))
                    {
                        Add(PointPropType.StreetFurniture, StreetPieces.LightSingle, PropFlags.Solid, at.X, at.Y, at.Z, at.InX, at.InZ, 9.1f);
                        stats.Lights++;
                    }
            // hydrants on the right, between the poles
            for (double along = from + HydrantSpacing * 0.5 + 5; along <= to; along += HydrantSpacing)
                if (Spot(points, along, true, FurnitureOut + 0.3) is { } at && Free(at.X, at.Z, 0.3))
                {
                    Add(PointPropType.StreetFurniture, StreetPieces.Hydrant, PropFlags.Solid, at.X, at.Y, at.Z, at.InX, at.InZ, 0.8f);
                    stats.Hydrants++;
                }

            // MAXIMUM where posted: past each junction, on the departing drivers' right, facing them
            bool posted = arterial || (s.SpeedFwd > 0 && s.SpeedFwd != rules.Speeds.Urban) || (s.SpeedBwd > 0 && s.SpeedBwd != rules.Speeds.Urban);
            if (posted && length >= SpeedMinLength)
            {
                if (s.StartsAtJunction && s.OneWay >= 0 && s.SpeedFwd > 0 && Spot(points, SpeedAfter, true, FurnitureOut + 0.3) is { } a && Free(a.X, a.Z, 0.3))
                {
                    byte v = OtmSigns.Speed(s.SpeedFwd);
                    Add(PointPropType.OtmSign, v, PropFlags.Solid, a.X, a.Y, a.Z, -a.DirX, -a.DirZ, OtmSigns.Height(v));
                    stats.SpeedSigns++;
                }
                if (s.EndsAtJunction && s.OneWay <= 0 && s.SpeedBwd > 0 && Spot(points, length - SpeedAfter, false, FurnitureOut + 0.3) is { } b && Free(b.X, b.Z, 0.3))
                {
                    byte v = OtmSigns.Speed(s.SpeedBwd);
                    Add(PointPropType.OtmSign, v, PropFlags.Solid, b.X, b.Y, b.Z, b.DirX, b.DirZ, OtmSigns.Height(v));
                    stats.SpeedSigns++;
                }
            }

            // ONE WAY: at each junction end of a one-way street, a sign on each side facing the cross street's drivers there
            if (s.OneWay != 0 && !s.Divided)
                foreach (var (atEnd, isJunction) in (ReadOnlySpan<(bool, bool)>)[(false, s.StartsAtJunction), (true, s.EndsAtJunction)])
                {
                    if (!isJunction || length < 2 * OneWayIn) continue;
                    foreach (bool right in (ReadOnlySpan<bool>)[true, false])
                    {
                        if (Spot(points, atEnd ? length - OneWayIn : OneWayIn, right, FurnitureOut + 0.3) is not { } c || !Free(c.X, c.Z, 0.3)) continue;
                        // the plate faces out from the street on its side (-In); its arrow along the traffic, as the viewer sees it
                        double fx = -c.InX, fz = -c.InZ;
                        var v = (byte)OneWayArrow(fx, fz, c.DirX * s.OneWay, c.DirZ * s.OneWay);
                        Add(PointPropType.OtmSign, v, PropFlags.Solid, c.X, c.Y, c.Z, fx, fz, OtmSigns.Height(v));
                        stats.OneWaySigns++;
                    }
                }
        }

        NameBlades(streets, props, names, Free, stats);
        if (data is not null) MappedFurniture(streets, props, data, west, north, Free, stats);
    }

    /// <summary>
    /// A green blade for each of two differently named streets meeting at a junction (OTM Book 8 s. 8.3: one quadrant), on one
    /// pole at the corner between them, each blade along its own street (the plate faces across it), the second above the first.
    /// </summary>
    private static void NameBlades(List<StreetLine> streets, List<RoadPointProp> props, List<string> names, Func<double, double, double, bool> free,
        StreetLookStats stats)
    {
        var ends = new SortedDictionary<int, List<(StreetLine Line, bool AtEnd)>>();
        foreach (var s in streets)
        {
            if (s.Name is null) continue;
            if (s.StartsAtJunction) (ends.TryGetValue(s.StartNode, out var a) ? a : ends[s.StartNode] = []).Add((s, false));
            if (s.EndsAtJunction) (ends.TryGetValue(s.EndNode, out var b) ? b : ends[s.EndNode] = []).Add((s, true));
        }
        foreach (var (_, list) in ends)
        {
            var first = list[0];
            var second = list.FirstOrDefault(e => e.Line.Name != first.Line.Name);
            if (second.Line is null) continue;
            var pa = Walk(first.Line.Pieces);
            var pb = Walk(second.Line.Pieces);
            // the end points and the outward directions of both streets
            var (ea, ua) = EndOf(pa, first.AtEnd);
            var (eb, ub) = EndOf(pb, second.AtEnd);
            if (NameBladeCorner(ea.X, ea.Z, ua.X, ua.Z, eb.X, eb.Z, ub.X, ub.Z, HalfOf(first.Line), HalfOf(second.Line)) is not { } corner
                || !free(corner.X, corner.Z, 0.3)) continue;
            var (x, z, px, pz) = corner;
            double y = ea.Y + KerbOf(first.AtEnd ? first.Line.Pieces[^1] : first.Line.Pieces[0]);
            int ia = NameIndex(names, first.Line.Name!), ib = NameIndex(names, second.Line.Name!);
            var blade = (byte)OtmSignKind.StreetName;
            // each blade along its street: its plate faces across it
            props.Add(new RoadPointProp(PointPropType.OtmSign, blade, OtmSigns.Named(PropFlags.Solid, ia), (float)x, (float)y, (float)z,
                (float)Math.Atan2(-px, -pz), BladeLower + OtmSigns.BladeHeight));
            double qx = -ub.Z, qz = ub.X;
            props.Add(new RoadPointProp(PointPropType.OtmSign, blade, OtmSigns.Named(PropFlags.None, ib), (float)x, (float)y, (float)z,
                (float)Math.Atan2(-qx, -qz), BladeLower + BladeStep + OtmSigns.BladeHeight));
            stats.NamePoles++;
        }
    }

    /// <summary>
    /// A name-blade pole's corner between street a and street b at their junction (#2440): beside a past its half width, on b's
    /// side, and out along a until it is past b's half too (a fixed step left it in a wide cross street's lanes). Each street is
    /// its end point and its outward direction; null where the streets run straight on or no spot within
    /// <see cref="BladeMaxOut"/> clears b. Returns the spot and a's perpendicular toward b.
    /// </summary>
    public static (double X, double Z, double PX, double PZ)? NameBladeCorner(double ax, double az, double uax, double uaz,
        double bx, double bz, double ubx, double ubz, double halfA, double halfB)
    {
        double side = Math.Sign(uax * ubz - uaz * ubx);
        if (side == 0) return null;
        // the perpendicular of a toward b
        double px = -uaz * side, pz = uax * side;
        if (px * ubx + pz * ubz < 0) { px = -px; pz = -pz; }
        double across = halfA + FurnitureOut + 0.3, needB = halfB + FurnitureOut + 0.3;
        for (double along = FurnitureOut + 1.0; along <= BladeMaxOut; along += 0.25)
        {
            double x = ax + uax * along + px * across, z = az + uaz * along + pz * across;
            if (Math.Abs(ubx * (z - bz) - ubz * (x - bx)) >= needB) return (x, z, px, pz);
        }
        return null;
    }

    private static int NameIndex(List<string> names, string name)
    {
        int i = names.IndexOf(name);
        if (i >= 0) return i;
        names.Add(name);
        return names.Count - 1;
    }

    /// <summary>
    /// OSM's mapped bus stops and bollards (#2242): a bus-stop pole behind the kerb of the nearest street on the stop's side where
    /// no timetabled stop (<see cref="PointPropType.BusStop"/>) stands within 25 m; a bollard where it is mapped, off the carriageways.
    /// </summary>
    private static void MappedFurniture(List<StreetLine> streets, List<RoadPointProp> props, StreetData data, double west, double north,
        Func<double, double, double, bool> free, StreetLookStats stats)
    {
        var all = streets.Select(s => (Line: s, Points: Walk(s.Pieces))).ToList();
        foreach (var (kind, at) in data.Furniture)
        {
            double x = at.X - west, z = north - at.Y;
            // the nearest street centreline within 25 m
            (StreetPoint P, double D, double Side, int Line)? best = null;
            for (int li = 0; li < all.Count; li++)
            {
                var pts = all[li].Points;
                for (int i = 0; i + 1 < pts.Count; i++)
                {
                    var a = pts[i];
                    var b = pts[i + 1];
                    double dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
                    if (l2 < 1e-9) continue;
                    double t = Math.Clamp(((x - a.X) * dx + (z - a.Z) * dz) / l2, 0, 1);
                    double fx = a.X + dx * t, fz = a.Z + dz * t, d = Math.Sqrt(Sq(x - fx) + Sq(z - fz));
                    if (d > 25 || best is { } bb && d >= bb.D) continue;
                    // which side of the drawing the node lies on: right is (-dz, dx) in the frame (x east, z south)
                    double side = (x - fx) * -dz + (z - fz) * dx;
                    best = (a with { X = fx, Y = a.Y + (b.Y - a.Y) * t, Z = fz, T = a.T + Math.Sqrt(l2) * t }, d, side, li);
                }
            }
            if (best is not { } near) continue;
            if (kind == "bus_stop")
            {
                if (props.Any(p => p.Type == PointPropType.BusStop && Sq(p.X - x) + Sq(p.Z - z) < 25 * 25)) continue;
                if (Spot(all[near.Line].Points, near.P.T, near.Side > 0, FurnitureOut + 0.2) is not { } s || !free(s.X, s.Z, 0.3)) continue;
                props.Add(new RoadPointProp(PointPropType.StreetFurniture, StreetPieces.BusStopPole, PropFlags.Solid, (float)s.X, (float)s.Y, (float)s.Z,
                    (float)Math.Atan2(-s.InX, -s.InZ), 2.8f));
                stats.BusStopPoles++;
            }
            else if (kind == "bollard" && near.D > HalfOf(all[near.Line].Line) + 0.5 && free(x, z, 0.2))
            {
                props.Add(new RoadPointProp(PointPropType.StreetFurniture, StreetPieces.Bollard, PropFlags.Solid, (float)x, (float)(near.P.Y + KerbOf(near.P.Piece)),
                    (float)z, (float)Math.Atan2(near.P.DirX, near.P.DirZ), 1.0f));
                stats.Bollards++;
            }
        }
    }

    // ---- geometry on the pieces -----------------------------------------------------------------



    /// <summary>A street's pieces as one run of points with the distance along from its first point.</summary>
    private static List<StreetPoint> Walk(List<RoadSegment> pieces)
    {
        var points = new List<StreetPoint>();
        double t = 0;
        foreach (var piece in pieces)
        {
            var p = piece.Points;
            for (int i = 0; i < piece.PointCount; i++)
            {
                double x = p[i * 3], y = p[i * 3 + 1], z = p[i * 3 + 2];
                if (points.Count > 0)
                {
                    var last = points[^1];
                    double d = Math.Sqrt(Sq(x - last.X) + Sq(z - last.Z));
                    if (d < 1e-6) continue;
                    t += d;
                }
                int j = Math.Min(i + 1, piece.PointCount - 1), h = j == i ? i - 1 : i;
                double dx = p[j * 3] - p[h * 3], dz = p[j * 3 + 2] - p[h * 3 + 2], l = Math.Sqrt(dx * dx + dz * dz);
                points.Add(new StreetPoint(x, y, z, l > 0 ? dx / l : 1, l > 0 ? dz / l : 0, piece, t));
            }
        }
        return points;
    }

    /// <summary>A spot beside the street: its foot (on the kerb), and the way back in to the street (<c>In</c>).</summary>
    private readonly record struct SideSpot(double X, double Y, double Z, double InX, double InZ, double DirX, double DirZ);

    /// <summary>
    /// The spot <paramref name="out_"/> behind the kerb at <paramref name="along"/>, on the drawing's right or left; null past either end.
    /// </summary>
    /// <summary>
    /// The ONE WAY plate whose arrow points along the traffic (<paramref name="tx"/>, <paramref name="tz"/>) as a viewer in front
    /// of a plate facing (<paramref name="fx"/>, <paramref name="fz"/>) sees it, in the frame (x east, z south). The viewer looks
    /// along -front, so their right is (fz, -fx), the game's sign frame (<c>RoadSignBuilder.Frame</c>). #2438: this was
    /// (-fz, fx), their left, and every Ontario ONE WAY arrow pointed against the traffic (Queens Avenue in London).
    /// </summary>
    public static OtmSignKind OneWayArrow(double fx, double fz, double tx, double tz) =>
        tx * fz - tz * fx > 0 ? OtmSignKind.OneWayRight : OtmSignKind.OneWayLeft;

    private static SideSpot? Spot(List<StreetPoint> points, double along, bool right, double out_)
    {
        if (points.Count < 2 || along < 0 || along > points[^1].T) return null;
        int i = 1;
        while (i < points.Count - 1 && points[i].T < along) i++;
        var a = points[i - 1];
        var b = points[i];
        double seg = b.T - a.T, f = seg > 1e-9 ? (along - a.T) / seg : 0;
        double dx = b.X - a.X, dz = b.Z - a.Z, l = Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-9) return null;
        dx /= l;
        dz /= l;
        // the drawing's right in the frame (x east, z south): (-dz, dx)
        double rx = -dz, rz = dx;
        if (!right) { rx = -rx; rz = -rz; }
        var piece = f < 0.5 ? a.Piece : b.Piece;
        var side = right ? piece.Attributes.Right : piece.Attributes.Left;
        double edge = piece.Width * 0.5 + side.EdgeLanes + Math.Max(side.ShiftStartCm, side.ShiftEndCm) / 100.0;
        double x = a.X + (b.X - a.X) * f, y = a.Y + (b.Y - a.Y) * f, z = a.Z + (b.Z - a.Z) * f;
        return new SideSpot(x + rx * (edge + out_), y + side.KerbCm / 100.0, z + rz * (edge + out_), -rx, -rz, dx, dz);
    }

    /// <summary>A street end's point and the direction out of the junction along the street.</summary>
    private static (StreetPoint At, (double X, double Z) Out) EndOf(List<StreetPoint> points, bool atEnd)
    {
        var at = atEnd ? points[^1] : points[0];
        // the direction a few metres in
        var into = atEnd ? points.LastOrDefault(p => at.T - p.T >= 5) : points.FirstOrDefault(p => p.T - at.T >= 5);
        if (into.Piece is null) into = atEnd ? points[0] : points[^1];
        double dx = into.X - at.X, dz = into.Z - at.Z, l = Math.Sqrt(dx * dx + dz * dz);
        return (at, l > 1e-9 ? (dx / l, dz / l) : (1, 0));
    }

    private static double HalfOf(StreetLine s) => s.Pieces.Average(p => p.Width) * 0.5;

    private static double KerbOf(RoadSegment piece) => Math.Max(piece.Attributes.Left.KerbCm, piece.Attributes.Right.KerbCm) / 100.0;

    /// <summary>
    /// The block's car carriageways on a 20 m grid: is a spot clear of every one (its half width and a margin)? A transition's
    /// piece (#2944) reaches on each side as far as the larger of that half width and its carriageway's edge there: a kerb-side
    /// pocket or a cross section wider than the street (the furniture's kerb line runs across it from the plain pieces either
    /// side) is no clear ground.
    /// </summary>
    public sealed class CarriagewayIndex
    {
        private const double Cell = 20;

        /// <summary>A transition's piece is cut into runs this long (m), each with its edges at both ends.</summary>
        private const double TransitionStep = 4;

        // each run of a carriageway: its ends, and how far it reaches left and right of its drawing at each end
        private readonly Dictionary<(int, int), List<(double AX, double AZ, double BX, double BZ, double LA, double RA, double LB, double RB)>> _cells = new();

        private readonly Dictionary<(int, int), List<(double AX, double AZ, double BX, double BZ, double CX, double CZ)>> _surfaces = new();

        public CarriagewayIndex(List<RoadSegment> segments, List<RoadJunction>? junctions = null, IReadOnlyList<RoadTransition>? transitions = null)
        {
            var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
            foreach (var t in transitions ?? []) if (t.Strips.Count > 0) transitionOf.TryAdd(t.Segment, t);
            // the junction surfaces' triangles (ground level, car roads): a spot on or near one is in the junction
            foreach (var j in junctions ?? [])
            {
                if (j.Layer != 0 || !PriorityPlanner.IsCarRoad(j.Class)) continue;
                var v = j.Vertices;
                for (int t = 0; t + 2 < j.Indices.Length; t += 3)
                {
                    int a = j.Indices[t] * 3, b = j.Indices[t + 1] * 3, c = j.Indices[t + 2] * 3;
                    var tri = (v[a], v[a + 2], v[b], v[b + 2], v[c], v[c + 2]);
                    int x0 = (int)Math.Floor((Math.Min(tri.Item1, Math.Min(tri.Item3, tri.Item5)) - SurfaceReach) / Cell);
                    int x1 = (int)Math.Floor((Math.Max(tri.Item1, Math.Max(tri.Item3, tri.Item5)) + SurfaceReach) / Cell);
                    int z0 = (int)Math.Floor((Math.Min(tri.Item2, Math.Min(tri.Item4, tri.Item6)) - SurfaceReach) / Cell);
                    int z1 = (int)Math.Floor((Math.Max(tri.Item2, Math.Max(tri.Item4, tri.Item6)) + SurfaceReach) / Cell);
                    for (int cx = x0; cx <= x1; cx++)
                        for (int cz = z0; cz <= z1; cz++)
                            (_surfaces.TryGetValue((cx, cz), out var l) ? l : _surfaces[(cx, cz)] = []).Add(tri);
                }
            }
            foreach (var s in segments)
            {
                if (!PriorityPlanner.IsCarRoad(s.Class) || s.PointCount < 2) continue;
                double half = s.Width * 0.5 + Math.Max(s.Attributes.Left.EdgeLanes, s.Attributes.Right.EdgeLanes);
                var p = s.Points;
                var tr = transitionOf.GetValueOrDefault(s);
                // (the transition's stations are plan metres along the segment from its first point)
                (double L, double R) Reach(double station)
                {
                    if (tr is null) return (half, half);
                    var (left, right) = tr.CarriagewayAt(Math.Clamp(station, 0, tr.Stations[^1]));
                    return (Math.Max(half, -left), Math.Max(half, right));
                }
                double along = 0;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    double ax = p[i * 3], az = p[i * 3 + 2], bx = p[i * 3 + 3], bz = p[i * 3 + 5];
                    double length = Math.Sqrt(Sq(bx - ax) + Sq(bz - az));
                    int runs = tr is null ? 1 : Math.Max(1, (int)Math.Ceiling(length / TransitionStep));
                    for (int r = 0; r < runs; r++)
                    {
                        double f0 = (double)r / runs, f1 = (double)(r + 1) / runs;
                        double x0r = ax + (bx - ax) * f0, z0r = az + (bz - az) * f0, x1r = ax + (bx - ax) * f1, z1r = az + (bz - az) * f1;
                        var (la, ra) = Reach(along + length * f0);
                        var (lb, rb) = Reach(along + length * f1);
                        double reach = Math.Max(Math.Max(la, ra), Math.Max(lb, rb));
                        int x0 = (int)Math.Floor((Math.Min(x0r, x1r) - reach) / Cell), x1 = (int)Math.Floor((Math.Max(x0r, x1r) + reach) / Cell);
                        int z0 = (int)Math.Floor((Math.Min(z0r, z1r) - reach) / Cell), z1 = (int)Math.Floor((Math.Max(z0r, z1r) + reach) / Cell);
                        for (int cx = x0; cx <= x1; cx++)
                            for (int cz = z0; cz <= z1; cz++)
                                (_cells.TryGetValue((cx, cz), out var l) ? l : _cells[(cx, cz)] = []).Add((x0r, z0r, x1r, z1r, la, ra, lb, rb));
                    }
                    along += length;
                }
            }
        }

        /// <summary>How far round a junction surface's edge a spot still counts as on it (m): the props' radii and a margin.</summary>
        private const double SurfaceReach = 1.5;

        public bool IsClear(double x, double z, double radius)
        {
            if (_surfaces.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var tris))
                foreach (var (ax, az, bx, bz, cx, cz) in tris)
                    if (TriangleDistance(x, z, ax, az, bx, bz, cx, cz) < Math.Min(radius + 0.2, SurfaceReach)) return false;
            if (!_cells.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list)) return true;
            foreach (var (ax, az, bx, bz, la, ra, lb, rb) in list)
            {
                double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
                double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
                double d = Math.Sqrt(Sq(x - ax - dx * t) + Sq(z - az - dz * t));
                // the drawing's right in the frame (x east, z south): (-dz, dx)
                bool right = (x - ax) * -dz + (z - az) * dx > 0;
                double reach = right ? ra + (rb - ra) * t : la + (lb - la) * t;
                if (d < reach + radius + 0.2) return false;
            }
            return true;
        }

        /// <summary>A point's distance to a triangle (0 inside it).</summary>
        internal static double TriangleDistance(double x, double z, double ax, double az, double bx, double bz, double cx, double cz)
        {
            double d1 = (x - bx) * (az - bz) - (ax - bx) * (z - bz);
            double d2 = (x - cx) * (bz - cz) - (bx - cx) * (z - cz);
            double d3 = (x - ax) * (cz - az) - (cx - ax) * (z - az);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            if (!(neg && pos)) return 0;
            return Math.Min(Edge(x, z, ax, az, bx, bz), Math.Min(Edge(x, z, bx, bz, cx, cz), Edge(x, z, cx, cz, ax, az)));
        }

        private static double Edge(double x, double z, double ax, double az, double bx, double bz)
        {
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
            return Math.Sqrt(Sq(x - ax - dx * t) + Sq(z - az - dz * t));
        }
    }
}
