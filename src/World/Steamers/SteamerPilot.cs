using Godot;

namespace UnitSport.World.Steamers;

/// <summary>
/// The captain of a timetabled steamer (#379): follows a line's route over the lake and stops at its landings, through the
/// bridge a player uses (the telegraph's steps and the wheel, <see cref="Player.Steamer.StepTelegraph"/>). Pure: plan view in
/// metres (x east-ish, y the world's z), so the unit tests drive it on a made-up model.
///
/// <para>
/// <b>Following</b>: the boat's progress along the route is its projection near the last one (never more than
/// <see cref="Window"/> m either way, so a route that doubles back is not short-cut). The wheel steers at a point
/// <see cref="LookAhead"/> ahead of it: the heading error, damped by the turn rate. <b>Speed</b>: the order whose steady
/// speed is the most the boat can still stop from before the next landing (<see cref="Braking"/> m/s²), at most
/// <see cref="Cruise"/>; past it, astern. <b>At a landing</b>: within <see cref="Berthed"/> m and under 0.3 m/s it is
/// alongside: STOP, small orders hold it there against drift.
/// </para>
/// </summary>
public sealed class SteamerPilot
{
    /// <summary>The steady speed (m/s) of each order ahead, 0 .. FULL AHEAD (<c>SteamerTests</c>: 29.2 km/h flat out).</summary>
    public static readonly float[] OrderSpeed = [0f, 1.4f, 3.3f, 6.0f, 8.1f];

    /// <summary>Flat out (FULL AHEAD's steady speed): what it runs at between landings while late (as the buses pace up to the limit, #2064).</summary>
    public const float FullSpeed = 8.1f;

    /// <summary>The speed it runs at between landings: HALF AHEAD's 22 km/h (measured in game: 5.9 m/s), CGN's service speed on a short crossing.</summary>
    public const float Cruise = 6.0f;
    /// <summary>
    /// The deceleration it plans to stop with (m/s²) once the paddles turn astern, and how long they take to (s): FULL ASTERN
    /// stops 24 km/h in 56 s and 233 m, the shaft reversing through STOP for ~15 s of it (<c>steamer</c>).
    /// </summary>
    public const float Braking = 0.09f, Lag = 15f;

    /// <summary>The most speed it can still stop from in <paramref name="d"/> m: v·Lag + v²/(2·Braking) = d.</summary>
    public static float StopSpeed(float d) =>
        d <= 0 ? 0 : Braking * (-Lag + Mathf.Sqrt(Lag * Lag + 2f * d / Braking));
    /// <summary>Alongside: this close to the landing's point, along the route (m).</summary>
    public const float Berthed = 4f;

    public const float Window = 250f;

    /// <summary>FULL AHEAD / ASTERN on the telegraph (<c>Player.Telegraph.Max</c>, kept here so the tests need no Godot node code).</summary>
    public const int OrderMax = 4;

    private readonly Vector2[] _route;
    private readonly float[] _along;
    private bool _pulse;
    private float _lastYaw = float.NaN;

    public SteamerPilot(IReadOnlyList<Vector2> route)
    {
        _route = route.ToArray();
        _along = new float[_route.Length];
        for (int i = 1; i < _route.Length; i++) _along[i] = _along[i - 1] + _route[i].DistanceTo(_route[i - 1]);
    }

    public float Length => _along.Length == 0 ? 0 : _along[^1];

    /// <summary>The boat's distance along the route at its last step.</summary>
    public float Progress { get; private set; }

    /// <summary>How far the boat is from the route at its last step (m; + right of it).</summary>
    public float Offset { get; private set; }

    /// <summary>How hard it turns back to the route per metre off it (Stanley's gain, over the speed).</summary>
    public const float CrossGain = 0.1f;

    /// <summary>The wheel per radian of heading error, and per rad/s of turn (damping): tuned by a sweep on a model with the real ship's turning (395 m circle at 24 km/h, ~12 s to take up a turn; <c>SteamerPilotTests</c>): 2.9 m off at worst through a 400 m bend, its neighbours 2.6-3.5 m.</summary>
    public const float HeadingGain = 5f, RateGain = 20f;

    /// <summary>How far ahead (s at its speed) it takes the route's heading: the ship takes ~12 s to take up a turn.</summary>
    public const float AheadTime = 10f;

    /// <summary>How far ahead the wheel aims (m): further when faster.</summary>
    public static float LookAhead(float speed) => Mathf.Clamp(speed * 12f, 50f, 140f);

    /// <summary>What the bridge does this step.</summary>
    public readonly record struct Helm(float Ahead, float Astern, float Steer, int WantOrder, bool Alongside);

    /// <summary>
    /// One step: the boat at <paramref name="at"/> heading <paramref name="yaw"/> (radians, 0 along +y, positive turning
    /// towards +x), at <paramref name="speed"/> m/s, its telegraph at <paramref name="order"/>; it is to stop at
    /// <paramref name="stopAt"/> m along the route (NaN: run on to the route's end and stop there).
    /// </summary>
    public Helm Step(Vector2 at, float yaw, float speed, int order, float stopAt, float dt, float cruise = Cruise)
    {
        Progress = Project(at);
        float stop = float.IsNaN(stopAt) ? Length : Mathf.Min(stopAt, Length);
        float toGo = stop - Progress;

        // the wheel: the route's heading a little ahead, turned back towards the route by how far off it the boat is
        // (Stanley's rule: pure pursuit alone cut the corner onto a landing's straight run in, aground 20 m inside it)
        float aheadAt = Mathf.Min(Progress + Mathf.Max(15f, Mathf.Abs(speed) * AheadTime), Length);
        var a0 = PointAt(Mathf.Max(0f, aheadAt - 10f));
        var a1 = PointAt(aheadAt + 10f);
        var dir = (a1 - a0).LengthSquared() > 1e-4f ? (a1 - a0).Normalized() : new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw));
        var on = PointAt(Progress);
        var p0 = PointAt(Mathf.Max(0f, Progress - 5f));
        var p1 = PointAt(Progress + 5f);
        var tangent = (p1 - p0).LengthSquared() > 1e-4f ? (p1 - p0).Normalized() : dir;
        float cross = (at - on).Dot(new Vector2(tangent.Y, -tangent.X));   // + : to the right of the route
        Offset = cross;
        float want = Mathf.Atan2(dir.X, dir.Y) - Mathf.Atan(CrossGain * cross / (Mathf.Abs(speed) + 1.5f));
        float err = Mathf.Wrap(want - yaw, -Mathf.Pi, Mathf.Pi);
        float rate = float.IsNaN(_lastYaw) || dt <= 0 ? 0 : Mathf.Wrap(yaw - _lastYaw, -Mathf.Pi, Mathf.Pi) / dt;
        _lastYaw = yaw;
        float steer = Mathf.Clamp(err * HeadingGain - rate * RateGain, -1f, 1f);
        if (toGo < Berthed * 2 && speed < 1f) steer *= 0.3f;

        // the speed: what it can still stop from before the landing
        bool alongside = toGo < Berthed && speed < 0.3f;
        float target = Mathf.Min(cruise, StopSpeed(toGo - 3f));
        int wantOrder;
        if (alongside) wantOrder = toGo < -1.5f ? -1 : toGo > 1.5f ? 1 : 0;
        // too fast for the landing: astern, hard when far over; a little over its cruise: STOP, coasting
        else if (speed > target + 1.5f) wantOrder = -OrderMax;
        else if (speed > target + 0.7f) wantOrder = target < cruise ? -2 : 0;
        else if (speed > target + 0.3f) wantOrder = 0;
        else
        {
            wantOrder = 0;
            for (int o = 1; o < OrderSpeed.Length; o++) if (OrderSpeed[o] <= target + 0.2f) wantOrder = o;
            if (wantOrder == 0 && toGo > Berthed) wantOrder = 1;   // creep in on DEAD SLOW
        }

        // the telegraph moves a step a press: press (one step on, one off) until the order is the wanted one
        _pulse = !_pulse;
        float ahead = wantOrder > order && _pulse ? 1f : 0f;
        float astern = wantOrder < order && _pulse ? 1f : 0f;
        return new Helm(ahead, astern, steer, wantOrder, alongside);
    }

    /// <summary>The point <paramref name="d"/> m along the route (past its end: on along its last leg).</summary>
    public Vector2 PointAt(float d)
    {
        if (_route.Length == 1) return _route[0];
        int i = Math.Clamp(Array.BinarySearch(_along, d) is var k && k >= 0 ? k : ~k - 1, 0, _route.Length - 2);
        float span = _along[i + 1] - _along[i];
        float t = span > 1e-4f ? (d - _along[i]) / span : 0;
        return _route[i].Lerp(_route[i + 1], t);
    }

    /// <summary>
    /// Finds the boat on the whole route, nearest to <paramref name="hint"/> m along it among the closest legs: once, where it
    /// is put on the water mid-route (its progress was 0, and <see cref="Step"/> only looks round the last one).
    /// </summary>
    public void Locate(Vector2 at, float hint)
    {
        Progress = hint;
        Progress = Project(at, float.MaxValue);
    }

    /// <summary>The nearest point of the route to <paramref name="at"/> within the window round the last progress.</summary>
    private float Project(Vector2 at, float window = Window)
    {
        float best = float.MaxValue, bestAlong = Progress;
        for (int i = 0; i < _route.Length - 1; i++)
        {
            if (_along[i + 1] < Progress - window || _along[i] > Progress + window) continue;
            var a = _route[i];
            var ab = _route[i + 1] - a;
            float len2 = ab.LengthSquared();
            float t = len2 > 1e-6f ? Mathf.Clamp((at - a).Dot(ab) / len2, 0f, 1f) : 0f;
            float d2 = (a + ab * t).DistanceSquaredTo(at);
            if (d2 < best) (best, bestAlong) = (d2, _along[i] + t * (_along[i + 1] - _along[i]));
        }
        return bestAlong;
    }
}
