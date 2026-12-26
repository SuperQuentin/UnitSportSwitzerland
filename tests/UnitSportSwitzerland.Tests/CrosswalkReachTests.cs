using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2567: an OSM crossing node belongs to the junction arm it lies on by its distance from the arm's mouth, not from the junction
/// node. Where the node sits deep inside a wide junction (#2492's merged dual carriageways cross at the middle of their median),
/// the crossing by the kerb is further from the node than <c>CrossingReach</c>, and the arm lost its crosswalk.
/// #2725: and along the arm's own link, where one line runs on through several junctions (OSM's ways).
/// </summary>
public sealed class CrosswalkReachTests
{
    /// <summary>
    /// A lit crossroads: a six-lane main road east-west, two streets north and south. OSM maps one crossing, on the north street
    /// <paramref name="crossingAlong"/> m from the junction node.
    /// </summary>
    private static RoadDesign WideCrossroads(double crossingAlong) => new()
    {
        Name = "crosswalk-reach",
        Area = new DesignArea { Origin = new(2930000, 1330000), TilesE = 1, TilesN = 1 },
        Roads =
        [
            new DesignRoad
            {
                Id = "W", Points = [new(100, 500), new(900, 500)], Class = "10m Strasse", Importance = "Durchgangsstrasse", Owner = "Kanton",
                Highway = "primary", Sidewalk = "both",
                Stretches = [new DesignStretch { From = 0, To = 800, LanesForward = 3, LanesBackward = 3 }],
            },
            new DesignRoad { Id = "N", Points = [new(500, 500), new(500, 900)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary", Sidewalk = "both" },
            new DesignRoad { Id = "S", Points = [new(500, 100), new(500, 500)], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary", Sidewalk = "both" },
        ],
        Signals = [new DesignSignal { Id = "L", At = new(500, 500) }],
        Crossings = [new DesignCrossing { Id = "X", Road = "N", Along = crossingAlong, Kind = "traffic_signals" }],
    };

    [Fact]
    public void A_mapped_crossing_near_a_wide_junctions_mouth_keeps_its_crosswalk_though_far_from_the_node()
    {
        var build = DesignBuild.Run(WideCrossroads(crossingAlong: 36));
        var tile = Assert.Single(build.RoadTiles);
        var signal = Assert.Single(tile.Signals);
        // the junction maps its crossings (#711): the north arm alone has one, so it alone has walkers' heads and a crosswalk
        var walked = signal.Plan.Arms.Where(a => a.Pedestrians).ToList();
        var arm = Assert.Single(walked);
        double north = Math.Sin(arm.Heading);
        Assert.True(north > 0.9, $"the arm with the crosswalk points north (heading {arm.Heading:F2}; arms {string.Join(", ", signal.Plan.Arms.Select(a => $"{a.Heading:F2}{(a.Pedestrians ? " walked" : "")}"))})");
        // its bars lie across the north street, between the main road's kerb and the mapped node
        var bars = tile.Paint.Where(p => p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles).ToList();
        Assert.NotEmpty(bars);
        foreach (var b in bars)
        {
            var (x, n) = Centroid(b, tile.Id);
            Assert.InRange(x, 500 - 10, 500 + 10);
            Assert.InRange(n, 500 + 5, 500 + 36 + 2);
        }
    }

    [Fact]
    public void A_crossing_between_two_junctions_goes_to_the_nearer_mouth_and_is_drawn_once()
    {
        // the north street meets an unlit cross street 40 m up: the crossing 22 m from the lit node is nearer the other node (18 m),
        // but nearer the lit junction's mouth, its kerb being set far back by the six-lane road
        var design = WideCrossroads(crossingAlong: 22);
        design.Crossings[0].Kind = "marked";
        CrossStreet(design);
        var build = DesignBuild.Run(design);
        var tile = Assert.Single(build.RoadTiles);
        var signal = Assert.Single(tile.Signals);
        var arm = Assert.Single(signal.Plan.Arms, a => a.Pedestrians);
        Assert.True(Math.Sin(arm.Heading) > 0.9, $"the lit junction's north arm has the crosswalk (heading {arm.Heading:F2})");
        // one crosswalk on the link between the two junctions, not one from each
        var onLink = tile.Paint.Where(p => p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles)
            .Select(p => Centroid(p, tile.Id)).Where(c => Math.Abs(c.E - 500) < 10 && c.N > 505 && c.N < 535).ToList();
        Assert.Single(onLink);
    }

    [Fact]
    public void A_signalled_crossing_nearer_an_unlit_neighbours_mouth_stays_with_the_lights()
    {
        // 32 m up the north street, 8 m short of the unlit cross street: nearer its mouth, but OSM puts it at the lights
        var design = WideCrossroads(crossingAlong: 32);
        CrossStreet(design);
        var build = DesignBuild.Run(design);
        var tile = Assert.Single(build.RoadTiles);
        var signal = Assert.Single(tile.Signals);
        var arm = Assert.Single(signal.Plan.Arms, a => a.Pedestrians);
        Assert.True(Math.Sin(arm.Heading) > 0.9, $"the lit junction's north arm has the crosswalk (heading {arm.Heading:F2})");
        var onLink = tile.Paint.Where(p => p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles)
            .Select(p => Centroid(p, tile.Id)).Where(c => Math.Abs(c.E - 500) < 10 && c.N > 505 && c.N < 535).ToList();
        Assert.Single(onLink);
    }

    [Fact]
    public void A_second_signalled_crossing_by_an_unlit_neighbour_stays_with_it_when_the_lights_have_their_own()
    {
        // Geneva (#2567): the lit arm draws its first crossing, 14 m up; the one 34 m up, by the unlit cross street, is that junction's,
        // or nobody draws it
        var design = WideCrossroads(crossingAlong: 14);
        design.Crossings.Add(new DesignCrossing { Id = "Y", Road = "N", Along = 34, Kind = "traffic_signals" });
        CrossStreet(design);
        var build = DesignBuild.Run(design);
        var tile = Assert.Single(build.RoadTiles);
        var onLink = tile.Paint.Where(p => p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles)
            .Select(p => Centroid(p, tile.Id)).Where(c => Math.Abs(c.E - 500) < 10 && c.N > 505 && c.N < 540).ToList();
        Assert.True(onLink.Count == 2, $"two crosswalks on the link, by the lights and by the cross street (found at N {string.Join(", ", onLink.Select(c => $"{c.N:F1}"))})");
        Assert.Contains(onLink, c => c.N < 522);
        Assert.Contains(onLink, c => c.N > 525);
    }

    [Fact]
    public void A_zebra_on_a_short_street_to_the_lights_is_the_lights_though_nearer_the_unlit_end()
    {
        // Geneva (#2567): the cross street 25 m up makes the north street a street inside the lights (#348), where the unlit end
        // draws nothing; the zebra 3 m short of the cross street is the lights', or nobody draws it
        var design = WideCrossroads(crossingAlong: 22);
        design.Crossings[0].Kind = "marked";
        CrossStreet(design, at: 25);
        var build = DesignBuild.Run(design);
        var tile = Assert.Single(build.RoadTiles);
        var signal = Assert.Single(tile.Signals);
        var arm = Assert.Single(signal.Plan.Arms, a => a.Pedestrians);
        Assert.True(Math.Sin(arm.Heading) > 0.9, $"the lit junction's north arm has the crosswalk (heading {arm.Heading:F2})");
        var onLink = tile.Paint.Where(p => p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles)
            .Select(p => Centroid(p, tile.Id)).Where(c => Math.Abs(c.E - 500) < 10 && c.N > 505 && c.N < 525).ToList();
        Assert.Single(onLink);
    }

    // #2725: an OSM way runs on through its junctions, so one source line holds several links. A crossing is measured along the
    // line from the arm's own link, not from the line's end: the cross street below sits on the north street's single line.

    [Fact]
    public void A_crossing_by_the_lights_is_not_copied_to_a_junction_further_along_the_same_line()
    {
        // the lights' crossing 14 m up; the unlit cross street 40 m up read it 14 m out on its north arm, from the line's start
        var design = WideCrossroads(crossingAlong: 14);
        CrossStreetOnOneLine(design);
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var north = OnNorthStreet(tile, 505, 600);
        Assert.True(north.Count == 1 && north[0].N < 530, $"one crosswalk, by the lights (found at N {string.Join(", ", north.Select(c => $"{c.N:F1}"))})");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_crossing_just_past_a_junction_on_a_line_running_through_it_is_drawn(bool drawnSouthward)
    {
        // 12 m past the cross street (52 m up the line): too far from the line's start for either junction to read it
        var design = WideCrossroads(crossingAlong: 52);
        CrossStreetOnOneLine(design, reversed: drawnSouthward);
        if (drawnSouthward) design.Crossings[0].Along = 400 - 52;
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var north = OnNorthStreet(tile, 541, 600);
        Assert.True(north.Count == 1 && north[0].N > 545 && north[0].N < 560, $"one crosswalk just north of the cross street (found at N {string.Join(", ", north.Select(c => $"{c.N:F1}"))})");
    }

    [Fact]
    public void A_crossing_at_a_cut_between_two_links_of_one_line_is_drawn_once()
    {
        // OSM's crossing node on the junction node itself: both links of the line end there; one arm draws it, not both
        var design = WideCrossroads(crossingAlong: 40);
        design.Crossings[0].Kind = "marked";
        CrossStreetOnOneLine(design);
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var near = OnNorthStreet(tile, 520, 565);
        Assert.True(near.Count == 1, $"one crosswalk at the cross street (found at N {string.Join(", ", near.Select(c => $"{c.N:F1}"))})");
    }

    /// <summary>The cross street of <see cref="CrossStreet"/>, the north street left one line through it as OSM's ways run on.</summary>
    private static void CrossStreetOnOneLine(RoadDesign design, double at = 40, bool reversed = false)
    {
        var north = design.Roads.Single(r => r.Id == "N");
        if (reversed) north.Points = [new(500, 900), new(500, 500)];
        foreach (var (id, x) in new[] { ("QW", 300.0), ("QE", 700.0) })
            design.Roads.Add(new DesignRoad { Id = id, Points = [new(x, 500 + at), new(500, 500 + at)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential", Sidewalk = "both" });
    }

    /// <summary>The crosswalks across the north street between <paramref name="from"/> and <paramref name="to"/> m north.</summary>
    private static List<(double E, double N)> OnNorthStreet(RoadTile tile, double from, double to) =>
        tile.Paint.Where(p => p.Type == PaintType.YellowSolid && p.Shape == PaintShape.Triangles)
            .Select(p => Centroid(p, tile.Id)).Where(c => Math.Abs(c.E - 500) < 10 && c.N > from && c.N < to).ToList();

    /// <summary>
    /// An unlit cross street <paramref name="at"/> m up the north street: the north street ends there and goes on as another line, as TLM's lines end at
    /// their junctions, the cross street's halves end on it.
    /// </summary>
    private static void CrossStreet(RoadDesign design, double at = 40)
    {
        var north = design.Roads.Single(r => r.Id == "N");
        north.Points = [new(500, 500), new(500, 500 + at)];
        design.Roads.Add(new DesignRoad { Id = "N2", Points = [new(500, 500 + at), new(500, 900)], Class = north.Class, Importance = north.Importance, Owner = north.Owner, Highway = north.Highway, Sidewalk = north.Sidewalk });
        foreach (var (id, x) in new[] { ("QW", 300.0), ("QE", 700.0) })
            design.Roads.Add(new DesignRoad { Id = id, Points = [new(x, 500 + at), new(500, 500 + at)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential", Sidewalk = "both" });
    }

    /// <summary>A primitive's middle in the design's plane: metres east and north of the area's origin.</summary>
    private static (double E, double N) Centroid(RoadPaint p, TileId tile)
    {
        double x = 0, z = 0;
        int k = p.Vertices.Length / 3;
        for (int i = 0; i < p.Vertices.Length; i += 3) { x += p.Vertices[i]; z += p.Vertices[i + 2]; }
        return (tile.E * 1000.0 + x / k - 2930000, tile.N * 1000.0 + 1000 - z / k - 1330000);
    }
}
