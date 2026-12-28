using Godot;

namespace UnitSport.Avatar.Real;

public sealed partial class RealBody
{
    /// <summary>How far from the wrist a pointing finger ends, along the hand's middle.</summary>
    public const float PointReach = 0.172f;
    /// <summary>Half a finger's thickness, along its three bones.</summary>
    private const float FingerHalf = 0.0078f;

    /// <summary>
    /// Poses the hands of a body at rest: hanging loosely, pointing (the +X side's), or closed round a handle by the same description the object is
    /// placed with (<see cref="HandGrip"/>): each finger's bones lie against the handle, the thumb over them or along it, and nothing goes into it.
    /// </summary>
    private void Hands(Vector3[] p, Vector3[] n, int build, GripId left, GripId right, bool point)
    {
        Span<Vector3> from = stackalloc Vector3[4], to = stackalloc Vector3[4];
        var turns = new Quaternion[5 * 3];
        var rest = new Vector3[5 * 4];
        var posed = new Vector3[5 * 4];
        for (int s = 0; s < 2; s++)
        {
            // MakeHuman's left hand is on +X
            float side = s == 0 ? 1f : -1f;
            var id = side > 0f ? right : left;
            bool pointing = point && side > 0f, fist = id != GripId.None && !pointing;
            var grip = HandGrip.Of(id);
            // the hand's own axes, as HandGrip has them: the thumb's side, along the hand, into the palm
            Vector3 wrist = Sided(Wrist, side), along = (wrist - Sided(Elbow, side)).Normalized();
            var palm = new Vector3(-side, 0f, 0f);
            palm = (palm - along * palm.Dot(along)).Normalized();
            var thumb = along.Cross(palm) * -side;
            Vector3 In(Vector3 v) { v -= wrist; return new Vector3(v.Dot(thumb), v.Dot(along), v.Dot(palm)); }
            Vector3 OutOf(Vector3 v) => thumb * v.X + along * v.Y + palm * v.Z;

            for (int f = 0; f < 5; f++)
            {
                for (int j = 0; j < 4; j++) from[j] = In(_joints[((build * 2 + s) * 5 + f) * 4 + j]);
                from.CopyTo(to);
                if (f == 0)
                {
                    if (fist) ThumbOn(grip, from, to);
                    else Turned(from, to, pointing ? new Vector3(-0.15f, 0.75f, 0.65f) : new Vector3(0.30f, 0.86f, 0.42f), pointing ? new Vector3(-0.55f, 0.55f, 0.6f) : new Vector3(0.12f, 0.95f, 0.30f));
                }
                else if (fist) Wrapped(grip, f - 1, from, to);
                else if (pointing && f == 1) Reaching(from, to, new Vector3(0f, PointReach, 0f));
                else
                {
                    // hanging: a little more bent from the index to the little finger; folded in a pointing hand
                    float a = pointing ? 1.35f : 0.16f + 0.06f * (f - 1), b = pointing ? 1.65f : 0.30f + 0.05f * (f - 1), c = pointing ? 1.1f : 0.20f;
                    float x = (2.5f - f) * 0.035f, at = 0f;
                    for (int j = 0; j < 3; j++)
                    {
                        at += j == 0 ? a : j == 1 ? b : c;
                        to[j + 1] = to[j] + new Vector3(x, Mathf.Cos(at), Mathf.Sin(at)).Normalized() * from[j].DistanceTo(from[j + 1]);
                    }
                }
                for (int j = 0; j < 4; j++) { rest[f * 4 + j] = from[j]; posed[f * 4 + j] = to[j]; }
                for (int j = 0; j < 3; j++)
                {
                    // each bone turned from the one before, so that a finger does not twist
                    var before = j == 0 ? Quaternion.Identity : turns[f * 3 + j - 1];
                    var d = before * (from[j + 1] - from[j]).Normalized();
                    turns[f * 3 + j] = (Between(d, (to[j + 1] - to[j]).Normalized()) * before).Normalized();
                }
            }

            for (int i = 0; i < _n; i++)
            {
                if (_w[i * 7 + WHand] < 0.02f && _finger[i].X < 0f || p[i].X * side < 0f) continue;
                int f = (int)Mathf.Round(_finger[i].X) - s * 5;
                var q = In(p[i]);
                if (_finger[i].X >= 0f && f is >= 0 and < 5)
                {
                    float u = Mathf.Clamp(_finger[i].Y, 0f, 3f);
                    int j = Mathf.Min((int)u, 2);
                    float t = u - j;
                    // the turn passes from one bone to the next over the joint
                    const float soft = 0.38f;
                    var turn = turns[f * 3 + j];
                    if (t < soft) turn = (j == 0 ? Quaternion.Identity : turns[f * 3 + j - 1]).Slerp(turn, 0.5f + 0.5f * t / soft);
                    else if (t > 1f - soft && j < 2) turn = turn.Slerp(turns[f * 3 + j + 1], 0.5f * (t - 1f + soft) / soft);
                    var a = rest[f * 4 + j].Lerp(rest[f * 4 + j + 1], t);
                    q = posed[f * 4 + j].Lerp(posed[f * 4 + j + 1], t) + turn * (q - a);
                    n[i] = OutOf(turn * new Vector3(n[i].Dot(thumb), n[i].Dot(along), n[i].Dot(palm))).Normalized();
                }
                if (fist) q = Clear(grip, q);
                p[i] = wrist + OutOf(q);
            }
            if (!fist) continue;
            // its flat triangles are chords of the handle: where one still cuts into it, its corners go out by as much
            var push = new Dictionary<int, float>();
            for (int pass = 0; pass < 8; pass++)
            {
                push.Clear();
                var tri = _tri[0];
                for (int t = 0; t < tri.Length; t += 3)
                {
                    int a = tri[t], b = tri[t + 1], c = tri[t + 2];
                    if (p[a].X * side < 0f || _w[a * 7 + WHand] < 0.02f && _finger[a].X < 0f) continue;
                    Vector3 qa = In(p[a]), qb = In(p[b]), qc = In(p[c]);
                    float deep = 0f;
                    for (int k = 0; k < 4; k++)
                    {
                        var q = k == 0 ? (qa + qb + qc) / 3f : k == 1 ? (qa + qb) * 0.5f : k == 2 ? (qb + qc) * 0.5f : (qc + qa) * 0.5f;
                        deep = Mathf.Max(deep, Clear(grip, q).DistanceTo(q));
                    }
                    if (deep < 0.0005f) continue;
                    foreach (int v in new[] { _weld[a], _weld[b], _weld[c] }) push[v] = Mathf.Max(push.GetValueOrDefault(v), deep);
                }
                if (push.Count == 0) break;
                for (int i = 0; i < _n; i++)
                    if (push.TryGetValue(_weld[i], out float by) && p[i].X * side > 0f) p[i] = wrist + OutOf(Clear(grip, In(p[i]), by));
            }
        }
    }

    private static Vector3 V(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    private static Quaternion Between(Vector3 a, Vector3 b)
    {
        float d = a.Dot(b);
        if (d > 0.99999f) return Quaternion.Identity;
        var axis = a.Cross(b);
        return axis.LengthSquared() < 1e-10f ? new Quaternion(Mathf.Abs(a.X) < 0.9f ? a.Cross(Vector3.Right).Normalized() : a.Cross(Vector3.Up).Normalized(), Mathf.Pi)
            : new Quaternion(axis.Normalized(), Mathf.Acos(Mathf.Clamp(d, -1f, 1f)));
    }

    // out of the handle to its surface (a tube a hand's width long)
    private static Vector3 Clear(in HandGrip grip, Vector3 q, float more = 0f)
    {
        Vector3 c = V(grip.Centre), axis = V(grip.Axis);
        float t = (q - c).Dot(axis);
        if (Mathf.Abs(t) > 0.075f) return q;
        var at = c + axis * t;
        var off = q - at;
        float r = off.Length(), clear = grip.HandleRadius + 0.0004f;
        if (more > 0f) return r < 1e-5f || r > clear + 0.012f ? q : at + off * ((Mathf.Max(r, clear) + more) / r);
        return r >= clear ? q : r < 1e-5f ? at - new Vector3(0f, 0f, clear) : at + off * (clear / r);
    }

    /// <summary>A finger round the handle: each bone lies tangent to the circle half a finger's thickness off it, in the finger's own plane across the handle.</summary>
    private static void Wrapped(in HandGrip grip, int finger, ReadOnlySpan<Vector3> from, Span<Vector3> to)
    {
        Vector3 axis = V(grip.Axis), fwd = V(grip.Finger), centre = V(grip.RingCentre(finger)), inward = Vector3.Back;
        float rho = grip.HandleRadius + FingerHalf;
        var at = from[0] - centre;
        var q = new Vector2(at.Dot(fwd), at.Dot(inward));
        float lateral = at.Dot(axis);
        // the knuckle itself stays clear of the handle
        if (q.Length() < rho + 0.002f) q = q.LengthSquared() < 1e-8f ? new Vector2(0f, -rho - 0.002f) : q.Normalized() * (rho + 0.002f);
        to[0] = centre + fwd * q.X + inward * q.Y + axis * lateral;
        for (int j = 0; j < 3; j++)
        {
            float len = from[j].DistanceTo(from[j + 1]), next = lateral * (j == 0 ? 0.35f : 0f);
            float flat = Mathf.Sqrt(Mathf.Max(len * len - (next - lateral) * (next - lateral), len * len * 0.25f));
            // the tangent that goes round by the front: forward, then in over the palm (counterclockwise seen with fwd right, inward up)
            float d = Mathf.Max(q.Length(), rho + 1e-4f);
            float bearing = Mathf.Atan2(-q.Y, -q.X) - Mathf.Asin(Mathf.Clamp(rho / d, -1f, 1f));
            q += new Vector2(Mathf.Cos(bearing), Mathf.Sin(bearing)) * flat;
            lateral = next;
            to[j + 1] = centre + fwd * q.X + inward * q.Y + axis * lateral;
        }
    }

    private static void ThumbOn(in HandGrip grip, ReadOnlySpan<Vector3> from, Span<Vector3> to)
    {
        Span<System.Numerics.Vector3> path = stackalloc System.Numerics.Vector3[3];
        grip.ThumbPoints(path);
        to[0] = from[0];
        to[1] = from[0].Lerp(V(path[0]), 0.4f) + (from[1] - from[0]) * 0.6f;
        to[2] = V(path[1]);
        to[3] = V(path[2]);
        Chain(from, to, V(path[2]));
    }

    private static void Turned(ReadOnlySpan<Vector3> from, Span<Vector3> to, Vector3 first, Vector3 last)
    {
        for (int j = 0; j < 3; j++)
        {
            var d = (from[j + 1] - from[j]).Normalized();
            var want = (j == 0 ? first : j == 1 ? first + last : last).Normalized();
            to[j + 1] = to[j] + d.Lerp(want, j == 0 ? 0.6f : 0.9f).Normalized() * from[j].DistanceTo(from[j + 1]);
        }
    }

    // a finger straight to a point, or a little arched when that is nearer than it is long
    private static void Reaching(ReadOnlySpan<Vector3> from, Span<Vector3> to, Vector3 tip)
    {
        to[1] = from[0].Lerp(tip, 0.45f) + new Vector3(0f, 0f, -0.004f);
        to[2] = from[0].Lerp(tip, 0.75f) + new Vector3(0f, 0f, -0.003f);
        to[3] = tip;
        Chain(from, to, tip);
    }

    /// <summary>Brings a chain to its bones' lengths, its root held, its end at <paramref name="tip"/>.</summary>
    private static void Chain(ReadOnlySpan<Vector3> from, Span<Vector3> to, Vector3 tip)
    {
        for (int pass = 0; pass < 12; pass++)
        {
            to[3] = tip;
            for (int j = 2; j >= 0; j--) to[j] = to[j + 1] + (to[j] - to[j + 1]).Normalized() * from[j].DistanceTo(from[j + 1]);
            to[0] = from[0];
            for (int j = 0; j < 3; j++) to[j + 1] = to[j] + (to[j + 1] - to[j]).Normalized() * from[j].DistanceTo(from[j + 1]);
        }
    }
}
