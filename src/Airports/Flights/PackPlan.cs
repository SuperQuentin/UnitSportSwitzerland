using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>A row on a day of the pack; -1: none.</summary>
public readonly record struct Leg(int Row, int Day)
{
    public static readonly Leg None = new(-1, 0);
    public bool Is => Row >= 0;
}

/// <summary>An aircraft's stay with the flights that bring it and take it away.</summary>
public readonly record struct Stay(Leg In, Leg Out, StandJob Job);

/// <summary>
/// A pack with every flight's stand, gate and belt chosen, once, for all its days. A recorded or rule-made week repeats, so it is
/// planned as a circle; live days are planned as they are, with the aircraft already parked (<c>pins</c>) left where they stand.
/// </summary>
public sealed class PackPlan
{
    public FlightPack Pack { get; }
    public AirportFacilities Site { get; }
    public CivilZone Zone { get; }
    public IReadOnlyList<Stay> AllStays { get; }
    public bool Cyclic { get; }
    private readonly DeskZones _desks;
    private readonly Placement[] _placed;
    private readonly Leg[] _turn;
    private readonly Dictionary<string, AirlineInfo> _airlines;
    private readonly Dictionary<string, AirportInfo> _airports;
    /// <summary>What the gates' doors say, where that is not their own name.</summary>
    private readonly Dictionary<string, string> _shown;

    /// <param name="desks">The pack the airline's rows are sized by: the recorded week, so that a live update never moves a desk.</param>
    /// <param name="pins">By <see cref="PinKey"/>.</param>
    public PackPlan(FlightPack pack, AirportFacilities site, FlightPack? desks = null, IReadOnlyDictionary<string, Placement>? pins = null)
    {
        Pack = pack;
        Site = site;
        Zone = FlightZones.Find(pack.Zone) ?? CivilZone.Zurich;
        Cyclic = pack.Source != FlightSource.Live;
        _desks = new DeskZones(desks ?? pack, site.Desks);
        _airlines = pack.Airlines.GroupBy(a => a.Icao).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _airports = pack.Airports.GroupBy(a => a.Icao).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _shown = site.Gates.Where(g => g.Shown != null && g.Shown != g.Ref).GroupBy(g => g.Ref, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Shown!, StringComparer.Ordinal);
        AllStays = Stays(pack, Cyclic);
        _placed = new Placement[pack.Rows.Count * pack.Days];
        _turn = Enumerable.Repeat(Leg.None, _placed.Length).ToArray();
        // the parked first, then those over the circle's seam, then as they come
        const double seam = 180;   // Monday 03:00: the quietest there is
        var planner = new StandPlanner(site, Cyclic ? pack.Days * 1440.0 : null);
        Placement? Pin(Stay s) => pins != null && pins.TryGetValue(PinKey(pack, s), out var p) ? p : null;
        bool Over(StandJob j) => Cyclic && (j.From < seam || j.To > pack.Days * 1440 + seam);
        foreach (var s in AllStays.OrderBy(s => Pin(s) is null ? 1 : 0).ThenBy(s => Over(s.Job) ? 0 : 1).ThenBy(s => s.Job.From).ThenBy(s => s.Job.Key, StringComparer.Ordinal))
        {
            var at = planner.Place(s.Job, Pin(s));
            if (s.In.Is) { _placed[Slot(s.In)] = at with { Gate = at.ArrivalGate }; _turn[Slot(s.In)] = s.Out; }
            if (s.Out.Is) { _placed[Slot(s.Out)] = at with { Belt = 0 }; _turn[Slot(s.Out)] = s.In; }
        }
    }

    private int Slot(Leg l) => l.Row * Pack.Days + l.Day;
    public Placement PlacedAt(Leg l) => _placed[Slot(l)];
    public Leg TurnOf(Leg l) => _turn[Slot(l)];

    /// <summary>Names a stay across versions of a live pack: the flight that brought the aircraft and its day.</summary>
    public static string PinKey(FlightPack pack, Stay s)
    {
        var l = s.In.Is ? s.In : s.Out;
        return $"{(s.In.Is ? 'A' : 'D')}{pack.Rows[l.Row].Callsign}.{pack.FirstDay.AddDays(l.Day):yyyyMMdd}";
    }

    /// <summary>The aircraft on the ground now: what the next version must not move.</summary>
    public Dictionary<string, Placement> Parked(DateTime now)
    {
        var d = new Dictionary<string, Placement>(StringComparer.Ordinal);
        if (Cyclic) return d;
        double at = (Zone.ToLocal(now) - Pack.FirstDay.ToDateTime(TimeOnly.MinValue)).TotalMinutes;
        foreach (var s in AllStays)
        {
            // an arrival with its taxi still to come has been told its stand
            if (s.Job.From - Pack.TaxiIn > at || s.Job.To < at) continue;
            var on = PlacedAt(s.In.Is ? s.In : s.Out);
            if (on.Stand != null) d[PinKey(Pack, s)] = s.In.Is && s.Out.Is ? on with { Gate = PlacedAt(s.Out).Gate } : on;
        }
        return d;
    }

    /// <summary>Every flown leg of the pack once, paired as its turns say; minutes from its first midnight, local, delays included.</summary>
    public static List<Stay> Stays(FlightPack pack, bool cyclic)
    {
        var rows = pack.Rows;
        int days = pack.Days;
        var used = new HashSet<(int, int)>();
        var stays = new List<Stay>();
        bool Flies(int row, int day) => rows[row].Days[day] is { Cancelled: false };
        double At(int row, int day) => day * 1440 + rows[row].Scheduled + (rows[row].Days[day]!.Value.Delay ?? 0);
        string TypeOf(int row, int day) => rows[row].Days[day]!.Value.Type ?? rows[row].Type;
        var countries = pack.Airports.GroupBy(a => a.Icao).ToDictionary(g => g.Key, g => g.First().Country, StringComparer.Ordinal);
        string Land(int row) => countries.GetValueOrDefault(rows[row].Other, pack.Airport.Country);
        BorderSide Side(int row) => FlightRules.Border(pack.Airport.Country, Land(row));
        string Key(int row, int day) => $"{rows[row].Callsign}.{day}";
        StandJob Job(int row, int day, double from, double to, BorderSide? In, BorderSide? Out)
        {
            string airline = rows[row].Callsign[..3];
            return new StandJob(Key(row, day), from, to, AircraftKind.Of(TypeOf(row, day)).Size, FlightRules.Seller(airline), FlightRules.IsCargo(airline), In, Out);
        }
        foreach (var l in pack.Links)
            for (int d = 0; d < days; d++)
            {
                if ((l.Days >> d & 1) == 0) continue;
                int o = d + l.Offset, wrap = 0;
                if (o >= days) { if (!cyclic) continue; wrap = o / days; o %= days; }
                if (!Flies(l.Arrival, d) || !Flies(l.Departure, o) || used.Contains((l.Arrival, d)) || used.Contains((l.Departure, o))) continue;
                double from = At(l.Arrival, d), to = At(l.Departure, o) + wrap * days * 1440;
                if (to < from + 10 || to > from + 2160) continue;   // no aircraft turns in ten minutes; a day and a half is a parked one
                used.Add((l.Arrival, d));
                used.Add((l.Departure, o));
                stays.Add(new Stay(new Leg(l.Arrival, d), new Leg(l.Departure, o), Job(l.Arrival, d, from, to, Side(l.Arrival), Side(l.Departure)) with { Comes = Land(l.Arrival), Goes = Land(l.Departure) }));
            }
        for (int r = 0; r < rows.Count; r++)
            for (int d = 0; d < days; d++)
            {
                if (!Flies(r, d) || used.Contains((r, d))) continue;
                double at = At(r, d), alone = AircraftKind.Of(TypeOf(r, d)).Turnaround + 10;
                stays.Add(rows[r].Direction == FlightDirection.Arrival
                    ? new Stay(new Leg(r, d), Leg.None, Job(r, d, at, at + alone, Side(r), null) with { Comes = Land(r) })
                    : new Stay(Leg.None, new Leg(r, d), Job(r, d, at - alone, at, null, Side(r)) with { Goes = Land(r) }));
            }
        return stays;
    }

    /// <summary>An airline and the digits of a flight's number, as a board writes them.</summary>
    private (AirlineInfo Airline, string Digits, bool Inferred) Named(string callsign)
    {
        string flown = callsign[..3], seller = FlightRules.Seller(flown);
        var airline = _airlines.GetValueOrDefault(seller) ?? _airlines.GetValueOrDefault(flown) ?? new AirlineInfo(seller, "", seller);
        var (digits, inferred) = FlightRules.Number(callsign);
        return (airline, digits, inferred);
    }

    private static string Written(AirlineInfo airline, string digits) => $"{(airline.Iata.Length > 0 ? airline.Iata : airline.Icao)} {digits}";

    private string[]? _longest;
    /// <summary>The longest number each airline has among the pack's passenger flights, its digits as zeros: what a board has to have room for (#3403).</summary>
    public IReadOnlyList<string> LongestNumbers => _longest ??= [.. Pack.Rows.Where(r => !FlightRules.IsCargo(r.Callsign[..3])).Select(r => Named(r.Callsign))
        .GroupBy(n => Written(n.Airline, ""), StringComparer.Ordinal).Select(g => g.Key + new string('0', g.Max(n => n.Digits.Length))).Order(StringComparer.Ordinal)];

    /// <summary>The leg as a flight, with its times put on a timeline by the caller.</summary>
    public Flight Make(Leg l, string id, string? turnId, DateTime scheduled, DateTime blocks, Placement at)
    {
        var row = Pack.Rows[l.Row];
        var day = row.Days[l.Day]!.Value;
        bool arrives = row.Direction == FlightDirection.Arrival;
        string flown = row.Callsign[..3], seller = FlightRules.Seller(flown);
        var (airline, digits, inferred) = Named(row.Callsign);
        var other = _airports.GetValueOrDefault(row.Other) ?? new AirportInfo(row.Other, "", row.Other, row.Other, Pack.Airport.Country, 0, 0);
        bool cargo = FlightRules.IsCargo(flown);
        var desks = arrives || cargo ? (First: 0, Count: 0) : _desks.Of(seller);
        return new Flight
        {
            Id = id, Direction = row.Direction, Callsign = row.Callsign, Airline = airline,
            Number = Written(airline, digits), NumberInferred = inferred,
            Other = other, Aircraft = AircraftKind.Of(day.Type ?? row.Type), Cargo = cargo, Border = FlightRules.Border(Pack.Airport.Country, other.Country),
            Source = Pack.Source, Scheduled = scheduled, LocalScheduled = new TimeOnly(row.Scheduled / 60, row.Scheduled % 60), Blocks = blocks,
            Taxi = arrives ? Pack.TaxiIn : Pack.TaxiOut, Cancelled = day.Cancelled,
            Stand = day.Cancelled ? null : at.Stand, Gate = day.Cancelled || at.Gate == null ? null : _shown.GetValueOrDefault(at.Gate, at.Gate), FirstDesk = desks.First, Desks = desks.Count, Belt = at.Belt, Turn = turnId,
        };
    }
}
