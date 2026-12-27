using System.Globalization;
using UnitSport.Adventure.Story;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Info;

/// <summary>Which speakers say something: those of the street side, past security, or round the belts.</summary>
public enum InfoArea { Landside, Airside, Reclaim }

/// <summary>One announcement: when it starts and how long it lasts, and its line in each of the place's languages.</summary>
public sealed record Announcement(string Id, InfoCall Call, InfoArea Area, DateTime At, DateTime Start, double Seconds, string[] Lines);

/// <summary>
/// What the speakers say (#2608): the flights' events put into words, one at a time in each area. The queue is worked out
/// from the flights alone, so everybody hears the same thing at the same moment with nothing sent.
/// </summary>
public sealed class Announcer(StreetLanguage[] languages, InfoPlace site)
{
    /// <summary>The chime before the words, the breath between two languages, the quiet after, seconds.</summary>
    public const double Chime = 1.9, Breath = 0.5, After = 4;
    /// <summary>A delay below this is only on the boards, minutes.</summary>
    public const int WorthSaying = 15;
    /// <summary>What has waited longer is no longer said, seconds; a final call always is.</summary>
    private const double Stale = 120;
    private const int Window = 5;

    private readonly Dictionary<string, (string Gate, DateTime Seen)> _gates = [];
    private readonly List<(DateTime At, Flight Flight)> _moved = [];
    private FlightPlanBook? _book;
    private DateTime _looked = DateTime.MinValue;
    private readonly List<Announcement> _said = [];

    /// <summary>The voice of an airport's speakers: calm, clear, a little bright.</summary>
    public static readonly BabbleVoice Voice = new("airport", 196, 1.14f, 15) { Breath = 0.06f, Lilt = 0.16f };

    /// <summary>How long a line is spoken, seconds.</summary>
    public static double Spoken(string line) => BabbleLine.Plan(line, Voice).Seconds + 0.2;

    /// <summary>The whole queue round a moment, in the order it is said. Cheap to ask again: worked out anew every few minutes.</summary>
    public IReadOnlyList<Announcement> Round(FlightPlanBook book, DateTime now, FlightClockMode mode)
    {
        if (book != _book) { _book = book; _looked = DateTime.MinValue; }
        Watch(book, now);
        var start = new DateTime(now.Ticks - now.Ticks % TimeSpan.FromMinutes(Window).Ticks, now.Kind);
        if (start == _looked) return _said;
        _looked = start;
        _said.Clear();
        // half an hour back: a queue forgets what it was as soon as it has once been empty
        var from = start.AddMinutes(-30);
        var to = start.AddMinutes(Window + 1);
        var calls = new List<(DateTime At, InfoCall Call, InfoArea Area, Flight F)>();
        foreach (var e in book.EventsBetween(from, to))
            switch (e.Kind)
            {
                case FlightEventKind.Boarding when site.Gate(e.Flight) != null: calls.Add((e.At, InfoCall.Boarding, InfoArea.Airside, e.Flight)); break;
                case FlightEventKind.FinalCall when site.Gate(e.Flight) != null: calls.Add((e.At, InfoCall.FinalCall, InfoArea.Airside, e.Flight)); break;
                case FlightEventKind.FirstBag when site.Belt(e.Flight) > 0: calls.Add((e.At, InfoCall.Belt, InfoArea.Reclaim, e.Flight)); break;
            }
        foreach (var f in book.Between(from.AddHours(-1), to.AddHours(4)))
        {
            if (f.Arrives || f.Cargo) continue;
            // (a delay is known some time before; a cancelled flight is said when its desks would open)
            var at = f.Cancelled ? f.Scheduled.AddMinutes(-90) : f.KnownFrom;
            if (at < from || at >= to || !f.Cancelled && f.Delay < WorthSaying) continue;
            foreach (var area in new[] { InfoArea.Landside, InfoArea.Airside })
                calls.Add((at, f.Cancelled ? InfoCall.Cancelled : mode == FlightClockMode.Game ? InfoCall.DelayMinutes : InfoCall.Delay, area, f));
        }
        foreach (var (at, f) in _moved)
            if (at >= from && at < to && site.Gate(f) != null) { calls.Add((at, InfoCall.GateChange, InfoArea.Airside, f)); calls.Add((at, InfoCall.GateChange, InfoArea.Landside, f)); }

        foreach (var area in calls.GroupBy(c => c.Area))
        {
            var free = from;
            foreach (var c in area.OrderBy(c => c.At).ThenBy(c => c.Call).ThenBy(c => c.F.Id, StringComparer.Ordinal))
            {
                var begin = c.At > free ? c.At : free;
                if ((begin - c.At).TotalSeconds > Stale && c.Call != InfoCall.FinalCall) continue;
                // in the second country's part (#3027) its language comes first, and the gate or the belt is said with the sector
                var sector = c.Call == InfoCall.Belt ? site.IsSectorBelt(site.Belt(c.F)) ? site.Second : null : site.GateSector(c.F);
                string Of(StreetLanguage l, string place) => sector == null || place.Length == 0 ? place : $"{place}, {InfoWords.Sector(sector.Country, l)}";
                var lines = InfoWords.Languages(languages, sector).Select(l => InfoWords.Call(c.Call, l, c.F.Airline.Name, c.F.Number, c.F.Other.City,
                    Of(l, c.Call == InfoCall.Belt ? site.Belt(c.F).ToString(CultureInfo.InvariantCulture) : site.Gate(c.F) ?? ""),
                    c.Call == InfoCall.DelayMinutes ? c.F.Delay.ToString(CultureInfo.InvariantCulture) : c.F.LocalScheduled.Add(c.F.Blocks - c.F.Scheduled).ToString("HH:mm", CultureInfo.InvariantCulture))).ToArray();
                double takes = Chime + lines.Sum(Spoken) + Breath * (lines.Length - 1);
                _said.Add(new Announcement($"{c.F.Id} {c.Call} {site.Gate(c.F)}", c.Call, c.Area, c.At, begin, takes, lines));
                free = begin.AddSeconds(takes + After);
            }
        }
        _said.Sort((a, b) => a.Start.CompareTo(b.Start));
        return _said;
    }

    /// <summary>What an area's speakers are saying at a moment, null for quiet.</summary>
    public Announcement? Saying(FlightPlanBook book, InfoArea area, DateTime now, FlightClockMode mode)
    {
        foreach (var a in Round(book, now, mode))
            if (a.Area == area && a.Start <= now && now < a.Start.AddSeconds(a.Seconds)) return a;
        return null;
    }

    /// <summary>Which line is spoken so long after the start, and how long already; -1 for the chime and the breaths.</summary>
    public static (int Line, double Since) At(Announcement a, double seconds)
    {
        double t = seconds - Chime;
        for (int i = 0; i < a.Lines.Length && t >= 0; i++)
        {
            double takes = Spoken(a.Lines[i]);
            if (t < takes) return (i, t);
            t -= takes + Breath;
        }
        return (-1, 0);
    }

    // a flight never changes by itself; a new live pack can bring it back with another gate
    private DateTime _watched = DateTime.MinValue;

    private void Watch(FlightPlanBook book, DateTime now)
    {
        if (now >= _watched && (now - _watched).TotalSeconds < 5) return;
        _watched = now;
        foreach (var f in book.Between(now.AddMinutes(-5), now.AddMinutes(90)))
        {
            if (f.Arrives || f.Cargo || site.Gate(f) is not { } gate || now < f.At(FlightEventKind.GateShown) || now >= f.At(FlightEventKind.GateClosed)) continue;
            if (_gates.TryGetValue(f.Id, out var was) && was.Gate != gate) { _moved.Add((now, f)); _looked = DateTime.MinValue; }
            _gates[f.Id] = (gate, now);
        }
        if (_gates.Count > 300) foreach (string old in _gates.Where(g => (now - g.Value.Seen).TotalHours > 1).Select(g => g.Key).ToList()) _gates.Remove(old);
        _moved.RemoveAll(m => (now - m.At).TotalHours > 1);
    }
}
