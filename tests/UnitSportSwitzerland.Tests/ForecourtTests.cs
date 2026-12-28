using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Landside;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A closed solid of the survey before a terminal that is two streets on top of each other (#3192).</summary>
public class ForecourtTests
{
    // a terminal north of y 0; the solid before it from x -30 to 30, y -40 to -2, its roof at 9, the upper street at 5 and the lower at 0
    private static readonly SiteTerminal Terminal = new() { Id = "T", Source = "way/1", Outline = Box(-80, 0, 80, 50) };

    private static SiteArea Box(double x0, double y0, double x1, double y1) => SiteGeometry.Area([new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)]);

    private static Forecourts.Solid Solid(double top = 9, bool house = false, double y0 = -40, double y1 = -2) =>
        new(7, new(0, (y0 + y1) / 2), 0, top, [(new(-30, y0), top), (new(30, y0), top), (new(30, y1), top), (new(-30, y0), top), (new(30, y1), top), (new(-30, y1), top)], house);

    private static Forecourts.Street Street(double y, double up, bool upper) => new([new(-100, y), new(100, y)], [up, up], 3, upper);

    private static readonly Forecourts.Street[] Both = [Street(-12, 5, true), Street(-30, 5, true), Street(-14, 0, false), Street(-34, 0, false)];

    private static SiteCover Cover(SiteCoverKind kind, SiteArea area) => new() { Kind = kind, Area = area };

    private static SiteForecourt? Of(Forecourts.Solid solid, Forecourts.Street[] streets, params SiteCover[] covers) => Forecourts.Of(solid, streets, covers, [Terminal]);

    private static SiteCarPark Park(double x0, double y0, double x1, double y1, int layer = 0, int levels = 1) => new() { Area = Box(x0, y0, x1, y1), Layer = layer, Levels = levels };

    [Fact]
    public void Upper_streets_through_a_solid_over_lower_ones_make_it_a_forecourt()
    {
        var court = Of(Solid(), Both);
        Assert.NotNull(court);
        Assert.False(court.Mapped);
        Assert.Equal(2, court.Upper.Count);
        Assert.Equal(2, court.Lower.Count);
        // none mapped: the deck is as large as the solid
        Assert.Equal(60 * 38, SiteGeometry.AreaOf(Assert.Single(court.Decks)), 1);
        // the mapped one instead where there is one
        var mapped = Box(-60, -45, 60, 0);
        Assert.Equal(120 * 45, SiteGeometry.AreaOf(Assert.Single(Of(Solid(), Both, Cover(SiteCoverKind.Deck, mapped))!.Decks)), 1);
    }

    [Fact]
    public void A_mapped_roof_is_no_house_whatever_runs_under_it()
    {
        var court = Of(Solid(), [Street(-14, 0, false)], Cover(SiteCoverKind.Roof, Box(-30, -40, 30, -2)));
        Assert.NotNull(court);
        Assert.True(court.Mapped);
        Assert.Empty(court.Decks);
    }

    [Fact]
    public void A_street_mapped_on_the_ground_that_lies_on_the_deck_is_the_decks()
    {
        // half a metre under the others, all of it on the deck; the ground under it is the lower streets' all the same
        Forecourts.Street link = new([new(-10, -22), new(10, -22)], [4.5, 4.5], 2, false);
        var court = Of(Solid(), [.. Both, link])!;
        Assert.Equal((3, 2), (court.Upper.Count, court.Lower.Count));
        var shape = new ForecourtShape(court, [Terminal.Outline]);
        Assert.InRange(shape.High(new(0, -22)), 4.4, 4.7);
        Assert.InRange(shape.Low(new(0, -22)), -0.1, 0.1);
        // a ramp up to it from outside: the part on the deck only
        court = Of(Solid(), [.. Both, new([new(60, -20), new(10, -20)], [3.5, 4.8], 2, false)])!;
        Assert.Equal((3, 3), (court.Upper.Count, court.Lower.Count));
        Assert.All(court.Upper[^1].Line, q => Assert.InRange(q.X, 9, 31));
    }

    [Fact]
    public void A_spike_goes_and_a_slope_or_a_wide_bank_stays()
    {
        const int side = 21;
        float[] Of(Func<int, int, float> h) => [.. Enumerable.Range(0, side * side).Select(k => h(k % side, k / side))];
        int mid = 10 * side + 10;
        Assert.Equal(0.5f, ForecourtShape.Opened(Of((x, y) => x is 10 or 11 && y is 9 or 10 ? 2.9f : 0.5f), side, 2, mid), 3);
        Assert.Equal(5f, ForecourtShape.Opened(Of((x, y) => x * 0.5f), side, 2, mid), 3);
        Assert.Equal(3f, ForecourtShape.Opened(Of((x, y) => y > 8 ? 3 : 0), side, 2, mid), 3);
        // a dip is not filled
        Assert.Equal(-1f, ForecourtShape.Opened(Of((x, y) => x == 10 && y == 10 ? -1 : 0), side, 2, mid), 3);
    }

    [Fact]
    public void A_mapped_deck_with_an_upper_kerb_is_one_without_a_roof()
    {
        var deck = Cover(SiteCoverKind.Deck, Box(-70, -40, 70, -2));
        Forecourts.Street[] streets = [.. Both, Street(-36, 0.5, true)];
        SiteKerb Kerb(double y) => new() { Terminal = "T", Layer = 2, Line = [new(-50, y), new(50, y)] };
        List<SiteForecourt> Of(SiteKerb kerb, params SiteCover[] with)
        {
            Forecourts.Raise([kerb], streets);
            return Forecourts.Of([], streets, [deck, .. with], [Terminal], [], [kerb]);
        }
        var court = Assert.Single(Of(Kerb(-12)));
        Assert.True(court.Open);
        Assert.Empty(court.Roof);
        // the bridge under the other streets is one of the lower level
        Assert.Equal((2, 3), (court.Upper.Count, court.Lower.Count));
        var shape = new ForecourtShape(court, [Terminal.Outline]);
        Assert.Equal((0, true, true), (shape.Posts, shape.Columns > 10, shape.Parapets.Count > 10));
        Assert.True(shape.Faces.Max(f => f.Y) < 5 + ForecourtShape.Over + ForecourtShape.Parapet + 0.01f);
        // a house in it stays the survey's, the deck goes round it
        var round = new ForecourtShape(Assert.Single(Of(Kerb(-12), Cover(SiteCoverKind.House, Box(30, -30, 40, -20)))), [Terminal.Outline]);
        Assert.Empty(round.Houses);
        Assert.False(round.OnDeck(new(35, -25)));
        // no kerb on it, or one of the ground's
        Assert.Empty(Of(Kerb(-70)));
        Assert.Empty(Forecourts.Of([], streets, [deck], [Terminal], [], [new() { Terminal = "T", Layer = 0, Line = [new(-50, -12), new(50, -12)] }]));
    }

    [Fact]
    public void A_real_building_over_a_street_stays_one()
    {
        // a hotel's storeys over the same streets
        Assert.Null(Of(Solid(top: 25), Both));
        // the register or the map knows it as a house, a car park house too
        Assert.Null(Of(Solid(house: true), Both));
        Assert.Null(Of(Solid(), Both, Cover(SiteCoverKind.House, Box(-30, -40, 30, -2))));
        // one street through it, on the ground or on a bridge
        Assert.Null(Of(Solid(), [Both[2], Both[3]]));
        Assert.Null(Of(Solid(), [Both[0], Both[1]]));
        // the "lower" one is not lower
        Assert.Null(Of(Solid(), [Both[0], Both[1], Street(-14, 3, false)]));
        // far from a terminal
        Assert.Null(Of(Solid(y0: -140, y1: -102), [Street(-112, 5, true), Street(-114, 0, false)]));
        // the terminal's own solid
        Assert.Null(Of(Solid(y0: 5, y1: 45), [Street(12, 5, true), Street(14, 0, false)]));
    }

    [Fact]
    public void The_deck_stands_over_the_lower_street_and_nothing_stands_in_a_street()
    {
        var court = Of(Solid(), Both, Cover(SiteCoverKind.Deck, Box(-60, -45, 60, 3)), Cover(SiteCoverKind.House, Box(20, -40, 30, -34)))!;
        var shape = new ForecourtShape(court, [Terminal.Outline]);
        Assert.True(shape.Posts > 8);
        Assert.True(shape.Columns > 20);
        Assert.Equal(0, shape.Faces.Count % 3);
        Assert.All(shape.Faces, p => Assert.True(float.IsFinite(p.X + p.Y + p.Z)));
        // the deck ends at the terminal's wall, and has the house left out
        Assert.True(shape.OnDeck(new(0, -1)));
        Assert.False(shape.OnDeck(new(0, 1)));
        Assert.False(shape.OnDeck(new(25, -37)));
        Assert.Equal(5, shape.High(new(0, -20)), 3);
        Assert.Equal(0, shape.Low(new(0, -20)), 3);

        // what is upright between two heights keeps out of a street's way
        bool Blocked(double y, double half, float low, float high) => Faces(shape.Faces).Any(f =>
            f.Max(p => p.Y) > low && f.Min(p => p.Y) < high && f.Any(p => Math.Abs(-p.Z - y) < half) && f.All(p => Math.Abs(p.X) < 59));
        foreach (double y in new[] { -14.0, -34 }) Assert.False(Blocked(y, 3, 0.1f, 4.4f), $"below at {y}");
        foreach (double y in new[] { -12.0, -30 }) Assert.False(Blocked(y, 3, 5.2f, 8.6f), $"above at {y}");
        // the house up to the roof
        var house = Assert.Single(shape.Houses);
        Assert.Equal(9, house.Max(p => p.Y), 3);
    }

    [Fact]
    public void A_parapet_stands_where_one_could_fall_and_not_where_a_street_or_a_door_is()
    {
        var court = Of(Solid(), Both, Cover(SiteCoverKind.Deck, Box(-60, -45, 60, 0)))!;
        var shape = new ForecourtShape(court, [Terminal.Outline]);
        Assert.True(Rail(shape, 0, -45));
        Assert.True(Rail(shape, -60, -21));
        Assert.False(Rail(shape, -60, -12));
        Assert.False(Rail(shape, 60, -30));
        Assert.False(Rail(shape, 0, 0));
    }

    /// <summary>A face over the deck's surface and under a rail's top.</summary>
    private static bool Rail(ForecourtShape shape, double x, double y) => Faces(shape.Faces).Any(f => f.Min(p => p.Y) > 5.04f && f.Max(p => p.Y) < 6.3f && f.Max(p => p.Y) > 6
        && f.Min(p => p.X) <= x + 0.3 && f.Max(p => p.X) >= x - 0.3 && f.Min(p => -p.Z) <= y + 0.3 && f.Max(p => -p.Z) >= y - 0.3);

    [Fact]
    public void A_street_along_the_edge_lies_on_the_deck_whole_and_has_a_parapet()
    {
        // its middle 1 m inside the edge, half of it outside
        var court = Of(Solid(), [.. Both, Street(-44, 5, true)], Cover(SiteCoverKind.Deck, Box(-60, -45, 60, 0)))!;
        var shape = new ForecourtShape(court, [Terminal.Outline]);
        Assert.True(shape.OnDeck(new(0, -47)));
        Assert.False(shape.OnDeck(new(0, -48)));
        Assert.True(Rail(shape, 0, -47.2));
        Assert.False(Rail(shape, 0, -45));
        // and the street itself is free where it leaves the deck
        Assert.False(Rail(shape, -60, -44));
    }

    [Fact]
    public void A_mapped_car_park_has_its_bays_on_its_own_level()
    {
        SiteCarPark[] parks = [Park(-28, -29, 28, -18), Park(-28, -40, 28, -33.2, layer: 1), Park(-20, -29, 20, -18, levels: 3)];
        var court = Forecourts.Of(Solid(), Both, [Cover(SiteCoverKind.Deck, Box(-60, -45, 60, 0))], [Terminal], parks)!;
        Assert.Equal([false, true], court.Parks.Select(p => p.Upper));
        var shape = new ForecourtShape(court, [Terminal.Outline]);
        Assert.NotEmpty(shape.Lots);
        foreach (var (lot, upper) in shape.Lots)
        {
            // (columns stand in the rows, never in an aisle: they take some)
            Assert.InRange(lot.Bays.Count, 3, 40);
            Assert.All(lot.Bays, b => Assert.Equal(upper ? 5 + ForecourtShape.Over : 0, b.Y, 1));
            // no column stands in one
            Assert.All(lot.Bays, b => Assert.DoesNotContain(Faces(shape.Faces), f => f.Min(p => p.Y) < b.Y + 1 && f.Max(p => p.Y) > b.Y + 1.5 && f.Any(p => new SitePoint(p.X, -p.Z).DistanceTo(new(b.E, b.N)) < 0.9)));
        }
    }

    [Fact]
    public void A_low_roof_leaves_a_car_its_height()
    {
        var low = Of(Solid(top: 7.4), Both)!;
        Assert.All(low.Roof, p => Assert.Equal(8.5, p.Up));
        // one its streets have room under stays as it is
        Assert.All(Of(Solid(), Both)!.Roof, p => Assert.Equal(9, p.Up));
    }

    [Fact]
    public void A_copy_of_a_leafs_roads_keeps_what_lies_on_a_deck()
    {
        var tile = new RoadTile { Id = default, Segments = [new() { Class = RoadClass.Road, Flags = RoadFlags.Bridge, Width = 6, Points = [0, 5, 0, 10, 5, 0], Slab = RoadSegment.OnDeck }] };
        Assert.Equal(RoadSegment.OnDeck, LeafRoads.Copy(tile).Segments[0].Slab);
    }

    [Fact]
    public void A_ledge_low_on_the_solid_is_no_roof()
    {
        var solid = Solid();
        var ledge = solid with { Faces = [.. solid.Faces, (new(30, -40), 1), (new(34, -40), 1), (new(34, -30), 1)] };
        Assert.All(Of(ledge, Both)!.Roof, p => Assert.Equal(9, p.Up));
    }

    [Fact]
    public void Every_slab_faces_out_both_ways()
    {
        var shape = new ForecourtShape(Of(Solid(), Both)!, [Terminal.Outline]);
        // clockwise from its front: the highest face of the roof looks up, the lowest of the roof's slab down
        float Up(Vector3[] f) => -(f[1] - f[0]).Cross(f[2] - f[0]).Y;
        Assert.All(Faces(shape.Faces).Where(f => f.All(p => Math.Abs(p.Y - 9) < 0.01)), f => Assert.True(Up(f) > 0));
        Assert.All(Faces(shape.Faces).Where(f => f.All(p => Math.Abs(p.Y - (9 - ForecourtShape.RoofSlab)) < 0.01)), f => Assert.True(Up(f) < 0));
    }

    [Fact]
    public void What_is_mapped_near_a_terminal_with_a_street_is_kept_by_its_kind()
    {
        var ring = Box(0, -30, 20, -10).Outer;
        var far = ring.Select(p => p + new SitePoint(0, -400)).ToList();
        AirportFeature[] features =
        [
            AirportFeature.Area("way/2", ring, ("man_made", "bridge"), ("layer", "1")), AirportFeature.Area("way/3", ring, ("building", "roof"), ("layer", "2")),
            AirportFeature.Area("way/4", ring, ("building", "parking")), AirportFeature.Area("way/5", ring, ("amenity", "parking")),
            AirportFeature.Area("way/6", far, ("building", "roof")), AirportFeature.Area("way/1", Terminal.Outline.Outer, ("building", "yes")),
        ];
        var covers = Forecourts.Covers(features, [Terminal], [new SiteKerb { Terminal = "T", Line = [new(0, -5), new(10, -5)] }]);
        Assert.Equal([("way/2", SiteCoverKind.Deck, 1), ("way/3", SiteCoverKind.Roof, 2), ("way/4", SiteCoverKind.House, 0)], covers.Select(c => (c.Source!, c.Kind, c.Layer)));
        Assert.Empty(Forecourts.Covers(features, [Terminal], []));
    }

    [Fact]
    public void An_upper_kerb_has_its_streets_height()
    {
        SiteKerb Kerb(int layer, double y) => new() { Terminal = "T", Layer = layer, Line = [new(-20, y), new(20, y)] };
        SiteKerb[] kerbs = [Kerb(1, -13), Kerb(0, -14), Kerb(1, -70)];
        Forecourts.Raise(kerbs, Both);
        Assert.Equal(5, kerbs[0].Up);
        Assert.True(double.IsNaN(kerbs[1].Up));
        Assert.True(double.IsNaN(kerbs[2].Up));
    }

    private static IEnumerable<Vector3[]> Faces(List<Vector3> soup) => soup.Chunk(3);
}
