using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Crafting;
using UnitSport.Interiors;
using UnitSport.World;
using static UnitSport.Occasions.PropColors;
using static UnitSport.Occasions.Festivals.Furcon.TerraceLayout;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// The pool's water as the swim code reads it (#2342): a warm basin on the terrace's deck, added to <see cref="WaterField"/> while the node
/// stands, so a swimmer, a wader and a mantle out of the water all work through the one reading they already use. Its level is read off the node's
/// transform every call (the origin shifter moves it); waves scale 0, flat. A tub of 8 x 4 m, <see cref="TerraceLayout.WaterDepth"/> of water over
/// the deck, which is its floor.
/// </summary>
public partial class PoolBasin : Node3D, WaterField.IWaterVolume
{
    public bool Warm => true;

    public override void _EnterTree() => WaterField.AddVolume(this);

    public override void _ExitTree() => WaterField.RemoveVolume(this);

    public bool TryLevel(Vector3 world, out float level)
    {
        level = 0f;
        if (!IsInsideTree()) return false;
        var l = ToLocal(world);
        if (Mathf.Abs(l.X) > (float)PoolLength / 2 || Mathf.Abs(l.Z) > (float)PoolWidth / 2 || l.Y < -0.4f || l.Y > (float)TubHeight + 1f) return false;
        level = GlobalPosition.Y + (float)WaterDepth;
        return true;
    }
}

/// <summary>
/// The hostel's terrace on every client (#2342, phase 3): a paved deck on a plinth over the shelf west of the hostel, the heated pool as a tub
/// standing on it (a ramp up to its rim, the water a <see cref="PoolBasin"/> with a drifting shader and steam), a heat lamp that dries a wet suit, and
/// the campfire ring with four log seats beside it (lit while the programme's campfire runs). Built by <see cref="FurconSite"/> as one piece at
/// <see cref="TerraceLayout"/>'s origin; <see cref="Settle"/> reads the ground under it and builds the deck, tub and ramp to it (again when the ground
/// changes), so nothing is rebuilt per frame. The frame: local +X away from the hostel, terrace +Y is node -Z.
/// </summary>
public partial class FurconTerrace : Node3D
{
    public const string NodeName = "FurconTerrace";

    /// <summary>For checks: the fire burns whatever the programme says.</summary>
    public static bool? LitOverride { get; set; }

    private static readonly Color Plank = Matte(0.66f, 0.50f, 0.34f), PlankDark = Matte(0.50f, 0.36f, 0.24f), Stone = Matte(0.58f, 0.58f, 0.56f);
    private static readonly Color Tile = Matte(0.86f, 0.90f, 0.90f), Teal = Matte(FurconBrand.Teal.R, FurconBrand.Teal.G, FurconBrand.Teal.B);
    private static readonly Color LampHead = Matte(0.95f, 0.55f, 0.18f), Metal = Matte(0.32f, 0.32f, 0.34f), Log = Matte(0.40f, 0.27f, 0.16f);

    private Node3D? _body;
    private PoolBasin _basin = null!;
    private Node3D _fireAt = null!;
    private CampfireNode? _fire;
    private readonly Node3D[] _seats = new Node3D[4];
    private float _look, _top;

    /// <summary>The deck's top over the node's origin, m (after <see cref="Settle"/>).</summary>
    public float Top => _top;

    public bool Settled { get; private set; }

    /// <summary>The fire burns now (checks).</summary>
    public bool FireLit => _fire?.Burning == true;

    /// <summary>The ring's fire burns within <paramref name="reach"/> of a point: a fire to cook at (<c>CraftStations</c>).</summary>
    public static bool CookFireNear(Vector3 at, float reach) =>
        FurconSite.Instance?.GetNodeOrNull<FurconTerrace>(NodeName) is { _fire: { Burning: true } } t && t._fireAt.GlobalPosition.DistanceTo(at) <= reach;

    public PoolBasin Basin => _basin;

    /// <summary>A node's point from the frame: terrace (x, y) at height h over the origin (terrace +Y is node -Z).</summary>
    public static Vector3 P(double x, double y, double h) => new((float)x, (float)h, (float)-y);

    public FurconTerrace()
    {
        Name = NodeName;
        _basin = new PoolBasin { Name = "Pool" };
        AddChild(_basin);
        _fireAt = new Node3D { Name = "FireRing" };
        AddChild(_fireAt);
        for (int k = 0; k < _seats.Length; k++)
        {
            _seats[k] = new Node3D { Name = $"LogSeat{k}" };
            AddChild(_seats[k]);
        }
    }

    public override void _Ready()
    {
        BuildWater();
        BuildSteam();
        for (int k = 0; k < _seats.Length; k++)
        {
            double a = Mathf.Pi / 4 + k * Mathf.Pi / 2, sx = FireX + SeatRadius * Mathf.Cos(a), sy = FireY + SeatRadius * Mathf.Sin(a);
            _seats[k].Position = P(sx, sy, 0.45);
            // faces the fire: its -Z toward the ring's middle
            var to = P(FireX - sx, FireY - sy, 0);
            _seats[k].Rotation = new Vector3(0, Mathf.Atan2(-to.X, -to.Z), 0);
            ChairSeats.AddSeat(_seats[k], Vector3.Zero, Vector3.Forward, 0.45f);
        }
        RefreshFire();
    }

    public override void _Process(double delta)
    {
        _look -= (float)delta;
        if (_look > 0) return;
        _look = 1f;
        RefreshFire();
    }

    private void RefreshFire()
    {
        bool lit = LitOverride ?? FurconService.Instance?.State.Now.Any(i => i.Activity == FurconActivity.Campfire) == true;
        if (_fire != null && _fire.Burning == lit) return;
        _fire?.QueueFree();
        _fire = new CampfireNode(lit ? CampfireClock.Lit(WorldClock.EnvNow) : "") { Name = "Fire" };
        _fireAt.AddChild(_fire);
    }

    /// <summary>
    /// Reads the ground under the terrace (<paramref name="ground"/>: a world point to its ground height, or null where unknown) and builds the deck,
    /// plinth, tub and ramp to it: the deck's top is the highest ground under it and a little more, the plinth reaches down to the lowest.
    /// </summary>
    public void Settle(Func<Vector3, float?> ground)
    {
        float oy = GlobalPosition.Y;
        float H(double x, double y) => (ground(ToGlobal(P(x, y, 0))) ?? oy) - oy;
        float hi = float.MinValue, lo = float.MaxValue;
        for (double x = -DeckHalfX; x <= DeckHalfX + 0.01; x += 2.5)
            for (double y = -DeckHalfY; y <= DeckHalfY + 0.01; y += 2)
            {
                float h = H(x, y);
                hi = Mathf.Max(hi, h);
                lo = Mathf.Min(lo, h);
            }
        float top = hi + (float)DeckLift;
        bool changed = !Settled || Mathf.Abs(top - _top) > 0.01f || _body == null;
        _top = top;
        _basin.Position = P(PoolX, PoolY, top);
        _fireAt.Position = P(FireX, FireY, H(FireX, FireY));
        for (int k = 0; k < _seats.Length; k++)
        {
            var p = _seats[k].Position;
            double a = Mathf.Pi / 4 + k * Mathf.Pi / 2;
            p.Y = H(FireX + SeatRadius * Mathf.Cos(a), FireY + SeatRadius * Mathf.Sin(a)) + 0.45f;
            _seats[k].Position = p;
        }
        if (changed) BuildBody(lo - 0.6f);
        Settled = true;
    }

    private void BuildBody(float bottom)
    {
        _body?.QueueFree();
        var body = new StaticBody3D { Name = "Body" };
        body.AddToGroup(Player.FootPlayer.NoClimbGroup);
        // MeshScratch draws in the avatar's space, +X to the left: the mesh is turned back with Scale.X = -1 so it lies where the collision does
        var s = new MeshScratch();
        float top = _top, tub = (float)TubHeight;
        void Solid(Vector3 centre, Vector3 size, Color c, Basis? o = null)
        {
            s.Box(centre, size, c, o);
            var shape = new CollisionShape3D { Shape = new BoxShape3D { Size = size }, Position = centre };
            if (o is { } b) shape.Basis = b;
            body.AddChild(shape);
        }
        // the plinth, a stone footing from under the lowest ground up to the deck's underside, and the plank deck on it
        float plinth = top - 0.12f - bottom;
        Solid(P(0, 0, bottom + plinth / 2), new Vector3((float)DeckHalfX * 2 - 0.1f, plinth, (float)DeckHalfY * 2 - 0.1f), Stone);
        Solid(P(0, 0, top - 0.06f), new Vector3((float)DeckHalfX * 2, 0.12f, (float)DeckHalfY * 2), Plank);
        // plank seams and a darker edging, drawn only
        for (double x = -DeckHalfX + 1.25; x < DeckHalfX; x += 1.25) s.Box(P(x, 0, top + 0.004), new Vector3(0.03f, 0.01f, (float)DeckHalfY * 2), PlankDark);
        // the tub: four rim walls round the 8 x 4 water, tiled on top, a teal band
        double ox = PoolX, hl = PoolLength / 2, hw = PoolWidth / 2, r = RimWidth;
        Solid(P(ox, hw + r / 2, top + tub / 2), new Vector3((float)(PoolLength + 2 * r), tub, (float)r), Tile);
        Solid(P(ox, -hw - r / 2, top + tub / 2), new Vector3((float)(PoolLength + 2 * r), tub, (float)r), Tile);
        Solid(P(ox + hl + r / 2, 0, top + tub / 2), new Vector3((float)r, tub, (float)PoolWidth), Tile);
        Solid(P(ox - hl - r / 2, 0, top + tub / 2), new Vector3((float)r, tub, (float)PoolWidth), Tile);
        s.Box(P(ox, hw + r / 2, top + tub + 0.02), new Vector3((float)(PoolLength + 2 * r) + 0.04f, 0.04f, (float)r + 0.04f), Teal);
        s.Box(P(ox, -hw - r / 2, top + tub + 0.02), new Vector3((float)(PoolLength + 2 * r) + 0.04f, 0.04f, (float)r + 0.04f), Teal);
        s.Box(P(ox + hl + r / 2, 0, top + tub + 0.02), new Vector3((float)r + 0.04f, 0.04f, (float)PoolWidth - 0.04f), Teal);
        s.Box(P(ox - hl - r / 2, 0, top + tub + 0.02), new Vector3((float)r + 0.04f, 0.04f, (float)PoolWidth - 0.04f), Teal);
        // the ramp from the deck up to the rim's hostel-side end
        double run = ox - hl - r - RampFootX, slope = Math.Sqrt(run * run + tub * tub), ang = Math.Atan2(tub, run);
        var tilt = new Basis(Vector3.Back, (float)ang);
        var mid = P(RampFootX + run / 2, 0, top + tub / 2) - tilt * new Vector3(0, 0.1f, 0);
        Solid(mid, new Vector3((float)slope, 0.2f, (float)RampWidth), Plank, tilt);
        // the heat lamp: a post and a warm head, over the deck's hostel corner
        s.Box(P(LampX, LampY, top + 0.05), new Vector3(0.4f, 0.1f, 0.4f), Metal);
        s.Tube(P(LampX, LampY, top + 0.1), P(LampX, LampY, top + 2.3), 0.05f, 0.04f, Metal, 6);
        s.Tube(P(LampX, LampY, top + 2.3), P(LampX + 0.35, LampY, top + 2.2), 0.04f, 0.04f, Metal, 6);
        s.Tube(P(LampX + 0.3, LampY, top + 2.2), P(LampX + 0.6, LampY, top + 2.2), 0.24f, 0.12f, LampHead, 10);
        var lampShape = new CollisionShape3D { Shape = new CylinderShape3D { Radius = 0.2f, Height = 2.2f }, Position = P(LampX, LampY, top + 1.1) };
        body.AddChild(lampShape);
        // the four log seats and the stones are drawn here too (their nodes carry the sit)
        for (int k = 0; k < _seats.Length; k++)
        {
            double a = Mathf.Pi / 4 + k * Mathf.Pi / 2, sx = FireX + SeatRadius * Mathf.Cos(a), sy = FireY + SeatRadius * Mathf.Sin(a);
            var at = _seats[k].Position;
            var basis = new Basis(Vector3.Up, _seats[k].Rotation.Y);
            s.Box(at - new Vector3(0, 0.225f, 0), new Vector3(1.3f, 0.45f, 0.4f), Log, basis);
            body.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(1.3f, 0.45f, 0.4f) }, Position = at - new Vector3(0, 0.225f, 0), Basis = basis });
        }
        body.AddChild(new MeshInstance3D { Name = "Mesh", Mesh = s.Build(), MaterialOverride = FurconModels.FrameMaterial(), Scale = new Vector3(-1f, 1f, 1f) });
        AddChild(body);
        _body = body;
    }

    private const string WaterShader = @"
shader_type spatial;
render_mode blend_mix, depth_draw_always, cull_disabled, specular_schlick_ggx;
uniform vec4 shallow : source_color = vec4(0.30, 0.80, 0.82, 0.78);
uniform vec4 glint : source_color = vec4(0.85, 1.0, 1.0, 1.0);
void fragment() {
    vec2 p = UV * vec2(8.0, 4.0);
    float w = sin(p.x * 3.1 + TIME * 0.9) * sin(p.y * 3.7 - TIME * 0.7) + sin((p.x + p.y) * 2.3 + TIME * 0.5);
    float lines = smoothstep(0.82, 1.0, w * 0.5 + 0.5);
    ALBEDO = mix(shallow.rgb, glint.rgb, lines * 0.55);
    ALPHA = shallow.a;
    ROUGHNESS = 0.08;
    METALLIC = 0.0;
    SPECULAR = 0.7;
}";

    private void BuildWater()
    {
        var m = new ShaderMaterial { Shader = new Shader { Code = WaterShader } };
        var plane = new PlaneMesh { Size = new Vector2((float)PoolLength, (float)PoolWidth) };
        _basin.AddChild(new MeshInstance3D
        {
            Name = "Water", Mesh = plane, MaterialOverride = m, Position = new Vector3(0, (float)WaterDepth, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    /// <summary>Steam off the warm water: a few slow soft puffs, a fixed handful of particles (no per-frame work of ours).</summary>
    private void BuildSteam()
    {
        var ramp = new Gradient();
        ramp.SetColor(0, new Color(1f, 1f, 1f, 0f));
        ramp.SetColor(1, new Color(1f, 1f, 1f, 0f));
        ramp.AddPoint(0.3f, new Color(1f, 1f, 1f, 0.28f));
        _basin.AddChild(new CpuParticles3D
        {
            Name = "Steam", Amount = 36, Lifetime = 4f, Position = new Vector3(0, (float)WaterDepth + 0.05f, 0),
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Box, EmissionBoxExtents = new Vector3((float)PoolLength / 2 - 0.3f, 0.02f, (float)PoolWidth / 2 - 0.3f),
            Direction = Vector3.Up, Spread = 8f, InitialVelocityMin = 0.25f, InitialVelocityMax = 0.5f,
            Gravity = new Vector3(0.05f, 0.05f, 0), ScaleAmountMin = 0.8f, ScaleAmountMax = 1.6f, ColorRamp = ramp,
            Mesh = new QuadMesh
            {
                Size = new Vector2(1.2f, 1.2f),
                Material = new StandardMaterial3D
                {
                    ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true,
                    BillboardMode = BaseMaterial3D.BillboardModeEnum.Particles,
                    Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                },
            },
        });
    }

    /// <summary>The terrace as the model viewer shows it: on flat ground.</summary>
    [Showcase("Furcon", "Terrace and pool")]
    public static Node3D Showcase()
    {
        var holder = new Node3D { Name = "FurconTerraceShowcase" };
        var t = new FurconTerrace();
        holder.AddChild(t);
        t.Ready += () => t.Settle(w => w.Y);
        return holder;
    }
}
