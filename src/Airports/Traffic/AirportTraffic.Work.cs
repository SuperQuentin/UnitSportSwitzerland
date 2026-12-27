using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;

namespace UnitSport.Airports.Traffic;

/// <summary>
/// Runways lent to the ploughs and the bird control (#3006). The controller finds the time: after those who are on the approach already, and it brings
/// nobody in, lines nobody up and lets nobody cross while they are there. One runway at a time, with a pause after it in which the traffic catches up,
/// and none while somebody is late already: so an arrival never waits so long that it goes elsewhere.
/// </summary>
public sealed partial class AirportTraffic
{
    /// <summary>After one is given back until the next is lent, for the ploughs and for the birds, s.</summary>
    private const double Rest = 780, RestBirds = 1500;
    /// <summary>Every so often the bird control goes round, s; after so long without a gap in the traffic it is given one; and after so long it is left out.</summary>
    public const double Rounds = 5400;
    private const double Asks = 1500, Never = 3000;
    /// <summary>While anybody is so late, s, no runway is lent.</summary>
    private const double Late = 420;
    /// <summary>From lining up until it is off the ground, s.</summary>
    private const double Rolls = 110;

    /// <summary>Set by who knows the world's weather and its sun: which snowfall the runways are to be cleared of (0: none), whether it is day.</summary>
    public long SnowDue { get => System.Threading.Volatile.Read(ref _snowDue); set => System.Threading.Volatile.Write(ref _snowDue, value); }
    private long _snowDue;
    public bool Daylight { get => _daylight; set => _daylight = value; }
    private volatile bool _daylight;
    /// <summary>Set for a check: bird control goes at once, and comes every few minutes.</summary>
    public bool Hasty { get; set; }

    private readonly List<RunwayWork> _works = [], _lent = [];
    private readonly Queue<(int Runway, int Turn, DateTime Asked)> _snow = new();
    private long _cleared, _round = long.MinValue;
    private DateTime _workLook;
    private int _workId;

    /// <summary>The runways lent since the last call.</summary>
    public List<RunwayWork> DrainWorks()
    {
        var l = new List<RunwayWork>(_lent);
        _lent.Clear();
        return l;
    }

    /// <summary>What is lent now or soon.</summary>
    public IReadOnlyList<RunwayWork> Works => _works;

    private static double Clock(DateTime t) => (t - DateTime.UnixEpoch).TotalSeconds;

    private void ForgetWorks()
    {
        _works.Clear();
        _lent.Clear();
        _snow.Clear();
        (_cleared, _round, _workLook) = (0, long.MinValue, default);
    }

    private void Work()
    {
        if (Now < _workLook) return;
        _workLook = Now.AddSeconds(5);
        double now = Clock(Now);
        _works.RemoveAll(w => now > w.Until + 1600);
        if (SnowDue is var due && due != 0 && due != _cleared)
        {
            _cleared = due;
            // the one they land on first; what is still to do from the time before stays where it is in the row
            foreach (int r in Enumerable.Range(0, Map.Runways.Count).OrderBy(r => r == Landing.Runway ? 0 : r == Leaving.Runway ? 1 : 2))
                for (int k = 0; k < RunwayWork.Pieces(Map.Runways[r].Length); k++)
                    if (!_snow.Any(s => s.Runway == r && s.Turn == k)) _snow.Enqueue((r, k, Now));
        }
        if (_works.Exists(w => now < w.Until)) return;
        while (_snow.TryPeek(out var old) && (Now - old.Asked).TotalHours > 3) _snow.Dequeue();
        if (_snow.TryPeek(out var next))
        {
            if (Rested(RunwayTask.Plough, Rest) && Lend(RunwayTask.Plough, next.Runway, next.Turn, true)) _snow.Dequeue();
            return;
        }
        double every = Hasty ? 900 : Rounds, at = now + (uint)FlightRules.Hash("birds " + _code) % Rounds;
        long round = (long)Math.Floor(at / every);
        double since = Hasty ? Asks : at - round * every;
        if (round == _round || !Daylight || since > Never || !Rested(RunwayTask.Birds, Hasty ? 60 : RestBirds)) return;
        int on = (int)(round % Map.Runways.Count);
        if (Lend(RunwayTask.Birds, on, (int)(round / Map.Runways.Count % 1000), since >= Asks)) _round = round;

        bool Rested(RunwayTask t, double rest) => !_works.Exists(w => now < w.Until + rest && (w.Task == t || t == RunwayTask.Plough));
    }

    /// <summary>Lends a runway from the first moment on when nobody is on the approach to it, or says no.</summary>
    /// <param name="shut">Even though somebody will have to wait for it.</param>
    private bool Lend(RunwayTask task, int runway, int turn, bool shut)
    {
        // whoever waits already goes first
        if (Waiting(5) || _due.Any(f => Now > f.Runway.AddSeconds(Late)) || _all.Any(a => !a.Aside && a.Departure is { } d && (a.Phase == TrafficPhase.Parked ? Now > d.Blocks.AddSeconds(Late) : a.Leaving && a.Phase < TrafficPhase.TakeOff && Now > d.Runway.AddSeconds(Late)))) return false;
        double takes = RunwayWork.Takes(task);
        DateTime first = Now.AddSeconds(RunwayWork.Lead(task)), from = first;
        for (bool moved = true; moved;)
        {
            moved = false;
            foreach (var a in _all)
                if (a.Phase is TrafficPhase.Approach or TrafficPhase.GoAround && Map.Tied(a.Runway, runway) && Meets(a.ThresholdAt, a.Rail!, from, from.AddSeconds(takes)))
                {
                    from = a.ThresholdAt.AddSeconds(Off(a.Rail!) + 1);
                    moved = true;
                }
        }
        if ((from - first).TotalSeconds > 600) return false;
        var until = from.AddSeconds(takes);
        if (!shut)
        {
            foreach (var f in _due) if (f.Runway > from.AddSeconds(-60) && f.Runway < until.AddSeconds(60)) return false;
            foreach (var f in Flights.Between(from.AddMinutes(-30), until.AddMinutes(30)))
                if (!f.Cancelled && f.Runway > from.AddSeconds(-60) && f.Runway < until.AddSeconds(30)) return false;
            if (_all.Any(a => a.Leaving && a.Phase < TrafficPhase.TakeOff && !a.Aside)) return false;
        }
        var w = new RunwayWork(++_workId, task, Map.Site.Runways.ToList().IndexOf(Map.Runways[runway]), turn, Clock(Now), Clock(from), Clock(until));
        _works.Add(w);
        _lent.Add(w);
        return true;
    }

    /// <summary>
    /// How long everybody has had to wait for a runway that was lent, minutes: whoever leaves has not been passed over by those who land, and goes before
    /// them only after that much more.
    /// </summary>
    private double Closed()
    {
        double now = Clock(Now);
        foreach (var w in _works) if (now > w.From && now < w.Until + 1500) return (Math.Min(now, w.Until) - w.From) / 60 + 2;
        return 0;
    }

    /// <summary>From over the threshold until it is well off the runway, s.</summary>
    private static double Off(Rail rail) => rail.TimeBetween(rail.Threshold, rail.Vacated) + 45;

    private static bool Meets(DateTime threshold, Rail rail, DateTime from, DateTime until) => threshold.AddSeconds(Off(rail)) > from && threshold < until.AddSeconds(30);

    /// <summary>Whether a landing over the threshold then would meet somebody at work on the runway.</summary>
    private bool AtWork(int runway, DateTime threshold, Rail rail)
    {
        foreach (var w in _works)
            if (Now < DateTime.UnixEpoch.AddSeconds(w.Until) && Map.Tied(IndexOf(w), runway) && Meets(threshold, rail, DateTime.UnixEpoch.AddSeconds(w.From), DateTime.UnixEpoch.AddSeconds(w.Until))) return true;
        return false;
    }

    /// <summary>Whether somebody works on a runway within the next seconds.</summary>
    private bool AtWork(int runway, double within, bool crossing = false)
    {
        double now = Clock(Now);
        foreach (var w in _works)
            if (now < w.Until && now + within > w.From && IndexOf(w) is var r && (crossing ? r == runway : Map.Tied(r, runway))) return true;
        return false;
    }

    private int IndexOf(in RunwayWork w)
    {
        var r = Map.Site.Runways[w.Runway];
        for (int i = 0; i < Map.Runways.Count; i++) if (Map.Runways[i] == r) return i;
        return -1;
    }
}
