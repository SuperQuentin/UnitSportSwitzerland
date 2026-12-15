using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Net;

/// <summary>
/// A server-traffic vehicle's path on a client (#2062 P3): the polyline a path record carries, in this peer's world, and
/// where a distance along it and an offset from it put the vehicle. Pure, tier-0 tested (<c>TrafficMotionTests</c>).
/// <see cref="Simplify"/> is the server's half: the line a vehicle follows, cut down to the points where it bends.
/// The client needs no lane graph: the path is the geometry.
/// </summary>
public sealed class TrafficPath
{
    private readonly Vector3[] _points;
    private readonly float[] _cum;

    /// <summary>The distance along the vehicle's route at the first point (its motions count from the same origin).</summary>
    public float S0 { get; }
    public byte Epoch { get; }
    public float Length => _cum[^1];
    /// <summary>The route distance where this path ends: a vehicle past it holds at its last point until a new path comes.</summary>
    public float End => S0 + Length;
    public int Count => _points.Length;

    public TrafficPath(float s0, byte epoch, Vector3[] points)
    {
        if (points.Length == 0) throw new ArgumentException("a path needs a point");
        (S0, Epoch, _points) = (s0, epoch, points);
        _cum = new float[points.Length];
        for (int i = 1; i < points.Length; i++) _cum[i] = _cum[i - 1] + points[i].DistanceTo(points[i - 1]);
    }

    /// <summary>
    /// Where route distance <paramref name="s"/> and <paramref name="lateral"/> m right of the line put the vehicle, and its
    /// way there (unit, along the line). Before the first point or past the last: held there.
    /// </summary>
    public (Vector3 Pos, Vector3 Forward) At(float s, float lateral)
    {
        if (_points.Length == 1) return (_points[0], Vector3.Forward);
        float d = Math.Clamp(s - S0, 0f, Length);
        int i = Array.BinarySearch(_cum, d);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, _points.Length - 2);
        var a = _points[i];
        var b = _points[i + 1];
        float seg = _cum[i + 1] - _cum[i];
        var forward = seg > 1e-6f ? (b - a) / seg : Vector3.Forward;
        var at = a + forward * (d - _cum[i]);
        var right = new Vector3(-forward.Z, 0f, forward.X);   // forward × up, flat: north-going, right is east
        float flat = right.Length();
        if (flat > 1e-6f) at += right / flat * lateral;
        return (at, forward);
    }

    /// <summary>
    /// The server's half (#2062 P6): cuts <paramref name="line"/> so its geometry from the first point to <paramref name="head"/> (the
    /// vehicle's point on it) is exactly <paramref name="behind"/> m, cut between two points or carried on straight back past the
    /// first, and returns the head's new index. A path record's start is then its distance <paramref name="behind"/> m before the
    /// vehicle's odometer and <see cref="At"/> puts the vehicle on its head: a line that steps sideways at a join is longer than
    /// the route's metres there, and with the start counted in the route's metres a car past a junction was drawn 3.5 m short.
    /// </summary>
    public static int TrimBehind(List<Vector3> line, int head, float behind)
    {
        if (head <= 0 || head >= line.Count) return head;
        float left = behind;
        for (int k = head; k > 0; k--)
        {
            float seg = line[k].DistanceTo(line[k - 1]);
            if (seg >= left)
            {
                if (seg > 1e-6f) line[k - 1] = line[k] + (line[k - 1] - line[k]) * (left / seg);
                line.RemoveRange(0, k - 1);
                return head - (k - 1);
            }
            left -= seg;
        }
        // shorter than that: on straight back along its first step that has a length (a line that bends tighter than the route
        // behind; a car just spawned near its route's start, whose points behind all sit on that start: with none carried back it
        // was drawn up to the whole length ahead, #2353)
        for (int k = 1; k < line.Count; k++)
        {
            var dir = line[0] - line[k];
            float len = dir.Length();
            if (len <= 1e-6f) continue;
            line[0] += dir / len * left;
            break;
        }
        return head;
    }

    /// <summary>The origin moved (#185): every point through the shift.</summary>
    public void Shift(Func<Vector3, Vector3> point)
    {
        for (int i = 0; i < _points.Length; i++) _points[i] = point(_points[i]);
    }

    /// <summary>
    /// The line cut down to where it bends (Douglas-Peucker: no dropped point is more than <paramref name="tolerance"/> off
    /// the line kept), with no step over <paramref name="maxStep"/> (a long straight is cut), and at most
    /// <paramref name="maxPoints"/> points (the path then ends sooner: the server sends the next stretch in time).
    /// </summary>
    public static Vector3[] Simplify(ReadOnlySpan<Vector3> line, float tolerance, float maxStep = TrafficWire.MaxStep,
        int maxPoints = TrafficWire.MaxPoints)
    {
        if (line.Length <= 2) return Split(line.ToArray(), maxStep, maxPoints);
        var keep = new bool[line.Length];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, line.Length - 1));
        float tol2 = tolerance * tolerance;
        while (stack.Count > 0)
        {
            var (from, to) = stack.Pop();
            int worst = -1;
            float worstD = tol2;
            for (int k = from + 1; k < to; k++)
            {
                float d = DistanceSquaredToSegment(line[k], line[from], line[to]);
                if (d > worstD) (worst, worstD) = (k, d);
            }
            if (worst < 0) continue;
            keep[worst] = true;
            stack.Push((from, worst));
            stack.Push((worst, to));
        }
        var kept = new List<Vector3>();
        for (int k = 0; k < line.Length; k++) if (keep[k]) kept.Add(line[k]);
        return Split(kept.ToArray(), maxStep, maxPoints);
    }

    private static Vector3[] Split(Vector3[] points, float maxStep, int maxPoints)
    {
        var o = new List<Vector3>(points.Length);
        for (int k = 0; k < points.Length && o.Count < maxPoints; k++)
        {
            if (k > 0)
            {
                var a = points[k - 1];
                var d = points[k] - a;
                float longest = Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z)));
                int parts = (int)Math.Ceiling(longest / maxStep);
                for (int p = 1; p < parts && o.Count < maxPoints; p++) o.Add(a + d * (p / (float)parts));
                if (o.Count >= maxPoints) break;
            }
            o.Add(points[k]);
        }
        return o.ToArray();
    }

    private static float DistanceSquaredToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        float t = len2 > 1e-12f ? Math.Clamp((p - a).Dot(ab) / len2, 0f, 1f) : 0f;
        return (a + ab * t).DistanceSquaredTo(p);
    }
}
