using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// What happens when a player, a bot or a vehicle stays on a taxiway (#2916). The aircraft holds. After <see cref="Closes"/> the place is
/// closed: those on their way take other taxiways, and nobody starts out over it. After <see cref="GoesOn"/> the one held goes past where
/// there is room; where there is none it is taken out of the order, so that it holds up nobody who has another way, and goes on once it
/// is free again. When nobody looks it is not left standing: the plan has its flight again, on the stand or gone.
/// </summary>
public sealed partial class AirportTraffic
{
    /// <summary>How long something stands in the way before the place is closed, and before the aircraft held goes on by itself, s.</summary>
    public const double Closes = 60, GoesOn = 150;
    /// <summary>Who has moved less than this since the last look still stands at the same place, m; a place is open again after this long without anybody, s.</summary>
    private const double Same = 8, Opens = 10;

    /// <summary>Where something stands in the way.</summary>
    private sealed class Place
    {
        public Obstacle What;
        public DateTime Since, Seen;
        public bool Told;
        /// <summary>The widest aircraft that went past there, m.</summary>
        public double Passed;
    }

    private readonly List<Place> _places = [];
    /// <summary>What the planner was last told, to tell it again only when that changes.</summary>
    private readonly List<Obstacle> _closedNow = [];
    private readonly List<TrafficAircraft> _aside = [], _hullsNow = [];
    private DateTime _heldLook;

    private double For(Place p) => (Now - p.Since).TotalSeconds;

    /// <summary>Every second: what stands in the way, for how long, and what is done about it.</summary>
    private void Held()
    {
        if (_places.Count + _aside.Count == 0 && !_movers.Any(a => a.Obstructed)) { if (Planner.Shut) Tell(); return; }
        foreach (var p in _places)
        {
            Obstacle? now = null;
            double near = Same + p.What.Radius;
            foreach (var o in _obstacles)
                if (o.Height < 12 && Far(o, p.What) is var d && d < near) (now, near) = (o, d);
            if (now is { } it) (p.What, p.Seen) = (it, Now);
        }
        foreach (var a in _movers)
        {
            if (!a.Obstructed) continue;
            foreach (var o in Hitting(a))
            {
                var p = _places.FirstOrDefault(x => Far(x.What, o) < 1) ?? _places.FirstOrDefault(x => Far(x.What, o) < 25 && x.Seen < Now);
                if (p == null) _places.Add(p = new Place { Since = a.HeldSince });
                (p.What, p.Seen) = (o, Now);
            }
        }
        for (int i = _places.Count - 1; i >= 0; i--)
        {
            var p = _places[i];
            if ((Now - p.Seen).TotalSeconds > Opens)
            {
                if (p.Told) SayAt(TrafficEventKind.WayFree, p.What);
                _places.RemoveAt(i);
            }
            else if (!p.Told && For(p) > Closes) { p.Told = true; SayAt(TrafficEventKind.WayClosed, p.What); }
        }
        Tell();
        foreach (var a in _aside.ToList()) Aside(a);
        Tell();
        bool looked = false;
        foreach (var a in _movers.ToList())
        {
            if (!_movers.Contains(a)) continue;
            // round the closed place by other taxiways
            // (one of them a second: at a large airport each takes a while to reckon)
            if (!looked && Planner.Shut && Now >= a.Retry && Turns(a) && Planner.Closed(a.Rail!, a.S))
            {
                looked = true;
                a.Retry = Now.AddSeconds(10);
                if (Detour(a, a.Stand) || Elsewhere(a)) continue;
            }
            if (a.Obstructed && a.V < 0.05) GoOn(a);
        }
    }

    /// <summary>Held for long, or waiting for one that is: no reckoning when it will be out of the way.</summary>
    private bool Stuck(TrafficAircraft? a)
    {
        for (int i = 0; i < 12 && a != null; i++, a = a.WaitsFor)
            if (a.Obstructed && a.V < 0.05 && (Now - a.HeldSince).TotalSeconds > Closes) return true;
        return false;
    }

    private static double Far(in Obstacle a, in Obstacle b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void SayAt(TrafficEventKind kind, in Obstacle at)
    {
        if (!Quiet) _events.Add(new TrafficEvent(Now, kind, 0, X: at.X, Y: at.Y));
    }

    /// <summary>Tells the planner what is closed, when that has changed.</summary>
    private void Tell()
    {
        var closed = _places.Where(p => p.Told).Select(p => p.What).ToList();
        if (closed.Count == _closedNow.Count && _aside.SequenceEqual(_hullsNow) && closed.Zip(_closedNow).All(x => Far(x.First, x.Second) < 2)) return;
        _closedNow.Clear();
        _closedNow.AddRange(closed);
        _hullsNow.Clear();
        _hullsNow.AddRange(_aside);
        Planner.Close(closed, [.. _aside.Select(a => a.Outline(1))]);
    }

    /// <summary>What it stops for.</summary>
    private List<Obstacle> Hitting(TrafficAircraft a)
    {
        var l = new List<Obstacle>();
        var rail = a.Rail!;
        double to = Math.Min(a.S + 110, rail.Length);
        for (double s = a.S; ; s = Math.Min(to, s + 6))
        {
            var p = rail.At(s);
            var f = new Footprint(a.Frame, p.X, p.Y, p.Heading, 1);
            foreach (var o in _obstacles)
                if (o.Height < 12 && f.Touches(o.X, o.Y, o.Radius, o.Tall) && !l.Contains(o)) l.Add(o);
            if (s >= to) return l;
        }
    }

    /// <summary>Whether its way can be changed where it is: taxiing, and not on the line of, or cleared over, a runway.</summary>
    private static bool Turns(TrafficAircraft a) =>
        a.Phase is TrafficPhase.TaxiIn or TrafficPhase.TaxiOut or TrafficPhase.Starting
        && (a.NextStop == 0 || a.Rail!.Stops[a.NextStop - 1] is var had && a.S > had.S && (had.Kind != StopKind.Cross || a.S > had.Clear));

    /// <summary>Where a new way may begin: where it can have stopped, or be as fast as it is.</summary>
    private static double From(TrafficAircraft a) => a.S + 0.5 + a.V * a.V;

    private static int Behind(TrafficAircraft a) => Math.Max(a.NextStop, a.Leaving ? 1 : 0);

    private bool Detour(TrafficAircraft a, SiteStand stand)
    {
        if (Planner.Detour(a.Rail!, From(a), Behind(a), a.Runway, a.End!, stand, a.Leaving) is not { } rail || !Takes(a, rail)) return false;
        a.Stand = stand;
        Say(TrafficEventKind.Rerouted, a, a.Leaving ? a.End!.Designator : "", a.Leaving ? "" : stand.Id, string.Join(' ', rail.Via));
        return true;
    }

    /// <summary>An arrival with no way left to its stand goes to one of the nearest others it can still reach.</summary>
    private bool Elsewhere(TrafficAircraft a)
    {
        if (a.Leaving) return false;
        foreach (var (s, _) in Others(a.Kind, a.Stand).OrderBy(o => o.Cost).Take(5))
        {
            if (!Detour(a, s)) continue;
            Say(TrafficEventKind.StandChanged, a, stand: s.Id);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Gives one another rail (the same up to where it is) and the place in the order that goes with it: after all whose way does not
    /// lead over where it stands, before all that stand clear of where it goes. False when there is no such place, and nothing changes.
    /// </summary>
    private bool Takes(TrafficAircraft a, Rail rail)
    {
        int had = _movers.IndexOf(a), at = 0, least = 0, most = int.MaxValue;
        foreach (var o in _movers)
        {
            if (o == a) continue;
            // it stands clear of all the other has still to roll over: the other may go before it
            int first = Compare(rail, o.Rail!)[o.Rail!.OutlineAt(o.S)];
            bool before = first == ushort.MaxValue || rail.GroundFrom + (first - 1) * Rail.Step >= a.S + a.V * a.V - 0.1;
            // the other can still stop short of where this one goes
            first = Compare(o.Rail!, rail)[rail.OutlineAt(a.S)];
            bool after = first == ushort.MaxValue || !_use.Any(u => u.Any(x => x.Who == o)) && o.Rail!.GroundFrom + (first - 2) * Rail.Step >= o.S + o.V * o.V + 5;
            if (!before && !after) return false;
            if (!after) least = at + 1;
            if (!before) most = Math.Min(most, at);
            at++;
        }
        if (least > Math.Min(most, at)) return false;
        LeaveOrder(a);
        _movers.Insert(Math.Clamp(had < 0 ? at : had, least, Math.Min(most, at)), a);
        a.Rail = rail;
        a.LetPast.Clear();
        (a.WaitsFor, a.Blocked) = (null, 0);
        return true;
    }

    /// <summary>One that has stood before the same thing long enough: past it, or out of the others' way.</summary>
    private void GoOn(TrafficAircraft a)
    {
        var what = Hitting(a);
        var there = _places.Where(p => what.Contains(p.What)).ToList();
        bool hull = _aside.Count > 0 && Behind(a, a.V * a.V + 30);
        if (hull ? (Now - a.HeldSince).TotalSeconds < Closes / 2 : there.Count == 0 || there.Max(For) < GoesOn || (Now - a.HeldSince).TotalSeconds < 5) return;
        if (!hull && Turns(a) && a.Phase != TrafficPhase.Starting)
        {
            var near = _obstacles.Where(o => Math.Abs(o.X - a.Pose.X) + Math.Abs(o.Y - a.Pose.Y) < 500).ToList();
            var others = _all.Where(o => o != a && (o.Rail == null || o.Aside)).Select(o => o.Outline()).ToList();
            if (Planner.Past(a.Rail!, From(a), Behind(a), a.Runway, a.End!, a.Stand, a.Leaving, near, f => others.Any(o => f.Touches(o)) || Posts.Any(o => f.Touches(o.X, o.Y, o.Radius, o.Tall))) is { } rail)
            {
                if (Takes(a, rail))
                {
                    foreach (var p in there) p.Passed = Math.Max(p.Passed, a.Frame.Span);
                    Say(TrafficEventKind.GoesPast, a);
                    return;
                }
                // room, but somebody stands where it would go: a while longer
                if (there.Max(For) < GoesOn * 1.5) return;
            }
        }
        LeaveOrder(a);
        a.Aside = true;
        (a.V, a.WaitsFor, a.Blocked, a.Retry) = (0, null, 0, Now);
        _aside.Add(a);
        Say(TrafficEventKind.StandsAside, a);
        Aside(a);
    }

    private bool Behind(TrafficAircraft a, double ahead)
    {
        double to = Math.Min(a.S + ahead, a.Rail!.Length);
        for (double s = a.S; ; s = Math.Min(to, s + 6))
        {
            var p = a.Rail.At(s);
            if (Hulls(a, new Footprint(a.Frame, p.X, p.Y, p.Heading, 1))) return true;
            if (s >= to) return false;
        }
    }

    /// <summary>Whether it would touch an aircraft that stands aside.</summary>
    private bool Hulls(TrafficAircraft but, in Footprint f)
    {
        foreach (var o in _aside) if (o != but && f.Touches(o.Outline(1))) return true;
        return false;
    }

    /// <summary>One out of the order: gone when nobody looks, on its way again when nothing is before it any more.</summary>
    private void Aside(TrafficAircraft a)
    {
        var p = a.Pose;
        if (Watched?.Invoke(p.X, p.Y) != true) { TakeOver(a); return; }
        if (Now < a.Retry) return;
        bool held = InTheWay(a, a.Rail!, 30);
        a.Retry = Now.AddSeconds(held ? Turns(a) ? 12 : 3 : 2);
        if (held && !Turns(a)) return;
        _aside.Remove(a);
        Tell();
        a.Aside = false;
        // its stand may have been given to another meanwhile
        bool own = a.Leaving || Free(a.Stand, a);
        if (own && (held ? Detour(a, a.Stand) : Takes(a, a.Rail!)) || (held || !own) && Turns(a) && Elsewhere(a)) return;
        a.Aside = true;
        _aside.Add(a);
    }

    /// <summary>The plan has the flight again: an arrival stands on its stand, a departure has left.</summary>
    private void TakeOver(TrafficAircraft a)
    {
        _aside.Remove(a);
        foreach (var u in _use) u.RemoveAll(x => x.Who == a);
        Say(TrafficEventKind.TakenOver, a);
        Forget(a);
        if (a.Leaving || a.Arrival is not { } f) return;
        var stand = Free(a.Stand, null) ? a.Stand : Another(a.Kind, a.Stand);
        if (stand == null || Watched?.Invoke(stand.At.X, stand.At.Y) == true) return;   // its next flight finds an aircraft by itself (Look)
        var next = f.Turn is { } t && !_all.Any(o => o.Departure?.Id == t) ? Flights.Find(t, Now) : null;
        var b = Park(f, null, stand);
        b.Since = Now;
        Say(TrafficEventKind.OnBlocks, b, stand: stand.Id);
        if (next is not { Cancelled: false }) return;
        b.Departure = next;
        _seen.Add(next.Id);
        b.ReadyAt = b.Earliest = Now.AddMinutes(Math.Min(15, b.Kind.Turnaround * 0.5));
    }

    /// <summary>Whether a way leads over what is closed, and nobody has been able to go past there.</summary>
    private bool ShutOff(AirFrame frame, Rail way) => Planner.Shut && !Passable(frame) && Planner.Closed(way, way.GroundFrom);

    /// <summary>Whether every way to a stand does.</summary>
    private bool ShutOff(AirFrame frame, int runway, RunwayEnd end, SiteStand stand) =>
        Planner.Shut && !Passable(frame) && Planner.Arrivals(frame, runway, end, stand) is { Count: > 0 } ways && Planner.Closed(ways[0], ways[0].GroundFrom);

    /// <summary>Another stand with an open way to it, of the nearest few.</summary>
    private SiteStand? Reached(AircraftKind kind, int runway, RunwayEnd end, SiteStand own)
    {
        var frame = AirFrame.For(kind);
        foreach (var (s, _) in Others(kind, own).OrderBy(o => o.Cost).Take(5))
            if (Planner.Arrivals(frame, runway, end, s).Count > 0 && !ShutOff(frame, runway, end, s)) return s;
        return null;
    }

    /// <summary>Whether a way over what is closed is still taken: aircraft as wide went past there.</summary>
    private bool Passable(AirFrame frame) => _aside.Count == 0 && _places.All(p => !p.Told || p.Passed >= frame.Span);
}
