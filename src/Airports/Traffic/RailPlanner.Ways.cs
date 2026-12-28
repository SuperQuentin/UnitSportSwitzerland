using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Airports.Airfield;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>Ways round what stays on the ground (#2916): by other taxiways, and past it on the same one.</summary>
public sealed partial class RailPlanner
{
    /// <summary>More room than an aircraft stops for, m: who shifts from one foot to the other does not stop it again.</summary>
    private const double Room = 1;
    private const double PastSpeed = 2.5;

    private IReadOnlyList<Obstacle> _closed = [];
    private IReadOnlyList<Footprint> _hulls = [];
    // the plans while something is closed, forgotten when that changes; the others stay
    private readonly Dictionary<string, HashSet<int>> _shut = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Stand, string Frame, int Runway, bool A), Rail?> _outShut = [];
    private readonly Dictionary<(string Stand, string Frame, int Runway, bool A), IReadOnlyList<Rail>> _inShut = [];
    private readonly Dictionary<string, HashSet<int>> _tight = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Frame, int Runway, int Exit), AirfieldMap.Ways> _fromShut = [];
    private AirfieldGround? _ground;

    /// <summary>What may be parked on the stands, and what always is, on none (""). The usual ways are known to pass clear of it (<see cref="SiteFacilities"/>), others have to be looked at.</summary>
    public IReadOnlyList<(string Stand, AircraftCode Size, Footprint At)> Standing { get; set; } = [];

    /// <summary>Whether some of the ground is closed.</summary>
    public bool Shut => _closed.Count + _hulls.Count > 0;

    /// <summary>Closes what stays where it is, and aircraft that wait for it, to every way planned from now on.</summary>
    public void Close(IReadOnlyList<Obstacle> closed, IReadOnlyList<Footprint> hulls)
    {
        (_closed, _hulls) = (closed, hulls);
        _shut.Clear();
        _fromShut.Clear();
        _outShut.Clear();
        _inShut.Clear();
    }

    /// <summary>Whether a rail goes through what is closed, from a place on.</summary>
    public bool Closed(Rail rail, double from)
    {
        if (!Shut) return false;
        for (int i = rail.OutlineAt(from); i < rail.Outlines.Length; i++)
        {
            var p = rail.At(Math.Min(rail.GroundTo, rail.GroundFrom + i * Rail.Step));
            if (Closed(new Footprint(rail.Frame, p.X, p.Y, p.Heading, 1, Rail.Step / 2))) return true;
        }
        return false;
    }

    /// <summary>Whether a way that is not the usual one can be taken: through nothing closed, and clear of whatever may be parked on the other stands.</summary>
    private bool Open(Rail rail, double from, SiteStand own)
    {
        if (Closed(rail, from)) return false;
        for (double s = Math.Max(from, double.IsNaN(rail.Vacated) ? 0 : rail.Vacated); s < rail.GroundTo; s += 2)
        {
            var p = rail.At(s);
            if (Brushes(new Footprint(rail.Frame, p.X, p.Y, p.Heading, SiteFacilities.Clearance), own)) return false;
        }
        return true;
    }

    // the stands beside the lane looked at: a large airport has hundreds
    private readonly List<(string Stand, AircraftCode Size, Footprint At)> _beside = [];

    /// <summary>Whether a lane leads along any stand; keeps which.</summary>
    private bool Beside(Lane lane, double reach)
    {
        double x0 = double.MaxValue, y0 = x0, x1 = double.MinValue, y1 = x1;
        foreach (var p in lane.Line) (x0, y0, x1, y1) = (Math.Min(x0, p.X), Math.Min(y0, p.Y), Math.Max(x1, p.X), Math.Max(y1, p.Y));
        _beside.Clear();
        foreach (var s in Standing)
            if (reach + s.At.Radius is var r && s.At.X > x0 - r && s.At.X < x1 + r && s.At.Y > y0 - r && s.At.Y < y1 + r) _beside.Add(s);
        return _beside.Count > 0;
    }

    private bool Brushes(in Footprint f, SiteStand? own)
    {
        foreach (var (stand, _, at) in own == null ? _beside : Standing)
            if (f.Touches(at) && (own == null || stand != own.Id && own.Excludes?.Contains(stand) != true)) return true;
        return false;
    }

    private bool Closed(in Footprint f)
    {
        foreach (var o in _closed) if (f.Touches(o.X, o.Y, o.Radius + Room, o.Tall)) return true;
        foreach (var h in _hulls) if (f.Touches(h)) return true;
        return false;
    }

    /// <summary>The lanes an aircraft cannot roll along now.</summary>
    private HashSet<int> Shuts(AirFrame frame)
    {
        if (_shut.TryGetValue(frame.Name, out var had)) return had;
        // those too narrow between the stands for it never change
        if (!_tight.TryGetValue(frame.Name, out var tight))
        {
            _tight[frame.Name] = tight = [];
            if (Standing.Count > 0)
                foreach (var lane in map.Lanes)
                    if (lane.Edge.Kind is not (TaxiEdgeKind.LeadIn or TaxiEdgeKind.Runway) && Beside(lane, Math.Max(frame.Length, frame.Span) + 8) && ShutFrom(frame, lane, 0, true)) tight.Add(lane.Index);
        }
        var l = new HashSet<int>(tight);
        double reach = Math.Max(frame.Length, frame.Span) + 8;
        foreach (var lane in map.Lanes)
        {
            bool near = false;
            for (int i = 1; i < lane.Line.Length && !near; i++)
            {
                foreach (var o in _closed) near |= Off(lane.Line[i - 1], lane.Line[i], o.X, o.Y) < reach + o.Radius;
                foreach (var h in _hulls) near |= Off(lane.Line[i - 1], lane.Line[i], h.X, h.Y) < reach + h.Radius;
            }
            if (near && ShutFrom(frame, lane, 0, false)) l.Add(lane.Index);
        }
        return _shut[frame.Name] = l;
    }

    /// <summary>Whether an aircraft cannot roll along the rest of a lane: for what is closed, or for what may be <paramref name="parked"/>.</summary>
    private bool ShutFrom(AirFrame frame, Lane lane, double from, bool parked)
    {
        for (double s = Math.Clamp(from, 0, lane.Length); ; s = Math.Min(lane.Length, s + 4))
        {
            // the nose wheel on the line, the rest straight behind it
            var (a, b) = (AirfieldMap.Along(lane.Line, Math.Max(0, s - 2)), AirfieldMap.Along(lane.Line, Math.Min(lane.Length, s + 2)));
            var p = AirfieldMap.Along(lane.Line, s);
            double h = Math.Atan2(b.X - a.X, b.Y - a.Y);
            var f = new Footprint(frame, p.X - Math.Sin(h) * frame.Wheelbase, p.Y - Math.Cos(h) * frame.Wheelbase, h, parked ? SiteFacilities.Clearance : 1);
            if (parked ? Brushes(f, null) : Closed(f)) return true;
            if (s >= lane.Length) return false;
        }
    }

    private static double Off(SitePoint a, SitePoint b, double x, double y)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = dx * dx + dy * dy, t = len > 0 ? Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / len, 0, 1) : 0;
        double ox = a.X + dx * t - x, oy = a.Y + dy * t - y;
        return Math.Sqrt(ox * ox + oy * oy);
    }

    // ---- another way ------------------------------------------------------------------------------

    /// <summary>
    /// The way of one that is taxiing, from <paramref name="at"/> on by taxiways that are open: the same places up to there. Null when
    /// there is none. <paramref name="stops"/>: how many of its stops it has behind it.
    /// </summary>
    public Rail? Detour(Rail rail, double at, int stops, int runway, RunwayEnd end, SiteStand stand, bool leaving)
    {
        int i = LaneAt(rail, at);
        if (i < 0) return null;
        var (cur, frame) = (rail.Lanes[i], rail.Frame);
        var shut = Shuts(frame);
        bool Own(int node) => map.Node(node) is { Kind: TaxiNodeKind.Runway } n && map.RunwayIndex(n.Runway) == runway;
        var ways = map.Search([(cur, 0)], l => shut.Contains(l.Index) || (leaving ? Own(l.From) : l.OnRunway && map.RunwayIndex(map.Node(l.From).Runway) == runway));
        Lane? last = null;
        if (leaving) last = Entry(frame, runway, end, ways);
        else
            foreach (var l in map.Lanes)
                if (l.To == stand.Node && !double.IsInfinity(ways.Cost(l)) && (last == null || ways.Cost(l) < ways.Cost(last))) last = l;
        if (last == null) return null;
        var way = ways.To(last, map.Lanes);
        var b = RailBuilder.From(rail, at, stops);
        var made = Onward(b, rail, at, i, way, 0, runway, end, stand, leaving);
        return made != null && Open(made, at, stand) ? made : null;
    }

    /// <summary>On from where <paramref name="b"/> has come to, on lane <paramref name="on"/> of <paramref name="way"/>, to the stand or the climb.</summary>
    /// <param name="i">The place of the way's first lane in the old rail's.</param>
    private Rail? Onward(RailBuilder b, Rail rail, double from, int i, List<Lane> way, int on, int runway, RunwayEnd end, SiteStand stand, bool leaving)
    {
        var line = new List<SitePoint>();
        double at = Project(way[on].Line, b.Nose), passed = 0;
        for (int k = 0; k < way[on].Line.Length; k++)
        {
            if (k > 0) passed += way[on].Line[k - 1].DistanceTo(way[on].Line[k]);
            if (passed > at + 6) line.Add(way[on].Line[k]);
        }
        foreach (var l in way.Skip(on + 1)) line.AddRange(l.Line.Skip(1));
        List<Lane> lanes = [.. rail.Lanes.Take(i), .. way];
        if (leaving)
        {
            if (line.Count == 0) line.Add(way[^1].Line[^1]);
            return ToRunway(b, line, way, lanes, from, runway, end);
        }
        double left = b.Nose.DistanceTo(line.Count > 0 ? line[0] : stand.At);
        for (int k = 1; k < line.Count; k++) left += line[k - 1].DistanceTo(line[k]);
        if (left < 70) return null;
        ToStand(b, line, way, stand);
        Crossings(b, way, from, -1);
        return b.Build(true, r => new Rail(rail.Frame, r)
        {
            GroundFrom = rail.GroundFrom, GroundTo = b.S, Runway = rail.Runway, Threshold = rail.Threshold, Vacated = rail.Vacated, Via = Names(way), Lanes = lanes,
        });
    }

    /// <summary>The lane the nose wheel is on at a place of a rail; its index in <see cref="Rail.Lanes"/>, -1 when it is on none.</summary>
    private int LaneAt(Rail rail, double at)
    {
        double s = double.IsNaN(rail.Vacated) ? rail.Stops[0].S : rail.GroundFrom;
        for (int i = 0; i < rail.Lanes.Count; i++)
        {
            s = rail.NearestNose(map.Node(rail.Lanes[i].To).At, s);
            if (s > at) return i;
        }
        return -1;
    }

    // ---- past it ----------------------------------------------------------------------------------

    private static readonly double[] Aside = [4, 5.5, 7, 8.5, 10, 12, 15, 19, 24, 30], Leads = [14, 20, 30, 45];

    /// <summary>
    /// Past what stands on the way, on the same taxiway: out to one side, along and back, its wheels on the pavement and the whole of it
    /// clear of <paramref name="obstacles"/>, of buildings and of what is <paramref name="taken"/>. Null when there is no room.
    /// </summary>
    public Rail? Past(Rail rail, double at, int stops, int runway, RunwayEnd end, SiteStand stand, bool leaving, IReadOnlyList<Obstacle> obstacles, Func<Footprint, bool> taken)
    {
        int i = LaneAt(rail, at);
        if (i < 0) return null;
        var frame = rail.Frame;
        double until = Math.Min(rail.Length - 60, stops < rail.Stops.Count ? rail.Stops[stops].S : double.PositiveInfinity), last = double.NaN;
        // how far it has to go until all of it is past
        for (double s = at; s < Math.Min(until, at + 220); s += 2)
        {
            var p = rail.At(s);
            if (Touches(new Footprint(frame, p.X, p.Y, p.Heading), obstacles)) last = s;
            else if (s > last + 25) break;
        }
        if (double.IsNaN(last)) return null;
        _ground ??= new AirfieldGround(map.Site);
        foreach (double d in Aside)
            foreach (double lead in Leads)
                foreach (int side in (int[])[1, -1])
                {
                    double back = last + 2, over = back + Math.Max(lead, 25);
                    if (over > until) continue;
                    var line = new List<SitePoint>();
                    for (double s = at + 2; s <= over; s += 2)
                    {
                        double t = Math.Clamp(Math.Min((s - at) / lead, (over - s) / (over - back)), 0, 1);
                        var (n, q) = (rail.NoseWheel(s), rail.NoseWheel(s + 1));
                        double h = Math.Atan2(q.X - n.X, q.Y - n.Y), off = side * d * t * t * (3 - 2 * t);
                        line.Add(new(n.X + Math.Cos(h) * off, n.Y - Math.Sin(h) * off));
                    }
                    var b = RailBuilder.From(rail, at, stops);
                    int first = b.Count;
                    b.Forward(line, leaving ? RailPart.TaxiOut : RailPart.TaxiIn, PastSpeed, 0.3, 0.6, 12);
                    if (!Fits(b, first, obstacles, taken)) continue;
                    double joined = b.S;
                    int on = LaneAt(rail, over);
                    if (on < 0) continue;
                    if (Onward(b, rail, at, i, [.. rail.Lanes.Skip(i)], on - i, runway, end, stand, leaving) is not { } made) continue;
                    // and once it is on its line again
                    bool clear = true;
                    for (double s = joined; s < Math.Min(made.GroundTo, joined + 40) && clear; s += 2)
                    {
                        var p = made.At(s);
                        clear = !Touches(new Footprint(frame, p.X, p.Y, p.Heading), obstacles);
                    }
                    if (clear) return made;
                }
        return null;
    }

    private static bool Touches(in Footprint f, IReadOnlyList<Obstacle> obstacles)
    {
        foreach (var o in obstacles) if (o.Height < 12 && f.Touches(o.X, o.Y, o.Radius + Room, o.Tall)) return true;
        return false;
    }

    private bool Fits(RailBuilder b, int first, IReadOnlyList<Obstacle> obstacles, Func<Footprint, bool> taken)
    {
        var frame = b.Frame;
        // the outer edge of the main wheels: a twentieth and a half of the span on an A320, less on what is larger
        double track = Math.Min(frame.Span * 0.106, 5.6) + 0.5, half = frame.Span / 2;
        for (int i = first; i < b.Count; i++)
        {
            var p = b[i];
            if (Touches(new Footprint(frame, p.X, p.Y, p.Heading), obstacles)) return false;
            double c = Math.Cos(p.Heading), n = Math.Sin(p.Heading);
            SitePoint At(double ahead, double right) => new(p.X + n * ahead + c * right, p.Y + c * ahead - n * right);
            if (!_ground!.Paved(At(0, track)) || !_ground.Paved(At(0, -track)) || !_ground.Paved(At(frame.Wheelbase, 0))) return false;
            if (i % 3 != 0) continue;
            if (_ground.InBuilding(At(0, half), 1) || _ground.InBuilding(At(0, -half), 1) || _ground.InBuilding(At(frame.Nose, 0), 1) || _ground.InBuilding(At(-frame.Tail, 0), 1)) return false;
            var f = new Footprint(frame, p.X, p.Y, p.Heading, Rail.Margin, 1.5);
            if (taken(f)) return false;
            foreach (var (stand, _, there) in Standing) if (stand.Length == 0 && f.Touches(there)) return false;
        }
        return true;
    }
}
