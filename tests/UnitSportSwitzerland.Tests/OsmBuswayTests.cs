using System.Collections.Generic;
using UnitSport.Tools.RoadGen.Design.Osm;
using Xunit;

/// <summary>
/// #2317: <c>highway=busway</c> (Ottawa's and Mississauga's Transitways, York's rapidways) is a road of the leaves' OSM road source,
/// a bus-only one (<c>OsmRoads.Classify</c> sets <c>RoadAttrFlags.BusOnly</c>; its overlay row is read as bus-only, #1107), and still
/// no road of the design import, which has no bus-only road. The whole way through: <c>TerrainPreprocessor --osm-check</c>.
/// </summary>
public class OsmBuswayTests
{
    private static OsmWay Way(params string[] kv)
    {
        var tags = new Dictionary<string, string>();
        for (int i = 0; i < kv.Length; i += 2) tags[kv[i]] = kv[i + 1];
        return new OsmWay(1, [1, 2], tags);
    }

    [Fact]
    public void TheLeavesKeepABusway()
    {
        var w = Way("highway", "busway", "lanes", "2");
        Assert.Null(OsmClasses.SkipReason(w, paths: true, busways: true));
        Assert.Equal("6m Strasse", OsmClasses.Of(w)?.Class);
    }

    [Fact]
    public void TheDesignImportStillSkipsIt()
    {
        Assert.Equal("highway=busway", OsmClasses.SkipReason(Way("highway", "busway"), paths: true));
    }

    [Theory]
    [InlineData("construction")]
    [InlineData("proposed")]
    [InlineData("bus_guideway")]
    public void WhatIsNoRoadStaysSkipped(string highway)
    {
        Assert.Equal($"highway={highway}", OsmClasses.SkipReason(Way("highway", highway), paths: true, busways: true));
    }
}
