namespace UnitSport.Tools.RoadGen.Network;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;

/// <summary>
/// Kerbside parking (#2258, Street life S4 of #2250): which urban streets get a parking strip along a kerb, on which side, how
/// deep, and what is left of the sidewalk. The street then carries an explicit cross section (#2113) built from its rule section
/// with the strips added, so the junction planner widens its mouths over them (a parking lane is the kerb come out,
/// <c>MouthPlanner.KerbOut</c>), the street is written as its own <c>TRNS</c> section and painted by its strips, the lane graph
/// keeps out of the strips, and <c>TileRewriter.KerbParking</c> cuts every parking strip into bays for the car-park fleet.
///
/// <para>
/// Rules (docs/notes/tools/kerbside-parking.md): OSM's <c>parking:left|right|both</c> where mapped (overlay v8); else a municipal,
/// urban, at-grade two-way street of one lane each way or a one-way street of one lane, no bike, bus or tram lane, no roundabout,
/// at most 50 km/h, at least <see cref="MinLength"/> long, with room between kerb and facade for the strip and a
/// <see cref="StreetPlanner.MinSidewalk"/> sidewalk along <see cref="Share"/> of it, on a side a row of facades fronts
/// (<see cref="FrontShare"/>). One side in a quarter, both in a dense one (<see cref="BothSidesAt"/>); 45° bays on a wide street of a
/// dense centre. Outside a town (<see cref="UrbanField.Town"/>) only the village core's streets, on one side. Never on a federal or cantonal road (the
/// Hauptstrassen: SSV Art. 18/19 forbid stopping on many, and the towns keep their through roads clear), a bridge, in a tunnel,
/// on a square.
/// </para>
/// Pure: no Godot, no I/O; the measurements come from <see cref="StreetPlanner.Room"/>.
/// </summary>
public static class KerbParkingPlanner
{
    /// <summary>One side's rays, per station (see <see cref="StreetPlanner.Room"/>).</summary>
    public readonly record struct SideRoom(double[] Free, double[] Line, double[] Median, double[] Facade);

    /// <summary>
    /// A street's measured kerbs: stations along it (m), urban at each, the two sides, the settlement density at its middle, and the
    /// town measure there (<see cref="UrbanField.Town"/>: a town at <see cref="UrbanField.TownAt"/>, else a village).
    /// </summary>
    public sealed record Room(double[] Along, bool[] Urban, SideRoom Left, SideRoom Right, double Density, double Town = 1.0);

    public enum Layout : byte { None, Parallel, Angled, Perpendicular }

    /// <summary>A strip's depth by its bays (VSS 40 291): parallel 2.0 m, 45° 4.6 m, square 5.0 m.</summary>
    public const double ParallelDepth = 2.0, AngledDepth = 4.6, PerpendicularDepth = 5.0;

    /// <summary>A street shorter than this gets no strip: a junction's corner clearance at each end and two bays between.</summary>
    public const double MinLength = 30.0;

    /// <summary>The first and last metres are not measured: a crossing street's sidewalk and corner stand there.</summary>
    public const double EndSkip = 8.0;

    /// <summary>The share of the measured stations that must hold the strip and a sidewalk (the rest: a house corner, a gate).</summary>
    public const double Share = 0.9;

    /// <summary>The settlement density (<see cref="UrbanField"/>) from which a two-way street with room both sides parks on both.</summary>
    public const double BothSidesAt = 0.5;

    /// <summary>... and from which a wide street with the room for it gets 45° bays.</summary>
    public const double AngledAt = 0.55;

    /// <summary>
    /// The share of a side's measured stations that must have a facade within the rays' reach (15 m past the kerb) for that side to
    /// take a strip: a side along a park, a wood, a stream or a field has nothing to park for, whatever room it has (#2258 review).
    /// </summary>
    public const double FrontShare = 0.5;

    /// <summary>
    /// Outside a town (<see cref="UrbanField.TownAt"/>) marked bays are rare (a few near the centre, the shop, the church): only a
    /// street of the village's core, this dense, gets a strip, on one side, fronted along <see cref="VillageFrontShare"/> of it,
    /// and only one such street in <see cref="VillageOneIn"/> (hashed from its first point): the shop's, the church's, the rest
    /// unmarked.
    /// </summary>
    public const double VillageCoreAt = 0.95, VillageFrontShare = 0.8;
    public const int VillageOneIn = 3;

    /// <summary>A lane is widened to at least this where the strip goes in (<c>MouthPlanner.LaneMin</c>, VSS 40 201).</summary>
    public const double LaneMin = 2.75;

    /// <summary>The fastest street that takes a strip, km/h.</summary>
    public const int MaxSpeed = 50;

    /// <summary>What was decided: the section, each side's layout, and whether OSM said so.</summary>
    public sealed record Choice(ExplicitSection Section, Layout Left, Layout Right, bool FromOsm);

    /// <summary>A strip's layout read back from its depth (explicit design profiles included): under 3.5 m parallel, under 4.8 m 45°, else square.</summary>
    public static Layout OfDepth(double depth) => depth < 3.5 ? Layout.Parallel : depth < 4.8 ? Layout.Angled : Layout.Perpendicular;

    public static double DepthOf(Layout l) => l switch
    {
        Layout.Angled => AngledDepth,
        Layout.Perpendicular => PerpendicularDepth,
        Layout.Parallel => ParallelDepth,
        _ => 0,
    };

    /// <summary>
    /// OSM's <c>parking:&lt;side&gt;</c> (and the older <c>parking:lane:&lt;side&gt;</c>) as a layout: null where it says nothing,
    /// <see cref="Layout.None"/> where it says no parking (or parking apart from the street).
    /// </summary>
    public static Layout? FromOsm(string? tag) => tag switch
    {
        null or "" => null,
        "lane" or "parallel" or "street_side" or "on_kerb" or "half_on_kerb" or "painted_area_only" => Layout.Parallel,
        "diagonal" => Layout.Angled,
        "perpendicular" => Layout.Perpendicular,
        _ => Layout.None,   // no, separate, no_parking, no_stopping, fire_lane, marked (unknown shape: no)
    };

    /// <summary>Whether a street may take a strip at all (before measuring it).</summary>
    public static bool Candidate(RoadSegment seg, OsmOverlayReader.Row? row)
    {
        var a = seg.Attributes;
        if (a.Explicit is not null) return false;
        if (seg.Class is not (RoadClass.Road or RoadClass.Minor or RoadClass.Lane)) return false;
        if ((seg.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel | RoadFlags.Divided | RoadFlags.Ford | RoadFlags.Stairs)) != 0) return false;
        if (seg.Surface == RoadSurface.Natural) return false;
        if (a.Has(RoadAttrFlags.Roundabout) || a.Has(RoadAttrFlags.Tram) || a.Has(RoadAttrFlags.BusOnly)) return false;
        if (a.Has(RoadAttrFlags.OwnerFederal) || a.Has(RoadAttrFlags.OwnerCanton)) return false;
        if (a.Left.HasLane || a.Right.HasLane || a.Left.HasTrack || a.Right.HasTrack || a.Left.HasBusLane || a.Right.HasBusLane) return false;
        if (row is { } r && (r.Tram || r.Roundabout || r.HasBusLane || r.Explicit is not null)) return false;
        if (row is { } s && Math.Max(s.MaxSpeedFwd, s.MaxSpeedBwd) > MaxSpeed) return false;
        int fwd = a.LanesForward, bwd = a.LanesBackward;
        if (a.OneWay > 0) return fwd <= 1 && bwd == 0;
        if (a.OneWay < 0) return bwd <= 1 && fwd == 0;
        return fwd <= 1 && bwd <= 1;
    }

    /// <summary>
    /// The street's section with its parking strips, or null where it gets none. <paramref name="width"/> its carriageway (m),
    /// <paramref name="osmLeft"/>/<paramref name="osmRight"/> OSM's parking on each side of the drawing (empty: unmapped).
    /// <paramref name="key"/> a stable number of the street, for its ties.
    /// </summary>
    public static Choice? Plan(RoadSegment seg, float width, Room room, string? osmLeft, string? osmRight, (double E, double N)? start = null)
    {
        var a = seg.Attributes;
        int n = room.Along.Length;
        double length = room.Along[^1];
        if (length < MinLength || n < 3) return null;

        int lanes = a.OneWay != 0 ? 1 : 2;
        double carriageway = Math.Max(width, LaneMin * lanes);
        double extra = (carriageway - width) * 0.5;   // each side gives this to the lanes

        // urban along nearly all of it
        int measured = 0, urban = 0;
        for (int i = 0; i < n; i++)
        {
            if (room.Along[i] < EndSkip || room.Along[i] > length - EndSkip) continue;
            measured++;
            if (room.Urban[i]) urban++;
        }
        if (measured < 3 || urban < Share * measured) return null;

        double left = Avail(room, room.Left), right = Avail(room, room.Right);

        Layout? ol = FromOsm(osmLeft), or = FromOsm(osmRight);
        bool fromOsm = ol is not null || or is not null;
        Layout l, r;
        if (fromOsm)
        {
            // OSM maps it: trusted where the strip and a narrow sidewalk fit
            l = ol ?? Layout.None;
            r = or ?? Layout.None;
            if (l != Layout.None && left < extra + DepthOf(l) + StreetPlanner.NarrowSidewalk) l = Layout.None;
            if (r != Layout.None && right < extra + DepthOf(r) + StreetPlanner.NarrowSidewalk) r = Layout.None;
        }
        else
        {
            // a village: its core only, one side, well fronted; a town: any side a row of facades fronts
            bool town = room.Town >= UrbanField.TownAt;
            if (!town && (room.Density < VillageCoreAt || (start is { } at ? StreetHash(at.E, at.N) : StreetHash(seg)) % VillageOneIn != 0)) return null;
            double front = town ? FrontShare : VillageFrontShare;
            bool Fits(double room, Layout layout) => room >= extra + DepthOf(layout) + StreetPlanner.MinSidewalk;
            bool lOk = Fits(left, Layout.Parallel) && Fronted(room, room.Left) >= front;
            bool rOk = Fits(right, Layout.Parallel) && Fronted(room, room.Right) >= front;
            if (!lOk && !rOk) return null;
            if (town && a.OneWay == 0 && lOk && rOk && room.Density >= BothSidesAt) (l, r) = (Layout.Parallel, Layout.Parallel);
            else
            {
                // one side: the roomier; a tie to the right of the drawing
                bool rightSide = rOk && (!lOk || right >= left);
                (l, r) = rightSide ? (Layout.None, Layout.Parallel) : (Layout.Parallel, Layout.None);
            }
            // a wide street in a dense centre: 45° bays where they fit (Schrägparkierung)
            if (town && seg.Class == RoadClass.Road && room.Density >= AngledAt && length >= 2 * MinLength)
            {
                double wide = extra + AngledDepth + 2.0;
                if (r == Layout.Parallel && right >= wide) r = Layout.Angled;
                else if (l == Layout.Parallel && left >= wide) l = Layout.Angled;
            }
        }
        if (l == Layout.None && r == Layout.None) return null;

        // the sidewalks: what is left, as StreetPlanner sizes one (to the facade, else an ordinary one)
        double? Walk(double avail, Layout layout)
        {
            double rest = avail - extra - DepthOf(layout);
            double w = double.IsPositiveInfinity(rest) || rest > StreetPlanner.MaxSidewalk ? StreetPlanner.OpenSidewalk : rest;
            w = Math.Floor(w / StreetPlanner.WidthStep + 1e-9) * StreetPlanner.WidthStep;
            return w >= StreetPlanner.NarrowSidewalk ? w : null;
        }
        var walkL = Walk(left, l);
        var walkR = Walk(right, r);
        // a side with a strip has its sidewalk (the kerb comes out over the strip at a mouth); a side too narrow for lanes widened
        // into it is no street for this
        if (l != Layout.None && walkL is null || r != Layout.None && walkR is null) return null;
        if (left < extra || right < extra) return null;

        static int Cm(double m) => (int)Math.Round(m * 100);
        var strips = new List<ExplicitSection.Strip>();
        if (walkL is { } wl) strips.Add(new(StripKind.Sidewalk, Cm(wl)));
        if (l != Layout.None) strips.Add(new(StripKind.Parking, Cm(DepthOf(l))));
        int laneCm = Cm(carriageway / lanes);
        if (a.OneWay > 0) strips.Add(new(StripKind.CarLane, laneCm, 1));
        else if (a.OneWay < 0) strips.Add(new(StripKind.CarLane, laneCm, -1));
        else
        {
            strips.Add(new(StripKind.CarLane, laneCm, -1));
            strips.Add(new(StripKind.CarLane, laneCm, 1));
        }
        if (r != Layout.None) strips.Add(new(StripKind.Parking, Cm(DepthOf(r))));
        if (walkR is { } wr) strips.Add(new(StripKind.Sidewalk, Cm(wr)));
        return new Choice(new ExplicitSection(strips), l, r, fromOsm);
    }

    /// <summary>
    /// A street's own number, from its first point on the plane (LV95, to the decimetre; #2514): the same street rolls the same on
    /// every rebuild and in every block that plans it, whatever frame the block keeps its lines in.
    /// </summary>
    internal static uint StreetHash(double e, double n)
    {
        uint h = 2166136261;
        foreach (long v in new[] { (long)Math.Round(e * 10), (long)Math.Round(n * 10) })
            for (int b = 0; b < 8; b++) { h ^= (byte)(v >> (b * 8)); h *= 16777619; }
        return h;
    }

    /// <summary>A street's own number from its first point in its own frame (tile-local cm): for a street with no place on the plane.</summary>
    internal static uint StreetHash(RoadSegment seg)
    {
        uint h = 2166136261;
        for (int i = 0; i < 3 && i < seg.Points.Length; i++)
        {
            int v = (int)Math.Round(seg.Points[i] * 100);
            for (int b = 0; b < 4; b++) { h ^= (byte)(v >> (b * 8)); h *= 16777619; }
        }
        return h;
    }

    /// <summary>The share of the measured stations at which a facade stands on this side within the rays' reach.</summary>
    internal static double Fronted(Room room, SideRoom side)
    {
        double length = room.Along[^1];
        int measured = 0, fronted = 0;
        for (int i = 0; i < room.Along.Length; i++)
        {
            if (room.Along[i] < EndSkip || room.Along[i] > length - EndSkip) continue;
            measured++;
            if (!double.IsPositiveInfinity(side.Facade[i])) fronted++;
        }
        return measured == 0 ? 0 : (double)fronted / measured;
    }

    /// <summary>
    /// What one side holds beside the kerb along the street: the room (to a facade, before another line), the lowest of each station
    /// and its neighbours, at the (1 - <see cref="Share"/>) quantile of the measured stations; 0 where a parallel carriageway lies
    /// closer than any facade (a median) at too many of them.
    /// </summary>
    internal static double Avail(Room room, SideRoom side)
    {
        int n = room.Along.Length;
        double length = room.Along[^1];
        var values = new List<double>(n);
        for (int i = 0; i < n; i++)
        {
            if (room.Along[i] < EndSkip || room.Along[i] > length - EndSkip) continue;
            double v = double.PositiveInfinity;
            for (int k = Math.Max(0, i - 1); k <= Math.Min(n - 1, i + 1); k++)
            {
                double here = Math.Min(side.Free[k], side.Line[k] - StreetPlanner.LineClearance);
                if (side.Median[k] < side.Facade[k]) here = 0;
                v = Math.Min(v, here);
            }
            values.Add(v);
        }
        if (values.Count == 0) return 0;
        values.Sort();
        return values[(int)Math.Floor((1 - Share) * values.Count)];
    }
}
