// Plain C#, no Godot: linked into the unit tests (tests/UnitSportSwitzerland.Tests, SteadicamPlanTests).

using System;
using System.Numerics;

namespace UnitSport.Concert;

/// <summary>The deck a Steadicam operator walks, stage frame (x across, z towards the audience, m).</summary>
public readonly record struct DeckRect(float X0, float X1, float Z0, float Z1)
{
    public Vector2 Inside(Vector2 p, float edge) => new(Math.Clamp(p.X, X0 + edge, Math.Max(X0 + edge, X1 - edge)), Math.Clamp(p.Y, Z0 + edge, Math.Max(Z0 + edge, Z1 - edge)));
}

/// <summary>Someone or something on the deck to walk round: its middle and how near its middle an operator's may come.</summary>
public readonly record struct Keepout(Vector2 At, float Radius);

/// <summary>Somebody on the deck who moves: where they are and how fast they go, stage frame (m, m/s).</summary>
public readonly record struct Person(Vector2 At, Vector2 Velocity);

/// <summary>Where a Steadicam is to stand for a cut: the operator's place (stage frame) and the lens's height over the deck.</summary>
public readonly record struct SteadicamMark(Vector2 At, float Height);

/// <summary>
/// The Steadicam operators' plan (#2597), pure: where a cut wants them (<see cref="Mark"/>, by its technique, round the lead), when they
/// wait (<see cref="Corner"/>) and when they must set off to be there in time (<see cref="Departs"/>). They know the show: the cuts ahead.
/// </summary>
public static class SteadicamPlan
{
    public const float Walk = 1.5f, Hurry = 2.5f, Accel = 1.7f;
    /// <summary>
    /// How near a person or an instrument the camera comes, and how near the deck's edge. The operator stands up to 0.57 m from their lens
    /// (<see cref="CameraSight.OperatorBack"/> behind, a little aside), whichever way they turn: this keeps 0.45 m between them and the person, the camera's lag behind the walker included.
    /// </summary>
    public const float Clear = 1.2f, Edge = 0.5f;
    /// <summary>The lens's height over the deck, standing at ease.</summary>
    public const float Standing = 1.55f, Low = 0.9f;
    /// <summary>How long before a cut they want to be there, s.</summary>
    public const float Early = 1.5f;

    /// <summary>A downstage corner, where one waits low and out of the way: <paramref name="side"/> -1 stage left, 1 right.</summary>
    public static SteadicamMark Corner(DeckRect deck, float side) =>
        new(deck.Inside(new Vector2(side < 0 ? deck.X0 + 2.2f : deck.X1 - 2.2f, deck.Z1), Edge + 0.2f), Low);

    /// <summary>How far to the side of the lead an operator with no cut to take keeps, m.</summary>
    public const float Aside = 7f;

    /// <summary>
    /// Where one with no cut coming stands by: low at the front, <see cref="Aside"/> to their side of where the lead is going, never further out than their
    /// corner. A wide deck's corners are twenty metres from the singer, and a lens window wanted them there in a few seconds.
    /// </summary>
    public static SteadicamMark StandBy(DeckRect deck, float side, Vector2 lead)
    {
        var corner = Corner(deck, side);
        float x = Math.Clamp(lead.X + side * Aside, Math.Min(deck.X0 + 2.2f, corner.At.X), Math.Max(deck.X1 - 2.2f, corner.At.X));
        return new(corner.At with { X = x }, Low);
    }

    /// <summary>How much further than its zone an operator's camera keeps: they stand behind it and a little to its side, and step about there.</summary>
    public const float Rigged = CameraSight.OperatorBack + 0.45f;

    /// <summary>
    /// The deck an operator walks: far enough in from every edge that the camera (<see cref="Edge"/> further in still, <see cref="Lens"/>) is
    /// <see cref="Rigged"/> from it, so the operator behind it, whichever way they turn, keeps their feet on the deck; and the safe zones taken out
    /// (#2597), the strip the fixtures along the front (in the round, every side) leave to nobody a nearer edge. <paramref name="deck"/> is the whole deck.
    /// </summary>
    public static DeckRect Behind(DeckRect deck, ReadOnlySpan<SafeZone> zones, bool round)
    {
        float strip = StageZones.Strip(zones, deck.X1 - deck.X0, deck.Z1 - deck.Z0, round);
        const float side = Rigged - Edge;
        // the edge's own margin holds the camera further in than the zones' reach for feet
        float front = strip <= 0f ? side : MathF.Max(side, strip - Edge + Rigged - StageZones.Body);
        float all = round ? front : side;
        return new DeckRect(deck.X0 + all, deck.X1 - all, deck.Z0 + all, deck.Z1 - (round ? all : front));
    }

    /// <summary>Where the camera may be on that deck: what its follower brakes inside (a walker stopped dead at an edge is otherwise run past).</summary>
    public static DeckRect Lens(DeckRect walk) => new(walk.X0 + Edge, walk.X1 - Edge, walk.Z0 + Edge, walk.Z1 - Edge);

    /// <summary>The zones left standing within that deck, as things to walk round, into <paramref name="into"/>; how many.</summary>
    public static int Around(DeckRect walk, ReadOnlySpan<SafeZone> zones, Span<Keepout> into)
    {
        int n = 0;
        foreach (var s in zones)
        {
            float r = s.R + Rigged, long_ = MathF.Sqrt((s.X1 - s.X) * (s.X1 - s.X) + (s.Z1 - s.Z) * (s.Z1 - s.Z));
            int parts = 1 + (int)MathF.Ceiling(long_ / s.R);
            for (int i = 0; i < parts && n < into.Length; i++)
            {
                float t = parts == 1 ? 0f : i / (float)(parts - 1);
                var at = new Vector2(s.X + (s.X1 - s.X) * t, s.Z + (s.Z1 - s.Z) * t);
                // one whose circle no camera can be in anyway (the deck's edges see to it) is nothing to walk round
                if (Vector2.Distance(walk.Inside(at, Edge), at) < r) into[n++] = new Keepout(at, r);
            }
        }
        return n;
    }

    /// <summary>Half an operator across, and how far past the singer another camera still sees one as part of its picture, m.</summary>
    private const float Across = 0.4f, Past = 1.5f;

    /// <summary>
    /// Where one who is off air goes instead of <paramref name="mark"/> so as not to stand in the picture of the camera that is on (#2597): at
    /// <paramref name="lens"/>, on a close shot of the singer at <paramref name="lead"/>, <paramref name="half"/> m of it either side of them.
    /// Out to the side of that view on which they are <paramref name="now"/>, so they never walk across it; a mark already out of it is kept.
    /// </summary>
    public static Vector2 OutOfView(Vector2 mark, Vector2 now, Vector2 lens, Vector2 lead, float half)
    {
        var u = lead - lens;
        float far = u.Length();
        if (far < 0.1f) return mark;
        u /= far;
        var n = new Vector2(-u.Y, u.X);
        float side = Vector2.Dot(now - lens, n);
        if (MathF.Abs(side) < 0.05f) side = Vector2.Dot(mark - lens, n);
        side = side < 0f ? -1f : 1f;
        // the camera at the mark, and the operator behind it, away from the singer
        var back = mark - lead;
        back = back.LengthSquared() > 1e-4f ? Vector2.Normalize(back) * CameraSight.OperatorBack : Vector2.Zero;
        float shift = 0f;
        for (int i = 0; i < 2; i++)
        {
            var p = i == 0 ? mark : mark + back;
            float along = Vector2.Dot(p - lens, u);
            if (along <= 0f || along >= far + Past) continue;
            shift = MathF.Max(shift, half * MathF.Min(1f, along / far) + Across - Vector2.Dot(p - lens, n) * side);
        }
        return mark + n * (side * shift);
    }

    /// <summary>Whether they must be on their way to a mark <paramref name="way"/> m away, wanted in <paramref name="due"/> s.</summary>
    public static bool Departs(float way, float due) => due <= way / Walk + Walk / Accel + Early;

    /// <summary>
    /// The mark of a cut filmed with <paramref name="technique"/> at <paramref name="p"/> (0..1) through it, round a lead at
    /// <paramref name="lead"/> facing <paramref name="face"/> (flat, unit): in front of them, round them on an orbit, over their shoulder or
    /// behind them for a silhouette; nearer for a face, lower for a low angle. <paramref name="side"/> is -1 or 1.
    /// </summary>
    public static SteadicamMark Mark(Technique technique, ShotKind shot, float p, float side, Vector2 lead, Vector2 face)
    {
        p = Math.Clamp(p, 0f, 1f);
        float s = p * p * (3f - 2f * p), sweep = s - 0.5f;
        float angle = 0.3f * side, height = Standing;
        float far = shot switch { ShotKind.Face => 1.8f, ShotKind.Bust => 2.3f, ShotKind.Full => 3.2f, ShotKind.TwoShot => 3.6f, _ => 3.8f };
        switch (technique)
        {
            case Technique.Orbit: angle = side * sweep * 4.4f; far = MathF.Max(2.2f, far - 0.6f); break;
            case Technique.Arc: angle = side * sweep * 0.9f; break;
            case Technique.Push: far *= 1.25f - 0.4f * s; break;
            case Technique.Pull: far *= 0.85f + 0.4f * s; break;
            case Technique.Boomerang: far *= 1f - 0.25f * MathF.Sin(MathF.PI * p); break;
            case Technique.Truck or Technique.Parallax: angle = side * sweep * 1.1f; break;
            // in front of them, walking backwards as they come
            case Technique.Tracking or Technique.FourthWall or Technique.CentralFraming: angle = 0f; break;
            case Technique.OverShoulder: angle = side * (MathF.PI - 0.45f); far = 1.3f; height = 1.7f; break;
            case Technique.Profile: angle = side * MathF.PI / 2f; break;
            case Technique.Silhouette: angle = side * MathF.PI * 0.94f; height = 1.1f; break;
            case Technique.LowAngle: height = 0.75f; break;
            case Technique.GroundLevel: height = 0.35f; break;
            case Technique.HighAngle: height = 2.1f; break;
        }
        float c = MathF.Cos(angle), sn = MathF.Sin(angle);
        var dir = new Vector2(face.X * c - face.Y * sn, face.X * sn + face.Y * c);
        return new SteadicamMark(lead + dir * far, height);
    }
}

/// <summary>
/// Which way round their camera an operator stands (#2597). They trail their walk and swing round the lens as it turns, so their own body came within
/// 0.36 m of a musician the camera was well clear of: the sprung arm lets them stand anywhere round the post, so they step round it out of the way and
/// back, body, arm and hands turned together (the reach never changes), while the lens and its picture stay as they are. Flat, x and z, any frame.
/// </summary>
public struct OperatorStance
{
    /// <summary>
    /// How near anybody's middle theirs comes (an artist's feet are up to 0.1 m off the place they are posed at: 0.6 m between the feet), and the
    /// furthest round they step (rad).
    /// </summary>
    public const float Room = 0.7f, Most = 2.2f;
    /// <summary>How fast they step round, rad/s and rad/s2: at most 1.7 m/s over the deck, beside the camera's own way.</summary>
    public static readonly MotionLimit Pace = new(3f, 14f);
    /// <summary>How far ahead they see somebody coming, s, looked at in this many moments.</summary>
    private const float Ahead = 0.2f;
    /// <summary>How much nearer the other way out must be to turn round for it, rad.</summary>
    private const float Sure = 0.3f;
    private const int Moments = 3, MostArcs = 32;

    private static readonly float Reach = MathF.Sqrt(CameraSight.OperatorBack * CameraSight.OperatorBack + CameraSight.OperatorAside * CameraSight.OperatorAside);

    private Follower _slide;
    private Vector2 _lens;
    private float _yaw;
    private bool _placed;
    /// <summary>Which way round they are getting out of somebody's way, -1 or 1, kept until they are out of it; 0: nobody is in it.</summary>
    private int _way;

    /// <summary>How far round from straight behind the lens they stand, rad: added to the camera's yaw it is the way they face.</summary>
    public readonly float Slide => _slide.Value.X;

    /// <summary>The feet of one facing <paramref name="yaw"/> behind a lens at <paramref name="lens"/>.</summary>
    public static Vector2 Feet(Vector2 lens, float yaw)
    {
        float s = MathF.Sin(yaw), c = MathF.Cos(yaw);
        return lens + new Vector2(s, c) * CameraSight.OperatorBack - new Vector2(c, -s) * CameraSight.OperatorAside;
    }

    /// <summary>Straight behind the lens: another's hands have the camera.</summary>
    public void Behind(Vector2 lens, float yaw)
    {
        this = default;
        (_lens, _yaw, _placed) = (lens, yaw, true);
    }

    /// <summary>
    /// One frame with the camera at <paramref name="lens"/> turned <paramref name="yaw"/>: round out of the way of <paramref name="people"/> (a moment
    /// ahead) and of what stands on the deck (<paramref name="still"/>, as near as their middle may come), else back behind the lens.
    /// </summary>
    public void Step(Vector2 lens, float yaw, ReadOnlySpan<Person> people, ReadOnlySpan<Keepout> still, float dt)
    {
        // the clock stands still
        if (_placed && dt <= 0f && lens == _lens) return;
        bool moved = _placed && dt > 0f && Vector2.Distance(lens, _lens) < 5f * dt;
        var pace = moved ? (lens - _lens) / dt : Vector2.Zero;
        float turn = moved ? Math.Clamp(MathF.IEEERemainder(yaw - _yaw, MathF.Tau) / dt, -1.5f, 1.5f) : 0f;
        (_lens, _yaw) = (lens, yaw);
        // the ways round they may not stand, as arcs: their middle and half their width
        Span<Vector2> arcs = stackalloc Vector2[MostArcs];
        int n = 0;
        foreach (var k in still) Arc(k.At - lens, k.Radius, yaw, arcs, ref n);
        foreach (var p in people)
            for (int i = 0; i < Moments; i++)
            {
                float t = Ahead * i / (Moments - 1);
                Arc(p.At - lens + (p.Velocity - pace) * t, Room, yaw + turn * t, arcs, ref n);
            }
        var goal = new Vector3(Goal(Slide, ref _way, arcs[..n]), 0f, 0f);
        // put somewhere (a first frame, a jump of the clock): already round there
        if (!moved) _slide.Reset(goal);
        else _slide.Follow(goal, Pace, dt);
        _placed = true;
    }

    private static void Arc(Vector2 at, float room, float yaw, Span<Vector2> arcs, ref int n)
    {
        float far = at.Length();
        if (far >= Reach + room || far < 1e-3f || n >= arcs.Length) return;
        float half = MathF.Acos(Math.Clamp((far * far + Reach * Reach - room * room) / (2f * far * Reach), -0.9f, 1f));
        var behind = Feet(Vector2.Zero, yaw);
        arcs[n++] = new Vector2(MathF.IEEERemainder(MathF.Atan2(at.X, at.Y) - MathF.Atan2(behind.X, behind.Y), MathF.Tau), half);
    }

    /// <summary>
    /// Where to stand, from <paramref name="now"/>: out of the arcs by the nearer end, then as near straight behind (0) as there is a way without
    /// crossing one. So nobody is stepped through, and the side taken is kept for as long as the other is past somebody.
    /// </summary>
    private static float Goal(float now, ref int side, ReadOnlySpan<Vector2> arcs)
    {
        float up = Out(now, 1f, arcs) - now, down = now - Out(now, -1f, arcs);
        if (up <= 0f || down <= 0f) side = 0;
        else
        {
            bool canUp = now + up <= Most, canDown = now - down >= -Most;
            // kept once taken, unless that way has closed: two ends as near as each other would have them dither between, in the way
            if (canUp != canDown) side = canUp ? 1 : -1;
            else if (side == 0 || (side > 0 ? up - down : down - up) > Sure) side = up <= down ? 1 : -1;
        }
        float at = side == 0 ? now : Math.Clamp(side > 0 ? now + up : now - down, -Most, Most);
        float way = at > 0f ? -1f : 1f, back = MathF.Abs(at);
        foreach (var a in arcs) back = MathF.Min(back, MathF.Max(0f, Round(at, way, a.X) - a.Y));
        return at + way * back;
    }

    /// <summary>How far <paramref name="to"/> is from <paramref name="from"/> going round <paramref name="way"/>, 0 to a whole turn.</summary>
    private static float Round(float from, float way, float to)
    {
        float d = (to - from) * way % MathF.Tau;
        return d < 0f ? d + MathF.Tau : d;
    }

    /// <summary>The first way to stand from <paramref name="at"/> going round <paramref name="way"/> that no arc covers.</summary>
    private static float Out(float at, float way, ReadOnlySpan<Vector2> arcs)
    {
        for (int pass = 0; pass < arcs.Length; pass++)
        {
            bool held = false;
            foreach (var a in arcs)
            {
                float d = MathF.IEEERemainder(at - a.X, MathF.Tau);
                if (MathF.Abs(d) >= a.Y - 1e-3f) continue;
                at += way * (a.Y - d * way);
                held = true;
            }
            if (!held) break;
        }
        return at;
    }
}

/// <summary>
/// One operator walking the deck (#2597): the shortest way round the artists and their instruments (over the points round each), at a
/// walk, hurrying when the cut is near, no faster than a person starts and stops; never nearer anyone than the keep-outs allow, never off
/// the deck.
/// </summary>
public sealed class SteadicamWalker
{
    /// <summary>The most things on a deck it walks round.</summary>
    public const int MaxKeepouts = 24;
    private const int Points = 8, Nodes = 2 + MaxKeepouts * Points;

    private readonly Vector2[] _node = new Vector2[Nodes];
    private readonly float[] _cost = new float[Nodes];
    private readonly int[] _from = new int[Nodes];
    private readonly bool[] _done = new bool[Nodes];

    public Vector2 At { get; private set; }
    public Vector2 Velocity { get; private set; }
    public float Height => _height.Value.X;
    private Follower _height;
    /// <summary>Which side of somebody's way they are stepping out to, -1 or 1; 0: nobody is coming.</summary>
    private int _side;
    /// <summary>How long ahead they see somebody coming, s, and how fast that somebody must go to count, m/s.</summary>
    private const float Ahead = 3f, Moving = 0.3f;
    /// <summary>Beyond the distance they need to stop in, what the camera trails them by, s: both count as walk still to come when crossing somebody's way.</summary>
    private const float Lag = 0.3f;
    /// <summary>The pace a corner of the way round is taken at, m/s.</summary>
    private const float Corner = 0.5f;
    /// <summary>How far is still to walk to the mark, m, along the way round.</summary>
    public float Left { get; private set; }

    public void Reset(Vector2 at, float height, Vector2 velocity = default)
    {
        At = at;
        _height.Reset(new Vector3(height, 0f, 0f));
        Velocity = velocity;
        Left = 0f;
        _side = 0;
    }

    /// <summary>
    /// Adds <paramref name="k"/> to the <paramref name="n"/> keep-outs kept nearest first as seen from <paramref name="from"/>: with more than
    /// there is room for, it is always a far one that is left out.
    /// </summary>
    public static void Near(Span<Keepout> into, ref int n, Keepout k, Vector2 from)
    {
        float far = Vector2.Distance(k.At, from) - k.Radius;
        int i = n;
        while (i > 0 && Vector2.Distance(into[i - 1].At, from) - into[i - 1].Radius > far) i--;
        if (i >= into.Length) return;
        if (n < into.Length) n++;
        for (int j = n - 1; j > i; j--) into[j] = into[j - 1];
        into[i] = k;
    }

    /// <summary>
    /// Out of the way of whoever is coming at them, seen early: null with nobody; else the velocity wanted, out to one side of that one's
    /// way (the side they are on already, kept until it is past), or standing still once out of it until they have gone by.
    /// </summary>
    private Vector2? GiveWay(ReadOnlySpan<Person> people, DeckRect deck)
    {
        float soonest = Ahead;
        Vector2? want = null;
        int side = 0;
        foreach (var p in people)
        {
            float speed = p.Velocity.Length();
            if (speed < Moving) continue;
            var on = p.Velocity / speed;
            var rel = At - p.At;
            float along = Vector2.Dot(rel, on), when = along / speed;
            if (when < -0.2f || when >= soonest) continue;
            var across = new Vector2(-on.Y, on.X);
            float off = Vector2.Dot(rel, across), miss = MathF.Abs(off);
            // clear of their way now, but their own walk takes them into it: seen too, and waited out on the side they are on
            float soon = off + Vector2.Dot(Velocity, across) * (Velocity.Length() / (2f * SteadicamPlan.Accel) + Lag);
            if (soon * off > 0f && MathF.Min(miss, MathF.Abs(soon)) > SteadicamPlan.Clear + (_side != 0 ? 0.35f : 0.05f)) continue;
            int s = _side != 0 && (miss < 0.5f || MathF.Sign(off) == _side) ? _side : off < 0f ? -1 : 1;
            // dead ahead, or with the deck's edge that way: the other side
            var to = At + across * (s * MathF.Max(0f, SteadicamPlan.Clear + 0.2f - s * off));
            if (Vector2.Distance(deck.Inside(to, SteadicamPlan.Edge), to) > 0.2f) s = -s;
            soonest = MathF.Max(0f, when);
            side = s;
            want = s * off < SteadicamPlan.Clear + 0.2f ? across * (s * SteadicamPlan.Hurry) : Vector2.Zero;
        }
        _side = side;
        return want;
    }

    /// <summary>The nearest place to <paramref name="p"/> where one may stand: on the deck, outside every keep-out.</summary>
    public static Vector2 PushedOut(Vector2 p, DeckRect deck, ReadOnlySpan<Keepout> keep)
    {
        for (int pass = 0; pass < 3; pass++)
        {
            foreach (var k in keep)
            {
                var d = p - k.At;
                float l = d.Length();
                if (l < k.Radius) p = k.At + (l > 1e-3f ? d / l : Vector2.UnitY) * k.Radius;
            }
            p = deck.Inside(p, SteadicamPlan.Edge);
        }
        return p;
    }

    private static bool Sees(Vector2 a, Vector2 b, ReadOnlySpan<Keepout> keep)
    {
        var ab = b - a;
        float len2 = MathF.Max(1e-6f, ab.LengthSquared());
        foreach (var k in keep)
        {
            float t = Math.Clamp(Vector2.Dot(k.At - a, ab) / len2, 0f, 1f);
            if (Vector2.DistanceSquared(k.At, a + ab * t) < (k.Radius - 0.03f) * (k.Radius - 0.03f)) return false;
        }
        return true;
    }

    /// <summary>The first point to walk to and the whole way's length, from here to <paramref name="goal"/> round <paramref name="keep"/>.</summary>
    public (Vector2 Next, float Length) Route(Vector2 goal, DeckRect deck, ReadOnlySpan<Keepout> keep)
    {
        goal = PushedOut(goal, deck, keep);
        var start = At;
        if (Sees(start, goal, keep)) return (goal, Vector2.Distance(start, goal));
        int n = 2;
        _node[0] = start;
        _node[1] = goal;
        float out_ = 1f / MathF.Cos(MathF.PI / Points) * 1.02f;
        for (int i = 0; i < Math.Min(keep.Length, MaxKeepouts); i++)
            for (int j = 0; j < Points; j++)
            {
                float a = j * MathF.Tau / Points;
                var p = keep[i].At + new Vector2(MathF.Cos(a), MathF.Sin(a)) * keep[i].Radius * out_;
                if (Vector2.DistanceSquared(deck.Inside(p, SteadicamPlan.Edge), p) < 1e-4f) _node[n++] = p;
            }
        for (int i = 0; i < n; i++) { _cost[i] = float.MaxValue; _done[i] = false; }
        _cost[0] = 0f;
        for (;;)
        {
            int u = -1;
            for (int i = 0; i < n; i++)
                if (!_done[i] && _cost[i] < float.MaxValue && (u < 0 || _cost[i] < _cost[u])) u = i;
            if (u < 0 || u == 1) break;
            _done[u] = true;
            for (int v = 1; v < n; v++)
            {
                if (_done[v]) continue;
                float c = _cost[u] + Vector2.Distance(_node[u], _node[v]);
                if (c < _cost[v] && Sees(_node[u], _node[v], keep)) { _cost[v] = c; _from[v] = u; }
            }
        }
        int end = 1;
        // walled in: as near as there is a way to, and wait there
        if (_cost[1] == float.MaxValue)
        {
            end = 0;
            for (int i = 2; i < n; i++)
                if (_cost[i] < float.MaxValue && Vector2.Distance(_node[i], goal) < Vector2.Distance(_node[end], goal)) end = i;
            if (end == 0) return (start, 0f);
        }
        int k = end;
        while (_from[k] != 0) k = _from[k];
        return (_node[k], _cost[end]);
    }

    /// <summary>
    /// One frame towards <paramref name="mark"/>, wanted in <paramref name="due"/> s (0: now): at a walk, or faster when that would not get
    /// there. <paramref name="ride"/> is the mark's own velocity, walked along with (a lead coming at them). <paramref name="people"/> are those
    /// who move: they step out of their way before being reached.
    /// </summary>
    public void Step(SteadicamMark mark, float due, DeckRect deck, ReadOnlySpan<Keepout> keep, float dt, Vector2 ride = default,
        ReadOnlySpan<Person> people = default)
    {
        if (dt <= 0f) return;
        int n = Math.Max(1, (int)MathF.Ceiling(dt / Follower.Step - 1e-3f));
        float h = dt / n;
        var (next, length) = Route(mark.At, deck, keep);
        float pace = Math.Clamp(length / MathF.Max(0.3f, due - 0.7f), SteadicamPlan.Walk, SteadicamPlan.Hurry);
        float c = SteadicamPlan.Accel / 4f, travelled = 0f;
        var aside = GiveWay(people, deck);
        for (int i = 0; i < n; i++)
        {
            var d = next - At;
            float len = d.Length();
            // braking for the end of the way, not for a corner on it
            float rest = MathF.Max(len, length - travelled);
            // left somewhere they may not stand (by another's hands): they walk out of it, never jump
            var legal = PushedOut(At, deck, keep);
            bool stuck = Vector2.DistanceSquared(legal, At) > 0.15f * 0.15f;
            if (stuck) { d = legal - At; len = d.Length(); rest = len; }
            float quick = MathF.Min(pace, MathF.Sqrt(1.6f * SteadicamPlan.Accel * rest + c * c) - c);
            // slow into a corner of the way round: taken at speed it is cut, into somebody, and the camera behind the walker cuts it more
            if (!stuck && rest > len + 0.05f) quick = MathF.Min(quick, MathF.Sqrt(1.6f * SteadicamPlan.Accel * len) + Corner);
            var want = len > 1e-4f ? d / len * quick : Vector2.Zero;
            if (!stuck) want += ride;
            if (aside is { } out_) want = out_;
            float speed = want.Length();
            if (speed > SteadicamPlan.Hurry) want *= SteadicamPlan.Hurry / speed;
            // moved faster than that by another's hands, they slow down from it, never at once
            float fastest = MathF.Max(SteadicamPlan.Hurry, Velocity.Length());
            var dv = want - Velocity;
            float l = dv.Length(), most = SteadicamPlan.Accel * h;
            Velocity += l > most ? dv * (most / l) : dv;
            var to = stuck ? At + Velocity * h : PushedOut(At + Velocity * h, deck, keep);
            // never further into anybody: rather stand
            foreach (var k in keep)
            {
                float then = Vector2.Distance(to, k.At);
                if (then < k.Radius - 0.1f && then < Vector2.Distance(At, k.At) - 1e-4f) { to = At; break; }
            }
            var stride = to - At;
            if (stride.Length() > fastest * h) to = At + stride * (fastest * h / stride.Length());
            var moved = (to - At) / h;
            // held back by an edge or a keep-out: what is left of the speed is what got through
            if (moved.LengthSquared() < Velocity.LengthSquared()) Velocity = moved;
            travelled += Vector2.Distance(At, to);
            At = to;
            _height.Follow(mark.Height, new MotionLimit(0.7f, 1.2f), h);
        }
        Left = MathF.Max(0f, length - travelled);
    }
}
