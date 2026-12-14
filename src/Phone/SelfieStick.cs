using Godot;
using UnitSport.Avatar;

namespace UnitSport.Phone;

/// <summary>
/// A telescoping selfie stick (#2178), for a suit whose big head does not fit an arm's length: a dark grip, four nested metal
/// tubes that slide out of it, and a clamp in the suit's accent colour that holds the open phone by its lower edge. Every part is built
/// once (a mesh each, shared by every stick); the segments slide by their node transforms, so nothing is rebuilt as it extends.
/// <para>
/// The node's frame: the origin at the grip's bottom, +Y along the stick. <see cref="TipLength"/> is how far the clamp's joint stands from
/// the origin (<see cref="GripLength"/> retracted, <see cref="MaxLength"/> out); <see cref="ClampFrame"/> turns the clamp to the phone it holds.
/// </para>
/// </summary>
public partial class SelfieStick : Node3D
{
    /// <summary>The grip, and how far from its bottom the hand holds it.</summary>
    public const float GripLength = 0.16f, HoldAt = 0.075f;
    /// <summary>Four tubes of 17 cm that slide out of the grip, each 15.5 cm further than the one before it at most.</summary>
    public const int Segments = 4;
    private const float SegmentLength = 0.17f;
    /// <summary>The longest it goes: the grip and what the four tubes add.</summary>
    public const float MaxLength = GripLength + Segments * 0.155f;

    private static readonly Color Rubber = new(0.10f, 0.10f, 0.12f), Metal = new(0.78f, 0.80f, 0.84f), MetalDark = new(0.62f, 0.64f, 0.70f),
        Joint = new(0.16f, 0.16f, 0.19f);
    private static readonly float[] Radii = [0.0125f, 0.0110f, 0.0095f, 0.0080f];
    private static ArrayMesh? _grip;
    private static readonly ArrayMesh?[] _segment = new ArrayMesh?[Segments];
    private static readonly Dictionary<Color, ArrayMesh> _clamps = new();

    private readonly Node3D[] _segments = new Node3D[Segments];
    private Node3D _clampNode = null!;
    private MeshInstance3D _clamp = null!;
    private Color _accent = new(0.95f, 0.55f, 0.15f);
    private float _tip = -1f;

    /// <summary>The clamp's colour (the suit's accent).</summary>
    public Color Accent
    {
        get => _accent;
        set
        {
            if (value == _accent && _clamp != null) return;
            _accent = value;
            if (_clamp != null) _clamp.Mesh = ClampMesh(value);
        }
    }

    public override void _Ready()
    {
        Name = "SelfieStick";
        var material = HumanMeshBuilder.Material();
        AddChild(new MeshInstance3D { Name = "Grip", Mesh = _grip ??= GripMesh(), MaterialOverride = material });
        for (int i = 0; i < Segments; i++)
        {
            _segments[i] = new Node3D { Name = $"Tube{i + 1}" };
            _segments[i].AddChild(new MeshInstance3D { Mesh = _segment[i] ??= SegmentMesh(i), MaterialOverride = material });
            AddChild(_segments[i]);
        }
        _clampNode = new Node3D { Name = "Clamp" };
        // the meshes are built facing -Z (MeshScratch's half turn), so the clamp's own is turned back
        _clamp = new MeshInstance3D { Mesh = ClampMesh(_accent), MaterialOverride = material, Rotation = new Vector3(0f, Mathf.Pi, 0f) };
        _clampNode.AddChild(_clamp);
        AddChild(_clampNode);
        _clampNode.Basis = Transform.Basis.Inverse() * (_clampFrame ?? Transform.Basis * ClampOnAxis);
        float want = _tip < 0f ? GripLength : _tip;
        _tip = -1f;
        TipLength = want;
    }

    /// <summary>
    /// How far the clamp's joint is from the grip's bottom: <see cref="GripLength"/> retracted, <see cref="MaxLength"/> out. The tubes slide
    /// out of the grip one after another's share each; the clamp follows the last.
    /// </summary>
    public float TipLength
    {
        get => _tip;
        set
        {
            float tip = Mathf.Clamp(value, GripLength, MaxLength);
            if (Mathf.IsEqualApprox(tip, _tip)) return;
            _tip = tip;
            if (_segments[0] == null) return;
            float each = (tip - GripLength) / Segments;
            for (int i = 0; i < Segments; i++)
                _segments[i].Position = new Vector3(0f, GripLength - SegmentLength + (i + 1) * each, 0f);
            _clampNode.Position = new Vector3(0f, tip, 0f);
        }
    }

    /// <summary>0..1 of <see cref="TipLength"/>'s range.</summary>
    public float Extension
    {
        get => (TipLength - GripLength) / (MaxLength - GripLength);
        set => TipLength = Mathf.Lerp(GripLength, MaxLength, Mathf.Clamp(value, 0f, 1f));
    }

    /// <summary>
    /// The clamp turned to <paramref name="phone"/>'s frame (a transform in this node's parent's space), its joint staying on the stick's tip.
    /// The clamp's own frame is the phone's: x across, y up the phone, z out of its screen.
    /// </summary>
    public void ClampTo(Basis phone)
    {
        _clampFrame = phone;
        if (_clampNode != null) _clampNode.Basis = Transform.Basis.Inverse() * phone;
    }

    private Basis? _clampFrame;

    /// <summary>The clamp as it stands on a bare stick: the phone's z along the stick, its up the way the stick's z points back.</summary>
    public static readonly Basis ClampOnAxis = new(Vector3.Right, Vector3.Forward, Vector3.Up);

    // ------------------------------------------------------------------ meshes

    private static ArrayMesh GripMesh()
    {
        Core.ShowcaseTrace.Mark();
        var s = new MeshScratch();
        s.Tube(new Vector3(0f, 0f, 0f), new Vector3(0f, GripLength, 0f), 0.0165f, 0.0150f, Rubber, 8);
        // a soft ring at each end, and a lanyard loop's eye at the bottom
        s.Tube(new Vector3(0f, 0.012f, 0f), new Vector3(0f, 0.026f, 0f), 0.0185f, Metal, 8);
        s.Tube(new Vector3(0f, GripLength - 0.020f, 0f), new Vector3(0f, GripLength, 0f), 0.0170f, MetalDark, 8);
        return s.Build();
    }

    private static ArrayMesh SegmentMesh(int i)
    {
        var s = new MeshScratch();
        s.Tube(Vector3.Zero, new Vector3(0f, SegmentLength, 0f), Radii[i], i % 2 == 0 ? Metal : MetalDark, 8);
        // the lock ring at the tube's top
        s.Tube(new Vector3(0f, SegmentLength - 0.012f, 0f), new Vector3(0f, SegmentLength, 0f), Radii[i] + 0.0022f, Joint, 8);
        return s.Build();
    }

    /// <summary>
    /// The clamp in the phone's frame (origin on the lower edge's middle, x across, y up, z out of the screen toward the stick): a plate
    /// behind the phone's lower part, a cradle under the edge and a lip over the front of it, in <paramref name="accent"/>, on a dark ball joint.
    /// </summary>
    private static ArrayMesh ClampMesh(Color accent)
    {
        if (_clamps.TryGetValue(accent, out var made)) return made;
        var s = new MeshScratch();
        // built in the half-turned frame the node undoes: (x, y, z) -> (-x, y, -z)
        Vector3 F(float x, float y, float z) => new(-x, y, -z);
        var basis = Basis.Identity;
        // the origin of this frame is the joint at the stick's tip: the phone's edge is 2.4 cm beyond it, on -z
        const float edge = -0.024f;
        s.RoundedBox(F(0f, 0.016f, edge + 0.0098f), new Vector3(0.075f, 0.040f, 0.0075f), accent, basis, 2, 4);   // the plate behind the phone
        s.RoundedBox(F(0f, -0.0045f, edge), new Vector3(0.075f, 0.009f, 0.021f), accent, basis, 2, 4);          // the cradle under its edge
        s.RoundedBox(F(0f, 0.0005f, edge - 0.0088f), new Vector3(0.075f, 0.015f, 0.0055f), accent, basis, 2, 4);   // the lip over its front
        s.Tube(F(0f, 0f, 0f), F(0f, 0.016f, edge + 0.0098f), 0.0075f, Joint, 8);   // the neck from the ball to the plate
        s.RoundedBox(F(0f, 0f, 0f), new Vector3(0.020f, 0.020f, 0.020f), Joint, basis, 3, 6);   // the ball joint
        return _clamps[accent] = s.Build();
    }

    // ------------------------------------------------------------------ the model viewer

    [Core.Showcase("Items", "Selfie stick")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var (name, e) in new[] { ("retracted", 0f), ("half out", 0.5f), ("extended", 1f) })
            yield return (name, () => new SelfieStick { Extension = e, Rotation = Vector3.Zero });
        yield return ("extended with a phone", () =>
        {
            var stick = new SelfieStick { Extension = 1f };
            stick.AddChild(new PhoneModel { Fold = 1f });
            // the open phone's lower middle on the clamp's edge: its z is the stick's axis, its up the stick's -z
            var phone = stick.GetChild<PhoneModel>(stick.GetChildCount() - 1);
            var frame = new Basis(Vector3.Right, Vector3.Forward, Vector3.Up);
            phone.Transform = new Transform3D(frame, new Vector3(0f, MaxLength - 0.024f, 0f) + frame * new Vector3(0.042f, 0.061f, 0f));
            stick.ClampTo(frame);
            return stick;
        });
    }
}
