using System.Globalization;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Passenger;

// Plain C# (linked into the unit tests).

/// <summary>
/// What changes about the flight somebody has a ticket for (#3231): another time, another gate, each told once. What was so when the
/// ticket was taken is no news: the sheet and the boards have it.
/// </summary>
public sealed class PassengerNews
{
    private string _flight = "";
    private DateTime _leaves;
    private string? _gate;

    /// <param name="gate">The gate by the name on its door, null while it is not known.</param>
    /// <returns>What to tell, null when nothing changed.</returns>
    public string? Look(Flight? f, string? gate, DateTime now)
    {
        if (f == null) return null;
        // (before the boards show a gate nobody was told one)
        string? shown = f.At(FlightEventKind.GateShown) is { } from && now >= from && !string.IsNullOrEmpty(gate) ? gate : null;
        var leaves = f.EstimatedAt(now);
        if (f.Id != _flight)
        {
            (_flight, _leaves, _gate) = (f.Id, leaves, shown);
            return null;
        }
        if (f.Cancelled || now >= f.Blocks) return null;
        string? time = null, door = null;
        if (Math.Abs((leaves - _leaves).TotalMinutes) >= Flight.Shown)
        {
            time = leaves == f.Scheduled ? $"leaves on time after all, at {Clock(f, leaves)}" : $"now leaves at {Clock(f, leaves)}, not {Clock(f, _leaves)}";
            _leaves = leaves;
        }
        if (shown != null)
        {
            if (_gate != null && _gate != shown) door = $"from gate {shown}, not {_gate}";
            _gate = shown;
        }
        return (time, door) switch
        {
            (null, null) => null,
            (null, _) => $"{f.Number} now leaves {door}.",
            (_, null) => $"{f.Number} {time}.",
            _ => $"{f.Number} {time}, and {door}.",
        };
    }

    /// <summary>The time on the board when it is another than the ticket's, "" else.</summary>
    public static string NewTime(Flight f, DateTime now) => !f.Cancelled && f.EstimatedAt(now) is var at && at != f.Scheduled ? Clock(f, at) : "";

    /// <summary>A moment on the airport's wall clock: the timetable's own hour, moved by as much.</summary>
    public static string Clock(Flight f, DateTime at) => f.LocalScheduled.Add(at - f.Scheduled).ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>What is on a printed pass, and what has changed since it was printed.</summary>
    /// <param name="f">The flight its reader travels with, null for none; its gate now.</param>
    public static string ReadPass(string? data, Flight? f, string? gate, DateTime now)
    {
        var p = data?.Split('|') ?? [];
        if (p.Length < 5) return "Too crumpled to read.";
        string time = p[2], door = p[3].Trim();
        if (f != null && f.Number == p[0] && f.LocalScheduled.ToString("HH:mm", CultureInfo.InvariantCulture) == time)
        {
            if (NewTime(f, now) is { Length: > 0 } late) time += $" (now {late})";
            if (!string.IsNullOrEmpty(gate) && gate != door) door = door.Length > 0 ? $"{door} (now {gate})" : gate;
        }
        return $"{p[0]} to {p[1]}, {time}{(door.Length > 0 ? $", gate {door}" : "")}, seat {p[4]}.";
    }
}
