namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using UnitSport.Terrain.Format;

/// <summary>
/// Reads <c>osm_overlay.tsv</c> (written by <c>TerrainPreprocessor --osm-overlay</c>, format in
/// docs/notes/tools/osm-overlay.md) and turns the rows covering a piece of a TLM line into v3
/// attributes. Every per-side and per-direction column is already in TLM drawing order.
/// <c>turn_lanes_fwd</c>/<c>turn_lanes_bwd</c> (#347) come parsed per lane (<see cref="TurnLanes"/>):
/// forward = traffic in TLM drawing order, each list left to right as its drivers see it.
/// <c>bicycle_lanes_fwd</c>/<c>bicycle_lanes_bwd</c> (v3, #854) are OSM's <c>bicycle:lanes</c> as they are, in the same order.
/// </summary>
public sealed class OsmOverlayReader
{
    public sealed record Row(double From, double To, string Highway, string OneWay, string Lanes,
        string LanesFwd, string LanesBwd, string Width, string SidewalkLeft, string SidewalkRight,
        string CyclewayLeft, string CyclewayRight, bool Roundabout, bool Tram,
        TurnMove[] TurnLanesFwd, TurnMove[] TurnLanesBwd, int MaxSpeedFwd = 0, int MaxSpeedBwd = 0,
        string BikeLanesFwd = "", string BikeLanesBwd = "", string DestFwd = "", string DestBwd = "", string DestLanesFwd = "", string DestLanesBwd = "",
        sbyte BusLeft = 0, sbyte BusRight = 0, bool TrolleyWire = false, ExplicitSection? Explicit = null,
        string ParkingLeft = "", string ParkingRight = "", RoadZone Zone = RoadZone.None,
        RoadPaving Paving = RoadPaving.Unknown)
    {
        /// <summary>A bus lane on either edge (#1107, v5).</summary>
        public bool HasBusLane => BusLeft != 0 || BusRight != 0;

        /// <summary>The road is for buses only (OSM <c>highway=busway</c>, #1107).</summary>
        public bool Busway => Highway == "busway";

        /// <summary>
        /// The destinations OSM signs for traffic in TLM drawing order (forward) or against it (#1110, v4): the way's (<c>destination</c>,
        /// <c>;</c> between them) and per lane (<c>destination:lanes</c>, <c>|</c> between lanes, left to right).
        /// </summary>
        public (string Way, string Lanes) Destinations(bool forward) => forward ? (DestFwd, DestLanesFwd) : (DestBwd, DestLanesBwd);

        /// <summary>The speed limit (km/h, #711) for traffic in TLM drawing order (forward) or against it, 0 where OSM has none.</summary>
        public int MaxSpeed(bool forward) => forward ? MaxSpeedFwd : MaxSpeedBwd;
    }

    private readonly Dictionary<(string Uuid, int Part), List<Row>> _rows = new();

    public int RowCount { get; private set; }

    public static OsmOverlayReader? TryLoad(string path) => File.Exists(path) ? Parse(File.ReadLines(path)) : null;

    /// <summary>The overlay from its file's lines (#2069: an in-memory region hands in the text it would have written).</summary>
    public static OsmOverlayReader Parse(IEnumerable<string> lines)
    {
        var reader = new OsmOverlayReader();
        foreach (var line in lines)
        {
            if (line.Length == 0 || line[0] == '#' || line.StartsWith("uuid\t", StringComparison.Ordinal)) continue;
            var c = line.Split('\t');
            if (c.Length < 20) continue;
            var key = (c[0], int.Parse(c[1], CultureInfo.InvariantCulture));
            if (!reader._rows.TryGetValue(key, out var list)) reader._rows[key] = list = new List<Row>();
            list.Add(new Row(D(c[2]), D(c[3]), c[6], c[7], c[8], c[9], c[10], c[11],
                c[12], c[13], c[14], c[15], c[18] == "1", c[19] == "1", TurnLanes.Parse(c[16]), TurnLanes.Parse(c[17]),
                c.Length > 21 ? Int(c[20]) : 0, c.Length > 21 ? Int(c[21]) : 0,   // v2: maxspeed_fwd, maxspeed_bwd (#711)
                c.Length > 23 ? c[22] : "", c.Length > 23 ? c[23] : "",   // v3: bicycle_lanes_fwd, bicycle_lanes_bwd (#854)
                c.Length > 27 ? c[24] : "", c.Length > 27 ? c[25] : "",   // v4: destination_fwd, destination_bwd (#1110; read since #1189)
                c.Length > 27 ? c[26] : "", c.Length > 27 ? c[27] : "",   // v4: destination_lanes_fwd, destination_lanes_bwd
                c.Length > 29 ? Travel(c[28]) : (sbyte)0, c.Length > 29 ? Travel(c[29]) : (sbyte)0,   // v5: bus_left, bus_right (#1107)
                c.Length > 30 && c[30] == "1",   // v6: trolley_wire (#1107)
                c.Length > 31 ? ExplicitSection.Parse(c[31]) : null,   // v7: profile, an explicit cross section (#2113, designs only)
                c.Length > 33 ? c[32] : "", c.Length > 33 ? c[33] : "",   // v8: parking_left, parking_right (#2258), TLM drawing order
                c.Length > 34 ? ZoneOf(c[34]) : RoadZone.None,   // v9: zone (#2523)
                c.Length > 35 ? PavingOf(c[35]) : RoadPaving.Unknown));   // v10: surface (#2282)
            reader.RowCount++;
        }
        return reader;
    }

    /// <summary>The overlay's <c>surface</c> column (#2282, <c>OsmSurface.Of</c>): <c>sett</c>, <c>paving</c>, <c>asphalt</c> or none.</summary>
    public static RoadPaving PavingOf(string s) => s switch
    {
        "sett" => RoadPaving.Setts, "paving" => RoadPaving.Paving, "asphalt" => RoadPaving.Asphalt, _ => RoadPaving.Unknown,
    };

    /// <summary>The overlay's <c>zone</c> column (#2523, <c>OsmSpeed.Zone</c>): <c>20</c>, <c>ped</c>, <c>30</c>, <c>50</c> or none.</summary>
    public static RoadZone ZoneOf(string s) => s switch
    {
        "20" => RoadZone.Encounter, "ped" => RoadZone.Pedestrian, "30" => RoadZone.Zone30, "50" => RoadZone.Urban50, _ => RoadZone.None,
    };

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>A bus lane column (#1107): <c>+</c> its buses run with TLM's drawing, <c>-</c> against it, empty none.</summary>
    private static sbyte Travel(string s) => s == "+" ? (sbyte)1 : s == "-" ? (sbyte)-1 : (sbyte)0;

    /// <summary>A bus lane's width (#1107): a car lane's in town (SN 640 201 for a bus, 3.0-3.25 m; OSM gives presence, not width).</summary>
    public const byte BusLaneDm = 30;

    /// <summary>
    /// The row overlapping [from, to] of the line the most, if it covers at least half of it.
    /// A segment gets one row: splitting segments where OSM changes is for the issues that need it.
    /// The rows of one road written span by span with its own cross section (a merged dual carriageway's, one row per span of its
    /// other side, or a design's) count together (#2876: London's Commissioners Rd E, 514 m in five spans, the longest 255 m, had no
    /// row at all, so its junction with Frontenac Rd lost its OSM lights); OSM ways along a swissTLM3D line, which carry none, do not.
    /// </summary>
    public Row? Best(string uuid, int part, double from, double to)
    {
        if (!_rows.TryGetValue((uuid, part), out var list)) return null;
        double length = Math.Max(to - from, 0.1);
        Row? best = null;
        double bestOverlap = 0, spans = 0;
        foreach (var row in list)
        {
            double overlap = Math.Min(to, row.To) - Math.Max(from, row.From);
            if (overlap > bestOverlap) { bestOverlap = overlap; best = row; }
            if (row.Explicit is not null && overlap > 0) spans += overlap;
        }
        return bestOverlap >= 0.5 * length || best?.Explicit is not null && spans >= 0.5 * length ? best : null;
    }

    /// <summary>
    /// The row at one end of a line (#700): OSM maps a widened approach as its own short way, which
    /// never covers half of the TLM line, so <see cref="Best"/> does not see it. The row overlapping
    /// the <paramref name="window"/> metres before <paramref name="m"/> (traffic arriving at it,
    /// <paramref name="towardEnd"/>) or after it the most; none where no row reaches that stretch.
    /// </summary>
    public Row? AtEnd(string uuid, int part, double m, bool towardEnd, double window = 12)
    {
        if (!_rows.TryGetValue((uuid, part), out var list)) return null;
        double from = towardEnd ? m - window : m, to = towardEnd ? m : m + window;
        Row? best = null;
        double bestOverlap = 0;
        foreach (var row in list)
        {
            double overlap = Math.Min(to, row.To) - Math.Max(from, row.From);
            if (overlap > bestOverlap) { bestOverlap = overlap; best = row; }
        }
        return best;
    }

    /// <summary>
    /// Folds a row into the attributes. OneWay is only taken where <paramref name="a"/> has none
    /// yet: the caller infers divided carriageways first, and TLM wins (the overlay already emptied
    /// OSM directions that contradict a divided line).
    /// </summary>
    public static RoadAttributes Apply(RoadAttributes a, Row row)
    {
        sbyte oneWay = a.OneWay != 0 ? a.OneWay
            : row.OneWay switch { "1" => (sbyte)1, "-1" => (sbyte)-1, _ => (sbyte)0 };

        int lanes = Int(row.Lanes), fwd = Int(row.LanesFwd), bwd = Int(row.LanesBwd);
        if (fwd == 0 && bwd == 0 && lanes > 0)
        {
            if (oneWay == 1) fwd = lanes;
            else if (oneWay == -1) bwd = lanes;
            else if (lanes % 2 == 0) fwd = bwd = lanes / 2;
        }

        ushort widthCm = a.WidthCm;
        if (double.TryParse(row.Width, NumberStyles.Float, CultureInfo.InvariantCulture, out double w) && w > 0)
            widthCm = (ushort)Math.Round(Math.Min(w, 600) * 100);

        var flags = a.Flags | RoadAttrFlags.Osm;
        if (row.Roundabout) flags |= RoadAttrFlags.Roundabout;
        if (row.Tram) flags |= RoadAttrFlags.Tram;

        var left = Side(a.Left, row.SidewalkLeft, row.CyclewayLeft);
        var right = Side(a.Right, row.SidewalkRight, row.CyclewayRight);
        // bus lanes (#1107): the network stage takes them out of the car lanes, or drops one with no room (BusLanePlanner)
        if (row.BusLeft != 0) left = left with { BusDm = BusLaneDm, BusTravel = row.BusLeft };
        if (row.BusRight != 0) right = right with { BusDm = BusLaneDm, BusTravel = row.BusRight };
        if (row.Busway) flags |= RoadAttrFlags.BusOnly;
        var more = a.More | (row.TrolleyWire ? RoadAttrFlags2.TrolleyWire : RoadAttrFlags2.None);
        // an explicit cross section (#2113): its strips are the sides, the width and the lanes, to the centimetre
        if (row.Explicit is { } x)
        {
            (left, right) = (x.Side(right: false), x.Side(right: true));
            widthCm = (ushort)Math.Round(x.CarriagewayWidth * 100);
            (fwd, bwd) = (x.LanesForward, x.LanesBackward);
        }

        // Placeholder until #119 measures facades: a street is where OSM maps a sidewalk or tags
        // the way as a residential street.
        if (left.SidewalkDm > 0 || right.SidewalkDm > 0
            || row.Highway is "residential" or "living_street" or "pedestrian")
            flags |= RoadAttrFlags.Urban;

        return a with
        {
            Flags = flags, OneWay = oneWay,
            LanesForward = (byte)Math.Min(fwd, 15), LanesBackward = (byte)Math.Min(bwd, 15),
            WidthCm = widthCm, Left = left, Right = right, More = more, Explicit = row.Explicit ?? a.Explicit,
            // the signed zone and the limits (#2523), in TLM drawing order as the row is
            Zone = row.Zone != RoadZone.None ? row.Zone : a.Zone,
            // what it is paved with (#2282)
            Paving = row.Paving != RoadPaving.Unknown ? row.Paving : a.Paving,
            SpeedForward = row.MaxSpeedFwd is > 0 and < 256 ? (byte)row.MaxSpeedFwd : a.SpeedForward,
            SpeedBackward = row.MaxSpeedBwd is > 0 and < 256 ? (byte)row.MaxSpeedBwd : a.SpeedBackward,
        };
    }

    private static RoadSide Side(RoadSide side, string sidewalk, string cycleway)
    {
        // OSM gives presence, not width: 1.5 m sidewalk (#119's minimum), 1.5 m lane, 2 m track
        if (sidewalk is "yes" or "both") side = side with { SidewalkDm = 15 };
        return cycleway switch
        {
            "lane" or "opposite_lane" => side with { Bike = BikeKind.Lane, BikeDm = 15 },
            "track" or "opposite_track" => side with { Bike = BikeKind.Track, BikeDm = 20 },
            "shared_lane" or "share_busway" => side with { Bike = BikeKind.Shared, BikeDm = 0 },
            _ => side,
        };
    }

    private static int Int(string s) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
}
