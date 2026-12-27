using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>What a player who flies may ask the controller for.</summary>
public enum VisitorAsk : byte { Start, Taxi, TakeOff, Land }

/// <summary>A player's aircraft near the airport, in site metres; <paramref name="H"/> above the ground. <paramref name="Number"/>: 60001 and up.</summary>
public readonly record struct Visitor(int Number, string Callsign, double X, double Y, double H, double Speed);

/// <summary>
/// The players who fly there themselves (#2642): they are on no rail and may do as they like, as before. Who asks is answered, and given
/// the runway between two flights: it is then held for them as for any other, until they have used it or let it go.
/// </summary>
public sealed partial class AirportTraffic
{
    public const int FirstVisitor = 60001;
    /// <summary>A take-off not begun by then, a landing not made by then: the runway is needed, s.</summary>
    private const double UseIt = 150, LandIt = 420;
    /// <summary>Waiting longer than this, new arrivals leave them room, s; and for how long they do.</summary>
    private const double Patient = 90, Courtesy = 240;
    /// <summary>A landing asked for and not come to by then is no longer waited for, s: enough from 28 km at 40 m/s.</summary>
    private const double Expected = 720;
    /// <summary>So much farther off than they had come, and than the circuit, one is flying away, m.</summary>
    private const double Leaves = 3000;
    /// <summary>Within this of the threshold one is in the circuit, m.</summary>
    private const double Circuit = 4000;
    /// <summary>Metres flown that show which way one flies.</summary>
    private const double Shows = 20;

    private sealed class Asked
    {
        public required int Number;
        public Visitor Now;
        public VisitorAsk? Wants;
        public DateTime Since, Seen;
        /// <summary>Where they were when they asked: whether they come towards the airport shows from there.</summary>
        public SitePoint From;
        /// <summary>The nearest to the runway they have been since they asked, m.</summary>
        public double Nearest;
        public bool Told, Lifted, Down;
        public int Runway = -1;
        public RunwayEnd? End;
        /// <summary>Holds the runway for them.</summary>
        public TrafficAircraft? Holds;
        public Use Use;
    }

    private readonly List<Asked> _visitors = [];
    private static readonly AirFrame VisitorFrame = AirFrame.For(AircraftKind.Of("A320"));

    /// <summary>Where the players' aircraft are now; one that is not among them for a while has gone.</summary>
    public void Visitors(IReadOnlyList<Visitor> here)
    {
        foreach (var v in here)
            if (_visitors.Find(a => a.Number == v.Number) is { } a) { a.Now = v; a.Seen = Now; }
    }

    /// <summary>A player asks; the answer is among what is said, at once or when the runway is theirs.</summary>
    public void Ask(in Visitor who, VisitorAsk what)
    {
        if (Map.Runways.Count == 0) return;
        int number = who.Number;
        var a = _visitors.Find(v => v.Number == number);
        if (a == null) _visitors.Add(a = new Asked { Number = number });
        (a.Now, a.Seen) = (who, Now);
        switch (what)
        {
            case VisitorAsk.Start: Tell(a, TrafficEventKind.OwnStart, Leaving.End); break;
            case VisitorAsk.Taxi: Tell(a, TrafficEventKind.OwnTaxi, Leaving.End, other: HoldNear(Leaving.Runway, Leaving.End)); break;
            default:
                if (a.Holds != null || a.Wants == what) break;
                (a.Wants, a.Since, a.Told, a.From, a.Nearest) = (what, Now, false, new(who.X, who.Y), double.PositiveInfinity);
                break;
        }
    }

    private void Tell(Asked a, TrafficEventKind kind, RunwayEnd end, string via = "", string other = "")
    {
        if (!Quiet) _events.Add(new TrafficEvent(Now, kind, a.Number, "", a.Now.Callsign, end.Designator, "", via, other));
    }

    /// <summary>Seconds until one who wants to land is over the threshold, flying straight there.</summary>
    private static double Eta(Asked a, RunwayEnd end) => new SitePoint(a.Now.X, a.Now.Y).DistanceTo(end.Threshold) / Math.Max(a.Now.Speed, 25);

    private void Visit()
    {
        for (int i = _visitors.Count - 1; i >= 0; i--)
        {
            var a = _visitors[i];
            if ((Now - a.Seen).TotalSeconds > 15) { Release(a); _visitors.RemoveAt(i); continue; }
            if (a.Holds != null) { Watch(a); continue; }
            if (a.Wants is not { } want) { if ((Now - a.Since).TotalMinutes > 30) _visitors.RemoveAt(i); continue; }
            if (want == VisitorAsk.TakeOff) MayLeave(a); else MayLand(a);
        }
    }

    private void Give(Asked a, int runway, RunwayEnd end, Use use)
    {
        a.Holds = new TrafficAircraft { Number = a.Number, Kind = AircraftKind.Of("A320"), Frame = VisitorFrame, Visits = true, Phase = TrafficPhase.HoldShort, Runway = runway, End = end };
        (a.Runway, a.End, a.Use, a.Wants, a.Since, a.Lifted, a.Down) = (runway, end, use, null, Now, false, false);
        _use[runway].Add((a.Holds, use));
        Tell(a, use == Use.Leave ? TrafficEventKind.ClearedForTakeOff : TrafficEventKind.ClearedToLand, end);
    }

    private void Release(Asked a)
    {
        if (a.Holds is not { } holds) return;
        foreach (var u in _use) u.RemoveAll(x => x.Who == holds);
        for (int r = 0; r < _lastOff.Length; r++) if (Map.Tied(a.Runway, r)) _lastOff[r] = Now;
        (a.Holds, a.Since) = (null, Now);
    }

    /// <summary>Within this of a holding point one stands at it, m; and of the edge of a runway that has none.</summary>
    private const double AtHold = 45, AtEdge = 75;

    /// <summary>On a runway, or at one of its holding points (on one without any: beside it).</summary>
    private bool AtRunway(int runway, SitePoint at)
    {
        var r = Map.Runways[runway];
        var (along, side) = AirfieldMap.On(r.A, r.B, at);
        bool holds = false;
        foreach (var n in Map.Site.Taxi.Nodes)
        {
            if (n.Kind != TaxiNodeKind.Hold || n.Runway != r.Id) continue;
            if (n.At.DistanceTo(at) < AtHold) return true;
            holds = true;
        }
        double beside = holds ? 10 : AtEdge;
        return Math.Abs(side) < r.Width / 2 + beside && along > -beside && along < r.Length + beside;
    }

    private void MayLeave(Asked a)
    {
        var (runway, end) = Leaving;
        if (!AtRunway(runway, new(a.Now.X, a.Now.Y)))
        {
            // the runway is not held for one who has yet to come to it: they ask again there
            a.Wants = null;
            Tell(a, TrafficEventKind.OwnFirst, end, other: HoldNear(runway, end));
            return;
        }
        string why = !NobodyOn(runway, null, crossing: false) ? "traffic on the runway"
            : NextLanding(runway, end) < 90 ? "traffic on the approach"
            : (Now - _lastOff[runway]).TotalSeconds < 50 ? "traffic departing"
            : AtWork(runway, 120) ? "vehicles on the runway"
            : RunwayObstructed(runway, end, new SitePoint(a.Now.X, a.Now.Y)) ? "runway obstructed" : "";
        if (why.Length == 0) { Give(a, runway, end, Use.Leave); return; }
        if (a.Told) return;
        a.Told = true;
        Tell(a, TrafficEventKind.OwnHold, end, why);
    }

    /// <summary>Why one who is expected to land will not any more: down already, or flying away; null while they may still come.</summary>
    private string? Over(Asked a, int runway)
    {
        // from the runway's middle: the end in use may change meanwhile
        var r = Map.Runways[runway];
        double far = new SitePoint(a.Now.X, a.Now.Y).DistanceTo(new((r.A.Threshold.X + r.B.Threshold.X) / 2, (r.A.Threshold.Y + r.B.Threshold.Y) / 2));
        a.Nearest = Math.Min(a.Nearest, far);
        return a.Now.H < 3 ? "you have landed" : far > Math.Max(a.Nearest, Circuit) + Leaves ? "you are flying away" : null;
    }

    private void MayLand(Asked a)
    {
        var (runway, end) = Landing;
        string? over = Over(a, runway);
        if (a.Told && (over ?? ((Now - a.Since).TotalSeconds > Expected ? "time expired" : null)) is { } gone)
        {
            (a.Wants, a.Since) = (null, Now);
            Tell(a, TrafficEventKind.OwnCancel, end, gone, "request");
            return;
        }
        if (!a.Told)
        {
            // in the circuit any way will do; from farther off it has to be towards the airport, which the first metres flown show
            // (metres against metres: the clock may run faster than they fly)
            SitePoint at = new(a.Now.X, a.Now.Y);
            double far = at.DistanceTo(end.Threshold), flown = a.From.DistanceTo(at);
            bool away = false;
            if (far > Circuit)
            {
                if (flown < Shows && (Now - a.Since).TotalSeconds < 10) return;
                away = flown < Shows || a.From.DistanceTo(end.Threshold) - far < flown * 0.3;
            }
            if (a.Now.H < 3 || away)
            {
                a.Wants = null;
                Tell(a, TrafficEventKind.OwnJoin, end);
                return;
            }
        }
        double eta = Eta(a, end);
        int before = 0;
        bool close = false;
        foreach (var o in _all)
            if (o.Phase is TrafficPhase.Approach or TrafficPhase.GoAround && Map.Tied(o.Runway, runway))
            {
                double t = (o.ThresholdAt - Now).TotalSeconds;
                if (t < eta) before++;
                if (Math.Abs(t - eta) < 80) close = true;
            }
        if (eta < 200 && !close && !AtWork(runway, eta + 60) && NobodyOn(runway, null, crossing: false) && !RunwayObstructed(runway, end, new SitePoint(a.Now.X, a.Now.Y))) { Give(a, runway, end, Use.Land); return; }
        if (a.Told) return;
        a.Told = true;
        Tell(a, TrafficEventKind.OwnContinue, end, $"number {before + 1}");
    }

    /// <summary>One who has the runway: whether they have used it.</summary>
    private void Watch(Asked a)
    {
        var end = a.End!;
        var r = Map.Runways[a.Runway];
        var (along, side) = AirfieldMap.On(end, AirfieldMap.Other(r, end), new(a.Now.X, a.Now.Y));
        double held = (Now - a.Since).TotalSeconds;
        if (a.Use == Use.Leave)
        {
            a.Lifted |= a.Now.H > 15;
            if (a.Lifted && (a.Now.H > 60 || along > r.Length)) { Release(a); Tell(a, TrafficEventKind.Airborne, end); }
            else if (held > UseIt && a.Now.Speed < 15) { Release(a); Tell(a, TrafficEventKind.OwnCancel, end, "time expired"); }
            else if (held > LandIt) Release(a);
            return;
        }
        a.Down |= a.Now.H < 3 && Math.Abs(side) < r.Width / 2 + 10 && along > -100 && along < r.Length + 100;
        if (a.Down && a.Now.H < 3 && (Math.Abs(side) > r.Width / 2 + 15 || along < -60 || along > r.Length + 60))
        {
            Release(a);
            Tell(a, TrafficEventKind.Vacated, end);
            Tell(a, TrafficEventKind.OwnPark, end);
        }
        else if (a.Down && a.Now.H > 60) { Release(a); Tell(a, TrafficEventKind.Airborne, end); }
        // (a helicopter on the apron, one who landed in a field: standing still, or it is only low over the ground)
        else if (!a.Down && Over(a, a.Runway) is { } over && (a.Now.H >= 3 || a.Now.Speed < 5)) { Release(a); Tell(a, TrafficEventKind.OwnCancel, end, over); }
        else if (held > LandIt) { Release(a); Tell(a, TrafficEventKind.OwnCancel, end, "time expired"); }
    }

    /// <summary>Whether an arrival over the threshold at a moment leaves a player their landing, or a long wait its end (not for ever: others wait too).</summary>
    private bool RoomForVisitors(DateTime at)
    {
        foreach (var a in _visitors)
        {
            if (a.Holds != null && a.Use == Use.Land && a.End is { } end && !a.Down && Math.Abs((at - Now).TotalSeconds - Eta(a, end)) < GapWithDeparture) return false;
            if (a.Wants != null && (Now - a.Since).TotalSeconds is > Patient and < Patient + Courtesy) return false;
        }
        return true;
    }

    // ---- names --------------------------------------------------------------------------------------

    /// <summary>Minutes before it leaves that a departure asks for its clearance: not all at the same moment.</summary>
    private static double ClearanceBefore(Flight f) => 6 + FlightRules.Hash(f.Id) % 50 / 10.0;

    /// <summary>The holding point a rail comes to its runway by: its own name, else the taxiway's.</summary>
    private string HoldName(int runway, Rail rail)
    {
        var stop = rail.Stops.FirstOrDefault(s => s.Kind == StopKind.EnterRunway);
        if (stop == null) return "";
        var p = rail.At(stop.S);
        return HoldAt(runway, new(p.X, p.Y), 90) ?? (rail.Via.Count > 0 ? rail.Via[^1] : "");
    }

    private string? HoldAt(int runway, SitePoint at, double within)
    {
        string? name = null;
        foreach (var n in Map.Site.Taxi.Nodes)
        {
            if (n.Kind != TaxiNodeKind.Hold || n.Runway != Map.Runways[runway].Id || string.IsNullOrEmpty(n.Ref)) continue;
            double d = n.At.DistanceTo(at);
            if (d < within) (name, within) = (n.Ref, d);
        }
        return name;
    }

    /// <summary>The named holding point nearest a runway's end, for one who comes from anywhere.</summary>
    private string HoldNear(int runway, RunwayEnd end) => HoldAt(runway, end.At, double.PositiveInfinity) ?? "";
}
