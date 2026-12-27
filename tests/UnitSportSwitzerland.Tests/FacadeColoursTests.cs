using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Facade colours (#2460, S22): a town building's render comes from its canton's palette for its era, picked by its own
/// seed, so a street of them is not one colour; villages, barns, churches and the world beyond Switzerland keep theirs.
/// </summary>
public sealed class FacadeColoursTests
{
    private static readonly TileId Tile = new(2500, 1117);

    [Fact]
    public void A_street_of_town_buildings_is_many_colours_and_no_three_in_a_row_match()
    {
        foreach (var canton in new[] { "GE", "VD", "NE", "TI", "BE", "ZH" })
        foreach (var place in new[] { SettlementClass.OldTown, SettlementClass.CityCentre, SettlementClass.CityResidential })
        {
            var row = Enumerable.Range(0, 40)
                .Select(i => FacadeColours.Of(canton, place, BuildingKind.Apartment, 0, FacadeColours.Seed(Tile, 10f + i * 12f, 400f))!.Value)
                .ToList();
            Assert.True(row.Distinct().Count() >= 30, $"{canton} {place}: {row.Distinct().Count()} colours on 40 buildings");
            for (int i = 2; i < row.Count; i++)
                Assert.False(row[i] == row[i - 1] && row[i] == row[i - 2], $"{canton} {place}: three alike at {i}");
            // the palette's colours, not one: at least three hues apart by more than a shade
            int far = row.Count(c => Math.Abs(c.R - row[0].R) + Math.Abs(c.G - row[0].G) + Math.Abs(c.B - row[0].B) > 0.12f);
            Assert.True(far >= 10, $"{canton} {place}: only {far} clearly different from the first");
        }
    }

    [Fact]
    public void A_house_carries_its_own_number_in_its_colour_and_nobody_sees_it()
    {
        // a village's houses share one colour (#3089): the bytes the shader's own_number reads tell them apart
        var cream = new Godot.Color(0.62f, 0.54f, 0.38f, 0.5f);
        var bytes = new HashSet<(int, int, int)>();
        for (uint i = 0; i < 200; i++)
        {
            var c = FacadeColours.Own(cream, i * 7919u);
            Assert.Equal(c, FacadeColours.Own(cream, i * 7919u));
            Assert.Equal(cream.A, c.A);
            foreach (var (was, now) in new[] { (cream.R, c.R), (cream.G, c.G), (cream.B, c.B) }) Assert.InRange(now - was, -3f / 255f, 3f / 255f);
            var number = ((int)(c.R * 255f) % 5, (int)(c.G * 255f) % 5, (int)(c.B * 255f) % 5);
            bytes.Add(number);
            // the same house, its colour aged otherwise: the same number
            var aged = FacadeColours.Own(new Godot.Color(cream.R * 0.93f, cream.G * 0.92f, cream.B * 0.9f), i * 7919u);
            Assert.Equal(number, ((int)(aged.R * 255f) % 5, (int)(aged.G * 255f) % 5, (int)(aged.B * 255f) % 5));
            // truncated or rounded, the mesh keeps the same byte
            Assert.Equal((int)(c.R * 255f), (int)MathF.Round(c.R * 255f));
        }
        // black and white have room for it too
        foreach (float edge in new[] { 0f, 1f })
            for (uint i = 0; i < 50; i++)
            {
                var c = FacadeColours.Own(new Godot.Color(edge, edge, edge), i * 7919u);
                Assert.InRange(c.R, 0f, 1f);
                Assert.Equal((int)(FacadeColours.Own(cream, i * 7919u).R * 255f) % 5, (int)(c.R * 255f) % 5);
            }
        Assert.True(bytes.Count >= 90, $"{bytes.Count} of 125 numbers on 200 houses");
    }

    [Fact]
    public void Only_town_render_changes()
    {
        uint seed = FacadeColours.Seed(Tile, 5f, 5f);
        foreach (var place in new[] { SettlementClass.OpenCountry, SettlementClass.Hamlet, SettlementClass.Village, SettlementClass.MountainVillage, SettlementClass.Suburb })
            Assert.Null(FacadeColours.Of("GE", place, BuildingKind.Apartment, 1890, seed));
        foreach (var kind in new[] { BuildingKind.Agricultural, BuildingKind.Industrial, BuildingKind.Sacral, BuildingKind.Garage, BuildingKind.Annex })
            Assert.Null(FacadeColours.Of("GE", SettlementClass.OldTown, kind, 1890, seed));
        // off the Swiss lattice (Ontario, a leaf's stand-in)
        Assert.Null(FacadeColours.Of("", SettlementClass.OldTown, BuildingKind.Apartment, 1890, seed));
        Assert.NotNull(FacadeColours.Of("GE", SettlementClass.OldTown, BuildingKind.Apartment, 1890, seed));
    }

    [Fact]
    public void Era_follows_the_year_and_an_old_town_building_of_no_year_is_old()
    {
        uint seed = FacadeColours.Seed(Tile, 7f, 3f);
        Assert.Equal(FacadeColours.Era.Historic, FacadeColours.EraOf(1850, SettlementClass.CityResidential, seed));
        Assert.Equal(FacadeColours.Era.Interwar, FacadeColours.EraOf(1932, SettlementClass.CityResidential, seed));
        Assert.Equal(FacadeColours.Era.Postwar, FacadeColours.EraOf(1965, SettlementClass.CityResidential, seed));
        Assert.Equal(FacadeColours.Era.Modern, FacadeColours.EraOf(2005, SettlementClass.OldTown, seed));
        Assert.Equal(FacadeColours.Era.Historic, FacadeColours.EraOf(0, SettlementClass.OldTown, seed));
        // a modern colour is a light render, or one of its few accents
        var modern = FacadeColours.Palette(FacadeColours.Region.Geneva, FacadeColours.Era.Modern);
        Assert.True(modern.Count(c => c.R + c.G + c.B > 2.5f) >= 4);
    }

    [Fact]
    public void Regions_differ_where_their_stone_differs()
    {
        // Geneva's ochres and Lausanne's molasse are not one palette; Ticino is warmer than Bern
        var ge = FacadeColours.Palette(FacadeColours.Region.Geneva, FacadeColours.Era.Historic);
        var vd = FacadeColours.Palette(FacadeColours.Region.Vaud, FacadeColours.Era.Historic);
        Assert.NotEqual(ge, vd);
        float Warmth(Godot.Color[] p) => p.Average(c => c.R - c.B);
        Assert.True(Warmth(FacadeColours.Palette(FacadeColours.Region.Ticino, FacadeColours.Era.Historic))
            > Warmth(FacadeColours.Palette(FacadeColours.Region.Bern, FacadeColours.Era.Historic)) + 0.1f);
        Assert.Equal(FacadeColours.Region.German, FacadeColours.RegionOf("ZH"));
        Assert.Equal(FacadeColours.Region.Vaud, FacadeColours.RegionOf("vd"));
        Assert.Null(FacadeColours.RegionOf(""));
    }
}
