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

public enum LiftAct : byte { Wait, Walk }

/// <summary>Somebody at a lift's station at one moment (#3383).</summary>
/// <param name="Id">The same person's on every peer, and for as long as they are there.</param>
/// <param name="Gone">Metres walked, for the gait.</param>
/// <param name="Speed">m/s of the lift's own time: a stopped lift's people stand.</param>
public readonly record struct LiftPerson(ulong Id, LiftSpot Spot, LiftAct Act, float Gone, float Speed);

/// <summary>
/// Who rides a lift and who waits for it (#3383, R8), all from the lift, its own time and the hour: every peer works out the
/// same people and nothing is sent. Whatever leaves the loading place has a number (<see cref="Trip"/>); a trip's riders are
/// drawn from that number, join the queue some trips before it and move up as others leave. Pure.
/// </summary>
public sealed class LiftPeopleCrowd
{
    /// <summary>A walker's speed, m/s, and how far behind the pass gates they come from and leave to, m: well out of the station.</summary>
    public const float Pace = 1.2f, Off = 45f;
    /// <summary>Moving up takes this long, s; the first after an opening are at the gates this much later, s.</summary>
    private const double MoveUp = 1.8, Settle = 8;
    /// <summary>The most of a trip's riders that are drawn, and the most trips ahead anybody queues.</summary>
    public const int MostRiders = 12, MostAhead = 12;

    private readonly RopewayLine _line;
    private readonly LiftStationPlan _plan;
    private readonly double _first, _interval;
    /// <summary>How many trips ahead of their own people join the queue.</summary>
    private readonly int _ahead;
    private readonly float _walk;
    private readonly List<LiftPerson> _leaving = new();
    private double _leavingFrom = double.NaN;

    public LiftPeopleCrowd(RopewayLine line, bool top = false)
    {
        _line = line;
        _plan = LiftStationPlan.Of(line, top);
        double q = _plan.Loading.Count > 0 ? _plan.Loading[0].Q : 0;
        (_first, _interval) = (line.Profile.TimeAt(q), line.Profile.Interval);
        Seats = Math.Clamp(line.Seats, 1, line.Cabin ? 200 : 8);
        Riders = Most(line.Kind, Seats);
        if (_plan.Queue is not { } queue) return;
        // with every trip full the queue reaches back to most of its places
        _ahead = Math.Clamp((int)(queue.Places * 0.8f / Riders) - 1, 1, MostAhead);
        _walk = Off + queue.Length;
    }

    /// <summary>Seats of a carrier, and the most of them the crowd takes.</summary>
    public int Seats { get; }
    public int Riders { get; }

    /// <summary>
    /// The most of a carrier's seats the crowd takes: two stay free on a chair for four or more, one on a smaller one, half of a cabin.
    /// Where there is only one seat, every other carrier stays free (<see cref="RidersOf"/>).
    /// </summary>
    public static int Most(RopewayKind kind, int seats) => Math.Min(MostRiders, kind switch
    {
        RopewayKind.Gondola or RopewayKind.CableCar => Math.Max(1, seats / 2),
        _ => seats >= 4 ? seats - 2 : Math.Max(1, seats - 1),
    });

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

    /// <summary>When trip <paramref name="trip"/> leaves the loading place, in the lift's time, and which carrier it is.</summary>
    public double Leaves(long trip) => _first + trip * _interval;
    public int CarrierOf(long trip) => (int)(((-trip) % _line.Profile.Count + _line.Profile.Count) % _line.Profile.Count);

    /// <summary>The trip that left last at <paramref name="time"/>.</summary>
    public long Trip(double time) => (long)Math.Floor((time - _first) / _interval);

    /// <summary>The seats the crowd has on a trip, a bit each from the left: none on one that left while the lift was closed.</summary>
    public uint SeatsOf(long trip, in LiftHours hours)
    {
        int n = RidersOf(trip, hours);
        if (n == 0) return 0;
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
        if (leaves >= gap.Shut && leaves < gap.Opened + _walk / Pace + Settle) return 0;
        return Drawn(trip, hours);
    }

    /// <summary>How many would ride it if the lift never closed.</summary>
    private int Drawn(long trip, in LiftHours hours)
    {
        if (Seats == 1 && (trip & 1) != 0) return 0;
        float busy = Busy(_line.Kind, hours.At(Leaves(trip)));
        int n = 0;
        for (int i = 0; i < Riders; i++)
            if (Mix(trip, i) % 10000 < busy * 10000) n++;
        return n;
    }

    /// <summary>A rider's number: the chair's own, and in the last byte which of its riders (<see cref="LiftPerson.Id"/>).</summary>
    public ulong IdOf(long trip, int rider) => Mix(trip, 200) & ~0xFFUL | (uint)rider;

    /// <summary>Which of <paramref name="looks"/> somebody has: those of one chair, who stand side by side, each another.</summary>
    public static int LookOf(ulong id, int looks) => (int)(((id >> 8) + (id & 0xFF)) % (ulong)looks);

    /// <summary>
    /// Whoever waits, walks up or, once the lift has closed, walks away at its time now.
    /// </summary>
    public void Queue(in LiftHours hours, List<LiftPerson> to)
    {
        to.Clear();
        if (_plan.Queue == null) return;
        var gap = hours.Course.Gap;
        double time = hours.Lift;
        Waiting(time, hours, gap, to);
        double since = time - gap.Shut;
        if (since < 0 || since > (_walk + 20) / Pace + 6) return;
        if (_leavingFrom != gap.Shut)
        {
            // who stood there as it closed
            _leavingFrom = gap.Shut;
            Waiting(gap.Shut, hours, LiftGap.None, _leaving);
        }
        foreach (var p in _leaving)
        {
            // not all at once
            double walked = (since - (p.Id >> 20) % 4000 / 1000.0) * Pace;
            if (walked <= 0) { to.Add(p with { Act = LiftAct.Wait, Speed = 0 }); continue; }
            if (Away(p, (float)walked) is { } spot) to.Add(new LiftPerson(p.Id, spot, LiftAct.Walk, (float)walked, Pace));
        }
    }

    private void Waiting(double time, in LiftHours hours, in LiftGap gap, List<LiftPerson> to)
    {
        to.Clear();
        long next = Trip(time) + 1;
        long last = next + _ahead + (long)Math.Ceiling(_walk / Pace / _interval);
        for (long trip = next; trip <= last; trip++)
        {
            int riders = RidersOf(trip, hours, gap);
            if (riders == 0) continue;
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

    /// <summary>Where somebody stands in the queue at <paramref name="time"/>, moving up after a trip that left.</summary>
    private (LiftSpot Spot, float Gone, float Speed) Place(long trip, int rider, double time, in LiftHours hours, in LiftGap gap)
    {
        long gone = Trip(time);
        int before = rider;
        for (long t = gone + 1; t < trip; t++) before += RidersOf(t, hours, gap);
        var queue = _plan.Queue!;
        LiftSpot now = queue.At(before);
        int left = RidersOf(gone, hours, gap);
        double over = Math.Min(MoveUp, _interval * 0.8), part = (time - Leaves(gone)) / over;
        if (left == 0 || part >= 1) return (now, 0, 0);
        var was = queue.At(before + left);
        float x = (float)Math.Clamp(part, 0, 1), far = Apart(was, now);
        return (Between(was, now, x), x * far, (float)(far / over));
    }

    /// <summary>On the way in, <paramref name="left"/> m before their place: straight up behind the pass gates, through one, to it.</summary>
    private LiftSpot Coming(long trip, in LiftSpot place, float left, int rider)
    {
        var gate = Gate(Mix(trip, 300 + rider));
        float inside = Apart(gate, place);
        if (left < inside) return Between(gate, place, 1 - left / inside);
        return gate.Moved(-gate.FaceRight * (left - inside), -gate.FaceUp * (left - inside));
    }

    /// <summary>On the way out after a closing; null once well away.</summary>
    private LiftSpot? Away(in LiftPerson p, float walked)
    {
        var gate = Gate(p.Id >> 8);
        // who was still outside the gates turns round where they are
        float outside = (gate.Right - p.Spot.Right) * gate.FaceRight + (gate.Up - p.Spot.Up) * gate.FaceUp;
        if (outside >= 0)
            return outside + walked > Off ? null : p.Spot.Moved(-gate.FaceRight * walked, -gate.FaceUp * walked) with { FaceRight = -gate.FaceRight, FaceUp = -gate.FaceUp };
        float inside = Apart(p.Spot, gate);
        if (walked < inside) return Between(p.Spot, gate, walked / inside);
        walked -= inside;
        return walked > Off ? null : gate.Moved(-gate.FaceRight * walked, -gate.FaceUp * walked) with { FaceRight = -gate.FaceRight, FaceUp = -gate.FaceUp };
    }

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
