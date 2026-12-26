using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>An end of a flight between two airports' rails (#2935): a place (ellipsoidal height), true heading, speed over the ground, climb. Angles in radians.</summary>
public readonly record struct FlightEnd(double Lat, double Lon, double H, double Heading, double Speed, double Climb, double Pitch = 0, double Bank = 0);

/// <summary>Where an aircraft under way is: ellipsoidal height, true heading, m/s; angles in radians, a bank to the right above 0.</summary>
public readonly record struct FlightPose(double Lat, double Lon, double H, double Heading, double Pitch, double Bank, double Speed, double Climb)
{
    public Geodetic Place => new(Lat, Lon, H);
}

/// <summary>
/// All there is to say of a flight's way: every peer works out the same <see cref="FlightPath"/> from it. <paramref name="From"/> at
/// <paramref name="Start"/>, <paramref name="To"/> at <paramref name="End"/>, seconds of the flights' clock. <paramref name="Turns"/>:
/// 0 left and left, 1 right and right, 2 left then right, 3 right then left. <paramref name="Out"/>, <paramref name="In"/>: straight on
/// before the first turn and after the last, m. <paramref name="Loops"/>: whole circles more in the last turn, to wait.
/// </summary>
public sealed record FlightLeg(FlightEnd From, FlightEnd To, double Start, double End, double Ceiling, int Turns = 0, double Out = 0, double In = 0, int Loops = 0);

/// <summary>
/// An aircraft's way from the end of one airport's climb to the start of another's approach (#2935): a pure function of the clock, so
/// it is told once and flown the same by everybody. Straight on, a turn, a great circle, a turn, straight in; every piece is a turn
/// of the globe about an axis, so it is exact over any distance and ends exactly where the approach begins. The height climbs to a
/// cruise level as high as the time allows and comes down again.
/// </summary>
public sealed class FlightPath
{
    private const double Radius = 6_371_008.8, G = 9.81;
    /// <summary>Between two kept moments, s.</summary>
    private const double Step = 2;
    /// <summary>How quickly it gains speed, m/s²; how its rate of climb changes; how fast it climbs and sinks, m/s.</summary>
    private const double Gain = 0.15, Bend = 0.35, ClimbRate = 11, SinkRate = 8.5;
    /// <summary>As slow as it waits, m/s; the bank its turns are laid out for.</summary>
    public const double Slowest = 105;
    private const double TurnBank = 0.36;
    /// <summary>Seconds the bank takes to come in, on either side of where the turn begins.</summary>
    private const double Roll = 5;

    private readonly record struct V3(double X, double Y, double Z)
    {
        public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public V3 Cross(V3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(Dot(this));
        public V3 Unit => this * (1 / Length);
        /// <summary>Turned about a unit axis.</summary>
        public V3 About(V3 axis, double angle)
        {
            var (s, c) = Math.SinCos(angle);
            return this * c + axis.Cross(this) * s + axis * (axis.Dot(this) * (1 - c));
        }
    }

    /// <param name="Rate">Radians about the axis for each metre.</param>
    /// <param name="Bend">What it turns round, m: to the right above 0; 0 straight.</param>
    private readonly record struct Piece(V3 From, V3 Axis, double Rate, double Length, double Bend);

    public FlightLeg Leg { get; }
    /// <summary>The way's length, m, and the level it cruises at.</summary>
    public double Length { get; }
    public double Cruise { get; }
    /// <summary>Its speed on the way, m/s.</summary>
    public double CruiseSpeed { get; }
    private readonly Piece[] _pieces;
    private readonly double[] _s, _v, _bank;
    private readonly double _dt;
    private readonly Climbing _up, _down;

    private double Time => Leg.End - Leg.Start;

    private FlightPath(FlightLeg leg, Piece[] pieces)
    {
        (Leg, _pieces) = (leg, pieces);
        Length = pieces.Sum(p => p.Length);
        double time = Math.Max(Time, 1);
        CruiseSpeed = SpeedFor(Length, time, leg.From.Speed, leg.To.Speed);
        int n = Math.Max(2, (int)Math.Ceiling(time / Step));
        _dt = time / n;
        (_s, _v, _bank) = (new double[n + 1], new double[n + 1], new double[n + 1]);
        double g0 = GainTo(CruiseSpeed, leg.From.Speed, time), g1 = GainTo(CruiseSpeed, leg.To.Speed, time);
        for (int i = 0; i <= n; i++)
        {
            double t = i * _dt;
            _v[i] = Toward(leg.From.Speed, CruiseSpeed, g0 * t) + Toward(leg.To.Speed, CruiseSpeed, g1 * (time - t)) - CruiseSpeed;
            if (i > 0) _s[i] = _s[i - 1] + (_v[i - 1] + _v[i]) / 2 * _dt;
        }
        // to the metre where it ends: what the steps leave over is spread over all of it
        double k = Length / _s[n];
        for (int i = 0; i <= n; i++) (_s[i], _v[i]) = (_s[i] * k, _v[i] * k);

        // the bank comes in before the turn and goes out after it
        var sum = new double[n + 2];
        for (int i = 0; i <= n; i++) { double bend = On(_s[i]).Bend; sum[i + 1] = sum[i] + (bend == 0 ? 0 : Math.Atan(_v[i] * _v[i] / (G * bend))); }
        int w = Math.Max(1, (int)Math.Round(Roll / _dt));
        for (int i = 0; i <= n; i++) { int a = Math.Max(0, i - w), b = Math.Min(n, i + w); _bank[i] = (sum[b + 1] - sum[a]) / (b - a + 1); }

        (_up, _down) = Levels(leg, time, out double cruise);
        Cruise = cruise;
    }

    // ---- the speed ----------------------------------------------------------------------------------

    private static double Toward(double from, double to, double by) => from < to ? Math.Min(from + by, to) : Math.Max(from - by, to);
    /// <summary>As much as it takes to have the speed after a third of the time.</summary>
    private static double GainTo(double cruise, double end, double time) => Math.Max(Gain, 3 * Math.Abs(cruise - end) / time);

    private static double Covers(double cruise, double time, double v0, double v1)
    {
        double Loses(double v) => (cruise - v) * Math.Abs(cruise - v) / (2 * GainTo(cruise, v, time));
        return cruise * time - Loses(v0) - Loses(v1);
    }

    private static double SpeedFor(double length, double time, double v0, double v1)
    {
        double lo = 0, hi = Math.Max(1000, 4 * length / time);
        for (int i = 0; i < 80; i++) { double mid = (lo + hi) / 2; if (Covers(mid, time, v0, v1) < length) lo = mid; else hi = mid; }
        return (lo + hi) / 2;
    }

    private static double TimeFor(double length, double cruise, double v0, double v1)
    {
        double lo = 1, hi = 4 * length / Math.Max(cruise, 1) + 4000;
        for (int i = 0; i < 80; i++) { double mid = (lo + hi) / 2; if (Covers(cruise, mid, v0, v1) < length) lo = mid; else hi = mid; }
        return (lo + hi) / 2;
    }

    // ---- the height ---------------------------------------------------------------------------------

    /// <summary>From a height and a rate of climb to a level: the rate changes evenly, holds, and goes to nothing.</summary>
    private readonly struct Climbing
    {
        private readonly double _h0, _c0, _c, _bend, _t1, _t2;
        public double Level { get; }
        public double Time { get; }

        public Climbing(double h0, double c0, double level, double rate, double bend)
        {
            (_h0, _c0, Level, _bend) = (h0, c0, level, bend);
            double Bends(double c) => (c0 + c) / 2 * Math.Abs(c - c0) / bend + c * Math.Abs(c) / (2 * bend);
            double all = level - h0;
            _c = all > 0 ? rate : -rate;
            double held = (all - Bends(_c)) / _c;
            if (held < 0)
            {
                // too near for the whole rate: the one that just gets there
                double lo = -rate - Math.Abs(c0), hi = rate + Math.Abs(c0);
                for (int i = 0; i < 70; i++) { double mid = (lo + hi) / 2; if (Bends(mid) < all) lo = mid; else hi = mid; }
                (_c, held) = ((lo + hi) / 2, 0);
            }
            _t1 = Math.Abs(_c - c0) / bend;
            _t2 = _t1 + held;
            Time = _t2 + Math.Abs(_c) / bend;
        }

        public (double H, double Rate) At(double t)
        {
            if (t >= Time) return (Level, 0);
            double turn = Math.Sign(_c - _c0) * _bend;
            if (t < _t1) return (_h0 + _c0 * t + turn * t * t / 2, _c0 + turn * t);
            if (t < _t2) return (_h0 + (_c0 + _c) / 2 * _t1 + _c * (t - _t1), _c);
            double left = Time - t, back = Math.Sign(_c) * _bend;
            return (Level - back * left * left / 2, back * left);
        }
    }

    /// <summary>The highest level there is time for, up to the ceiling; steeper where there is hardly any time.</summary>
    private static (Climbing Up, Climbing Down) Levels(FlightLeg leg, double time, out double cruise)
    {
        for (double steep = 1; ; steep *= 1.3)
        {
            (Climbing, Climbing) To(double level) => (new(leg.From.H, leg.From.Climb, level, ClimbRate * steep, Bend * steep), new(leg.To.H, -leg.To.Climb, level, SinkRate * steep, Bend * steep));
            bool Fits((Climbing A, Climbing B) c) => c.A.Time + c.B.Time <= time * 0.88;
            double lo = Math.Max(leg.From.H, leg.To.H), hi = Math.Max(lo, leg.Ceiling);
            if (!Fits(To(lo)) && steep < 1000) continue;
            if (!Fits(To(hi))) { for (int i = 0; i < 40; i++) { double mid = (lo + hi) / 2; if (Fits(To(mid))) lo = mid; else hi = mid; } hi = lo; }
            cruise = hi;
            return To(hi);
        }
    }

    // ---- the way on the ground -----------------------------------------------------------------------

    // The globe is a sphere of the geodetic latitude and longitude: places are exact on it, only its metres are 0.3 % off at most.
    private static V3 Dir(double lat, double lon)
    {
        var (sp, cp) = Math.SinCos(lat * Math.PI / 180);
        var (sl, cl) = Math.SinCos(lon * Math.PI / 180);
        return new(cp * cl, cp * sl, sp);
    }

    private static (V3 North, V3 East) Axes(V3 p)
    {
        double c = Math.Sqrt(p.X * p.X + p.Y * p.Y);
        var (sl, cl) = c < 1e-12 ? (0, 1) : (p.Y / c, p.X / c);
        return (new(-p.Z * cl, -p.Z * sl, c), new(-sl, cl, 0));
    }

    /// <summary>The ellipsoid's radii at a place, along the meridian and across it: a heading on it is not quite the one on the sphere.</summary>
    private static (double M, double N) Radii(V3 p, double h)
    {
        double w = 1 - Ellipsoid.Wgs84.E2 * p.Z * p.Z, n = Ellipsoid.Wgs84.A / Math.Sqrt(w);
        return (n * (1 - Ellipsoid.Wgs84.E2) / w + h, n + h);
    }

    private static V3 Heading(V3 p, double heading, double h)
    {
        var (north, east) = Axes(p);
        var (m, n) = Radii(p, h);
        return (north * (Math.Cos(heading) / m) + east * (Math.Sin(heading) / n)).Unit;
    }

    private static Piece Straight(V3 p, V3 way, double length) => new(p, p.Cross(way).Unit, 1 / Radius, length, 0);

    /// <summary>Metres of a turn's radius for a speed.</summary>
    private static double Bends(double speed) => speed * speed / (G * Math.Tan(TurnBank));

    /// <summary>The pieces of a leg's way; null when these turns do not get there.</summary>
    private static Piece[]? Pieces(FlightLeg leg)
    {
        var a = Dir(leg.From.Lat, leg.From.Lon);
        var b = Dir(leg.To.Lat, leg.To.Lon);
        var wayA = Heading(a, leg.From.Heading, leg.From.H);
        var wayB = Heading(b, leg.To.Heading, leg.To.H);
        var first = Straight(a, wayA, leg.Out);
        var a1 = a.About(first.Axis, leg.Out / Radius);
        var axisB = b.Cross(wayB).Unit;
        var b1 = b.About(axisB, -leg.In / Radius);
        var last = new Piece(b1, axisB, 1 / Radius, leg.In, 0);
        // the middles of the two turns: to the left of the way (its axis) or to the right
        double r0 = Bends(leg.From.Speed * 1.3), r1 = Bends(leg.To.Speed * 1.15), p0 = r0 / Radius, p1 = r1 / Radius;
        double left0 = leg.Turns is 0 or 2 ? 1 : -1, left1 = leg.Turns is 0 or 3 ? 1 : -1;
        var c0 = (a1 * Math.Cos(p0) + first.Axis * (left0 * Math.Sin(p0))).Unit;
        var c1 = (b1 * Math.Cos(p1) + axisB * (left1 * Math.Sin(p1))).Unit;
        // the great circle that touches both: its axis q has q·c = ± the sine of their radii
        double d = c0.Dot(c1), k0 = left0 * Math.Sin(p0), k1 = left1 * Math.Sin(p1), det = 1 - d * d;
        var up = c0.Cross(c1);
        if (det < 1e-14) return null;
        double x = (k0 - k1 * d) / det, y = (k1 - k0 * d) / det, rest = 1 - (x * k0 + y * k1);
        if (rest < 0) return null;
        var q = (c0 * x + c1 * y + up * Math.Sqrt(rest / det)).Unit;
        V3 Touches(V3 c, double k) => (c + q * -k).Unit;
        var (t0, t1) = (Touches(c0, k0), Touches(c1, k1));
        static double Round(V3 axis, V3 from, V3 to)
        {
            var (u, v) = (from + axis * -axis.Dot(from), to + axis * -axis.Dot(to));
            double angle = Math.Atan2(axis.Dot(u.Cross(v)), u.Dot(v));
            // (a hair before where it is already is no whole circle)
            return angle < -1e-9 ? angle + 2 * Math.PI : Math.Max(0, angle);
        }
        var (axis0, axis1) = (c0 * left0, c1 * left1);
        double turn0 = Round(axis0, a1, t0), across = Round(q, t0, t1), turn1 = Round(axis1, t1, b1) + 2 * Math.PI * leg.Loops;
        double m0 = Radius * Math.Sin(p0), m1 = Radius * Math.Sin(p1);
        return [first, new(a1, axis0, 1 / m0, turn0 * m0, -left0 * r0), new(t0, q, 1 / Radius, across * Radius, 0), new(t1, axis1, 1 / m1, turn1 * m1, -left1 * r1), last];
    }

    private (V3 P, V3 Way, double Bend) On(double s)
    {
        int i = 0;
        while (i < _pieces.Length - 1 && s > _pieces[i].Length) s -= _pieces[i++].Length;
        ref var it = ref _pieces[i];
        var p = it.From.About(it.Axis, s * it.Rate);
        return (p, it.Axis.Cross(p).Unit, it.Length > 0 ? it.Bend : 0);
    }

    // ---- made and asked -----------------------------------------------------------------------------

    /// <summary>The way a leg says; null when its turns do not lead there.</summary>
    public static FlightPath? Of(FlightLeg leg) => Pieces(leg) is { } p ? new FlightPath(leg, p) : null;

    /// <summary>
    /// The best way from one end to the other that arrives at <paramref name="due"/> or as soon after as it can: the shortest one that
    /// stays clear of the ground, among other turns and longer straight ends.
    /// </summary>
    /// <param name="cruise">Its usual speed high up, m/s.</param>
    /// <param name="ground">The ground's ellipsoidal height, null where it is not known; null: not looked at.</param>
    /// <param name="straight">At least so far straight on first, m.</param>
    /// <param name="onTime">A way that is there in time comes before one that is farther from the ground.</param>
    public static FlightPath Find(FlightEnd from, FlightEnd to, double start, double due, double cruise, double ceiling, Func<double, double, double?>? ground = null, double straight = 0, bool onTime = false)
    {
        var ways = new List<(FlightLeg Leg, double Length, double Last)>();
        foreach (double outward in straight > 0 ? [straight] : Straights)
            foreach (double inward in Straights)
                for (int turns = 0; turns < 4; turns++)
                {
                    var leg = new FlightLeg(from, to, start, 0, ceiling, turns, outward, inward);
                    if (Pieces(leg) is { } p) ways.Add((leg, p.Sum(x => x.Length), 2 * Math.PI / p[3].Rate));
                }
        ways.Sort((a, b) => a.Length.CompareTo(b.Length));
        FlightPath? best = null;
        double clear = double.NegativeInfinity;
        foreach (var (leg, length, loop) in ways.Take(ground == null ? 1 : MostTried))
        {
            var path = Of(Timed(leg, length, loop, due, cruise))!;
            // (they come the shortest first)
            if (onTime && best != null && path.Leg.End > due + 0.01) break;
            double over = ground == null ? 0 : path.Clears(ground);
            if (over > clear) (best, clear) = (path, over);
            if (over >= 0) break;
        }
        return best!;
    }

    private static readonly double[] Straights = [0, 8000, 18000];
    private const int MostTried = 14;

    private static FlightLeg Timed(FlightLeg leg, double length, double loop, double due, double cruise)
    {
        // a short hop is flown lower and slower
        double v = Math.Min(cruise, 130 + length / 1000 * 0.4);
        double soonest = leg.Start + TimeFor(length, v, leg.From.Speed, leg.To.Speed);
        if (due <= soonest) return leg with { End = soonest };
        // later: slower, and then round and round
        int loops = 0;
        while (loops < 40 && leg.Start + TimeFor(length + loops * loop, Slowest, leg.From.Speed, leg.To.Speed) < due) loops++;
        return leg with { End = due, Loops = loops };
    }

    /// <summary>The soonest it can be at the other end.</summary>
    public static double Soonest(FlightEnd from, FlightEnd to, double start, double cruise, double ceiling) => Find(from, to, start, 0, cruise, ceiling).Leg.End;

    /// <summary>
    /// How far over the ground it stays where that is least, less what it should, m: 300, and less near its two ends, which are the
    /// airports' own.
    /// </summary>
    public double Clears(Func<double, double, double?> ground)
    {
        double worst = double.PositiveInfinity;
        for (double s = 1500; s < Length - 1500; s += 1000)
        {
            int i = Array.BinarySearch(_s, s);
            var p = At(Leg.Start + (i < 0 ? ~i : i) * _dt);
            // higher than any ground
            if (p.H > 9500) continue;
            if (ground(p.Lat, p.Lon) is { } g) worst = Math.Min(worst, p.H - g - Math.Min(300, 80 + Math.Min(s, Length - s) * 0.03));
        }
        return worst;
    }

    /// <summary>Where it is at a moment of the flights' clock; straight on after the end.</summary>
    public FlightPose At(double clock)
    {
        double t = clock - Leg.Start, time = Time, late = Math.Max(0, t - time);
        t = Math.Clamp(t, 0, time);
        int i = Math.Min((int)(t / _dt), _s.Length - 2);
        double u = t - i * _dt, v = _v[i] + (_v[i + 1] - _v[i]) * u / _dt, s = _s[i] + (_v[i] + v) / 2 * u;
        var (p, way, _) = On(s);
        if (late > 0) p = p.About(p.Cross(way).Unit, late * v / Radius);
        var (hUp, cUp) = _up.At(t);
        var (hDown, cDown) = _down.At(time - t);
        double h = hUp + hDown - Cruise, climb = cUp - cDown;
        var (north, east) = Axes(p);
        if (late > 0) way = _pieces[^1].Axis.Cross(p).Unit;
        var (m, n) = Radii(p, h);
        // the nose is a little over the path, more when it is slow; at both ends as the airport's rail has it
        double flat = Math.Atan2(climb, Math.Max(v, 1)) + Math.Clamp(0.075 - v * 0.0002, 0.03, 0.07), bank = _bank[i] + (_bank[i + 1] - _bank[i]) * u / _dt;
        double begins = Ease(t / 12), ends = Ease((time - t) / 12);
        double pitch = Leg.From.Pitch * (1 - begins) + flat * (begins + ends - 1) + Leg.To.Pitch * (1 - ends);
        bank = Leg.From.Bank * (1 - begins) + bank * (begins + ends - 1) + Leg.To.Bank * (1 - ends);
        return new(Math.Asin(Math.Clamp(p.Z, -1, 1)) * 180 / Math.PI, Math.Atan2(p.Y, p.X) * 180 / Math.PI, h, Math.Atan2(way.Dot(east) * n, way.Dot(north) * m), pitch, bank, v, climb);
    }

    private static double Ease(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>The state to go on from, for another way from that moment on.</summary>
    public FlightEnd EndAt(double clock)
    {
        var p = At(clock);
        return new(p.Lat, p.Lon, p.H, p.Heading, p.Speed, p.Climb, p.Pitch, p.Bank);
    }
}
