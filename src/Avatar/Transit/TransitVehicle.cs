using Godot;
using UnitSport.Core;

namespace UnitSport.Avatar.Transit;

/// <summary>The timetabled vehicles' models (#2071, #2064, #2070): Geneva's buses, trolleybus and trams.</summary>
public enum TransitVehicleKind : byte
{
    /// <summary>A 12 m city bus (TPG's, the walkable <c>BusMeshBuilder</c> city bus in TPG's livery).</summary>
    Bus12,
    /// <summary>An 18 m articulated bus.</summary>
    Bus18,
    /// <summary>An 18 m articulated trolleybus (TPG's lines 2, 3, 6, 7, 10, 19), its two poles up to the wires.</summary>
    Trolleybus18,
    /// <summary>Geneva's Stadler Tango (Be 6/8, 44 m, three sections on bogies).</summary>
    TramTango,
    /// <summary>Geneva's Bombardier Cityrunner / Flexity Outlook (Be 6/8, 42 m, five sections, low floor).</summary>
    TramFlexity,
}

/// <summary>
/// A transit vehicle's layout (#2071): its sections' lengths head first, the gangway between two, its body's width and height,
/// the doors each section has on the right (the boarding side). The traffic's collision boxes (a box of the section's length,
/// <see cref="Width"/> and <see cref="Height"/>) and section placement (each unit on the path at its offset, as the trams) read it.
/// <paramref name="DoorsAt"/>: per section, each door's middle in metres forward of the section's middle (towards -Z, the head),
/// all on the right; boarding (#2105) walks riders to them.
/// </summary>
public sealed record TransitVehicleSpec(TransitVehicleKind Kind, float[] SectionLengths, float Gangway, float Width, float Height, int[] DoorsPerSection,
    float[][]? DoorsAt = null)
{
    public float Length => SectionLengths.Sum() + Gangway * (SectionLengths.Length - 1);
    public bool IsTram => Kind is TransitVehicleKind.TramTango or TransitVehicleKind.TramFlexity;
}

/// <summary>
/// One timetabled vehicle as drawn (#2071): its <see cref="Sections"/> (the traffic places and turns each, head first, -Z forward,
/// each origin on the ground under its section's middle, as today's tram sections), built once per kind from shared meshes. What
/// later work plugs into, all nodes, nothing rebuilt per frame (<c>general/no-mesh-rebuild-per-frame</c>):
/// <list type="bullet">
/// <item><see cref="SetDoors"/>: the door leaves, moved by their transforms over <see cref="DoorTime"/>.</item>
/// <item><see cref="SetDestination"/>: the destination signs front, side and rear (<see cref="Label3D"/>s, set only on change).</item>
/// <item><see cref="SetPoles"/>: a trolleybus's two poles, turned up to the wires (<c>RoadCatenary.TrolleyWire</c>).</item>
/// <item><see cref="Display"/>: the next-stops display inside (#2071's <see cref="World.Stops.NextStopsDisplay"/>), for riders.</item>
/// </list>
/// Level of detail: each section holds a near model (body, glass, doors, signs, the interior near only) within
/// <see cref="NearRange"/> and a far one (a blocky box, as cheap as today's traffic meshes) past it, switched by visibility range.
/// The builders (<see cref="TransitBuses"/>, <see cref="TransitTrams"/>) fill it through the <c>Add*</c> calls.
/// </summary>
public partial class TransitVehicle : Node3D
{
    /// <summary>The detailed model within this (m), the far box past it; the interior within <see cref="InteriorRange"/>.</summary>
    public const float NearRange = 150f, InteriorRange = 40f;

    /// <summary>Where this vehicle's detailed model ends: <see cref="NearRange"/>, or sooner for a finer one (#2967). Set before the models are added.</summary>
    public float NearEnd { get; set; } = NearRange;

    /// <summary>A door opens or shuts in this long (s).</summary>
    public const float DoorTime = 1.2f;

    public TransitVehicleSpec Spec { get; }

    /// <summary>The sections, head first.</summary>
    public Node3D[] Sections { get; }

    /// <summary>The next-stops display inside, when the model has one.</summary>
    public World.Stops.NextStopsDisplay? Display { get; private set; }

    private readonly List<(Node3D Leaf, Transform3D Shut, Transform3D Open)> _doors = new();
    private readonly List<Label3D> _signs = new();
    private readonly List<(Node3D Pivot, Vector3 Base)> _poles = new();
    private float _doorTarget, _doorAt;
    /// <summary>Each section's near model as built (#2105 B2: tilted to the kerb while it kneels).</summary>
    private readonly List<(Node3D Node, Transform3D Built)> _nears = new();
    private float _kneelTarget, _kneelAt;
    private Label3D? _stopLamp;
    private string _destination = "";

    public TransitVehicle(TransitVehicleSpec spec)
    {
        Spec = spec;
        Name = spec.Kind.ToString();
        Sections = new Node3D[spec.SectionLengths.Length];
        for (int i = 0; i < Sections.Length; i++)
        {
            Sections[i] = new Node3D { Name = $"Section{i}" };
            AddChild(Sections[i]);
        }
        SetProcess(false);
    }

    public TransitVehicle() : this(TransitVehicleModels.Spec(TransitVehicleKind.Bus12)) { }

    // ---- what the builders add ------------------------------------------------------------------

    /// <summary>A section's near model: shown within <see cref="NearRange"/>.</summary>
    public void AddNear(int section, Node3D node)
    {
        if (node is GeometryInstance3D g) g.VisibilityRangeEnd = NearEnd;
        foreach (var child in node.FindChildren("*", "GeometryInstance3D", true, false)) ((GeometryInstance3D)child).VisibilityRangeEnd = NearEnd;
        Sections[section].AddChild(node);
        Styles.ZoomRanges.TrackTree(node);
        _nears.Add((node, node.Transform));
    }

    /// <summary>A section's far model: shown past <see cref="NearRange"/>.</summary>
    public void AddFar(int section, GeometryInstance3D node)
    {
        node.VisibilityRangeBegin = NearEnd;
        Sections[section].AddChild(Styles.ZoomRanges.Track(node));
    }

    /// <summary>A section's interior (seats, poles, handrails): shown within <see cref="InteriorRange"/>.</summary>
    public void AddInterior(int section, Node3D node)
    {
        if (node is GeometryInstance3D g) g.VisibilityRangeEnd = InteriorRange;
        foreach (var child in node.FindChildren("*", "GeometryInstance3D", true, false)) ((GeometryInstance3D)child).VisibilityRangeEnd = InteriorRange;
        Sections[section].AddChild(node);
        Styles.ZoomRanges.TrackTree(node);
    }

    /// <summary>A door leaf (a child of a section's near model), at its shut transform; <paramref name="open"/> where it stands open.</summary>
    public void AddDoor(Node3D leaf, Transform3D open)
    {
        _doors.Add((leaf, leaf.Transform, open));
    }

    /// <summary>A destination sign surface (front, side or rear), already placed in its section.</summary>
    public void AddSign(Label3D sign)
    {
        sign.VisibilityRangeEnd = NearRange;
        Styles.ZoomRanges.Track(sign);
        _signs.Add(sign);
    }

    /// <summary>A trolley pole: its pivot node on the roof (turning about its local X, the pole along its -Z at rest), its base in the vehicle's section frame.</summary>
    public void AddPole(Node3D pivot, Vector3 @base) => _poles.Add((pivot, @base));

    /// <summary>The next-stops display, already placed inside the head section.</summary>
    public void AddDisplay(World.Stops.NextStopsDisplay display, int section)
    {
        Display = display;
        Sections[section].AddChild(display);
    }

    // ---- what the runtime drives ----------------------------------------------------------------

    /// <summary>Opens or shuts every door (over <see cref="DoorTime"/>); processing runs only while they move.</summary>
    public void SetDoors(bool open)
    {
        _doorTarget = open ? 1f : 0f;
        SetProcess(_doorAt != _doorTarget);
    }

    /// <summary>Every door at once open or shut, no motion (the model viewer, a vehicle spawned at a stop).</summary>
    public void SnapDoors(bool open)
    {
        _doorTarget = _doorAt = open ? 1f : 0f;
        foreach (var (leaf, shut, opened) in _doors) leaf.Transform = open ? opened : shut;
        SetProcess(false);
    }

    public override void _Process(double delta)
    {
        if (_doorAt != _doorTarget)
        {
            _doorAt = Mathf.MoveToward(_doorAt, _doorTarget, (float)delta / DoorTime);
            float t = Mathf.SmoothStep(0f, 1f, _doorAt);
            foreach (var (leaf, shut, open) in _doors) leaf.Transform = shut.InterpolateWith(open, t);
        }
        if (_kneelAt != _kneelTarget)
        {
            _kneelAt = Mathf.MoveToward(_kneelAt, _kneelTarget, (float)delta / KneelTime);
            PoseKneel(Mathf.SmoothStep(0f, 1f, _kneelAt));
        }
        if (_doorAt == _doorTarget && _kneelAt == _kneelTarget) SetProcess(false);
    }

    /// <summary>A kneeling city bus lowers its door side this much (m) over <see cref="KneelTime"/> s (#2105 B2).</summary>
    public const float KneelDrop = 0.07f, KneelTime = 1.5f;

    /// <summary>
    /// Kneels to the kerb at a stop or rises again (#2105 B2): each section's near model rolled toward its right (the doors' side)
    /// and lowered by up to <see cref="KneelDrop"/> there, by its transform only. Trams do not kneel.
    /// </summary>
    public void SetKneel(bool down)
    {
        if (Spec.IsTram) return;
        _kneelTarget = down ? 1f : 0f;
        if (_kneelAt != _kneelTarget) SetProcess(true);
    }

    private void PoseKneel(float k)
    {
        // about -Z (forward): its right side (+X) goes down, the left stays where it was with the drop
        float roll = Mathf.Atan2(KneelDrop, Spec.Width) * k;
        foreach (var (node, built) in _nears)
            node.Transform = new Transform3D(new Basis(Vector3.Forward, roll), new Vector3(0f, -KneelDrop * 0.5f * k, 0f)) * built;
    }

    /// <summary>
    /// The "stop requested" sign over the windscreen, lit or dark (#2105 B2): a red label inside the head section, made on first use.
    /// </summary>
    public void SetStopLamp(bool lit)
    {
        if (_stopLamp == null)
        {
            if (!lit) return;
            float roof = Spec.Height - 0.17f;
            _stopLamp = new Label3D
            {
                Name = "StopLamp", Text = "STOP", PixelSize = 0.004f, FontSize = 40, OutlineSize = 0, Shaded = false, DoubleSided = true,
                Modulate = new Color(1f, 0.12f, 0.08f), VisibilityRangeEnd = InteriorRange,
                Position = new Vector3(0f, roof - 0.12f, -Spec.SectionLengths[0] * 0.5f + 1.1f),
            };
            Sections[0].AddChild(_stopLamp);
        }
        _stopLamp.Visible = lit;
    }

    /// <summary>
    /// The destination on every sign: the line's number and where it goes (<c>#RRGGBB</c> colours, GTFS's); a no-op when unchanged.
    /// </summary>
    public void SetDestination(string line, string lineColour, string textColour, string destination)
    {
        string text = line.Length > 0 ? $"{line}  {destination}" : destination;
        if (text == _destination) return;
        _destination = text;
        foreach (var sign in _signs) sign.Text = text;
    }

    /// <summary>
    /// A trolleybus's poles (no-op on others): up, each turned so its tip meets its wire <paramref name="wireLateral"/> m either side of
    /// the pair's centre over the vehicle's axis (the bus may run off the wires' centre by that much) at the trolley wire's height;
    /// down, lowered onto the roof hooks.
    /// </summary>
    public void SetPoles(bool up, float wireLateral = 0f)
    {
        float height = Terrain.Format.RoadCatenary.TrolleyWire;
        for (int i = 0; i < _poles.Count; i++)
        {
            var (pivot, @base) = _poles[i];
            if (!up) { pivot.Rotation = Vector3.Zero; continue; }
            float side = i % 2 == 0 ? -Terrain.Format.RoadCatenary.TrolleyGap * 0.5f : Terrain.Format.RoadCatenary.TrolleyGap * 0.5f;
            // the pole runs back from its base: lift it until its tip is at the wire, swing it across to its wire
            float rise = height - @base.Y, across = wireLateral + side - @base.X;
            float length = TransitPoles.Length;
            float pitch = Mathf.Asin(Mathf.Clamp(rise / length, -1f, 1f));
            float yaw = Mathf.Asin(Mathf.Clamp(across / Mathf.Max(0.01f, length * Mathf.Cos(pitch)), -1f, 1f));
            pivot.Rotation = new Vector3(pitch, -yaw, 0f);
        }
    }
}

/// <summary>A trolleybus pole's length (m): Swiss trolleybuses carry about 6 m poles.</summary>
public static class TransitPoles
{
    public const float Length = 6.0f;
}

/// <summary>
/// The factory the traffic calls (#2071): a kind's layout (<see cref="Spec"/>) and its model (<see cref="Create"/>), built by
/// <see cref="TransitBuses"/> and <see cref="TransitTrams"/>; the model viewer shows every kind.
/// </summary>
public static class TransitVehicleModels
{
    public static TransitVehicleSpec Spec(TransitVehicleKind kind) =>
        kind is TransitVehicleKind.TramTango or TransitVehicleKind.TramFlexity ? TransitTrams.Spec(kind) : TransitBuses.Spec(kind);

    /// <summary>A vehicle of <paramref name="kind"/>, its sections laid out head first along -Z (the traffic moves them after).</summary>
    public static TransitVehicle Create(TransitVehicleKind kind, int livery = 0)
    {
        var v = kind is TransitVehicleKind.TramTango or TransitVehicleKind.TramFlexity ? TransitTrams.Create(kind, livery) : TransitBuses.Create(kind, livery);
        // laid out as the traffic first places them: head first, -Z forward
        float z = 0f;
        for (int i = 0; i < v.Sections.Length; i++)
        {
            float l = v.Spec.SectionLengths[i];
            v.Sections[i].Position = new Vector3(0f, 0f, z + l * 0.5f);
            z += l + v.Spec.Gangway;
        }
        return v;
    }

    [Showcase("Vehicles", "Transit")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var kind in Enum.GetValues<TransitVehicleKind>())
        {
            yield return (kind.ToString(), () => Showcased(kind, open: false));
            yield return ($"{kind}, doors open, poles up", () => Showcased(kind, open: true));
        }

        static Node3D Showcased(TransitVehicleKind kind, bool open)
        {
            var v = Create(kind);
            v.SetDestination("8", "#84471C", "#FFFFFF", "Veyrier-Douane");
            if (open)
            {
                v.SetPoles(true);
                // shown open at once: the viewer takes its picture before a door would have moved
                v.SnapDoors(true);
            }
            return v;
        }
    }
}
