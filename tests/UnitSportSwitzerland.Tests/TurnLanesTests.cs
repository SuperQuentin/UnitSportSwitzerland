using UnitSport.Tools.RoadGen.Import;
using Xunit;

namespace UnitSport.Tests;

/// <summary>OSM <c>turn:lanes</c> parsing and the overlay reader's per-lane columns (#347).</summary>
public class TurnLanesTests
{
    [Fact]
    public void Empty_or_missing_value_has_no_lanes()
    {
        Assert.Empty(TurnLanes.Parse(null));
        Assert.Empty(TurnLanes.Parse(""));
        Assert.Empty(TurnLanes.Parse("  "));
    }

    [Fact]
    public void Lanes_are_split_on_bars_left_to_right()
    {
        Assert.Equal([TurnMove.Left, TurnMove.Through, TurnMove.Through | TurnMove.Right],
            TurnLanes.Parse("left|through|through;right"));
    }

    [Fact]
    public void Empty_lanes_and_none_mean_no_marking()
    {
        Assert.Equal([TurnMove.Left, TurnMove.None, TurnMove.None, TurnMove.None], TurnLanes.Parse("left||none|"));
    }

    [Theory]
    [InlineData("slight_left", TurnMove.SlightLeft)]
    [InlineData("sharp_left", TurnMove.SharpLeft)]
    [InlineData("slight_right", TurnMove.SlightRight)]
    [InlineData("sharp_right", TurnMove.SharpRight)]
    [InlineData("reverse", TurnMove.Reverse)]
    [InlineData("merge_to_left", TurnMove.MergeToLeft)]
    [InlineData("merge_to_right", TurnMove.MergeToRight)]
    [InlineData(" through ", TurnMove.Through)]
    [InlineData("reverse;left", TurnMove.Reverse | TurnMove.Left)]
    [InlineData("left;Left", TurnMove.Left | TurnMove.Unknown)]   // OSM values are lower case
    [InlineData("bus", TurnMove.Unknown)]
    public void Each_movement_maps_to_its_flag(string value, TurnMove expected)
    {
        Assert.Equal([expected], TurnLanes.Parse(value));
    }

    [Fact]
    public void Any_left_and_any_right_cover_the_slight_and_sharp_variants()
    {
        Assert.NotEqual(TurnMove.None, TurnLanes.Parse("slight_left")[0] & TurnLanes.AnyLeft);
        Assert.Equal(TurnMove.None, TurnLanes.Parse("slight_left")[0] & TurnLanes.AnyRight);
        Assert.NotEqual(TurnMove.None, TurnLanes.Parse("sharp_right")[0] & TurnLanes.AnyRight);
    }

    [Fact]
    public void Overlay_reader_exposes_turn_lanes_per_tlm_direction()
    {
        string path = Path.Combine(Path.GetTempPath(), $"osm_overlay_{Guid.NewGuid():N}.tsv");
        try
        {
            File.WriteAllText(path,
                "# osm_overlay v1 osm=a tlm=b bbox=0,0,1,1\n"
                + "uuid\tpart\tfrom_m\tto_m\tosm_way\tdir\thighway\toneway\tlanes\tlanes_fwd\tlanes_bwd\twidth"
                + "\tsidewalk_left\tsidewalk_right\tcycleway_left\tcycleway_right\tturn_lanes_fwd\tturn_lanes_bwd\troundabout\ttram\n"
                + "{u}\t0\t0.0\t80.5\t7\t-\tsecondary\t0\t3\t2\t1\t\t\t\t\t\tleft|through;right\t\t0\t0\n");
            var reader = OsmOverlayReader.TryLoad(path);
            Assert.NotNull(reader);
            var row = reader!.Best("{u}", 0, 10, 70);
            Assert.NotNull(row);
            Assert.Equal([TurnMove.Left, TurnMove.Through | TurnMove.Right], row!.TurnLanesFwd);
            Assert.Empty(row.TurnLanesBwd);
            Assert.Equal(0, row.MaxSpeed(true));   // a v1 file has no speed columns (#711)
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Overlay_reader_takes_the_speed_limit_per_direction()
    {
        // v2 (#711): maxspeed_fwd / maxspeed_bwd, in TLM drawing order, km/h; empty = none
        string path = Path.Combine(Path.GetTempPath(), $"osm_overlay_{Guid.NewGuid():N}.tsv");
        try
        {
            File.WriteAllText(path,
                "# osm_overlay v2 osm=a tlm=b bbox=0,0,1,1\n"
                + "uuid\tpart\tfrom_m\tto_m\tosm_way\tdir\thighway\toneway\tlanes\tlanes_fwd\tlanes_bwd\twidth"
                + "\tsidewalk_left\tsidewalk_right\tcycleway_left\tcycleway_right\tturn_lanes_fwd\tturn_lanes_bwd\troundabout\ttram\tmaxspeed_fwd\tmaxspeed_bwd\n"
                + "{u}\t0\t0.0\t50.0\t7\t+\tsecondary\t0\t\t\t\t\t\t\t\t\t\t\t0\t0\t80\t60\n"
                + "{u}\t0\t50.0\t90.0\t8\t+\tsecondary\t0\t\t\t\t\t\t\t\t\t\t\t0\t0\t\t\n");
            var reader = OsmOverlayReader.TryLoad(path)!;
            var first = reader.Best("{u}", 0, 0, 50)!;
            Assert.Equal(80, first.MaxSpeed(true));
            Assert.Equal(60, first.MaxSpeed(false));
            Assert.Equal(0, reader.Best("{u}", 0, 50, 90)!.MaxSpeed(true));
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData("50", "50")]
    [InlineData("CH:urban", "50")]
    [InlineData("CH:rural", "80")]
    [InlineData("CH:trunk", "100")]
    [InlineData("CH:motorway", "120")]
    [InlineData("30 mph", "48")]
    [InlineData("walk", "10")]
    [InlineData("none", "")]
    [InlineData("signals", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("CA:ON:urban", "50")]
    [InlineData("CA:ON:rural", "80")]
    [InlineData("CA:urban", "50")]
    [InlineData("CA:rural", "80")]
    public void Osm_maxspeed_reads_as_kmh(string? tag, string kmh) =>
        Assert.Equal(kmh, UnitSport.Tools.Preprocessor.OsmSpeed.Kmh(tag));

    /// <summary>
    /// #2217, #2216: a way with no number takes its maxspeed:type, else its profile's motorway limit on a motorway (Ontario's
    /// 400-series 100, Switzerland's 120), else the class default.
    /// </summary>
    [Theory]
    [InlineData("ontario", "CA:ON:urban", "residential", "50")]
    [InlineData("ontario", "CA:ON:rural", "secondary", "80")]
    [InlineData("ontario", "sign", "motorway", "100")]
    [InlineData("ontario", null, "motorway", "100")]
    [InlineData("ontario", null, "primary", "")]
    [InlineData("switzerland", null, "motorway", "120")]
    [InlineData("switzerland", "CH:rural", "secondary", "80")]
    public void Default_limit_by_profile(string profile, string? type, string highway, string kmh)
    {
        Assert.True(UnitSport.Terrain.Format.RulesProfile.TryParse(profile, out var id));
        Assert.Equal(kmh, UnitSport.Tools.Preprocessor.OsmSpeed.Default(UnitSport.Terrain.Format.RulesProfile.Of(id), type, highway));
    }

    /// <summary>#2216: lane widths where OSM gives none come from the profile: Ontario's 3.3 m to 59 km/h, 3.5 m from 60; none in Switzerland.</summary>
    [Fact]
    public void Lane_widths_by_profile()
    {
        var on = UnitSport.Terrain.Format.RulesProfile.Ontario.Lanes!.Value;
        Assert.Equal(3.3, on.At(50));
        Assert.Equal(3.3, on.At(59));
        Assert.Equal(3.5, on.At(60));
        Assert.Null(UnitSport.Terrain.Format.RulesProfile.Switzerland.Lanes);
    }
}
