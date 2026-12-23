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

/// <summary>Where a Steadicam is to stand for a cut: the operator's place (stage frame) and the lens's height over the deck.</summary>
public readonly record struct SteadicamMark(Vector2 At, float Height);

/// <summary>
/// The Steadicam operators' plan (#2597), pure: where a cut wants them (<see cref="Mark"/>, by its technique, round the lead), when they
/// wait (<see cref="Corner"/>) and when they must set off to be there in time (<see cref="Departs"/>). They know the show: the cuts ahead.
/// </summary>
public static class SteadicamPlan
{
    public const float Walk = 1.5f, Hurry = 2.8f, Accel = 2f;
    /// <summary>How near an artist or an instrument they come, and how near the deck's edge.</summary>
    public const float Clear = 0.9f, Edge = 0.5f;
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
    /// The deck an operator walks, the safe zones taken out (#2597): the strip the fixtures along the front (in the round, every side) leave
    /// to nobody is a nearer edge, <paramref name="deck"/> being the whole deck.
    /// </summary>
    public static DeckRect Behind(DeckRect deck, ReadOnlySpan<SafeZone> zones, bool round)
    {
        float strip = StageZones.Strip(zones, deck.X1 - deck.X0, deck.Z1 - deck.Z0, round);
        if (strip <= 0f) return deck;
        // the edge's own margin (Edge) holds the camera further in than the zones' reach for feet
        float @in = MathF.Max(0f, strip - Edge + Rigged - StageZones.Body);
        return round ? new DeckRect(deck.X0 + @in, deck.X1 - @in, deck.Z0 + @in, deck.Z1 - @in) : deck with { Z1 = deck.Z1 - @in };
    }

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
    /// <summary>How far is still to walk to the mark, m, along the way round.</summary>
    public float Left { get; private set; }

    public void Reset(Vector2 at, float height, Vector2 velocity = default)
    {
        At = at;
        _height.Reset(new Vector3(height, 0f, 0f));
        Velocity = velocity;
        Left = 0f;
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
        // walled in: straight at it, sliding round what is in the way
        if (_cost[1] == float.MaxValue) return (goal, Vector2.Distance(start, goal));
        int k = 1;
        while (_from[k] != 0) k = _from[k];
        return (_node[k], _cost[1]);
    }

    /// <summary>
    /// One frame towards <paramref name="mark"/>, wanted in <paramref name="due"/> s (0: now): at a walk, or faster when that would not get
    /// there. <paramref name="ride"/> is the mark's own velocity, walked along with (a lead coming at them).
    /// </summary>
    public void Step(SteadicamMark mark, float due, DeckRect deck, ReadOnlySpan<Keepout> keep, float dt, Vector2 ride = default)
    {
        if (dt <= 0f) return;
        int n = Math.Max(1, (int)MathF.Ceiling(dt / Follower.Step - 1e-3f));
        float h = dt / n;
        var (next, length) = Route(mark.At, deck, keep);
        float pace = Math.Clamp(length / MathF.Max(0.3f, due - 0.7f), SteadicamPlan.Walk, SteadicamPlan.Hurry);
        float c = SteadicamPlan.Accel / 4f, travelled = 0f;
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
            var want = len > 1e-4f ? d / len * MathF.Min(pace, MathF.Sqrt(1.6f * SteadicamPlan.Accel * rest + c * c) - c) : Vector2.Zero;
            if (!stuck) want += ride;
            float speed = want.Length();
            if (speed > SteadicamPlan.Hurry) want *= SteadicamPlan.Hurry / speed;
            // moved faster than that by another's hands, they slow down from it, never at once
            float fastest = MathF.Max(SteadicamPlan.Hurry, Velocity.Length());
            var dv = want - Velocity;
            float l = dv.Length(), most = SteadicamPlan.Accel * h;
            Velocity += l > most ? dv * (most / l) : dv;
            var to = stuck ? At + Velocity * h : PushedOut(At + Velocity * h, deck, keep);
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
