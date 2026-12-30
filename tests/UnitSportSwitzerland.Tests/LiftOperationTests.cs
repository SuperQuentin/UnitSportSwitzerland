using System;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using UnitSport.World.Snow;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>Who decides whether a lift runs (#3383): a player's hand, its opening hours, the wind, and which wins.</summary>
public class LiftOperationTests
{
    private static readonly LiftRules Off = default, Hours = new(true, false, false), Wind = new(false, true, false), Both = new(true, true, false);

    private static LiftDesk Desk(RopewayKind kind = RopewayKind.Chair, double length = 1200)
    {
        var line = new RopewayLine(kind == RopewayKind.CableCar ? RopewayKind.Gondola : kind, [0, 0], [0, length], [1000, 1300]);
        if (kind == RopewayKind.CableCar) line.Apply(new RopewayInfo(0, 0, 0, length, "cable_car", 0, 0, null, ""));
        return new LiftDesk(line);
    }

    /// <summary>Ticks as the service does until <paramref name="until"/>.</summary>
    private static void Pass(LiftDesk desk, double from, double until)
    {
        for (double t = from; t <= until; t += 0.5) desk.Tick(t);
    }

    [Fact]
    public void With_the_rules_off_no_hour_and_no_storm_touches_a_lift()
    {
        var desk = Desk();
        for (double hour = 0; hour < 24; hour += 0.5) Assert.False(desk.Judge(Off, hour, 60, hour * 60));
        Assert.Equal(LiftRun.Normal, desk.Run);
    }

    [Theory]
    [InlineData(RopewayKind.Chair, 12, true)]
    [InlineData(RopewayKind.Chair, 20, false)]
    [InlineData(RopewayKind.TBar, 8, false)]
    [InlineData(RopewayKind.CableCar, 20, true)]
    [InlineData(RopewayKind.CableCar, 23, false)]
    [InlineData(RopewayKind.CableCar, 3, false)]
    public void Ski_lifts_run_by_day_and_cable_cars_into_the_evening(RopewayKind kind, double hour, bool open)
    {
        var desk = Desk(kind);
        desk.Judge(Hours, hour, 0, 100);
        Assert.Equal(open, desk.Open);
        Assert.Equal(open, desk.Run.Open);
        Assert.Equal(open ? LiftWhy.None : LiftWhy.Hours, desk.Why);
    }

    [Fact]
    public void At_closing_time_it_empties_before_it_stops_and_opens_again_in_the_morning()
    {
        var desk = Desk();
        desk.Judge(Hours, 16, 0, 1000);
        Assert.True(desk.Judge(Hours, 16.6, 0, 1010));
        Assert.False(desk.Run.Open);
        Assert.Equal(1f, desk.Run.To);
        Pass(desk, 1010, 1010 + desk.Line.Profile.RideTime - 10);
        Assert.Equal(1f, desk.Run.To);       // whoever left the bottom last is still on the way
        Pass(desk, 1010, 1020 + desk.Line.Profile.Period);
        Assert.Equal(0f, desk.Run.To);
        Assert.False(desk.Judge(Hours, 23, 0, 5000));
        Assert.True(desk.Judge(Hours, 8.6, 0, 6000));
        Assert.True(desk.Run is { Open: true, To: 1 });
    }

    [Fact]
    public void One_first_seen_at_night_stands_still_already_and_a_cable_car_at_its_stations()
    {
        var desk = Desk(RopewayKind.CableCar);
        Assert.True(desk.Judge(Hours, 2, 0, 777, unseen: true));
        Assert.Equal(0f, desk.Run.RateAt(777));
        for (int i = 0; i < 2; i++)
        {
            var (s, _, _) = RopewayMotion.Carrier(desk.Line, i, desk.Run.TimeAt(900));
            Assert.True(s < 0.01f || s > desk.Line.Length - 0.01f);
        }
    }

    [Fact]
    public void Closed_by_hand_it_stays_closed_until_a_hand_opens_it()
    {
        var desk = Desk();
        Assert.True(desk.Order(LiftOrder.Close, 0));
        Pass(desk, 0, 2000);
        foreach (double hour in new[] { 20.0, 3, 9, 12 })
        {
            desk.Judge(Hours, hour, 0, 2000 + hour);
            Assert.Equal(LiftWhy.Hand, desk.Why);
            Assert.False(desk.Run.Open);
        }
        desk.Judge(Off, 12, 0, 3000);
        Assert.False(desk.Run.Open);
        Assert.True(desk.Order(LiftOrder.Open, 3001));
        Assert.True(desk.Run is { Open: true, To: 1 });
    }

    [Fact]
    public void Opened_by_hand_at_night_it_runs_until_the_next_closing_time()
    {
        var desk = Desk();
        desk.Judge(Hours, 22, 0, 0, unseen: true);
        Assert.True(desk.Order(LiftOrder.Open, 10));
        desk.Judge(Hours, 23, 0, 20);
        Assert.True(desk.Run.Open);
        desk.Judge(Hours, 12, 0, 30);
        Assert.True(desk.Run.Open);
        desk.Judge(Hours, 17, 0, 40);
        Assert.False(desk.Run.Open);
    }

    [Fact]
    public void Opened_by_hand_at_night_a_storm_still_closes_it()
    {
        var desk = Desk();
        desk.Judge(Both, 22, 0, 0);
        desk.Order(LiftOrder.Open, 10);
        desk.Judge(Both, 22, 30, 20);
        Assert.Equal(LiftWhy.Wind, desk.Why);
        Assert.False(desk.Run.Open);
    }

    [Fact]
    public void Wind_slows_it_a_storm_closes_it_and_a_gust_round_the_limit_does_not_open_and_close_it()
    {
        var desk = Desk();
        float limit = LiftTimes.ClosingGust(RopewayKind.Chair);
        desk.Judge(Wind, 12, limit * 0.5f, 0);
        Assert.Equal(1f, desk.Run.To);
        desk.Judge(Wind, 12, limit * 0.8f, 10);
        Assert.True(desk.Run is { Open: true, To: LiftDesk.SlowRate });
        desk.Judge(Wind, 12, limit * 0.7f, 20);
        Assert.Equal(LiftDesk.SlowRate, desk.Run.To);
        desk.Judge(Wind, 12, limit * 1.05f, 30);
        Assert.Equal(LiftWhy.Wind, desk.Why);
        desk.Judge(Wind, 12, limit * 0.95f, 40);
        Assert.False(desk.Run.Open);
        desk.Judge(Wind, 12, limit * 0.3f, 50);
        Assert.True(desk.Run is { Open: true, To: 1 });
    }

    [Fact]
    public void A_chair_closes_before_a_gondola_and_a_gondola_before_a_cable_car() =>
        Assert.True(LiftTimes.ClosingGust(RopewayKind.Chair) < LiftTimes.ClosingGust(RopewayKind.Gondola)
            && LiftTimes.ClosingGust(RopewayKind.Gondola) < LiftTimes.ClosingGust(RopewayKind.CableCar));

    [Fact]
    public void Turning_the_rules_off_opens_what_they_closed()
    {
        var desk = Desk();
        desk.Judge(Both, 23, 40, 0);
        Assert.False(desk.Run.Open);
        Assert.True(desk.Judge(Off, 23, 40, 10));
        Assert.True(desk.Run is { Open: true, To: 1 });
    }

    [Fact]
    public void A_stop_ends_by_itself_and_the_lift_then_does_what_it_should_by_then()
    {
        var desk = Desk();
        Assert.True(desk.Order(LiftOrder.Stop, 0));
        Assert.False(desk.Order(LiftOrder.Stop, 5));
        Pass(desk, 0, 20);
        Assert.Equal(0f, desk.Run.To);
        Pass(desk, 20, 40);
        Assert.True(desk.Run is { Open: true, To: 1 });

        // closed while it stands: it empties once it runs again
        desk.Order(LiftOrder.Stop, 100);
        Assert.True(desk.Order(LiftOrder.Close, 110));
        Assert.True(desk.Run is { Open: false, To: 0 });
        Pass(desk, 110, 140);
        Assert.True(desk.Run is { Open: false, To: 1 });
        Pass(desk, 140, 200 + desk.Line.Profile.Period);
        Assert.Equal(0f, desk.Run.To);
    }

    [Fact]
    public void Whatever_is_ordered_in_whatever_order_no_carrier_jumps()
    {
        var rng = new Random(3383);
        var desk = Desk();
        double last = desk.Run.TimeAt(0);
        float rate = 1;
        // what a peer shows: it hears of each run as it is decided
        LiftCourse? shown = null;
        for (int i = 1; i < 40000; i++)
        {
            double sim = i * 0.1;
            if (rng.Next(60) == 0) desk.Order((LiftOrder)rng.Next(4), sim);
            if (i % 20 == 0) desk.Judge(Both, sim / 60 % 24, 10 + 10 * MathF.Sin((float)sim / 200), sim);
            desk.Tick(sim);
            if (desk.Run != (shown?.Run ?? LiftRun.Normal)) shown = LiftCourse.After(shown, desk.Run, desk.Why, sim);
            double now = shown?.TimeAt(sim) ?? sim;
            float speed = shown?.RateAt(sim) ?? 1;
            Assert.InRange(Math.Abs(speed - rate), 0, 0.1 / LiftRun.Ramp + 1e-4);
            rate = speed;
            Assert.InRange(now - last, -1e-6, 0.1 + 1e-6);
            last = now;
        }
        Assert.NotNull(shown);
    }

    /// <summary>#2341: a cabin is walked into without asking, so somebody may be in one long after the last boarding.</summary>
    [Theory]
    [InlineData(RopewayKind.Gondola)]
    [InlineData(RopewayKind.CableCar)]
    public void Closed_it_runs_on_while_somebody_is_in_a_cabin(RopewayKind kind)
    {
        var desk = Desk(kind);
        desk.Order(LiftOrder.Close, 0);
        double sim = 0, until = 3 * desk.Line.Profile.Period;
        for (; sim < until; sim += 0.5)
        {
            desk.Tick(sim, aboard: true);
            Assert.True(desk.Run is { Open: false, To: 1 }, $"at {sim:0} s it is {desk.Run}");
        }
        for (; sim < 2 * until; sim += 0.5) desk.Tick(sim);
        Assert.Equal(0f, desk.Run.RateAt(sim));
        if (kind != RopewayKind.CableCar) return;
        for (int i = 0; i < 2; i++)   // still at the end of a trip, whenever that somebody got out
        {
            float s = RopewayMotion.Carrier(desk.Line, i, desk.Run.TimeAt(sim)).S;
            Assert.True(s < 0.01f || s > desk.Line.Length - 0.01f, $"cabin {i} hangs at {s:0.0} m");
        }
    }

    [Fact]
    public void A_closed_lift_that_stands_brings_whoever_is_shut_in_to_a_station()
    {
        var desk = Desk(RopewayKind.Gondola);
        desk.Order(LiftOrder.Close, 0);
        Pass(desk, 0, 2000);
        Assert.Equal(0f, desk.Run.To);
        Assert.False(desk.Tick(2001, aboard: true));   // in a cabin with its doors open: they can walk out
        Assert.True(desk.Tick(2002, aboard: true, shutIn: true));
        Assert.True(desk.Run is { Open: false, To: 1 });
        Pass(desk, 2002, 4000);
        Assert.Equal(0f, desk.Run.To);
    }

    [Fact]
    public void Rules_cross_the_wire_as_they_are()
    {
        for (byte b = 0; b < 8; b++) Assert.Equal(b, LiftRules.FromWire(b).Wire);
    }

    // ---- the wind -------------------------------------------------------------------------------

    [Fact]
    public void Most_days_let_a_chairlift_run_and_some_close_it()
    {
        var days = Enumerable.Range(0, 2000).Select(d => SnowWeather.ForDay(d, SnowService_Seed)).ToArray();
        double closed = days.Count(d => d.GustAt(d.WindPeak, 2000) > LiftTimes.ClosingGust(RopewayKind.Chair)) / 2000.0;
        Assert.InRange(closed, 0.05, 0.25);
        double cable = days.Count(d => d.GustAt(d.WindPeak, 2000) > LiftTimes.ClosingGust(RopewayKind.CableCar)) / 2000.0;
        Assert.InRange(cable, 0.005, closed / 2);
        Assert.Equal(days[7], SnowWeather.ForDay(7, SnowService_Seed));
    }

    private const int SnowService_Seed = 887;

    [Fact]
    public void Gusts_are_strongest_at_their_hour_and_higher_up()
    {
        var day = SnowWeather.ForDay(3, SnowService_Seed);
        Assert.True(day.GustAt(day.WindPeak, 2000) >= day.GustAt(day.WindPeak + 5, 2000));
        Assert.True(day.GustAt(12, 3000) > day.GustAt(12, 600));
    }

    [Fact]
    public void An_admins_wind_blows_all_day()
    {
        var ov = WeatherCommand.Apply(null, 5, "wind 90", out string? error);
        Assert.Null(error);
        var day = SnowWeather.ForDay(5, SnowService_Seed, ov);
        foreach (double hour in new[] { 6.0, 12, 25 }) Assert.Equal(25f, day.GustAt(hour, 2000), 2);
        Assert.Contains("90 km/h", WeatherCommand.Describe(day, 12, ov));
        WeatherCommand.Apply(null, 5, "wind 900", out error);
        Assert.NotNull(error);
    }
}
