using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>
/// Every airport's <see cref="FlightPlanBook"/>, made from what there is: a live pack, the recorded week in the game, or a
/// rule-made week. The books are made when asked for, and again when something under them changed.
/// </summary>
public sealed class FlightLibrary
{
    private const string Resource = "flights.";
    private readonly Dictionary<string, FlightPack> _week = new(StringComparer.Ordinal), _live = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lazy<AirportFacilities>> _sites = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyDictionary<string, Placement>> _pins = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Lazy<PackPlan>> _weekPlans = new(StringComparer.Ordinal), _livePlans = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FlightPlanBook> _books = new(StringComparer.Ordinal);
    private RouteCatalog? _catalog;

    public FlightLibrary(IEnumerable<FlightPack> recorded) { foreach (var p in recorded) _week[p.Airport.Icao] = p; }

    /// <summary>The recorded weeks embedded in an assembly.</summary>
    public static IEnumerable<FlightPack> Recorded(Assembly a)
    {
        foreach (string name in a.GetManifestResourceNames().Where(n => n.StartsWith(Resource, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var s = a.GetManifestResourceStream(name)!;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            if (FlightPack.Unzip(ms.ToArray()) is { } json && FlightPack.Parse(json) is { } p) yield return p;
        }
    }

    public IEnumerable<AirportInfo> Airports => _week.Values.Select(p => p.Airport).OrderBy(a => a.Icao, StringComparer.Ordinal);

    /// <summary>The airport of an IATA or ICAO code or a town, any case.</summary>
    public AirportInfo? FindAirport(string word) => Airports.FirstOrDefault(a => a.Iata.Equals(word, StringComparison.OrdinalIgnoreCase)
        || a.Icao.Equals(word, StringComparison.OrdinalIgnoreCase)) ?? Airports.FirstOrDefault(a => a.City.Equals(word, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// What an airport has. An airport without a recorded week gets a rule-made one. Every peer must be given the same:
    /// it comes from the region's own data.
    /// </summary>
    public void SetSite(AirportInfo airport, string zone, AirportFacilities site)
    {
        string icao = airport.Icao;
        _sites[icao] = new Lazy<AirportFacilities>(site);
        if (!_week.TryGetValue(icao, out var had) || had.Source == FlightSource.Rules)
            _week[icao] = RuleSchedule.Make(airport, zone, site, _catalog ??= new RouteCatalog(_week.Values.Where(p => p.Source == FlightSource.Recorded)));
        Forget(icao, week: true);
    }

    /// <summary>
    /// A live pack with where the parked aircraft are; false when it is of no use here. Null pins: they are worked out from what
    /// was planned before (the server does; it hands them to the others).
    /// </summary>
    public bool SetLive(FlightPack pack, DateTime now, IReadOnlyDictionary<string, Placement>? pins = null)
    {
        string icao = pack.Airport.Icao;
        if (pack.Source != FlightSource.Live || !_week.ContainsKey(icao)) return false;
        _pins[icao] = pins ?? (_live.ContainsKey(icao) ? LivePlan(icao)!.Value.Parked(now) : new Dictionary<string, Placement>());
        _live[icao] = pack;
        Forget(icao, week: false);
        return true;
    }

    public void ClearLive()
    {
        foreach (string icao in _live.Keys.ToList()) { _live.Remove(icao); _pins.Remove(icao); Forget(icao, week: false); }
    }

    public IEnumerable<(FlightPack Pack, IReadOnlyDictionary<string, Placement> Pins)> Live => _live.Values.Select(p => (p, _pins[p.Airport.Icao]));

    /// <summary>The clock changed: how the schedules become flights is worked out again, the plans stay.</summary>
    public void ClockChanged()
    {
        _books.Clear();
        Version++;
    }

    private void Forget(string icao, bool week)
    {
        if (week) _weekPlans.Remove(icao);
        _livePlans.Remove(icao);
        _books.Remove(icao);
        Version++;
    }

    // a week's plan is a tenth of a second for a large airport: worked out once, by whoever reads it first, on their thread (#2645)

    private Lazy<AirportFacilities> SiteOf(string icao)
    {
        if (_sites.TryGetValue(icao, out var s)) return s;
        var week = _week[icao];
        return _sites[icao] = new Lazy<AirportFacilities>(() => FacilityRule.For(week));
    }

    private Lazy<PackPlan> WeekPlan(string icao)
    {
        if (_weekPlans.TryGetValue(icao, out var p)) return p;
        var (week, site) = (_week[icao], SiteOf(icao));
        return _weekPlans[icao] = new Lazy<PackPlan>(() => new PackPlan(week, site.Value));
    }

    private Lazy<PackPlan>? LivePlan(string icao)
    {
        if (!_live.TryGetValue(icao, out var live)) return null;
        if (_livePlans.TryGetValue(icao, out var p)) return p;
        var (week, site, pins) = (_week[icao], SiteOf(icao), _pins[icao]);
        return _livePlans[icao] = new Lazy<PackPlan>(() => new PackPlan(live, site.Value, week, pins));
    }

    /// <summary>The airport's book under this clock; null when it has no schedule (<see cref="SetSite"/> gives it one).</summary>
    public FlightPlanBook? Book(string icao, FlightClock clock)
    {
        if (_books.TryGetValue(icao, out var b)) return b;
        return Maker(icao, clock) is { } make ? _books[icao] = make() : null;
    }

    /// <summary>
    /// Makes books like <see cref="Book"/>'s, for another thread: a book caches as it is read and is one thread's own, what it is made
    /// from never changes. Another one is due when <see cref="Version"/> changes.
    /// </summary>
    public Func<FlightPlanBook>? Maker(string icao, FlightClock clock)
    {
        if (!_week.TryGetValue(icao, out var week)) return null;
        var plan = WeekPlan(icao);
        var live = LivePlan(icao);
        var site = SiteOf(icao);
        return () => new FlightPlanBook(week.Airport, site.Value, clock.Mode == FlightClockMode.Game && clock.Sky.Count > 0
            ? new GameTimeline(plan.Value, clock.Sky, clock.SkyToLocal(plan.Value.Zone)) : new RealTimeline(plan.Value, live?.Value));
    }

    /// <summary>Raised whenever a book made before may answer otherwise.</summary>
    public int Version { get; private set; }

    /// <summary>The same, written for the wire: <c>key|stand|arrival gate|gate|belt</c>.</summary>
    public static string[] WritePins(IReadOnlyDictionary<string, Placement> pins) =>
        [.. pins.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => FormattableString.Invariant($"{p.Key}|{p.Value.Stand}|{p.Value.ArrivalGate}|{p.Value.Gate}|{p.Value.Belt}"))];

    public static Dictionary<string, Placement> ReadPins(IEnumerable<string> lines)
    {
        var d = new Dictionary<string, Placement>(StringComparer.Ordinal);
        static string? Some(string s) => s.Length > 0 ? s : null;
        foreach (string l in lines)
            if (l.Split('|') is { Length: 5 } c && int.TryParse(c[4], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int belt))
                d[c[0]] = new Placement(Some(c[1]), Some(c[2]), Some(c[3]), belt);
        return d;
    }
}
