using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// OpenStreetMap's car parks as raw lots (#2650): which areas are surface lots, each piece of ground once, a hole cut into the ring,
/// and the whole way to the bays the planner lays, as for a swissTLM3D ring.
/// </summary>
public class OsmParkingTests
{
    /// <summary>London, Ontario's airport.</summary>
    private const double Lat = 43.0331, Lon = -81.1539;

    private const double MPerLat = 111_100, MPerLon = 81_400;

    private sealed class Flat : IGround, IParkingGround
    {
        public double? Sample(double x, double y) => 270;
        public double Ground(double e, double n) => 270;
        public bool Occupied(double e, double n) => false;
    }

    /// <summary>A closed rectangle, metres east and north of the airport.</summary>
    private static (double Lat, double Lon)[] Rect(double x0, double y0, double x1, double y1) =>
        new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0) }.Select(p => (Lat + p.Item2 / MPerLat, Lon + p.Item1 / MPerLon)).ToArray();

    private static OsmAreas.Area Parking(long id, (double, double)[][] rings, params (string Key, string Value)[] tags)
    {
        var t = new Dictionary<string, string> { ["amenity"] = "parking" };
        foreach (var (k, v) in tags) t[k] = v;
        return new OsmAreas.Area(id, rings.Length > 1, t, [.. rings]);
    }

    private static ParkingAreaExtractor<CubeKey> Extract(FrameRoadSpace space, params OsmAreas.Area[] areas)
    {
        var x = new ParkingAreaExtractor<CubeKey>(null, space);
        x.Extract(null);
        x.ExtractOsm(OsmParking.SurfaceLots(areas));
        return x;
    }

    private static FrameRoadSpace Space() =>
        new(new FrameDriver([CubeKey.FromLatLon(Lat, Lon, 14)], 0, Egm2008SeaLevel.Instance).Frames[0], new Flat());

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("parking", "surface", true)]
    [InlineData("building", "no", true)]
    [InlineData("parking", "multi-storey", false)]
    [InlineData("parking", "underground", false)]
    [InlineData("parking", "rooftop", false)]
    [InlineData("parking", "street_side", false)]
    [InlineData("parking", "lane", false)]
    [InlineData("building", "parking", false)]
    [InlineData("layer", "-1", false)]
    [InlineData("location", "underground", false)]
    [InlineData("amenity", "parking_space", false)]
    public void Only_a_car_park_on_the_ground_is_a_lot(string? key, string? value, bool lot)
    {
        var a = key == null ? Parking(1, [Rect(0, 0, 40, 40)]) : Parking(1, [Rect(0, 0, 40, 40)], (key, value!));
        Assert.Equal(lot, OsmParking.IsSurfaceLot(a));
    }

    [Fact]
    public void Ground_mapped_twice_is_one_lot_and_neighbours_stay_two()
    {
        var whole = Parking(1, [Rect(0, 0, 100, 50)]);
        var again = Parking(2, [Rect(0, 0, 100, 50)]);
        var section = Parking(3, [Rect(60, 10, 90, 40)]);
        var neighbour = Parking(4, [Rect(100, 0, 150, 50)]);
        Assert.Equal([1L, 4L], OsmParking.SurfaceLots([section, neighbour, again, whole]).Select(a => a.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_hole_is_cut_out_of_the_ring_whichever_way_it_was_drawn(bool reversed)
    {
        List<(double X, double Y)> Box(double x0, double y0, double x1, double y1) => [(x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0)];
        var hole = Box(40, 20, 60, 30);
        if (reversed) hole.Reverse();
        var ring = OsmParking.OneRing([Box(0, 0, 100, 50), hole, Box(80, 20, 90, 30)]);

        double area = 0;
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            area += (a.X * b.Y - b.X * a.Y) / 2;
        }
        Assert.Equal(5000 - 200 - 100, Math.Abs(area), 6);
        var asGeo = ring.Select(p => (p.X, p.Y)).ToArray();
        Assert.False(OsmAreas.Contains(asGeo, 50.3, 25.2));
        Assert.False(OsmAreas.Contains(asGeo, 85.3, 25.2));
        Assert.True(OsmAreas.Contains(asGeo, 20.3, 25.2));
        Assert.True(OsmAreas.Contains(asGeo, 70.3, 25.2));
        Assert.True(OsmAreas.Contains(asGeo, 50.3, 10.2));
    }

    [Fact]
    public void An_osm_lot_gets_bays_on_its_home_leaf_and_none_in_its_hole()
    {
        var space = Space();
        var x = Extract(space, Parking(1, [Rect(0, 0, 100, 60), Rect(30, 20, 60, 40)]), Parking(2, [Rect(200, 0, 208, 10)]));
        var (home, lots) = Assert.Single(x.Lots);
        var lot = Assert.Single(lots);   // the second is under 120 m2
        Assert.Equal(1, x.Skipped);
        Assert.Equal(CoverClass.ParkingPublic, lot.Cover);
        var hole = Rect(30, 20, 60, 40).Select(p => space.FromLatLon(p.Lat, p.Lon)).ToList();
        var middle = (X: hole.Take(4).Average(p => p.X), Y: hole.Take(4).Average(p => p.Y));
        Assert.Equal(space.TileAt(middle.X, middle.Y), home);

        var plan = ParkingPlanner.Plan(lot.Points(), [], new Flat());
        Assert.Null(plan.Rejected);
        Assert.InRange(plan.Bays.Count, 60, 260);
        // the hole is 30 x 20 m: no bay's middle comes within its half width of it
        Assert.DoesNotContain(plan.Bays, b => OsmAreas.Contains(hole.Select(p => (p.X, p.Y)).ToArray(), b.E, b.N));
    }
}
