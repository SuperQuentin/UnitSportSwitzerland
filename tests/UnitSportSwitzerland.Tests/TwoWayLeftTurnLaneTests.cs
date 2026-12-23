using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Two-way left-turn lanes (#2516, OTM Book 11 Fig. 34): a <see cref="StripKind.TurnLane"/> down the middle of an Ontario street's
/// explicit section. The street is built with the strip as given and no traffic on it. Each edge gets a broken yellow line on the
/// centre lane's side and a solid one on the through lane's side, and the lane gets pairs of left-turn arrows tail to tail, one per
/// direction. The OSM side (reading and inferring the lane): <c>TerrainPreprocessor --osm-check</c>.
/// </summary>
public sealed class TwoWayLeftTurnLaneTests
{
    private static DesignStrip S(string kind, double width, string? travel = null) => new() { Kind = kind, Width = width, Travel = travel };

    private static List<DesignStrip> Stroad() =>
    [
        S("sidewalk", 2), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"), S("turnLane", 3.3),
        S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("sidewalk", 2),
    ];

    private static RoadDesign Design(string rules) => new()
    {
        Name = "twltl",
        Rules = rules,
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad { Id = "W", Points = [new(50, 500), new(500, 500)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "secondary", Profile = Stroad() },
            new DesignRoad { Id = "E", Points = [new(500, 500), new(950, 500)], Class = "8m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton", Highway = "secondary", Profile = Stroad() },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            new DesignRoad { Id = "N", Points = [new(500, 500), new(500, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    [Fact]
    public void The_section_text_names_the_centre_lane()
    {
        var x = new ExplicitSection([new(StripKind.CarLane, 330, -1), new(StripKind.TurnLane, 330), new(StripKind.CarLane, 330, 1)]);
        Assert.Equal("car:330:-|turn:330|car:330:+", x.Text);
        Assert.Equal(x, ExplicitSection.Parse(x.Text));
        Assert.Equal((1, 1), (x.LanesForward, x.LanesBackward));
        Assert.Equal(9.9f, x.CarriagewayWidth, 2);
        Assert.True(StripKinds.InCarriageway(StripKind.TurnLane));
    }

    [Fact]
    public void An_Ontario_stroad_gets_the_yellow_edges_and_the_arrow_pairs()
    {
        var design = Design("ontario");
        Assert.DoesNotContain(DesignValidator.Validate(design), e => e.Severity == DesignSeverity.Error);
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var streets = tile.Transitions.Where(t => t.Stations.Length == 2 && t.Stations[^1] >= 40 && t.Strips.Any(s => s.Kind == StripKind.TurnLane)).ToList();
        Assert.True(streets.Count >= 2, $"{streets.Count} explicit pieces with the centre lane");
        foreach (var t in streets)
        {
            var turn = Assert.Single(t.Strips, s => s.Kind == StripKind.TurnLane);
            Assert.Equal(0, turn.Travel);   // no through traffic on it: the lane graph leaves it out
            var paint = tile.Paint.Where(p => p.Transition == t).ToList();
            // each edge: a broken yellow line (3 m, 3 m) and a solid one
            Assert.True(paint.Count(p => p.Type == PaintType.YellowDashed && p.Dash == 3f && p.Gap == 3f) == 2,
                $"piece {t.Stations[^1]:0} m, strips {string.Join(",", t.Strips.Select(s => s.Kind))}: " + string.Join("; ", paint.Select(p => $"{p.Type} {p.Dash}/{p.Gap} @{p.Offset:0.00}")));
            Assert.True(paint.Count(p => p.Type == PaintType.YellowSolid) >= 2, $"{paint.Count(p => p.Type == PaintType.YellowSolid)} solid yellow lines");
        }
        // the arrow pairs: left-turn arrows, as many pointing each way
        var arrows = tile.Paint.Where(p => p.Type == PaintType.Arrow && p.Variant == (byte)PaintArrow.Left && p.Transition is null).ToList();
        Assert.True(arrows.Count >= 4 && arrows.Count % 2 == 0, $"{arrows.Count} left-turn arrows along the two streets");
    }

    [Fact]
    public void At_the_lights_the_centre_lane_becomes_the_left_pocket()
    {
        var tile = Assert.Single(DesignBuild.Run(Design("ontario")).RoadTiles);
        // the two stroad arms' approaches: the centre lane narrows to nothing as the left pocket opens in its place, with no lead-in hatch
        var approaches = tile.Transitions.Where(t => t.Stations.Length > 2 && t.Strips.Any(s => s.Kind == StripKind.TurnLane)).ToList();
        Assert.True(approaches.Count == 2, string.Join(" || ", tile.Transitions.Where(t => t.Strips.Any(s => s.Kind == StripKind.TurnLane) || t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId))
            .Select(t => $"{t.Stations.Length} st {t.Stations[^1]:0} m: " + string.Join(",", t.Strips.Select(s => $"{s.Kind}#{s.Id}[{s.Widths[0]:0.0}-{s.Widths[^1]:0.0}]")))));
        foreach (var t in approaches)
        {
            Assert.True(t.Strips.Any(s => s.Kind == StripKind.CarLane && s.Id == MouthPlanner.LeftPocketId && s.Moves.HasFlag(SignalMoves.Left)),
                $"{t.Stations.Length} st {t.Stations[^1]:0} m: " + string.Join(",", t.Strips.Select(s => $"{s.Kind}#{s.Id}/{s.Moves}[{s.Widths[0]:0.0}-{s.Widths[^1]:0.0}]")));
            Assert.DoesNotContain(t.Strips, s => s.Kind == StripKind.Hatch);
            int k = t.Strips.ToList().FindIndex(s => s.Kind == StripKind.TurnLane);
            float atMouth = t.Strips[k].Widths[0] + t.Strips[k].Widths[^1];
            Assert.True(t.Strips[k].Widths.Min() < 0.01f && t.Strips[k].Widths.Max() > 3f,
                $"the centre lane from nothing to its width ({string.Join(" ", t.Strips[k].Widths.Select(w => w.ToString("0.0")))})");
            var (l0, r0) = t.CarriagewayAt(0);
            var (l1, r1) = t.CarriagewayAt(t.Stations[^1]);
            Assert.True(Math.Abs((r0 - l0) - (r1 - l1)) < 0.05f, $"the carriageway keeps its width ({r0 - l0:0.00} at one end, {r1 - l1:0.00} at the other)");
        }
    }

    /// <summary>
    /// No line through a junction for a through movement on Ontario tiles (#2516, the user's rule: dashed guides only between two
    /// lanes of one turn; OTM Book 11 s. 3.4 pp. 35, 39, 41): no edge guides across a side street's mouth, no centre line carried
    /// through it, no guide between two through lanes, past a pocket or along a widened lane. What is left is the turns' pairs,
    /// and a turn's guide bends.
    /// </summary>
    [Fact]
    public void Ontario_junctions_keep_only_the_guides_of_turns()
    {
        var guides = OntarioBikePaintTests.OntarioTiles().SelectMany(t => t.Paint)
            .Where(p => p.Transition is null && p.Segment is null && p.Type == PaintType.WhiteDashed && p.Dash == 1f && p.Gap == 1f).ToList();
        Assert.NotEmpty(guides);   // ON-J33's two left lanes (#2441)
        static double Bend(float[] v)
        {
            int n = v.Length / 3;
            double a0 = Math.Atan2(v[5] - v[2], v[3] - v[0]), a1 = Math.Atan2(v[^1] - v[^4], v[^3] - v[^6]);
            double d = Math.Abs(a1 - a0) * 180 / Math.PI;
            return n < 3 ? 0 : Math.Min(d, 360 - d);
        }
        var straight = guides.Where(p => Bend(p.Vertices) < 30).ToList();
        Assert.True(straight.Count == 0, $"{straight.Count} of {guides.Count} guides run straight through: "
            + string.Join("; ", straight.Take(8).Select(p => $"{p.Vertices[0]:0},{p.Vertices[2]:0} -> {p.Vertices[^3]:0},{p.Vertices[^1]:0}")));
    }

    /// <summary>
    /// Only the pocket turns left (#2516): beside the pocket the centre lane became, the own lanes (shared out without OSM's
    /// turn:lanes before that pocket was known, #711) go straight on, as on a London stroad; no second left lane OSM does not tag.
    /// </summary>
    [Fact]
    public void Beside_the_centre_lanes_pocket_no_lane_turns_left()
    {
        var mouths = DesignBuild.Run(Design("ontario")).RoadTiles.Concat(OntarioBikePaintTests.OntarioTiles()).SelectMany(t => t.Transitions)
            .Where(t => t.Strips.Any(s => s.Kind == StripKind.TurnLane) && t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId)).ToList();
        Assert.True(mouths.Count >= 4, $"{mouths.Count} mouths where the centre lane is the pocket");   // the design's two, ON-J34's two
        foreach (var t in mouths)
        {
            var lefts = t.Strips.Where(s => s.Kind == StripKind.CarLane && (s.Moves & SignalMoves.Left) != 0).ToList();
            Assert.True(lefts.Count == 1 && lefts[0].Id == MouthPlanner.LeftPocketId,
                string.Join(", ", t.Strips.Where(s => s.Moves != 0).Select(s => $"#{s.Id} {s.Moves}")));
            Assert.Contains(t.Strips, s => s.Kind == StripKind.CarLane && s.Id != MouthPlanner.LeftPocketId && (s.Moves & SignalMoves.Through) != 0);
        }
    }

    [Fact]
    public void The_test_regions_Ontario_zone_has_the_case()
    {
        // ON-J34 (E 2913 N 1327): the stroad's two approaches turn the centre lane into their left pockets, its pieces carry the yellow pair
        var tiles = OntarioBikePaintTests.OntarioTiles();
        var approaches = tiles.SelectMany(t => t.Transitions).Where(t => t.Stations.Length > 2 && t.Strips.Any(s => s.Kind == StripKind.TurnLane)).ToList();
        Assert.Equal(2, approaches.Count(t => t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId) && t.Strips.All(s => s.Kind != StripKind.Hatch)));
        Assert.True(tiles.SelectMany(t => t.Paint).Count(p => p.Type == PaintType.YellowDashed && p.Dash == 3f && p.Gap == 3f) >= 4);
    }
}
