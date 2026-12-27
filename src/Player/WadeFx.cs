using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.World;

namespace UnitSport.Player;

/// <summary>
/// The look of wading (#380): the legs throw spray and leave foam on the moving surface, on every peer from its own
/// copy of the waves. How deep the owner stands and what it costs its pace: <see cref="PlayerSwim.WadeDepth"/>.
/// </summary>
internal sealed class WadeFx(FootPlayer body)
{
    private readonly FootPlayer _body = body;

    private GpuParticles3D? _wadeSpray, _wadeFoam;
    private Vector2 _wadeSprayWater, _wadeFoamWater;
    private float _shownWadeSpray = -1f, _shownWadeFoam = -1f;

    /// <summary>
    /// Per frame, every peer: spray round the legs of a wader and foam left on the water, and on a
    /// remote copy its strides are heard through <c>Audio.BodySteps</c> (the owner's through <c>PlayerFeel</c>).
    /// </summary>
    internal void Tick(float dt)
    {
        if (_wadeSpray == null && (DisplayServer.GetName() == "headless" || !_body.IsInsideTree())) return;
        bool owner = _body.IsMultiplayerAuthority();
        bool walking = _body.RideKindId == (int)RideKind.OnFoot && !_body.IsSwimming && !_body.IsClimbing && !_body.Ragdolled && _body.RidingWith == 0 && _body.Visible;
        float depth = 0f, level = 0f;
        if (walking && WaterField.TryLevelAt(_body.GlobalPosition, out level)) depth = Mathf.Max(0f, level - _body.GlobalPosition.Y);
        float speed = owner ? MathX.FlatLength(_body.Velocity) : _body.PoseKind == FootPlayer.PoseStride ? _body.Anim.X : 0f;
        float spray = Wading.Spray(depth, speed);
        if (spray <= 0f && _wadeSpray == null) return;
        BuildWadeFx();
        float foam = depth > 0.15f && speed > 0.3f ? Mathf.Clamp(depth * 1.2f, 0.3f, 1f) * Mathf.Clamp(speed / 2f, 0.3f, 1f) : 0f;
        SetEmitting(_wadeSpray!, spray, ref _shownWadeSpray);
        SetEmitting(_wadeFoam!, foam, ref _shownWadeFoam);
        // a little ahead of the feet, where the shins push into the water
        var ahead = speed > 0.1f ? (owner ? _body.Velocity with { Y = 0 } : -_body.GlobalTransform.Basis.Z).Normalized() * 0.18f : Vector3.Zero;
        if (spray > 0f) WakeFoam.OnSurface(_wadeSpray!, _body.GlobalPosition + ahead, 0.02f, ref _wadeSprayWater);
        if (foam > 0f) WakeFoam.OnSurface(_wadeFoam!, _body.GlobalPosition + ahead * 0.5f, 0.01f, ref _wadeFoamWater);
    }

    private static void SetEmitting(GpuParticles3D p, float amount, ref float shown)
    {
        float q = Mathf.Round(amount * 10f) / 10f;
        if (q == shown) return;
        shown = q;
        p.Emitting = q > 0f;
        if (q > 0f) p.AmountRatio = q;
    }

    /// <summary>The two emitters, built the first time this player wades (on peers that draw).</summary>
    private void BuildWadeFx()
    {
        if (_wadeSpray != null) return;
        var foamColour = new Color(0.93f, 0.96f, 1f);
        _wadeSpray = WadeEmitter("WadeSpray", 70, 0.75f, 0.06f, lying: false, new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Ring,
            EmissionRingAxis = Vector3.Up, EmissionRingRadius = 0.26f, EmissionRingInnerRadius = 0.12f, EmissionRingHeight = 0.04f,
            Direction = Vector3.Up, Spread = 32f,
            InitialVelocityMin = 1.1f, InitialVelocityMax = 2.6f,
            Gravity = new Vector3(0, -9.8f, 0), DampingMin = 0.2f, DampingMax = 0.6f,
            ScaleMin = 0.6f, ScaleMax = 1.4f,
            Color = foamColour, ColorRamp = WadeFade(0.9f),
        });
        _wadeFoam = WadeEmitter("WadeFoam", 50, 1.6f, 0.17f, lying: true, new ParticleProcessMaterial
        {
            EmissionShape = ParticleProcessMaterial.EmissionShapeEnum.Ring,
            EmissionRingAxis = Vector3.Up, EmissionRingRadius = 0.3f, EmissionRingInnerRadius = 0.15f, EmissionRingHeight = 0.01f,
            Direction = Vector3.Right, Spread = 180f, Flatness = 1f,
            InitialVelocityMin = 0.15f, InitialVelocityMax = 0.5f,
            Gravity = Vector3.Zero, DampingMin = 0.3f, DampingMax = 0.6f,
            ScaleMin = 0.7f, ScaleMax = 1.3f, ScaleCurve = WadeGrow(),
            Color = foamColour, ColorRamp = WadeFade(0.5f),
        });
    }

    private GpuParticles3D WadeEmitter(string name, int amount, float life, float size, bool lying, ParticleProcessMaterial mat)
    {
        var p = new GpuParticles3D
        {
            Name = name, Amount = amount, Lifetime = life, Emitting = false, ProcessMaterial = mat,
            DrawPass1 = new QuadMesh
            {
                Size = new Vector2(size, size),
                Orientation = lying ? PlaneMesh.OrientationEnum.Y : PlaneMesh.OrientationEnum.Z,
                Material = WakeFoam.Material(lying),
            },
            // left where they fell, on the water's own waves (WakeFoam)
            LocalCoords = false, TopLevel = true,
            VisibilityAabb = new Aabb(new Vector3(-4, -2, -4), new Vector3(8, 5, 8)),
        };
        _body.AddChild(p);
        return p;
    }

    private static CurveTexture WadeGrow()
    {
        var c = new Curve();
        c.AddPoint(new Vector2(0, 0.5f));
        c.AddPoint(new Vector2(1, 1.8f));
        return new CurveTexture { Curve = c };
    }

    private static GradientTexture1D WadeFade(float alpha)
    {
        var g = new Gradient();
        g.SetColor(0, new Color(1, 1, 1, alpha));
        g.SetColor(1, new Color(1, 1, 1, 0));
        return new GradientTexture1D { Gradient = g };
    }
}
