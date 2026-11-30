using System.Globalization;
using System.Text;

namespace UnitSport.World.Stops;

/// <summary>A line as a stop shows it (#2071): its number on a badge in the line's colours (<c>#RRGGBB</c>, as GTFS gives them).</summary>
public sealed record LineBadge(string Number, string Colour, string TextColour);

/// <summary>
/// One line's departures from a stop, one way (#2071): where it goes and when it leaves, seconds into the timetable's repeated
/// period (#2064's Taktfahrplan: one hour, the same every hour). Times may run past the period (a trip that started late in it).
/// <paramref name="FirstH"/> and <paramref name="LastH"/>: its service hours in the sky's hours (<c>WorldClock</c>, the user's
/// decision, Nov 29), the first and last departure, when #2064's runtime gives them (<c>BusService.Hours</c>); NaN when unknown.
/// <paramref name="Trips"/> and <paramref name="RunOffsetS"/>, parallel to <paramref name="DepartS"/> when given (bus lines): each
/// departure's trip (its index among its pattern's trips sorted by start, as the traffic numbers them) and how long after its run's
/// start (its arrival at the first stop) it leaves here, so the countdown can ask whether that run runs (<c>BusService.Runs</c>, the
/// night service); null: every departure runs.
/// </summary>
public sealed record StopLineTimes(LineBadge Line, string Destination, double[] DepartS, double FirstH = double.NaN, double LastH = double.NaN,
    int[]? Trips = null, double[]? RunOffsetS = null);

/// <summary>
/// What a stop tells its passengers (#2071): its name and platform, the lines serving it (the totem's badges, in number order),
/// each line's departures for the paper timetable and the countdown display, and whether it is busy enough for a display.
/// Built from #2064's <c>TransitLine</c> data (or a sample); pure, no Godot.
/// </summary>
public sealed record StopBoard(string Name, string Platform, string Operator, LineBadge[] Lines, StopLineTimes[] Times,
    bool Display, double Period = 3600)
{
    /// <summary>A stop with at least this many departures an hour gets a countdown display (TPG puts them at busy stops).</summary>
    public const int DisplayFrom = 8;
}

/// <summary>A departure the countdown shows: which of the board's <see cref="StopBoard.Times"/> and when (clock seconds).</summary>
public readonly record struct Departure(int Times, double At);

/// <summary>
/// The stop's timetable maths (#2071), pure: the next departures at a moment of the shared clock (the same answers on every
/// peer: <c>Net.ClockSync.SimNow</c>, the clock #2064's buses run by), the minutes to wait, and the paper timetable's lines.
/// </summary>
public static class StopTimes
{
    /// <summary>
    /// The next departures after <paramref name="now"/> (clock seconds), soonest first, into <paramref name="into"/>; returns how
    /// many. No allocation: a countdown asks once a minute. <paramref name="runs"/>, when given, is asked of every departure that
    /// knows its trip (<see cref="StopLineTimes.Trips"/>): which of the board's times, the trip, and its run's start (clock seconds);
    /// a run it says does not run (thinned at night, out of service) is skipped.
    /// </summary>
    public static int Next(StopBoard board, double now, Span<Departure> into, Func<int, int, double, bool>? runs = null)
    {
        int count = 0;
        if (into.Length == 0 || board.Period <= 0) return 0;
        long repeat = (long)Math.Floor(now / board.Period);
        // this period, the one before (a trip running past its period's end) and the next
        for (long r = repeat - 1; r <= repeat + 1; r++)
            for (int t = 0; t < board.Times.Length; t++)
            {
                var times = board.Times[t];
                bool ask = runs != null && times.Trips != null && times.RunOffsetS != null;
                for (int k = 0; k < times.DepartS.Length; k++)
                {
                    double at = r * board.Period + times.DepartS[k];
                    if (at < now) continue;
                    if (ask && times.Trips![k] >= 0 && !runs!(t, times.Trips[k], at - times.RunOffsetS![k])) continue;
                    Insert(into, ref count, new Departure(t, at));
                }
            }
        return count;
    }

    // keeps the soonest into.Length, sorted
    private static void Insert(Span<Departure> into, ref int count, Departure d)
    {
        int i = count;
        while (i > 0 && into[i - 1].At > d.At) i--;
        if (i >= into.Length) return;
        int last = Math.Min(count, into.Length - 1);
        for (int k = last; k > i; k--) into[k] = into[k - 1];
        into[i] = d;
        if (count < into.Length) count++;
    }

    /// <summary>Whole minutes to wait for a departure at <paramref name="at"/> (0 when it leaves within the minute), as a stop's display counts.</summary>
    public static int MinutesTo(double now, double at) => Math.Max(0, (int)Math.Floor((at - now) / 60.0));

    /// <summary>The minute of the clock (whole minutes since its zero): a display redraws only when it changes.</summary>
    public static long Minute(double now) => (long)Math.Floor(now / 60.0);

    /// <summary>"12:42": the hour and minute of a clock time, the day's (s).</summary>
    public static string Clock(double now)
    {
        long minutes = (long)Math.Floor(now / 60.0);
        long day = ((minutes % 1440) + 1440) % 1440;
        return $"{day / 60:00}:{day % 60:00}";
    }

    /// <summary>"05:30": an hour of the sky's clock (0..24, wrapped).</summary>
    public static string HourClock(double hours) => Clock(hours * 3600.0);

    /// <summary>
    /// The paper timetable (#2071): one entry per line and destination, how often it leaves and in which hours, as the user
    /// decided (Nov 29): "every 15 min, 05:30-00:30" (the service hours in the sky's hours, when known); a line whose departures
    /// are not evenly spaced reads "4 an hour". Sorted by line number, then destination.
    /// </summary>
    public static IReadOnlyList<(LineBadge Line, string Destination, string Minutes)> Paper(StopBoard board)
    {
        var rows = new List<(LineBadge, string, string)>();
        foreach (var t in board.Times.OrderBy(t => t.Line.Number, LineNumberOrder.Instance).ThenBy(t => t.Destination, StringComparer.Ordinal))
        {
            var minutes = t.DepartS
                .Select(s => (int)Math.Floor((((s % board.Period) + board.Period) % board.Period) / 60.0))
                .Distinct().Order().ToArray();
            var sb = new StringBuilder();
            int every = Interval(minutes, (int)Math.Round(board.Period / 60.0));
            if (minutes.Length == 0) sb.Append("no departures");
            else if (every > 0) sb.Append("every ").Append(every.ToString(CultureInfo.InvariantCulture)).Append(" min");
            else sb.Append(minutes.Length.ToString(CultureInfo.InvariantCulture)).Append(board.Period == 3600 ? " an hour" : " a period");
            if (!double.IsNaN(t.FirstH) && !double.IsNaN(t.LastH))
                sb.Append(", ").Append(HourClock(t.FirstH)).Append('-').Append(HourClock(t.LastH));
            rows.Add((t.Line, t.Destination, sb.ToString()));
        }
        return rows;
    }

    /// <summary>
    /// The interval (min) of departures at <paramref name="minutes"/> past the period's start, sorted, when they are evenly spaced
    /// round the period (within a minute: GTFS rounds); 0 when they are not; the period itself for a single one.
    /// </summary>
    public static int Interval(int[] minutes, int periodMin)
    {
        if (minutes.Length == 0) return 0;
        if (minutes.Length == 1) return periodMin;
        double even = (double)periodMin / minutes.Length;
        for (int i = 0; i < minutes.Length; i++)
        {
            int gap = (i + 1 < minutes.Length ? minutes[i + 1] : minutes[0] + periodMin) - minutes[i];
            if (Math.Abs(gap - even) > 1.0) return 0;
        }
        return (int)Math.Round(even);
    }

    /// <summary>"2" before "10" before "A" before "N1": numbers by value first, then the rest as text.</summary>
    public sealed class LineNumberOrder : IComparer<string>
    {
        public static readonly LineNumberOrder Instance = new();

        public int Compare(string? a, string? b)
        {
            bool na = int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out int ia);
            bool nb = int.TryParse(b, NumberStyles.None, CultureInfo.InvariantCulture, out int ib);
            if (na && nb) return ia.CompareTo(ib);
            if (na != nb) return na ? -1 : 1;
            return string.CompareOrdinal(a, b);
        }
    }

    /// <summary>A Cornavin-like sample board (#2071): the model viewer's totem and the checks, until #2064's data reaches stops.</summary>
    public static StopBoard Sample(bool display = true)
    {
        var two = new LineBadge("2", "#C9D200", "#000000");
        var six = new LineBadge("6", "#0099D8", "#FFFFFF");
        var seven = new LineBadge("7", "#009B4E", "#FFFFFF");
        var ten = new LineBadge("10", "#E2001A", "#FFFFFF");
        static double[] Every(int first, int every)
        {
            var list = new List<double>();
            for (int m = first; m < 60; m += every) list.Add(m * 60.0);
            return list.ToArray();
        }
        return new StopBoard("Gare Cornavin", "C", "tpg", [two, six, seven, ten],
        [
            new(two, "Genève-Plage", Every(5, 15)),
            new(six, "Genève-Plage", Every(2, 12)),
            new(seven, "Hôpital", Every(9, 10)),
            new(ten, "Aéroport", Every(14, 20)),
        ], display);
    }
}
