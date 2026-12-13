using System;
using System.Collections.Generic;

namespace UnitSport.World.Stops;

/// <summary>
/// What a vehicle's next-stops display shows (#2071, after TPG's): the line, where it goes, the next stops with their minutes,
/// the last stop with its minutes and its connections, and the clock.
/// </summary>
public sealed record NextStopsView(LineBadge Line, string Destination, (string Name, int Minutes)[] Next,
    (string Name, int Minutes, LineBadge[] Connections) Last, string Clock, string Operator = "")
{
    /// <summary>A trip of TPG's 44 towards Troinex (the user's reference picture), for the model viewer and checks.</summary>
    public static NextStopsView Sample() => new(
        new LineBadge("44", "#00A6A0", "#FFFFFF"), "Troinex, ville",
        [("Troinex, mairie", 11), ("Troinex, Saussac", 12), ("Troinex, Pont-de-Drize", 13)],
        ("Carouge, Tours", 22,
        [
            new LineBadge("11", "#4E9DD6", "#FFFFFF"), new LineBadge("21", "#8A1C3C", "#FFFFFF"),
            new LineBadge("22", "#7A4AA0", "#FFFFFF"), new LineBadge("23", "#C24E9C", "#FFFFFF"),
            new LineBadge("41", "#3FBF9F", "#FFFFFF"), new LineBadge("45", "#00A0C6", "#FFFFFF"),
        ]),
        "13:01", "tpg");
}

/// <summary>
/// A boarded timetabled vehicle's live trip for its next-stops display (#2105 B3, <c>docs/plans/transit-boarding.md</c> section 8):
/// the next three stops and the terminus with their minutes, the timetable's times for this run plus the delay its transit record
/// carries. Pure, tier-0 tested; <c>World.TrafficDeckHost</c> feeds it on every peer from the record.
/// </summary>
public static class LiveTrip
{
    /// <summary>
    /// The repeat of trip times <paramref name="arrive"/> (seconds into the timetable's period) whose arrival at
    /// <paramref name="next"/>, <paramref name="delay"/> s late, lies nearest <paramref name="now"/>: a record names its trip and
    /// next stop, not the hour of the run.
    /// </summary>
    public static long Repeat(double[] arrive, int next, double delay, double now, double period)
    {
        if (arrive.Length == 0 || period <= 0) return 0;
        int k = Math.Clamp(next, 0, arrive.Length - 1);
        return (long)Math.Round((now - delay - arrive[k]) / period);
    }

    /// <summary>
    /// The display's view: <paramref name="names"/> the line's stops, <paramref name="arriveAt"/> this run's scheduled arrivals
    /// (clock seconds), <paramref name="next"/> the stop it goes to next, <paramref name="delay"/> seconds behind (ahead if
    /// negative). Up to three stops before the terminus, then the terminus with <paramref name="connections"/>.
    /// </summary>
    public static NextStopsView View(LineBadge line, string destination, string[] names, double[] arriveAt, int next, double delay,
        double now, LineBadge[] connections, string clock, string op = "")
    {
        int last = Math.Min(names.Length, arriveAt.Length) - 1;
        if (last < 0) return new NextStopsView(line, destination, [], ("", 0, connections), clock, op);
        int from = Math.Clamp(next, 0, last);
        var shown = new List<(string, int)>(3);
        for (int k = from; k < last && shown.Count < 3; k++)
            shown.Add((names[k], StopTimes.MinutesTo(now, arriveAt[k] + delay)));
        return new NextStopsView(line, destination, shown.ToArray(), (names[last], StopTimes.MinutesTo(now, arriveAt[last] + delay), connections),
            clock, op);
    }

    /// <summary>The other lines that stop at <paramref name="stop"/> (by name), one badge per number, at most <paramref name="max"/>.</summary>
    public static LineBadge[] Connections(string stop, string number, IEnumerable<(string Number, string Colour, string TextColour, string[] Stops)> lines,
        int max = 6)
    {
        var seen = new HashSet<string> { number };
        var into = new List<LineBadge>();
        foreach (var l in lines)
        {
            if (into.Count >= max) break;
            if (l.Number.Length == 0 || seen.Contains(l.Number) || Array.IndexOf(l.Stops, stop) < 0) continue;
            seen.Add(l.Number);
            into.Add(new LineBadge(l.Number, l.Colour, l.TextColour));
        }
        into.Sort((a, b) => StopTimes.LineNumberOrder.Instance.Compare(a.Number, b.Number));
        return into.ToArray();
    }
}
