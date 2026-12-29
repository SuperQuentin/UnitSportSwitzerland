using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;
using static UnitSport.Terrain.Balconies;

namespace UnitSportSwitzerland.Tests;

/// <summary>Blinds and awnings (#3253, street life S45): who has them, and how the wall's frame carries the choice.</summary>
public class WindowBlindsTests
{
    [Fact]
    public void Houses_and_flats_since_1930_have_blinds_shops_offices_and_old_houses_none()
    {
        Assert.Equal(WindowBlinds.From.Ground, WindowBlinds.Of(1966, BuildingKind.Apartment, SettlementClass.CityResidential, false));
        Assert.Equal(WindowBlinds.From.Ground, WindowBlinds.Of(1930, BuildingKind.House, SettlementClass.Suburb, false));
        Assert.Equal(WindowBlinds.From.Ground, WindowBlinds.Of(1985, BuildingKind.Other, SettlementClass.Village, false));
        // before 1930, or of no known year: none (an old town's houses, mostly shuttered)
        Assert.Equal(WindowBlinds.From.None, WindowBlinds.Of(1929, BuildingKind.Apartment, SettlementClass.CityResidential, false));
        Assert.Equal(WindowBlinds.From.None, WindowBlinds.Of(0, BuildingKind.Apartment, SettlementClass.CityCentre, false));
        // shops, offices with ribbon windows, hotels, public buildings, works, farms, churches: none
        foreach (var kind in new[] { BuildingKind.Commercial, BuildingKind.Civic, BuildingKind.Industrial, BuildingKind.Agricultural,
                     BuildingKind.Sacral, BuildingKind.Garage })
            Assert.Equal(WindowBlinds.From.None, WindowBlinds.Of(1970, kind, SettlementClass.CityResidential, false));
    }

    [Fact]
    public void A_town_centre_block_has_none_over_its_shops_and_an_estate_block_none_on_its_ground_floor()
    {
        Assert.Equal(WindowBlinds.From.FirstStorey, WindowBlinds.Of(1958, BuildingKind.Apartment, SettlementClass.CityCentre, false));
        Assert.Equal(WindowBlinds.From.FirstStorey, WindowBlinds.Of(1958, BuildingKind.Other, SettlementClass.OldTown, false));
        // a house in the centre is a house: its ground floor is its own
        Assert.Equal(WindowBlinds.From.Ground, WindowBlinds.Of(1958, BuildingKind.House, SettlementClass.CityCentre, false));
        // an estate block, whatever its record says
        Assert.Equal(WindowBlinds.From.FirstStorey, WindowBlinds.Of(0, BuildingKind.Apartment, SettlementClass.Suburb, true));
    }

    [Fact]
    public void The_wall_frame_carries_the_blinds_beside_the_dress_and_reads_as_a_wall()
    {
        Assert.Equal(0f, TownBlocks.DressFrame(FacadeDress.None, 12f, WindowBlinds.From.None));
        foreach (var dress in new[] { FacadeDress.None, FacadeDress.Modern, FacadeDress.Interwar, FacadeDress.Historic,
                     FacadeDress.EstateBand, FacadeDress.EstateLoggia })
            foreach (var blinds in new[] { WindowBlinds.From.None, WindowBlinds.From.Ground, WindowBlinds.From.FirstStorey })
                foreach (float len in new[] { 0f, 3.7f, 18.84f, 998.5f, 2400f })
                {
                    if (dress == FacadeDress.None && blinds == WindowBlinds.From.None) continue;
                    float w = TownBlocks.DressFrame(dress, len, blinds);
                    Assert.True(w < 0.5f);   // every roof-kind test reads w > 0.5 as a roof
                    var (d, b, l) = TownBlocks.ReadFrame(w);
                    Assert.Equal(dress, d);
                    Assert.Equal(blinds, b);
                    Assert.Equal(System.Math.Min(len, 999f), l, 2);
                    // the shader's decoding (building.gdshaderinc's vertex stage): the dress code under 100, a village look's apart
                    float rw = System.Math.Max(-w, 0f);
                    float code = System.MathF.Floor(rw / 1000f + 1e-4f);
                    float from = code > 7.5f && code < 99.5f ? System.MathF.Floor(code / 8f) : 0f;
                    Assert.Equal((int)blinds, (int)from);
                    Assert.Equal((int)dress, (int)(code - from * 8f));
                }
        // without blinds a dressed wall's frame is what it always was
        Assert.Equal(TownBlocks.DressFrame(FacadeDress.Historic, 20f), -(3 * 1000f + 20f));
    }

    private static BalconyStyle Style(BalconyKind kind) => new(kind, RailingKind.Bars, 1.5f, false, default, default, 0);

    [Fact]
    public void Awnings_only_over_slab_and_band_balconies_one_muted_colour_a_house()
    {
        foreach (var kind in new[] { BalconyKind.None, BalconyKind.French, BalconyKind.Sill, BalconyKind.Loggia, BalconyKind.Chalet })
            for (uint s = 0; s < 200; s++)
                Assert.Equal(-1, AwningOf(Style(kind), s * 7919u));
        int with = 0, striped = 0;
        var tones = new HashSet<int>();
        for (uint s = 0; s < 1000; s++)
        {
            int a = AwningOf(Style(s % 2 == 0 ? BalconyKind.Slab : BalconyKind.Band), s * 7919u);
            Assert.InRange(a, -1, 2 * AwningTones - 1);
            if (a < 0) continue;
            with++;
            if (a >= AwningTones) striped++;
            tones.Add(a % AwningTones);
            // the same house, the same awning
            Assert.Equal(a, AwningOf(Style(s % 2 == 0 ? BalconyKind.Slab : BalconyKind.Band), s * 7919u));
        }
        Assert.InRange(with, 620, 780);           // seven houses in ten
        Assert.InRange(striped, with * 3 / 10, with / 2);
        Assert.Equal(AwningTones, tones.Count);
    }

    [Fact]
    public void A_house_with_awnings_has_one_on_most_of_its_balconies()
    {
        int on = 0, all = 0;
        for (uint s = 0; s < 50; s++)
            for (int floor = 1; floor < 6; floor++)
                for (float start = 0f; start < 30f; start += 6.4f)
                {
                    all++;
                    if (AwningOn(s * 104729u, start, floor * 2.9f)) on++;
                }
        Assert.InRange(on, all * 78 / 100, all * 94 / 100);
    }

    [Fact]
    public void A_style_from_the_eras_carries_its_awning()
    {
        // a 1960s block's slab or band balconies get awnings on some houses; an old house's French rails never
        var sixties = Enumerable.Range(0, 300).Select(i => StyleOf(Block(1966), RegionalLook.None, false, (uint)i * 7919u, 5)).ToList();
        Assert.Contains(sixties, s => s.Awning >= 0);
        Assert.All(sixties, s => Assert.True(s.Awning < 0 || s.Kind is BalconyKind.Slab or BalconyKind.Band));
        var old = Enumerable.Range(0, 300).Select(i => StyleOf(Block(1890), RegionalLook.None, true, (uint)i * 7919u, 5)).ToList();
        Assert.All(old, s => Assert.Equal(-1, s.Awning));
    }

    // a flat-roofed block 30 x 12 m, five storeys
    private static Building Block(ushort year)
    {
        var t = new List<float>();
        void Quad(float[] q) => t.AddRange(q);
        float x0 = 0, x1 = 30, z0 = 0, z1 = 12, top = 16;
        Quad(new[] { x0, 0, z1, x1, top, z1, x1, 0, z1, x0, 0, z1, x0, top, z1, x1, top, z1 });
        Quad(new[] { x1, 0, z0, x0, top, z0, x0, 0, z0, x1, 0, z0, x1, top, z0, x0, top, z0 });
        Quad(new[] { x0, top, z1, x1, top, z0, x1, top, z1, x0, top, z1, x0, top, z0, x1, top, z0 });
        return new Building { Kind = BuildingKind.Apartment, YearBuilt = year, Floors = 5, MinY = 0, MaxY = top, Triangles = t.ToArray() };
    }
}
