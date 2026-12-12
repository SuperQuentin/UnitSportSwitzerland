using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Timetabled trains, data side (#76 T1): GTFS rail types as trains, the stops kept in the region, track numbers, the operator's
/// id, the route on the rail axes (no V move through a switch, no reversal at a stop), and the stop's station number in the file.
/// </summary>
public class TrainLineTests
{
    [Theory]
    [InlineData("2", true)]
    [InlineData("103", true)]
    [InlineData("106", true)]
    [InlineData("109", true)]
    [InlineData("117", true)]
    [InlineData("116", false)]
    [InlineData("700", false)]
    public void Rail_route_types_are_trains_but_rack_railways(string type, bool train) =>
        Assert.Equal(train, Gtfs.ModeOf(type) is (TransitMode.Train, "train"));

    [Fact]
    public void The_stops_kept_run_from_the_first_in_the_region_to_the_last() =>
        Assert.Equal((1, 5), TrainLines.Span([false, true, false, false, true, false]));

    [Theory]
    [InlineData("3AB", "3")]
    [InlineData("70", "70")]
    [InlineData(" 12 ", "12")]
    [InlineData("C", "C")]
    public void A_track_number_loses_its_sectors(string code, string track) => Assert.Equal(track, TrainLines.NormalisePlatform(code));

    [Theory]
    [InlineData("Schweizerische Bundesbahnen SBB", "sbb")]
    [InlineData("BLS AG (bls)", "bls")]
    [InlineData("Transports Publics Genevois", "tpg")]
    public void An_operator_is_named_by_its_acronym(string name, string slug) => Assert.Equal(slug, TrainLines.OperatorSlug(name));

    /// <summary>A line east 0-1000 m, a switch at 500 m whose leg leaves eastward and bends north-east.</summary>
    private static RailRoute Switch()
    {
        var rails = new RailRoute();
        rails.Add([0, 500], [0, 0], [400, 400]);
        rails.Add([500, 1000], [0, 0], [401, 402]);
        rails.Add([500, 560, 900], [0, 4, 40], [400, 400, 400]);
        return rails;
    }

    [Fact]
    public void A_route_runs_straight_through_a_switch_at_the_axes_height()
    {
        var rails = Switch();
        var path = rails.Path(rails.Snap(100, 0, 10)!.Value.Place, rails.Snap(900, 0, 10)!.Value.Place, null, 5000);
        Assert.NotNull(path);
        Assert.Equal(800, RailRoute.Length(path), 6);
        Assert.Equal(401.8, path[^1].Z, 6);
    }

    [Fact]
    public void A_route_never_makes_a_V_move_through_a_switch()
    {
        var rails = Switch();
        Assert.Null(rails.Path(rails.Snap(900, 40, 10)!.Value.Place, rails.Snap(900, 0, 10)!.Value.Place, null, 5000));
    }

    [Fact]
    public void A_route_leaves_a_stop_the_way_the_train_arrived()
    {
        var rails = Switch();
        var east = rails.Snap(900, 0, 10)!.Value.Place;
        var west = rails.Snap(100, 0, 10)!.Value.Place;
        Assert.Null(rails.Path(east, west, (1, 0), 5000));
        Assert.NotNull(rails.Path(east, west, (-1, 0), 5000));
    }

    [Fact]
    public void A_stop_snaps_only_within_reach() => Assert.Null(Switch().Snap(300, 200, 120));

    [Fact]
    public void A_resampled_route_keeps_the_original_distances()
    {
        var route = RailRoute.Resample([(0, 0, 0), (25, 0, 0), (25, 15, 0)], 10);
        Assert.Equal([0, 10, 20, 30, 40], route.Select(p => p.D).ToArray());
        Assert.Equal((25.0, 15.0), (route[^1].E, route[^1].N));
    }

    [Fact]
    public void A_train_stop_keeps_its_station_number_through_the_file()
    {
        var line = new TransitLineBuilder("sbb-R1", "R1", mode: TransitMode.Train).Pattern("Bex", new Geodetic(46.5, 6.6, 400), (0, 0), (2000, 0))
            .Stop("Lausanne", 0).Stop("Pully", 2000).Every(0, 5, 3600, 180).Build();
        line.Patterns[0].Stops[0].Station = 8501120;
        line.Patterns[0].Stops[0].Platform = "3";
        var back = TransitLineFile.FromJson(new TransitLineFile { Lines = { line } }.ToJson()).Lines[0];
        Assert.Equal(TransitMode.Train, back.Mode);
        Assert.Equal(8501120, back.Patterns[0].Stops[0].Station);
        Assert.Equal("3", back.Patterns[0].Stops[0].Platform);
    }
}
