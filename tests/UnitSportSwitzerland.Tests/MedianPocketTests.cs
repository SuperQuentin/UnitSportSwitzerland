using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Layout;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Left pockets in a merged dual carriageway's median (#2930). A London arterial mapped as two one-ways is one road with an
/// <see cref="StripKind.Island"/> down the middle (#2439). OSM's <c>turn:lanes</c> list its left-only lane, and the merge counts
/// that lane in the island's width, not in the through lanes. At the lights the left pocket is built in the median: the island
/// gives the pocket its width and keeps the rest beside it, and the pocket closes over its taper as the island opens again,
/// with no step in the road's edge. Where the median is narrower than the pocket, the approach widens outward by the rest.
/// The merge's side (the island's width): <c>TerrainPreprocessor --osm-check</c>.
/// </summary>
public sealed class MedianPocketTests
{
    private static DesignStrip S(string kind, double width, string? travel = null) => new() { Kind = kind, Width = width, Travel = travel };

    /// <summary>Two through lanes each way and a median of <paramref name="island"/> metres.</summary>
    private static List<DesignStrip> Arterial(double island) =>
    [
        S("sidewalk", 2), S("lane", 3.3, "backward"), S("lane", 3.3, "backward"), S("island", island),
        S("lane", 3.3, "forward"), S("lane", 3.3, "forward"), S("sidewalk", 2),
    ];

    private static List<List<string>> Turns(params string[] lanes) => lanes.Select(t => t.Length == 0 ? new List<string>() : t.Split(';').ToList()).ToList();

    /// <summary>
    /// A lit crossroads of the arterial (west and east arms, each arriving with <c>left|||right</c> on its two through lanes,
    /// as the merge writes them) and a tertiary street.
    /// </summary>
    private static RoadDesign Design(double island, bool lefts = true) => new()
    {
        Name = "median-pockets",
        Rules = "ontario",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad
            {
                Id = "W", Points = [new(50, 500), new(500, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
                Highway = "primary", Profile = Arterial(island),
                Stretches = [new DesignStretch { From = 0, To = 450, LanesForward = 2, LanesBackward = 2, TurnForward = lefts ? Turns("left", "", "", "right") : Turns("through", "through", "right") }],
            },
            new DesignRoad
            {
                Id = "E", Points = [new(500, 500), new(950, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
                Highway = "primary", Profile = Arterial(island),
                Stretches = [new DesignStretch { From = 0, To = 450, LanesForward = 2, LanesBackward = 2, TurnBackward = lefts ? Turns("left", "", "", "right") : Turns("through", "through", "right") }],
            },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
            new DesignRoad { Id = "N", Points = [new(500, 500), new(500, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" },
        ],
        Signals = [new DesignSignal { Id = "J", At = new(500, 500) }],
    };

    private static string Show(RoadTransition t) => $"{t.Stations.Length} st {t.Stations[^1]:0} m: "
        + string.Join(",", t.Strips.Select(s => $"{s.Kind}#{s.Id}/{s.Moves}[{s.Widths[0]:0.00}-{s.Widths[^1]:0.00}]"));

    /// <summary>The arterial's two approaches: the transitions with a left pocket and the median.</summary>
    private static List<RoadTransition> Approaches(RoadTile tile) => tile.Transitions
        .Where(t => t.Stations.Length > 2 && t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId) && t.Strips.Any(s => s.Kind == StripKind.Island)).ToList();

    [Fact]
    public void The_left_pocket_is_built_in_the_median()
    {
        var design = Design(6.3);
        var errors = DesignValidator.Validate(design).Where(e => e.Severity == DesignSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("; ", errors.Select(e => e.ToString())));
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var approaches = Approaches(tile);
        Assert.True(approaches.Count == 2, string.Join(" || ", tile.Transitions.Select(Show)));
        foreach (var t in approaches)
        {
            var pocket = Assert.Single(t.Strips, s => s.Id == MouthPlanner.LeftPocketId);
            Assert.Equal(SignalMoves.Left, pocket.Moves);
            Assert.True(pocket.Widths.Max() >= MouthPlanner.Lane - 0.01f && pocket.Widths.Min() < 0.01f, Show(t));
            // no lead-in hatch: the median gives way to the pocket
            Assert.DoesNotContain(t.Strips, s => s.Id == TransitionPlanner.LeadInHatchId);
            // the island keeps what the pocket leaves of it at the mouth, its whole width at the far end
            var island = Assert.Single(t.Strips, s => s.Kind == StripKind.Island);
            Assert.True(Math.Abs(island.Widths.Max() - 6.3f) < 0.02f && Math.Abs(island.Widths.Min() - (6.3f - pocket.Widths.Max())) < 0.02f, Show(t));
            // the pocket closes as the island opens: the road is as wide all along but for the right pocket at the kerb
            float Inner(int k) => t.Strips.Where(s => s.Kind is not (StripKind.BikeLane or StripKind.Hatch) && StripKinds.InCarriageway(s.Kind) && !PocketRules.Right.Owns(s.Id)).Sum(s => s.Widths[k]);
            for (int k = 1; k < t.Stations.Length; k++)
                Assert.True(Math.Abs(Inner(k) - Inner(0)) < 0.05f, $"at {t.Stations[k]:0.0} m the lanes and median are {Inner(k):0.00} m, at the mouth {Inner(0):0.00} m; " + Show(t));
        }
    }

    [Fact]
    public void Arrows_only_in_the_turn_lanes()
    {
        var tile = Assert.Single(DesignBuild.Run(Design(6.3)).RoadTiles);
        foreach (var t in Approaches(tile))
        {
            var cars = t.Strips.Where(s => s.Kind == StripKind.CarLane && s.Moves != SignalMoves.None).Select(s => s.Moves).ToList();
            // (left to right, or right to left where the arm's strips run against the drawing)
            SignalMoves[] wanted = [SignalMoves.Left, SignalMoves.Through, SignalMoves.Through, SignalMoves.Right];
            Assert.True(cars.SequenceEqual(wanted) || cars.SequenceEqual(wanted.AsEnumerable().Reverse()),
                "the pocket turns left, the two through lanes go straight on, the right pocket turns right: " + Show(t));
        }
    }

    [Fact]
    public void A_narrow_median_widens_the_approach_outward()
    {
        var tile = Assert.Single(DesignBuild.Run(Design(1.2)).RoadTiles);
        var approaches = Approaches(tile);
        Assert.True(approaches.Count == 2, string.Join(" || ", tile.Transitions.Select(Show)));
        foreach (var t in approaches)
        {
            var pocket = Assert.Single(t.Strips, s => s.Id == MouthPlanner.LeftPocketId);
            var island = Assert.Single(t.Strips, s => s.Kind == StripKind.Island);
            Assert.True(island.Widths.Min() < 0.01f && Math.Abs(island.Widths.Max() - 1.2f) < 0.02f, Show(t));
            // the carriageway is wider at the mouth by what the median lacks, and no narrower than the street anywhere
            // (the departing side's exit hatch, lining its lanes up across the junction, left out)
            float mouth = t.Strips.Sum(s => s.Kind is StripKind.CarLane or StripKind.Island ? s.Widths[0] : 0);
            float street = t.Strips.Sum(s => s.Kind is StripKind.CarLane or StripKind.Island ? s.Widths[^1] : 0);
            float grown = Math.Abs(mouth - street);
            Assert.True(Math.Abs(grown - (pocket.Widths.Max() - 1.2f + RightPocketWidth(t))) < 0.1f, $"grown {grown:0.00}: " + Show(t));
        }
    }

    [Fact]
    public void Without_a_left_pocket_the_median_runs_on_to_the_mouth()
    {
        // (Highbury Ave S: dropped at the mouth, the median came back as hatches the transition's first section missed)
        var tile = Assert.Single(DesignBuild.Run(Design(6.3, lefts: false)).RoadTiles);
        var islands = tile.Transitions.SelectMany(t => t.Strips.Where(s => s.Kind == StripKind.Island).Select(s => (t, s))).ToList();
        Assert.NotEmpty(islands);
        Assert.DoesNotContain(islands, x => x.t.Strips.Any(s => s.Id == MouthPlanner.LeftPocketId));
        foreach (var (t, s) in islands)
            Assert.True(s.Widths.All(w => Math.Abs(w - 6.3f) < 0.02f), Show(t));
    }

    [Fact]
    public void A_short_street_between_two_lights_has_one_median()
    {
        // (Highbury Ave: one transition for both ends of a short street; the median left of the centre line at each end came
        // out twice, the lanes beside it a median's width off the far mouth, and the junction was left to the old layout)
        var design = Design(6.3);
        design.Roads[1].Points = [new(500, 500), new(560, 500)];
        design.Roads[1].Stretches![0].To = 60;
        design.Roads.Add(new DesignRoad
        {
            Id = "E2", Points = [new(560, 500), new(950, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
            Highway = "primary", Profile = Arterial(6.3),
            Stretches = [new DesignStretch { From = 0, To = 390, LanesForward = 2, LanesBackward = 2, TurnBackward = Turns("left", "", "", "right") }],
        });
        design.Roads.Add(new DesignRoad { Id = "S2", Points = [new(560, 100), new(560, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
        design.Roads.Add(new DesignRoad { Id = "N2", Points = [new(560, 500), new(560, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
        design.Signals.Add(new DesignSignal { Id = "J2", At = new(560, 500) });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        Assert.Contains(tile.Transitions, t => t.Strips.Any(s => s.Kind == StripKind.Island));
        foreach (var t in tile.Transitions)
            Assert.True(t.Strips.Count(s => s.Kind == StripKind.Island) <= 1, Show(t));
    }

    private static float RightPocketWidth(RoadTransition t) =>
        t.Strips.Where(s => PocketRules.Right.Owns(s.Id)).Sum(s => s.Widths.Max());
}
