using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>A piece of a way: an arc driven forwards or backwards. Lengths are over nought; <paramref name="Bend"/> is to the right, 1/m.</summary>
public readonly record struct RampArc(float Length, float Bend, int Gear);

/// <summary>A way driven from one place to another (#2818), with the time it takes: slower in bends, backwards and near its ends.</summary>
public sealed class RampWay
{
    public readonly RampPose Start, End;
    public readonly RampArc[] Arcs;
    public readonly float Length, Seconds;
    /// <summary>The most it ever does, m/s.</summary>
    public readonly float Fastest;
    private readonly RampPose[] _from;
    private readonly float[] _at;
    // every half metre or so: how far, when, and how fast
    private readonly float[] _s, _t, _v;

    private const float Gain = 0.9f, Lateral = 1.1f, Back = 1.3f, Creep = 0.9f, CreepFrom = 4f;
    /// <summary>With its lights on: as hard as a fire engine gains speed (80 km/h in 25 s) and takes a bend.</summary>
    private const float GainMost = 1.1f, LateralMost = 2.4f;

    /// <param name="hurry">An emergency: it takes bends faster and does not creep up to where it stops.</param>
    public RampWay(RampPose start, IEnumerable<RampArc> arcs, float fastest, bool hurry = false)
    {
        var (gain, lateral) = hurry ? (GainMost, LateralMost) : (Gain, Lateral);
        Start = start;
        Arcs = [.. arcs];
        _from = new RampPose[Arcs.Length + 1];
        _at = new float[Arcs.Length + 1];
        _from[0] = start;
        for (int i = 0; i < Arcs.Length; i++)
        {
            _from[i + 1] = _from[i].Drive(Arcs[i].Length * Arcs[i].Gear, Arcs[i].Bend);
            _at[i + 1] = _at[i] + Arcs[i].Length;
        }
        End = _from[^1];
        Length = _at[^1];

        var s = new List<float> { 0 };
        var v = new List<float> { 0 };
        for (int i = 0; i < Arcs.Length; i++)
        {
            var a = Arcs[i];
            float top = a.Gear < 0 ? Back : MathF.Min(fastest, MathF.Abs(a.Bend) < 1e-5f ? fastest : MathF.Sqrt(lateral / MathF.Abs(a.Bend)));
            int n = Math.Max(1, (int)MathF.Ceiling(a.Length / 0.5f));
            // the slower of two pieces where they meet; standing still where the gear changes
            if (i > 0) v[^1] = Arcs[i - 1].Gear != a.Gear ? 0 : MathF.Min(v[^1], top);
            for (int k = 1; k <= n; k++) { s.Add(_at[i] + a.Length * k / n); v.Add(top); }
        }
        v[^1] = 0;
        (_s, _v, _t) = ([.. s], [.. v], new float[s.Count]);
        for (int i = 0; i < _s.Length; i++)
            if (_v[i] > 0 && !hurry) _v[i] = MathF.Min(_v[i], MathF.Min(Near(_s[i]), Near(Length - _s[i])));
        for (int i = 1; i < _s.Length; i++) _v[i] = MathF.Min(_v[i], MathF.Sqrt(_v[i - 1] * _v[i - 1] + 2 * gain * (_s[i] - _s[i - 1])));
        for (int i = _s.Length - 2; i >= 0; i--) _v[i] = MathF.Min(_v[i], MathF.Sqrt(_v[i + 1] * _v[i + 1] + 2 * gain * (_s[i + 1] - _s[i])));
        for (int i = 1; i < _s.Length; i++) _t[i] = _t[i - 1] + 2 * (_s[i] - _s[i - 1]) / MathF.Max(0.1f, _v[i] + _v[i - 1]);
        Seconds = _t.Length == 0 ? 0 : _t[^1];
        foreach (float most in _v) Fastest = MathF.Max(Fastest, most);
    }

    private static float Near(float s) => s < CreepFrom ? Creep : MathF.Sqrt(Creep * Creep + 2 * Gain * (s - CreepFrom));

    /// <summary>How far along it is after a time, m, and how fast (backwards under nought).</summary>
    public (float S, float V) After(float t)
    {
        if (t <= 0 || _t.Length < 2) return (0, 0);
        if (t >= Seconds) return (Length, 0);
        int i = Mark(_t, t);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, _t.Length - 1);
        float d = _t[i] - _t[i - 1], k = d <= 0 ? 1 : (t - _t[i - 1]) / d;
        // even gain between two marks
        float s = _s[i - 1] + (_v[i - 1] + (_v[i] - _v[i - 1]) * k / 2) * d * k;
        return (Math.Clamp(s, _s[i - 1], _s[i]), (_v[i - 1] + (_v[i] - _v[i - 1]) * k) * Arcs[ArcAt(s)].Gear);
    }

    /// <summary>As <c>Array.BinarySearch</c>, which asks a comparer.</summary>
    private static int Mark(float[] all, float it)
    {
        int lo = 0, hi = all.Length - 1;
        while (lo <= hi)
        {
            int i = lo + ((hi - lo) >> 1);
            if (all[i] == it) return i;
            if (all[i] < it) lo = i + 1; else hi = i - 1;
        }
        return ~lo;
    }

    private int ArcAt(float s)
    {
        int i = Mark(_at, s);
        if (i < 0) i = ~i - 1;
        return Math.Clamp(i, 0, Arcs.Length - 1);
    }

    /// <summary>Where it is after a distance; before its start and past its end straight on.</summary>
    public RampPose At(float s)
    {
        if (s <= 0 || Arcs.Length == 0) return Start.Move(s);
        if (s >= Length) return End.Move(s - Length);
        int i = ArcAt(s);
        return _from[i].Drive((s - _at[i]) * Arcs[i].Gear, Arcs[i].Bend);
    }

    /// <summary>How the front wheels stand, 1/m to the right.</summary>
    public float BendAt(float s) => Arcs.Length == 0 || s <= 0 || s >= Length ? 0 : Arcs[ArcAt(s)].Bend;

    /// <summary>The same way driven back to front by a vehicle turned round: how a way to a place is had from one away from it.</summary>
    public static (RampPose Start, List<RampArc> Arcs) Reversed(RampPose start, IReadOnlyList<RampArc> arcs)
    {
        var end = start;
        var back = new List<RampArc>(arcs.Count);
        foreach (var a in arcs)
        {
            end = end.Drive(a.Length * a.Gear, a.Bend);
            back.Insert(0, a with { Bend = -a.Bend });
        }
        return (end.Flipped(), back);
    }
}

/// <summary>
/// Finds ways (#2818): a search over places and headings by arcs a vehicle can drive, forwards and backwards, clear of what is in the way,
/// ended by the shortest bend-straight-bend onto the goal. Sums of whole numbers and <see cref="Terminal.PlanMath"/> only: every peer finds the same way.
/// </summary>
public static class RampRouter
{
    /// <summary>Why the last search on this thread found nothing.</summary>
    [ThreadStatic] internal static string? Why;
    private const float Step = 1.6f, Gap = 0.35f;
    private const int Turns = 24, Most = 9000;

    /// <summary>Halves: how much more what is left counts than what is driven, for a way soon rather than the shortest.</summary>
    internal static int Haste = 7;

    [ThreadStatic] private static int[]? _far;

    private readonly record struct Node(RampPose Pose, int Cost, int From, RampArc Arc);

    /// <param name="gear">The gear it leaves its place in, straight: 1, −1; 0: forwards all the way (a train).</param>
    /// <param name="lead">At least so far straight, m.</param>
    /// <param name="flipped">It is searched back to front: the front of the box is the rear.</param>
    /// <param name="standing">Boxes that stand on the way besides the ground's.</param>
    /// <param name="ground">What the ground is for all.</param>
    /// <param name="end">Straight at the end, m.</param>
    public static List<RampArc>? Find(RampGround ground, RampSize size, RampPose start, RampPose goal, int gear, float lead, float end, bool flipped, IReadOnlyList<RampBox> standing, Func<RampBox, bool>? onLead = null, int most = Most)
    {
        float rear = flipped ? size.Front : size.Rear, front = flipped ? size.Rear : size.Front, width = size.WidthMost, bend = 1 / size.Turn;
        bool Free(in RampPose p, bool lead)
        {
            var b = new RampBox(p, rear, front, width);
            foreach (var o in standing) if (o.Touches(b, 0.2f)) return false;
            return lead ? onLead?.Invoke(b) ?? true : ground.Clear(b, Gap);
        }
        // corners cut corners between two places: against what stands it is looked at every 0.4 m
        bool Passes(in RampPose p, float length, float arcBend)
        {
            if (standing.Count == 0) return true;
            int k = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(length) / 0.4f));
            for (int i = 1; i < k; i++)
            {
                var b = new RampBox(p.Drive(length * i / k, arcBend), rear, front, width);
                foreach (var o in standing) if (o.Touches(b, 0.2f)) return false;
            }
            return true;
        }
        string Blocker(in RampPose p)
        {
            var b = new RampBox(p, rear, front, width);
            for (int i = 0; i < standing.Count; i++) if (standing[i].Touches(b, 0.2f)) return FormattableString.Invariant($"what stands at {standing[i].At.X:0.0} {standing[i].At.Y:0.0}");
            return flipped ? "the ground, going" : "the ground, coming";
        }
        // straight away from the place until it is clear of the aircraft
        int way = gear < 0 ? -1 : 1;
        float s = 0;
        var from = start;
        while (s < lead || !Free(from, false))
        {
            s += 0.5f;
            if (s > 32) { Why = "no way out of its place"; return null; }
            from = start.Move(s * way);
            if (!Free(from, true)) { Why = $"blocked {s:0.0} m from its place by {Blocker(from)}"; return null; }
        }
        // forwards into it, or (not with carts) backwards
        var arrive = goal.Move(-end);
        var backing = goal.Move(end);
        bool ahead = true, back = gear != 0;
        for (float e = 0; e <= end + 0.01f; e += 1f) (ahead, back) = (ahead && Free(goal.Move(-e), false), back && Free(goal.Move(e), false));
        if (!ahead && !back) { Why = $"its slot is blocked by {Blocker(goal)}"; return null; }

        var far = _far = ground.From(ahead ? arrive.At : backing.At, width / 2 + Gap, _far);
        int Left(in RampPose p) => RampGround.IndexOf(p.At) is >= 0 and var i ? far[i] : int.MaxValue;
        // with bends no tighter than it can drive it is further than that: a train has to come round, others can also go back and forth
        float share = gear == 0 ? 10 : 6;
        int Still(in RampPose p, int left) => ahead ? Math.Max(left, (int)(Shortest(p, arrive, size.Turn, out _, out _, out _) * share)) : left;
        if (Left(from) == int.MaxValue) { Why = "nothing leads there"; return null; }

        var nodes = new List<Node> { new(from, 0, -1, new RampArc(s, 0, way)) };
        var open = new RampQueue();
        var best = new Dictionary<int, int>();
        open.Add(Left(from), 0);
        for (int seen = 0; open.Take(out _, out int at) && seen < most; seen++)
        {
            var n = nodes[at];
            // straight onto the goal, when it is near or once in a while
            int left = Left(n.Pose);
            if (left < 450 || seen % 16 == 0)
            {
                List<RampArc>? last = null;
                if (ahead && Onto(n.Pose, arrive, size.Turn) is { } on && Drivable(n.Pose, on)) last = [.. on, new RampArc(end, 0, 1)];
                else if (back && left < 300 && Onto(n.Pose.Flipped(), backing.Flipped(), size.Turn) is { } off)
                {
                    // the same backwards: turned round, every bend the other way
                    for (int i = 0; i < off.Count; i++) off[i] = new RampArc(off[i].Length, -off[i].Bend, -1);
                    if (Drivable(n.Pose, off)) last = [.. off, new RampArc(end, 0, -1)];
                }
                if (last != null)
                {
                    var arcs = new List<RampArc>();
                    for (int i = at; i >= 0; i = nodes[i].From) arcs.Insert(0, nodes[i].Arc);
                    arcs.AddRange(last);
                    return Joined(arcs);
                }
            }
            for (int g = 1; g >= (gear == 0 ? 1 : -1); g -= 2)
                for (int turn = -1; turn <= 1; turn++)
                {
                    var arc = new RampArc(Step, turn * bend, g);
                    var p = n.Pose.Drive(Step * g, arc.Bend);
                    int h = Left(p);
                    if (h == int.MaxValue || !Free(p, false) || !Passes(n.Pose, Step * g, arc.Bend)) continue;
                    int cost = n.Cost + (int)(Step * 10) * (g < 0 ? 3 : 1) + (turn != 0 ? 1 : 0) + (n.Arc.Bend != arc.Bend ? 3 : 0) + (n.Arc.Gear != g ? 50 : 0) + (ground.IsLane(p.At) ? 16 : 0);
                    int key = Key(p, g);
                    if (best.TryGetValue(key, out int had) && had <= cost) continue;
                    best[key] = cost;
                    nodes.Add(new(p, cost, at, arc));
                    open.Add(cost + Still(p, h) * Haste / 2, nodes.Count - 1);
                }
        }
        Why = $"none in {nodes.Count} tries, {Left(from) / 10} m from it";
        return null;

        bool Drivable(RampPose p, List<RampArc> arcs)
        {
            foreach (var a in arcs)
            {
                int k = Math.Max(1, (int)MathF.Ceiling(a.Length));
                for (int i = 1; i <= k; i++) if (!Free(p.Drive(a.Length * a.Gear * i / k, a.Bend), false)) return false;
                if (!Passes(p, a.Length * a.Gear, a.Bend)) return false;
                p = p.Drive(a.Length * a.Gear, a.Bend);
            }
            return true;
        }
    }

    private static int Key(in RampPose p, int gear)
    {
        int h = (int)MathF.Floor((p.Heading / MathF.Tau + 1) * Turns + 0.5f) % Turns;
        return ((RampGround.IndexOf(p.At) * Turns) + h) * 2 + (gear > 0 ? 1 : 0);
    }

    internal static List<RampArc> Joined(List<RampArc> arcs)
    {
        var r = new List<RampArc>();
        foreach (var a in arcs)
        {
            if (a.Length < 0.001f) continue;
            if (r.Count > 0 && r[^1].Gear == a.Gear && MathF.Abs(r[^1].Bend - a.Bend) < 1e-5f) r[^1] = r[^1] with { Length = r[^1].Length + a.Length };
            else r.Add(a);
        }
        return r;
    }

    /// <summary>The shortest way forwards by a bend, a straight and a bend; null when there is none.</summary>
    internal static List<RampArc>? Onto(RampPose a, RampPose b, float turn)
    {
        float all = Shortest(a, b, turn, out int i, out int j, out var l);
        return all == float.MaxValue ? null : [new(l.X, i / turn, 1), new(l.Y, 0, 1), new(l.Z, j / turn, 1)];
    }

    internal static float Shortest(in RampPose a, in RampPose b, float turn, out int first, out int second, out Vector3 lengths)
    {
        float shortest = float.MaxValue;
        (first, second, lengths) = (0, 0, default);
        Vector2 rightA = a.Right, rightB = b.Right;
        for (int i = -1; i <= 1; i += 2)
            for (int j = -1; j <= 1; j += 2)
            {
                // the circles' middles, i and j to the right (1) or left
                Vector2 ca = a.At + rightA * (i * turn), cb = b.At + rightB * (j * turn), d = cb - ca;
                float far = d.Length(), along = Terminal.PlanMath.Atan2(d.X, d.Y), straight;
                if (i == j) straight = far;
                else
                {
                    if (far < 2 * turn) continue;
                    straight = MathF.Sqrt(far * far - 4 * turn * turn);
                    // a right bend then a left one: the straight crosses between the circles
                    along += i * Terminal.PlanMath.Atan2(2 * turn, straight);
                }
                if (far < 1e-4f && i == j) along = a.Heading;
                float one = Over((along - a.Heading) * i) * turn, two = Over((b.Heading - along) * j) * turn, all = one + two + straight;
                if (all >= shortest) continue;
                (shortest, first, second, lengths) = (all, i, j, new Vector3(one, straight, two));
            }
        return shortest;
    }

    private static float Over(float a)
    {
        a -= MathF.Floor(a / MathF.Tau) * MathF.Tau;
        return a > MathF.Tau - 1e-3f ? 0 : a;
    }
}
