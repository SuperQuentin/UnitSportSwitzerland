using UnitSport.Terrain.Format;
using System.Globalization;
using UnitSport.Net;
using Xunit;

namespace UnitSport.Tests;

/// <summary><c>/money</c> and <c>/bank</c> argument parsing (src/Net/AdminArgs.cs, linked in, #262).</summary>
public class AdminArgsTests
{
    [Theory]
    [InlineData("500", 500)]
    [InlineData("-200", -200)]
    [InlineData("+1k", 1_000)]
    [InlineData("2.5k", 2_500)]
    [InlineData("1M", 1_000_000)]
    [InlineData(" 42 ", 42)]
    public void TryAmount_accepts(string text, long expected)
    {
        Assert.True(AdminArgs.TryAmount(text, out long amount));
        Assert.Equal(expected, amount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("lots")]
    [InlineData("2,5k")]
    [InlineData("5000m")]
    [InlineData("NaN")]
    public void TryAmount_rejects(string text) => Assert.False(AdminArgs.TryAmount(text, out _));

    [Fact]
    public void TryAmount_ignores_a_comma_decimal_locale()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("fr-CH");
            Assert.True(AdminArgs.TryAmount("1.5k", out long amount));
            Assert.Equal(1_500, amount);
        }
        finally { CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void TryBank_reads_with_no_arguments()
    {
        Assert.True(AdminArgs.TryBank([], out string? who, out long? set, out long add, out _));
        Assert.Null(who);
        Assert.Null(set);
        Assert.Equal(0, add);
    }

    [Fact]
    public void TryBank_reads_a_player()
    {
        Assert.True(AdminArgs.TryBank(["Anna"], out string? who, out long? set, out long add, out _));
        Assert.Equal("Anna", who);
        Assert.Null(set);
        Assert.Equal(0, add);
    }

    [Theory]
    [InlineData(new[] { "set", "100" }, null, 100L, 0L)]
    [InlineData(new[] { "add", "2k" }, null, null, 2_000L)]
    [InlineData(new[] { "Anna", "take", "50" }, "Anna", null, -50L)]
    [InlineData(new[] { "Bob", "SET", "0" }, "Bob", 0L, 0L)]
    public void TryBank_changes(string[] args, string? player, long? expectSet, long expectAdd)
    {
        Assert.True(AdminArgs.TryBank(args, out string? who, out long? set, out long add, out _));
        Assert.Equal(player, who);
        Assert.Equal(expectSet, set);
        Assert.Equal(expectAdd, add);
    }

    [Theory]
    [InlineData("set")]
    [InlineData("Anna add")]
    [InlineData("Anna give 5")]
    [InlineData("add many")]
    [InlineData("Anna add 5 extra")]
    public void TryBank_rejects(string line) =>
        Assert.False(AdminArgs.TryBank(line.Split(' '), out _, out _, out _, out _));

    [Theory]
    [InlineData("2600000 1200000", 2600000, 1200000)]
    [InlineData("2600000,1200000", 2600000, 1200000)]
    [InlineData("2'498'751.2 1'114'890.3", 2498751.2, 1114890.3)]
    [InlineData(" 2601996.7 , 1201338.3 ", 2601996.7, 1201338.3)]
    public void TryLv95_accepts(string text, double e, double n)
    {
        Assert.True(AdminArgs.TryLv95(text, out double ge, out double gn));
        Assert.Equal(e, ge, 3);
        Assert.Equal(n, gn, 3);
    }

    [Theory]
    [InlineData("Anna")]
    [InlineData("2600000")]
    [InlineData("1200000 2600000")]   // swapped
    [InlineData("600000 200000")]     // LV03
    [InlineData("2600000 1200000 5")]
    [InlineData("2600000,5 1200000")] // a French decimal comma
    public void TryLv95_rejects(string text) => Assert.False(AdminArgs.TryLv95(text, out _, out _));

    // #2195: a latitude and longitude, for --at and /tp outside Switzerland
    [Theory]
    [InlineData("42.9849,-81.2453", 42.9849, -81.2453)]
    [InlineData("geo:42.9849,-81.2453", 42.9849, -81.2453)]
    [InlineData(" 42.9849  -81.2453 ", 42.9849, -81.2453)]
    [InlineData("46.2044,6.1432", 46.2044, 6.1432)]
    public void TryLatLon_accepts(string text, double lat, double lon)
    {
        Assert.True(AdminArgs.TryLatLon(text, out double a, out double b));
        Assert.Equal(lat, a, 9);
        Assert.Equal(lon, b, 9);
    }

    [Theory]
    [InlineData("2600000 1200000")]
    [InlineData("91,10")]
    [InlineData("42.98,-181")]
    [InlineData("42,98 -81,24")] // decimal commas
    [InlineData("Anna")]
    public void TryLatLon_rejects(string text) => Assert.False(AdminArgs.TryLatLon(text, out _, out _));

    [Theory]
    [InlineData(42.9849, -81.2453)]   // London, Ontario
    [InlineData(46.2044, 6.1432)]     // Geneva
    public void A_typed_latitude_and_longitude_comes_back_where_it_was(double lat, double lon)
    {
        Assert.True(AdminArgs.TryPlace(FormattableString.Invariant($"{lat},{lon}"), out double e, out double n));
        // read back as the game does (GlobalPos.FromLv95: SwissGeodesy at an LHN95 altitude), on the ground and at the
        // spawn's 4.8 km preload altitude: the two normals part by ~1.05e-4 m a metre at London (0.51 m at 4.8 km)
        foreach (double alt in new[] { 0.0, 250, 4800 })
        {
            var g = SwissGeodesy.ToWgs84(e, n, alt);
            double north = (g.LatDeg - lat) * 111_000, east = (g.LonDeg - lon) * 111_000 * Math.Cos(lat * Math.PI / 180);
            Assert.InRange(Math.Sqrt(north * north + east * east), 0, 0.05 + 1.1e-4 * alt);
        }
    }

    [Theory]
    [InlineData("vehicles", true, false, 30f)]
    [InlineData("Items 12.5", false, true, 12.5f)]
    [InlineData("all 5000", true, true, 5000f)]
    [InlineData("all everywhere", true, true, null)]
    [InlineData("vehicle EVERYWHERE", true, false, null)]
    public void TryDespawn_accepts(string text, bool vehicles, bool items, float? radius)
    {
        Assert.True(AdminArgs.TryDespawn(text.Split(' '), out bool v, out bool i, out float? r));
        Assert.Equal((vehicles, items, radius), (v, i, r));
    }

    [Theory]
    [InlineData("")]
    [InlineData("players")]
    [InlineData("items 0")]
    [InlineData("items -5")]
    [InlineData("items 5001")]
    [InlineData("items 3,5")]   // a French decimal comma
    [InlineData("items NaN")]
    [InlineData("items 10 more")]
    public void TryDespawn_rejects(string text) =>
        Assert.False(AdminArgs.TryDespawn(text.Split(' ', StringSplitOptions.RemoveEmptyEntries), out _, out _, out _));
}
