using UnitSport.World.Aurora;
using UnitSport.World.Snow;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The northern lights' nights (#2945): how often by latitude, and the same for everyone.</summary>
public class AuroraRulesTests
{
    private const int Seed = 2945, Many = 20000;

    private static double Share(double lat, double lon)
    {
        double m = AuroraRules.MagneticLatitude(lat, lon);
        int seen = 0;
        for (long n = 0; n < Many; n++)
            if (AuroraRules.Seen(AuroraRules.Of(n, Seed), m)) seen++;
        return seen / (double)Many;
    }

    [Fact]
    public void AboutOneNightInThreeOverSwitzerland()
    {
        Assert.InRange(Share(46.95, 7.45), 0.30, 0.40);   // Bern
        Assert.InRange(Share(46.0, 8.95), 0.27, 0.40);    // Lugano
        Assert.InRange(Share(47.7, 8.63), 0.30, 0.42);    // Schaffhausen
    }

    [Fact]
    public void MoreNightsTheFurtherNorth()
    {
        double last = -1;
        foreach (double lat in new[] { 0.0, 20, 35, 41.9, 46.95, 52.5, 59.3, 69.65 })
        {
            double s = Share(lat, 10);
            Assert.True(s >= last, $"{lat}: {s} after {last}");
            last = s;
        }
        Assert.Equal(0, Share(0, 10));
        Assert.True(last > 0.95);                         // Tromso, nearly every night
        Assert.True(Share(42.98, -81.25) > Share(46.95, 7.45) + 0.08);   // London, Ontario: nearer the magnetic pole than Bern
    }

    [Fact]
    public void SomeSwissNightsAreOverheadAndMostAreLow()
    {
        double m = AuroraRules.MagneticLatitude(46.95, 7.45);
        int seen = 0, high = 0;
        for (long n = 0; n < Many; n++)
        {
            var s = AuroraRules.Of(n, Seed);
            if (!AuroraRules.Seen(s, m)) continue;
            seen++;
            if (AuroraRules.Overhead(s, m) > 0.5f) high++;
        }
        Assert.InRange(high / (double)seen, 0.2, 0.5);
    }

    [Fact]
    public void CloudTakesFewOfTheNights()
    {
        double m = AuroraRules.MagneticLatitude(46.95, 7.45);
        int clear = 0;
        for (long n = 0; n < Many; n++)
            if (AuroraRules.Seen(AuroraRules.Of(n, Seed), m) && AuroraRules.Through(SnowWeather.ForDay(n, 887).Cloud) > 0.3f) clear++;
        Assert.InRange(clear / (double)Many, 0.27, 0.38);
    }

    [Theory]
    [InlineData(7.45)]
    [InlineData(-81.25)]
    [InlineData(140)]
    public void ANightChangesAtThePlacesNoon(double lon)
    {
        // the hour of the world's (Swiss, UTC+1) clock at which the sun stands south there
        double noon = 12 - (lon - 15) / 15;
        double day = 100 * 86400.0;
        long before = AuroraRules.NightOf(day + (noon - 0.1) * 3600, lon), after = AuroraRules.NightOf(day + (noon + 0.1) * 3600, lon);
        Assert.Equal(before + 1, after);
        // and nowhere in the night
        Assert.Equal(AuroraRules.NightOf(day + (noon + 1) * 3600, lon), AuroraRules.NightOf(day + (noon + 23) * 3600, lon));
    }

    [Fact]
    public void TheBreathNeverHidesThem()
    {
        for (int i = 0; i < 5000; i++) Assert.InRange(AuroraRules.Breath(i * 3.7, 12), 0.55f, 1f);
        // and does not jump
        for (int i = 0; i < 5000; i++) Assert.True(Math.Abs(AuroraRules.Breath(i * 0.1, 12) - AuroraRules.Breath(i * 0.1 + 0.1, 12)) < 0.01f);
    }

    [Fact]
    public void AnAdminsStorm()
    {
        double bern = AuroraRules.MagneticLatitude(46.95, 7.45);
        Assert.False(AuroraRules.Seen(AuroraRules.Asked(0), bern));
        Assert.True(AuroraRules.Seen(AuroraRules.Asked(0.05f), bern));
        Assert.True(AuroraRules.Overhead(AuroraRules.Asked(0.05f), bern) < 0.01f);
        Assert.True(AuroraRules.Overhead(AuroraRules.Asked(1), bern) > 0.99f);

        var ov = WeatherCommand.Apply(null, 5, "aurora strong", out string? error);
        Assert.Null(error);
        Assert.Equal(1f, ov!.Aurora);
        ov = WeatherCommand.Apply(ov, 5, "aurora 40", out error);
        Assert.Equal(0.4f, ov!.Aurora!.Value, 3);
        // as the server sends it, and as an older one does, without the field
        Assert.Equal(ov, System.Text.Json.JsonSerializer.Deserialize<WeatherOverride>(System.Text.Json.JsonSerializer.Serialize(ov)));
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<WeatherOverride>("{\"Day\":5}")!.Aurora);
        ov = WeatherCommand.Apply(ov, 5, "aurora off", out error);
        Assert.Equal(0f, ov!.Aurora);
        ov = WeatherCommand.Apply(ov, 5, "aurora auto", out error);
        Assert.Null(ov!.Aurora);
        WeatherCommand.Apply(null, 5, "aurora maybe", out error);
        Assert.NotNull(error);
        // the day itself is the generated one: an aurora changes no snow
        Assert.Equal(SnowWeather.ForDay(5, 887), SnowWeather.ForDay(5, 887, new WeatherOverride(Aurora: 1f, Day: 5)));
    }
}
