using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>Ontario's house catalogue and the build's era estimate (#2226, P6b of #2183).</summary>
public class OntarioHousesTests
{
    private static OntarioStyle Pick(BuildingKind kind, ushort year, int floors, float m2, uint seed = 7) =>
        OntarioHouses.Pick(new OntarioHouses.Facts(kind, year, floors, m2, floors * 3f, true, seed));

    [Theory]
    [InlineData(1895, 2, 140f, OntarioStyle.BrickVictorian)]   // Old North: two storeys, a big plan
    [InlineData(1900, 2, 70f, OntarioStyle.BrickGableFront)]   // a narrow two-storey front
    [InlineData(1955, 1, 95f, OntarioStyle.PostwarBungalow)]
    [InlineData(1975, 1, 170f, OntarioStyle.RanchBungalow)]
    [InlineData(2004, 2, 190f, OntarioStyle.ModernHouse)]
    public void A_house_is_dressed_by_its_era_and_size(int year, int floors, float m2, OntarioStyle want) =>
        Assert.Equal(want, Pick(BuildingKind.House, (ushort)year, floors, m2));

    [Fact]
    public void A_one_and_a_half_storey_Victorian_is_a_worker_cottage_in_buff_brick_or_siding()
    {
        var seen = new HashSet<OntarioStyle>();
        for (uint seed = 0; seed < 200; seed++) seen.Add(Pick(BuildingKind.House, 1890, 1, 80f, seed));
        Assert.Equal(new HashSet<OntarioStyle> { OntarioStyle.BuffCottage, OntarioStyle.SidingCottage }, seen);
    }

    [Theory]
    [InlineData(1, 6000f, 1998, OntarioStyle.BigBox)]
    [InlineData(1, 900f, 1985, OntarioStyle.StripMall)]
    [InlineData(2, 120f, 1890, OntarioStyle.CornerStore)]
    [InlineData(3, 450f, 1885, OntarioStyle.CommercialRow)]
    [InlineData(6, 800f, 1970, OntarioStyle.OfficeSlab)]
    [InlineData(18, 700f, 2008, OntarioStyle.GlassTower)]
    [InlineData(12, 700f, 1972, OntarioStyle.OfficeSlab)]
    public void Downtown_is_dressed_by_size_and_storeys(int floors, float m2, int year, OntarioStyle want) =>
        Assert.Equal(want, Pick(BuildingKind.Commercial, (ushort)year, floors, m2));

    [Fact]
    public void Flats_works_and_sheds()
    {
        Assert.Equal(OntarioStyle.ApartmentTower, Pick(BuildingKind.Apartment, 1970, 14, 600f));
        Assert.Equal(OntarioStyle.BrickBlock, Pick(BuildingKind.Apartment, 1925, 3, 300f));
        // what has no window grid keeps its plain dress (alpha 1: the Swiss facade path, which draws none)
        foreach (var k in new[] { BuildingKind.Industrial, BuildingKind.Garage, BuildingKind.Annex, BuildingKind.Agricultural })
            Assert.Equal(OntarioStyle.None, Pick(k, 1970, 1, 60f));
    }

    [Fact]
    public void The_style_rides_in_the_alpha_below_one_and_none_is_one()
    {
        Assert.Equal(1f, OntarioHouses.Alpha(OntarioStyle.None));
        foreach (var s in Enum.GetValues<OntarioStyle>().Where(s => s != OntarioStyle.None))
        {
            float a = OntarioHouses.Alpha(s);
            Assert.True(a < 1f);
            // the shader's read: floor(a * 32 + 0.5), even through an 8-bit vertex colour (#2328), and under its 31
            int read = (int)MathF.Floor(MathF.Round(a * 255f) / 255f * 32f + 0.5f);
            Assert.Equal((int)s, read);
            Assert.True(read < 31);
        }
        // a mountain village's look (#2255, 248-254 / 255) and a Swiss wall (255) read as no style
        for (int b = 248; b <= 255; b++) Assert.True((int)MathF.Floor(b / 255f * 32f + 0.5f) >= 31);
    }

    [Theory]
    // London's high-rise flats (#2328): a year decides; with none, the height
    [InlineData(1970, 14, OntarioStyle.ApartmentTower)]
    [InlineData(2016, 14, OntarioStyle.GlassCondo)]
    [InlineData(0, 28, OntarioStyle.GlassCondo)]
    [InlineData(0, 8, OntarioStyle.ApartmentTower)]
    [InlineData(1925, 4, OntarioStyle.BrickBlock)]
    public void Flats_by_year_and_height(int year, int floors, OntarioStyle want) =>
        Assert.Equal(want, Pick(BuildingKind.Apartment, (ushort)year, floors, 600f));

    [Fact]
    public void A_third_of_the_mid_height_towers_with_no_year_are_condos()
    {
        int condos = 0;
        for (uint seed = 0; seed < 600; seed++) if (Pick(BuildingKind.Apartment, 0, 18, 600f, seed) == OntarioStyle.GlassCondo) condos++;
        Assert.InRange(condos, 150, 270);
    }

    [Fact]
    public void Towers_keep_their_facade_to_the_distance_and_nothing_else_does()
    {
        var towers = Enum.GetValues<OntarioStyle>().Where(OntarioHouses.Tower).ToHashSet();
        Assert.Equal(new HashSet<OntarioStyle> { OntarioStyle.OfficeSlab, OntarioStyle.GlassTower, OntarioStyle.ApartmentTower, OntarioStyle.GlassCondo }, towers);
    }

    [Fact]
    public void Towers_and_modern_houses_come_in_two_materials_the_shader_tells_apart()
    {
        // ont_warm_brick: linear red over 2.45 x its blue is brick
        static bool Brick(Godot.Color c) { var l = c.SrgbToLinear(); return l.R > 2.45f * l.B; }
        foreach (var style in new[] { OntarioStyle.OfficeSlab, OntarioStyle.ApartmentTower, OntarioStyle.ModernHouse })
        {
            var seen = new HashSet<bool>();
            for (uint seed = 0; seed < 400; seed++) seen.Add(Brick(OntarioHouses.Wall(style, seed)));
            Assert.Equal(new HashSet<bool> { true, false }, seen);
        }
        // a modern house's brick is the ranch's, its siding the bungalow's (#3089)
        for (uint seed = 0; seed < 100; seed++)
        {
            Assert.True(Brick(OntarioHouses.Wall(OntarioStyle.RanchBungalow, seed)));
            Assert.False(Brick(OntarioHouses.Wall(OntarioStyle.PostwarBungalow, seed)));
            Assert.False(Brick(OntarioHouses.Wall(OntarioStyle.GlassCondo, seed)));
        }
    }

    [Fact]
    public void Picks_are_the_same_for_the_same_building()
    {
        uint seed = OntarioHouses.Seed(12, 103.25f, -40.5f);
        Assert.Equal(seed, OntarioHouses.Seed(12, 103.25f, -40.5f));
        Assert.Equal(OntarioHouses.Wall(OntarioStyle.SidingCottage, seed), OntarioHouses.Wall(OntarioStyle.SidingCottage, seed));
    }

    [Theory]
    [InlineData("1890", 1890)]
    [InlineData("1890-05-01", 1890)]
    [InlineData("~1890", 1890)]
    [InlineData("1890s", 1895)]
    [InlineData("C19", 1850)]
    [InlineData("before 1900", 1900)]
    [InlineData("", 0)]
    [InlineData("unknown", 0)]
    public void Start_date_reads_years_decades_and_centuries(string tag, int want) =>
        Assert.Equal((ushort)want, GeoEras.ParseStartDate(tag));

    [Theory]
    // London's neighbourhoods of known age (docs/notes/tools/geo-eras.md): their medians
    [InlineData(0.42, 110, GeoEras.Victorian)]  // Old East Village
    [InlineData(0.63, 118, GeoEras.Victorian)]  // Wortley Village
    [InlineData(0.13, 96, GeoEras.Postwar)]     // the east end
    [InlineData(0.05, 135, GeoEras.CarSuburb)]  // White Oaks
    [InlineData(0.07, 178, GeoEras.CarSuburb)]  // Westmount
    [InlineData(0.45, 190, GeoEras.Recent)]     // two-storey streets of big houses
    public void A_lot_pattern_says_its_era(double twoStoreys, double medianM2, ushort want) =>
        Assert.Equal(want, GeoEras.Estimate(new GeoEras.Lot(40, twoStoreys, medianM2, 20)));

    [Fact]
    public void Years_keep_a_tag_and_estimate_houses_only()
    {
        // a street of two-storey houses, a tagged one among them, and a works
        var fps = new List<(double, double, BuildingKind, double, int, ushort)>();
        for (int i = 0; i < 12; i++) fps.Add((43.0, -81.25 + i * 0.0001, BuildingKind.House, 110, 2, i == 3 ? (ushort)1910 : (ushort)0));
        fps.Add((43.0002, -81.25, BuildingKind.Industrial, 900, 1, 0));
        var years = GeoEras.Years(fps, out int tagged, out int estimated);
        Assert.Equal(1, tagged);
        Assert.Equal(11, estimated);
        Assert.Equal(1910, years[3]);
        Assert.Equal(GeoEras.Victorian, years[0]);
        Assert.Equal(0, years[12]);
    }
}
