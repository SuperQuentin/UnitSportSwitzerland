using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The rules that make an airport's network from what is mapped (#2580), on small made-up airports.</summary>
public class AirportSiteBuilderTests
{
    private static readonly GeoPoint Ontario = new(43.0356, -81.1539, 240);

    private static AirportSite Build(IEnumerable<AirportFeature> features, SiteSurvey? survey = null) =>
        AirportSiteBuilder.Build(new AirportSite { Code = "TEST", Origin = Ontario }, features.ToList(), survey);

    private static SitePoint P(double x, double y) => new(x, y);

    private static SitePoint[] Rect(double x0, double y0, double x1, double y1) => [P(x0, y0), P(x1, y0), P(x1, y1), P(x0, y1)];

    private static AirportFeature Runway(double length = 2000, params (string, string)[] tags) =>
        AirportFeature.Line("way/1", [P(0, 0), P(length / 2, 0), P(length, 0)], [("aeroway", "runway"), .. tags]);

    /// <summary>A runway, a parallel taxiway 200 m south with one exit in the middle, and an apron with a terminal south of it.</summary>
    private static List<AirportFeature> Small(double length = 2000) =>
    [
        Runway(length),
        AirportFeature.Line("way/2", [P(length / 2, 0), P(length / 2, -200)], ("aeroway", "taxiway"), ("ref", "B")),
        AirportFeature.Line("way/3", [P(100, -200), P(length / 2, -200), P(length - 100, -200)], ("aeroway", "taxiway"), ("ref", "A")),
        AirportFeature.Area("way/4", Rect(length / 2 - 150, -400, length / 2 + 150, -215), ("aeroway", "apron")),
        AirportFeature.Area("way/5", Rect(length / 2 - 90, -440, length / 2 + 90, -400), ("aeroway", "terminal"), ("building", "yes")),
    ];

    private static void EveryStandReachesEveryRunway(AirportSite site)
    {
        var routes = new TaxiRoutes(site.Taxi);
        Assert.NotEmpty(site.Stands);
        foreach (var s in site.Stands)
            foreach (var r in site.Runways)
            {
                var way = routes.ToRunway(s, r.Id);
                Assert.True(way != null, $"stand {s.Id} does not reach {r.Id}");
                Assert.Equal(TaxiNodeKind.Stand, site.Taxi.Nodes[way![0]].Kind);
            }
    }

    // ---- mapped bridges (#3346) --------------------------------------------------------------------

    /// <summary>The line is painted on to 15 m before the wall, the aircraft's door and the bridge's cab are 13 m before its end.</summary>
    [Fact]
    public void A_stand_stops_where_its_bridge_is_at_the_door()
    {
        AirportFeature[] line = [AirportFeature.Line("way/10", [P(1000, -200), P(1000, -385)], ("aeroway", "parking_position"), ("ref", "7"))];
        AirportFeature Bridge(double x, double y) => AirportFeature.Line("way/11", [P(1018, -400), P(1018, -380), P(x, y)], ("aeroway", "jet_bridge"), ("ref", "7"));
        SiteStand At(params AirportFeature[] more) => Assert.Single(Build([.. Small(), .. line, .. more]).Stands, s => s.Id == "7");
        Assert.Equal(-385, At().At.Y, 1);
        Assert.Equal(-372, At(Bridge(1004, -372)).At.Y, 1);
        // drawn across the nose, or waiting off the stand, it tells nothing; nor a few metres
        Assert.Equal(-385, At(Bridge(997, -372)).At.Y, 1);
        Assert.Equal(-385, At(Bridge(1014, -372)).At.Y, 1);
        Assert.Equal(-385, At(Bridge(1004, -381)).At.Y, 1);
        Assert.Equal(180, At(Bridge(1004, -372)).Heading, 1);
    }

    /// <summary>A line from one taxiway to another past a building: which way it is rolled along nothing tells but the bridge, which is on the aircraft's left.</summary>
    [Theory]
    [InlineData(-400, -308, 270)]
    [InlineData(-230, -292, 90)]
    public void A_bridge_tells_which_way_a_line_between_two_taxiways_is_rolled_along(double wall, double cab, double heading)
    {
        var site = Build([.. Small(),
            AirportFeature.Line("way/10", [P(900, -200), P(900, -300)], ("aeroway", "taxiway")), AirportFeature.Line("way/12", [P(1100, -200), P(1100, -300)], ("aeroway", "taxiway")),
            AirportFeature.Line("way/13", [P(900, -300), P(1100, -300)], ("aeroway", "parking_position"), ("ref", "8")),
            AirportFeature.Area("way/14", Rect(985, -230, 1015, -212), ("aeroway", "terminal"), ("building", "yes")),
            AirportFeature.Line("way/11", [P(1000, wall), P(1000, cab)], ("aeroway", "jet_bridge"), ("ref", "8"))]);
        var s = Assert.Single(site.Stands, s => s.Id == "8");
        Assert.Equal(heading, s.Heading, 1);
        Assert.InRange(s.At.DistanceTo(P(1000, -300)), 0, 1);
        Assert.Equal(StandKind.Contact, s.Kind);
        Assert.Equal(wall < -300 ? "way/5" : "way/14", s.Terminal);
    }

    // ---- runways ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("9/27", "09", "27")]
    [InlineData("15L/33R", "15L", "33R")]
    [InlineData("36/18", "36", "18")]
    public void Designators_are_read(string reference, string a, string b) => Assert.Equal((a, b), RunwayRules.Designators(reference));

    [Theory]
    [InlineData("H1")]
    [InlineData("H01/H19")]
    [InlineData("37/19")]
    [InlineData("")]
    public void Other_refs_are_no_designators(string reference) => Assert.Null(RunwayRules.Designators(reference));

    [Theory]   // published variations: London ON 9-10° W, Geneva and Zurich 3° E, Sydney 12-13° E, Anchorage 14-15° E
    [InlineData(43.04, -81.15, -9.5)]
    [InlineData(46.24, 6.11, 3)]
    [InlineData(47.46, 8.55, 3.3)]
    [InlineData(-33.95, 151.18, 12.7)]
    [InlineData(61.17, -150.0, 15)]
    public void Declination_is_good_to_a_few_degrees(double lat, double lon, double expected) =>
        Assert.InRange(MagneticField.Declination(lat, lon), expected - 3, expected + 3);

    [Fact]
    public void An_unnamed_runway_gets_its_numbers_width_and_class()
    {
        // true 090 in London, Ontario is about 099 on the compass: runway 10/28
        var rw = Assert.Single(Build([Runway()]).Runways);
        Assert.Equal("10/28", rw.Ref);
        Assert.Equal(90, rw.A.Heading, 3);
        Assert.True(rw.IsInferred(nameof(RunwayEnd.Designator)));
        Assert.Equal(45, rw.Width);
        Assert.True(rw.IsInferred(nameof(SiteRunway.Width)));
        Assert.Equal(4, rw.CodeNumber);
    }

    [Fact]
    public void Tags_win_over_rules_and_the_lower_designator_comes_first()
    {
        // drawn from the 27 end
        var rw = Assert.Single(Build([AirportFeature.Line("way/1", [P(2000, 0), P(0, 0)], ("aeroway", "runway"), ("ref", "27/09"), ("width", "200 ft"), ("surface", "grass"))]).Runways);
        Assert.Equal(("09", "27"), (rw.A.Designator, rw.B.Designator));
        Assert.Equal(P(0, 0), rw.A.At);
        Assert.Equal(60.96, rw.Width, 6);
        Assert.False(rw.IsInferred(nameof(SiteRunway.Width)));
        Assert.Equal(SiteSurface.Grass, rw.Surface);
    }

    [Fact]
    public void Pieces_join_into_one_runway_with_a_displaced_threshold()
    {
        var rw = Assert.Single(Build(
        [
            AirportFeature.Line("way/2", [P(300, 0), P(1500, 0)], ("aeroway", "runway"), ("ref", "09/27"), ("width", "45")),
            AirportFeature.Line("way/3", [P(300, 0), P(0, 0)], ("aeroway", "runway"), ("runway", "displaced_threshold")),
            AirportFeature.Line("way/4", [P(1500, 0), P(2500, 0)], ("aeroway", "runway"), ("ref", "09/27")),
        ]).Runways);
        Assert.Equal(2500, rw.Length, 6);
        Assert.Equal(P(0, 0), rw.A.At);
        Assert.Equal(300, rw.A.Threshold.X, 6);
        Assert.Equal(rw.B.At, rw.B.Threshold);
    }

    [Fact]
    public void Unnamed_parallels_are_left_and_right()
    {
        var site = Build([Runway(), AirportFeature.Line("way/9", [P(0, 400), P(1900, 400)], ("aeroway", "runway"))]);
        // flying east, the northern one is on the left
        Assert.Equal("10L/28R", site.Runways.Single(r => r.A.At.Y > 0).Ref);
        Assert.Equal("10R/28L", site.Runways.Single(r => r.A.At.Y == 0).Ref);
    }

    [Theory]
    [InlineData(4, RunwayApproach.Precision, 90)]
    [InlineData(3, RunwayApproach.NonPrecision, 75)]
    [InlineData(2, RunwayApproach.NonPrecision, 40)]
    [InlineData(1, RunwayApproach.Visual, 30)]
    public void Hold_distances_are_annex_14s(int code, RunwayApproach approach, double metres) => Assert.Equal(metres, RunwayRules.HoldDistance(code, approach));

    // ---- the taxi graph ---------------------------------------------------------------------------

    [Fact]
    public void An_exit_without_a_holding_position_gets_one_at_the_distance()
    {
        var hold = Assert.Single(Build(Small()).Taxi.Nodes, n => n.Kind == TaxiNodeKind.Hold);
        Assert.Equal(Provenance.Inferred, hold.Provenance);
        Assert.Equal(-90, hold.At.Y, 6);
        Assert.Equal("10/28", hold.Runway);
    }

    [Fact]
    public void A_mapped_holding_position_is_kept_and_tied_to_its_runway()
    {
        var f = Small();
        f.Add(AirportFeature.Node("node/1", P(1002, -120), ("aeroway", "holding_position"), ("holding_position:type", "runway"), ("ref", "B")));
        f.Add(AirportFeature.Node("node/2", P(500, -200), ("aeroway", "holding_position"), ("holding_position:type", "intermediate")));
        var site = Build(f);
        var hold = Assert.Single(site.Taxi.Nodes, n => n.Kind == TaxiNodeKind.Hold);
        Assert.Equal((Provenance.Mapped, "10/28", "B"), (hold.Provenance, hold.Runway, hold.Ref));
        Assert.Equal(1000, hold.At.X, 6);   // on its taxiway
        Assert.Null(Assert.Single(site.Taxi.Nodes, n => n.Kind == TaxiNodeKind.HoldTaxi).Runway);
    }

    [Fact]
    public void Gaps_and_islands_are_linked()
    {
        var f = Small();
        // stops 12 m short of the runway; and a taxiway of its own far off, with a stand on it
        f[1] = AirportFeature.Line("way/2", [P(1000, -12), P(1000, -190)], ("aeroway", "taxiway"));
        f.Add(AirportFeature.Line("way/7", [P(200, -700), P(400, -700)], ("aeroway", "taxiway")));
        f.Add(AirportFeature.Line("way/8", [P(300, -700), P(300, -760)], ("aeroway", "parking_position"), ("ref", "X1")));
        var site = Build(f);
        Assert.Contains(site.Taxi.Edges, e => e.Provenance == Provenance.Inferred && e.Kind == TaxiEdgeKind.Taxiway);
        EveryStandReachesEveryRunway(site);
    }

    [Fact]
    public void A_crossing_without_a_shared_point_is_a_node()
    {
        var site = Build([Runway(), AirportFeature.Line("way/2", [P(700, 300), P(700, -300)], ("aeroway", "taxiway")),
            AirportFeature.Line("way/3", [P(700, -300), P(700, -360)], ("aeroway", "parking_position"), ("ref", "1"))]);
        Assert.Contains(site.Taxi.Nodes, n => n.Kind == TaxiNodeKind.Runway && n.At.DistanceTo(P(700, 0)) < 0.01);
        Assert.Equal(2, site.Taxi.Nodes.Count(n => n.Kind == TaxiNodeKind.Hold));   // one each side
        EveryStandReachesEveryRunway(site);
    }

    // ---- stands and gates -------------------------------------------------------------------------

    [Fact]
    public void A_terminal_without_stands_gets_them_side_by_side_with_gates_in_walking_order()
    {
        var site = Build(Small());
        Assert.Equal(4, site.Stands.Count);   // 180 m of wall, 40.5 m each
        Assert.All(site.Stands, s =>
        {
            Assert.Equal((Provenance.Inferred, StandKind.Contact, AircraftCode.C), (s.Provenance, s.Kind, s.Size));
            Assert.Equal(180, s.Heading, 6);
            Assert.Equal(-385, s.At.Y, 6);
            Assert.Null(s.Excludes);
        });
        Assert.Equal(["1", "2", "3", "4"], site.Gates.Select(g => g.Ref));
        // one after the other along the wall
        var xs = site.Gates.Select(g => g.At.X).ToList();
        Assert.True(xs.SequenceEqual(xs.Order()) || xs.SequenceEqual(xs.OrderDescending()));
        Assert.All(site.Gates, g => { Assert.Equal(-400, g.At.Y, 6); Assert.Equal(0, g.Facing % 360, 6); });
        EveryStandReachesEveryRunway(site);
    }

    [Fact]
    public void Surveyed_paving_bounds_the_inferred_stands()
    {
        // only the eastern half of the apron is paved
        var site = Build(Small(), new SiteSurvey { Paved = p => p.X > 1000 && p.Y > -400 });
        Assert.InRange(site.Stands.Count, 1, 2);
        Assert.All(site.Stands, s => Assert.True(s.At.X > 1000));
    }

    [Fact]
    public void Contact_and_remote_stands_are_told_apart_and_gates_take_their_stands_names()
    {
        var f = Small();
        f.Add(AirportFeature.Line("way/21", [P(950, -200), P(950, -385)], ("aeroway", "parking_position"), ("ref", "7")));
        f.Add(AirportFeature.Line("way/22", [P(1000, -385), P(1000, -200)], ("aeroway", "parking_position"), ("ref", "8")));
        f.Add(AirportFeature.Node("node/23", P(300, -260), ("aeroway", "parking_position"), ("ref", "30")));
        var site = Build(f);
        Assert.Equal(3, site.Stands.Count);
        var s7 = site.Stands.Single(s => s.Ref == "7");
        Assert.Equal((StandKind.Contact, 180.0), (s7.Kind, Math.Round(s7.Heading, 6)));
        Assert.Equal(180, site.Stands.Single(s => s.Ref == "8").Heading, 6);   // drawn the other way round
        Assert.Equal(StandKind.Remote, site.Stands.Single(s => s.Ref == "30").Kind);
        Assert.Equal(["7", "8"], site.Gates.Where(g => g.Stand != null).Select(g => g.Ref).Order());
        EveryStandReachesEveryRunway(site);
    }

    [Fact]
    public void Mapped_gates_go_to_the_stand_of_their_number_and_the_rest_are_bus_gates()
    {
        var f = Small();
        f.Add(AirportFeature.Line("way/21", [P(950, -200), P(950, -385)], ("aeroway", "parking_position"), ("ref", "51")));
        f.Add(AirportFeature.Line("way/22", [P(1000, -200), P(1000, -385)], ("aeroway", "parking_position"), ("ref", "52")));
        // indoors, the wrong way round for "nearest"
        f.Add(AirportFeature.Node("node/31", P(985, -415), ("aeroway", "gate"), ("ref", "A51"), ("level", "1")));
        f.Add(AirportFeature.Node("node/32", P(965, -415), ("aeroway", "gate"), ("ref", "A52"), ("level", "1")));
        f.Add(AirportFeature.Node("node/33", P(1080, -415), ("aeroway", "gate"), ("ref", "A60"), ("level", "0")));
        var site = Build(f);
        string? StandOf(string gate) => site.Gates.Single(g => g.Ref == gate).Stand;
        Assert.Equal(("51", "52", null), (StandOf("A51"), StandOf("A52"), StandOf("A60")));
        Assert.All(site.Gates, g => Assert.Equal(Provenance.Mapped, g.Provenance));
        Assert.Equal(1, site.Gates.Single(g => g.Ref == "A51").Level);
        Assert.Equal(950, site.Gates.Single(g => g.Ref == "A51").At.X, 3);
    }

    [Fact]
    public void A_gate_of_the_same_number_behind_another_terminal_is_not_the_stands()
    {
        // Zurich's stand A03 and a gate A03 of another pier (#2580): a bridge would run through the building between
        AirportSite With(bool between)
        {
            var f = Small();
            f.Add(AirportFeature.Line("way/21", [P(950, -200), P(950, -345)], ("aeroway", "parking_position"), ("ref", "A03")));
            f.Add(AirportFeature.Node("node/31", P(950, -415), ("aeroway", "gate"), ("ref", "A03"), ("level", "1")));
            if (between) f.Add(AirportFeature.Area("way/6", Rect(930, -385, 970, -365), ("aeroway", "terminal"), ("building", "yes")));
            return Build(f);
        }
        SiteGate Mapped(AirportSite s) => s.Gates.Single(g => g.Provenance == Provenance.Mapped);
        Assert.Equal("A03", Mapped(With(false)).Stand);
        Assert.Null(Mapped(With(true)).Stand);
    }

    [Fact]
    public void Positions_painted_over_one_another_exclude_each_other()
    {
        var f = Small();
        foreach (var (x, name) in new[] { (930, "1"), (950, "2"), (970, "3") })
            f.Add(AirportFeature.Line($"way/4{name}", [P(x, -200), P(x, -385)], ("aeroway", "parking_position"), ("ref", name)));
        var site = Build(f);
        Assert.Equal(["1", "3"], site.Stands.Single(s => s.Ref == "2").Excludes!);
        Assert.Contains("2", site.Stands.Single(s => s.Ref == "1").Excludes!);
    }

    /// <summary>Three stands side by side, noses at y -385, and what stands on the apron: a box 15 m high.</summary>
    private static AirportSite UnderABox(double x0, double y0, double x1, double y1, bool hangar = false)
    {
        var f = Small();
        foreach (var (x, name) in new[] { (900, "1"), (950, "2"), (1000, "3") })
            f.Add(AirportFeature.Line($"way/4{name}", [P(x, -200), P(x, -385)], ("aeroway", "parking_position"), ("ref", name)));
        if (hangar) f.Add(AirportFeature.Area("way/50", Rect(x0, y0, x1, y1), ("building", "hangar")));
        return Build(f, new SiteSurvey { Ground = _ => 3, Roof = p => p.X > x0 && p.X < x1 && p.Y > y0 && p.Y < y1 ? 18 : double.NaN });
    }

    [Fact]
    public void A_stand_under_a_building_is_no_stand()   // #3068
    {
        var site = UnderABox(940, -370, 960, -300);
        Assert.Equal(["1", "3"], site.Stands.Select(s => s.Ref));
        Assert.DoesNotContain(site.Gates, g => g.Stand == "2");
        Assert.DoesNotContain(site.JetBridges, b => b.Stand == "2");
        Assert.DoesNotContain(site.Taxi.Nodes, n => n.Stand == "2");
        // the neighbours do not grow into the place it leaves
        Assert.Equal(UnderABox(0, 0, 1, 1).Stands.Where(s => s.Ref != "2").Select(s => s.Size), site.Stands.Select(s => s.Size));
        EveryStandReachesEveryRunway(site);
    }

    [Fact]
    public void A_stand_stays_with_a_roof_over_its_nose_beside_a_building_or_in_a_hangar()
    {
        Assert.Equal(3, UnderABox(940, -400, 960, -377).Stands.Count);
        Assert.Equal(3, UnderABox(960, -370, 975, -300).Stands.Count);
        Assert.Equal(3, UnderABox(940, -370, 960, -300, hangar: true).Stands.Count);
    }

    [Fact]
    public void The_same_elements_in_any_order_give_the_same_file()
    {
        var f = Small();
        f.Add(AirportFeature.Line("way/21", [P(950, -200), P(950, -385)], ("aeroway", "parking_position"), ("ref", "7")));
        f.Add(AirportFeature.Line("way/22", [P(1000, -200), P(1000, -385)], ("aeroway", "parking_position"), ("ref", "8")));
        string first = Build(f).ToJson();
        var random = new Random(5);
        for (int i = 0; i < 5; i++) Assert.Equal(first, Build(f.OrderBy(_ => random.Next())).ToJson());
    }

    [Theory]
    [InlineData("0;1", new double[] { 0, 1 })]
    [InlineData("-1-2", new double[] { -1, 0, 1, 2 })]
    [InlineData("-1", new double[] { -1 })]
    [InlineData("", new double[0])]
    public void Levels_are_read(string tag, double[] levels) => Assert.Equal(levels, StandRules.Levels(tag));
}
