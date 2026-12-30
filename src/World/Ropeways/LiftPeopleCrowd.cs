using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// When nobody boarded a lift, in its own time (#3383): from the last closing to the opening after it. What left in between is empty.
/// </summary>
public readonly record struct LiftGap(double Shut, double Opened)
{
    public static readonly LiftGap None = new(double.PositiveInfinity, double.PositiveInfinity);

    /// <summary>Whether somebody boarded what left at <paramref name="time"/>.</summary>
    public bool Boards(double time) => time < Shut || time >= Opened;

    /// <summary>The gap once a run that is <paramref name="open"/> takes over at the lift's time <paramref name="time"/>.</summary>
    public LiftGap Then(bool wasOpen, bool open, double time) => wasOpen == open ? this : open ? this with { Opened = time } : new(time, double.PositiveInfinity);
}

/// <summary>Which hour of the day it was, or will be, when a lift's own time was something (#3383): through every stop and slow run since.</summary>
/// <param name="Course">How the lift ran.</param>
/// <param name="Sim">The simulation time now, s.</param>
/// <param name="Hour">The hour now.</param>
/// <param name="PerSecond">Hours that go by in a second.</param>
public readonly record struct LiftHours(LiftCourse Course, double Sim, double Hour, double PerSecond)
{
    /// <summary>The lift's time now.</summary>
    public double Lift => Course.TimeAt(Sim);

    public double At(double lift)
    {
        double hour = (Hour + (Course.SimAt(lift) - Sim) * PerSecond) % 24;
        return hour < 0 ? hour + 24 : hour;
    }
}

/// <summary>Waiting or on the way in the queue; past its front, at the gate and on the way to their mark; off at the top.</summary>
public enum LiftAct : byte { Wait, Walk, Load, Off }

/// <summary>Somebody at a lift's station at one moment (#3383).</summary>
/// <param name="Id">The same person's on every peer, and for as long as they are there.</param>
/// <param name="Gone">Metres walked, for the gait.</param>
/// <param name="Speed">m/s of the lift's own time: a stopped lift's people stand.</param>
public readonly record struct LiftPerson(ulong Id, LiftSpot Spot, LiftAct Act, float Gone, float Speed);

/// <summary>Somebody of the crowd aboard (#3383): on which carrier, in which place, and for how long, s of the lift's time.</summary>
public readonly record struct LiftRider(ulong Id, int Carrier, int Place, double Since);

/// <summary>
/// Who rides a lift and who waits for it (#3383, R8), all from the lift, its own time and the hour: every peer works out the
/// same people and nothing is sent. Whatever leaves the loading place has a number (<see cref="Trip"/>); a trip's riders are
/// drawn from that number, join the queue some trips before it and move up as others leave. From the queue's front they go to the
/// gates (<see cref="LiftLoading.Waits"/>), through them to their seat's mark, are picked up there, ride, and go off at the top. Pure.
/// </summary>
public sealed partial class LiftPeopleCrowd
{
    /// <summary>A walker's speed, m/s, and how far behind the pass gates they come from and leave to, m: well out of the station.</summary>
    public const float Pace = 1.2f, Off = 45f;
    /// <summary>Moving up takes this long, s; the first after an opening are at the gates this much later, s.</summary>
    private const double MoveUp = 1.8, Settle = 8;
    /// <summary>The next go up to the gates this much after those before them set off through, s.</summary>
    private const double StepUp = 0.6;
    /// <summary>Off at the top: how fast they go, on skis and on foot, m/s, how far past the end of the way off, m, and the longest it can take, s.</summary>
    public const float GlideOff = 2.6f, WalkOff = 1.5f, OffFar = 50f;
    public const double OffFor = 60;
    /// <summary>The most of a trip's riders that are drawn, and the most trips ahead anybody queues.</summary>
    public const int MostRiders = 12, MostAhead = 12;

    private readonly RopewayLine _line;
    private readonly LiftStationPlan _plan;
    private readonly double _first, _interval;
    /// <summary>How many trips ahead of their own people join the queue.</summary>
    private readonly int _ahead;
    private readonly float _walk;
    /// <summary>A hall's way in to behind the queue, and a chairlift's way off through a hall's door; null: straight on.</summary>
    private readonly LiftFootway? _in, _off;
    /// <summary>The lanes of the queue the crowd waits in.</summary>
    private int[] _lanes;
    private int QueuePlaces => _plan.Queue is { } q ? q.Places / q.Abreast * _lanes.Length : 0;
    /// <summary>Who waits behind a cabin's riders moves up so long after the first of them set off, s.</summary>
    private readonly double _behind;
    private readonly List<LiftPerson> _leaving = new();
    private double _leavingFrom = double.NaN;
    /// <summary>A chair's or a drag lift's loading place, null at a cabin's, and the top station.</summary>
    private readonly LiftLoading? _at;
    private readonly LiftStationPlan _top;
    /// <summary>
    /// Before their carrier takes them, s: how long the riders have left the queue's front, and set off through the gates; and how long the ride takes.
    /// </summary>
    private readonly double _lead, _go;
    public double Ride { get; }

    public LiftPeopleCrowd(RopewayLine line)
    {
        _line = line;
        _plan = LiftStationPlan.Of(line, false);
        _lanes = new int[_plan.Queue?.Abreast ?? 0];
        for (int i = 0; i < _lanes.Length; i++) _lanes[i] = i;
        _top = LiftStationPlan.Of(line, true);
        var p = line.Profile;
        _interval = p.Interval;
        if (LiftBoarding.Loads(line))
        {
            _at = LiftLoading.Of(line);
            _first = p.TimeAt(LiftBoarding.TakesAt(line, _at.Load));
            _go = _interval - (p.TimeAt(_at.Load + LiftBoarding.ClearPast) - _first);
            _lead = _at.Gated ? _go + _interval - StepUp : _go;
            Ride = p.TimeAt(_at.Unload) - _first;
        }
        Seats = Math.Clamp(line.Seats, 1, line.Cabin ? 200 : 8);
        if (_plan.Queue is not { } queue) return;
        // a hall nobody gets into has no people
        if (line.Closed(false) && (_in = LiftPeopleWays.In(_plan, Off)) == null) return;
        if (_at != null) Riders = Most(line.Kind, Seats);
        else if (line.Cabin && _plan.Loading.Count > 0 && _top.Unloading.Count > 0)
        {
            _cabin = Cabins(p, out _first, out _lead, out int riders);
            Riders = riders;
            Ride = _cabin.Off;
        }
        if (Riders == 0) return;
        if (_cabin == null && line.Closed(true))
        {
            _off = _top.Unloading.Count > 0 ? LiftPeopleWays.Out(_top, _top.Unloading[0].Stand, Off) : null;
            if (_off == null) { Riders = 0; return; }
        }
        _walk = (_in == null ? Off : _in.Length + 2 * LiftHall.RoundIt) + queue.Length;
        if (_cabin is { } cabin)
        {
            _behind = (Riders - 1) * cabin.Apart + 0.6;
            // a cable car's people come one after the other for the next one that takes them
            if (line.Shuttle) cabin.Spread = Math.Max(0, Math.Min(SpreadFor, _interval * (line.Only == null ? 1 : 2) - _behind - MoveUp));
        }
        // with every trip full the queue reaches back to most of its places
        _ahead = line.Shuttle ? 1 : Math.Clamp(((int)(QueuePlaces * 0.8f / Riders) - 1) * Every, 1, MostAhead);
    }

    /// <summary>Seats of a carrier, and the most of them the crowd takes.</summary>
    public int Seats { get; }
    public int Riders { get; }
    /// <summary>The crowd rides every so many-th carrier: on small ones every other, the one between is wholly free, so that two friends find two places.</summary>
    private int Every => !_line.Cabin && Seats < 4 ? 2 : 1;

    /// <summary>
    /// The most of a carrier's seats the crowd takes: two stay free on a chair for four or more, half of a cabin. Smaller chairs, bars and
    /// platters it fills, and leaves every other one free (<see cref="Every"/>).
    /// </summary>
    public static int Most(RopewayKind kind, int seats) => Math.Min(MostRiders, kind switch
    {
        RopewayKind.Gondola or RopewayKind.CableCar => Math.Max(1, seats / 2),
        _ => seats >= 4 ? seats - 2 : seats,
    });

    /// <summary>
    /// Where a station's attendant stands: by the control cabin, clear of its door, looking at where people get on or off. Never in a carrier's
    /// way, by a cabin's door, in the queue, before a hall's door or in its walls; null where there is no such place, or no way into the building.
    /// </summary>
    public static LiftSpot? Attendant(LiftStationPlan plan)
    {
        var berths = plan.Loading.Count > 0 ? plan.Loading : plan.Unloading;
        if (berths.Count == 0 || plan.Line.Closed(plan.Top) && plan.Hall == null) return null;
        var (door, look) = (plan.Booth.Door, berths[0].Stand);
        LiftSpot? best = null;
        float least = float.MaxValue;
        foreach (float aside in (ReadOnlySpan<float>)[1.1f, 1.5f, 2f, 2.6f, 3.4f])
            foreach (int way in (ReadOnlySpan<int>)[1, -1])
                foreach (float off in (ReadOnlySpan<float>)[0f, 0.7f, -0.7f, -1.4f])
                {
                    var at = door.Moved(-door.FaceUp * way * aside + door.FaceRight * off, door.FaceRight * way * aside + door.FaceUp * off);
                    // as near to the door as there is room, on the riders' side of it
                    float far = Apart(at, look), cost = aside * 3 + Math.Abs(off) + far * 0.5f;
                    if (cost >= least || far < Elbow || !Free(at)) continue;
                    (least, best) = (cost, at with { FaceRight = (look.Right - at.Right) / far, FaceUp = (look.Up - at.Up) / far });
                }
        return best;

        bool Free(in LiftSpot at)
        {
            var body = new LiftRect(at.Right, at.Up, at.Right, at.Up).Grown(AttendantHalf);
            if (plan.Booth.Area.Overlaps(body) || LiftStationParts.Swept(plan, body) || plan.Lane is { } lane && lane.Overlaps(body)) return false;
            if (plan.Queue is { } queue && queue.Area.Grown(0.1f).Overlaps(body)) return false;
            foreach (var b in plan.Loading) if (!Clear(b, at)) return false;
            foreach (var b in plan.Unloading) if (!Clear(b, at)) return false;
            if (plan.Line.Shuttle)
            {
                var (x0, x1, back, front) = plan.Portal;
                foreach (float x in (ReadOnlySpan<float>)[x0, x1])
                    foreach (float up in (ReadOnlySpan<float>)[back, front])
                        if (new LiftRect(x, up, x, up).Grown(0.45f).Overlaps(body)) return false;
            }
            if (plan.Hall is not { } hall) return true;
            var room = hall.Inside.Grown(-LiftHall.ColumnDeep);
            if (body.Right0 < room.Right0 || body.Right1 > room.Right1 || body.Up0 < room.Up0 || body.Up1 > room.Up1) return false;
            foreach (var d in hall.Doors)
                if (Apart(at, d.Sill.Moved(-d.Sill.FaceRight * d.Passage, -d.Sill.FaceUp * d.Passage)) < d.Width / 2 + LiftHall.RoundIt) return false;
            return true;
        }

        // nobody who gets on or off has to walk round them
        static bool Clear(LiftBerth berth, in LiftSpot at)
        {
            if (Apart(berth.Stand, at) < Elbow) return false;
            foreach (var seat in berth.Seats)
                if (Apart(seat, at) < Elbow) return false;
            return true;
        }
    }

    /// <summary>How wide an attendant is, half, and how near they are to where somebody gets on or off, m.</summary>
    public const float AttendantHalf = 0.35f, Elbow = 1.5f;

    /// <summary>
    /// How busy a lift is, 0 to 1. Skiers come from half past eight, most of the day it is as busy as it gets, and the last go up before
    /// it closes; a cable car, a village's way up, has some early and late too.
    /// </summary>
    public static float Busy(RopewayKind kind, double hour)
    {
        var (from, to) = LiftTimes.Hours(kind);
        double day = Math.Min(Ramp(hour - from, 1.5), Ramp(to - 0.25 - hour, 1.5));
        return (float)(kind switch
        {
            RopewayKind.CableCar => 0.6 * day,
            RopewayKind.Gondola => 0.8 * day,
            RopewayKind.RopeTow => 0.7 * day,
            _ => 0.85 * day,
        });

        static double Ramp(double x, double over) => Math.Clamp(x / over, 0, 1);
    }

    /// <summary>
    /// How busy it is for who leaves at <paramref name="hour"/> on a ride of <paramref name="rides"/> hours: as at the busiest hour of the ride. A
    /// game day is 24 minutes and a slow lift takes 8 of them, a third of the day: going by the hour they left, its upper half was
    /// empty until the afternoon. So it is full all along while it is busy at the bottom or was at the top, and a ride is one number, never two.
    /// </summary>
    public static float Busy(RopewayKind kind, double hour, double rides)
    {
        var (from, to) = LiftTimes.Hours(kind);
        // it rises to the middle of the day and falls from there
        double noon = (from + to - 0.25) / 2, until = noon - hour;
        until -= Math.Floor(until / 24) * 24;
        return until <= rides ? Busy(kind, noon) : Math.Max(Busy(kind, hour), Busy(kind, (hour + rides) % 24));
    }

    /// <summary>When trip <paramref name="trip"/> leaves the loading place, in the lift's time, and which carrier it is.</summary>
    public double Leaves(long trip) => _first + trip * _interval;
    public int CarrierOf(long trip) => (int)(((-trip) % _line.Profile.Count + _line.Profile.Count) % _line.Profile.Count);

    /// <summary>The trip that left last at <paramref name="time"/>.</summary>
    public long Trip(double time) => (long)Math.Floor((time - _first) / _interval);

    /// <summary>The seats the crowd has on a trip, a bit each from the left: none on one that left while the lift was closed.</summary>
    public uint SeatsOf(long trip, in LiftHours hours)
    {
        int n = RidersOf(trip, hours);
        return n == 0 ? 0 : Row(trip, n);
    }

    private uint Row(long trip, int n)
    {
        // side by side from one end, so that friends find the free ones together
        uint row = n >= 32 ? uint.MaxValue : (1u << n) - 1;
        return (Mix(trip, 97) & 1) == 0 ? row : row << Math.Min(Seats, 32) - n;
    }

    /// <summary>How many of the crowd ride a trip.</summary>
    public int RidersOf(long trip, in LiftHours hours) => RidersOf(trip, hours, hours.Course.Gap);

    private int RidersOf(long trip, in LiftHours hours, in LiftGap gap)
    {
        double leaves = Leaves(trip);
        // after an opening the first need the time to walk up
        // (a cabin still takes whoever has left its queue already)
        if (leaves - (_cabin == null ? 0 : _lead) >= gap.Shut && leaves < gap.Opened + _walk / Pace + Settle + _lead + (_cabin?.Spread ?? 0)) return 0;
        return Drawn(trip, hours);
    }

    /// <summary>What was worked out for a trip, until the lift ran otherwise or somebody set the clock.</summary>
    private readonly (long Trip, int Riders)[] _drawn = new (long, int)[256];
    private LiftCourse? _drawnFor;
    private double _drawnAt = double.NaN;

    /// <summary>How many would ride it if the lift never closed.</summary>
    private int Drawn(long trip, in LiftHours hours)
    {
        if (Every == 2 && (trip & 1) != 0) return 0;
        if (_cabin is { } cabin && !cabin.Reaches(TrackOf(trip))) return 0;   // that cabin runs shut, or nobody gets to it
        // which hour a simulation second is, the same as long as nobody sets it
        double midnight = hours.Hour - hours.Sim * hours.PerSecond;
        midnight -= Math.Floor(midnight / 24) * 24;
        if (!ReferenceEquals(_drawnFor, hours.Course) || !(Math.Abs(midnight - _drawnAt) < 0.002))
        {
            Array.Fill(_drawn, (long.MinValue, 0));
            (_drawnFor, _drawnAt) = (hours.Course, midnight);
        }
        ref var kept = ref _drawn[(int)(trip & 255)];
        if (kept.Trip != trip) kept = (trip, Draw(trip, hours));
        return kept.Riders;
    }

    private int Draw(long trip, in LiftHours hours)
    {
        float busy = Busy(_line.Kind, hours.At(Leaves(trip)), Ride * hours.PerSecond);   // (its usual ride, however long a stop makes it)
        int n = 0;
        for (int i = 0; i < Riders; i++)
            if (Mix(trip, i) % 10000 < busy * 10000) n++;
        return n;
    }

    /// <summary>A rider's number: the chair's own, in its last byte which of its riders, and in the one before what <see cref="LookOf"/> counts from (<see cref="LiftPerson.Id"/>).</summary>
    public ulong IdOf(long trip, int rider)
    {
        long run = Every == 2 ? trip >> 1 : trip;
        // everybody in the order they come, one left out now and then: or the same would always ride together
        long first = run * Riders + run / Mixed + (long)(Mix(0, 201) % LooksRound);
        return Mix(trip, 200) & ~0xFFFFUL | (ulong)((first % LooksRound + LooksRound) % LooksRound) << 8 | (uint)rider;
    }

    /// <summary>What every number of looks goes into (<see cref="LiftPeopleLooks.Skiers"/>, <see cref="LiftPeopleLooks.Walkers"/>), and after how many chairs one look is left out.</summary>
    private const int LooksRound = 24, Mixed = 5;

    /// <summary>Which of <paramref name="looks"/> somebody has: whoever comes within the next eight, or six of the walkers, has another.</summary>
    public static int LookOf(ulong id, int looks) => (int)(((id >> 8 & 0xFF) + (id & 0xFF)) * 5 % (ulong)looks);

    /// <summary>
    /// Whoever waits, walks up or, once the lift has closed, walks away at its time now.
    /// </summary>
    public void Queue(in LiftHours hours, List<LiftPerson> to)
    {
        to.Clear();
        if (_plan.Queue == null || Riders == 0) return;
        var gap = hours.Course.Gap;
        double time = hours.Lift;
        Waiting(time, hours, gap, to);
        double since = time - gap.Shut;
        if (since < 0 || since > (_walk + 20) / Pace + 6) return;
        if (_leavingFrom != gap.Shut)
        {
            // who stood there as it closed
            _leavingFrom = gap.Shut;
            Waiting(gap.Shut, hours, LiftGap.None, _leaving, loads: _cabin == null);
        }
        foreach (var p in _leaving)
        {
            // not all at once
            double walked = (since - (p.Id >> 20) % 3000 / 1000.0 - (p.Id & 0xFF) % 4 * 0.8) * Pace;
            if (walked <= 0) { to.Add(p with { Act = LiftAct.Wait, Speed = 0 }); continue; }
            if (Away(p, (float)walked) is { } spot) to.Add(new LiftPerson(p.Id, spot, LiftAct.Walk, (float)walked, Pace));
        }
    }

    private void Waiting(double time, in LiftHours hours, in LiftGap gap, List<LiftPerson> to, bool loads = true)
    {
        to.Clear();
        for (long trip = Trip(time) + 1; loads && trip <= Trip(time + _lead); trip++) Load(trip, time, hours, gap, to);
        // the queue is what leaves its front, so long before the carrier takes them
        time += _lead;
        long next = Trip(time) + 1;
        long last = next + _ahead + (long)Math.Ceiling((_walk / Pace + (_cabin?.Spread ?? 0)) / _interval);
        for (long trip = next; trip <= last; trip++)
        {
            int riders = RidersOf(trip, hours, gap);
            if (riders == 0) continue;
            if (_line.Shuttle)
            {
                for (int i = 0; i < riders; i++)
                {
                    // one after the other, each to the place they will leave from
                    double comes = Leaves(trip) - _cabin!.Spread * (1 - (i + (Mix(trip, 500 + i) & 255) / 256.0) / Riders);
                    float togo = (float)((comes - time) * Pace);
                    if (togo >= _walk) continue;
                    to.Add(togo > 0 ? new LiftPerson(IdOf(trip, i), Coming(trip, Front(trip, i), togo, i), LiftAct.Walk, _walk - togo, Pace) : new LiftPerson(IdOf(trip, i), Front(trip, i), LiftAct.Wait, 0, 0));
                }
                continue;
            }
            // in the queue once so many trips are left to go
            double joins = Leaves(trip - _ahead);
            if (joins >= time)
            {
                float left = (float)((joins - time) * Pace);
                if (left >= _walk) continue;
                for (int i = 0; i < riders; i++)
                    to.Add(new LiftPerson(IdOf(trip, i), Coming(trip, Place(trip, i, joins, hours, gap).Spot, left, i), LiftAct.Walk, _walk - left, Pace));
                continue;
            }
            for (int i = 0; i < riders; i++)
            {
                var (spot, gone, speed) = Place(trip, i, time, hours, gap);
                to.Add(new LiftPerson(IdOf(trip, i), spot, speed > 0.05f ? LiftAct.Walk : LiftAct.Wait, gone, speed));
            }
        }
    }

    /// <summary>The seat of a trip's <paramref name="rider"/>-th, from the left.</summary>
    private static int PlaceOf(uint seats, int rider)
    {
        for (; rider > 0; rider--) seats &= seats - 1;
        return System.Numerics.BitOperations.TrailingZeroCount(seats);
    }

    /// <summary>A trip's riders past the queue's front: up to the gates, there until they open, and to the marks where the carrier takes them.</summary>
    private void Load(long trip, double time, in LiftHours hours, in LiftGap gap, List<LiftPerson> to)
    {
        if (_cabin != null) { LoadCabin(trip, time, hours, gap, to); return; }
        int riders = RidersOf(trip, hours, gap);
        if (riders == 0 || _at is not { } at) return;
        uint seats = Row(trip, riders);
        double left = Leaves(trip) - time;
        for (int i = 0; i < riders; i++)
        {
            int place = PlaceOf(seats, i);
            LiftSpot front = Waits(Lane(trip, i), i / _plan.Queue!.Abreast), wait = at.Gated ? at.Waits[place] : front, mark = MarkOf(place);
            if (left > _go) to.Add(Walking(IdOf(trip, i), front, wait, _lead - left, (_lead - _go) * 0.9, Pace));
            else to.Add(Walking(IdOf(trip, i), wait, mark, _go - left - 0.15 * (i % 3), _go * 0.8 - 0.3, LiftBoarding.Walk));
        }
    }

    /// <summary>Where a place's rider is picked up, in the bottom station's frame.</summary>
    public LiftSpot MarkOf(int place) => new(LiftBoarding.Across(_line, place), _at!.Load, 0, 0, 1);

    /// <summary>On the way from one place to the next for <paramref name="since"/> s, at <paramref name="pace"/>, faster where it must be done in <paramref name="within"/> s.</summary>
    private static LiftPerson Walking(ulong id, in LiftSpot from, in LiftSpot to, double since, double within, float pace)
    {
        float far = Apart(from, to);
        double takes = Math.Min(far / pace, Math.Max(within, 0.1));
        if (since <= 0) return new LiftPerson(id, from, LiftAct.Load, 0, 0);
        if (since >= takes) return new LiftPerson(id, to, LiftAct.Load, far, 0);
        float x = (float)(since / takes);
        return new LiftPerson(id, Between(from, to, x), LiftAct.Load, far * x, (float)(far / takes));
    }

    /// <summary>Whoever is aboard now, the last to leave first.</summary>
    public void Aboard(in LiftHours hours, List<LiftRider> to)
    {
        to.Clear();
        if (_at == null) return;
        double time = hours.Lift;
        for (long trip = Trip(time); time - Leaves(trip) < Ride; trip--)
        {
            int riders = RidersOf(trip, hours);
            if (riders == 0) continue;
            uint seats = Row(trip, riders);
            for (int i = 0; i < riders; i++) to.Add(new LiftRider(IdOf(trip, i), CarrierOf(trip), PlaceOf(seats, i), time - Leaves(trip)));
        }
    }

    /// <summary>
    /// Whoever got off at the top a moment ago, in the top station's frame: straight on, down the way off, and out of sight. By the seconds that went
    /// by, not by the lift's: they go on when it stops.
    /// </summary>
    public void Leaving(in LiftHours hours, bool skis, List<LiftPerson> to)
    {
        to.Clear();
        if (_cabin != null) { LeavingCabin(hours, to); return; }
        if (_at == null || _top.Exit is not { } exit) return;
        float v0 = (float)_line.Profile.StationSpeed, v1 = skis ? GlideOff : WalkOff;
        long last = Trip(hours.Lift - Ride);
        for (long trip = last; trip > last - 40; trip--)
        {
            double off = Leaves(trip) + Ride, since = hours.Sim - hours.Course.SimAt(off);
            if (since > OffFor) return;
            int riders = RidersOf(trip, hours);
            uint seats = Row(trip, riders);
            for (int i = 0; i < riders; i++)
            {
                float across = LiftBoarding.Across(_line, PlaceOf(seats, i));
                float gone = (float)(v1 * since + (v0 - v1) * (1 - Math.Exp(-2 * since)) / 2);
                if ((_off is { } off_ ? OutOn(off_, new LiftSpot(across, _at.Unload - _line.Length, 0, 0, 1), gone, i % 3 - 1) : OffAt(exit, across, gone)) is { } spot)
                    to.Add(new LiftPerson(IdOf(trip, i), spot, LiftAct.Off, gone, (float)(v1 + (v0 - v1) * Math.Exp(-2 * since))));
            }
        }
    }

    /// <summary>A place on the way off: up the line to where it begins, round to it where it is to one side, and down it; null when well past.</summary>
    private LiftSpot? OffAt(LiftExit exit, float across, float gone)
    {
        var from = new LiftSpot(across, _at!.Unload - _line.Length, 0, 0, 1);
        var start = exit.Start;
        // side by side as they sat, over the way's width
        float side = Math.Clamp(across, -exit.Width / 2 + 0.3f, exit.Width / 2 - 0.3f);
        bool ahead = Math.Abs(start.FaceUp) > 0.5f;
        var turn = ahead ? new LiftSpot(side, start.Up, 0, 0, 1) : new LiftSpot(across, start.Up - side * start.FaceRight, 0, 0, 1);
        float first = Apart(from, turn);
        if (gone < first) return Between(from, turn, gone / first) with { FaceRight = (turn.Right - from.Right) / first, FaceUp = (turn.Up - from.Up) / first };
        gone -= first;
        if (gone > exit.Length + OffFar) return null;
        return new LiftSpot(turn.Right + start.FaceRight * gone, turn.Up + start.FaceUp * gone, 0, start.FaceRight, start.FaceUp);
    }

    /// <summary>
    /// The places the crowd has on a carrier, a bit each, on the trip on which it takes its riders next: what a player is not given
    /// (<see cref="LiftSeats"/>).
    /// </summary>
    public uint TakenOn(int carrier, in LiftHours hours)
    {
        // one that is just there still is this trip's
        long trip = Trip(hours.Lift - Math.Min(1.5, _interval * 0.4)) + 1;
        int count = _line.Profile.Count;
        for (int i = 0; i < count; i++)
            if (CarrierOf(trip + i) == carrier) return SeatsOf(trip + i, hours);
        return 0;
    }

    /// <summary>Where somebody stands in the queue at <paramref name="time"/>, moving up after a trip that left.</summary>
    private (LiftSpot Spot, float Gone, float Speed) Place(long trip, int rider, double time, in LiftHours hours, in LiftGap gap)
    {
        long gone = Trip(time);
        // one keeps one's lane and only ever goes straight on: behind whoever is before in it
        int abreast = _lanes.Length, lane = Lane(trip, rider), row = rider / abreast;
        for (long t = gone + 1; t < trip; t++) row += InLane(t, RidersOf(t, hours, gap));
        LiftSpot now = Waits(lane, row);
        int left = InLane(gone, RidersOf(gone, hours, gap));
        double over = _cabin == null ? Math.Min(MoveUp, _interval * 0.8) : Math.Clamp(_interval - _behind - 0.1, 0.5, MoveUp), part = (time - Leaves(gone) - _behind) / over;
        if (left == 0 || part >= 1) return (now, 0, 0);
        var was = Waits(lane, row + left);
        if (part <= 0) return (was, 0, 0);
        float x = (float)Math.Clamp(part, 0, 1), far = Apart(was, now);
        return (Between(was, now, x), x * far, (float)(far / over));

        // how many of a trip's riders wait in that lane
        int InLane(long t, int riders)
        {
            int first = lane - Lane(t, 0);
            if (first < 0) first += abreast;
            return riders <= first ? 0 : (riders - first - 1) / abreast + 1;
        }
    }

    /// <summary>The lane of the queue a trip's <paramref name="rider"/>-th waits in: the lanes take turns, so that they are about as long.</summary>
    private int Lane(long trip, int rider)
    {
        int abreast = _lanes.Length;
        // (where every other carrier stays free, those that do not)
        return (int)((((Every == 2 ? trip >> 1 : trip) * Riders + rider) % abreast + abreast) % abreast);
    }

    private LiftSpot Waits(int lane, int row) => _plan.Queue!.At(row * _plan.Queue.Abreast + _lanes[lane]);

    /// <summary>On the way in, <paramref name="left"/> m before their place: straight up behind the pass gates, through one, to it.</summary>
    private LiftSpot Coming(long trip, in LiftSpot place, float left, int rider)
    {
        var gate = Gate(Mix(trip, 300 + rider));
        float inside = Apart(gate, place);
        if (left < inside) return Between(gate, place, 1 - left / inside);
        if (_in is { } way)
        {
            // from the door round the rails to the back of the queue
            float aside = (rider % 3 - 1) * 0.1f, over = Apart(way.At(way.Length, aside), gate);
            left -= inside;
            return left < over ? Between(way.At(way.Length, aside), gate, 1 - left / over) : way.At(Math.Max(0, way.Length - left + over), aside);
        }
        return gate.Moved(-gate.FaceRight * (left - inside), -gate.FaceUp * (left - inside));
    }

    /// <summary>On the way out after a closing; null once well away.</summary>
    private LiftSpot? Away(in LiftPerson p, float walked)
    {
        var gate = Gate((p.Id >> 8) + (p.Id & 0xFF));
        if (_in is { } way && !_plan.Queue!.Area.Grown(0.1f).Contains(p.Spot.Right, p.Spot.Up))
            return Back(way.Nearest(p.Spot) - walked);
        // who was still outside the gates turns round where they are
        float outside = (gate.Right - p.Spot.Right) * gate.FaceRight + (gate.Up - p.Spot.Up) * gate.FaceUp;
        if (outside >= 0)
            return outside + walked > Off ? null : p.Spot.Moved(-gate.FaceRight * walked, -gate.FaceUp * walked) with { FaceRight = -gate.FaceRight, FaceUp = -gate.FaceUp };
        float inside = Apart(p.Spot, gate);
        if (walked < inside) return Between(p.Spot, gate, walked / inside);
        walked -= inside;
        if (_in is { } out_)
        {
            float over = Apart(gate, out_.Last);
            return walked < over ? Between(gate, out_.Last, walked / over) : Back(out_.Length - walked + over);
        }
        return walked > Off ? null : gate.Moved(-gate.FaceRight * walked, -gate.FaceUp * walked) with { FaceRight = -gate.FaceRight, FaceUp = -gate.FaceUp };
    }

    /// <summary>On a hall's way in, going out; null once at its beginning.</summary>
    private LiftSpot? Back(float d) => d <= 0 ? null : _in!.At(d) is var s ? s with { FaceRight = -s.FaceRight, FaceUp = -s.FaceUp } : null;

    /// <summary>A pass gate, or without any the queue's back end, facing into it.</summary>
    private LiftSpot Gate(ulong pick)
    {
        if (_plan.PassGates.Count > 0) return _plan.PassGates[(int)(pick % (ulong)_plan.PassGates.Count)];
        var queue = _plan.Queue!;
        return queue.Back(queue.Length, ((pick & 3) - 1.5f) * 0.4f);
    }

    private static float Apart(in LiftSpot a, in LiftSpot b) => MathF.Sqrt((a.Right - b.Right) * (a.Right - b.Right) + (a.Up - b.Up) * (a.Up - b.Up));

    /// <summary>Part of the way from one place to another, facing there; at the other place, facing as one does in it.</summary>
    private static LiftSpot Between(in LiftSpot a, in LiftSpot b, float x)
    {
        float far = Apart(a, b);
        if (far < 0.05f || x >= 1) return b;
        return new LiftSpot(a.Right + (b.Right - a.Right) * x, a.Up + (b.Up - a.Up) * x, a.Y + (b.Y - a.Y) * x, (b.Right - a.Right) / far, (b.Up - a.Up) / far);
    }

    /// <summary>A number of this lift's, a trip's and a purpose's: the same on every machine.</summary>
    private ulong Mix(long trip, int salt)
    {
        ulong z = (ulong)(uint)_line.Id * 0x9E3779B97F4A7C15UL ^ (ulong)trip * 0xBF58476D1CE4E5B9UL ^ (ulong)(uint)salt * 0x94D049BB133111EBUL;
        z = (z ^ z >> 30) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ z >> 27) * 0x94D049BB133111EBUL;
        return z ^ z >> 31;
    }
}
