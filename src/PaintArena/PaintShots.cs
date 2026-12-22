using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// The shots in the air (#2408): a pool of <see cref="PaintTuning.ShotPool"/> small team-coloured blobs, each a simulated arc
/// (<see cref="PaintArc"/>, in fixed steps, the same flight the server runs). A shot drips a small splat on the floor under its path, and splashes where it hits an arena face, a
/// target or the player. Everything is arena-local (this node is a child of the arena's <see cref="PaintPlay"/>) and nothing allocates
/// while firing. Debris (a burst's droplets) is the same pool, drawn smaller and harmless.
/// </summary>
public partial class PaintShots : Node3D
{
    private struct Shot
    {
        public bool Live, Debris, FromTarget, DrawOnly;
        public ushort Seq;
        public Vector3 Pos, Vel, Origin, Aim;
        public float Age, Life, Carry, Miss;
        public bool HasAim;
        public PaintTeam Team;
        public PaintArc Arc;
    }

    private readonly Shot[] _shots = new Shot[PaintTuning.ShotPool];
    private readonly MeshInstance3D[] _nodes = new MeshInstance3D[PaintTuning.ShotPool];
    private PaintPlay _play = null!;
    private uint _rng = 0x9E3779B9u;
    private readonly List<PackedSplat> _drips = new(8);
    private static StandardMaterial3D? _matA, _matB;

    public int Live { get; private set; }

    /// <summary>The cross-hair's point the next shot is aimed at (set by <see cref="PaintPlay"/> before each <see cref="Fire"/>), kept by the shot to measure its miss.</summary>
    public Vector3? ProbeAim { get; set; }
    /// <summary>The closest the last finished aimed shot's path came to its cross-hair point (m), and how many have finished: what the check reads.</summary>
    public float LastMiss { get; private set; } = -1f;
    public int Finished { get; private set; }
    /// <summary>The cross-hair's point of the last shot fired (local), for the check.</summary>
    public Vector3 LastAim { get; set; }

    public static StandardMaterial3D Material(PaintTeam team) => team == PaintTeam.B
        ? _matB ??= Make(PaintMeshes.Blue) : _matA ??= Make(PaintMeshes.Orange);

    private static StandardMaterial3D Make(Color c) => new() { AlbedoColor = c, Roughness = 0.25f, Metallic = 0f, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = 0.25f };

    public void Setup(PaintPlay play)
    {
        _play = play;
        if (play.Source.Unseen) return;   // a bot's shots fly and hit on the server, with nothing to draw them
        for (int i = 0; i < _nodes.Length; i++)
        {
            _nodes[i] = new MeshInstance3D { Name = $"Shot{i}", Mesh = PaintMeshes.Blob(), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_nodes[i]);
        }
    }

    /// <summary>Launches a shot from <paramref name="from"/> along <paramref name="dir"/> (arena-local). Drops the oldest when the pool is full.</summary>
    public void Fire(Vector3 from, Vector3 dir, PaintTeam team, float speed, float spread, bool fromTarget = false, float floatTime = PaintTuning.ShotFloatTime, float charge = 0f)
    {
        int i = FreeSlot();
        ref var s = ref _shots[i];
        s = new Shot
        {
            Live = true, FromTarget = fromTarget, Pos = from, Origin = from, Team = team,
            Arc = PaintArc.Launch(from, PaintBallistics.Spread(dir, spread, ref _rng), team, charge, speed, floatTime),
            Aim = ProbeAim ?? default, HasAim = ProbeAim.HasValue && !fromTarget, Miss = float.MaxValue,
        };
        Show(i, charge > 0f ? PaintCharge.BlobSize(charge) : 0.17f);
        Live++;
    }

    /// <summary>
    /// Launches a flight that is already made (#2408 phase 2): the player's own networked shot (<paramref name="seq"/> names it for a claim; it is predicted, so its
    /// paint goes through the source) or another player's (<paramref name="drawOnly"/>: seen, never painting and never hitting).
    /// </summary>
    public void Launch(in PaintArc arc, ushort seq = 0, bool drawOnly = false)
    {
        int i = FreeSlot();
        _shots[i] = new Shot
        {
            Live = true, DrawOnly = drawOnly, Seq = seq, Pos = arc.Pos, Origin = arc.Pos, Team = arc.Team, Arc = arc,
            Aim = ProbeAim ?? default, HasAim = ProbeAim.HasValue && !drawOnly, Miss = float.MaxValue,
        };
        Show(i, arc.Charge > 0f ? PaintCharge.BlobSize(arc.Charge) : 0.17f);
        Live++;
    }

    /// <summary>A droplet that flies out of a burst and falls: no paint, no damage.</summary>
    public void Debris(Vector3 at, PaintTeam team, int count)
    {
        for (int k = 0; k < count; k++)
        {
            int i = FreeSlot();
            float a = (PaintBallistics.Next(ref _rng) % 1000) / 1000f * MathF.Tau, up = 3f + (PaintBallistics.Next(ref _rng) % 1000) / 250f;
            float out_ = 1.5f + (PaintBallistics.Next(ref _rng) % 1000) / 330f;
            _shots[i] = new Shot { Live = true, Debris = true, Pos = at, Origin = at, Team = team, Life = 0.9f, Vel = new Vector3(MathF.Cos(a) * out_, up, MathF.Sin(a) * out_) };
            Show(i, 0.1f + (PaintBallistics.Next(ref _rng) % 100) / 1000f);
            Live++;
        }
    }

    public void Clear()
    {
        for (int i = 0; i < _shots.Length; i++) Kill(i);
    }

    private int FreeSlot()
    {
        int oldest = 0;
        for (int i = 0; i < _shots.Length; i++)
        {
            if (!_shots[i].Live) return i;
            if (_shots[i].Arc.Steps > _shots[oldest].Arc.Steps) oldest = i;
        }
        Kill(oldest);
        return oldest;
    }

    private void Show(int i, float size)
    {
        if (_nodes[i] is not { } n) return;
        n.MaterialOverride = Material(_shots[i].Team);
        n.Scale = Vector3.One * size;
        n.Position = _shots[i].Pos;
        n.Visible = true;
    }

    private void Kill(int i)
    {
        if (!_shots[i].Live) return;
        if (_shots[i].HasAim) { LastMiss = _shots[i].Miss; Finished++; }
        _shots[i].Live = false;
        if (_nodes[i] is { } hidden) hidden.Visible = false;
        Live--;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        for (int i = 0; i < _shots.Length; i++)
        {
            if (!_shots[i].Live) continue;
            ref var s = ref _shots[i];
            var prev = s.Pos;
            if (s.Debris)
            {
                s.Vel.Y -= 16f * dt;
                s.Pos += s.Vel * dt;
                s.Age += dt;
                if (s.Age > s.Life || _play.Arena.Layout.Raycast(prev, s.Pos, out _, out _, out _)) { Kill(i); continue; }
                if (_nodes[i] is { } debris) debris.Position = s.Pos;
                continue;
            }
            s.Carry += dt;
            while (s.Carry >= PaintArc.StepSeconds && s.Live)
            {
                s.Carry -= PaintArc.StepSeconds;
                StepShot(i, ref s);
            }
            if (s.Live && _nodes[i] is { } blob) blob.Position = s.Arc.Pos;
        }
    }

    /// <summary>One fixed step of a shot: it ends on the first thing its segment meets (an arena face, a target, the player), else it drips.</summary>
    private void StepShot(int i, ref Shot s)
    {
        _drips.Clear();
        bool world = s.Arc.Step(_play.Arena.Layout, s.DrawOnly ? null : _drips, out var impact);
        var prev = s.Arc.Prev;
        var pos = s.Arc.Pos;
        if (s.DrawOnly)
        {
            if (world || s.Arc.Ended) Kill(i);
            return;
        }
        float len = (pos - prev).Length();
        float best = world ? (impact.Point - prev).Length() : float.MaxValue;
        int target = -1, victim = -1;
        bool player = false;
        if (!s.FromTarget)
        {
            int d = -1;
            float t = 1f;
            if (_play.Dummies != null) d = _play.Dummies.SegmentHit(prev, pos, out t);
            if (d >= 0 && t * len < best) { best = t * len; target = d; }
            else if (_play.Source.EnemyHit(prev, pos, out int vs, out float tv) && tv * len < best) { best = tv * len; victim = vs; }
        }
        else if (_play.PlayerHit(prev, pos, out float tp) && tp * len < best) { best = tp * len; player = true; }

        if (s.HasAim && len > 1e-5f)
        {
            s.Miss = MathF.Min(s.Miss, SegmentDistance(prev, prev + (pos - prev) * (MathF.Min(best, len) / len), s.Aim));
            // a shot that ends on a face short of its point (a floor met at a grazing angle) is measured where it would have crossed the plane of the point
            if (world || target >= 0 || player) s.Miss = MathF.Min(s.Miss, PlaneMiss(pos, s.Arc.Vel, s.Arc.Age, s.Arc.FloatTime, PaintArc.StepSeconds, s.Origin, s.Aim));
        }

        float charge = s.Arc.Charge;
        if (victim >= 0)
        {
            // a body of the other team: the claim goes to the server, which judges it against its own arc and its history of the victim
            var at = prev + (pos - prev).Normalized() * best;
            _play.Source.Claim(s.Seq, victim, at, s.Arc.Steps);
            Splash(at, Vector3.Up, -1);
            Kill(i);
            return;
        }
        if (target >= 0 || player)
        {
            var at = prev + (pos - prev).Normalized() * best;
            float dist = (at - s.Origin).Length();
            float damage = charge > 0f ? PaintCharge.Damage(charge) : PaintBallistics.DamageAt(dist);
            if (target >= 0) _play.ShotHitsDummy(target, damage, s.Team, at);
            else _play.ShotHitsPlayer(damage, at);
            Splash(at, Vector3.Up, -1);
            if (charge > 0f) Debris(at, s.Team, 8);
            Kill(i);
            return;
        }
        if (world)
        {
            Splash(impact.Point, impact.Normal, impact.Panel, s.Team, charge > 0f ? PaintCharge.SplashRadius(charge) : PaintTuning.ImpactRadius, s.Arc.ImpactSplat(impact));
            if (charge > 0f) Debris(impact.Point + impact.Normal * 0.1f, s.Team, 10);
            Kill(i);
            return;
        }
        foreach (var d in _drips) _play.Source.Paint(_play, d);
        if (s.Arc.Ended) Kill(i);
    }

    /// <summary>Flies the shot on, through everything, to the plane through <paramref name="aim"/> square to the way from <paramref name="origin"/>: its distance to <paramref name="aim"/> there.</summary>
    private static float PlaneMiss(Vector3 pos, Vector3 vel, float age, float floatTime, float dt, Vector3 origin, Vector3 aim)
    {
        var n = (aim - origin).Normalized();
        float side = (pos - aim).Dot(n);
        for (int k = 0; k < 120 && side < 0f; k++)
        {
            var prev = pos; float was = side;
            PaintBallistics.Step(ref pos, ref vel, age, dt, floatTime);
            age += dt;
            side = (pos - aim).Dot(n);
            if (side >= 0f) return (prev.Lerp(pos, was / (was - side)) - aim).Length();
        }
        return side >= 0f ? (pos - aim).Length() : float.MaxValue;
    }

    private static float SegmentDistance(Vector3 a, Vector3 b, Vector3 p)
    {
        var ab = b - a;
        float t = ab.LengthSquared() > 1e-10f ? Math.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0f, 1f) : 0f;
        return (a + ab * t - p).Length();
    }

    private void Splash(Vector3 at, Vector3 normal, int panel, PaintTeam team = PaintTeam.None, float radius = PaintTuning.ImpactRadius, PackedSplat splat = default)
    {
        // the centre a hair out of the face (the arc's splat), so the paint is on the side it hit
        if (team != PaintTeam.None) _play.Source.Paint(_play, splat);
        _play.OnSplash(at, radius > PaintTuning.ImpactRadius);
    }
}
