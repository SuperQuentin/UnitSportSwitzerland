using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// An aircraft on its way here with somebody aboard (#2935). <paramref name="Reach"/>: when it can be at the beginning of an approach at
/// the soonest, given that place, the speed there and its rate of climb. <paramref name="From"/>: before this it is too early to decide.
/// <paramref name="NotBefore"/>: at the beginning of its approach no sooner, whatever it was given.
/// </summary>
public sealed record Expected(int Id, AircraftKind Kind, Flight Flight, Func<RailPose, double, double, DateTime> Reach, DateTime From, DateTime NotBefore = default)
{
    /// <summary>The aircraft's body in the world: it keeps it.</summary>
    public string Body { get; init; } = "";
}

/// <summary>What one that is expected was given: its number here, and where it is to be, when and how fast, for the airport to have it from there on.</summary>
public readonly record struct Slot(int Id, int Number, DateTime At, RailPose Pose, double Speed, double Climb, string Stand, string Runway);

/// <summary>
/// The aircraft that come from elsewhere with players aboard (#2935): not put on the approach out of nothing, but fetched there. Each is
/// given a landing between the others and a stand while it is still far, and is an arrival like any other from the beginning of its approach on.
/// The plan's own aircraft of that flight never comes.
/// </summary>
public sealed partial class AirportTraffic
{
    private sealed class Awaiting
    {
        public required Expected Its;
        public TrafficAircraft? Has;
    }

    /// <summary>More than the way itself takes: a way round a mountain is longer, s.</summary>
    private const double Spare = 75;
    /// <summary>It waits this long for the landing its timetable says, min; without a stand of its size for this long it takes any it fits.</summary>
    private const double Early = 12;

    private readonly List<Awaiting> _awaited = [];
    private readonly List<Slot> _slots = [];
    private DateTime _awaitLook;

    private bool Awaited(Flight f) => _awaited.Exists(e => e.Its.Flight.Id == f.Id);

    /// <summary>All that are on their way here now; one that is no longer among them has gone elsewhere.</summary>
    public void Expect(IReadOnlyList<Expected> coming)
    {
        for (int i = _awaited.Count - 1; i >= 0; i--)
        {
            var a = _awaited[i];
            if (coming.FirstOrDefault(e => e.Id == a.Its.Id) is { } still)
            {
                a.Its = still;
                if (a.Has is { } has && has.Coming(Now) && has.Enters < still.NotBefore) { GiveUp(has); a.Has = null; _awaitLook = default; }
                continue;
            }
            if (a.Has is { } gone && gone.Coming(Now)) GiveUp(gone);
            _awaited.RemoveAt(i);
        }
        foreach (var e in coming)
        {
            if (_awaited.Exists(a => a.Its.Id == e.Id)) continue;
            _awaited.Add(new Awaiting { Its = e });
            _due.RemoveAll(f => f.Id == e.Flight.Id);
        }
    }

    private void GiveUp(TrafficAircraft a)
    {
        Forget(a);
        foreach (var u in _use) u.RemoveAll(x => x.Who == a);
    }

    /// <summary>What was given since the last call.</summary>
    public List<Slot> Slots()
    {
        var l = new List<Slot>(_slots);
        _slots.Clear();
        return l;
    }

    private void Await()
    {
        foreach (var e in _awaited)
            if (e.Has is { } a && !a.Coming(Now) && a.Enters > Now.AddSeconds(-Tick)) Say(TrafficEventKind.Inbound, a, a.End!.Designator);
        if (Now < _awaitLook) return;
        _awaitLook = Now.AddSeconds(5);
        foreach (var e in _awaited)
            if (e.Has == null && Now >= e.Its.From) Give(e);
    }

    private void Give(Awaiting e)
    {
        var (f, kind) = (e.Its.Flight, e.Its.Kind);
        var frame = AirFrame.For(kind);
        var own = f.Stand is { } id && _stands.TryGetValue(id, out var its) && Usable?.Contains(id) != false ? its : null;
        foreach (var stand in new[] { own, Another(kind, own) })
        {
            if (stand == null) continue;
            var (ways, use) = Ways(frame, stand);
            if (ways.Count == 0) continue;
            var rail = ways[0];
            double fly = rail.TimeBetween(0, rail.Threshold), v = rail.SpeedAt(0).V;
            var start = rail.At(0);
            double climb = (rail.At(10).H - start.H) / 10 * v;
            var enters = e.Its.Reach(start, v, climb).AddSeconds(Spare);
            if (enters < e.Its.NotBefore) enters = e.Its.NotBefore;
            // as the timetable has it, when that is not much later
            var down = Down(f, rail).AddSeconds(-fly);
            if (down > enters && down < enters.AddMinutes(Early)) enters = down;
            for (int tries = 0; tries < 60; tries++, enters = enters.AddSeconds(20))
            {
                // on a whole sample of the clock
                enters = new DateTime((enters.Ticks + TimeSpan.TicksPerSecond / 2 - 1) / (TimeSpan.TicksPerSecond / 2) * (TimeSpan.TicksPerSecond / 2), DateTimeKind.Utc);
                var at = enters.AddSeconds(fly);
                if (!Room(at, rail) || AtWork(use.Runway, at, rail)) continue;
                if (Kept(stand, at)) break;
                var a = new TrafficAircraft
                {
                    Number = Next(), Kind = kind, Frame = frame, Arrival = f, Stand = stand, Phase = TrafficPhase.Approach, Rail = rail, Enters = enters,
                    Runway = use.Runway, End = use.End, ThresholdAt = at, V = v, Body = e.Its.Body,
                };
                _all.Add(a);
                _seen.Add(f.Id);
                e.Has = a;
                _slots.Add(new Slot(e.Its.Id, a.Number, enters, start, v, climb, stand.Id, use.End.Designator));
                return;
            }
        }
    }
}
