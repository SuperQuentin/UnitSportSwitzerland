using System;
using System.Collections.Generic;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>What an aircraft does along a stretch of its rail.</summary>
public enum RailPart : byte { Approach, Rollout, TaxiIn, Dock, Push, TaxiOut, LineUp, TakeOff, Climb, GoAround }

/// <summary>Where an aircraft is and how it is turned: the main wheels' place in site metres, the height over the ground, angles in radians.</summary>
public readonly record struct RailPose(double X, double Y, double H, double Heading, double Pitch, double Bank);

/// <summary>Why a rail stops: until it is cleared nothing goes past it.</summary>
public enum StopKind : byte { PushEnd, Cross, EnterRunway, TakeOff }

/// <summary>A place to wait. <see cref="Clear"/>: where a crossed runway is left with the whole aircraft.</summary>
public sealed record RailStop(double S, StopKind Kind, int Runway, double Clear);

/// <summary>
/// The line an aircraft follows, worked out whole before it moves (#2606): places every metre on the ground and wider in the air,
/// each with the speed allowed there. Turned as it would roll: forwards the nose wheel is on the line and the main wheels are
/// drawn after it, pushed back the main wheels are on it. What waits, and for whom, is <see cref="AirportTraffic"/>'s.
/// </summary>
public sealed class Rail
{
    internal struct Point
    {
        public double S, X, Y, H, Heading, Pitch, Bank, V, Acc, Dec;
        public RailPart Part;
    }

    /// <summary>The step between two outlines kept for conflicts, m.</summary>
    public const double Step = 5;

    private readonly Point[] _p;
    public AirFrame Frame { get; }
    public double Length => _p[^1].S;
    public IReadOnlyList<RailStop> Stops { get; }
    /// <summary>Where the ground part that others must keep clear of starts and ends (a landing's before the runway is left, a take-off's lining up).</summary>
    public double GroundFrom { get; init; }
    public double GroundTo { get; init; }
    /// <summary>Where it touches down or lifts off; NaN when it does neither.</summary>
    public double Runway { get; init; } = double.NaN;
    /// <summary>A landing's: past the threshold, and off the runway with the whole aircraft.</summary>
    public double Threshold { get; init; } = double.NaN;
    public double Vacated { get; init; } = double.NaN;
    /// <summary>Taxiways used, in order, as pilots are told them.</summary>
    public IReadOnlyList<string> Via { get; init; } = [];
    /// <summary>The lanes it follows on the ground, in order.</summary>
    internal IReadOnlyList<Lane> Lanes { get; init; } = [];
    /// <summary>The outlines every <see cref="Step"/> from <see cref="GroundFrom"/>, with room round them.</summary>
    public Footprint[] Outlines { get; private set; } = [];

    /// <summary>Kept free round a moving aircraft, m: two of them stay twice this apart.</summary>
    public const double Margin = 1.6;

    internal Rail(AirFrame frame, List<Point> points, IReadOnlyList<RailStop> stops, bool endsStopped)
    {
        Frame = frame;
        Stops = stops;
        _p = [.. points];
        if (endsStopped) _p[^1].V = 0;
        // no faster anywhere than what still slows down in time for what follows
        for (int i = _p.Length - 2; i >= 0; i--)
            _p[i].V = Math.Min(_p[i].V, Math.Sqrt(_p[i + 1].V * _p[i + 1].V + 2 * _p[i].Dec * (_p[i + 1].S - _p[i].S)));
    }

    /// <summary>The same places and stops, for the numbers set beside them.</summary>
    internal Rail(AirFrame frame, Rail from) => (Frame, _p, Stops) = (frame, from._p, from.Stops);

    /// <summary>This rail joined from another way in the air: what <paramref name="b"/> has, then this from the place nearest on.</summary>
    internal Rail After(RailBuilder b, SitePoint joint)
    {
        int near = 0;
        double best = double.PositiveInfinity;
        for (int i = 0; i < _p.Length && _p[i].Part == RailPart.Approach; i++)
        {
            double d = (_p[i].X - joint.X) * (_p[i].X - joint.X) + (_p[i].Y - joint.Y) * (_p[i].Y - joint.Y);
            if (d < best) (best, near) = (d, i);
        }
        near = Math.Min(near + 2, _p.Length - 1);
        double shift = b.S + Math.Max(1, new SitePoint(_p[near].X, _p[near].Y).DistanceTo(joint)) - _p[near].S;
        double turned = Math.Round((b.Last.Heading - _p[near].Heading) / (2 * Math.PI)) * 2 * Math.PI;
        var all = new List<Point>();
        for (int i = 0; i < b.Count; i++) all.Add(b[i]);
        for (int i = near; i < _p.Length; i++) { var q = _p[i]; q.S += shift; q.Heading += turned; all.Add(q); }
        var stops = new List<RailStop>();
        foreach (var s in Stops) stops.Add(s with { S = s.S + shift, Clear = s.Clear + shift });
        return new Rail(Frame, all, stops, true)
        {
            GroundFrom = GroundFrom + shift, GroundTo = GroundTo + shift, Runway = Runway + shift, Threshold = Threshold + shift, Vacated = Vacated + shift, Via = Via, Lanes = Lanes,
        }.Seal();
    }

    internal Rail Seal()
    {
        int n = Math.Max(1, (int)Math.Ceiling((GroundTo - GroundFrom) / Step) + 1);
        Outlines = new Footprint[n];
        for (int i = 0; i < n; i++)
        {
            var at = At(Math.Min(GroundTo, GroundFrom + i * Step));
            Outlines[i] = new Footprint(Frame, at.X, at.Y, at.Heading, Margin, Step / 2);
        }
        return this;
    }

    /// <summary>The outline's index at a place along the rail: behind the ground part the first.</summary>
    public int OutlineAt(double s) => Math.Clamp((int)Math.Floor((s - GroundFrom) / Step), 0, Outlines.Length - 1);

    private int Find(double s)
    {
        int lo = 0, hi = _p.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_p[mid].S <= s) lo = mid; else hi = mid;
        }
        return lo;
    }

    public RailPose At(double s)
    {
        int i = Find(s);
        ref var a = ref _p[i];
        ref var b = ref _p[Math.Min(i + 1, _p.Length - 1)];
        double t = b.S > a.S ? Math.Clamp((s - a.S) / (b.S - a.S), 0, 1) : 0;
        return new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.H + (b.H - a.H) * t, a.Heading + (b.Heading - a.Heading) * t,
            a.Pitch + (b.Pitch - a.Pitch) * t, a.Bank + (b.Bank - a.Bank) * t);
    }

    public RailPart PartAt(double s) => _p[Find(s)].Part;

    /// <summary>The fastest allowed at a place, and how quickly speed changes there.</summary>
    public (double V, double Acc, double Dec) SpeedAt(double s) => SpeedAt(s, Find(s));

    private (double V, double Acc, double Dec) SpeedAt(double s, int i)
    {
        ref var a = ref _p[i];
        ref var b = ref _p[Math.Min(i + 1, _p.Length - 1)];
        double t = b.S > a.S ? Math.Clamp((s - a.S) / (b.S - a.S), 0, 1) : 0;
        // by the square: that is what is linear in the distance under a steady change
        return (Math.Sqrt(a.V * a.V + (b.V * b.V - a.V * a.V) * t), a.Acc, a.Dec);
    }

    /// <summary>Seconds from one place to another at the speeds allowed, stops not counted.</summary>
    public double TimeBetween(double from, double to)
    {
        double t = 0;
        int i = Find(from);
        for (double s = from; s < to;)
        {
            double step = Math.Min(to - s, 20), at = s + step / 2;
            // on from the last place: the way ahead is asked for every aircraft in the air, every step
            while (i < _p.Length - 2 && _p[i + 1].S <= at) i++;
            double v = Math.Max(0.5, SpeedAt(at, i).V);
            t += step / v;
            s += step;
        }
        return t;
    }

    internal ReadOnlySpan<Point> Points => _p;

    /// <summary>Where the nose wheel comes nearest a point, looked for from a place on.</summary>
    internal double NearestNose(SitePoint at, double from) => RailBuilder.Nearest(_p, Frame.Wheelbase, at, from);

    /// <summary>The nose wheel's place there.</summary>
    public SitePoint NoseWheel(double s)
    {
        var p = At(s);
        return new(p.X + Math.Sin(p.Heading) * Frame.Wheelbase, p.Y + Math.Cos(p.Heading) * Frame.Wheelbase);
    }
}

/// <summary>Builds a <see cref="Rail"/> piece by piece, each going on from where the last ended.</summary>
internal sealed class RailBuilder(AirFrame frame)
{
    private const double Metre = 1.0;
    /// <summary>Sideways acceleration passengers are given in a taxiway's turn, m/s².</summary>
    private const double Side = 0.8;
    /// <summary>The fastest it turns on the ground, rad/s.</summary>
    private const double Swing = 0.2;
    /// <summary>The nose wheel's turn at a corner without a mapped curve, m.</summary>
    private const double Turn = 30;

    private readonly List<Rail.Point> _p = [];
    private readonly List<RailStop> _stops = [];

    public double S => _p.Count > 0 ? _p[^1].S : 0;
    public int Count => _p.Count;
    public Rail.Point Last => _p[^1];
    public Rail.Point this[int i] => _p[i];
    public AirFrame Frame => frame;
    public void Stop(double s, StopKind kind, int runway = -1, double clear = double.NaN) => _stops.Add(new RailStop(s, kind, runway, clear));

    /// <summary>One that goes on from a place on a rail: the same places up to there, and the first <paramref name="stops"/> of its stops.</summary>
    public static RailBuilder From(Rail rail, double at, int stops)
    {
        var b = new RailBuilder(rail.Frame);
        foreach (ref readonly var p in rail.Points)
        {
            if (p.S >= at - 1e-3) break;
            b._p.Add(p);
        }
        var (q, (v, acc, dec)) = (rail.At(at), rail.SpeedAt(at));
        b._p.Add(new Rail.Point { S = at, X = q.X, Y = q.Y, H = q.H, Heading = q.Heading, Pitch = q.Pitch, Bank = q.Bank, V = v, Acc = acc, Dec = dec, Part = rail.PartAt(at) });
        for (int i = 0; i < stops; i++) b._stops.Add(rail.Stops[i]);
        return b;
    }

    public static double Rad(double deg) => deg * Math.PI / 180;
    /// <summary>An angle's difference, -π..π.</summary>
    public static double Wrap(double a) => Math.IEEERemainder(a, 2 * Math.PI);

    public SitePoint Nose => new(Last.X + Math.Sin(Last.Heading) * frame.Wheelbase, Last.Y + Math.Cos(Last.Heading) * frame.Wheelbase);

    public void Add(double x, double y, double h, double heading, double pitch, double bank, double v, double acc, double dec, RailPart part)
    {
        double s = 0;
        if (_p.Count > 0)
        {
            var l = _p[^1];
            s = l.S + Math.Sqrt((x - l.X) * (x - l.X) + (y - l.Y) * (y - l.Y));
            if (s - l.S < 1e-3) return;
            heading = l.Heading + Wrap(heading - l.Heading);
        }
        _p.Add(new Rail.Point { S = s, X = x, Y = y, H = h, Heading = heading, Pitch = pitch, Bank = bank, V = v, Acc = acc, Dec = dec, Part = part });
    }

    /// <summary>Standing with the nose wheel on a point.</summary>
    public void Stand(SitePoint nose, double headingDeg, RailPart part)
    {
        double h = Rad(headingDeg);
        Add(nose.X - Math.Sin(h) * frame.Wheelbase, nose.Y - Math.Cos(h) * frame.Wheelbase, 0, h, 0, 0, 1, 0.4, 0.5, part);
    }

    /// <summary>Rolls forwards, the nose wheel along the line (from where it is now); corners are rounded.</summary>
    public void Forward(IReadOnlyList<SitePoint> line, RailPart part, double speed, double acc, double dec, double radius = Turn)
    {
        var path = new List<SitePoint> { Nose };
        foreach (var q in line) if (q.DistanceTo(path[^1]) > 0.5) path.Add(q);
        if (path.Count < 2) return;
        double wb = frame.Wheelbase;
        int first = _p.Count;
        foreach (var n in Resample(Round(path, radius), Metre))
        {
            // the main wheels are drawn after the nose wheel
            var l = _p[^1];
            double h = Math.Atan2(n.X - l.X, n.Y - l.Y);
            double x = n.X - Math.Sin(h) * wb, y = n.Y - Math.Cos(h) * wb;
            // so sharp a corner that the main wheels hardly move: the nose swings round them
            if ((x - l.X) * (x - l.X) + (y - l.Y) * (y - l.Y) < 0.01) { x = l.X + Math.Sin(h) * 0.1; y = l.Y + Math.Cos(h) * 0.1; }
            Add(x, y, 0, h, 0, 0, speed, acc, dec, part);
        }
        Curves(first);
    }

    /// <summary>Slows down where it turns.</summary>
    private void Curves(int first)
    {
        const int half = 4;
        for (int i = first; i < _p.Count; i++)
        {
            int a = Math.Max(first - 1, i - half), b = Math.Min(_p.Count - 1, i + half);
            double ds = _p[b].S - _p[a].S;
            if (ds < 0.5) continue;
            double k = Math.Abs(_p[b].Heading - _p[a].Heading) / ds, here = 0;
            // over its few metres a corner in one step looks gentle: the steps beside it by themselves
            for (int n = Math.Max(1, i); n <= Math.Min(_p.Count - 1, i + 1); n++)
                here = Math.Max(here, Math.Abs(_p[n].Heading - _p[n - 1].Heading) / Math.Max(0.05, _p[n].S - _p[n - 1].S));
            var p = _p[i];
            // and where it swings round its main wheels it does so at a person's walking pace, not in one step
            if (k > 1e-4) p.V = Math.Min(p.V, Math.Min(Math.Max(1.5, Math.Sqrt(Side / k)), Math.Max(0.12, Swing / Math.Max(k, here))));
            _p[i] = p;
        }
    }

    /// <summary>Pushed back: the main wheels along the line (from where they are now), the nose after them.</summary>
    public void Back(IReadOnlyList<SitePoint> line, double speed, double radius)
    {
        var path = new List<SitePoint> { new(Last.X, Last.Y) };
        foreach (var q in line) if (q.DistanceTo(path[^1]) > 0.5) path.Add(q);
        if (path.Count < 2) return;
        var fine = Resample(Round(path, radius), Metre);
        double had = Last.Heading;
        int first = _p.Count;
        var turned = new double[fine.Count];
        for (int i = 0; i < fine.Count; i++)
        {
            var before = i > 0 ? fine[i - 1] : path[0];
            double h = Math.Atan2(before.X - fine[i].X, before.Y - fine[i].Y);
            // eased from how it stood to how the line runs
            double ease = Math.Clamp((i + 1) / 12.0, 0, 1);
            turned[i] = had + Wrap(h - had) * ease;
            if (i > 0) turned[i] = turned[i - 1] + Wrap(turned[i] - turned[i - 1]);
        }
        // a corner the line has no room to round is turned over the metres before and after it, not on the spot
        for (int i = 0; i < fine.Count; i++)
        {
            int reach = Math.Min(8, Math.Min(i, fine.Count - 1 - i));
            double sum = 0;
            for (int k = i - reach; k <= i + reach; k++) sum += turned[k];
            Add(fine[i].X, fine[i].Y, 0, sum / (2 * reach + 1), 0, 0, speed, 0.25, 0.25, RailPart.Push);
        }
        Curves(first);
    }

    /// <summary>Turns the last stretch so that it ends exactly on a heading with the nose wheel on a point.</summary>
    public void Settle(SitePoint nose, double headingDeg, double over)
    {
        var l = _p[^1];
        double wb = frame.Wheelbase, turn = Wrap(Rad(headingDeg) - l.Heading);
        for (int i = _p.Count - 1; i >= 0 && l.S - _p[i].S < over; i--)
        {
            double t = 1 - (l.S - _p[i].S) / over;
            t = t * t * (3 - 2 * t);
            var p = _p[i];
            double nx = p.X + Math.Sin(p.Heading) * wb, ny = p.Y + Math.Cos(p.Heading) * wb;
            p.Heading += turn * t;
            if (i == _p.Count - 1) (nx, ny) = (nose.X, nose.Y);
            (p.X, p.Y) = (nx - Math.Sin(p.Heading) * wb, ny - Math.Cos(p.Heading) * wb);
            _p[i] = p;
        }
        // the places moved a little: the lengths again
        for (int i = 1; i < _p.Count; i++)
        {
            if (l.S - _p[i].S > over + 2) continue;
            var p = _p[i];
            p.S = _p[i - 1].S + Math.Max(0.01, Math.Sqrt((p.X - _p[i - 1].X) * (p.X - _p[i - 1].X) + (p.Y - _p[i - 1].Y) * (p.Y - _p[i - 1].Y)));
            _p[i] = p;
        }
    }

    /// <summary>Slower over the last metres.</summary>
    public void SlowEnd(double metres, double speed, RailPart part)
    {
        double end = S;
        for (int i = _p.Count - 1; i >= 0 && end - _p[i].S < metres; i--)
        {
            var p = _p[i];
            p.V = Math.Min(p.V, speed);
            p.Part = part;
            _p[i] = p;
        }
    }

    /// <summary>Where along the rail the nose wheel comes nearest a point, looked for from a place on.</summary>
    public double NearestNose(SitePoint at, double from) => Nearest(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_p), frame.Wheelbase, at, from);

    internal static double Nearest(ReadOnlySpan<Rail.Point> p, double wheelbase, SitePoint at, double from)
    {
        double best = double.PositiveInfinity, s = from;
        for (int i = 0; i < p.Length; i++)
        {
            if (p[i].S < from) continue;
            double x = p[i].X + Math.Sin(p[i].Heading) * wheelbase, y = p[i].Y + Math.Cos(p[i].Heading) * wheelbase;
            double d = Math.Sqrt((x - at.X) * (x - at.X) + (y - at.Y) * (y - at.Y));
            if (d < best) (best, s) = (d, p[i].S);
            else if (best < 12 && d > best + 60) break;   // passed: it may come by again later
        }
        return s;
    }

    /// <summary>The last place between two where the nose is still this far from a line; NaN when it never is.</summary>
    public double LastOff(SitePoint a, SitePoint b, double distance, double from, double to)
    {
        double len = a.DistanceTo(b), ux = (b.X - a.X) / len, uy = (b.Y - a.Y) / len;
        for (int i = _p.Count - 1; i >= 0 && _p[i].S >= from; i--)
        {
            if (_p[i].S > to) continue;
            double x = _p[i].X + Math.Sin(_p[i].Heading) * frame.Nose - a.X, y = _p[i].Y + Math.Cos(_p[i].Heading) * frame.Nose - a.Y;
            if (Math.Abs(x * uy - y * ux) >= distance) return _p[i].S;
        }
        return double.NaN;
    }

    /// <summary>The first place from <paramref name="from"/> on where the whole aircraft is this far from a line.</summary>
    public double ClearOf(SitePoint a, SitePoint b, double distance, double from)
    {
        double len = a.DistanceTo(b), ux = (b.X - a.X) / len, uy = (b.Y - a.Y) / len, most = 0;
        double Off(int i, double ahead)
        {
            double x = _p[i].X + Math.Sin(_p[i].Heading) * ahead - a.X, y = _p[i].Y + Math.Cos(_p[i].Heading) * ahead - a.Y;
            double along = x * ux + y * uy, side = Math.Abs(x * uy - y * ux), past = Math.Max(0, Math.Max(-along, along - len));
            return Math.Sqrt(side * side + past * past);
        }
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < _p.Count; i++)
            {
                if (_p[i].S < from) continue;
                if (pass == 0 && _p[i].S > from + 600) break;
                double off = Math.Min(Off(i, -frame.Tail), Off(i, frame.Nose));
                most = Math.Max(most, off);
                if (off >= distance) return _p[i].S;
            }
            // a taxiway closer than the holding distance: as far off as it gets
            distance = Math.Min(distance, most * 0.95);
        }
        return S;
    }

    public Rail Build(bool endsStopped, Func<Rail, Rail> finish) => finish(new Rail(frame, _p, _stops, endsStopped)).Seal();

    /// <summary>A line with its corners rounded, as far as the lengths beside them allow.</summary>
    public static List<SitePoint> Round(List<SitePoint> path, double radius)
    {
        path = Straighten(path, 0.4);
        var l = new List<SitePoint> { path[0] };
        for (int i = 1; i < path.Count - 1; i++)
        {
            var (a, p, b) = (path[i - 1], path[i], path[i + 1]);
            double la = a.DistanceTo(p), lb = p.DistanceTo(b);
            var u = (p - a) * (1 / la);
            var v = (b - p) * (1 / lb);
            double angle = Math.Acos(Math.Clamp(u.X * v.X + u.Y * v.Y, -1, 1));
            if (angle < 0.03) { l.Add(p); continue; }
            double t = Math.Min(radius * Math.Tan(Math.Min(angle, 2.6) / 2), 0.5 * Math.Min(la, lb));
            var from = p - u * t;
            var to = p + v * t;
            int n = Math.Clamp((int)(t / 1.5), 2, 40);
            for (int k = 0; k <= n; k++)
            {
                double w = k / (double)n;
                l.Add(from * ((1 - w) * (1 - w)) + p * (2 * w * (1 - w)) + to * (w * w));
            }
        }
        l.Add(path[^1]);
        return l;
    }

    /// <summary>Without the points a straight stretch does not need: beside one a corner would have no room to be round.</summary>
    private static List<SitePoint> Straighten(List<SitePoint> path, double within)
    {
        var keep = new bool[path.Count];
        keep[0] = keep[^1] = true;
        var todo = new Stack<(int, int)>();
        todo.Push((0, path.Count - 1));
        while (todo.TryPop(out var t))
        {
            var (a, b) = t;
            var d = path[b] - path[a];
            double len = d.Length, most = within;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                var q = path[i] - path[a];
                double along = len > 1e-6 ? Math.Clamp((q.X * d.X + q.Y * d.Y) / (len * len), 0, 1) : 0, off = (q - d * along).Length;
                if (off > most) (most, at) = (off, i);
            }
            if (at < 0) continue;
            keep[at] = true;
            todo.Push((a, at));
            todo.Push((at, b));
        }
        var l = new List<SitePoint>();
        for (int i = 0; i < path.Count; i++) if (keep[i]) l.Add(path[i]);
        return l;
    }

    /// <summary>The points a step apart along a line, the first left out, the last kept.</summary>
    public static List<SitePoint> Resample(List<SitePoint> path, double step)
    {
        var l = new List<SitePoint>();
        double due = step;
        for (int i = 1; i < path.Count; i++)
        {
            double len = path[i - 1].DistanceTo(path[i]);
            if (len < 1e-9) continue;
            for (; due <= len; due += step) l.Add(path[i - 1] + (path[i] - path[i - 1]) * (due / len));
            due -= len;
        }
        if (l.Count == 0 || l[^1].DistanceTo(path[^1]) > 1e-6) l.Add(path[^1]);
        return l;
    }
}
