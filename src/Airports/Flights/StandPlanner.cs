using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>A stand as the schedule needs it. <see cref="Gates"/>: the gates whose bridge or door leads to it, for a remote one the door its bus leaves from (none: any).</summary>
public sealed record StandSpot(string Ref, StandSize Size, bool Contact, string Terminal, string[] Gates, bool Cargo = false)
{
    /// <summary>The second country whose sector it belongs to (#3027): for the flights inside that country; null for the airport's own.</summary>
    public string? Land { get; init; }
    /// <summary>It needs a bus and none gets there (#3082): beyond a runway.</summary>
    public bool Cut { get; init; }
}

/// <summary>
/// A gate. <see cref="Side"/> null: either side of the border. <see cref="Bus"/>: it serves remote stands. <see cref="Ref"/> is
/// its own at the airport; <see cref="Shown"/> is what its door says, where two share a number.
/// </summary>
public sealed record GateSpot(string Ref, string Terminal, BorderSide? Side, bool Bus, string? Shown = null)
{
    /// <summary>As a stand's (<see cref="StandSpot.Land"/>).</summary>
    public string? Land { get; init; }
}

/// <summary>What an airport has, as plain lists: <c>AirportSite</c> (#2580) fills it through an adapter, <see cref="FacilityRule"/> until then.</summary>
public sealed record AirportFacilities(StandSpot[] Stands, GateSpot[] Gates, int Desks, int Belts, int RunwayMetres);

/// <summary>An aircraft's stay on the ground, minutes on any one timeline. A side is null when that half of the turn is unknown.</summary>
public readonly record struct StandJob(string Key, double From, double To, StandSize Size, string Airline, bool Cargo, BorderSide? In, BorderSide? Out)
{
    /// <summary>The countries it comes from and goes to; null when not known.</summary>
    public string? Comes { get; init; }
    public string? Goes { get; init; }
}

/// <summary>Where a stay goes. Null stand: every fitting stand is taken, the aircraft waits.</summary>
public readonly record struct Placement(string? Stand, string? ArrivalGate, string? Gate, int Belt);

/// <summary>
/// Gives stays their stand, gate and belt, one after the other in the order they are asked. A stand holds one aircraft at a time
/// with <see cref="Buffer"/> minutes between two; what is placed never moves, so a later stay cannot change an earlier one.
/// With a period (the recorded week) the timeline is a circle: Sunday night's aircraft still stand there on Monday.
/// </summary>
public sealed class StandPlanner(AirportFacilities site, double? period = null)
{
    public const double Buffer = 10;
    private const double GateMinutes = 55, BeltFrom = 8, BeltTo = 45;

    private readonly List<(double From, double To)>[] _stands = Lists(site.Stands.Length), _gates = Lists(site.Gates.Length), _belts = Lists(site.Belts);
    private readonly Dictionary<string, int> _gateAt = Index(site.Gates.Select(g => g.Ref)), _standAt = Index(site.Stands.Select(s => s.Ref));

    /// <summary>Some of the airport's gates are for one side of the border alone.</summary>
    private readonly bool _sides = site.Gates.Any(g => g.Side == BorderSide.Controlled);

    private static List<(double, double)>[] Lists(int n) => Enumerable.Range(0, n).Select(_ => new List<(double, double)>()).ToArray();

    private static Dictionary<string, int> Index(IEnumerable<string> refs)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        int i = 0;
        foreach (string r in refs) d.TryAdd(r, i++);
        return d;
    }

    private bool Clash((double From, double To) a, double from, double to, double gap)
    {
        if (period is not { } p) return from < a.To + gap && a.From < to + gap;
        // the same stay a turn of the circle earlier or later
        for (int k = -1; k <= 1; k++) if (from < a.To + k * p + gap && a.From + k * p < to + gap) return true;
        return false;
    }

    private int Clashes(List<(double From, double To)> taken, double from, double to, double gap)
    {
        int n = 0;
        foreach (var t in taken) if (Clash(t, from, to, gap)) n++;
        return n;
    }

    /// <summary>Drops stays that ended before this minute: they cannot clash with what is still to come.</summary>
    public void Forget(double before)
    {
        foreach (var l in _stands.Concat(_gates).Concat(_belts)) l.RemoveAll(t => t.To + Buffer < before);
    }

    /// <param name="pin">Where the aircraft already stands: kept, whatever the rules would choose now.</param>
    public Placement Place(StandJob job, Placement? pin = null)
    {
        if (pin is { Stand: { } ps } && _standAt.TryGetValue(ps, out int at)) { _stands[at].Add((job.From, job.To)); return Gates(job, at, pin); }

        // a single stay longer than the circle would clash with itself
        bool whole = period is { } p && job.To - job.From + Buffer > p;
        int best = -1, bestCost = int.MaxValue;
        int home = FlightRules.Hash(job.Airline);
        for (int i = 0; i < site.Stands.Length && !whole; i++)
        {
            var s = site.Stands[i];
            if (s.Size < job.Size || Clashes(_stands[i], job.From, job.To, Buffer) > 0) continue;
            int cost = (s.Size - job.Size) * 40;
            if (job.Cargo) cost += s.Cargo ? 0 : s.Contact ? 2000 : 300;
            else
            {
                if (s.Cargo) cost += 4000;
                cost += Sector(s.Land, job);
                // one no bus gets to when all others are taken (#3082)
                if (!s.Contact) cost += s.Cut ? 900 : 600;
                else if ((job.Out ?? job.In) is { } side)
                {
                    int gate = GateFor(s, side);
                    if (gate < 0) cost += 1500;
                    // gates for its side alone before those for anybody, but no larger stand than it needs for that
                    else if (_sides && side == BorderSide.Controlled && site.Gates[gate].Side == null) cost += 35;
                }
            }
            // an airline's flights keep to one part of the field: from its own place in the list, onwards
            cost += (i - home % site.Stands.Length + site.Stands.Length) % site.Stands.Length * 100 / site.Stands.Length;
            if (cost < bestCost) (best, bestCost) = (i, cost);
        }
        if (best >= 0) _stands[best].Add((job.From, job.To));
        return Gates(job, best, pin);
    }

    /// <summary>What it costs to go to the wrong country's part: a flight inside the second country belongs in its sector, there by bus before another part's gate at the building; no other does.</summary>
    private int Sector(string? land, StandJob job)
    {
        if (!_lands) return 0;
        // (who leaves waits there, who lands only walks through)
        return Wrong(job.Goes) * 800 + Wrong(job.Comes) * 400;
        int Wrong(string? c) => c != null && land != (_sectors.Contains(c) ? c : null) ? 1 : 0;
    }

    private readonly HashSet<string> _sectors = [.. site.Stands.Select(s => s.Land).OfType<string>()];
    private readonly bool _lands = site.Stands.Any(s => s.Land != null);

    /// <summary>The stand's gate on this side of the border, or -1.</summary>
    private int GateFor(StandSpot s, BorderSide side)
    {
        foreach (string g in s.Gates)
            if (_gateAt.TryGetValue(g, out int i) && (site.Gates[i].Side is not { } only || only == side)) return i;
        return -1;
    }

    private Placement Gates(StandJob job, int stand, Placement? pin)
    {
        string? arrival = null, gate = pin?.Gate;
        if (stand >= 0 && !job.Cargo)
        {
            var s = site.Stands[stand];
            if (s.Contact || s.Gates.Length > 0)
            {
                string? any = s.Gates.Length > 0 ? s.Gates[0] : null;
                if (job.In is { } i) arrival = GateFor(s, i) is >= 0 and var a ? site.Gates[a].Ref : any;
                if (job.Out is { } o) gate ??= GateFor(s, o) is >= 0 and var d ? site.Gates[d].Ref : any;
            }
            if (job.Out is { } side && gate == null) gate = BusGate(job, s, side);
        }
        if (gate != null && _gateAt.TryGetValue(gate, out int used)) _gates[used].Add((job.To - GateMinutes, job.To));
        return new Placement(stand >= 0 ? site.Stands[stand].Ref : null, arrival, gate, job.In is null || job.Cargo ? 0 : Belt(job, pin?.Belt ?? 0));
    }

    /// <summary>A gate for a remote stand: the least used at that time, bus gates first, then the stand's own terminal.</summary>
    private string? BusGate(StandJob job, StandSpot s, BorderSide side)
    {
        int best = -1, bestCost = int.MaxValue;
        for (int i = 0; i < site.Gates.Length; i++)
        {
            var g = site.Gates[i];
            int cost = Clashes(_gates[i], job.To - GateMinutes, job.To, 0) * 1000 + (g.Bus ? 0 : 400) + (g.Terminal == s.Terminal ? 0 : 100) + (g.Side is { } only && only != side ? 5000 : 0)
                + (_lands && job.Goes is { } to && g.Land != (_sectors.Contains(to) ? to : null) ? 3000 : 0);
            if (cost < bestCost) (best, bestCost) = (i, cost);
        }
        return best >= 0 ? site.Gates[best].Ref : null;
    }

    /// <summary>Belts count from 1; 0 is none.</summary>
    private int Belt(StandJob job, int pinned)
    {
        if (site.Belts == 0) return 0;
        double from = job.From + BeltFrom, to = job.From + BeltTo;
        int best = pinned - 1;
        if (best < 0 || best >= site.Belts)
        {
            int turn = FlightRules.Hash(job.Key) % site.Belts, bestCost = int.MaxValue;
            for (int k = 0; k < site.Belts; k++)
            {
                int i = (turn + k) % site.Belts, cost = Clashes(_belts[i], from, to, 0);
                if (cost < bestCost) (best, bestCost) = (i, cost);
            }
        }
        _belts[best].Add((from, to));
        return best + 1;
    }
}

/// <summary>
/// Check-in desks by airline: each has its own row, sized by its busiest two hours, the largest first from desk 1; the small
/// ones share what is left at the end. The same all week, so a passenger and a sign find an airline where it always is.
/// </summary>
public sealed class DeskZones
{
    private readonly Dictionary<string, (int First, int Count)> _own = new(StringComparer.Ordinal);
    private readonly (int First, int Count) _shared;

    public DeskZones(FlightPack pack, int desks)
    {
        var need = new List<(string Airline, int Seats, int Want)>();
        foreach (var g in pack.Rows.Where(r => r.Direction == FlightDirection.Departure && !FlightRules.IsCargo(r.Callsign[..3]))
                     .GroupBy(r => FlightRules.Seller(r.Callsign[..3])))
        {
            int total = 0, peak = 0;
            for (int d = 0; d < pack.Days; d++)
            {
                var day = g.Where(r => r.Days[d] is not null).Select(r => (r.Scheduled, AircraftKind.Of(r.Type).Seats)).OrderBy(x => x.Scheduled).ToList();
                total += day.Sum(x => x.Seats);
                for (int i = 0; i < day.Count; i++) peak = Math.Max(peak, day.Where(x => x.Scheduled >= day[i].Scheduled && x.Scheduled < day[i].Scheduled + 120).Sum(x => x.Seats));
            }
            // six in ten passengers use a desk, and a desk serves about seventy in two hours
            if (total > 0) need.Add((g.Key, total, Math.Max(1, (int)Math.Ceiling(peak * 0.6 / 70))));
        }
        int next = 1, left = desks;
        var order = need.OrderByDescending(n => n.Seats).ThenBy(n => n.Airline, StringComparer.Ordinal).ToList();
        for (int i = 0; i < order.Count; i++)
        {
            int keep = i < order.Count - 1 ? Math.Max(1, desks / 10) : 0;   // for those who share
            int give = Math.Min(order[i].Want, left - keep);
            if (give < 1) break;
            _own[order[i].Airline] = (next, give);
            next += give;
            left -= give;
        }
        _shared = left > 0 ? (next, left) : desks > 0 ? (desks, 1) : (0, 0);
    }

    /// <summary>First desk (from 1) and how many; none at an airport without desks.</summary>
    public (int First, int Count) Of(string seller) => _own.TryGetValue(seller, out var z) ? z : _shared;
}

/// <summary>An airport's stands and gates when nobody has given any: just enough for its busiest moment, on both sides of the border.</summary>
public static class FacilityRule
{
    public static AirportFacilities For(FlightPack pack)
    {
        var flat = PackPlan.Stays(pack, cyclic: pack.Source != FlightSource.Live);
        var stands = new List<StandSpot>();
        var gates = new List<GateSpot>();
        int remote = 1;
        foreach (bool cargo in new[] { false, true })
            foreach (var bySize in flat.Where(s => s.Job.Cargo == cargo).GroupBy(s => s.Job.Size).OrderBy(g => g.Key))
                foreach (var bySide in bySize.GroupBy(s => s.Job.Out ?? s.Job.In ?? BorderSide.Open).OrderBy(g => g.Key))
                {
                    var l = bySide.ToList();
                    int peak = l.Max(a => l.Count(b => b.Job.From - StandPlanner.Buffer <= a.Job.From && a.Job.From < b.Job.To + StandPlanner.Buffer));
                    // two thirds with a gate at the building, a third out on the apron
                    int contact = cargo ? 0 : Math.Max(1, peak * 2 / 3);
                    for (int i = 0; i < peak + 1; i++)
                    {
                        bool near = i < contact;
                        string gate = (gates.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (near) gates.Add(new GateSpot(gate, "", bySide.Key, false));
                        stands.Add(new StandSpot(near ? gate : (cargo ? "C" : "R") + remote++.ToString(System.Globalization.CultureInfo.InvariantCulture), bySize.Key, near, "", near ? [gate] : [], cargo));
                    }
                }
        double daily = flat.Count / (double)pack.Days;
        return new AirportFacilities([.. stands], [.. gates], (int)Math.Ceiling(4 + daily * 0.45), Math.Max(1, (int)Math.Ceiling(daily / 28)), 3000);
    }
}
