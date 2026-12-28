using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Landside;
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
        // (over the deck's surface and under a rail's top)
        bool Rail(double x, double y) => Faces(shape.Faces).Any(f => f.Min(p => p.Y) > 5.04f && f.Max(p => p.Y) < 6.3f && f.Max(p => p.Y) > 6
            && f.Min(p => p.X) <= x + 0.3 && f.Max(p => p.X) >= x - 0.3 && f.Min(p => -p.Z) <= y + 0.3 && f.Max(p => -p.Z) >= y - 0.3);
        Assert.True(Rail(0, -45));
        Assert.True(Rail(-60, -21));
        Assert.False(Rail(-60, -12));
        Assert.False(Rail(60, -30));
        Assert.False(Rail(0, 0));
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

    private static IEnumerable<Vector3[]> Faces(List<Vector3> soup) => soup.Chunk(3);
}
