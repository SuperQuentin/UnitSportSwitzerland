using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnitSport.Loot;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// London's living city from OSM (#2229, Ontario P7a): venues, shops and places from tagged points and areas, a point on
/// the pavement moved into its building, chains shown without their brand, the shop file read back, and the OSM tag to
/// the game's counters.
/// </summary>
public class LivingCityTests
{
    // a 20 m square building at (43.0, -81.25), lat/lon degrees
    private const double Lat = 43.0, Lon = -81.25, Dy = 20 / 111_320.0;
    private static readonly double Dx = 20 / (111_320.0 * Math.Cos(Lat * Math.PI / 180));

    private static OsmAreas.Area Building(long id) => new(id, false, new() { ["building"] = "yes" },
        [[(Lat, Lon), (Lat, Lon + Dx), (Lat + Dy, Lon + Dx), (Lat + Dy, Lon), (Lat, Lon)]]);

    private static OsmAreas.Poi Poi(long id, double lat, double lon, params (string K, string V)[] tags) =>
        new(id, lat, lon, tags.ToDictionary(t => t.K, t => t.V));

    private static GeoLivingStage.Result Build(params OsmAreas.Poi[] pois) =>
        GeoLivingStage.Build(new OsmAreas.Data([Building(1)], pois.ToList()), _ => true);

    [Fact]
    public void A_shop_inside_its_building_stays_and_one_on_the_pavement_is_moved_in()
    {
        double midLat = Lat + Dy / 2, midLon = Lon + Dx / 2;
        var r = Build(
            Poi(10, midLat, midLon, ("shop", "supermarket"), ("name", "Corner Grocer")),
            Poi(11, Lat - 5 / 111_320.0, midLon, ("shop", "hardware")),            // 5 m south of the wall
            Poi(12, Lat - 40 / 111_320.0, midLon, ("shop", "clothes")));            // 40 m off: left where it is
        Assert.Equal(3, r.Shops.Count);
        var grocer = r.Shops.Single(s => s.Osm == "n10");
        Assert.Equal("shop=supermarket", grocer.Tag);
        Assert.Equal("Corner Grocer", grocer.Name);
        Assert.Equal(midLat, grocer.Geo.Lat, 9);
        var moved = r.Shops.Single(s => s.Osm == "n11");
        Assert.True(OsmAreas.Contains(Building(1).Rings[0], moved.Geo.Lat, moved.Geo.Lon));
        var open = r.Shops.Single(s => s.Osm == "n12");
        Assert.False(OsmAreas.Contains(Building(1).Rings[0], open.Geo.Lat, open.Geo.Lon));
    }

    [Fact]
    public void Venues_keep_their_kind_and_a_chain_shows_no_brand()
    {
        double midLat = Lat + Dy / 2, midLon = Lon + Dx / 2;
        var r = Build(
            Poi(20, midLat, midLon, ("amenity", "cafe"), ("cuisine", "coffee_shop;donut"), ("brand", "Real Chain"), ("name", "Real Chain")),
            Poi(21, midLat, midLon, ("amenity", "fast_food"), ("cuisine", "burger"), ("brand:wikidata", "Q1"), ("name", "Burger Brand")),
            Poi(22, midLat, midLon, ("amenity", "pub"), ("name", "The Local")),
            Poi(23, midLat, midLon, ("leisure", "bowling_alley")));
        Assert.Equal(4, r.Venues.Count);
        Assert.Equal(GeoLivingStage.CoffeeChain, r.Venues.Single(v => v.Osm == "n20").Name);
        Assert.Equal("", r.Venues.Single(v => v.Osm == "n21").Name);
        Assert.Equal("The Local", r.Venues.Single(v => v.Osm == "n22").Name);
        Assert.Equal(VenueType.Bowling, r.Venues.Single(v => v.Osm == "n23").Type);
        Assert.All(r.Venues, v => Assert.NotNull(v.Geo));
        Assert.Empty(r.Shops);
    }

    [Fact]
    public void Places_are_named_ranked_and_carry_their_latitude_and_longitude()
    {
        var r = Build(
            Poi(30, 42.9849, -81.2453, ("place", "city"), ("name", "London"), ("population", "422324")),
            Poi(31, 42.99, -81.23, ("place", "neighbourhood"), ("name", "Old East Village")),
            Poi(32, 42.98, -81.26, ("place", "suburb")),                               // no name: left out
            Poi(33, 42.97, -81.25, ("place", "locality"), ("name", "Somewhere")));    // not a settlement
        Assert.Equal(["London", "Old East Village"], r.Places.Select(p => p.Name).ToArray());
        Assert.Equal(422324, r.Places[0].Buildings);
        Assert.Equal(GeoLivingStage.PlaceSizes["neighbourhood"], r.Places[1].Buildings);
        Assert.Equal(42.9849, r.Places[0].Geo!.Value.Lat, 9);
        // E/N are the Swiss projection of the same point, what the teleporter turns latitude and longitude into
        var (e, n) = SwissGeodesy.ToLv95(42.9849, -81.2453);
        Assert.Equal(e, r.Places[0].E, 0);
        Assert.Equal(n, r.Places[0].N, 0);
    }

    [Fact]
    public void A_vacant_or_disused_shop_is_none_and_a_pharmacy_amenity_is_one()
    {
        Assert.Null(GeoLivingStage.ShopTag(new() { ["shop"] = "vacant" }));
        Assert.Null(GeoLivingStage.ShopTag(new() { ["shop"] = "bakery", ["disused"] = "yes" }));
        Assert.Equal("amenity=pharmacy", GeoLivingStage.ShopTag(new() { ["amenity"] = "pharmacy" }));
        Assert.Equal("shop=bakery", GeoLivingStage.ShopTag(new() { ["shop"] = "bakery" }));
    }

    [Fact]
    public void The_shop_file_reads_back_row_for_row()
    {
        var rows = new List<ShopPoint>
        {
            new("n1", "shop=supermarket", new GeoPoint(42.9849123, -81.2453456, 0), "Tab\tName"),
            new("w2", "amenity=pharmacy", new GeoPoint(43.0, -81.2, 0), ""),
        };
        var ms = new MemoryStream();
        ShopPointFormat.Write(ms, "test", rows);
        ms.Position = 0;
        var back = ShopPointFormat.Read(ms);
        Assert.Equal(2, back.Count);
        Assert.Equal("Tab Name", back[0].Name);
        Assert.Equal(42.9849123, back[0].Geo.Lat, 7);
        Assert.Equal("amenity=pharmacy", back[1].Tag);
    }

    [Theory]
    [InlineData("shop=supermarket", ShopType.Grocery)]
    [InlineData("shop=convenience", ShopType.Kiosk)]
    [InlineData("amenity=pharmacy", ShopType.Pharmacy)]
    [InlineData("shop=doityourself", ShopType.Hardware)]
    [InlineData("shop=bicycle", ShopType.Sport)]
    [InlineData("shop=clothes", ShopType.Boutique)]
    [InlineData("shop=mobile_phone", ShopType.Electronics)]
    [InlineData("shop=car_repair", ShopType.Garage)]
    [InlineData("shop=farm", ShopType.FarmCoop)]
    [InlineData("shop=hairdresser", ShopType.None)]
    [InlineData("amenity=bank", ShopType.None)]
    public void An_osm_shop_maps_to_a_counter(string tag, ShopType type) => Assert.Equal(type, ShopTables.TypeOfOsm(tag));

    [Fact]
    public void A_lane_along_a_counted_stretch_takes_its_aadt_and_a_crossing_one_does_not()
    {
        var counts = new List<(Godot.Vector3[] Line, int Aadt)>
        {
            ([new(0, 0, 0), new(400, 0, 0)], 30_000),          // an arterial along x
            ([new(0, 0, 40), new(400, 0, 40)], 5_000),         // a parallel street 40 m off
        };
        var lanes = new List<Godot.Vector3[]>
        {
            new Godot.Vector3[] { new(50, 0, 3.5f), new(150, 0, 3.5f) },      // the arterial's lane, 3.5 m off its line
            new Godot.Vector3[] { new(150, 0, -3.5f), new(50, 0, -3.5f) },    // its other direction
            new Godot.Vector3[] { new(100, 0, -50), new(100, 0, 90) },        // a cross street: no count
            new Godot.Vector3[] { new(50, 0, 38), new(150, 0, 38) },          // the parallel street
            new Godot.Vector3[] { new(500, 0, 0), new(600, 0, 0) },           // past the stretch's end
        };
        Assert.Equal([30_000, 30_000, 0, 5_000, 0], UnitSport.World.TrafficCounts.Match(lanes, counts));
    }

    [Fact]
    public void A_counted_lane_weighs_by_its_count_and_an_uncounted_one_by_its_class()
    {
        Assert.Equal(0.5f, UnitSport.World.TrafficCounts.Weight(30_000, 0.9f), 3);
        Assert.Equal(1f, UnitSport.World.TrafficCounts.Weight(90_000, 1f), 3);
        Assert.Equal(UnitSport.World.TrafficCounts.MinWeight, UnitSport.World.TrafficCounts.Weight(100, 0.35f), 3);
        Assert.Equal(0.35f, UnitSport.World.TrafficCounts.Weight(0, 0.35f), 3);
    }

    [Fact]
    public void The_count_file_reads_back()
    {
        var rows = new List<TrafficCount> { new("london:1", 20000, 2023, "london", "Bradley Ave", [new(42.94345, -81.18735, 0), new(42.94434, -81.1858, 0)]) };
        var w = new StringWriter();
        TrafficCountFormat.Write(w, "test", rows);
        var back = TrafficCountFormat.Read(new StringReader(w.ToString()));
        Assert.Single(back);
        Assert.Equal(20000, back[0].Aadt);
        Assert.Equal("Bradley Ave", back[0].Road);
        Assert.Equal(-81.1858, back[0].Line[1].Lon, 7);
    }

    // ---- #2229 buses: GTFS stops on their trip's shape ----

    /// <summary>A shape going east 1 km along 43 N, then north 1 km (metres to degrees near London).</summary>
    private static List<(double Lat, double Lon)> EastThenNorth()
    {
        const double lat = 43.0, lon = -81.25, degN = 1 / 110_574.0;
        double degE = 1 / (111_320.0 * Math.Cos(lat * Math.PI / 180));
        return [(lat, lon), (lat, lon + 1000 * degE), (lat + 1000 * degN, lon + 1000 * degE)];
    }

    [Fact]
    public void Stops_land_on_the_shape_in_order_on_their_side()
    {
        var shape = EastThenNorth();
        double degN = 1 / 110_574.0, degE = 1 / (111_320.0 * Math.Cos(43.0 * Math.PI / 180));
        var stops = new List<(double, double)>
        {
            (43.0 - 8 * degN, -81.25 + 200 * degE),                 // 8 m south of the eastbound leg: its right
            (43.0 + 400 * degN, -81.25 + 1000 * degE - 6 * degE),   // 6 m west of the northbound leg: its left
            (43.0 + 900 * degN, -81.25 + 1000 * degE + 500 * degE), // 500 m off: not on it
        };
        var placed = GeoTransitStage.PlaceStops(shape, stops);
        Assert.Equal(200, placed[0]!.Value.AlongM, 0);
        Assert.Equal(8, placed[0]!.Value.OffsetM, 0);
        Assert.Equal(1, placed[0]!.Value.Side);
        Assert.Equal(1400, placed[1]!.Value.AlongM, 0);
        Assert.Equal(-1, placed[1]!.Value.Side);
        Assert.True(placed[2]!.Value.OffsetM > GeoTransitStage.StopReachM);
    }

    [Fact]
    public void A_loop_keeps_its_stops_apart()
    {
        // out east 1 km and back on the same street: the return stop is the second pass, not the first
        double degE = 1 / (111_320.0 * Math.Cos(43.0 * Math.PI / 180));
        var shape = new List<(double, double)> { (43.0, -81.25), (43.0, -81.25 + 1000 * degE), (43.0, -81.25) };
        var placed = GeoTransitStage.PlaceStops(shape, [(43.0, -81.25 + 300 * degE), (43.0, -81.25 + 900 * degE), (43.0, -81.25 + 300 * degE)]);
        Assert.Equal(300, placed[0]!.Value.AlongM, 0);
        Assert.Equal(900, placed[1]!.Value.AlongM, 0);
        Assert.Equal(1700, placed[2]!.Value.AlongM, 0);
    }

    [Theory]
    [InlineData("11011110", 3, 4)]
    [InlineData("0000", 0, 0)]
    [InlineData("1111", 0, 4)]
    [InlineData("1101", 0, 2)]
    public void The_longest_run_on_the_leaves(string bits, int from, int length) =>
        Assert.Equal((from, length), GeoTransitStage.LongestRun(bits.Select(c => c == '1').ToList()));

    [Fact]
    public void A_cut_starts_and_ends_on_its_stops()
    {
        var shape = EastThenNorth();
        var cut = GeoTransitStage.Cut(shape, 250, 1500);
        double len = 0;
        for (int i = 1; i < cut.Count; i++)
        {
            double dx = (cut[i].Lon - cut[i - 1].Lon) * 111_320.0 * Math.Cos(43.0 * Math.PI / 180), dy = (cut[i].Lat - cut[i - 1].Lat) * 110_574.0;
            len += Math.Sqrt(dx * dx + dy * dy);
        }
        Assert.Equal(1250, len, 0);
        Assert.Equal(3, cut.Count);
    }
}
