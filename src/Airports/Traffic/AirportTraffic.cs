using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>Where the controller reads its flights: an airport's <see cref="FlightPlanBook"/>, or a test's list.</summary>
public interface IFlightSource
{
    /// <summary>The flights with their blocks in the span.</summary>
    IEnumerable<Flight> Between(DateTime from, DateTime to);
    /// <summary>The aircraft standing there then, as <see cref="FlightPlanBook.OnStands"/>.</summary>
    IEnumerable<Flight> OnStands(DateTime now);
    Flight? Find(string id, DateTime near);
}

public sealed class BookSource(FlightPlanBook book) : IFlightSource
{
    public IEnumerable<Flight> Between(DateTime from, DateTime to) => book.Between(from, to);
    public IEnumerable<Flight> OnStands(DateTime now) => book.OnStands(now);
    public Flight? Find(string id, DateTime near) => book.Find(id, near);
}

/// <summary>
/// One airport's air traffic control (#2606): takes the flights of the plan and moves their aircraft along rails
/// (<see cref="RailPlanner"/>) from the approach to the stand and from the stand to the climb. Engine free and run by one peer, the
/// server; the others are told where the aircraft are.
///
/// <para>
/// <b>Why nothing gets stuck.</b> Aircraft on the ground are in one order (<see cref="_movers"/>). Each keeps out of everything an
/// earlier one has still to roll over, so an earlier one never finds a later one in its way: the first always moves, and then the next
/// is first. An aircraft joins the order only while it stands clear of what the others still need, and a landing one only with a way
/// off the runway that nobody will block; without one it goes round. One may be let past another when that holds the other way too.
/// </para>
/// <para>
/// <b>Runways</b> are held: by a landing from its clearance until the whole aircraft is off, by a departure from lining up until it has
/// lifted off, by one crossing until it is over. Runways that cross are held together.
/// </para>
/// <para>
/// <b>What stays on a taxiway</b> holds up one aircraft, not the airport: <c>AirportTraffic.Held.cs</c> (#2916).
/// </para>
/// </summary>
public sealed partial class AirportTraffic
{
    /// <summary>The step the aircraft are moved by, s.</summary>
    public const double Tick = 0.25;
    /// <summary>What is worked through again to start in the middle of a day, minutes.</summary>
    private const double Before = 25;
    /// <summary>An arrival with less than this to its blocks can no longer be put on the approach, min.</summary>
    private const double Close = 6;
    /// <summary>Between two landings, s: enough for a departure when one waits.</summary>
    private const double Gap = 100, GapWithDeparture = 150;
    /// <summary>A landing is cleared from this far out, m, and goes round when it is not by this.</summary>
    private const double ClearFrom = 4500, Decide = 900;
    /// <summary>Kept behind another aircraft on the same taxiway, m, besides the room round both.</summary>
    private const double Trail = 22;
    private const double EngineStart = 50;
    /// <summary>How often it tries again before it goes elsewhere; how long the last one on a stand waits before the others wait for it, minutes.</summary>
    private const int MostRounds = 3, Fair = 10;
    /// <summary>More room between two that use a runway from its two ends, s.</summary>
    private const double Opposite = 130;

    public AirfieldMap Map { get; }
    public RailPlanner Planner { get; }
    public DateTime Now { get; private set; }
    private readonly string _code;
    private readonly Dictionary<string, SiteStand> _stands;
    private readonly List<TrafficAircraft> _all = [];
    /// <summary>On the ground and going somewhere, the first with the right of way over all after it.</summary>
    private readonly List<TrafficAircraft> _movers = [];
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    private readonly List<Flight> _due = [], _leaving = [];
    private readonly List<TrafficEvent> _events = [];
    /// <summary>By (who yields, to whom): for every outline of the one it yields to, the first of its own that touches that one or a later one.</summary>
    private readonly Dictionary<(int, int), ushort[]> _keep = [];
    private readonly List<(TrafficAircraft Who, Use Use)>[] _use;
    private readonly DateTime[] _lastOff;
    private DateTime _look, _wind;
    private int _number;
    private double _debt;
    private IReadOnlyList<Obstacle> _obstacles = [];

    private enum Use : byte { Land, Leave, Cross }

    /// <summary>The runway ends in use, for landing and for leaving; changed when the wind does and nobody is on the way to the old ones.</summary>
    public (int Runway, RunwayEnd End) Landing { get; private set; }
    public (int Runway, RunwayEnd End) Leaving { get; private set; }

    /// <summary>The wind by the time; <see cref="AirportWind"/>'s when none is given.</summary>
    public Func<DateTime, (double From, double Speed)>? Wind { get; init; }
    /// <summary>Whether someone could see an aircraft appear or vanish at a place on the ground.</summary>
    public Func<double, double, bool>? Watched { get; set; }
    /// <summary>What it said is kept only when someone listens (<see cref="Drain"/>).</summary>
    public bool Quiet { get; set; }

    public IReadOnlyList<TrafficAircraft> Aircraft => _all;
    /// <summary>The order on the ground, for the debug view and the tests.</summary>
    public IReadOnlyList<TrafficAircraft> Order => _movers;

    public AirportTraffic(AirfieldMap map, IFlightSource flights)
    {
        Map = map;
        Planner = new RailPlanner(map);
        Flights = flights;
        _code = map.Site.Code;
        _stands = map.Site.Stands.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        _use = new List<(TrafficAircraft, Use)>[map.Runways.Count];
        for (int i = 0; i < _use.Length; i++) _use[i] = [];
        _lastOff = new DateTime[map.Runways.Count];
        if (map.Runways.Count > 0) Landing = Leaving = (0, map.Runways[0].A);
    }

    /// <summary>Asked anew every few seconds: a book made again after a live pack goes here.</summary>
    public IFlightSource Flights { get; set; }

    /// <summary>What was said since the last call, in order.</summary>
    public List<TrafficEvent> Drain()
    {
        var l = new List<TrafficEvent>(_events);
        _events.Clear();
        return l;
    }

    private void Say(TrafficEventKind kind, TrafficAircraft? who = null, string runway = "", string stand = "", string via = "", string other = "")
    {
        if (!Quiet) _events.Add(new TrafficEvent(Now, kind, who?.Number ?? 0, who?.Flight?.Id ?? "", who?.Flight?.Callsign ?? "", runway, stand, via, other));
    }

    // ---- the clock --------------------------------------------------------------------------------

    /// <summary>Starts in the middle of things: the last minutes are worked through at once, so that aircraft are on their way.</summary>
    public void Reset(DateTime now)
    {
        _all.Clear();
        _movers.Clear();
        _seen.Clear();
        _due.Clear();
        _leaving.Clear();
        _keep.Clear();
        _places.Clear();
        _aside.Clear();
        Tell();
        _events.Clear();
        _debt = 0;
        foreach (var u in _use) u.Clear();
        Array.Clear(_lastOff);
        _visitors.Clear();
        ForgetWorks();
        foreach (var e in _awaited) e.Has = null;
        _slots.Clear();
        // (what is worked through again gives nothing: it is over)
        _awaitLook = now;
        Now = now.AddMinutes(-Before);
        _look = _wind = default;
        if (Map.Runways.Count == 0) { Now = now; return; }
        (Landing, Leaving) = Choose(null);
        foreach (var f in Flights.OnStands(Now))
            if (f.Stand is { } id && _stands.TryGetValue(id, out var stand) && Free(stand, null) && !Awaited(f))
            {
                var turn = f.Turn is { } t && f.Arrives ? Flights.Find(t, Now) : null;
                Park(f, turn, stand);
            }
        // too close to its stand then to be brought in from the approach (Look): there already
        foreach (var f in Flights.Between(Now, Now.AddMinutes(Close)))
            if (f is { Arrives: true, Cancelled: false, Stand: { } at } && f.Blocks >= Now && f.Blocks < Now.AddMinutes(Close) && !_seen.Contains(f.Id) && !Awaited(f) && _stands.TryGetValue(at, out var close) && Free(close, null))
                Park(f, f.Turn is { } next ? Flights.Find(next, Now) : null, close);
        bool quiet = Quiet;
        Quiet = true;
        while (Now < now) Move(0.5);
        Quiet = quiet;
        Now = now;
    }

    /// <summary>Moves everything up to a moment; <paramref name="obstacles"/> are the players and vehicles near the ground there.</summary>
    /// <returns>How many steps were made.</returns>
    public int Step(DateTime to, IReadOnlyList<Obstacle> obstacles)
    {
        _obstacles = obstacles;
        double gap = (to - Now).TotalSeconds + _debt;
        // another time altogether (a clock that was set), or a long sleep
        if (gap is < -5 or > 90) { Reset(to); return 1; }
        int n = 0;
        while (gap >= Tick) { Move(Tick); gap -= Tick; n++; }
        _debt = 0;
        return n;
    }

    private void Move(double dt)
    {
        Now = Now.AddSeconds(dt);
        if (Map.Runways.Count == 0) return;
        if (Now >= _look) { _look = Now.AddSeconds(10); Look(); }
        if (Now >= _wind) { _wind = Now.AddSeconds(60); Rethink(); }
        if (Now >= _heldLook) { _heldLook = Now.AddSeconds(1); Held(); }
        Work();
        Await();
        Inbound();
        Bridges();
        Outbound();
        Visit();
        // somebody has got onto the runway of one cleared to land: round again, while it still can
        if (_obstacles.Count > 0)
            for (int i = _movers.Count - 1; i >= 0; i--)
                if (_movers[i] is { Phase: TrafficPhase.Approach, Cleared: true } a && a.Rail!.Threshold - a.S > Decide && RunwayObstructed(a.Runway, a.End!))
                {
                    LeaveOrder(a);
                    foreach (var u in _use) u.RemoveAll(x => x.Who == a);
                    (a.Cleared, a.Obstructed, a.Refused) = (false, false, "runway obstructed");
                    GoRound(a);
                }
        // the first in the order first: the later ones see where it is now
        for (int i = 0; i < _movers.Count; i++) Roll(_movers[i], i, dt);
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var a = _all[i];
            if (a.Aside) a.Stopped += dt;
            else if (a.Rail != null && !_movers.Contains(a) && Now > a.Enters) Fly(a, dt);
        }
        for (int r = 0; r < _use.Length; r++) _use[r].RemoveAll(u => Done(u.Who, u.Use, r));
        for (int i = _movers.Count - 1; i >= 0; i--) Arrived(_movers[i]);
        Overtake(dt);
    }

    // ---- the plan ---------------------------------------------------------------------------------

    /// <summary>Reads the flights of the next half hour, and puts aircraft on stands for departures that nothing brought.</summary>
    private void Look()
    {
        var known = new Dictionary<string, Flight>(StringComparer.Ordinal);
        foreach (var f in Flights.Between(Now.AddMinutes(-60), Now.AddMinutes(40))) known[f.Id] = f;
        // a live schedule may have moved what has not begun
        foreach (var a in _all)
        {
            if (a.Phase == TrafficPhase.Parked && a.Departure is { } d && known.TryGetValue(d.Id, out var later)) a.Departure = later.Cancelled ? null : later;
            if (a.Phase == TrafficPhase.Parked && a.Departure == null && a.Arrival?.Turn is { } t && known.TryGetValue(t, out var next) && !next.Cancelled && next.Blocks > Now.AddMinutes(-20)) a.Departure = next;
        }
        for (int i = _due.Count - 1; i >= 0; i--)
            if (known.TryGetValue(_due[i].Id, out var f)) { if (f.Cancelled) _due.RemoveAt(i); else _due[i] = f; }
        _leaving.Clear();
        foreach (var f in known.Values)
        {
            if (f.Cancelled || f.Stand == null || !_stands.ContainsKey(f.Stand) || Awaited(f)) continue;
            if (f.Arrives)
            {
                if (f.Blocks < Now.AddMinutes(Close) || !_seen.Add(f.Id)) continue;
                _due.Add(f);
            }
            else if (f.Blocks > Now.AddMinutes(-10) && !_seen.Contains(f.Id)) _leaving.Add(f);
        }
        _due.Sort((a, b) => a.Blocks != b.Blocks ? a.Blocks.CompareTo(b.Blocks) : string.CompareOrdinal(a.Id, b.Id));

        // a departure whose aircraft never came, or that is all that is known of it
        foreach (var f in _leaving)
        {
            if (_all.Any(a => a.Departure?.Id == f.Id || f.Turn != null && a.Arrival?.Id == f.Turn && !a.Aside) || f.Turn != null && _due.Any(d => d.Id == f.Turn)) continue;
            if (Now < f.Blocks.AddMinutes(-f.Aircraft.Turnaround - 10)) continue;
            var stand = _stands[f.Stand!];
            if (!Free(stand, null)) { if (Now < f.Blocks || Another(f.Aircraft, null) is not { } spare) continue; stand = spare; }
            if (Now < f.Blocks.AddMinutes(-12) && Watched?.Invoke(stand.At.X, stand.At.Y) == true) continue;
            Park(null, f, stand);
        }
        // an aircraft with nothing more to do goes when nobody looks, or when its place is needed
        for (int i = _all.Count - 1; i >= 0; i--)
        {
            var a = _all[i];
            if (a.Phase != TrafficPhase.Parked || a.Departure != null || Now < a.Since.AddMinutes(a.Kind.Turnaround + 10) || !BridgeClear(a)) continue;
            bool needed = _due.Concat(_leaving).Any(f => f.Stand == a.Stand.Id && f.Blocks < Now.AddMinutes(12));
            if (needed || Watched?.Invoke(a.Stand.At.X, a.Stand.At.Y) != true) _all.RemoveAt(i);
        }
        if (_seen.Count > 4000) _seen.Clear();
    }

    private TrafficAircraft Park(Flight? arrival, Flight? departure, SiteStand stand)
    {
        var f = arrival ?? departure!;
        if (arrival is { Arrives: false }) (arrival, departure) = (null, arrival);
        var a = new TrafficAircraft { Number = Next(), Kind = f.Aircraft, Frame = AirFrame.For(f.Aircraft), Arrival = arrival, Departure = departure, Stand = stand, Since = arrival?.Blocks ?? Now.AddMinutes(-60) };
        if (departure != null) _seen.Add(departure.Id);
        if (arrival != null) _seen.Add(arrival.Id);
        _all.Add(a);
        return a;
    }

    /// <summary>The last number given: where a controller begins that comes after another, whose aircraft may still be on their way with somebody.</summary>
    public int Numbered { get => _number; init => _number = value; }

    private int Next() => _number = _number % 60000 + 1;

    /// <summary>Nobody on the stand or on the way to it, nor on one painted over it.</summary>
    private bool Free(SiteStand stand, TrafficAircraft? but)
    {
        foreach (var a in _all)
        {
            if (a == but || a.Aside || a.Leaving && (a.Phase != TrafficPhase.Push || a.S > 30)) continue;
            if (a.Stand == stand || a.Stand.Excludes?.Contains(stand.Id) == true || stand.Excludes?.Contains(a.Stand.Id) == true) return false;
        }
        return true;
    }

    /// <summary>Another stand it fits, free and not needed soon: the smallest, then the nearest to its own.</summary>
    private SiteStand? Another(AircraftKind kind, SiteStand? own) =>
        Others(kind, own).Select(o => ((SiteStand Stand, double Cost)?)o).MinBy(o => o!.Value.Cost)?.Stand;

    private IEnumerable<(SiteStand Stand, double Cost)> Others(AircraftKind kind, SiteStand? own)
    {
        foreach (var s in _stands.Values)
        {
            var size = _sizes.GetValueOrDefault(s.Id, s.Size);
            if (s == own || (int)size < (int)kind.Size || Usable?.Contains(s.Id) == false || !Free(s, null)) continue;
            if (_due.Concat(_leaving).Any(f => f.Stand == s.Id && f.Blocks < Now.AddMinutes(kind.Turnaround + 25))) continue;
            yield return (s, (int)size * 1000 + (own != null ? s.At.DistanceTo(own.At) : 0));
        }
    }

    /// <summary>What may stand on the stands (<see cref="SiteFacilities.Standing"/>): other ways than the usual ones keep clear of it.</summary>
    public IReadOnlyList<(string Stand, AircraftCode Size, Footprint At)> Standing { init { Planner.Standing = value; foreach (var s in value) _sizes[s.Stand] = s.Size; } }
    private readonly Dictionary<string, AircraftCode> _sizes = new(StringComparer.Ordinal);

    /// <summary>The stands flights may be given (<see cref="SiteFacilities"/>); null for all.</summary>
    public IReadOnlySet<string>? Usable { get; init; }

    // ---- the runway in use ------------------------------------------------------------------------

    private ((int, RunwayEnd) Land, (int, RunwayEnd) Leave) Choose((int Runway, RunwayEnd End)? kept)
    {
        var wind = Wind?.Invoke(Now) ?? AirportWind.At(_code, Now);
        var ends = new List<(int Runway, RunwayEnd End, double Score)>();
        for (int i = 0; i < Map.Runways.Count; i++)
            foreach (var end in new[] { Map.Runways[i].A, Map.Runways[i].B })
                ends.Add((i, end, AirportWind.Score(Map.Runways[i], end, wind) + (kept is { } k && k.End == end ? 1.2 : 0)));
        var land = ends.MaxBy(e => e.Score);
        // leaving from another runway when there is one that does not cross it
        var leave = ends.Where(e => !Map.Tied(e.Runway, land.Runway) && e.Score > land.Score - 4).OrderByDescending(e => e.Score).FirstOrDefault(land);
        return ((land.Runway, land.End), (leave.Runway, leave.End));
    }

    /// <summary>Looks at the wind. After a change those on their way keep the old end; between them and the new ones there is more room.</summary>
    private void Rethink()
    {
        var (land, leave) = Choose(Landing);
        if (land.Item2 == Landing.End) return;
        (Landing, Leaving) = (land, leave);
        Say(TrafficEventKind.RunwayInUse, runway: Landing.End.Designator);
    }

    // ---- in the air -------------------------------------------------------------------------------

    /// <summary>Lets the next arrival onto the approach when it is due and there is room.</summary>
    private void Inbound()
    {
        for (int i = 0; i < _due.Count; i++)
        {
            var f = _due[i];
            if (f.Blocks > Now.AddMinutes(16)) break;
            var frame = AirFrame.For(f.Aircraft);
            var stand = _stands[f.Stand!];
            var (ways, use) = Ways(frame, stand);
            if (ways.Count == 0) { _due.RemoveAt(i--); continue; }
            var rail = ways[0];
            var down = Down(f, rail);
            double fly = rail.TimeBetween(0, rail.Threshold);
            var at = Now.AddSeconds(fly);
            if (at < down) continue;
            // nothing to land for any more: half an hour late already
            if (at > down.AddMinutes(30)) { _due.RemoveAt(i--); continue; }
            if (Waiting(8 + Closed()) || !Room(at, rail) || AtWork(use.Runway, at, rail)) continue;
            if (Kept(stand, at))
            {
                // its stand will not be free: another, or it waits further out
                if (Another(f.Aircraft, stand) is not { } spare) continue;
                stand = spare;
                if (Planner.Arrivals(frame, use.Runway, use.End, stand) is not { Count: > 0 } other) continue;
                rail = other[0];
            }
            var a = new TrafficAircraft
            {
                Number = Next(), Kind = f.Aircraft, Frame = frame, Arrival = f, Stand = stand, Phase = TrafficPhase.Approach, Rail = rail,
                Runway = use.Runway, End = use.End, ThresholdAt = at, V = rail.SpeedAt(0).V,
            };
            _all.Add(a);
            _due.RemoveAt(i--);
            Say(TrafficEventKind.Inbound, a, use.End.Designator);
            if (stand.Id != f.Stand) Say(TrafficEventKind.StandChanged, a, stand: stand.Id);
        }
    }

    /// <summary>The ways in to a stand, over the end in use when there is one from there, else over any other.</summary>
    private (IReadOnlyList<Rail> Ways, (int Runway, RunwayEnd End) Use) Ways(AirFrame frame, SiteStand stand)
    {
        var use = Landing;
        var ways = Planner.Arrivals(frame, use.Runway, use.End, stand);
        foreach (var (r, end) in ways.Count > 0 ? [] : Map.Runways.SelectMany((w, k) => new[] { (k, w.A), (k, w.B) }))
            if (ways.Count == 0 && (ways = Planner.Arrivals(frame, r, end, stand)).Count > 0) use = (r, end);
        return (ways, use);
    }

    /// <summary>When a flight comes down: so that it is on its stand on time, but not far from when the boards say it lands.</summary>
    private static DateTime Down(Flight f, Rail rail)
    {
        var down = f.Blocks.AddSeconds(-rail.TimeBetween(rail.Threshold, rail.Length));
        if (down < f.Runway.AddSeconds(-90)) down = f.Runway.AddSeconds(-90);
        return down > f.Runway.AddSeconds(90) ? f.Runway.AddSeconds(90) : down;
    }

    /// <summary>Whether a stand will not be free for one that lands then.</summary>
    private bool Kept(SiteStand stand, DateTime at) =>
        !Free(stand, null) && (_all.FirstOrDefault(a => a.Stand == stand && a.Phase == TrafficPhase.Parked) is not { Departure: { } d } || d.Blocks > at.AddSeconds(-60));

    /// <summary>Whether a departure has waited this long, minutes: arrivals then leave it room.</summary>
    private bool Waiting(double minutes) => _all.Any(a => a.Phase == TrafficPhase.HoldShort && a.Stopped > minutes * 60 && !a.Aside
        || a.Phase == TrafficPhase.Parked && a.ToldToWait && a.Departure is { } d && Now > d.Blocks.AddMinutes(minutes) && !a.Obstructed && !a.ShutIn);

    private bool Room(DateTime at, Rail rail)
    {
        bool leaving = _all.Any(a => a.Leaving && !a.Aside && a.Phase < TrafficPhase.TakeOff && Map.Tied(a.Runway, Landing.Runway) || a.Phase == TrafficPhase.Parked && a.Departure is { } d && Math.Abs((d.Runway - at).TotalMinutes) < 4);
        double gap = leaving ? GapWithDeparture : Gap;
        if (!RoomForVisitors(at)) return false;
        foreach (var a in _all)
            if (a.Phase is TrafficPhase.Approach or TrafficPhase.GoAround)
            {
                // the first of the two is off the runway before the second is too low to go round
                var first = a.ThresholdAt < at ? a.Rail! : rail;
                double turned = a.End != Landing.End ? Opposite : 0;
                if (Math.Abs((a.ThresholdAt - at).TotalSeconds) < turned + Math.Max(gap, first.TimeBetween(first.Threshold, first.Vacated) + 35)) return false;
            }
        return true;
    }

    /// <summary>Seconds until the next landing on a runway, or on one that crosses it; less when it comes towards one leaving from <paramref name="end"/>.</summary>
    private double NextLanding(int runway, RunwayEnd? end = null)
    {
        double t = double.PositiveInfinity;
        foreach (var a in _all)
            if (a.Phase is TrafficPhase.Approach or TrafficPhase.GoAround && Map.Tied(a.Runway, runway))
                t = Math.Min(t, (a.ThresholdAt - Now).TotalSeconds - (end != null && a.Runway == runway && a.End != end ? Opposite : 0));
        return t;
    }

    /// <summary>In the air, on the runway, and off it as far as the order on the ground does not yet hold it.</summary>
    private void Fly(TrafficAircraft a, double dt)
    {
        var rail = a.Rail!;
        double limit = double.PositiveInfinity;
        if (a.Phase == TrafficPhase.TakeOff && a.V < 55 && InTheWay(a, rail, Math.Max(250, a.V * a.V / 9 + 30))) limit = a.S;
        Advance(a, limit, dt, limit <= a.S ? 3 : 0);
        switch (a.Phase)
        {
            case TrafficPhase.GoAround:
                if (rail.PartAt(a.S) != RailPart.GoAround) a.Phase = TrafficPhase.Approach;
                break;
            case TrafficPhase.Approach:
                double out_ = rail.Threshold - a.S;
                if (!a.Cleared && out_ < ClearFrom) ClearToLand(a);
                if (!a.Cleared && out_ < Decide) GoRound(a);
                break;
            case TrafficPhase.TakeOff:
                if (a.S >= rail.Runway)
                {
                    a.Phase = TrafficPhase.Climb;
                    for (int r = 0; r < _lastOff.Length; r++) if (Map.Tied(a.Runway, r)) _lastOff[r] = Now;
                    Say(TrafficEventKind.Airborne, a, a.End!.Designator);
                }
                break;
        }
        if (a.S >= rail.Length - 1)
        {
            Say(TrafficEventKind.Left, a);
            Forget(a);
        }
    }

    private void Forget(TrafficAircraft a)
    {
        _all.Remove(a);
        LeaveOrder(a);
    }

    /// <summary>A landing: the runway is free, the stand too, and there is a way off that nobody will block.</summary>
    private void ClearToLand(TrafficAircraft a)
    {
        for (int r = 0; r < _use.Length; r++)
            if (Map.Tied(a.Runway, r))
                foreach (var (who, use) in _use[r]) if (who != a) { a.Refused = "traffic on the runway"; return; }
        a.Refused = "runway obstructed";
        if (RunwayObstructed(a.Runway, a.End!) || AtWork(a.Runway, a.ThresholdAt, a.Rail!)) return;
        a.Refused = "stand occupied";
        if (_all.FirstOrDefault(o => o != a && o.Phase == TrafficPhase.Parked && (o.Stand == a.Stand || o.Stand.Excludes?.Contains(a.Stand.Id) == true)) != null)
        {
            if (Another(a.Kind, a.Stand) is not { } spare || Planner.Arrivals(a.Frame, a.Runway, a.End!, spare).Count == 0) return;
            a.Stand = spare;
            Say(TrafficEventKind.StandChanged, a, stand: spare.Id);
        }
        // the only way to its stand is closed: one that can be reached
        if (ShutOff(a.Frame, a.Runway, a.End!, a.Stand) && Reached(a.Kind, a.Runway, a.End!, a.Stand) is { } open)
        {
            a.Stand = open;
            Say(TrafficEventKind.StandChanged, a, stand: open.Id);
        }
        a.Refused = "no taxiway free";
        foreach (var way in Planner.Arrivals(a.Frame, a.Runway, a.End!, a.Stand))
        {
            if (ShutOff(a.Frame, way)) { a.Refused = "taxiway blocked"; continue; }
            var had = a.Rail!;
            double s = way.Runway - (had.Runway - a.S);
            (a.Rail, a.S) = (way, s);
            if (Joins(a, way.Vacated + 5))
            {
                a.Cleared = true;
                a.NextStop = 0;
                _use[a.Runway].Add((a, Use.Land));
                Say(TrafficEventKind.ClearedToLand, a, a.End!.Designator);
                return;
            }
            (a.Rail, a.S) = (had, had.Runway - (way.Runway - s));
        }
    }

    private void GoRound(TrafficAircraft a)
    {
        Say(TrafficEventKind.GoAround, a, a.End!.Designator, via: a.Refused);
        for (int r = 0; r < _lastOff.Length; r++) if (Map.Tied(a.Runway, r)) _lastOff[r] = Now;
        if (++a.Rounds > MostRounds)
        {
            // not to be landed at: it goes somewhere else
            (a.Rail, a.S, a.Phase) = (Planner.Away(a.Rail!, a.S, a.End!), 0, TrafficPhase.Climb);
            Say(TrafficEventKind.Diverts, a, a.End!.Designator);
            return;
        }
        a.Phase = TrafficPhase.GoAround;
        for (int longer = 0; ; longer += 1500)
        {
            var rail = Planner.Again(a.Rail!, a.S, a.Runway, a.End!, a.Stand, longer);
            var at = Now.AddSeconds(rail.TimeBetween(0, rail.Threshold));
            bool room = true;
            foreach (var o in _all)
                if (o != a && o.Phase is TrafficPhase.Approach or TrafficPhase.GoAround && Math.Abs((o.ThresholdAt - at).TotalSeconds) < GapWithDeparture) room = false;
            bool work = AtWork(a.Runway, at, rail);
            if (!room && longer < 20000 || work && longer < 60000) continue;
            (a.Rail, a.S, a.ThresholdAt) = (rail, 0, at);
            break;
        }
    }

    // ---- leaving the stand ------------------------------------------------------------------------

    private void Outbound()
    {
        // one that waited very long goes before all others
        TrafficAircraft? first = null;
        foreach (var a in _all)
            if (a.Phase == TrafficPhase.Parked && a.ToldToWait && !a.Obstructed && !a.ShutIn && a.Departure is { } d && Now > d.Blocks.AddMinutes(Fair) && Now > a.ReadyAt.AddMinutes(-1)
                && (first == null || d.Blocks < first.Departure!.Blocks)) first = a;
        for (int i = 0; i < _all.Count; i++)
        {
            var a = _all[i];
            if (first != null && a != first) continue;   // (its clearance too: the ground is full)
            if (a.Phase != TrafficPhase.Parked || a.Departure is not { } f) continue;
            if (!a.HasClearance && f.Blocks < Now.AddMinutes(ClearanceBefore(f)))
            {
                a.HasClearance = true;
                Say(TrafficEventKind.Clearance, a, Leaving.End.Designator, a.Stand.Id, via: f.Other.City);
            }
            if (f.Blocks > Now || a.ReadyAt > Now) continue;
            if (!BridgeClear(a)) continue;
            a.ReadyAt = Now.AddSeconds(2);   // asked again in a moment
            if (_movers.Count(m => m.Leaving) < 8 && Push(a)) continue;
            if (a.ToldToWait) continue;
            a.ToldToWait = true;
            Say(TrafficEventKind.HoldOnStand, a, stand: a.Stand.Id);
        }
    }

    private bool Push(TrafficAircraft a)
    {
        var use = Leaving;
        var rail = Planner.Departure(a.Frame, a.Stand, use.Runway, use.End);
        if (rail == null)
        {
            // no way to this runway from here: any other end the wind allows
            foreach (var (r, end) in Map.Runways.SelectMany((w, i) => new[] { (i, w.A), (i, w.B) }))
                if ((rail = Planner.Departure(a.Frame, a.Stand, r, end)) != null) { use = (r, end); break; }
            if (rail == null) { Forget(a); return true; }
        }
        a.Rail = rail;
        a.S = 0;
        a.Obstructed = InTheWay(a, rail, 30);
        a.ShutIn = ShutOff(a.Frame, rail);
        if (a.Obstructed || a.ShutIn || !Joins(a, rail.Stops[0].S) || !Lets(a, rail)) { a.Rail = null; return false; }
        (a.Runway, a.End) = use;
        a.Phase = TrafficPhase.Push;
        (a.NextStop, a.V, a.ToldToWait, a.Stopped) = (0, 0, false, 0);
        Say(TrafficEventKind.Pushback, a, a.End.Designator, a.Stand.Id);
        return true;
    }

    /// <summary>Whether the arrivals on their way still have a way off the runway with this one taxiing out.</summary>
    private bool Lets(TrafficAircraft a, Rail rail)
    {
        foreach (var o in _all)
        {
            if (o.Phase is not (TrafficPhase.Approach or TrafficPhase.GoAround) || o.Cleared || o.Rail == null) continue;
            double t = (o.ThresholdAt - Now).TotalSeconds;
            if (t > 600) continue;
            // where this one will be by then, if it is quick about it
            double s = Math.Min(rail.GroundTo, Math.Max(0, (t - 120) * 4));
            if (t > rail.TimeBetween(0, rail.GroundTo) * 1.4 + 170) continue;
            bool way = false;
            foreach (var w in Planner.Arrivals(o.Frame, o.Runway, o.End!, o.Stand))
            {
                var keep = Compare(w, rail);
                int first = keep[rail.OutlineAt(s)];
                if (first == ushort.MaxValue || w.GroundFrom + first * Rail.Step > w.Vacated + 8) { way = true; break; }
            }
            if (!way) return false;
        }
        return true;
    }

    // ---- the order on the ground ------------------------------------------------------------------

    /// <summary>
    /// Puts an aircraft last in the order when it stands clear of all the others have still to roll over, and can go at least as far
    /// as <paramref name="until"/> on its rail without waiting for any of them.
    /// </summary>
    private bool Joins(TrafficAircraft a, double until)
    {
        var rail = a.Rail!;
        var mine = new List<ushort[]>(_movers.Count);
        foreach (var o in _movers)
        {
            var keep = Compare(rail, o.Rail!);
            int first = keep[o.Rail!.OutlineAt(o.S)];
            if (first != ushort.MaxValue && rail.GroundFrom + (first - 1) * Rail.Step < until) return false;
            mine.Add(keep);
        }
        for (int i = 0; i < _movers.Count; i++) _keep[(a.Number, _movers[i].Number)] = mine[i];
        _movers.Add(a);
        return true;
    }

    private void LeaveOrder(TrafficAircraft a)
    {
        if (!_movers.Remove(a)) return;
        foreach (var key in _keep.Keys.Where(k => k.Item1 == a.Number || k.Item2 == a.Number).ToList()) _keep.Remove(key);
    }

    /// <summary>
    /// For every outline of <paramref name="first"/>'s rail, the earliest outline of <paramref name="yields"/> that touches it or one
    /// after it; <see cref="ushort.MaxValue"/> when none does.
    /// </summary>
    internal ushort[] Compare(Rail yields, Rail first)
    {
        var (a, b) = (yields.Outlines, first.Outlines);
        var l = new ushort[b.Length];
        double far = 0;
        for (int i = 1; i < a.Length; i++) far = Math.Max(far, a[i].Radius);
        ushort least = ushort.MaxValue;
        for (int k = b.Length - 1; k >= 0; k--)
        {
            int end = Math.Min(a.Length, (int)least);
            int sk = Strip(first, first.GroundFrom + k * Rail.Step);
            for (int i = 0; i < end;)
            {
                double dx = a[i].X - b[k].X, dy = a[i].Y - b[k].Y, d = Math.Sqrt(dx * dx + dy * dy) - a[i].Radius - b[k].Radius;
                // it cannot come nearer than the metres it rolls
                if (d > Rail.Step) { i += (int)(d / Rail.Step); continue; }
                if (d < 0 && !Apart(sk, Strip(yields, yields.GroundFrom + i * Rail.Step)) && a[i].Touches(b[k])) { least = (ushort)i; break; }
                i++;
            }
            l[k] = least;
        }
        return l;
    }

    /// <summary>The runway a place on a rail is only reached with: 1.. where it lands or lines up, -1.. where it crosses, 0 elsewhere.</summary>
    private static int Strip(Rail r, double s)
    {
        if (s < r.Vacated) return 0x1000;   // a landing's: whichever runway it is, it holds it
        foreach (var stop in r.Stops)
        {
            if (stop.Kind == StopKind.Cross && s > stop.S + Rail.Step && s < stop.Clear) return -(stop.Runway + 1);
            if (stop.Kind == StopKind.EnterRunway && s > stop.S + Rail.Step) return stop.Runway + 1;
        }
        return 0;
    }

    /// <summary>Two places that the hold on a runway already keeps apart (two aircraft crossing it are not).</summary>
    private static bool Apart(int a, int b) => a != 0 && b != 0 && (a > 0 || b > 0);

    /// <summary>How far one may roll now, for those before it; and who stops it.</summary>
    private double Limit(TrafficAircraft a, int place, out TrafficAircraft? who)
    {
        who = null;
        double limit = double.PositiveInfinity;
        for (int i = 0; i < place; i++)
        {
            var o = _movers[i];
            if (!_keep.TryGetValue((a.Number, o.Number), out var keep)) _keep[(a.Number, o.Number)] = keep = Compare(a.Rail!, o.Rail!);
            int first = keep[o.Rail!.OutlineAt(o.S)];
            if (first == ushort.MaxValue) continue;
            double s = a.Rail!.GroundFrom + (first - 1) * Rail.Step;
            if (s < limit) (limit, who) = (s, o);
        }
        return limit;
    }

    /// <summary>Moves one on the ground: to its next stop, behind those before it, short of what is in the way.</summary>
    private void Roll(TrafficAircraft a, int place, double dt)
    {
        var rail = a.Rail!;
        double hard = Limit(a, place, out var who), limit = hard;
        // some way behind another, as long as it is not still leaving a runway
        if (!double.IsInfinity(hard) && a.S > (double.IsNaN(rail.Vacated) ? 0 : rail.Vacated + 5)) limit = Math.Max(Math.Min(a.S, hard), hard - Trail);
        double stop = double.PositiveInfinity;
        while (a.NextStop < rail.Stops.Count)
        {
            var next = rail.Stops[a.NextStop];
            double reach = Math.Max(15, a.V * a.V / 0.9 + 10);
            if (next.S - a.S < reach && Pass(a, next, hard)) { a.NextStop++; continue; }
            stop = next.S;
            break;
        }
        // (nothing on the ground stops one in the air)
        double meets = a.Phase == TrafficPhase.Approach ? double.PositiveInfinity : Meets(a, rail, a.V * a.V / 1.0 + 18);
        bool blocked = !double.IsInfinity(meets);
        // it looks less far the slower it rolls, and creeps up to what stands there: held from a hundred metres on, not from as far as it
        // first slowed down, and free when nothing is there any more, not on the way
        if (blocked != a.Obstructed && (blocked ? a.V * a.V + 18 < 100 || InTheWay(a, rail, 100) : !InTheWay(a, rail, 110)))
        {
            a.Obstructed = blocked;
            if (blocked) a.HeldSince = Now;
            Say(blocked ? TrafficEventKind.Blocked : TrafficEventKind.Unblocked, a);
        }
        double to = Math.Min(limit, stop);
        if (blocked) to = Math.Min(to, a.S + (a.V < 1 ? 0 : a.V * a.V / 3));
        // as gently as there is room for; who steps out right before it makes it brake as hard as it can
        Advance(a, to, dt, blocked ? Math.Clamp(a.V * a.V / (2 * Math.Max(0.5, meets - 1)) / 1.6, 1.6, Hardest / 1.6) : 0);

        bool still = a.V < 0.05;
        a.Stopped = still ? a.Stopped + dt : 0;
        var waits = still && !blocked && limit < stop && limit - a.S < 3 && who != null ? who : null;
        a.Blocked = waits != null ? a.Blocked + dt : 0;
        if (waits != a.WaitsFor && a.Blocked is 0 or > 3)
        {
            if (waits != null) Say(TrafficEventKind.GiveWay, a, other: waits.Flight?.Callsign ?? "");
            else if (a.WaitsFor != null) Say(TrafficEventKind.Resume, a);
            a.WaitsFor = waits;
        }

        // what it is doing now
        var part = rail.PartAt(a.S);
        if (!a.Leaving)
        {
            if (a.Phase == TrafficPhase.Approach && a.S >= rail.Runway) { a.Phase = TrafficPhase.Rollout; Say(TrafficEventKind.Touchdown, a, a.End!.Designator); }
            else if (a.Phase == TrafficPhase.Rollout && a.S >= rail.Vacated)
            {
                a.Phase = TrafficPhase.TaxiIn;
                Say(TrafficEventKind.Vacated, a, a.End!.Designator);
                Say(TrafficEventKind.TaxiIn, a, stand: a.Stand.Id, via: string.Join(' ', rail.Via));
            }
            // on time rather than early
            if (a.Phase == TrafficPhase.TaxiIn && a.Arrival is { } f)
                a.Pace = Math.Clamp(rail.TimeBetween(a.S, rail.Length) / Math.Max(10, (f.Blocks - Now).TotalSeconds), 0.6, 1.15);
        }
        else if (a.Phase == TrafficPhase.Push && a.NextStop > 0)
        {
            a.Phase = TrafficPhase.TaxiOut;
            Say(TrafficEventKind.Started, a);
            Say(TrafficEventKind.TaxiOut, a, a.End!.Designator, via: string.Join(' ', rail.Via), other: HoldName(a.Runway, rail));
        }
        else if (a.Phase is TrafficPhase.TaxiOut or TrafficPhase.HoldShort)
        {
            var enter = rail.Stops[^2];
            if (a.Departure is { } f) a.Pace = Math.Clamp(rail.TimeBetween(a.S, enter.S) / Math.Max(10, (f.Runway - Now).TotalSeconds - 70), 0.65, 1.1);
            if (a.NextStop == rail.Stops.Count - 1) { a.Phase = TrafficPhase.LineUp; a.Pace = 1; }
            else a.Phase = a.NextStop == rail.Stops.Count - 2 && enter.S - a.S < 5 ? TrafficPhase.HoldShort : TrafficPhase.TaxiOut;
        }
        else if (a.Phase == TrafficPhase.Push && part == RailPart.Push && rail.Stops[0].S - a.S < 0.5) a.Phase = TrafficPhase.Starting;
        else if (a.Phase == TrafficPhase.Starting && a.NextStop > 0)
        {
            a.Phase = TrafficPhase.TaxiOut;
            Say(TrafficEventKind.Started, a);
            Say(TrafficEventKind.TaxiOut, a, a.End!.Designator, via: string.Join(' ', rail.Via), other: HoldName(a.Runway, rail));
        }
        if (a.Phase == TrafficPhase.LineUp && a.NextStop == rail.Stops.Count) a.Phase = TrafficPhase.TakeOff;
    }

    /// <summary>At its stand, or off down the runway: out of the order.</summary>
    private void Arrived(TrafficAircraft a)
    {
        var rail = a.Rail!;
        if (a.Phase == TrafficPhase.TakeOff) { LeaveOrder(a); return; }
        if (a.Leaving || a.S < rail.Length - 0.02) return;
        (a.Phase, a.Rail, a.V, a.Since) = (TrafficPhase.Parked, null, 0, Now);
        a.WaitsFor = null;
        LeaveOrder(a);
        Say(TrafficEventKind.OnBlocks, a, stand: a.Stand.Id);
        a.HasClearance = false;
        a.Departure = a.Arrival?.Turn is { } t && Flights.Find(t, Now) is { Cancelled: false } next && !_all.Any(o => o.Departure?.Id == t) ? next : null;
        if (a.Departure != null)
        {
            _seen.Add(a.Departure.Id);
            // late in: the time on the ground is not cut to nothing
            a.ReadyAt = a.Earliest = Now.AddMinutes(Math.Min(15, a.Kind.Turnaround * 0.5));
        }
    }

    /// <summary>Whether a stop is cleared now.</summary>
    private bool Pass(TrafficAircraft a, RailStop stop, double hard)
    {
        var rail = a.Rail!;
        switch (stop.Kind)
        {
            case StopKind.PushEnd:
                return a.V < 0.05 && stop.S - a.S < 0.5 && a.Stopped > EngineStart;
            case StopKind.Cross:
            {
                bool free = hard >= stop.Clear && !AtWork(stop.Runway, rail.TimeBetween(a.S, stop.Clear) + 20, crossing: true) && NextLanding(stop.Runway) > rail.TimeBetween(a.S, stop.Clear) + 20 && NobodyOn(stop.Runway, a, crossing: true);
                if (free) { _use[stop.Runway].Add((a, Use.Cross)); Say(TrafficEventKind.Cross, a, Map.Runways[stop.Runway].Ref); }
                else if (!a.TaxiGiven && a.V < 0.1) { a.TaxiGiven = true; Say(TrafficEventKind.HoldShort, a, Map.Runways[stop.Runway].Ref); }
                return free;
            }
            case StopKind.EnterRunway:
            {
                if (hard < rail.GroundTo - 1) return false;
                double lining = rail.TimeBetween(a.S, rail.GroundTo);
                if (AtWork(a.Runway, lining + Rolls)) return false;
                // not before its time, unless someone waits behind it
                if (a.Departure is { } f && (f.Runway - Now).TotalSeconds > lining + 15 && !_all.Any(o => o != a && o.WaitsFor == a)) return false;
                // nobody rolls or climbs past here from behind
                foreach (var o in _all)
                    if (o != a && o.Runway == a.Runway && o.Phase is TrafficPhase.TakeOff or TrafficPhase.Climb && o.S < o.Rail!.Runway + 1500 && o.End == a.End && Ahead(a, rail, o.Pose) < 150) return false;
                double busy = 0;
                for (int r = 0; r < _use.Length; r++)
                {
                    if (!Map.Tied(a.Runway, r)) continue;
                    foreach (var (who, use) in _use[r])
                    {
                        // behind one that has just landed past here, or is already on its way up
                        bool past = r == a.Runway && (use == Use.Land && who.Phase == TrafficPhase.Rollout && who.V < 45 && Ahead(a, rail, who.Pose) > 350
                            // and does not turn round on it to leave by an exit behind (#2916)
                            && Ahead(a, rail, who.Rail!.At(who.Rail.Vacated)) > 350
                            || use == Use.Leave && who.Phase == TrafficPhase.TakeOff && who.V > 25);
                        if (!past) return false;
                        busy = use == Use.Land ? who.Rail!.TimeBetween(who.S, who.Rail.Vacated) : 20;
                    }
                }
                if (NextLanding(a.Runway, a.End) < Math.Max(lining, busy) + 62) return false;
                _use[a.Runway].Add((a, Use.Leave));
                Say(TrafficEventKind.LineUp, a, a.End!.Designator, other: HoldName(a.Runway, rail));
                return true;
            }
            default:
            {
                if (stop.S - a.S > 1 && a.V > 0.5) return false;   // rolls on without stopping only from the line
                if (!NobodyOn(a.Runway, a, crossing: false) || NextLanding(a.Runway, a.End) < 42 || (Now - _lastOff[a.Runway]).TotalSeconds < 50 || RunwayObstructed(a.Runway, a.End!)) return false;
                Say(TrafficEventKind.ClearedForTakeOff, a, a.End!.Designator);
                return true;
            }
        }
    }

    /// <summary>How far another on the runway is ahead of the place one lines up at, m.</summary>
    private static double Ahead(TrafficAircraft a, Rail rail, in RailPose at)
    {
        var from = rail.At(rail.GroundTo);
        double h = RailBuilder.Rad(a.End!.Heading);
        return (at.X - from.X) * Math.Sin(h) + (at.Y - from.Y) * Math.Cos(h);
    }

    private bool NobodyOn(int runway, TrafficAircraft? but, bool crossing)
    {
        for (int r = 0; r < _use.Length; r++)
        {
            if (crossing ? r != runway : !Map.Tied(runway, r)) continue;
            foreach (var (who, use) in _use[r]) if (who != but && !(crossing && use == Use.Cross)) return false;
        }
        return true;
    }

    private bool Done(TrafficAircraft a, Use use, int runway) => use switch
    {
        _ when a.Visits => false,   // a player's: Visit() ends it
        Use.Land => a.Rail == null || a.S >= a.Rail.Vacated,
        Use.Leave => a.Phase == TrafficPhase.Climb || a.Rail == null,
        _ => a.Rail == null || !a.Rail.Stops.Any(s => s.Kind == StopKind.Cross && s.Runway == runway && a.S > s.S - 60 && a.S < s.Clear),
    };

    /// <summary>
    /// Lets one that has stood waiting go before others when it is through long before they come: allowed when none of those it passes
    /// stands where it still has to roll, so the order keeps its promise.
    /// </summary>
    private void Overtake(double dt)
    {
        for (int k = 1; k < _movers.Count; k++)
        {
            var a = _movers[k];
            if (a.WaitsFor is not { } o || a.Blocked < 5 || a.LetPast.Contains(o.Number)) continue;
            int to = _movers.IndexOf(o);
            if (to < 0 || to >= k) continue;
            bool may = true;
            for (int i = to; i < k && may; i++) may = LetsPast(_movers[i], a);
            if (!may) { a.Blocked = 2; continue; }
            _movers.RemoveAt(k);
            _movers.Insert(to, a);
            // once for each pair: the two do not take turns at letting each other go
            a.LetPast.Add(o.Number);
            o.LetPast.Add(a.Number);
            (a.WaitsFor, a.Blocked) = (null, 0);
            Say(TrafficEventKind.Resume, a);
        }
    }

    private bool LetsPast(TrafficAircraft o, TrafficAircraft a)
    {
        // still leaving the runway, or cleared onto one: never held up
        if (o.Rail is not { } or || o.Phase is TrafficPhase.Approach or TrafficPhase.Rollout or TrafficPhase.LineUp || _use.Any(u => u.Any(x => x.Who == o))) return false;
        if (!_keep.TryGetValue((o.Number, a.Number), out var keep)) _keep[(o.Number, a.Number)] = keep = Compare(or, a.Rail!);
        int first = keep[a.Rail!.OutlineAt(a.S)];
        if (first == ushort.MaxValue) return true;
        double meet = or.GroundFrom + (first - 2) * Rail.Step;
        if (meet < o.S + o.V * o.V / 1.0 + 5) return false;
        if (Stuck(o)) return true;
        // where the two ways part again, for the one going first
        if (!_keep.TryGetValue((a.Number, o.Number), out var other)) _keep[(a.Number, o.Number)] = other = Compare(a.Rail!, or);
        double leaves = a.S;
        for (int i = a.Rail!.Outlines.Length - 1; i > a.Rail.OutlineAt(a.S); i--)
            if (keep[i] != ushort.MaxValue) { leaves = a.Rail.GroundFrom + i * Rail.Step; break; }
        return a.Rail.TimeBetween(a.S, leaves) + 15 < or.TimeBetween(o.S, meet) + (o.Phase is TrafficPhase.Push or TrafficPhase.Starting ? EngineStart : 0)
            || a.Blocked > 60 && !double.IsNaN(a.Rail.Vacated) && o.Leaving;
    }

    // ---- rolling ----------------------------------------------------------------------------------

    /// <summary>One step along the rail: towards the speed allowed, and never past the limit.</summary>
    private static void Advance(TrafficAircraft a, double limit, double dt, double brake)
    {
        var rail = a.Rail!;
        var (v, acc, dec) = rail.SpeedAt(a.S + a.V * dt);
        var part = rail.PartAt(a.S);
        if (part is RailPart.TaxiIn or RailPart.TaxiOut) v = Math.Min(v, Math.Max(v * a.Pace, 1.5));
        if (brake > 0) dec = brake;
        double want = v, left = limit - a.S;
        if (!double.IsInfinity(left)) want = left <= 0.02 ? 0 : Math.Min(want, Math.Sqrt(2 * Math.Min(dec, 0.6) * left));
        double end = rail.Length - a.S;
        if (end < 0.6 && part == RailPart.Dock) want = Math.Max(want, Math.Min(0.25, end / dt));
        double next = want > a.V ? Math.Min(want, a.V + acc * dt) : Math.Max(want, a.V - Math.Max(dec, 0.3) * 1.6 * dt);
        double ds = (a.V + next) / 2 * dt;
        if (ds > left && left >= 0 && a.V < 4) { ds = left; next = 0; }
        if (left < 0 && a.V < 0.5) { ds = 0; next = 0; }
        a.V = next;
        a.S = Math.Min(rail.Length, a.S + ds);
    }

    // ---- players and vehicles ---------------------------------------------------------------------

    /// <summary>The hardest an aircraft brakes on the ground, m/s².</summary>
    private const double Hardest = 6;

    private bool InTheWay(TrafficAircraft a, Rail rail, double ahead) => !double.IsInfinity(Meets(a, rail, ahead));

    /// <summary>How far it can roll until it would touch something, to a metre; infinite when nothing is so near ahead.</summary>
    private double Meets(TrafficAircraft a, Rail rail, double ahead)
    {
        if (_obstacles.Count + _aside.Count == 0) return double.PositiveInfinity;
        double to = Math.Min(a.S + ahead, rail.Length);
        for (double s = a.S; ; s = Math.Min(to, s + 6))
        {
            if (Touches(s))
            {
                while (s - 1 > a.S && Touches(s - 1)) s--;
                return s - a.S;
            }
            if (s >= to) return double.PositiveInfinity;
        }

        bool Touches(double s)
        {
            var p = rail.At(s);
            if (p.H > Clears) return false;
            var f = new Footprint(a.Frame, p.X, p.Y, p.Heading, 1);
            foreach (var o in _obstacles)
                if (o.Height < 12 && f.Touches(o.X, o.Y, o.Radius, o.Tall)) return true;
            return _aside.Count > 0 && Hulls(a, f);
        }
    }

    /// <summary>Higher than this over the ground it flies over whoever is there, m.</summary>
    private const double Clears = 8;

    /// <summary>Someone on a runway, or flying low over it or its approach.</summary>
    private bool RunwayObstructed(int runway, RunwayEnd end, SitePoint? but = null)
    {
        if (_obstacles.Count == 0) return false;
        var r = Map.Runways[runway];
        var far = AirfieldMap.Other(r, end);
        foreach (var o in _obstacles)
        {
            // a player who asks for the runway is not in their own way
            if (but is { } self && self.DistanceTo(new(o.X, o.Y)) < 30) continue;
            var (along, side) = AirfieldMap.On(end, far, new(o.X, o.Y));
            if (o.Height > 5 ? o.Height < 180 && along > -2500 && along < r.Length + 1500 && Math.Abs(side) < 250
                // on it, or a vehicle so near that a wing would meet it: who stands beside it closes nothing (#2916)
                : along > -60 && along < r.Length + 60 && Math.Abs(side) < r.Width / 2 + (o.Tall ? 12 : 3)) return true;
        }
        return false;
    }
}
