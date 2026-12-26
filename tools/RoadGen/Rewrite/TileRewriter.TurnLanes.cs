namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// What the junction planner and the plain writers share about an approach's lanes (#123, #348, #700): how long pockets and their
/// exits are, which roads may have one, how many lanes a road holds, the arrow a lane's moves show. The pocket layout that used to
/// stand here went with #2934: every junction is the planner's (docs/notes/tools/junction-planner.md).
/// </summary>
public static partial class TileRewriter
{
    /// <summary>The own lanes of the nodes no plan writes (<see cref="EmitUnplannedLanes"/>), and the corners left tight.</summary>
    public sealed class TurnLaneStats
    {
        /// <summary>Approaches whose own lanes were given moves, arrows painted on them, guides between two lanes of one turn.</summary>
        public int InPlace, Arrows, PairGuides;
        /// <summary>Junction corners left tight: no right turn rounds them (#700).</summary>
        public int TightCorners;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    lanes at bends and joints (#700, no junction planned there): {InPlace:N0} approaches with lanes of their own moves, {Arrows:N0} arrows over them, {PairGuides:N0} guides between two lanes of one turn; junction corners left tight, no right turn round them {TightCorners:N0}\n");
    }

    private const double TurnLane = 3.0, TurnSolid = 10, TurnClear = 5;

    /// <summary>At the lights the centre line goes solid this far before the stop line on an approach without a left pocket (#711, the user's rule).</summary>
    private const double CentreSolidAtLights = 20;

    /// <summary>Without lights a right-turn pocket only where the approach is faster than this, km/h (#711, the user's decision; at the lights any, #971).</summary>
    private const int RightPocketSpeed = 50;

    /// <summary>The lead-in that widens a narrow approach runs at 1:6 (a town street).</summary>
    private const double LeadInPerMetre = 6;

    /// <summary>A right pocket beside a left one is at most this much longer: it opens no further out than that before it.</summary>
    private const double RightEarlier = 8;

    /// <summary>The narrowest exit hatch that still holds a centre island (#682: 1.2 m island, 0.25 m clear each side).</summary>
    private const double IslandKeepHatch = 1.7;

    /// <summary>The arrow a lane with these moves shows: one of the five shapes, none for a lane that turns left and right or does all three.</summary>
    internal static PaintArrow? ArrowOf(SignalMoves m)
    {
        bool left = (m & SignalMoves.Left) != 0, through = (m & SignalMoves.Through) != 0, right = (m & SignalMoves.Right) != 0;
        return (left, through, right) switch
        {
            (true, false, false) => PaintArrow.Left,
            (false, true, false) => PaintArrow.Straight,
            (false, false, true) => PaintArrow.Right,
            (false, true, true) => PaintArrow.Straight | PaintArrow.Right,
            (true, true, false) => PaintArrow.Straight | PaintArrow.Left,
            _ => null,
        };
    }

    /// <summary>A bike stop line, yellow (SSV Art. 75 al. 6-7; Kanton Bern: 0.30 m).</summary>
    private const float BikeStopLine = 0.3f;

    /// <summary>Past the junction the through lane comes back to its place over this length.</summary>
    private const double TurnExit = 30;

    /// <summary>
    /// Between an exit and the next approach on the same side (#325), the road at normal width for
    /// at least this long; else they merge, and the merged pocket opens out of the hatched median
    /// over <see cref="TurnEntry"/>, behind at least <see cref="TurnMinHatch"/> of it.
    /// </summary>
    private const double TurnRejoin = 30, TurnEntry = 15, TurnMinHatch = 5;

    private const double TurnStation = 2.5, TurnGroundStep = 1.2;

    private static double Sq(double v) => v * v;

    private static double SegmentLength(RoadSegment seg)
    {
        double total = 0;
        var p = seg.Points;
        for (int k = 1; k < seg.PointCount; k++) total += Math.Sqrt(Sq(p[k * 3] - p[k * 3 - 3]) + Sq(p[k * 3 + 2] - p[k * 3 - 1]));
        return total;
    }

    /// <summary>A stable key for an approach (#351): its TLM line and the end at the junction, else the junction's place.</summary>
    private static string ApproachKey(RoadLink link, LinkEnd end, Vec2 centre)
    {
        char at = end == LinkEnd.End ? 'e' : 's';
        return link.Tag is Source { Key: { } k }
            ? string.Create(CultureInfo.InvariantCulture, $"{k.Uuid}:{k.Part}:{at}")
            : string.Create(CultureInfo.InvariantCulture, $"~{centre.X:F1},{centre.Y:F1}:{at}");
    }

    /// <summary>The car lanes a two-way segment holds in the direction toward a junction at its end (<paramref name="atEnd"/>) or its start (#700).</summary>
    private static int CarLanesIn(RoadSegment seg, bool atEnd) =>
        Math.Max(1, (int)(atEnd ? seg.Attributes.LanesForward : seg.Attributes.LanesBackward));

    /// <summary>
    /// A one-way road arriving at the junction at <paramref name="end"/>, paved and at grade, Ramp, Major or Road (#2381, the user: "a 4
    /// lanes incoming road instead of one, ramp widening to two then 4"): its pockets are built where its turn lanes are mapped (a motorway
    /// exit at its terminal), opening beside its one lane; none are inferred for it (a dual carriageway's half keeps its lanes as they are).
    /// </summary>
    private static bool OneWayArriving(RoadLink link, LinkEnd end) =>
        link.Tag is Source { Segment: var s } source
        && s.Class is RoadClass.Ramp or RoadClass.Major or RoadClass.Road && s.Surface == RoadSurface.Paved
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0
        && CrossSectionPlanner.Attributes(source.Line).OneWay is var oneWay && oneWay != 0
        && (oneWay > 0) == (end == LinkEnd.End);

    /// <summary>A main-road arm a pocket can be built on: two-way, paved, at grade, Major or Road.</summary>
    private static bool TurnLaneRoad(RoadLink link) =>
        link.Tag is Source { Segment: var s } source
        && s.Class is RoadClass.Major or RoadClass.Road && s.Surface == RoadSurface.Paved
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel | RoadFlags.Divided)) == 0
        && CrossSectionPlanner.Attributes(source.Line).OneWay == 0;
}
