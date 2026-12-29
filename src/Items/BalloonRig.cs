using Godot;
using UnitSport.Audio;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>
/// The sky balloon over a body (#3293): a bar in the hanging hands, two lines up to the knot, the balloon. A child of the
/// body on every peer, drawn from its replicated <see cref="FootPlayer.BalloonState"/>: it fills by scaling, and once the
/// line is let go it floats on up and is gone. No mesh is built after the first (<c>general/no-mesh-rebuild-per-frame</c>).
/// </summary>
public partial class BalloonRig : Node3D
{
    public const string NodeName = "BalloonRig";
    public const string Group = "balloon_rig";

    /// <summary>The hanging pose's hands, the knot under the balloon, and the balloon's middle, above the feet.</summary>
    private const float HandsAt = 1.99f, KnotAt = 3.3f;
    public const float BalloonAt = KnotAt + 1.45f;
    private const float Empty = 0.12f, FloatAway = 4f;

    private static ArrayMesh? _balloon, _line;

    private readonly Node3D _envelope = new() { Name = "Envelope", Position = new Vector3(0, KnotAt, 0) };
    private Node3D _lines = null!;
    private FootPlayer? _body;
    private int _seen;
    private float _filled, _gone, _clock;

    public static void Ensure(FootPlayer body)
    {
        if (body.HasNode(NodeName)) return;
        body.AddChild(new BalloonRig { Name = NodeName, _body = body });
    }

    public override void _Ready()
    {
        AddToGroup(Group);
        _envelope.AddChild(Part(BalloonMesh()));
        AddChild(_envelope);
        _lines = Part(LineMesh());
        AddChild(_lines);
    }

    private static MeshInstance3D Part(ArrayMesh mesh) => new() { Mesh = mesh, MaterialOverride = ItemDefs.Material };

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        if (_body == null) return;
        int state = _body.BalloonState;
        _clock += dt;
        if (state == FootPlayer.BalloonNone)
        {
            // let go: the lines stay with nobody, the balloon goes on up and away
            if (_gone <= 0f && !TopLevel)
            {
                var at = GlobalTransform;
                TopLevel = true;
                GlobalTransform = at;
                _lines.Visible = false;
            }
            _gone += dt;
            GlobalPosition += Vector3.Up * 6f * dt;
            _envelope.Scale = Vector3.One * Mathf.Max(0.05f, 1f - _gone / FloatAway) * _filled;
            if (_gone >= FloatAway) QueueFree();
            return;
        }
        if (_gone > 0f || TopLevel)   // tied again while the old one was still floating off
        {
            TopLevel = false;
            Transform = Transform3D.Identity;
            _lines.Visible = _envelope.Visible = true;
            _gone = 0f;
            _seen = 0;
        }
        if (state != _seen)
        {
            if (state == FootPlayer.BalloonFilling) { _filled = Empty; Play(SfxSynth.BalloonInflate, -4f); }
            else
            {
                if (_seen == FootPlayer.BalloonFilling) Play(SfxSynth.BalloonYank, 0f);
                _filled = 1f;   // a late joiner sees it full
            }
            _seen = state;
        }
        if (_filled < 1f) _filled = Mathf.MoveToward(_filled, 1f, dt * (1f - Empty) / BalloonRules.InflateSeconds);
        _envelope.Scale = Vector3.One * _filled;
        _envelope.Rotation = new Vector3(Mathf.Sin(_clock * 1.7f) * 0.05f, 0, Mathf.Sin(_clock * 1.3f + 1f) * 0.06f);
    }

    private void Play(AudioStream stream, float db)
    {
        var s = new AudioStreamPlayer3D
        {
            Stream = stream, VolumeDb = db, UnitSize = 12f, MaxDistance = 400f, Bus = SfxBus.Name, Position = new Vector3(0, KnotAt, 0),
        };
        AddChild(s);
        s.Finished += s.QueueFree;
        s.Play();
    }

    /// <summary>A pop at <paramref name="at"/>: the balloon there is gone, scraps of it fall.</summary>
    public static void Burst(Node parent, Vector3 at)
    {
        BalloonRig? nearest = null;
        float best = 60f * 60f;   // the body moves on between the pop and its arrival
        foreach (var node in parent.GetTree().GetNodesInGroup(Group))
            if (node is BalloonRig rig && rig.GlobalPosition.DistanceSquaredTo(at) is var d && d < best) { best = d; nearest = rig; }
        if (nearest != null) nearest._envelope.Visible = false;

        var scraps = new CpuParticles3D
        {
            Emitting = true, OneShot = true, Explosiveness = 1f, Amount = 40, Lifetime = 2.5, TopLevel = true,
            Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.02f, 0.1f), Material = new StandardMaterial3D { AlbedoColor = Skin, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } },
            EmissionShape = CpuParticles3D.EmissionShapeEnum.Sphere, EmissionSphereRadius = 0.8f, Spread = 180f,
            InitialVelocityMin = 3f, InitialVelocityMax = 9f, Gravity = new Vector3(0, -4f, 0), DampingMin = 2f, DampingMax = 4f,
            AngleMin = -180f, AngleMax = 180f,
        };
        parent.AddChild(scraps);
        scraps.GlobalPosition = at;
        parent.GetTree().CreateTimer(3.0).Timeout += () => { if (IsInstanceValid(scraps)) scraps.QueueFree(); };
    }

    private static readonly Color Skin = new(0.90f, 0.36f, 0.14f), Band = new(0.97f, 0.91f, 0.74f), Dark = new(0.22f, 0.17f, 0.14f),
        Cord = new(0.82f, 0.74f, 0.55f), Wood = new(0.55f, 0.38f, 0.20f);

    /// <summary>The balloon, its knot at the origin: an orange skin with a cream belt.</summary>
    public static ArrayMesh BalloonMesh()
    {
        if (_balloon != null) return _balloon;
        var s = new MeshScratch();
        AppendEnvelope(s, Vector3.Zero, 1f);
        return _balloon = s.Build();
    }

    private static void AppendEnvelope(MeshScratch s, Vector3 knot, float size)
    {
        // height and radius up from the knot
        ReadOnlySpan<(float Y, float R)> shape = [(0.12f, 0.07f), (0.30f, 0.28f), (0.62f, 0.66f), (1.00f, 0.95f), (1.28f, 1.04f),
            (1.62f, 1.07f), (1.95f, 0.98f), (2.24f, 0.78f), (2.46f, 0.50f), (2.58f, 0.22f), (2.62f, 0.04f)];
        for (int i = 0; i + 1 < shape.Length; i++)
            s.Tube(knot + Vector3.Up * shape[i].Y * size, knot + Vector3.Up * shape[i + 1].Y * size, shape[i].R * size, shape[i + 1].R * size,
                i == 4 ? Band : Skin, 16);
        s.Tube(knot + Vector3.Up * -0.02f * size, knot + Vector3.Up * 0.12f * size, 0.04f * size, 0.08f * size, Dark, 8);   // the neck
    }

    /// <summary>The bar the two hands hold, and a line from each end of it to the knot.</summary>
    private static ArrayMesh LineMesh()
    {
        if (_line != null) return _line;
        var s = new MeshScratch();
        const float half = 0.34f;
        s.Tube(new Vector3(-half, HandsAt, 0.02f), new Vector3(half, HandsAt, 0.02f), 0.019f, Wood, 8);
        foreach (float x in new[] { -half, half })
            s.Tube(new Vector3(x, HandsAt, 0.02f), new Vector3(0, KnotAt, 0), 0.012f, Cord, 5);
        return _line = s.Build();
    }

    /// <summary>
    /// Folded in the hand: the envelope packed flat, the size of a car key's fob and pinched as one (the grip --gripcheck passes),
    /// its little gas cartridge ahead of the fingers.
    /// </summary>
    public static void AppendHeld(MeshScratch s)
    {
        var fob = new Vector3(Airports.Rental.CarKeyMesh.Long, Airports.Rental.CarKeyMesh.High, Airports.Rental.CarKeyMesh.Thick);
        s.Box(Vector3.Zero, fob, Skin);
        s.Box(new Vector3(0.014f, 0, -fob.Z / 2 - 0.0006f), new Vector3(0.012f, fob.Y, 0.0012f), Band);
        // away from the wrist is +x here (built, the mesh is turned half round): a turn of line, then the cartridge
        s.Box(new Vector3(fob.X / 2 + 0.006f, 0, 0), new Vector3(0.012f, 0.004f, 0.004f), Cord);
        s.Tube(new Vector3(fob.X / 2 + 0.012f, 0, 0), new Vector3(fob.X / 2 + 0.062f, 0, 0), 0.011f, new Color(0.62f, 0.65f, 0.68f), 8);
    }

    [Showcase("Items", "Sky balloon, filled")]
    private static Node3D Showcase()
    {
        var node = new Node3D();
        var envelope = Part(BalloonMesh());
        envelope.Position = new Vector3(0, KnotAt, 0);
        node.AddChild(envelope);
        node.AddChild(Part(LineMesh()));
        return node;
    }
}
