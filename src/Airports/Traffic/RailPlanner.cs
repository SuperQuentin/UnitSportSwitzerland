using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>
/// The rails of an airport (#2606): from the approach to a stand, and from a stand to the climb. For a landing several, one for each
/// exit the aircraft could take, best first; <see cref="AirportTraffic"/> picks the one that is free.
/// </summary>
public sealed partial class RailPlanner(AirfieldMap map)
{
    /// <summary>The glide path, 3°; where an approach is first seen from the threshold, m; where the wheels are meant to touch.</summary>
    public const double Glide = 0.0524, ApproachFrom = 15000, Aim = 300;
    /// <summary>How far past the runway a departure is followed, m, and how a landing slows, m/s².</summary>
    private const double Leave = 19000, Brake = 1.9;
    private const double TaxiSpeed = 9.5, ApronSpeed = 6.5, DockSpeed = 2.2, PushSpeed = 1.3;
    /// <summary>A go-around climbs to this and joins the approach this far out, m.</summary>
    private const double Circuit = 450, CircuitWide = 4600;

    private readonly Dictionary<(string Stand, string Frame, int Runway, bool A), Rail?> _out = [];
    private readonly Dictionary<(string Stand, string Frame, int Runway, bool A), List<Rail>> _in = [];

    private static double Rad(double d) => RailBuilder.Rad(d);

    // ---- landing ----------------------------------------------------------------------------------

    /// <summary>Every way of landing over an end and reaching a stand, the quickest first; empty when there is none.</summary>
    public IReadOnlyList<Rail> Arrivals(AirFrame frame, int runway, RunwayEnd end, SiteStand stand)
    {
        var key = (stand.Id, frame.Name, runway, end == map.Runways[runway].A);
        if (!_in.TryGetValue(key, out var all)) _in[key] = all = Landings(frame, runway, end, stand, null);
        if (!Shut || all.Count == 0) return all;
        if (_inShut.TryGetValue(key, out var had)) return had;
        var open = all.Where(w => !Closed(w, w.GroundFrom)).ToList();
        if (open.Count == 0)
        {
            var shut = Shuts(frame);
            open = Landings(frame, runway, end, stand, l => shut.Contains(l.Index)).Where(w => Open(w, w.GroundFrom, stand)).ToList();
        }
        // none that is open: as ever, and the controller decides
        return _inShut[key] = open.Count > 0 ? open : all;
    }

    private List<Rail> Landings(AirFrame frame, int runway, RunwayEnd end, SiteStand stand, Func<Lane, bool>? shut)
    {
        var r = map.Runways[runway];
        var far = AirfieldMap.Other(r, end);
        double displaced = end.At.DistanceTo(end.Threshold), touch = displaced + Aim + 150;
        double fast = frame.Landing * frame.Landing - 64, brake = BrakeOn(r, frame, touch);
        double stop = touch + 220 + fast / (2 * brake);   // where it could turn off at 8 m/s
        var found = new List<(double Cost, List<Lane> Way, double Off)>();
        var nodes = map.NodesOn(r, end);
        double heading = Rad(end.Heading);
        foreach (var (node, along) in nodes)
            foreach (var exit in map.Out(node))
            {
                if (exit.OnRunway || shut?.Invoke(exit) == true) continue;
                double turn = AirfieldMap.TurnBetween(heading, exit.Leaves);
                // slower for a turn, nearly standing for a sharp one
                double need = stop + (turn > 1.2 ? 20 : 0);
                bool back = along < need || turn > 2.3;
                double at = along;
                double cost;
                if (!back) cost = along / 14 + AirfieldMap.TurnCost(turn) / 9;
                else
                {
                    // past it: turned round on the runway and back
                    at = Math.Min(r.Length - 60, Math.Max(need + 40, along + 80));
                    if (at < need - 60 || at - along < 60) continue;
                    double turnBack = AirfieldMap.TurnBetween(heading + Math.PI, exit.Leaves);
                    if (turnBack > 2.3) continue;
                    cost = at / 14 + (at - along) / 6 + 600 + AirfieldMap.TurnCost(turnBack) / 9;   // others wait for the runway meanwhile
                }
                if (shut == null || !_fromShut.TryGetValue((frame.Name, runway, exit.Index), out var ways))
                    ways = shut == null ? From(runway, exit) : _fromShut[(frame.Name, runway, exit.Index)] = Search(runway, exit, shut);
                Lane? last = null;
                foreach (var l in map.Lanes)
                    if (l.To == stand.Node && !double.IsInfinity(ways.Cost(l)) && (last == null || ways.Cost(l) < ways.Cost(last))) last = l;
                if (last == null) continue;
                found.Add((cost + ways.Cost(last) / 8, ways.To(last, map.Lanes), back ? at : -1));
            }
        found.Sort((a, b) => a.Cost.CompareTo(b.Cost));
        var rails = new List<Rail>();
        foreach (var (_, way, turnAt) in found.Take(6)) rails.Add(Landing(frame, runway, r, end, far, touch, way, turnAt, stand));
        return rails;
    }

    /// <summary>How hard a landing slows: harder where the runway is short.</summary>
    private static double BrakeOn(SiteRunway r, AirFrame frame, double touch) =>
        Math.Clamp((frame.Landing * frame.Landing - 64) / (2 * Math.Max(200, r.Length - touch - 480)), Brake, 3);

    private readonly Dictionary<(int, int), AirfieldMap.Ways> _from = [];

    /// <summary>The ways from an exit to everywhere, not along the runway again.</summary>
    private AirfieldMap.Ways From(int runway, Lane exit) => _from.TryGetValue((runway, exit.Index), out var w) ? w
        : _from[(runway, exit.Index)] = Search(runway, exit, null);

    private AirfieldMap.Ways Search(int runway, Lane exit, Func<Lane, bool>? shut) =>
        map.Search([(exit, 0)], l => l.OnRunway && map.RunwayIndex(map.Node(l.From).Runway) == runway || shut?.Invoke(l) == true);

    /// <summary>The approach alone, down to the touch: the same metres for every landing over an end.</summary>
    private static void Approach(RailBuilder b, RunwayEnd end, double from)
    {
        double heading = Rad(end.Heading), ux = Math.Sin(heading), uy = Math.Cos(heading), vref = b.Frame.Landing;
        // the last metres are rounded off: down at three quarters of a metre a second
        const double flare = 8, slope = 0.012;
        double flareLength = 2 * flare / (Glide + slope), k = (Glide - slope) / (2 * flareLength), flareFrom = flare / Glide;
        double total = from + Aim - flareFrom + flareLength;
        for (double d = 0; ; d = Math.Min(total, d + (total - d > 1500 ? 25 : 10)))
        {
            double x = d - from, left = Aim - x;   // from the threshold; to the aiming point
            double u = x - (Aim - flareFrom);
            double h = u <= 0 ? left * Glide : Math.Max(0, flare - Glide * u + k * u * u);
            double v = vref + Math.Clamp((left - 2500) / 6000, 0, 1) * 24;
            double pitch = Rad(2.5) + (u > 0 ? Rad(2.7) * Math.Min(1, u / flareLength) : 0);
            b.Add(end.Threshold.X + ux * x, end.Threshold.Y + uy * x, h, heading, pitch, 0, v, 0.5, 0.6, RailPart.Approach);
            if (d >= total) break;
        }
    }

    private Rail Landing(AirFrame frame, int runway, SiteRunway r, RunwayEnd end, RunwayEnd far, double touch, List<Lane> way, double turnAt, SiteStand stand)
    {
        var b = new RailBuilder(frame);
        Approach(b, end, ApproachFrom);
        return Ground(b, frame, runway, r, end, far, way, turnAt, stand);
    }

    /// <summary>From the touch to the stand.</summary>
    private Rail Ground(RailBuilder b, AirFrame frame, int runway, SiteRunway r, RunwayEnd end, RunwayEnd far, List<Lane> way, double turnAt, SiteStand stand)
    {
        double down = b.S, heading = Rad(end.Heading), ux = Math.Sin(heading), uy = Math.Cos(heading);
        double threshold = down - Math.Max(0, AirfieldMap.On(end, far, new(b.Last.X, b.Last.Y)).Along - end.At.DistanceTo(end.Threshold));
        double exitAt = AirfieldMap.On(end, far, map.Node(way[0].From).At).Along;
        double straight = (turnAt >= 0 ? turnAt - 60 : exitAt - 40) - AirfieldMap.On(end, far, b.Nose).Along;
        // the nose comes down over four seconds, then straight on
        double brake = BrakeOn(r, frame, end.At.DistanceTo(end.Threshold) + Aim + 150), pitch = b.Last.Pitch, x0 = b.Last.X, y0 = b.Last.Y, lower = frame.Landing * 4;
        for (double d = 5; d <= Math.Max(straight, 5); d += 5)
            b.Add(x0 + ux * d, y0 + uy * d, 0, heading, pitch * Math.Max(0, 1 - Math.Max(0, d - frame.Landing) / lower), 0, frame.Landing, 0.3, brake, RailPart.Rollout);
        var line = new List<SitePoint>();
        SitePoint At(double along, double side) => end.At + new SitePoint(ux, uy) * along + new SitePoint(uy, -ux) * side;
        double leaves = b.S;
        if (turnAt >= 0)
        {
            TurnRound(b, At, turnAt, 1, r.Width, RailPart.Rollout);
            b.Forward([At(Math.Max(exitAt + 40, turnAt - 100), 0), At(exitAt, 0), .. way[0].Line.Skip(1)], RailPart.Rollout, 12, 0.5, 0.7);
        }
        else b.Forward([At(exitAt, 0), .. way[0].Line.Skip(1)], RailPart.Rollout, 16, 0.4, 1.3);
        foreach (var l in way.Skip(1)) line.AddRange(l.Line.Skip(1));
        double taxi = b.S;
        ToStand(b, line, way, stand);
        double vacated = b.ClearOf(r.A.At, r.B.At, HoldOff(r, way), Math.Max(leaves, taxi - way[0].Length - 30));
        Crossings(b, way, vacated, -1);   // its own too, when the stand is on the other side
        return b.Build(true, rail => new Rail(frame, rail) { GroundFrom = leaves, GroundTo = b.S, Runway = down, Threshold = threshold, Vacated = vacated, Via = Names(way), Lanes = way });
    }

    /// <summary>The last of the way in, along a line and onto the stand.</summary>
    private static void ToStand(RailBuilder b, List<SitePoint> line, List<Lane> way, SiteStand stand)
    {
        // the last stretch has the stand's own heading, wherever its lead-in line comes from
        var nose = SitePoint.Dir(stand.Heading);
        double lead = Math.Min(28, 20 + b.Frame.Wheelbase);
        if (line.Count == 0) line.Add(way[^1].Line[^1]);
        var before = Back([b.Nose, .. line], 25);
        if (Math.Abs(RailBuilder.Wrap(Math.Atan2(stand.At.X - before.X, stand.At.Y - before.Y) - Rad(stand.Heading))) > 0.12)
        {
            while (line.Count > 0 && line[^1].DistanceTo(stand.At) < lead + 22) line.RemoveAt(line.Count - 1);
            line.Add(stand.At - nose * lead);
            line.Add(stand.At);
        }
        b.Forward(line, RailPart.TaxiIn, TaxiSpeed, 0.4, 0.6);
        b.Settle(stand.At, stand.Heading, 14);
        b.SlowEnd(140, ApronSpeed, RailPart.TaxiIn);
        b.SlowEnd(45, DockSpeed, RailPart.Dock);
    }

    /// <summary>The point this far before the end of a line.</summary>
    private static SitePoint Back(List<SitePoint> line, double metres)
    {
        line.Reverse();
        return AirfieldMap.Along(line, metres);
    }

    /// <summary>Turned round on the runway: out to one side, round, back to the middle, now facing the way it came.</summary>
    private static void TurnRound(RailBuilder b, Func<double, double, SitePoint> at, double along, int side, double width, RailPart part)
    {
        double r = Math.Min(16, width / 2 - 5);
        var l = new List<SitePoint> { at(along - 30, -r * side), at(along - 14, -r * side) };
        for (int i = 0; i <= 12; i++)
        {
            double a = Math.PI * i / 12;
            l.Add(at(along - 8 + Math.Sin(a) * r, -Math.Cos(a) * r * side));
        }
        l.Add(at(along - 22, r * side));
        l.Add(at(along - 75, 0));
        b.Forward(l, part, 5, 0.4, 1.0, 14);
    }

    /// <summary>How far off a runway an aircraft is out of its way: where the way's holding position is.</summary>
    private double HoldOff(SiteRunway r, List<Lane> way)
    {
        double d = RunwayRules.HoldDistance(r.CodeNumber, r.Approach);
        foreach (var l in way.Take(6))
            if (map.Node(l.To) is { Kind: TaxiNodeKind.Hold } n && n.Runway == r.Id)
                return Math.Clamp(Math.Abs(AirfieldMap.On(r.A, r.B, n.At).Side), 40, Math.Max(d, 60));
        return d;
    }

    private static List<string> Names(List<Lane> way)
    {
        var l = new List<string>();
        foreach (var w in way) if (w.Edge.Ref.Length > 0 && !w.OnRunway && w.Edge.Kind != TaxiEdgeKind.LeadIn && (l.Count == 0 || l[^1] != w.Edge.Ref)) l.Add(w.Edge.Ref);
        return l;
    }

    /// <summary>Stops before every runway the way crosses, but the one it goes to.</summary>
    private void Crossings(RailBuilder b, List<Lane> way, double from, int own)
    {
        double s = from;
        for (int i = 0; i < way.Count; i++)
        {
            var n = map.Node(way[i].To);
            if (n.Kind != TaxiNodeKind.Runway) continue;
            int r = map.RunwayIndex(n.Runway);
            if (r < 0 || r == own) continue;
            double at = b.NearestNose(n.At, s);
            double hold = Hold(b, way, i, r, s, at);
            // on along the runway or straight over it: until the whole aircraft is off
            while (i + 1 < way.Count && way[i + 1].OnRunway) i++;
            double clear = b.ClearOf(map.Runways[r].A.At, map.Runways[r].B.At, HoldOff(map.Runways[r], way.Skip(i + 1).ToList()), b.NearestNose(map.Node(way[i].To).At, at));
            b.Stop(hold, StopKind.Cross, r, clear);
            s = clear;
        }
    }

    /// <summary>Where the nose waits before a runway met at the end of lane <paramref name="i"/> (at <paramref name="at"/> on the rail).</summary>
    private double Hold(RailBuilder b, List<Lane> way, int i, int runway, double from, double at)
    {
        double tip = b.Frame.Nose - b.Frame.Wheelbase + 1, s = double.NaN;
        for (int k = i; k >= 0 && double.IsNaN(s); k--)
            if (map.Node(way[k].From) is { Kind: TaxiNodeKind.Hold } n && n.Runway == map.Runways[runway].Id) s = b.NearestNose(n.At, from);
        // none near: as far off as its rules ask, however long a curve the taxiway makes onto the runway
        if (double.IsNaN(s) || at - s > 400) s = b.LastOff(map.Runways[runway].A.At, map.Runways[runway].B.At, RunwayRules.HoldDistance(map.Runways[runway].CodeNumber, map.Runways[runway].Approach), from, at) is var off && double.IsNaN(off) ? at - 75 : off + tip;
        return Math.Max(from, s - tip);
    }

    // ---- leaving ----------------------------------------------------------------------------------

    /// <summary>The rail from a stand to the climb from a runway end; null when there is no way.</summary>
    public Rail? Departure(AirFrame frame, SiteStand stand, int runway, RunwayEnd end)
    {
        var key = (stand.Id, frame.Name, runway, end == map.Runways[runway].A);
        if (!_out.TryGetValue(key, out var usual)) _out[key] = usual = Leaving(frame, stand, runway, end, null);
        if (!Shut || usual == null) return usual;
        if (_outShut.TryGetValue(key, out var had)) return had;
        if (!Closed(usual, 0)) return _outShut[key] = usual;
        var shut = Shuts(frame);
        // none that is open: as ever, and the controller decides
        return _outShut[key] = Leaving(frame, stand, runway, end, l => shut.Contains(l.Index)) is { } open && Open(open, 0, stand) ? open : usual;
    }

    /// <summary>Where the way back from a stand meets the taxiway behind it: a lane (either direction of it) and how far along.</summary>
    private (Lane Lane, double At, SitePoint P)? Behind(SiteStand stand)
    {
        var back = SitePoint.Dir(stand.Heading) * -1;
        (Lane, double, SitePoint)? best = null;
        double nearest = 170;
        foreach (var l in map.Lanes)
        {
            if (l.Edge.Kind is TaxiEdgeKind.LeadIn or TaxiEdgeKind.Runway) continue;
            double passed = 0;
            for (int i = 1; i < l.Line.Length; i++)
            {
                var (a, d) = (l.Line[i - 1], l.Line[i] - l.Line[i - 1]);
                double len = d.Length, cross = back.X * d.Y - back.Y * d.X;
                if (len > 0 && Math.Abs(cross) > 0.4 * len)
                {
                    double t = ((a.X - stand.At.X) * d.Y - (a.Y - stand.At.Y) * d.X) / cross;
                    double u = ((a.X - stand.At.X) * back.Y - (a.Y - stand.At.Y) * back.X) / cross;
                    if (t > 25 && t < nearest && u >= -0.02 && u <= 1.02) (nearest, best) = (t, (l, passed + Math.Clamp(u, 0, 1) * len, stand.At + back * t));
                }
                passed += len;
            }
        }
        return best;
    }

    private Rail? Leaving(AirFrame frame, SiteStand stand, int runway, RunwayEnd end, Func<Lane, bool>? shut)
    {
        var starts = new List<(Lane Lane, double Cost, Lane Lead, double At, List<SitePoint> Push)>();
        if (Behind(stand) is { } meet)
            // either way along the taxiway behind: the tail goes the other way
            foreach (var lane in map.Lanes.Where(l => l.Edge == meet.Lane.Edge))
            {
                double at = lane == meet.Lane ? meet.At : lane.Length - meet.At;
                var other = map.Lanes.FirstOrDefault(l => l.Edge == lane.Edge && l != lane);
                double room = 18 + frame.Wheelbase + 14;
                var tail = other != null ? map.Onward(other, lane.Length - at, room)
                    : [meet.P, meet.P + new SitePoint(Math.Sin(lane.Leaves), Math.Cos(lane.Leaves)) * -room];
                starts.Add((lane, -at, lane, at, tail));
            }
        else
            // nothing behind it: back along its own lead-in line and on over the first taxiway
            foreach (var lead in map.Out(stand.Node))
            {
                var l = lead;
                var line = new List<SitePoint>(lead.Line);
                for (int hop = 0; hop < 6 && map.Out(l.To).FirstOrDefault(o => o.Edge != l.Edge && o.Edge.Kind == TaxiEdgeKind.LeadIn && map.Node(o.To).Kind != TaxiNodeKind.Stand) is { } more
                     && !map.Out(l.To).Any(o => o.Edge.Kind != TaxiEdgeKind.LeadIn); hop++)
                {
                    l = more;
                    line.AddRange(more.Line.Skip(1));
                }
                foreach (var next in map.Out(l.To))
                    if (next.Edge.Kind != TaxiEdgeKind.LeadIn && !next.OnRunway)
                        starts.Add((next, 0, next, 0, [.. line.Skip(1), line[^1] + new SitePoint(Math.Sin(next.Leaves), Math.Cos(next.Leaves)) * -(18 + frame.Wheelbase + 14)]));
            }
        // one of the taxiway's two directions may be open though the taxiway is not
        if (shut != null) starts.RemoveAll(s => ShutFrom(frame, s.Lead, s.At, false));
        if (starts.Count == 0) return null;

        // not over the runway it leaves from, unless there is no other way
        bool Own(int node) => map.Node(node) is { Kind: TaxiNodeKind.Runway } n && map.RunwayIndex(n.Runway) == runway;
        return Leaving(frame, stand, runway, end, starts, map.Search(starts.Select(s => (s.Lane, s.Cost)), l => Own(l.From) || shut?.Invoke(l) == true))
            ?? Leaving(frame, stand, runway, end, starts, map.Search(starts.Select(s => (s.Lane, s.Cost)), shut));
    }

    private Rail? Leaving(AirFrame frame, SiteStand stand, int runway, RunwayEnd end, List<(Lane Lane, double Cost, Lane Lead, double At, List<SitePoint> Push)> starts,
        AirfieldMap.Ways ways)
    {
        if (Entry(frame, runway, end, ways) is not { } enter) return null;
        var way = ways.To(enter, map.Lanes);
        var start = starts.Where(s => s.Lane == way[0]).MinBy(s => s.Cost);

        var b = new RailBuilder(frame);
        b.Stand(stand.At, stand.Heading, RailPart.Push);
        b.Back(start.Push, PushSpeed, 26);
        b.SlowEnd(6, 0.8, RailPart.Push);
        double pushed = b.S;
        b.Stop(pushed, StopKind.PushEnd);
        // forwards from here: the taxiway from the nose on, past the place it was pushed over
        var first = new List<SitePoint>();
        double noseAt = Project(start.Lead.Line, b.Nose), passedNow = 0;
        for (int i = 0; i < start.Lead.Line.Length; i++)
        {
            if (i > 0) passedNow += start.Lead.Line[i - 1].DistanceTo(start.Lead.Line[i]);
            if (passedNow > Math.Max(noseAt, 0) + 12) first.Add(start.Lead.Line[i]);
        }
        if (first.Count == 0) first.Add(start.Lead.Line[^1]);
        foreach (var l in way.Skip(1)) first.AddRange(l.Line.Skip(1));
        return ToRunway(b, first, way, way, pushed, runway, end);
    }

    /// <summary>The lane to come onto the runway by: as near its start as the take-off needs, or back along it.</summary>
    private Lane? Entry(AirFrame frame, int runway, RunwayEnd end, AirfieldMap.Ways ways)
    {
        Lane? enter = null;
        double best = double.PositiveInfinity;
        foreach (var (node, along) in map.NodesOn(map.Runways[runway], end))
            foreach (var l in map.Lanes)
            {
                if (l.To != node || l.OnRunway || double.IsInfinity(ways.Cost(l))) continue;
                bool back = Backtracks(frame, runway, end, l, along, out double turn);
                if (back && AirfieldMap.TurnBetween(l.Arrives, Rad(end.Heading) + Math.PI) > 2.4) continue;
                double cost = ways.Cost(l) + along * 0.6 + (back ? 2000 + along * 2 : AirfieldMap.TurnCost(turn));
                if (cost < best) (best, enter) = (cost, l);
            }
        return enter;
    }

    /// <summary>Whether one that comes onto the runway there has to go back along it before it takes off.</summary>
    private bool Backtracks(AirFrame frame, int runway, RunwayEnd end, Lane enter, double along, out double turn)
    {
        double length = map.Runways[runway].Length;
        turn = AirfieldMap.TurnBetween(enter.Arrives, Rad(end.Heading));
        return length - along < Math.Min(frame.TakeOffRun, length * 0.8) || turn > 2.4;
    }

    /// <summary>The last of the way out, along a line from <paramref name="from"/>, onto the runway and into the air.</summary>
    private Rail ToRunway(RailBuilder b, List<SitePoint> first, List<Lane> way, List<Lane> lanes, double from, int runway, RunwayEnd end)
    {
        var frame = b.Frame;
        var r = map.Runways[runway];
        var far = AirfieldMap.Other(r, end);
        double heading = Rad(end.Heading), entered = map.NodesOn(r, end).First(n => n.Node == way[^1].To).Along;
        bool backtrack = Backtracks(frame, runway, end, way[^1], entered, out _);
        SitePoint On(double along, double side) => end.At + new SitePoint(Math.Sin(heading), Math.Cos(heading)) * along + new SitePoint(Math.Cos(heading), -Math.Sin(heading)) * side;
        double lined;
        if (!backtrack)
        {
            first.Add(On(entered + 95, 0));
            b.Forward(first, RailPart.TaxiOut, TaxiSpeed, 0.4, 0.6);
            lined = b.S;
        }
        else
        {
            // back along the runway, turned round as far as the take-off asks
            double turnAt = Math.Max(45, r.Length - frame.TakeOffRun - 400);
            if (turnAt > entered - 120) turnAt = Math.Max(45, entered - 120);
            first.Add(On(Math.Max(turnAt + 75, entered - 60), 0));
            if (entered - 60 > turnAt + 80) first.Add(On(turnAt + 75, 0));
            b.Forward(first, RailPart.TaxiOut, TaxiSpeed, 0.4, 0.6);
            TurnRound(b, (a, side) => On(2 * turnAt - a, -side), turnAt, 1, r.Width, RailPart.TaxiOut);
            b.Forward([On(turnAt + 110, 0)], RailPart.TaxiOut, 5, 0.4, 0.6);
            lined = b.S;
        }
        b.SlowEnd(25, 4, RailPart.LineUp);
        // where it first meets its runway: from there on it is on it
        int meets = way.FindIndex(l => map.Node(l.To) is { Kind: TaxiNodeKind.Runway } n && map.RunwayIndex(n.Runway) == runway);
        double node0 = b.NearestNose(map.Node(way[meets].To).At, from);
        double hold = Hold(b, way, meets, runway, from, node0);
        Crossings(b, way.Take(meets).ToList(), from, runway);
        b.Stop(hold, StopKind.EnterRunway, runway);
        b.Stop(lined, StopKind.TakeOff, runway);

        double lift = TakeOff(b, heading, r.Length - AirfieldMap.On(end, far, new(b.Last.X, b.Last.Y)).Along);
        return b.Build(false, rail => new Rail(frame, rail) { GroundFrom = 0, GroundTo = lined, Runway = lift, Via = Names(way), Lanes = lanes });
    }

    private static double Project(SitePoint[] line, SitePoint p)
    {
        double best = double.PositiveInfinity, at = 0, passed = 0;
        for (int i = 1; i < line.Length; i++)
        {
            var d = line[i] - line[i - 1];
            double len = d.Length;
            if (len < 1e-6) continue;
            double t = Math.Clamp(((p.X - line[i - 1].X) * d.X + (p.Y - line[i - 1].Y) * d.Y) / (len * len), 0, 1);
            double off = (line[i - 1] + d * t).DistanceTo(p);
            if (off < best) (best, at) = (off, passed + t * len);
            passed += len;
        }
        return at;
    }

    /// <summary>Down the runway, up and straight on: a runway's heading is where the ground is lowest. Returns where it lifts off.</summary>
    private static double TakeOff(RailBuilder b, double heading, double left)
    {
        var f = b.Frame;
        // harder where there is less runway ahead
        double accelerate = Math.Clamp(f.Rotate * f.Rotate / (2 * Math.Max(200, left - 150 - f.Rotate * 3.4)), 2, 3.2);
        double x = b.Last.X, y = b.Last.Y, ux = Math.Sin(heading), uy = Math.Cos(heading), from = b.S;
        double rotate = f.Rotate * f.Rotate / (2 * accelerate), lift = rotate + f.Rotate * 3.4, h = 0, slope = 0;
        for (double d = 5; d < Leave;)
        {
            double up = d - lift;
            // the nose comes up to 9° by the time it lifts, and on to 15° with the path (the angle of attack is what is left)
            double pitch = Rad(9) * Math.Clamp((d - rotate) / (lift - rotate), 0, 1);
            // the path bends up over a few hundred metres, and flattens as it speeds up
            double want = up <= 0 ? 0 : h < 450 ? 0.17 : 0.085;
            double step = d < lift + 1500 ? 10 : 25;
            slope += Math.Clamp(want - slope, -0.00012 * step, 0.00045 * step);
            if (up > 0) { h += slope * step; pitch = Math.Clamp(slope + Rad(5.2), Rad(9), Rad(15)); }
            double v = h < 450 ? f.Climb : f.Climb + 35;
            b.Add(x + ux * d, y + uy * d, h, heading, pitch, 0, v, up < 0 ? accelerate : 0.6, 1.5, up < 0 ? RailPart.TakeOff : RailPart.Climb);
            d += step;
        }
        return from + lift;
    }

    /// <summary>From the approach up again, straight on and away.</summary>
    public Rail Away(Rail landing, double at, RunwayEnd end)
    {
        var b = new RailBuilder(landing.Frame);
        double heading = Rad(end.Heading), v = landing.Frame.Climb;
        var p = landing.At(at);
        for (double d = 0, h = p.H; d < Leave; d += 25, h += 25 * (d < 400 ? 0.07 : 0.11))
            b.Add(p.X + Math.Sin(heading) * d, p.Y + Math.Cos(heading) * d, h, heading, Math.Min(p.Pitch + d * 0.0004, Rad(9)), 0, v, 1.2, 0.6, RailPart.Climb);
        return b.Build(false, rail => rail);
    }

    // ---- once more round --------------------------------------------------------------------------

    /// <summary>
    /// From the approach at <paramref name="at"/> up again, round to the left and back onto it, then as the landing it was.
    /// <paramref name="longer"/>: metres more on the way out, to fit between others.
    /// </summary>
    public Rail Again(Rail landing, double at, int runway, RunwayEnd end, SiteStand stand, double longer)
    {
        var options = Arrivals(landing.Frame, runway, end, stand);
        var target = options.Count > 0 ? options[0] : landing;
        var b = new RailBuilder(landing.Frame);
        double heading = Rad(end.Heading), length = map.Runways[runway].Length;
        var p = landing.At(at);
        SitePoint At(double along, double left) => end.Threshold + new SitePoint(Math.Sin(heading), Math.Cos(heading)) * along + new SitePoint(-Math.Cos(heading), Math.Sin(heading)) * left;
        double join = -11200 - longer / 2;   // level again before the glide path comes down to it
        var path = RailBuilder.Resample(RailBuilder.Round([new(p.X, p.Y), At(length + 2500, 0), At(length + 2500, CircuitWide), At(join, CircuitWide), At(join, 0), At(-1000, 0)], 2300), 25);
        double h = p.H, turnRate = 0, v = 82;
        b.Add(p.X, p.Y, h, p.Heading, p.Pitch, 0, v, 1.5, 0.6, RailPart.GoAround);
        for (int i = 1; i < path.Count; i++)
        {
            double head = Math.Atan2(path[i].X - path[i - 1].X, path[i].Y - path[i - 1].Y);
            var (along, side) = (-(AirfieldMap.On(end, AirfieldMap.Other(map.Runways[runway], end), path[i]).Along - end.At.DistanceTo(end.Threshold)), Math.Abs(AirfieldMap.On(end, AirfieldMap.Other(map.Runways[runway], end), path[i]).Side));
            double glide = (along + Aim) * Glide;
            bool final = side < 1 && along > 0 && i > path.Count / 2;
            if (final && glide <= h + 2) break;   // on the glide path again
            h = Math.Min(Circuit, h + 25 * (h < 40 ? 0.07 : 0.11));
            double rate = RailBuilder.Wrap(head - b.Last.Heading) / 25;
            turnRate += Math.Clamp(rate - turnRate, -0.00006, 0.00006);
            b.Add(path[i].X, path[i].Y, h, head, h < Circuit - 5 ? Rad(8) : Rad(3), Math.Atan(turnRate * v * v / 9.81), v, 1.5, 0.6, RailPart.GoAround);
        }
        // from here the landing's own points
        return target.After(b, new SitePoint(b.Last.X, b.Last.Y));
    }
}
