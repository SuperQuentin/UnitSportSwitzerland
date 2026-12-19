using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The Engadin house (#2533, Street life S29): the region by the nearest municipality, which buildings wear the Engadin
/// house or the house and barn under one roof, and that no house there is a log chalet any more.
/// </summary>
public sealed class EngadinHousesTests
{
    private static readonly UnitSport.Map.CountryData Country = UnitSport.Map.CountryData.LoadEmbedded();

    private static float[] Box(float x0, float x1, float z0, float z1, float y0, float top)
    {
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => t.AddRange(new[] { a.X, a.Y, a.Z, c.X, c.Y, c.Z, b.X, b.Y, b.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 f) { Tri(a, b, c); Tri(a, c, f); }
        Quad(new(x0, y0, z1), new(x1, y0, z1), new(x1, top, z1), new(x0, top, z1));
        Quad(new(x1, y0, z0), new(x0, y0, z0), new(x0, top, z0), new(x1, top, z0));
        Quad(new(x0, y0, z0), new(x0, y0, z1), new(x0, top, z1), new(x0, top, z0));
        Quad(new(x1, y0, z1), new(x1, y0, z0), new(x1, top, z0), new(x1, top, z1));
        Quad(new(x0, top, z1), new(x1, top, z1), new(x1, top, z0), new(x0, top, z0));
        return t.ToArray();
    }

    private static Building House(float w, float d, ushort year, byte floors = 3, float h = 12f, BuildingKind kind = BuildingKind.House) =>
        new() { Kind = kind, YearBuilt = year, Floors = floors, MinY = 1650f, MaxY = 1650f + h, Triangles = Box(0, w, 0, d, 1650f, 1650f + h) };

    private static RegionalLook Pick(Building b, uint seed = 1, SettlementClass place = SettlementClass.MountainVillage, bool engadin = true) =>
        RegionalLooks.Pick("GR", b.MinY, place, b, true, seed, out _, engadin);

    [Theory]
    [InlineData(2806, 1183, true)]    // Guarda
    [InlineData(2810, 1184, true)]    // Ardez
    [InlineData(2803, 1175, true)]    // Zernez
    [InlineData(2793, 1164, true)]    // Zuoz
    [InlineData(2830, 1168, true)]    // Val Müstair
    [InlineData(2781, 1185, false)]   // Davos
    [InlineData(2801, 1133, false)]   // Poschiavo
    [InlineData(2825, 1205, false)]   // Samnaun
    [InlineData(2759, 1191, false)]   // Chur's side of the canton
    [InlineData(2507, 1137, false)]   // Nyon: not in Graubünden
    public void The_engadin_is_where_the_nearest_municipality_is_an_engadin_one(int e, int n, bool engadin) =>
        Assert.Equal(engadin, EngadinHouses.Compute(Country, new TileId(e, n)));

    [Fact]
    public void Old_houses_are_engadin_houses_and_long_ones_keep_their_barn()
    {
        Assert.Equal(RegionalLook.Engadin, Pick(House(12, 10, 1700)));
        Assert.Equal(RegionalLook.Engadin, Pick(House(11, 11, 0)));
        // GWR counts the attic: an old house of five storeys is still one, not a log block
        Assert.Equal(RegionalLook.Engadin, Pick(House(13, 11, 1600, floors: 5, h: 17f)));
        Assert.Equal(RegionalLook.EngadinFarm, Pick(House(24, 12, 1650)));
        Assert.True(VillageHouses.Farmhouse(RegionalLook.EngadinFarm));
        // a terrace the survey merged into one solid: Engadin houses, no barn split
        Assert.Equal(RegionalLook.Engadin, Pick(House(46, 15, 0, floors: 3, h: 16f, kind: BuildingKind.Apartment)));
        Assert.Equal(RegionalLook.Engadin, Pick(House(41, 23, 0, floors: 2, h: 18.8f)));
        Assert.True(RegionalLooks.Dressed(RegionalLook.Engadin));
    }

    [Fact]
    public void No_house_in_the_engadin_is_a_log_chalet()
    {
        // the audit's five-storey log chalets and every newer house: an Engadin house or plain render, never logs
        for (uint seed = 0; seed < 64; seed++)
        {
            foreach (var b in new[] { House(14, 12, 1985, floors: 5, h: 16f), House(12, 10, 1975, floors: 2, h: 8f),
                         House(20, 14, 2005, floors: 4, h: 14f, kind: BuildingKind.Apartment), House(30, 15, 1970, floors: 6, h: 20f, kind: BuildingKind.Commercial) })
            {
                var look = Pick(b, seed);
                Assert.True(look is RegionalLook.Engadin or RegionalLook.None, $"{look} for {b.Floors} storeys of {b.YearBuilt}");
            }
        }
        // a big block keeps its render; about half the new small houses follow the village's rules
        Assert.Equal(RegionalLook.None, Pick(House(14, 12, 1985, floors: 5, h: 16f)));
        int engadin = 0;
        for (uint seed = 0; seed < 200; seed++) if (Pick(House(12, 10, 1990, floors: 2, h: 8f), seed) == RegionalLook.Engadin) engadin++;
        Assert.InRange(engadin, 70, 130);
    }

    [Fact]
    public void A_barn_on_its_own_keeps_its_boards_and_a_city_centre_its_render()
    {
        var barn = House(14, 10, 1900, floors: 0, h: 8f, kind: BuildingKind.Agricultural);
        Assert.Equal(RegionalLook.Barn, Pick(barn));
        // GWR files Guarda's old houses with their barns as farm buildings: tall and old, a house and barn
        Assert.Equal(RegionalLook.EngadinFarm, Pick(House(20, 13, 1650, floors: 0, h: 16f, kind: BuildingKind.Agricultural)));
        Assert.Equal(RegionalLook.Engadin, Pick(House(11, 10, 0, floors: 2, h: 14f, kind: BuildingKind.Agricultural)));
        Assert.Equal(RegionalLook.None, Pick(House(12, 10, 1700), place: SettlementClass.CityCentre));
    }

    [Fact]
    public void Outside_the_engadin_graubuenden_keeps_its_chalets()
    {
        var chalet = House(12, 10, 1960, floors: 3, h: 10f);
        Assert.Contains(RegionalLook.Chalet, Enumerable.Range(0, 20).Select(i => Pick(chalet, (uint)i, engadin: false)));
        EngadinHouses.Off = true;
        try { Assert.NotEqual(RegionalLook.Engadin, Pick(House(12, 10, 1700))); }
        finally { EngadinHouses.Off = false; }
    }

    [Fact]
    public void About_half_the_old_engadin_houses_have_an_oriel_and_no_newer_one()
    {
        int old = 0;
        for (uint seed = 0; seed < 400; seed++) if (EngadinHouses.HasOriel(RegionalLook.Engadin, 1650, seed)) old++;
        Assert.InRange(old, 160, 240);
        // undated counts as old; a farmhouse has one too
        Assert.Contains(true, Enumerable.Range(0, 20).Select(i => EngadinHouses.HasOriel(RegionalLook.EngadinFarm, 0, (uint)i)));
        for (uint seed = 0; seed < 100; seed++)
        {
            Assert.False(EngadinHouses.HasOriel(RegionalLook.Engadin, 1990, seed));
            Assert.False(EngadinHouses.HasOriel(RegionalLook.Chalet, 1650, seed));
        }
    }
}
