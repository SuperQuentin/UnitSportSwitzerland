using System;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// The five practice dummies of the feel prototype (#2408), team B's blue: a hit flashes and squashes one, three or four hits (34 near,
/// 26 far) burst it into a 2.5 m splat of the attacker's colour, and it is back after 5 s. Two slide side to side; one fires slow team B
/// shots at the player, which paint and can splat. Arena-local, a child of <see cref="PaintPlay"/>; each is a node moved and scaled, none rebuilt.
/// </summary>
public partial class PaintDummies : Node3D
{
    private sealed class Dummy
    {
        public Node3D Root = null!;
        public MeshInstance3D Mesh = null!;
        public Vector3 Base, Axis;
        public float Amp, Phase, Health, ReturnLeft, NextShot, Squash, Flash, Yaw;
        public bool Alive = true, Shooter;
        public Vector3 Feet => Root.Position;
    }

    /// <summary>Where they stand, in arena-local metres: (x, z), slide axis and amplitude, whether it shoots.</summary>
    private static readonly (float X, float Z, float AxisX, float AxisZ, float Amp, bool Shooter)[] Spots =
    [
        (-16f, 6f, 0, 0, 0f, false),
        (-10f, 11f, 1, 0, 2.5f, false),
        (17f, 5f, 0, 0, 0f, false),
        (-19f, -9.5f, 0, 1, 2f, false),
        (11f, -9f, 0, 0, 0f, true),
    ];

    private readonly Dummy[] _all = new Dummy[Spots.Length];
    private PaintPlay _play = null!;
    private static StandardMaterial3D? _flash;
    private double _clock;

    public int Count => _all.Length;
    public bool IsAlive(int i) => _all[i].Alive;
    public float HealthOf(int i) => _all[i].Health;
    public Vector3 FeetOf(int i) => _all[i].Feet;
    public bool IsShooter(int i) => _all[i].Shooter;
    /// <summary>Bursts so far (a counter for the check and the report).</summary>
    public int Burst { get; private set; }

    public void Setup(PaintPlay play)
    {
        _play = play;
        _flash ??= new StandardMaterial3D { AlbedoColor = Colors.White, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        for (int i = 0; i < Spots.Length; i++)
        {
            var sp = Spots[i];
            var root = new Node3D { Name = $"Dummy{i}", Position = new Vector3(sp.X, 0, sp.Z) };
            var mesh = new MeshInstance3D { Name = "Body", Mesh = PaintMeshes.Dummy(), MaterialOverride = Adventure.Rewards.RewardMeshes.Material() };
            root.AddChild(mesh);
            AddChild(root);
            _all[i] = new Dummy
            {
                Root = root, Mesh = mesh, Base = root.Position, Axis = new Vector3(sp.AxisX, 0, sp.AxisZ), Amp = sp.Amp, Phase = i * 1.7f,
                Health = PaintTuning.DummyHealth, Shooter = sp.Shooter, NextShot = 2f + i,
            };
        }
    }

    /// <summary>Everyone back, whole, where they started (the arena's reset).</summary>
    public void Reset()
    {
        foreach (var d in _all)
        {
            d.Alive = true; d.Health = PaintTuning.DummyHealth; d.ReturnLeft = 0f; d.Root.Visible = true; d.Squash = d.Flash = 0f;
            d.Root.Position = d.Base;
        }
        Burst = 0;
    }

    /// <summary>The first live dummy a segment passes through (-1 for none), and where along it (0..1).</summary>
    public int SegmentHit(Vector3 a, Vector3 b, out float t)
    {
        int best = -1;
        t = 1f;
        for (int i = 0; i < _all.Length; i++)
        {
            if (!_all[i].Alive) continue;
            if (PaintBallistics.SegmentHitsCapsule(a, b, _all[i].Feet, PaintTuning.DummyHeight, PaintTuning.DummyRadius, out float ti) && ti < t)
            {
                t = ti;
                best = i;
            }
        }
        return best;
    }

    /// <summary>A hit of <paramref name="damage"/>: true when it burst the dummy.</summary>
    public bool Hit(int i, float damage, PaintTeam attacker)
    {
        var d = _all[i];
        if (!d.Alive) return false;
        d.Health -= damage;
        d.Flash = 0.09f;
        d.Squash = 1f;
        if (d.Health > 0f) return false;
        d.Alive = false;
        d.ReturnLeft = PaintTuning.DummyReturnSeconds;
        d.Root.Visible = false;
        Burst++;
        _play.Arena.Paint(Splat.At(d.Feet + Vector3.Up * 0.02f, PaintTuning.SplatBurstRadius, attacker, (ushort)(0x5100 + Burst)));
        _play.Shots.Debris(d.Feet + Vector3.Up * 1.1f, attacker, 10);
        return true;
    }

    public override void _PhysicsProcess(double delta)
    {
        float dt = (float)delta;
        _clock += delta;
        var me = _play.PlayerLocal;
        for (int i = 0; i < _all.Length; i++)
        {
            var d = _all[i];
            if (!d.Alive)
            {
                if ((d.ReturnLeft -= dt) <= 0f)
                {
                    d.Alive = true; d.Health = PaintTuning.DummyHealth; d.Root.Visible = true;
                    d.Squash = d.Flash = 0f;
                }
                continue;
            }
            if (d.Amp > 0f)
                d.Root.Position = d.Base + d.Axis * (d.Amp * MathF.Sin((float)_clock * PaintTuning.DummySlideSpeed / d.Amp + d.Phase));
            // faces the player
            var to = me - d.Feet;
            if (to.X * to.X + to.Z * to.Z > 0.01f) d.Yaw = Mathf.LerpAngle(d.Yaw, MathF.Atan2(-to.X, -to.Z), MathX_Damp(6f, dt));
            d.Root.Rotation = new Vector3(0, d.Yaw, 0);
            if (d.Squash > 0f)
            {
                d.Squash = MathF.Max(0f, d.Squash - dt * 5f);
                float k = MathF.Sin(d.Squash * MathF.PI);
                d.Root.Scale = new Vector3(1f + 0.12f * k, 1f - 0.14f * k, 1f + 0.12f * k);
            }
            else if (d.Root.Scale != Vector3.One) d.Root.Scale = Vector3.One;
            if (d.Flash > 0f)
            {
                d.Flash -= dt;
                d.Mesh.MaterialOverride = d.Flash > 0f ? _flash : Adventure.Rewards.RewardMeshes.Material();
            }
            if (d.Shooter && (d.NextShot -= dt) <= 0f) Shoot(d);
        }
    }

    private static float MathX_Damp(float rate, float dt) => 1f - MathF.Exp(-rate * dt);

    private void Shoot(Dummy d)
    {
        var chest = _play.PlayerLocal + Vector3.Up * (_play.PlayerDiving ? 0.3f : 1.1f);
        var from = d.Feet + Vector3.Up * 1.2f;
        float dist = (chest - from).Length();
        if (!_play.Vitals.Alive || dist > PaintTuning.DummyShotRange || _play.PlayerHidden
            || _play.Arena.Layout.Raycast(from, chest, out _, out _, out _))
        {
            d.NextShot = 0.4f;   // nothing to shoot at: look again soon
            return;
        }
        d.NextShot = PaintTuning.DummyShotInterval;
        float flight = dist / PaintTuning.DummyShotSpeed;
        // lead a moving target half way and aim over the little drop the arc has
        var aim = chest + _play.PlayerVelocity * (flight * 0.6f) + Vector3.Up * (0.5f * PaintTuning.ShotFloatGravity * flight * flight);
        _play.Shots.Fire(from, (aim - from).Normalized(), PaintTeam.B, PaintTuning.DummyShotSpeed, 0.02f, fromTarget: true, floatTime: 3f);
    }
}
