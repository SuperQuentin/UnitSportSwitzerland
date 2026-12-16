using System;
using Godot;

namespace UnitSport.PaintArena;

// Plain C#, no Godot nodes: linked into the unit tests (docs/plans/paint-arena-phase2.md section 3).

/// <summary>
/// The last second or so of one player's validated poses, on the server (arena-local feet, the time the server accepted each, whether
/// the dive bit was set and whether the dive was backed by paint). Hits and shots are judged against where a body was, not where it is.
/// </summary>
public sealed class PaintHistory
{
    public const int Capacity = 64;
    /// <summary>The height of a standing body's capsule axis, m (a marmot's is <see cref="PaintTuning.MarmotHeight"/>).</summary>
    public const float StandHeight = 1.75f;

    public struct Sample
    {
        public double T;
        public Vector3 Feet;
        public bool Dive, Hidden;
        public readonly float Height => Dive ? PaintTuning.MarmotHeight : StandHeight;
    }

    private readonly Sample[] _s = new Sample[Capacity];
    private int _next;

    public int Count { get; private set; }
    public Sample this[int i] => _s[(_next - Count + i + Capacity) % Capacity];   // 0 is the oldest
    public Sample Last => this[Count - 1];

    public void Clear() => Count = 0;

    /// <summary>Records a pose. False (and nothing kept) when it is not newer than the last one.</summary>
    public bool Add(double t, Vector3 feet, bool dive, bool hidden)
    {
        if (Count > 0 && t <= Last.T) return false;
        _s[_next] = new Sample { T = t, Feet = feet, Dive = dive, Hidden = hidden };
        _next = (_next + 1) % Capacity;
        if (Count < Capacity) Count++;
        return true;
    }

    /// <summary>The ground speed between the last two poses, m/s (0 with fewer than two).</summary>
    public float Speed()
    {
        if (Count < 2) return 0f;
        var a = this[Count - 2]; var b = this[Count - 1];
        return (float)(new Vector2(b.Feet.X - a.Feet.X, b.Feet.Z - a.Feet.Z).Length() / Math.Max(1e-3, b.T - a.T));
    }

    /// <summary>The oldest pose not older than <paramref name="since"/>, or the newest one when all are older. False when empty.</summary>
    public bool Since(double since, out Sample s)
    {
        s = default;
        if (Count == 0) return false;
        for (int i = 0; i < Count; i++)
            if (this[i].T >= since) { s = this[i]; return true; }
        s = Last;
        return true;
    }

    /// <summary>
    /// Whether <paramref name="point"/> is within <paramref name="slack"/> metres of the body at any moment of [<paramref name="from"/>, <paramref name="to"/>]:
    /// the body is the vertical axis from the feet up (a marmot's height while diving), swept between two poses, and the last pose stands
    /// until <paramref name="to"/>. Nothing is recorded in the window: false.
    /// </summary>
    public bool Within(Vector3 point, double from, double to, float slack)
    {
        for (int i = 0; i < Count; i++)
        {
            var a = this[i];
            double end = i + 1 < Count ? this[i + 1].T : double.PositiveInfinity;
            if (end < from) continue;
            if (a.T > to) break;
            var b = i + 1 < Count ? this[i + 1] : a;
            if (i + 1 < Count && b.T > to) b.Feet = a.Feet.Lerp(b.Feet, (float)((to - a.T) / (b.T - a.T)));
            float height = MathF.Max(a.Height, b.Height);
            if (AxisDistance(point, a.Feet, b.Feet, height) <= slack) return true;
        }
        return false;
    }

    /// <summary>The distance from a point to a vertical axis of <paramref name="height"/> swept from <paramref name="a"/> to <paramref name="b"/> (feet).</summary>
    public static float AxisDistance(Vector3 point, Vector3 a, Vector3 b, float height)
    {
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        var ap = new Vector2(point.X - a.X, point.Z - a.Z);
        float len2 = ab.LengthSquared();
        float t = len2 > 1e-9f ? Math.Clamp(ap.Dot(ab) / len2, 0f, 1f) : 0f;
        float dx = ap.X - ab.X * t, dz = ap.Y - ab.Y * t;
        float y = a.Y + (b.Y - a.Y) * t;
        float dy = point.Y < y ? y - point.Y : point.Y > y + height ? point.Y - y - height : 0f;
        return MathF.Sqrt(dx * dx + dz * dz + dy * dy);
    }

    /// <summary>Whether the dive bit was set in any pose of the window (a pose before it still counts while it stands into it).</summary>
    public bool DiveWithin(double from, double to)
    {
        for (int i = 0; i < Count; i++)
        {
            double end = i + 1 < Count ? this[i + 1].T : double.PositiveInfinity;
            if (end < from) continue;
            if (this[i].T > to) break;
            if (this[i].Dive) return true;
        }
        return false;
    }

    /// <summary>
    /// Whether the body was hidden (a dive backed by paint) for the whole window: at least one pose in it, every one hidden, and the
    /// pose standing at its start too.
    /// </summary>
    public bool HiddenThroughout(double from, double to)
    {
        bool any = false;
        for (int i = 0; i < Count; i++)
        {
            double end = i + 1 < Count ? this[i + 1].T : double.PositiveInfinity;
            if (end < from) continue;
            if (this[i].T > to) break;
            any = true;
            if (!this[i].Hidden) return false;
        }
        return any;
    }
}
