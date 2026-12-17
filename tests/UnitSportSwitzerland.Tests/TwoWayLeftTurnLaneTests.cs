using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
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
}
