// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, CameraMotionTests).

using System;
using System.Numerics;

namespace UnitSport.Concert;

/// <summary>What carries a broadcast camera, and so how it may move.</summary>
public enum RigKind : byte
{
    /// <summary>On a tripod or a platform: it only pans, tilts and zooms.</summary>
    Fixed,
    /// <summary>A dolly on a track: along the rails, nowhere else.</summary>
    Rail,
    /// <summary>A cable cam on four wires from the roof: anywhere in a box over the pitch.</summary>
    Wire,
    /// <summary>A jib (a crane arm on a base): the arm swings and booms up and down.</summary>
    Jib,
    /// <summary>A Steadicam on stage: walks round the artists.</summary>
    Steadicam,
    /// <summary>A drone: anywhere above and round the stadium.</summary>
    Drone,
    /// <summary>
    /// A head-cam on the lead artist (#2059): it goes where their head goes, facing where it faces
    /// (<c>CameraRig.Mount</c>); an operator only looks a little round that way and zooms.
    /// </summary>
    Head,
}

/// <summary>How fast a thing may move, and how fast that speed may change (units a second, a second squared).</summary>
public readonly record struct MotionLimit(float Speed, float Accel);

/// <summary>What a camera can do in a second (#2597): its travel (m), its pan and tilt (rad), its zoom (ln of the field of view) and its roll (rad).</summary>
public readonly record struct CameraLimits(MotionLimit Move, MotionLimit Pan, MotionLimit Zoom, MotionLimit Roll);

/// <summary>
/// A value that goes to its goal no faster than its limit and never changes speed faster than it may (#2597): it sets off, cruises and brakes
/// to stop on the goal (speed <c>sqrt(2 a d + c²) − c</c>, which never asks more than <c>a</c> and ends gently), riding along a goal that
/// moves smoothly and ignoring the speed of one that jumps. Fixed substeps: the same path at any frame rate. Scalar (x only) or 3D.
/// </summary>
public struct Follower
{
    /// <summary>The longest substep, s.</summary>
    public const float Step = 1f / 120f;
    /// <summary>How hard it closes the last bit of the way, 1/s.</summary>
    private const float Settle = 4f;

    public Vector3 Value, Velocity;
    private Vector3 _goal;

    /// <summary>The speed towards a goal <paramref name="to"/> away that still stops on it at <paramref name="a"/>, ending gently.</summary>
    private static float Brake(float to, float a, float c) => MathF.Sign(to) * (MathF.Sqrt(2f * a * MathF.Abs(to) + c * c) - c);

    /// <summary>Puts it there at rest.</summary>
    public void Reset(Vector3 value)
    {
        Value = _goal = value;
        Velocity = Vector3.Zero;
    }

    /// <summary>The goal it was last given.</summary>
    public readonly Vector3 Goal => _goal;

    /// <param name="boxed">
    /// Each axis brakes on its own: between goals inside a box it never leaves the box, whatever it was doing (a wire cam's).
    /// </param>
    /// <param name="box">
    /// The box itself, when boxed: each axis also brakes for its faces, or a goal ridden into a face and stopped there (a shot clamped to
    /// the box) is run past, and the camera cut off at the face then leaves it again at full speed at once. Given without boxed, only the faces
    /// are braked for (a carried camera and the deck's edges).
    /// </param>
    public void Follow(Vector3 goal, MotionLimit limit, float dt, bool boxed = false, (Vector3 Min, Vector3 Max)? box = null)
    {
        if (dt <= 0f) return;
        var move = goal - _goal;
        // a goal that moves slower than the camera can is ridden along with; one that jumps is only travelled to
        var riding = move.Length() <= limit.Speed * dt ? move / dt : Vector3.Zero;
        int n = Math.Max(1, (int)MathF.Ceiling(dt / Step - 1e-3f));
        float h = dt / n, c = limit.Accel / Settle;
        for (int i = 1; i <= n; i++)
        {
            var at = riding == Vector3.Zero ? goal : _goal + move * (i / (float)n);
            var d = at - Value;
            if (boxed)
            {
                float a = limit.Accel / 1.4f, most = a * h, k = 0.8f * a, e = k / Settle;
                var want = new Vector3(Brake(d.X, k, e), Brake(d.Y, k, e), Brake(d.Z, k, e)) + riding;
                if (box is var (lo, hi))
                {
                    Vector3 down = lo - Value, up = hi - Value;
                    want = Vector3.Clamp(want, new Vector3(Brake(down.X, k, e), Brake(down.Y, k, e), Brake(down.Z, k, e)),
                        new Vector3(Brake(up.X, k, e), Brake(up.Y, k, e), Brake(up.Z, k, e)));
                }
                float fast = want.Length();
                if (fast > limit.Speed) want *= limit.Speed / fast;
                var dv = want - Velocity;
                Velocity += new Vector3(Math.Clamp(dv.X, -most, most), Math.Clamp(dv.Y, -most, most), Math.Clamp(dv.Z, -most, most));
            }
            else
            {
                float len = d.Length();
                var want = riding;
                if (len > 1e-6f) want += d / len * (MathF.Sqrt(2f * limit.Accel * len + c * c) - c);
                // the faces first, the speed limit last: a camera let go outside the box comes back no faster than it may move
                if (box is var (lo, hi))
                {
                    float k = 0.8f * limit.Accel, e = k / Settle;
                    Vector3 down = lo - Value, up = hi - Value;
                    want = Vector3.Clamp(want, new Vector3(Brake(down.X, k, e), Brake(down.Y, k, e), Brake(down.Z, k, e)),
                        new Vector3(Brake(up.X, k, e), Brake(up.Y, k, e), Brake(up.Z, k, e)));
                }
                float speed = want.Length();
                if (speed > limit.Speed) want *= limit.Speed / speed;
                var dv = want - Velocity;
                float l = dv.Length(), most = limit.Accel * h;
                Velocity += l > most ? dv * (most / l) : dv;
            }
            Value += Velocity * h;
        }
        _goal = goal;
    }

    /// <summary>As <see cref="Follow(Vector3, MotionLimit, float)"/> for one number.</summary>
    public void Follow(float goal, MotionLimit limit, float dt) => Follow(new Vector3(goal, 0f, 0f), limit, dt);
}

/// <summary>
/// A camera that goes round a column it may not enter (#2597: the wire cam round a round stage's rig), followed in the column's own terms:
/// how far round, how far out (never under the column's radius) and how high, so no path between two places crosses it.
/// </summary>
public struct OrbitFollower
{
    private float _angle, _radius, _height, _va, _vr, _vy;

    public void Reset(Vector3 value, Vector3 column)
    {
        float x = value.X - column.X, z = value.Z - column.Z;
        _angle = MathF.Atan2(z, x);
        _radius = MathF.Sqrt(x * x + z * z);
        _height = value.Y;
        _va = _vr = _vy = 0f;
    }

    public Vector3 Follow(Vector3 goal, Vector3 column, float minRadius, MotionLimit limit, float dt)
    {
        float gx = goal.X - column.X, gz = goal.Z - column.Z;
        float gr = Math.Max(minRadius, MathF.Sqrt(gx * gx + gz * gz)), ga = MathF.Atan2(gz, gx);
        if (dt > 0f)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(dt / Follower.Step - 1e-3f));
            float h = dt / n, c = limit.Accel / 4f;
            // round a column a path curves: speed is kept where the turn itself asks no more than half the camera's acceleration
            float top = Math.Min(limit.Speed, MathF.Sqrt(0.5f * limit.Accel * Math.Max(1f, _radius)));
            float a = 0.8f * limit.Accel;
            for (int i = 0; i < n; i++)
            {
                float turn = MathF.IEEERemainder(ga - _angle, MathF.Tau) * Math.Max(1f, _radius);
                // round and up together; out and in on its own, so it always brakes in time for the column
                var d = new Vector2(turn, goal.Y - _height);
                float len = d.Length();
                var want = len > 1e-6f ? d / len * Math.Min(top, MathF.Sqrt(2f * a * len + c * c) - c) : Vector2.Zero;
                var dv = want - new Vector2(_va, _vy);
                float l = dv.Length(), most = a * h;
                if (l > most) dv *= most / l;
                _va += dv.X;
                _vy += dv.Y;
                float dr = gr - _radius;
                float wr = MathF.Sign(dr) * Math.Min(top, MathF.Sqrt(2f * a * MathF.Abs(dr) + c * c) - c);
                _vr += Math.Clamp(wr - _vr, -limit.Accel * h, limit.Accel * h);
                _angle += _va / Math.Max(1f, _radius) * h;
                _radius = Math.Max(minRadius, _radius + _vr * h);
                _height += _vy * h;
            }
        }
        return new Vector3(column.X + _radius * MathF.Cos(_angle), _height, column.Z + _radius * MathF.Sin(_angle));
    }
}

/// <summary>
/// The real state of one camera (#2597): wherever its goal goes, it travels there within its limits. The travel is in metres in whatever
/// terms the rig moves in (a track's length, a jib tip's arc, a place in space).
/// </summary>
public struct RigMotion
{
    /// <summary>A check's switch: the state is the goal, as before #2597 (to show the continuity check catches it).</summary>
    public static bool Unlimited;

    private Follower _move, _aim, _zoom, _roll;
    private OrbitFollower _orbit;
    private bool _orbiting;

    /// <summary>Puts the camera there at rest.</summary>
    public void Reset(Vector3 position, float yaw, float pitch, float fov, float roll = 0f)
    {
        _move.Reset(position);
        _orbiting = false;
        ResetLook(yaw, pitch, fov, roll);
    }

    public void ResetLook(float yaw, float pitch, float fov, float roll = 0f)
    {
        _aim.Reset(new Vector3(yaw, pitch, 0f));
        _zoom.Reset(new Vector3(MathF.Log(Math.Max(0.01f, fov)), 0f, 0f));
        _roll.Reset(new Vector3(roll, 0f, 0f));
    }

    public Vector3 Move(Vector3 goal, MotionLimit limit, float dt, bool boxed = false, (Vector3 Min, Vector3 Max)? box = null)
    {
        _orbiting = false;
        if (Unlimited) _move.Reset(goal);
        else _move.Follow(goal, limit, dt, boxed, box);
        return _move.Value;
    }

    /// <summary><see cref="Move"/> round a column the camera never enters.</summary>
    public Vector3 MoveRound(Vector3 goal, Vector3 column, float radius, MotionLimit limit, float dt)
    {
        if (Unlimited) { _move.Reset(goal); _orbiting = false; return goal; }
        if (!_orbiting) { _orbit.Reset(_move.Value, column); _orbiting = true; }
        _move.Value = _orbit.Follow(goal, column, radius, limit, dt);
        return _move.Value;
    }

    /// <summary>The look: yaw and pitch, the yaw the short way round. Returns (yaw, pitch).</summary>
    public (float Yaw, float Pitch) Aim(float yaw, float pitch, MotionLimit limit, float dt)
    {
        float near = _aim.Goal.X + MathF.IEEERemainder(yaw - _aim.Goal.X, MathF.Tau);
        var goal = new Vector3(near, pitch, 0f);
        if (Unlimited) _aim.Reset(goal);
        else _aim.Follow(goal, limit, dt);
        return (_aim.Value.X, _aim.Value.Y);
    }

    public float Zoom(float fov, MotionLimit limit, float dt)
    {
        float goal = MathF.Log(Math.Max(0.01f, fov));
        if (Unlimited) _zoom.Reset(new Vector3(goal, 0f, 0f));
        else _zoom.Follow(goal, limit, dt);
        return MathF.Exp(_zoom.Value.X);
    }

    public float Roll(float roll, MotionLimit limit, float dt)
    {
        if (Unlimited) _roll.Reset(new Vector3(roll, 0f, 0f));
        else _roll.Follow(roll, limit, dt);
        return _roll.Value.X;
    }

    private static readonly MotionLimit Pan = new(1.2f, 3f), Zoomed = new(1f, 2f), Rolled = new(0.8f, 2f);
    private static readonly MotionLimit WhipPan = new(5f, 16f), CrashZoom = new(4f, 12f);

    /// <summary>What a rig of a kind may do; <paramref name="whip"/> for a whip pan, <paramref name="crash"/> for a crash zoom.</summary>
    public static CameraLimits Limits(RigKind kind, bool whip = false, bool crash = false) => new(kind switch
    {
        RigKind.Rail => new MotionLimit(3.5f, 1.5f),
        RigKind.Wire => new MotionLimit(7f, 2f),
        RigKind.Jib => new MotionLimit(3f, 1.5f),
        RigKind.Drone => new MotionLimit(10f, 3f),
        RigKind.Steadicam => new MotionLimit(2.8f, 2f),
        _ => new MotionLimit(1f, 1f),
    }, whip ? WhipPan : Pan, crash ? CrashZoom : Zoomed, Rolled);

    /// <summary>What a camera another player operates may do as it follows their relayed state: their hands are quicker than the director's.</summary>
    public static CameraLimits Relayed(RigKind kind)
    {
        var l = Limits(kind);
        float speed = kind switch { RigKind.Rail => 7f, RigKind.Wire => 10f, RigKind.Jib => 8f, RigKind.Drone => 11f, RigKind.Steadicam => 3.5f, _ => 1f };
        return new CameraLimits(new MotionLimit(speed, l.Move.Accel * 4f), new MotionLimit(6f, 25f), new MotionLimit(4f, 12f), Rolled);
    }
}
