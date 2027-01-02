using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;
using Use = UnitSport.Terrain.NightWindows.Use;

namespace UnitSportSwitzerland.Tests;

/// <summary>#3284: night windows by the hour and the building's use (NightWindows, the twin of building.gdshaderinc's night_share).</summary>
public class NightWindowsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // the shares of a whole use over its seeds (each building's own habit shifts its hours)
    private static float Mean(Use use, float hour, bool weekend = false, int storey = 2)
    {
        float sum = 0f;
        for (int i = 0; i < 100; i++) sum += NightWindows.Share(use, (i + 0.5f) / 100f, hour, weekend, storey);
        return sum / 100f;
    }

    [Fact]
    public void Homes_are_lit_most_round_ten_and_few_after_midnight()
    {
        float at20 = Mean(Use.Home, 20f), at22 = Mean(Use.Home, 22f), at1 = Mean(Use.Home, 1f), at3 = Mean(Use.Home, 3f), at6 = Mean(Use.Home, 6.2f);
        Assert.True(at22 > 0.5f, $"22 h {at22}");
        Assert.True(at20 > 0.45f, $"20 h {at20}");
        Assert.True(at1 < 0.2f, $"1 h {at1}");
        Assert.True(at3 < 0.15f, $"3 h {at3}");
        Assert.True(at6 > at3 + 0.1f, $"6 h {at6} against 3 h {at3}");
    }

    [Fact]
    public void Offices_go_dark_in_the_evening_but_for_stairwells_cleaners_and_the_lobby()
    {
        float at17 = Mean(Use.Office, 17f), at20 = Mean(Use.Office, 20f), at22 = Mean(Use.Office, 22f), at1 = Mean(Use.Office, 1f);
        Assert.True(at17 > 0.5f, $"17 h {at17}");
        Assert.True(at20 < 0.4f && at20 > at22, $"20 h {at20}, 22 h {at22}");
        Assert.True(at1 < 0.15f && at1 > 0.06f, $"1 h {at1}: the stairwells stay lit");
        Assert.True(Mean(Use.Office, 1f, storey: 0) > at1, "the lobby is lit at night");
        Assert.True(Mean(Use.Office, 10f, weekend: true) < Mean(Use.Office, 10f) / 2f, "a weekend's offices are dim");
    }

    [Fact]
    public void A_shop_window_stays_lit_in_the_evening_and_its_storeys_follow_their_own_use()
    {
        Assert.True(Mean(Use.Shop, 21f, storey: 0) > 0.8f);
        Assert.InRange(Mean(Use.Shop, 2f, storey: 0), 0.3f, 0.4f);
        float upper = Mean(Use.Shop, 22f), home = Mean(Use.Home, 22f), office = Mean(Use.Office, 22f);
        Assert.InRange(upper, office, home);
    }

    [Fact]
    public void Unknown_buildings_keep_the_old_share()
    {
        Assert.Equal(NightWindows.OldShare, NightWindows.Share(Use.Unknown, 0.3f, 1f, false, 2));
        Assert.Equal(0f, NightWindows.Code(Use.Unknown, 12345));
    }

    [Theory]
    [InlineData(BuildingKind.House, LargeLook.None, Use.Home)]
    [InlineData(BuildingKind.Apartment, LargeLook.None, Use.Home)]
    [InlineData(BuildingKind.Commercial, LargeLook.None, Use.Shop)]
    [InlineData(BuildingKind.Commercial, LargeLook.GlassOffices, Use.Office)]
    [InlineData(BuildingKind.Industrial, LargeLook.Hall, Use.Works)]
    [InlineData(BuildingKind.Civic, LargeLook.None, Use.Public)]
    [InlineData(BuildingKind.Sacral, LargeLook.None, Use.Unknown)]
    public void A_building_s_use_comes_from_its_kind_and_look(BuildingKind kind, LargeLook large, Use use) =>
        Assert.Equal(use, NightWindows.Of(kind, large));

    [Fact]
    public void The_code_carries_the_use_whole_and_the_seed_in_its_fraction()
    {
        foreach (var use in new[] { Use.Home, Use.Office, Use.Shop, Use.Works, Use.Public })
            foreach (uint seed in new uint[] { 0, 1, 996, 997, 123456789, uint.MaxValue })
            {
                float code = NightWindows.Code(use, seed);
                Assert.Equal((int)use, (int)System.MathF.Floor(code));
                Assert.InRange(code - System.MathF.Floor(code), 0f, 0.9965f);
            }
    }

    // the skyline from afar (#3284): the average share of a town's lit windows, homes and offices mixed as a city's are, by the
    // hour, against the old rule's 0.65 all night. It must stay alive in the evening and fall late, not go out
    [Fact]
    public void A_city_s_skyline_stays_alive_in_the_evening_and_dims_late()
    {
        float City(float hour) => 0.6f * Mean(Use.Home, hour) + 0.2f * Mean(Use.Shop, hour) + 0.15f * Mean(Use.Office, hour) + 0.05f * Mean(Use.Works, hour);
        float at20 = City(20f), at22 = City(22f), at1 = City(1f);
        foreach (float h in new[] { 18f, 20f, 22f, 23f, 1f, 3f, 6f })
            output.WriteLine(System.FormattableString.Invariant(
                $"{h:00} h  city {City(h):F2}  homes {Mean(Use.Home, h):F2}  shops {Mean(Use.Shop, h, storey: 0):F2}  offices {Mean(Use.Office, h):F2}  works {Mean(Use.Works, h):F2}  (before {NightWindows.OldShare:F2})"));
        Assert.True(at20 > 0.4f && at22 > 0.4f, $"20 h {at20}, 22 h {at22}");
        Assert.True(at1 < at22 / 2f && at1 > 0.08f, $"1 h {at1}");
    }
}
