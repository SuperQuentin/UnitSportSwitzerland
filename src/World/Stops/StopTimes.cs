using System.Globalization;
using System.Text;

namespace UnitSport.World.Stops;

/// <summary>A line as a stop shows it (#2071): its number on a badge in the line's colours (<c>#RRGGBB</c>, as GTFS gives them).</summary>
public sealed record LineBadge(string Number, string Colour, string TextColour);

/// <summary>
/// One line's departures from a stop, one way (#2071): where it goes and when it leaves, seconds into the timetable's repeated
/// period (#2064's Taktfahrplan: one hour, the same every hour). Times may run past the period (a trip that started late in it).
/// </summary>
public sealed record StopLineTimes(LineBadge Line, string Destination, double[] DepartS);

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
    /// many. No allocation: a countdown asks once a minute.
    /// </summary>
    public static int Next(StopBoard board, double now, Span<Departure> into)
    {
        int count = 0;
        if (into.Length == 0 || board.Period <= 0) return 0;
        long repeat = (long)Math.Floor(now / board.Period);
        // this period, the one before (a trip running past its period's end) and the next
        for (long r = repeat - 1; r <= repeat + 1; r++)
            for (int t = 0; t < board.Times.Length; t++)
                foreach (double s in board.Times[t].DepartS)
                {
                    double at = r * board.Period + s;
                    if (at < now) continue;
                    Insert(into, ref count, new Departure(t, at));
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

    /// <summary>
    /// The paper timetable (#2071): one entry per line and destination, its departures as minutes past the hour, as a Swiss stop
    /// prints a Taktfahrplan ("every hour at .05 .20 .35 .50"). A period other than an hour prints its minutes from the period's
    /// start. Sorted by line number, then destination.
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
            foreach (int m in minutes)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append('.').Append(m.ToString("00", CultureInfo.InvariantCulture));
            }
            rows.Add((t.Line, t.Destination, sb.ToString()));
        }
        return rows;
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
