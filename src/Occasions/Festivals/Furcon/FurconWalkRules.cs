// Plain C#, no Godot: linked into the unit tests (docs/notes/occasions/festival-furcon.md, "Outdoors (phase 3)").

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// A polyline in metres east and north of a point (the hotel's), measured along: where a distance along it is, and how far along a point is.
/// The walk's route and the lead's place on it come from this one reading, on the server and on every client.
/// </summary>
public sealed class WalkPath
{
    private readonly (double East, double North)[] _p;
    private readonly double[] _cum;

    public WalkPath(IReadOnlyList<(double East, double North)> points)
    {
        if (points.Count < 2) throw new ArgumentException("a path needs two points");
        _p = points.ToArray();
        _cum = new double[_p.Length];
        for (int i = 1; i < _p.Length; i++) _cum[i] = _cum[i - 1] + Dist(_p[i - 1], _p[i]);
    }

    public int Count => _p.Length;

    public double Length => _cum[^1];

    public (double East, double North) Point(int i) => _p[i];

    /// <summary>Distance along the path of its i-th point.</summary>
    public double AlongOf(int i) => _cum[i];

    private static double Dist((double East, double North) a, (double East, double North) b) => Math.Sqrt((a.East - b.East) * (a.East - b.East) + (a.North - b.North) * (a.North - b.North));

    /// <summary>The point <paramref name="d"/> metres along the path (clamped to its ends).</summary>
    public (double East, double North) At(double d)
    {
        d = Math.Clamp(d, 0, Length);
        int i = Array.BinarySearch(_cum, d);
        if (i >= 0) return _p[i];
        i = ~i;   // the first point past d
        double seg = _cum[i] - _cum[i - 1], t = seg <= 0 ? 0 : (d - _cum[i - 1]) / seg;
        return (_p[i - 1].East + (_p[i].East - _p[i - 1].East) * t, _p[i - 1].North + (_p[i].North - _p[i - 1].North) * t);
    }

    /// <summary>The direction of travel at <paramref name="d"/> as a bearing in radians counter-clockwise from east (0 east, pi/2 north).</summary>
    public double HeadingAt(double d)
    {
        double a = Math.Clamp(d - 1, 0, Length), b = Math.Clamp(d + 1, 0, Length);
        var (e0, n0) = At(a);
        var (e1, n1) = At(b);
        return Math.Atan2(n1 - n0, e1 - e0);
    }

    /// <summary>
    /// <see cref="Project(double, double)"/> over the stretch of the path within <paramref name="window"/> metres of <paramref name="hint"/> along it: a route that
    /// goes out and comes back over the same ground (the walk's does) runs two legs through one point, and a member walking with the lead is on the lead's.
    /// </summary>
    public (double Along, double Off) ProjectNear(double east, double north, double hint, double window)
    {
        double bestOff = double.MaxValue, bestAlong = Math.Clamp(hint, 0, Length), bestGap = double.MaxValue;
        // two legs over one ground are equally near: of the candidates within a metre of the nearest, the one closest to the hint wins
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 1; i < _p.Length; i++)
            {
                if (_cum[i] < hint - window || _cum[i - 1] > hint + window) continue;
                double sx = _p[i].East - _p[i - 1].East, sy = _p[i].North - _p[i - 1].North, len2 = sx * sx + sy * sy;
                double t = len2 <= 0 ? 0 : Math.Clamp(((east - _p[i - 1].East) * sx + (north - _p[i - 1].North) * sy) / len2, 0, 1);
                double px = _p[i - 1].East + sx * t, py = _p[i - 1].North + sy * t;
                double off = Math.Sqrt((east - px) * (east - px) + (north - py) * (north - py));
                double along = _cum[i - 1] + Math.Sqrt(len2) * t, gap = Math.Abs(along - hint);
                if (gap > window) continue;
                if (pass == 0) { if (off < bestOff) bestOff = off; }
                else if (off <= bestOff + 1.0 && gap < bestGap) { bestGap = gap; bestAlong = along; }
            }
        }
        return (bestAlong, bestOff == double.MaxValue ? double.PositiveInfinity : bestOff);
    }

    /// <summary>How far along the path the nearest point to (east, north) is, and how far off it that point lies.</summary>
    public (double Along, double Off) Project(double east, double north)
    {
        double bestOff = double.MaxValue, bestAlong = 0;
        for (int i = 1; i < _p.Length; i++)
        {
            double sx = _p[i].East - _p[i - 1].East, sy = _p[i].North - _p[i - 1].North, len2 = sx * sx + sy * sy;
            double t = len2 <= 0 ? 0 : Math.Clamp(((east - _p[i - 1].East) * sx + (north - _p[i - 1].North) * sy) / len2, 0, 1);
            double px = _p[i - 1].East + sx * t, py = _p[i - 1].North + sy * t;
            double off = Math.Sqrt((east - px) * (east - px) + (north - py) * (north - py));
            if (off < bestOff) { bestOff = off; bestAlong = _cum[i - 1] + Math.Sqrt(len2) * t; }
        }
        return (bestAlong, bestOff);
    }
}

/// <summary>What happened in one step of the walk (the server tells the members at a stop, at the finish).</summary>
public enum WalkEvent { None, Started, Waiting, Resumed, ArrivedAtStop, LeftStop, Finished }

/// <summary>
/// The lead's walk along a <see cref="WalkPath"/>, as the server holds it (#2342): the lead sets off once someone has joined, walks at
/// <see cref="WalkRules.Pace"/>, waits for a member who falls more than <see cref="WalkRules.LagMax"/> behind, and stops
/// <see cref="WalkRules.StopSeconds"/> at each photo stop. Pure and stepped by hand: the unit tests run a whole walk in a loop.
/// </summary>
public sealed class WalkRun
{
    private readonly double[] _stops;
    private double _paused;

    public WalkRun(WalkPath path, double[] stopAlongs)
    {
        Path = path;
        _stops = stopAlongs;
    }

    public WalkPath Path { get; }

    /// <summary>Metres the lead has walked.</summary>
    public double Along { get; private set; }

    /// <summary>The photo stop the lead is at (its index) or -1.</summary>
    public int AtStop { get; private set; } = -1;

    /// <summary>The next stop ahead (its index), or the number of stops when none is left.</summary>
    public int NextStop { get; private set; }

    public bool Started { get; private set; }

    public bool Waiting { get; private set; }

    public bool Done { get; private set; }

    public int Stops => _stops.Length;

    /// <summary>Where a stop is, metres along the path.</summary>
    public double StopAlong(int i) => _stops[i];

    /// <summary>
    /// One step of <paramref name="dt"/> seconds. <paramref name="members"/> is how many walk with the lead; <paramref name="behind"/> how many metres the
    /// farthest member of them lags (0 with none). The lead does not leave with no one. Returns what began.
    /// </summary>
    public WalkEvent Step(double dt, int members, double behind)
    {
        if (Done) return WalkEvent.None;
        if (!Started)
        {
            if (members <= 0) return WalkEvent.None;
            Started = true;
            return WalkEvent.Started;
        }
        if (_paused > 0)
        {
            _paused -= dt;
            if (_paused > 0) return WalkEvent.None;
            _paused = 0;
            int left = AtStop;
            AtStop = -1;
            return left >= 0 ? WalkEvent.LeftStop : WalkEvent.None;
        }
        if (behind > WalkRules.LagMax)
        {
            bool first = !Waiting;
            Waiting = true;
            return first ? WalkEvent.Waiting : WalkEvent.None;
        }
        bool resumed = Waiting;
        Waiting = false;
        Along = Math.Min(Path.Length, Along + WalkRules.Pace * dt);
        if (NextStop < _stops.Length && Along >= _stops[NextStop])
        {
            Along = _stops[NextStop];
            AtStop = NextStop++;
            _paused = WalkRules.StopSeconds;
            return WalkEvent.ArrivedAtStop;
        }
        if (Along >= Path.Length)
        {
            Done = true;
            return WalkEvent.Finished;
        }
        return resumed ? WalkEvent.Resumed : WalkEvent.None;
    }
}

/// <summary>What a member did on the walk: the stops they stood at while the lead stopped, and whether they were there at the end.</summary>
public sealed class WalkMember
{
    public HashSet<int> Stops { get; } = [];

    public double Along { get; set; }

    public bool Paid { get; set; }
}

/// <summary>The walk's numbers and its pure rules (#2342): who counts as walking, what the stamp wants, what a group photo is worth.</summary>
public static class WalkRules
{
    /// <summary>The lead's pace, m/s (a stroll, the festival walk's too).</summary>
    public const double Pace = 1.2;

    /// <summary>Seconds the lead stands at a photo stop.</summary>
    public const double StopSeconds = 25;

    /// <summary>A member farther behind the lead than this holds the lead up, m.</summary>
    public const double LagMax = 30;

    /// <summary>Within this of the lead (or of the start, before it sets off) a body may join, m.</summary>
    public const double JoinReach = 15;

    /// <summary>At a stop, a member within this of the stop's point counts as there, m.</summary>
    public const double StopReach = 14;

    /// <summary>A member farther than this from the path is off the walk (a straggler who left it), m.</summary>
    public const double OffPathMax = 40;

    /// <summary>The stamp for walking it to the end: Batzen.</summary>
    public const int StampBatzen = 8;

    /// <summary>A member who stood at every stop and is near the end when the lead finishes has walked it (the stamp), a member who missed one has not.</summary>
    public static bool Walked(WalkMember m, int stops, double along, double length) => m.Stops.Count >= stops && length - along <= StopReach * 2;

    /// <summary>A group photo's reach: suits farther from the photographer than this are not in the shot, m.</summary>
    public const double PhotoReach = 18;

    /// <summary>The share of the frame's half-angle a suit must lie in to count as in the photo (the print is square; the corners do not count).</summary>
    public const double FrameShare = 0.9;

    /// <summary>The most suits a group photo pays for.</summary>
    public const int PhotoSuitsMax = 8;

    /// <summary>The group photo's bonus, Batzen: one for each suit in the frame past the first, up to <see cref="PhotoSuitsMax"/> (a lone suit is a selfie).</summary>
    public static int PhotoBonus(int suits) => Math.Clamp(suits, 0, PhotoSuitsMax) <= 1 ? 0 : Math.Clamp(suits, 0, PhotoSuitsMax) - 1;

    /// <summary>
    /// Whether a body at (<paramref name="dx"/>, <paramref name="dy"/>) metres from the camera along its compass axes (east, north) is in a square frame
    /// of <paramref name="fovDeg"/> aimed at <paramref name="yawDeg"/> (from north) and <paramref name="pitchDeg"/>, within <see cref="PhotoReach"/>.
    /// <paramref name="dz"/> is its height over the camera.
    /// </summary>
    public static bool InFrame(double dx, double dy, double dz, double yawDeg, double pitchDeg, double fovDeg)
    {
        double flat = Math.Sqrt(dx * dx + dy * dy);
        if (flat < 0.5 || flat > PhotoReach) return false;
        double bearing = Math.Atan2(dx, dy) * 180 / Math.PI;
        double elev = Math.Atan2(dz, flat) * 180 / Math.PI;
        double half = fovDeg / 2 * FrameShare;
        double d = (bearing - yawDeg) % 360;
        if (d > 180) d -= 360;
        if (d <= -180) d += 360;
        return Math.Abs(d) <= half && Math.Abs(elev - pitchDeg) <= half;
    }
}
