using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3309: a rail is embedded only in a carriageway at its own level. Under the 401 near London the motorway's approaches,
/// held at deck height by a DTM that keeps the deck, ran along a track 8 m below them and pulled it up to their height.
/// </summary>
public class RailLevelTests
{
    private static readonly TileId Tile = new(2600, 1200);

    // a 200 m road along x, its line at 400 m
    private static CrossSectionPlanner.Line Road()
    {
        var pts = new float[3 * 3];
        for (int i = 0; i < 3; i++) (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = (100 + 100 * i, 400f, 500f);
        var line = new CrossSectionPlanner.Line
        {
            Tile = Tile, Write = true,
            Segment = new RoadSegment { Class = RoadClass.Road, Surface = RoadSurface.Paved, Width = 8f, Points = pts },
        };
        CrossSectionPlanner.Plan([line], null, new CrossSectionPlanner.Stats());
        return line;
    }

    private static readonly RoadSegment Rail = new() { Class = RoadClass.Railway, Width = 4.6f, Points = new float[6] };

    [Fact]
    public void A_rail_at_the_roads_level_is_embedded()
    {
        var road = Road();
        var overlap = new RailRoadOverlap([road], new RailRoadOverlap.Tally());
        Assert.NotNull(overlap.Split(road.Shifted, _ => 400f, Rail, count: false));
    }

    [Fact]
    public void A_rail_8_m_under_the_road_is_not()
    {
        var road = Road();
        var overlap = new RailRoadOverlap([road], new RailRoadOverlap.Tally());
        Assert.Null(overlap.Split(road.Shifted, _ => 392f, Rail, count: false));
    }
}
