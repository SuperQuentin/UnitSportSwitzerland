namespace UnitSport.Tools.RoadGen.TestRegion;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// The highway test network (#2324): the gantries' short motorway (#1189) carries on south through a parclo A4 with a 2+2 street, then
/// curves west into Perly (Geneva: the A1/A1a fork and the La Praille ramps, its two km tiles as a <see cref="PlaceFixture"/> moved
/// here by whole km) and joins its A1 at the place's east edge. Its tiles sit south of the junction rows; the rest of the rows it
/// adds are left out.
/// </summary>
public static partial class SignalTestRegion
{
    /// <summary>The parclo's centre: the street crosses the motorway (centreline E <see cref="GantryE"/>) here, on a bridge.</summary>
    public const double ParcloE = GantryE, ParcloN = 1319300;
    /// <summary>
    /// The parclo's two terminals (the street's only lights: the exit's T), where its loops leave the street (free, before the
    /// terminal from the bridge) and where its right-turn entrances do (free, before the terminal from outside), m from the axis.
    /// </summary>
    public const double TerminalX = 230, LoopX = 91, RightTurnX = 330;
    /// <summary>A ramp runs level with the motorway over this many metres from its node there (#2381): along the junction core and the gore.</summary>
    public const double RampLevelHold = 100;
    /// <summary>Perly's south-west km tile here, and the real one it comes from (the place moves by whole km: tiles keep their coordinates).</summary>
    public const int PerlyTileE = 2910, PerlyTileN = 1316, PerlyRealE = 2496, PerlyRealN = 1112;
    /// <summary>Where the A1 leaves Perly east (real LV95): its two carriageways' ends on the place's edge, out-bound and in-bound, and its heading in.</summary>
    private const double PerlyOutN = 1113250.9, PerlyInN = 1113252.8, PerlyEdgeE = 2497000, PerlyInHeadingDeg = 287;
    /// <summary>The street's deck over the motorway, m above the ground (4.5 m clearance, the deck, the crossfall).</summary>
    public const double ParcloRise = 7;
    /// <summary>The motorway's curve into Perly: its radius (m).</summary>
    private const double CurveR = 700;

    /// <summary>The km tiles the network adds (south of the junction rows), every other one of the area's new rows left out.</summary>
    private static readonly HashSet<(int E, int N)> HighwayTiles =
        [(PerlyTileE, PerlyTileN), (PerlyTileE, PerlyTileN + 1), (2911, 1317), (2912, 1317), (2912, 1318), (2911, 1319), (2912, 1319), (2913, 1319)];

    /// <summary>Whether a km tile of the area's rectangle is built: the junction rows' tiles, and the highway network's.</summary>
    public static bool IsRegionTile(int e, int n) =>
        n is >= JunctionRowsN and <= JunctionRowsLastN || IsOntarioTile(e, n) || HighwayTiles.Contains((e, n)) || TunnelTiles.Contains((e, n));

    /// <summary>
    /// Whether a km tile is one of Perly's (#2324): real data, its junctions as swissTLM3D and OSM have them, not designed to the
    /// region's rules; the region's checks of its designed junctions leave them out.
    /// </summary>
    public static bool IsPerlyTile(int e, int n) => e == PerlyTileE && n is PerlyTileN or PerlyTileN + 1;

    /// <summary>The first tile row of the junction rows (the area before #2324).</summary>
    public const int JunctionRowsN = 1320;

    /// <summary>The last tile row of the junction rows (the rail row, <see cref="RailN"/>); north of it, past two empty rows, the Ontario zone (#2482).</summary>
    public const int JunctionRowsLastN = 1324;

    /// <summary>The motorway's centreline from the parclo's north end to Perly: straight south, a <see cref="CurveR"/> curve right, straight into Perly.</summary>
    private static List<(double E, double N)> HighwayCentre(out int arcFrom, out int arcTo)
    {
        // the straight into Perly runs at the A1's heading there; the curve's start found so the line ends on the edge between the
        // two carriageways
        double inHeading = PerlyInHeadingDeg * Math.PI / 180, turn = inHeading - Math.PI;
        double endE = PerlyEdgeE + (PerlyTileE - PerlyRealE) * 1000.0, endN = (PerlyOutN + PerlyInN) / 2 + (PerlyTileN - PerlyRealN) * 1000.0;
        // after the arc (centre west of its start, turning right): (startE - R(1 - cos turn), startN - R sin turn); then L along the heading
        double dE = -CurveR * (1 - Math.Cos(turn)), dN = -CurveR * Math.Sin(turn);
        double L = (endE - (ParcloE + dE)) / Math.Sin(inHeading);
        double startN = endN - dN - L * Math.Cos(inHeading);
        var pts = new List<(double E, double N)>();
        // every 50 m, every 10 m where the carriageways part to the tunnel's tubes and back (#2515)
        var (zoneBottom, zoneTop) = TubeZone(1320005);
        for (double y = 1320005; y > startN + 1; y -= y <= zoneTop && y > zoneBottom ? 10 : 50) pts.Add((ParcloE, y));
        arcFrom = pts.Count;
        pts.Add((ParcloE, startN));
        int steps = 24;
        for (int i = 1; i <= steps; i++)
        {
            double a = turn * i / steps;
            pts.Add((ParcloE - CurveR * (1 - Math.Cos(a)), startN - CurveR * Math.Sin(a)));
        }
        arcTo = pts.Count - 1;
        pts.Add((endE, endN));
        return pts;
    }

    /// <summary>
    /// 25. The highway test network (#2324). The motorway (two carriageways, TLM richtungsgetrennt, drawn in their traffic's
    /// direction) from the gantries' stub south; a parclo A4 with a 2+2 cantonal street (#2372): only the exits meet lights, each
    /// arriving at its terminal's T (left and right). Everything leaving the street is free-flowing and leaves it before the
    /// terminal: the loop (the street's left onto the motorway) as a right turn between the bridge and the terminal, round 270
    /// degrees and under the deck; the diagonal right-turn entrance further out. The street on a bridge over the motorway, its
    /// approaches and the ramps' ends on embankments; then the curve into Perly, the carriageways closing from the stub's 24 m to
    /// Perly's 2 m.
    /// </summary>
    /// <param name="after">The carriageways' pieces the tunnel's portals cut off (#2515), added after every other line: the lines before
    /// them keep their places in the design, and the parclo's tiles their records' order.</param>
    private static void Highway(List<DesignRoad> lines, List<Junction> junctions, List<DesignHill> hills, List<DesignPlace> places, List<DesignRoad> after)
    {
        // the carriageways drawn as swissTLM3D draws them, 2.3 m apart (the cross-section planner spreads them to their median), but
        // the gantry stub's 24 m, met over the first 150 m
        const double ce = ParcloE, cn = ParcloN, stub = 12, half = CrossSectionPlanner.TlmHalfSeparation, rise = ParcloRise;
        const double tx = TerminalX, lx = LoopX, rx = RightTurnX, loopMerge = ParcloLoopMerge;
        const string Motorway = "Autobahn", Hls = "Hochleistungsstrasse", Bund = "Bund";
        (double E, double N) P(double x, double y) => (ce + x, cn + y);

        // ---- the carriageways: the centreline offset right of travel; closing to Perly's spacing along the curve
        var centre = HighwayCentre(out int arcFrom, out int arcTo);
        double perlyHalf = (PerlyInN - PerlyOutN) / 2;
        double Offset(int i)
        {
            if (i <= 3) { double t = i / 3.0; return stub + (half - stub) * t * t * (3 - 2 * t); }
            if (i < arcFrom) return half + (TubeHalf - half) * TubeShare(centre[i].N);   // apart in the tunnel's tubes (#2515)
            return i == arcFrom ? half : i >= arcTo ? perlyHalf : half + (perlyHalf - half) * (i - arcFrom) / (double)(arcTo - arcFrom);
        }
        List<(double E, double N)> Side(int sign)   // +1: right of the southbound drawing (west: the southbound carriageway), -1: east
        {
            var o = new List<(double E, double N)>();
            for (int i = 0; i < centre.Count; i++)
            {
                var a = centre[Math.Max(0, i - 1)];
                var b = centre[Math.Min(centre.Count - 1, i + 1)];
                double dx = b.E - a.E, dy = b.N - a.N, l = Math.Sqrt(dx * dx + dy * dy);
                // right of travel (southbound): the heading turned clockwise, (dy, -dx) / l
                double nx = dy / l, ny = -dx / l, off = Offset(i) * sign;
                o.Add((centre[i].E + nx * off, centre[i].N + ny * off));
            }
            return o;
        }
        double perlyShift = (PerlyTileN - PerlyRealN) * 1000.0, perlyEdge = PerlyEdgeE + (PerlyTileE - PerlyRealE) * 1000.0;
        var south = Side(+1);   // southbound, then in-bound to Perly: the north one at the edge
        south[0] = (ce - stub, 1320005);
        south[^1] = (perlyEdge, PerlyInN + perlyShift);
        var north = Side(-1);
        north.Reverse();        // northbound: from Perly's out-bound end
        north[0] = (perlyEdge, PerlyOutN + perlyShift);
        north[^1] = (ce + stub, 1320005);

        // nodes along the carriageways: the ramps' diverges and merges (N), cut where they fall
        // and the tunnel's portals (#2515): a piece of the ramps' numbering cut there is lettered on (HS3, HS3a in the tunnel, HS3b)
        var (portalS, portalN) = MotorwayPortalsN;
        void Carriageway(string id, List<(double E, double N)> line, double[] cutsN, bool southbound)
        {
            var pieces = new List<List<(double E, double N)>> { new() { line[0] } };
            var portals = new HashSet<double> { portalS, portalN };
            cutsN = [.. cutsN, portalS, portalN];
            var cuts = new Queue<double>(southbound ? cutsN.OrderByDescending(c => c) : cutsN.OrderBy(c => c));
            var names = new List<string>();
            int k = 0, sub = 0;
            for (int i = 1; i < line.Count; i++)
            {
                var (a, b) = (line[i - 1], line[i]);
                while (cuts.Count > 0 && (southbound ? b.N < cuts.Peek() && a.N >= cuts.Peek() : b.N > cuts.Peek() && a.N <= cuts.Peek()))
                {
                    double c = cuts.Dequeue(), t = (c - a.N) / (b.N - a.N);
                    var p = (a.E + (b.E - a.E) * t, c);
                    pieces[^1].Add(p);
                    pieces.Add(new() { p });
                    names.Add(sub == 0 ? $"{id}{k}" : $"{id}{k}{(char)('a' + sub - 1)}");
                    if (portals.Contains(c)) sub++; else (k, sub) = (k + 1, 0);
                }
                pieces[^1].Add(b);
            }
            names.Add(sub == 0 ? $"{id}{k}" : $"{id}{k}{(char)('a' + sub - 1)}");
            for (int q = 0; q < pieces.Count; q++)
            {
                double midN = (pieces[q][0].N + pieces[q][^1].N) / 2;
                bool tunnel = midN > portalS && midN < portalN;
                (char.IsLetter(names[q][^1]) ? after : lines)
                    .Add(Line(names[q], Motorway, Hls, Bund, [.. pieces[q]], "motorway", Divided: true, Structure: tunnel ? "Tunnel" : null));
            }
        }
        // the ramps meet the carriageways at these N: exits and diagonal entrances 500 m either side, the loops past the street
        Carriageway("HS", south, [cn + 500, cn - loopMerge, cn - 500], southbound: true);
        Carriageway("HN", north, [cn - 500, cn + loopMerge, cn + 500], southbound: false);

        // ---- the street: 2+2, a bridge over the motorway, level on its embankments out past the right turns, down to the ground;
        // cut at the deck's ends, the terminals and the right turns. Eastbound is the street's drawing direction
        const double level = rx + 50, foot = level + 150;   // 150 m at 4.7 %
        void Street(string id, double x0, double x1, string? structure = null, params DesignStretch[] rows) =>
            lines.Add(Line(id, "10m Strasse", "Durchgangsstrasse", "Kanton", [P(x0, 0), P(x1, 0)], "primary", Rows: [.. rows],
                Structure: structure, Rise: [rise, rise]));
        DesignStretch Four(double length) => Row(0, length, Lanes: "4");
        lines.Add(Line("PSW", "10m Strasse", "Durchgangsstrasse", "Kanton", [P(-foot - 320, 0), P(-foot, 0), P(-level, 0), P(-rx, 0)], "primary",
            Rows: [Four(foot + 320 - rx)], Rise: [0, 0, rise, rise]));
        // the terminals take no turn of the street's: through and through, both ways
        Street("PS1", -rx, -tx, null, Row(0, rx - tx, Lanes: "4", LanesFwd: "2", LanesBwd: "2", TurnFwd: "through|through"));
        Street("PS2", -tx, -lx, null, Row(0, tx - lx, Lanes: "4", LanesFwd: "2", LanesBwd: "2", TurnBwd: "through|through"));
        // toward the west loop westbound: the right lane into it as well
        Street("PS3", -lx, -50, null, Row(0, lx - 50, Lanes: "4", LanesFwd: "2", LanesBwd: "2", TurnBwd: "through|through;right"));
        Street("PSB", -50, 50, "Bruecke", Four(100));
        // toward the east loop eastbound: likewise
        Street("PS4", 50, lx, null, Row(0, lx - 50, Lanes: "4", LanesFwd: "2", LanesBwd: "2", TurnFwd: "through|through;right"));
        Street("PS5", lx, tx, null, Row(0, tx - lx, Lanes: "4", LanesFwd: "2", LanesBwd: "2", TurnFwd: "through|through"));
        Street("PS6", tx, rx, null, Row(0, rx - tx, Lanes: "4", LanesFwd: "2", LanesBwd: "2", TurnBwd: "through|through"));
        lines.Add(Line("PSE", "10m Strasse", "Durchgangsstrasse", "Kanton", [P(rx, 0), P(level, 0), P(foot, 0), P(foot + 320, 0)], "primary",
            Rows: [Four(foot + 320 - rx)], Rise: [rise, rise, 0, 0]));

        // ---- the ramps (DesignRamp), each from the motorway's level to the street's
        (double X, double Y)[] Turned(IEnumerable<(double X, double Y)> pts) => [.. pts.Select(p => (-p.X, -p.Y))];   // half round
        void Ramp(string id, string cls, (double X, double Y)[] pts, bool exit, double graded = 0) =>
            DesignRamp(lines, id, cls, [.. pts.Select(p => P(p.X, p.Y))], exit, rise, graded);
        var (exitSE, loopSE, loopGraded, rightNE) = ParcloQuadrant(half);
        Ramp("XSE", "Ausfahrt", exitSE, exit: true);
        Ramp("LSE", "Einfahrt", [.. loopSE], exit: false, graded: loopGraded);
        Ramp("ENE", "Einfahrt", [.. rightNE], exit: false);
        // the west side: the same turned half round (the southbound exit and the westbound street's loop at the west terminal, the
        // eastbound street's right turn south)
        Ramp("XNW", "Ausfahrt", Turned(exitSE), exit: true);
        Ramp("LNW", "Einfahrt", Turned(loopSE), exit: false, graded: loopGraded);
        Ramp("ESW", "Einfahrt", Turned(rightNE), exit: false);

        // the terminals at lights: T's of the street and the exit
        static Dictionary<string, string?> Open() => new() { ["W"] = null, ["E"] = null, ["S"] = null, ["N"] = null };
        junctions.Add(new Junction("J25-parclo-east", ce + tx, cn, "a parclo A4's east terminal: a T, the northbound exit in (left and right), on a 2+2 street on an embankment; the loop and the right turn leave the street before it, free", Open()));
        junctions.Add(new Junction("J26-parclo-west", ce - tx, cn, "the parclo's west terminal: the southbound exit in (left and right)", Open()));

        // the motorway tunnel (#2515): its hill, the carriageways' tubes cut above; its mouths as places
        hills.Add(MotorwayHill());
        places.Add(new DesignPlace { Id = "T1-motorway-tunnel-north", At = Local((ce, portalN + 40)), Note = "the motorway tunnel's north mouths, 40 m out on the median" });
        places.Add(new DesignPlace { Id = "T1-motorway-tunnel-south", At = Local((ce, portalS - 40)), Note = "its south mouths" });
    }

    /// <summary>
    /// A parclo A4's south-east quadrant in its own frame (x along the street, east; y along the motorway, north; the motorway's
    /// carriageways <paramref name="half"/> either side of x = 0, the street on y = 0): the northbound exit to the east terminal,
    /// the eastbound street's loop onto the northbound carriageway, the westbound street's right turn north onto it (#2324,
    /// #2372, #2381). The other quadrants are the same turned half round.
    /// </summary>
    private static ((double X, double Y)[] Exit, List<(double X, double Y)> Loop, double LoopGraded, List<(double X, double Y)> Right) ParcloQuadrant(double half)
    {
        const double tx = TerminalX, lx = LoopX, rx = RightTurnX, loopMerge = ParcloLoopMerge;
    // SE quadrant, east terminal's stem: the northbound exit from its node 500 m south (swissTLM3D's node is the physical nose,
    // the ramp already 10-15 degrees off there) up outside the loop to the terminal, the only arm there with a turn
    (double X, double Y)[] exitSE = [(half, -500), (12, -450), (28, -400), (60, -330), (120, -260), (185, -195), (222, -120), (234, -50), (tx, 0)];
    // the loop: the eastbound street's right turn off it at lx (free, before the terminal), peeling off at 12 degrees, a 120 m
    // curve tightening onto a 65 m ring, round it clockwise to head north 40 m from the axis (#2381: lx is where that lands),
    // under the deck, closing on the northbound carriageway past the street; graded to the motorway's level at the ring's end
    var loopSE = Curve((lx, 0), -12, (120, -33), (65, -225));
    double loopGraded = Length(loopSE);
    loopSE.AddRange([(39, -35), (37, 0), (30, 40), (22, 80), (10, 120), (half, loopMerge)]);
    // NE: the westbound street's right turn north, leaving it east of the terminal, onto the northbound carriageway
    // (#2381: peeling off at 12 degrees on a 150 m curve, straight, then a 350 m curve onto the carriageway 10 degrees off it)
    var rightNE = Curve((rx, 0), 168, (150, -47), (362, 0), (350, -21));
    rightNE[^1] = (half, 500);
        return (exitSE, loopSE, loopGraded, rightNE);
    }

    /// <summary>Where a parclo's loop joins its carriageway, m along it past the street.</summary>
    public const double ParcloLoopMerge = 160;

    /// <summary>
    /// A ramp (TLM Ausfahrt / Einfahrt, one-way, drawn in its traffic's direction) from the motorway's level to the street's
    /// <paramref name="rise"/> above it: level with the street over its 20 m there, an even grade down to the motorway's level
    /// <paramref name="graded"/> m from it, level with the motorway over its last <see cref="RampLevelHold"/> m (a ramp keeps the
    /// carriageway's level along the gore and climbs once apart: graded to the node, the core 40 m long at its shallow split rose
    /// 0.5 m to the ramp's side and buried the lane lines, #2381); an exit arrives at its terminal in four lanes, two left and two
    /// right (#2381: pockets opening beside its one lane).
    /// </summary>
    private static void DesignRamp(List<DesignRoad> lines, string id, string cls, (double E, double N)[] at, bool exit, double rise, double graded = 0)
    {
        double total = 0;
        var along = new double[at.Length];
        for (int i = 1; i < at.Length; i++) along[i] = total += Dist(at[i - 1], at[i]);
        if (graded <= 0) graded = total;
        graded = Math.Min(graded, total - RampLevelHold);
        double Rise(double d) => rise * Math.Clamp(1 - (d - 20) / Math.Max(1, graded - 20), 0, 1);
        double[] r = along.Select(s => Rise(exit ? total - s : s)).ToArray();
        DesignStretch[] rows = exit
            ? [Row(0, total - 80, Lanes: "1"), Row(total - 80, total, Lanes: "1", TurnFwd: "left|left|right|right")]
            : [Row(0, total, Lanes: "1")];
        lines.Add(Line(id, cls, "Hochleistungsstrasse", "Bund", at, "motorway_link", Divided: true, OneWay: "1", Rows: rows, Rise: r));
    }

    // a line from a point at a heading (degrees, east 0, north 90): arcs (radius, turn in degrees, clockwise negative) in 4 degree
    // steps, a turn of 0 a straight of that length
    private static List<(double X, double Y)> Curve((double X, double Y) from, double headingDeg, params (double R, double TurnDeg)[] parts)
    {
        var pts = new List<(double X, double Y)> { from };
        double x = from.X, y = from.Y, h = headingDeg * Math.PI / 180;
        foreach (var (r, turnDeg) in parts)
        {
            if (turnDeg == 0) { x += r * Math.Cos(h); y += r * Math.Sin(h); pts.Add((x, y)); continue; }
            int n = Math.Max(1, (int)(Math.Abs(turnDeg) / 4));
            double d = turnDeg * Math.PI / 180 / n;
            for (int i = 0; i < n; i++)
            {
                double step = 2 * r * Math.Sin(Math.Abs(d) / 2), mid = h + d / 2;   // the chord
                x += step * Math.Cos(mid); y += step * Math.Sin(mid); h += d;
                pts.Add((x, y));
            }
        }
        return pts;
    }
    private static double Length(List<(double X, double Y)> pts) =>
        pts.Zip(pts.Skip(1), (a, b) => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y))).Sum();

    // ---- Perly (#2324): the place moved here by whole km, lifted onto the region's ground -------------------------------------

    /// <summary>Perly's fixture's resource name (<c>tools/RoadGen/TestRegion/places/perly.place</c>, embedded; a trimmed host may leave it out).</summary>
    public const string PerlyResource = "perly.place";
    /// <summary>How far in from the place's edges its ground eases onto the region's, m.</summary>
    public const double PlaceBlend = 150;
    /// <summary>The motorway signs file the region writes beside its sources when it has Perly's.</summary>
    public const string MotorwaySignsFile = "motorway_signs.tsv";

    /// <summary>Perly's fixture, or null where the host left it out.</summary>
    public static PlaceFixture? PerlyFixture()
    {
        using var stream = typeof(SignalTestRegion).Assembly.GetManifestResourceStream(PerlyResource);
        return stream is null ? null : PlaceFixture.Read(stream);
    }

    /// <summary>Metres the place moves east and north (whole km).</summary>
    public const double PerlyShiftE = (PerlyTileE - PerlyRealE) * 1000.0, PerlyShiftN = (PerlyTileN - PerlyRealN) * 1000.0;

    /// <summary>Metres Perly's heights rise: its ground under the A1 where it leaves east becomes the region's.</summary>
    public static double PerlyLift(PlaceFixture place) =>
        Ground - (place.HeightAt(PerlyEdgeE - 0.5, (PerlyOutN + PerlyInN) / 2) ?? Ground);

    /// <summary>Perly's ground at a point of the region (LV95 here), lifted and eased onto the region's at its edges; null outside it.</summary>
    public static double? PerlyGroundAt(PlaceFixture place, double lift, double e, double n)
    {
        double re = e - PerlyShiftE, rn = n - PerlyShiftN;
        if (place.HeightAt(re, rn) is not { } h) return null;
        double x0 = place.MinTileE * 1000.0, y0 = place.MinTileN * 1000.0;
        double d = Math.Min(Math.Min(re - x0, x0 + place.TilesE * 1000.0 - re), Math.Min(rn - y0, y0 + place.TilesN * 1000.0 - rn));
        double t = Math.Clamp(d / PlaceBlend, 0, 1);
        double w = t * t * (3 - 2 * t);
        return Ground + (h + lift - Ground) * w;
    }

    /// <summary>
    /// Lays Perly into a compiled region (#2324): its ground into the terrain, its raw roads (heights lifted) into the region's tiles,
    /// its OSM overlay and node rows (positions moved) beside the design's; null without the place.
    /// </summary>
    /// <summary>What laying Perly in gives besides the compiled region: its motorway signs file's text, its raw pieces as lines (the cube build's).</summary>
    public sealed record PerlyImport(string Signs, List<RawLine> Lines);

    internal static PerlyImport? ImportPerly(CompiledDesign compiled, Action<string> log)
    {
        if (PerlyFixture() is not { } place) { log("test region: no Perly fixture in this build, the highway network ends at its edge"); return null; }
        var rawLines = new List<RawLine>();
        var inv = CultureInfo.InvariantCulture;
        double lift = PerlyLift(place);
        int dE = PerlyTileE - PerlyRealE, dN = PerlyTileN - PerlyRealN;
        int roads = 0, dropped = 0;
        foreach (var (rid, (_, roadBytes, keys)) in place.Tiles)
        {
            var id = new TileId(rid.E + dE, rid.N + dN);
            var grid = compiled.Terrain.Grid(id);
            int size = ChunkFormat.GridSize;
            for (int row = 0; row < size; row++)
                for (int col = 0; col < size; col++)
                {
                    double e = id.E * 1000.0 + col * ChunkFormat.SpacingM, n = (id.N + 1) * 1000.0 - row * ChunkFormat.SpacingM;
                    grid[row * size + col] = (float)(PerlyGroundAt(place, lift, e, n) ?? Ground);
                }
            if (roadBytes.Length == 0) continue;
            RoadTile tile;
            using (var ms = new MemoryStream(roadBytes)) tile = RoadCodec.Decode(ms);
            // the keys in step with the segments: a key line per segment
            var keyLines = (keys ?? RawRoads.KeysText(new RawRoads.Key?[tile.Segments.Count])).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var segments = new List<RoadSegment>();
            var kept = new List<string>();
            var cut = CutAtJoint(tile.Segments, rid);
            for (int k = 0; k < tile.Segments.Count; k++)
            {
                var seg = tile.Segments[k];
                if (cut[k]) { dropped++; continue; }
                for (int i = 1; i < seg.Points.Length; i += 3) seg.Points[i] += (float)lift;
                segments.Add(seg);
                string keyLine = k < keyLines.Length ? keyLines[k] : "-";
                kept.Add(keyLine);
                rawLines.Add(LineOf(seg, id, keyLine, compiled));
            }
            roads += segments.Count;
            string keyText = string.Join('\n', kept) + "\n";
            if (compiled.Region.RawRoads.TryGetValue(id, out var own))
            {
                // the design's roads there too: one file, the design's segments first, the keys in step
                RoadTile mine;
                using (var ms = new MemoryStream(own.Road)) mine = RoadCodec.Decode(ms);
                segments = [.. mine.Segments, .. segments];
                keyText = (own.Keys ?? RawRoads.KeysText(new RawRoads.Key?[mine.Segments.Count])) + keyText;
            }
            using var outStream = new MemoryStream();
            RoadCodec.Encode(new RoadTile { Id = id, Segments = segments }, outStream);
            compiled.Region.RawRoads[id] = (outStream.ToArray(), keyText);
            if (!compiled.Region.RoadTiles.Contains(id)) compiled.Region.RoadTiles.Add(id);
        }
        compiled.Region.RoadTiles.Sort((a, b) => a.E != b.E ? a.E.CompareTo(b.E) : a.N.CompareTo(b.N));
        compiled.Region.OsmOverlay = Merged(compiled.Region.OsmOverlay, place.OverlayRows, 0);
        compiled.Region.OsmNodes = Merged(compiled.Region.OsmNodes, place.NodeRows.Select(r => Moved(r, [2, 9], [3, 10])), 4);
        log(string.Create(inv, $"test region: Perly ({place.TilesE}x{place.TilesN} km) at tiles {PerlyTileE},{PerlyTileN}: {roads} raw pieces, "
            + $"{place.OverlayRows.Count} OSM rows, {place.NodeRows.Count} nodes, {place.SignRows.Count} motorway signs, heights {lift:+0.0;-0.0} m; "
            + $"{dropped} pieces cut at the A1's joint left out"));
        var signs = new System.Text.StringBuilder("# motorway_signs v1 source=perly.place (c) OpenStreetMap contributors, ODbL\n");
        signs.Append("kind\te\tn\tdir_e\tdir_n\tside\tlanes\tbranch\tnumber\tname\tdestinations\trefs\tthrough\tthrough_refs\tdistance\texpressway\tosm_node\n");
        foreach (var row in place.SignRows) signs.Append(Moved(row, [1], [2])).Append('\n');
        return new PerlyImport(signs.ToString(), rawLines);

        string Moved(string row, int[] eCols, int[] nCols)
        {
            var f = row.Split('\t');
            foreach (int c in eCols) Shift(f, c, dE * 1000.0);
            foreach (int c in nCols) Shift(f, c, dN * 1000.0);
            return string.Join('\t', f);
        }
        void Shift(string[] f, int c, double by)
        {
            if (c < f.Length && double.TryParse(f[c], NumberStyles.Float, inv, out double v)) f[c] = (v + by).ToString("F1", inv);
        }
    }

    /// <summary>A raw piece of Perly as a line of the region (LV95 here), its heights above the region's ground (the cube build's).</summary>
    private static RawLine LineOf(RoadSegment seg, TileId id, string keyLine, CompiledDesign compiled)
    {
        int count = seg.Points.Length / 3;
        var pts = new (double E, double N)[count];
        var above = new double[count];
        for (int i = 0; i < count; i++)
        {
            pts[i] = (id.E * 1000.0 + seg.Points[i * 3], (id.N + 1) * 1000.0 - seg.Points[i * 3 + 2]);
            above[i] = seg.Points[i * 3 + 1] - compiled.GroundAt(pts[i].E, pts[i].N);
        }
        var f = keyLine.Split('\t');
        bool keyed = f.Length >= 3;
        var template = new RoadSegment { Class = seg.Class, Surface = seg.Surface, Flags = seg.Flags, Width = seg.Width, Points = [], Attributes = seg.Attributes };
        return new RawLine(keyed ? f[0] : $"perly-{id.E}-{id.N}-{seg.GetHashCode():x}", pts, template, Ground, above,
            keyed ? int.Parse(f[1], CultureInfo.InvariantCulture) : 0, keyed ? double.Parse(f[2], CultureInfo.InvariantCulture) : 0);
    }

    /// <summary>How near the A1's joint a road other than a motorway is left out, m; and how far along the edge one the edge cuts (#2324).</summary>
    private const double JointClear = 60, JointEdge = 250;

    /// <summary>
    /// A road piece of Perly the network has no use for at the A1's joint: one the place's east edge cuts near it (a ramp or branch
    /// that went on east: its cut end would meet the network's motorway there), or any other within <see cref="JointClear"/> (a road
    /// bridging the A1 right at the edge). Left out whole, its road ends at the junction it came from. The A1's carriageways stay.
    /// </summary>
    private static bool[] CutAtJoint(List<RoadSegment> segs, TileId real)
    {
        var cut = segs.Select(s => CutAtJoint(s, real)).ToArray();
        // then the stubs a cut leaves: a short piece (a swissTLM3D link) hanging off a cut piece's end goes too, and on, so the
        // junction the cut road came from closes as a bend instead of a core with stubs (#2324: a blob on the bridge by the joint)
        static (float, float) End(RoadSegment s, bool last) { int i = last ? s.Points.Length - 3 : 0; return (s.Points[i], s.Points[i + 2]); }
        static bool Meet((float X, float Z) a, (float X, float Z) b) => Math.Abs(a.X - b.X) < 0.5f && Math.Abs(a.Z - b.Z) < 0.5f;
        for (bool more = true; more;)
        {
            more = false;
            var loose = new List<(float, float)>();
            for (int k = 0; k < segs.Count; k++)
                if (cut[k] && segs[k].Points.Length >= 6) { loose.Add(End(segs[k], false)); loose.Add(End(segs[k], true)); }
            for (int k = 0; k < segs.Count; k++)
            {
                var s = segs[k];
                if (cut[k] || s.Class is RoadClass.Motorway || s.Points.Length < 6 || Length(s) > StubMax) continue;
                if (loose.Any(p => Meet(p, End(s, false)) || Meet(p, End(s, true)))) { cut[k] = true; more = true; }
            }
        }
        return cut;
    }

    /// <summary>The longest stub a cut takes along with it, m.</summary>
    private const double StubMax = 20;

    private static double Length(RoadSegment s)
    {
        double len = 0;
        for (int i = 3; i + 2 < s.Points.Length; i += 3)
            len += Math.Sqrt(Math.Pow(s.Points[i] - s.Points[i - 3], 2) + Math.Pow(s.Points[i + 2] - s.Points[i - 1], 2));
        return len;
    }

    private static bool CutAtJoint(RoadSegment seg, TileId real)
    {
        if (seg.Class is RoadClass.Motorway) return false;
        double je = PerlyEdgeE, jn = (PerlyOutN + PerlyInN) / 2;
        bool onEdge = false, near = false;
        for (int i = 0; i + 2 < seg.Points.Length; i += 3)
        {
            double e = real.E * 1000.0 + seg.Points[i], n = (real.N + 1) * 1000.0 - seg.Points[i + 2];
            double d2 = (e - je) * (e - je) + (n - jn) * (n - jn);
            if (d2 < JointClear * JointClear) return true;
            near |= d2 < JointEdge * JointEdge;
            onEdge |= e > je - 0.5;
        }
        return near && onEdge;
    }

    /// <summary>A TSV's header lines (those before its first row) and its rows with more, sorted by the key column (ordinal, stable).</summary>
    private static string Merged(string tsv, IEnumerable<string> more, int keyCol)
    {
        var lines = tsv.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        int head = lines.FindIndex(l => !l.StartsWith('#')) + 1;   // the comment, then the column names
        var rows = lines.Skip(head).Concat(more).Select((r, i) => (Key: r.Split('\t')[Math.Min(keyCol, r.Count(ch => ch == '\t'))], I: i, R: r))
            .OrderBy(x => x.Key, StringComparer.Ordinal).ThenBy(x => x.I).Select(x => x.R);
        return string.Join('\n', lines.Take(head).Concat(rows)) + "\n";
    }
}
