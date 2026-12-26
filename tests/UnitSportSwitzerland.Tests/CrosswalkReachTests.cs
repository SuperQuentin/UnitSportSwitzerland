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

    // #2876: London's signals spread over several nodes leave an arm a link of a few metres, and the street runs on as another
    // line from a plain node (two links meet) with the crossing on it.

    [Fact]
    public void A_crossing_on_the_next_line_past_a_plain_node_walks_the_arm()
    {
        // the north street ends 10 m up and goes on as another line, nothing joining there; OSM's crossing is 6 m along that one
        var design = WideCrossroads(crossingAlong: 6);
        SplitNorth(design, at: 10);
        design.Crossings[0].Road = "N2";
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var signal = Assert.Single(tile.Signals);
        var arm = Assert.Single(signal.Plan.Arms, a => a.Pedestrians);
        Assert.True(Math.Sin(arm.Heading) > 0.9, $"the north arm has the crosswalk (heading {arm.Heading:F2})");
        Assert.Single(OnNorthStreet(tile, 505, 600));
    }

    [Fact]
    public void A_signalled_crossing_past_a_plain_node_stays_with_the_lights_not_the_unlit_junction_beyond()
    {
        // London (Talbot at Horton): the crossing's line runs from a plain node 10 m up to an unlit cross street 40 m up; the crossing
        // 32 m up is nearer that junction's mouth, but signalled and the lights' first; read from the plain node, the unlit end had it
        var design = WideCrossroads(crossingAlong: 22);
        SplitNorth(design, at: 10);
        design.Crossings[0].Road = "N2";
        var n2 = design.Roads.Single(r => r.Id == "N2");
        n2.Points = [new(500, 510), new(500, 540)];
        design.Roads.Add(new DesignRoad { Id = "N3", Points = [new(500, 540), new(500, 900)], Class = n2.Class, Importance = n2.Importance, Owner = n2.Owner, Highway = n2.Highway, Sidewalk = n2.Sidewalk });
        foreach (var (id, x) in new[] { ("QW", 300.0), ("QE", 700.0) })
            design.Roads.Add(new DesignRoad { Id = id, Points = [new(x, 540), new(500, 540)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential", Sidewalk = "both" });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var signal = Assert.Single(tile.Signals);
        var arm = Assert.Single(signal.Plan.Arms, a => a.Pedestrians);
        Assert.True(Math.Sin(arm.Heading) > 0.9, $"the lit junction's north arm has the crosswalk (heading {arm.Heading:F2})");
        Assert.Single(OnNorthStreet(tile, 505, 535));
    }

    [Fact]
    public void A_crossing_between_two_merged_members_walks_the_merged_junctions_arm_on_past_it()
    {
        // London (Thompson at Adelaide): an unlit side street 16 m east meets the main road, its core overlapping the lights', so the
        // two are planned as one junction; OSM's crossing is on the main road 8 m east of the lit node, under the merged core
        var (signal, arms) = MergedCore(crossingEast: 8);
        Assert.True(signal.Plan.Arms.Count == 5, $"one merged junction of five arms (arms {arms})");
        var east = Assert.Single(signal.Plan.Arms, a => Math.Cos(a.Heading) > 0.9);
        Assert.True(east.Pedestrians, $"the merged junction's east arm is walked (arms {arms})");
        Assert.False(Assert.Single(signal.Plan.Arms, a => Math.Sin(a.Heading) < -0.9).Pedestrians, $"the south arm, which OSM does not cross, is not (arms {arms})");
    }

    [Fact]
    public void A_crossing_in_a_merged_core_far_nearer_another_arms_mouth_does_not_walk_the_arm_on_its_line()
    {
        // London (Western Road at Wharncliffe Road): the crossing lies on the east arm's line but at the lit node, by the other arms'
        // mouths, about twice as far from the east arm's; the east arm, the only one on its line, took it and drew it mid-core
        var (signal, arms) = MergedCore(crossingEast: 0.5);
        Assert.True(signal.Plan.Arms.Count == 5, $"one merged junction of five arms (arms {arms})");
        Assert.False(Assert.Single(signal.Plan.Arms, a => Math.Cos(a.Heading) > 0.9).Pedestrians, $"the east arm is not walked (arms {arms})");
    }

    /// <summary>
    /// The lights of <see cref="WideCrossroads"/> with an unlit side street 16 m east, planned as one junction with them; OSM's crossing
    /// on the main road <paramref name="crossingEast"/> m east of the lit node, and one on the north street so the lights map theirs.
    /// </summary>
    private static (RoadSignal Signal, string Arms) MergedCore(double crossingEast)
    {
        var design = WideCrossroads(crossingAlong: 6);
        var w = design.Roads.Single(r => r.Id == "W");
        w.Points = [new(100, 500), new(500, 500)];
        w.Stretches = [new DesignStretch { From = 0, To = 400, LanesForward = 3, LanesBackward = 3 }];
        design.Roads.Add(new DesignRoad { Id = "E", Points = [new(500, 500), new(900, 500)], Class = w.Class, Importance = w.Importance, Owner = w.Owner, Highway = w.Highway, Sidewalk = w.Sidewalk,
            Stretches = [new DesignStretch { From = 0, To = 400, LanesForward = 3, LanesBackward = 3 }] });
        design.Roads.Add(new DesignRoad { Id = "T", Points = [new(516, 700), new(516, 500)], Class = "4m Strasse", Importance = "k_W", Owner = "Gemeinde", Highway = "residential", Sidewalk = "both" });
        design.Crossings[0] = new DesignCrossing { Id = "X", Road = "E", Along = crossingEast, Kind = "traffic_signals" };
        // a crossing on the north street too: the junction maps its crossings (#711), so only the arms OSM crosses are walked
        design.Crossings.Add(new DesignCrossing { Id = "Y", Road = "N", Along = 20, Kind = "traffic_signals" });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var signal = Assert.Single(tile.Signals);
        return (signal, string.Join(", ", signal.Plan.Arms.Select(a => $"{a.Heading:F2}{(a.Pedestrians ? " walked" : "")}")));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(25)]
    public void A_signalled_crossing_just_past_a_tracks_junction_is_drawn_once_by_the_lights(double at)
    {
        // London (Frontenac Road, #2910): two cycle tracks join the north street <at> m up, one line running on through them; OSM's
        // signalled crossing lies 1 m past that junction. The lights had it, and the tracks' junction drew it a second time (nearer,
        // the two are planned as one junction)
        var design = WideCrossroads(crossingAlong: at + 1);
        foreach (var (id, x) in new[] { ("TW", 300.0), ("TE", 700.0) })
            design.Roads.Add(new DesignRoad { Id = id, Points = [new(x, 500 + at), new(500, 500 + at)], Class = "2m Weg", Importance = "k_W", Owner = "Gemeinde", Highway = "track" });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        var signal = Assert.Single(tile.Signals);
        var arm = Assert.Single(signal.Plan.Arms, a => a.Pedestrians);
        Assert.True(Math.Sin(arm.Heading) > 0.9, $"the lit junction's north arm has the crosswalk (heading {arm.Heading:F2})");
        var north = OnNorthStreet(tile, 505, 545);
        Assert.True(north.Count == 1, $"one crosswalk up the north street (found at N {string.Join(", ", north.Select(c => $"{c.N:F1}"))})");
    }

    [Fact]
    public void A_signalled_crossing_just_past_an_unlit_cross_street_is_that_junctions_alone()
    {
        // the same 1 m past a cross street 25 m up (nearer, the two would be planned as one junction): the crossing lies on that
        // junction's arm on past it, and the lights do not reach through a junction where cars turn
        var design = WideCrossroads(crossingAlong: 26);
        CrossStreetOnOneLine(design, at: 25);
        // a crossing on the south street too: the lights map their crossings (#711), so only the arms OSM crosses are walked
        design.Crossings.Add(new DesignCrossing { Id = "Y", Road = "S", Along = 380, Kind = "traffic_signals" });
        var tile = Assert.Single(DesignBuild.Run(design).RoadTiles);
        Assert.DoesNotContain(Assert.Single(tile.Signals).Plan.Arms, a => a.Pedestrians && Math.Sin(a.Heading) > 0.9);
        var north = OnNorthStreet(tile, 505, 545);
        Assert.True(north.Count == 1 && north[0].N > 525, $"one crosswalk, past the cross street (found at N {string.Join(", ", north.Select(c => $"{c.N:F1}"))})");
    }

    /// <summary>The north street ending <paramref name="at"/> m up and going on as line <c>N2</c>, nothing else meeting there.</summary>
    private static void SplitNorth(RoadDesign design, double at)
    {
        var north = design.Roads.Single(r => r.Id == "N");
        north.Points = [new(500, 500), new(500, 500 + at)];
        design.Roads.Add(new DesignRoad { Id = "N2", Points = [new(500, 500 + at), new(500, 900)], Class = north.Class, Importance = north.Importance, Owner = north.Owner, Highway = north.Highway, Sidewalk = north.Sidewalk });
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
