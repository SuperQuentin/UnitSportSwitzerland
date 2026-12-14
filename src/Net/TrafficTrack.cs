using System;
using Godot;

namespace UnitSport.Net;

/// <summary>
/// One server-traffic vehicle on a client (#2062 P3): its last states in this peer's world, and where to draw it at a render
/// time. Pure, tier-0 tested (<c>TrafficWireTests</c>). Hermite between the two states round the render time on their
/// positions and velocities (velocity = heading, slope and speed), as remote players are (<c>net/remote-interpolation</c>);
/// past the newest it carries on along its velocity for at most <see cref="MaxAhead"/> s; a state flagged
/// <see cref="TrafficWire.Flags.Jumped"/>, or one more than <see cref="SnapMetres"/> from where the track was going, starts
/// the track again there (no easing across a re-placement). Positions are world floats: an origin shift goes through
/// <see cref="Shift"/>.
/// </summary>
public sealed class TrafficTrack
{
    private struct Sample { public double T; public Vector3 P, V; public float Yaw, Pitch; }

    private const int Capacity = 6;
    private readonly Sample[] _buf = new Sample[Capacity];
    private int _count, _head;   // _head: the newest

    public const float MaxAhead = 0.5f;
    public const float SnapMetres = 25f;

    public int Count => _count;
    public double Newest => _count == 0 ? double.NegativeInfinity : _buf[_head].T;

    /// <summary>The unit vector a heading and slope point along (yaw in <c>Rotation.Y</c>'s sense: 0 faces -Z).</summary>
    public static Vector3 Forward(float yaw, float pitch)
    {
        float c = Mathf.Cos(pitch);
        return new Vector3(-Mathf.Sin(yaw) * c, Mathf.Sin(pitch), -Mathf.Cos(yaw) * c);
    }

    /// <summary>A state at server time <paramref name="t"/>, already in this peer's world. Older than the newest: dropped.</summary>
    public void Push(double t, Vector3 pos, float yaw, float pitch, float speed, bool jumped)
    {
        if (_count > 0 && t <= _buf[_head].T) return;
        var v = Forward(yaw, pitch) * speed;
        if (_count > 0 && (jumped || Expected(t).DistanceTo(pos) > SnapMetres)) _count = 0;
        _head = (_head + 1) % Capacity;
        _buf[_head] = new Sample { T = t, P = pos, V = v, Yaw = yaw, Pitch = pitch };
        _count = Math.Min(_count + 1, Capacity);
    }

    private Vector3 Expected(double t)
    {
        ref var n = ref _buf[_head];
        return n.P + n.V * (float)Math.Min(t - n.T, MaxAhead);
    }

    private ref Sample Back(int k) => ref _buf[((_head - k) % Capacity + Capacity) % Capacity];

    /// <summary>Where to draw it at render time <paramref name="t"/> (server clock), its heading and slope; false with no state.</summary>
    public bool At(double t, out Vector3 pos, out float yaw, out float pitch)
    {
        pos = default; yaw = pitch = 0f;
        if (_count == 0) return false;
        ref var n = ref _buf[_head];
        if (t >= n.T || _count == 1)
        {
            pos = n.P + n.V * (float)Math.Clamp(t - n.T, 0, MaxAhead);
            (yaw, pitch) = (n.Yaw, n.Pitch);
            return true;
        }
        for (int k = 1; k < _count; k++)
        {
            ref var a = ref Back(k);
            if (a.T > t) continue;
            ref var b = ref Back(k - 1);
            float h = (float)(b.T - a.T), u = (float)((t - a.T) / (b.T - a.T));
            float u2 = u * u, u3 = u2 * u;
            pos = (2 * u3 - 3 * u2 + 1) * a.P + (u3 - 2 * u2 + u) * h * a.V + (-2 * u3 + 3 * u2) * b.P + (u3 - u2) * h * b.V;
            yaw = a.Yaw + Mathf.Wrap(b.Yaw - a.Yaw, -Mathf.Pi, Mathf.Pi) * u;
            pitch = Mathf.Lerp(a.Pitch, b.Pitch, u);
            return true;
        }
        ref var o = ref Back(_count - 1);   // older than everything kept: the oldest
        (pos, yaw, pitch) = (o.P, o.Yaw, o.Pitch);
        return true;
    }

    /// <summary>The origin moved (#185): every kept position and velocity through the shift, every heading turned by <paramref name="yawTurn"/>.</summary>
    public void Shift(Func<Vector3, Vector3> point, Func<Vector3, Vector3> direction, float yawTurn)
    {
        for (int k = 0; k < _count; k++)
        {
            ref var s = ref Back(k);
            s.P = point(s.P);
            s.V = direction(s.V);
            s.Yaw += yawTurn;
        }
    }
}
