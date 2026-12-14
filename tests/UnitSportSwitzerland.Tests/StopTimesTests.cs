using UnitSport.World.Stops;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#2071: a stop's departures on the shared clock, the countdown's minutes, the paper timetable.</summary>
public class StopTimesTests
{
    private static readonly LineBadge A = new("2", "#C9D200", "#000000"), B = new("10", "#E2001A", "#FFFFFF");

    private static StopBoard Board() => new("Stop", "C", "tpg", [B, A],
    [
        new(B, "Aéroport", [14 * 60.0, 34 * 60.0, 54 * 60.0]),
        new(A, "Genève-Plage", [5 * 60.0, 20 * 60.0, 35 * 60.0, 50 * 60.0]),
    ], Display: true);

    [Fact]
    public void Next_departures_are_the_soonest_in_order_across_the_hour()
    {
        var into = new Departure[4];
        double now = 7 * 3600 + 52 * 60;   // 07:52
        int n = StopTimes.Next(Board(), now, into);
        Assert.Equal(4, n);
        // 07:54 line 10, 08:05 line 2, 08:14 line 10, 08:20 line 2
        Assert.Equal([7 * 3600 + 54 * 60.0, 8 * 3600 + 5 * 60.0, 8 * 3600 + 14 * 60.0, 8 * 3600 + 20 * 60.0], into.Select(d => d.At).ToArray());
        Assert.Equal([0, 1, 0, 1], into.Select(d => d.Times).ToArray());
    }

    [Fact]
    public void A_departure_this_second_still_shows_and_counts_zero_minutes()
    {
        var into = new Departure[1];
        double now = 3600 + 5 * 60;
        Assert.Equal(1, StopTimes.Next(Board(), now, into));
        Assert.Equal(now, into[0].At);
        Assert.Equal(0, StopTimes.MinutesTo(now, into[0].At));
        Assert.Equal(1, StopTimes.MinutesTo(now, now + 119));
    }

    [Fact]
    public void A_trip_past_its_period_counts_in_the_next_hour()
    {
        var board = Board() with { Times = [new(A, "Late", [3600 + 2 * 60.0])] };
        var into = new Departure[2];
        int n = StopTimes.Next(board, 5 * 3600 + 1 * 60, into);   // 05:01: the previous hour's trip leaves 05:02
        Assert.Equal(2, n);
        Assert.Equal(5 * 3600 + 2 * 60.0, into[0].At);
        Assert.Equal(6 * 3600 + 2 * 60.0, into[1].At);
    }

    [Fact]
    public void Paper_prints_the_interval_and_service_hours_by_line_number()
    {
        var b = Board();
        var board = b with { Times = [b.Times[0], b.Times[1] with { FirstH = 5.5, LastH = 0.5 }, new(B, "Odd", [0, 10 * 60.0, 40 * 60.0])] };
        var paper = StopTimes.Paper(board);
        Assert.Equal(3, paper.Count);
        Assert.Equal("2", paper[0].Line.Number);
        Assert.Equal("every 15 min, 05:30-00:30", paper[0].Minutes);
        Assert.Equal("10", paper[1].Line.Number);
        Assert.Equal("every 20 min", paper[1].Minutes);   // Aéroport sorts before Odd
        Assert.Equal("3 an hour", paper[2].Minutes);
    }

    [Fact]
    public void Next_skips_the_runs_that_do_not_run()
    {
        // line 2's four trips (indices 0..3), leaving here 2 min after their runs start; every other trip dropped
        var b = Board();
        var board = b with { Times = [b.Times[0], b.Times[1] with { Trips = [0, 1, 2, 3], RunOffsetS = [120, 120, 120, 120] }] };
        var asked = new List<(int Times, int Trip, double Start)>();
        bool EvenOnly(int times, int trip, double start)
        {
            asked.Add((times, trip, start));
            return trip % 2 == 0;
        }
        var into = new Departure[4];
        double now = 7 * 3600 + 52 * 60;   // 07:52
        int n = StopTimes.Next(board, now, into, EvenOnly);
        Assert.Equal(4, n);
        // 07:54 line 10, 08:05 line 2 (trip 0), 08:14 line 10, 08:34 line 10; 08:20 (trip 1) and 08:50 (trip 3) do not run
        Assert.Equal([7 * 3600 + 54 * 60.0, 8 * 3600 + 5 * 60.0, 8 * 3600 + 14 * 60.0, 8 * 3600 + 34 * 60.0], into.Select(d => d.At).ToArray());
        Assert.Equal([0, 1, 0, 0], into.Select(d => d.Times).ToArray());
        // only the line that knows its trips is asked, with the run's start on the departure's clock
        Assert.All(asked, a => Assert.Equal(1, a.Times));
        Assert.Contains((1, 1, 8 * 3600 + 18 * 60.0), asked);
        // without the predicate every departure shows
        Assert.Equal(8 * 3600 + 20 * 60.0, into[..StopTimes.Next(board, now, into)][3].At);
    }

    [Fact]
    public void At_night_the_countdown_shows_the_runs_the_service_keeps()
    {
        // BusService's night thinning, the sky's hour taken as the clock's: from 20:30 only the even trips run
        var b = Board();
        var board = b with { Times = [b.Times[1] with { Trips = [0, 1, 2, 3], RunOffsetS = [0, 0, 0, 0] }] };
        var into = new Departure[3];
        Assert.Equal(3, StopTimes.Next(board, 21 * 3600, into, static (_, trip, start) => UnitSport.World.BusService.Runs(trip, start / 3600.0)));
        Assert.Equal([21 * 3600 + 5 * 60.0, 21 * 3600 + 35 * 60.0, 22 * 3600 + 5 * 60.0], into.Select(d => d.At).ToArray());
        Assert.Equal(4, StopTimes.Next(board, 12 * 3600, new Departure[4], static (_, trip, start) => UnitSport.World.BusService.Runs(trip, start / 3600.0)));
    }

    [Fact]
    public void Paper_wraps_service_past_midnight()
    {
        var b = Board();
        var board = b with { Times = [b.Times[1] with { FirstH = 5.5, LastH = 24.5 }] };
        Assert.Equal("every 15 min, 05:30-00:30", StopTimes.Paper(board)[0].Minutes);
    }

    [Fact]
    public void Interval_allows_a_minute_of_rounding()
    {
        Assert.Equal(15, StopTimes.Interval([1, 16, 31, 46], 60));
        Assert.Equal(8, StopTimes.Interval([0, 7, 15, 22, 30, 37, 45, 52], 60));
        Assert.Equal(0, StopTimes.Interval([0, 10, 40], 60));
        Assert.Equal(60, StopTimes.Interval([12], 60));
    }

    [Fact]
    public void Clock_and_minute()
    {
        Assert.Equal("12:42", StopTimes.Clock(12 * 3600 + 42 * 60 + 59));
        Assert.Equal("00:00", StopTimes.Clock(86400));
        Assert.Equal(StopTimes.Minute(600), StopTimes.Minute(659));
        Assert.NotEqual(StopTimes.Minute(659), StopTimes.Minute(660));
    }

    [Fact]
    public void Line_numbers_sort_by_value_then_text()
    {
        var sorted = new[] { "N1", "10", "A", "2" }.Order(StopTimes.LineNumberOrder.Instance).ToArray();
        Assert.Equal(["2", "10", "A", "N1"], sorted);
    }
}
