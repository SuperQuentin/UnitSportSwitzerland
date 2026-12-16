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
        public bool Live, Debris, FromTarget;
        public Vector3 Pos, Vel, Origin;
        public float Age, Life, Carry;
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

    public static StandardMaterial3D Material(PaintTeam team) => team == PaintTeam.B
        ? _matB ??= Make(PaintMeshes.Blue) : _matA ??= Make(PaintMeshes.Orange);

    private static StandardMaterial3D Make(Color c) => new() { AlbedoColor = c, Roughness = 0.25f, Metallic = 0f, EmissionEnabled = true, Emission = c, EmissionEnergyMultiplier = 0.25f };

    public void Setup(PaintPlay play)
    {
        _play = play;
        for (int i = 0; i < _nodes.Length; i++)
        {
            _nodes[i] = new MeshInstance3D { Name = $"Shot{i}", Mesh = PaintMeshes.Blob(), Visible = false, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            AddChild(_nodes[i]);
        }
    }

    /// <summary>Launches a shot from <paramref name="from"/> along <paramref name="dir"/> (arena-local). Drops the oldest when the pool is full.</summary>
    public void Fire(Vector3 from, Vector3 dir, PaintTeam team, float speed, float spread, bool fromTarget = false, float floatTime = PaintTuning.ShotFloatTime, float charge = 0f)
    {
        int i = Free();
        ref var s = ref _shots[i];
        s = new Shot
        {
            Live = true, FromTarget = fromTarget, Pos = from, Origin = from, Team = team,
            Arc = PaintArc.Launch(from, PaintBallistics.Spread(dir, spread, ref _rng), team, charge, speed, floatTime),
        };
        Show(i, charge > 0f ? PaintCharge.BlobSize(charge) : 0.17f);
        Live++;
    }

    /// <summary>A droplet that flies out of a burst and falls: no paint, no damage.</summary>
    public void Debris(Vector3 at, PaintTeam team, int count)
    {
        for (int k = 0; k < count; k++)
        {
            int i = Free();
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

    private int Free()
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
        var n = _nodes[i];
        n.MaterialOverride = Material(_shots[i].Team);
        n.Scale = Vector3.One * size;
        n.Position = _shots[i].Pos;
        n.Visible = true;
    }

    private void Kill(int i)
    {
        if (!_shots[i].Live) return;
        _shots[i].Live = false;
        _nodes[i].Visible = false;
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
                _nodes[i].Position = s.Pos;
                continue;
            }
            s.Carry += dt;
            while (s.Carry >= PaintArc.StepSeconds && s.Live)
            {
                s.Carry -= PaintArc.StepSeconds;
                StepShot(i, ref s);
            }
            if (s.Live) _nodes[i].Position = s.Arc.Pos;
        }
    }

    /// <summary>One fixed step of a shot: it ends on the first thing its segment meets (an arena face, a target, the player), else it drips.</summary>
    private void StepShot(int i, ref Shot s)
    {
        _drips.Clear();
        bool world = s.Arc.Step(_play.Arena.Layout, _drips, out var impact);
        var prev = s.Arc.Prev;
        var pos = s.Arc.Pos;
        float len = (pos - prev).Length();
        float best = world ? (impact.Point - prev).Length() : float.MaxValue;
        int target = -1;
        bool player = false;
        if (!s.FromTarget)
        {
            int d = -1;
            float t = 1f;
            if (_play.Dummies != null) d = _play.Dummies.SegmentHit(prev, pos, out t);
            if (d >= 0 && t * len < best) { best = t * len; target = d; }
        }
        else if (_play.PlayerHit(prev, pos, out float tp) && tp * len < best) { best = tp * len; player = true; }

        float charge = s.Arc.Charge;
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
        foreach (var d in _drips) _play.Arena.Paint(d.ToSplat());
        if (s.Arc.Ended) Kill(i);
    }

    private void Splash(Vector3 at, Vector3 normal, int panel, PaintTeam team = PaintTeam.None, float radius = PaintTuning.ImpactRadius, PackedSplat splat = default)
    {
        // the centre a hair out of the face (the arc's splat), so the paint is on the side it hit
        if (team != PaintTeam.None) _play.Arena.Paint(splat.ToSplat());
        _play.OnSplash(at, radius > PaintTuning.ImpactRadius);
    }
}
