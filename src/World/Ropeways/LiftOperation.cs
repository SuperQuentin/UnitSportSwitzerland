using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>What can be asked of a lift (#3383).</summary>
public enum LiftOrder : byte { Open, Close, Stop, Slow }

/// <summary>Why nobody may board a lift: closed by hand, out of its hours, or the wind.</summary>
public enum LiftWhy : byte { None, Hand, Hours, Wind }

/// <summary>What a server decides about its lifts (#3383): all off, a lift is open day and night and anybody may run it.</summary>
/// <param name="Hours">Lifts keep opening hours.</param>
/// <param name="Weather">Wind slows them and a storm closes them.</param>
/// <param name="AdminsOnly">Only an admin runs a lift from its control cabin.</param>
public readonly record struct LiftRules(bool Hours, bool Weather, bool AdminsOnly)
{
    public bool Any => Hours || Weather;
    public byte Wire => (byte)((Hours ? 1 : 0) | (Weather ? 2 : 0) | (AdminsOnly ? 4 : 0));
    public static LiftRules FromWire(byte b) => new((b & 1) != 0, (b & 2) != 0, (b & 4) != 0);
}

/// <summary>
/// A lift's opening hours and the wind it stands (#3383). Typical figures from general knowledge, not one resort's: ski
/// lifts run by day, a cable car, often a village's only way up, from early until late; chairs swing first and close first,
/// a drag lift's riders stand on the ground. Pure.
/// </summary>
public static class LiftTimes
{
    /// <summary>First and last boarding, hours of the day.</summary>
    public static (double From, double To) Hours(RopewayKind kind) => kind switch
    {
        RopewayKind.CableCar => (6.5, 22.5),
        RopewayKind.Gondola => (8.5, 17),
        _ => (8.5, 16.5),
    };

    public static bool OpenAt(RopewayKind kind, double hour)
    {
        var (from, to) = Hours(kind);
        return hour >= from && hour < to;
    }

    /// <summary>The gusts that close it, m/s at its top station.</summary>
    public static float ClosingGust(RopewayKind kind) => kind switch
    {
        RopewayKind.Chair => 17f,
        RopewayKind.Gondola => 19f,
        RopewayKind.CableCar => 23f,
        _ => 22f,
    };

    /// <summary>Of <see cref="ClosingGust"/>: where a lift slows down, and how far the gusts must drop before it speeds up or opens again.</summary>
    public const float SlowAt = 0.75f, FastAgainAt = 0.65f, OpenAgainAt = 0.88f;
}

/// <summary>
/// A lift's run with those it took over from (#3383). A run alone goes on at one rate before it begins
/// (<see cref="LiftRun.TimeAt"/>), but the lift may still be changing speed then: a second order within the ramp moved every
/// carrier by up to half a metre. So each peer keeps the old run until the new one's time, and for as long as somebody may be
/// aboard who left under it: who rides follows from the hour they left at (<see cref="LiftPeopleCrowd"/>). Who joins late is
/// told the same runs, in order.
/// </summary>
public sealed record LiftCourse(LiftRun Run, LiftWhy Why, LiftCourse? Before = null)
{
    /// <summary>
    /// Runs are kept for the longest ride there is, s of the lift's time, and this many at most, however often somebody presses
    /// stop and start. Past that the oldest goes, on every peer the same one: who left before it is then taken to have
    /// ridden without its stops, up to half an hour of the day earlier or later each, so a few who left in the
    /// morning or evening may change.
    /// </summary>
    public const double KeptFor = 1800;
    public const int Most = 24;

    /// <summary>When nobody boarded it last: whether the chairs on the line are empty. From the runs kept alone, so that who joined late has the same.</summary>
    public LiftGap Gap { get; } =
        // one found closed as somebody first came near stands still: nobody was ever on it
        Before == null && !Run.Open && Run.From <= 0 ? new LiftGap(double.NegativeInfinity, double.PositiveInfinity)
            : (Before?.Gap ?? LiftGap.None).Then(Before?.Run.Open ?? true, Run.Open, Run.Lift);

    /// <summary><paramref name="run"/> taking over from <paramref name="now"/> (null: a lift nobody touched), the same whenever a peer hears of it.</summary>
    public static LiftCourse After(LiftCourse? now, in LiftRun run, LiftWhy why) =>
        new(run, why, now?.Since(run.Lift - KeptFor, Most - 1)
            // its first change: before it, it ran as every lift does
            ?? (run.From >= 1 && Math.Abs(LiftRun.Normal.TimeAt(run.At) - run.Lift) < 1e-6 ? new LiftCourse(LiftRun.Normal, LiftWhy.None) : null));

    /// <summary>This course without the runs that were over before the lift's time <paramref name="lift"/>.</summary>
    private LiftCourse Since(double lift, int most) =>
        Before == null ? this : new(Run, Why, Run.Lift < lift || most <= 1 ? null : Before.Since(lift, most - 1));

    /// <summary>The runs it is made of, the oldest first: what to tell who joins.</summary>
    public IEnumerable<LiftCourse> History()
    {
        if (Before != null)
            foreach (var old in Before.History()) yield return old;
        yield return this;
    }

    /// <summary>The lift's own time at a simulation time.</summary>
    public double TimeAt(double sim) => At(sim).TimeAt(sim);
    public float RateAt(double sim) => At(sim).RateAt(sim);

    private LiftRun At(double sim)
    {
        var course = this;
        while (sim < course.Run.At && course.Before is { } before) course = before;
        return course.Run;
    }

    /// <summary>
    /// The simulation time at which the lift's own is <paramref name="lift"/>. Past a stop for a moment, as if it starts again by itself.
    /// </summary>
    public double SimAt(double lift)
    {
        var course = this;
        while (lift < course.Run.Lift && course.Before is { } before) course = before;
        var run = course.Run;
        double d = lift - run.Lift;
        // before the oldest run kept: at full speed. Its own rate then may be any, in the middle of a ramp
        if (d < 0) return run.At + d;
        double ramped = (run.From + run.To) / 2.0 * LiftRun.Ramp;
        if (d < ramped)
        {
            double a = (run.To - run.From) / LiftRun.Ramp;
            return run.At + (Math.Abs(a) < 1e-9 ? d / run.From : (Math.Sqrt(Math.Max(0, run.From * run.From + 2 * a * d)) - run.From) / a);
        }
        d -= ramped;
        if (run.To > 0.05f) return run.At + LiftRun.Ramp + d / run.To;
        // up to full speed again
        return run.At + LiftDesk.StopFor + (d < LiftRun.Ramp / 2 ? Math.Sqrt(2 * LiftRun.Ramp * d) : LiftRun.Ramp / 2 + d);
    }
}

/// <summary>
/// The deciding peer's book of one lift (#3383): what a player ordered, what the rules say, and the <see cref="LiftRun"/>
/// that follows. Pure: the service sends <see cref="Run"/> whenever a call here returns true.
/// <list type="bullet">
/// <item>Closed by hand stays closed until somebody opens it, whatever the hour.</item>
/// <item>Opened by hand while the hours or the wind close it, it is open until they would close it anew.</item>
/// <item>Closing never strands anybody: boarding ends at once, and it stops when whoever is aboard has arrived. A cabin is
/// walked into without asking (#2341): with somebody in one it runs on, and one stopped with somebody shut in runs again.</item>
/// <item>A stop lasts <see cref="StopFor"/> s, then the lift does whatever it should by then.</item>
/// </list>
/// </summary>
public sealed class LiftDesk(RopewayLine line)
{
    /// <summary>A change begins this much later, s: it has reached every peer by then.</summary>
    public const double Ahead = 1.0;
    /// <summary>A lift stopped with somebody perhaps aboard starts again by itself after this, s.</summary>
    public const double StopFor = 30;
    public const float SlowRate = 0.5f;

    /// <summary>The same lift, built again when its details arrived.</summary>
    public RopewayLine Line { get; set; } = line;
    public LiftRun Run { get; private set; } = LiftRun.Normal;

    private bool _handClosed, _handSlow;
    private bool _hours, _wind, _windy, _hoursWaived, _windWaived;
    private double? _emptyAt, _resumeAt;

    /// <summary>Whether it should be open, and why not.</summary>
    public LiftWhy Why => _handClosed ? LiftWhy.Hand : _hours && !_hoursWaived ? LiftWhy.Hours : _wind && !_windWaived ? LiftWhy.Wind : LiftWhy.None;
    public bool Open => Why == LiftWhy.None;
    private float Rate => _handSlow || _windy ? SlowRate : 1;

    /// <summary>A player's order. True when <see cref="Run"/> changed.</summary>
    public bool Order(LiftOrder order, double sim)
    {
        switch (order)
        {
            case LiftOrder.Open:
                _handClosed = _handSlow = false;
                _hoursWaived = _hours;
                _windWaived = _wind;
                if (_resumeAt == null) break;
                _resumeAt = null;
                Run = Run.Then(sim + Ahead, Rate, true);
                return true;
            case LiftOrder.Close: _handClosed = true; break;
            case LiftOrder.Slow: _handSlow = true; break;
            case LiftOrder.Stop:
                if (Run.To <= 0) return false;
                Run = Run.Then(sim + Ahead, 0, Run.Open);
                _emptyAt = null;
                _resumeAt = sim + Ahead + StopFor;
                return true;
        }
        return Follow(sim);
    }

    /// <summary>
    /// What the rules say now. True when <see cref="Run"/> changed.
    /// </summary>
    /// <param name="gust">The gusts at its top station, m/s.</param>
    /// <param name="unseen">Nobody has been near it yet: one that is closed already stands still.</param>
    public bool Judge(in LiftRules rules, double hour, float gust, double sim, bool unseen = false)
    {
        var kind = Line.Kind;
        float limit = LiftTimes.ClosingGust(kind);
        _hours = rules.Hours && !LiftTimes.OpenAt(kind, hour);
        _wind = rules.Weather && gust > limit * (_wind ? LiftTimes.OpenAgainAt : 1);
        _windy = rules.Weather && gust > limit * (_windy ? LiftTimes.FastAgainAt : LiftTimes.SlowAt);
        _hoursWaived &= _hours;
        _windWaived &= _wind;
        if (unseen && !Open && Run == LiftRun.Normal)
        {
            // a cable car's cabins stand at their stations
            Run = new LiftRun(sim, RopewayMotion.EmptyBy(Line, Run.TimeAt(sim)), 0, 0, false);
            return true;
        }
        return Follow(sim);
    }

    /// <summary>What is due by itself: a closed lift has emptied, a stopped one starts again. True when <see cref="Run"/> changed.</summary>
    /// <param name="aboard">Somebody is in one of its cabins.</param>
    /// <param name="shutIn">And that cabin's doors are shut.</param>
    public bool Tick(double sim, bool aboard = false, bool shutIn = false)
    {
        if (_resumeAt is { } resume && resume <= sim + Ahead)
        {
            _resumeAt = null;
            double at = Math.Max(Math.Max(resume, sim), Run.At);
            if (Open) Run = Run.Then(at, Rate, true);
            else Empty(at);
            return true;
        }
        if (_emptyAt is { } empty && empty <= sim + Ahead)
        {
            if (aboard)
            {
                double lift = Run.TimeAt(empty);
                _emptyAt = empty + (RopewayMotion.EmptyBy(Line, lift) - lift) / Run.To;
                return false;
            }
            _emptyAt = null;
            Run = Run.Then(Math.Max(empty, sim), 0, false);
            return true;
        }
        if (shutIn && !Open && _resumeAt == null && _emptyAt == null && Run.To <= 0 && sim >= Run.At + LiftRun.Ramp)
        {
            Empty(sim + Ahead);
            return true;
        }
        return false;
    }

    /// <summary>Brings the run to what the lift should do, if it does not already.</summary>
    private bool Follow(double sim)
    {
        double at = sim + Ahead;
        if (_resumeAt != null)
        {
            // stopped for a moment: only whether one may board changes
            if (Run.Open == Open) return false;
            Run = Run.Then(at, 0, Open);
            return true;
        }
        if (Open)
        {
            _emptyAt = null;
            if (Run.Open && Run.To == Rate) return false;
            Run = Run.Then(at, Rate, true);
            return true;
        }
        if (!Run.Open) return false;   // emptying, or stopped already
        Empty(at);
        return true;
    }

    private void Empty(double at)
    {
        float rate = Rate;
        Run = Run.Then(at, rate, false);
        double lift = Run.TimeAt(at + LiftRun.Ramp);
        _emptyAt = at + LiftRun.Ramp + (RopewayMotion.EmptyBy(Line, lift) - lift) / rate;
    }
}
