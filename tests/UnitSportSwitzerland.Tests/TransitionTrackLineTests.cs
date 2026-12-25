using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Tools.RoadGen.TestRegion;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2850: a separated path's yellow dashed line to its sidewalk runs on along a junction's transition, as the street paints it
/// beside its plain pieces: on the boundary between the path and the sidewalk, at the sidewalk's height, where the street has it.
/// Ontario paints that line nowhere (<see cref="MarkingRules.TrackSidewalkLine"/>: yellow parts opposing traffic there).
/// </summary>
public class TransitionTrackLineTests
{
    private static readonly RoadSide Lined = new(SidewalkDm: 20, KerbCm: 12, Bike: BikeKind.Track, BikeDm: 18);

    private static Transition Planned(RoadSide left, RoadSide right)
    {
        var at = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 650, Left: left, Right: right);
        var normal = Section.Normal(at, 6.5f, junctionAtEnd: true);
        var wants = new ArmWants(false, SignalMoves.Left | SignalMoves.Through | SignalMoves.Right, SignalMoves.None, [], null,
            [SignalMoves.Right], BikeBetween: false, LeftTurnBikeLane: false);
        var mouth = MouthPlanner.Wanted(normal, wants);
        var a = new ArmPlan { Arm = 0, LinkId = 1, AtEnd = true, Heading = 0, Normal = normal, Wants = wants, Wanted = mouth, Mouth = mouth, Length = 200, TransitionRoom = 200 };
        a.Openings.Add(new Opening(MouthPlanner.RightPocketId, 30, 40));
        TransitionPlanner.PlanAll([new JunctionPlan { Node = 1, Centre = default, Lights = false, Arms = { a } }]);
        return a.Transition!;
    }

    private static int PathSidewalkBoundary(Transition t, bool left)
    {
        for (int k = 0; k + 1 < t.Strips.Count; k++)
        {
            var (a, b) = (t.Strips[k].Strip.Kind, t.Strips[k + 1].Strip.Kind);
            if ((a, b) is (StripKind.Path, StripKind.Sidewalk) or (StripKind.Sidewalk, StripKind.Path) && (k < t.Anchor) == left) return k + 1;
        }
        return -1;
    }

    [Fact]
    public void Both_sides_lines_run_the_whole_transition_at_the_sidewalks_height()
    {
        var t = Planned(Lined, Lined);
        var m = TransitionPaint.Of(t, new StreetPaint(true, false, false, 3f, 6f, TrackLeft: Lined, TrackRight: Lined), lights: false);
        var lines = m.Lines.Where(l => l.Lift > 0).ToList();
        Assert.Equal(2, lines.Count);
        foreach (bool left in new[] { true, false })
        {
            int boundary = PathSidewalkBoundary(t, left);
            Assert.True(boundary > 0);
            var l = Assert.Single(lines, x => x.Boundary == boundary);
            Assert.Equal(PaintType.YellowDashed, l.Type);
            Assert.Equal(PaintEmitter.Yellow, l.Rgba);
            Assert.Equal(BikePlanner.LineWidth, l.Width);
            Assert.Equal((BikePlanner.Dash, BikePlanner.Gap), (l.Dash, l.Gap));
            Assert.Equal(0, l.Offset);
            Assert.Equal(0, l.From, 3);
            Assert.Equal(t.Length, l.To, 3);
            // as the street's own line: the side's profile where the path meets the sidewalk
            Assert.Equal(RoadStreetSection.HeightAt(Lined, (Lined.VergeDm + Lined.BikeDm) / 10f), l.Lift, 4);
        }
    }

    [Fact]
    public void Only_the_side_the_street_lines()
    {
        var t = Planned(Lined, Lined);
        var m = TransitionPaint.Of(t, new StreetPaint(true, false, false, 3f, 6f, TrackRight: Lined), lights: false);
        var l = Assert.Single(m.Lines, x => x.Lift > 0);
        Assert.Equal(PathSidewalkBoundary(t, left: false), l.Boundary);
    }

    [Fact]
    public void A_street_without_lined_paths_paints_none()
    {
        var t = Planned(Lined, Lined);
        var m = TransitionPaint.Of(t, new StreetPaint(true, false, false, 3f, 6f), lights: false);
        Assert.DoesNotContain(m.Lines, l => l.Lift > 0 || l.Type == PaintType.YellowDashed);
    }

    [Fact]
    public void Lined_as_the_street_paints_it()
    {
        Assert.True(StreetPaint.TrackLined(Lined));
        // grass between the path and the sidewalk, no sidewalk, a painted lane: no line
        Assert.False(StreetPaint.TrackLined(Lined with { BufferDm = 10 }));
        Assert.False(StreetPaint.TrackLined(Lined with { SidewalkDm = 0 }));
        Assert.False(StreetPaint.TrackLined(Lined with { Bike = BikeKind.Lane }));
    }

    [Fact]
    public void The_swiss_row_lines_a_track_and_ontarios_does_not()
    {
        Assert.True(MarkingRules.Swiss.TrackSidewalkLine);
        Assert.False(MarkingRules.Ontario.TrackSidewalkLine);
    }

    [Fact]
    public void An_ontario_transition_paints_no_track_line()
    {
        var t = Planned(Lined, Lined);
        var m = TransitionPaint.Of(t, new StreetPaint(true, false, false, 3f, 6f, MarkingRules.Ontario, TrackLeft: Lined, TrackRight: Lined), lights: false);
        Assert.DoesNotContain(m.Lines, l => l.Lift > 0);
    }

    private static RoadSegment Street(RoadSide side)
    {
        const int n = 26;
        var pts = new float[n * 3];
        for (int i = 0; i < n; i++) (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = (100 + 4f * i, 400f, 500f);
        return new RoadSegment
        {
            Class = RoadClass.Minor, Surface = RoadSurface.Paved, Width = 6.5f, Points = pts,
            Attributes = new RoadAttributes(LanesForward: 1, LanesBackward: 1, WidthCm: 650, Left: side, Right: side),
        };
    }

    [Fact]
    public void A_plain_piece_lines_its_tracks_in_switzerland_only()
    {
        var swiss = SignalTestRegion.Tiles().First(id => !SignalTestRegion.IsOntarioTile(id.E, id.N));
        var ontario = SignalTestRegion.Tiles().First(id => SignalTestRegion.IsOntarioTile(id.E, id.N));
        // the test region's Ontario zone, under its rules as its build runs
        using var zone = Plane.UseRules(SignalTestRegion.Compiled().Rules);
        Assert.Same(MarkingRules.Ontario, MarkingRules.For(ontario));
        Assert.Same(MarkingRules.Swiss, MarkingRules.For(swiss));
        foreach (var (tile, want) in new[] { (swiss, 2), (ontario, 0) })
        {
            var into = new List<RoadPaint>();
            TileRewriter.EmitTrackPaint([Street(Lined)], true, true, into, tile);
            Assert.Equal(want > 0, into.Any(p => p.Type == PaintType.YellowDashed));
            // the paths' bike symbols stay either way: they are the riders' way, not the parting line
            Assert.Contains(into, p => p.Type == PaintType.BikeSymbol);
        }
    }
}
