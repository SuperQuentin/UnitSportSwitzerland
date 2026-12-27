using Godot;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Avatar.Transit;

/// <summary>
/// The timetabled buses (#2071): the 12 m city bus and the 18 m articulated bus are the walkable buses of
/// <see cref="BusMeshBuilder"/> (the catalog's Citaro and Citaro G, their doors, saloon, seats, poles and driver's place), in TPG's
/// colours for livery 0 (<see cref="HeavyLook.InTpg"/>) and their catalog operator's otherwise; the trolleybus is the articulated
/// bus with its traction kit on the roof and two trolley poles (<see cref="TransitBusPoles"/>). Every mesh is built once per kind,
/// section and livery and shared by every vehicle (<c>general/no-mesh-rebuild-per-frame</c>); a vehicle is only nodes over them.
/// </summary>
public static class TransitBuses
{
    /// <summary>The liveries: 0 TPG, 1 the catalog operator's (VBZ for the 12 m, Bernmobil for the 18 m).</summary>
    public const int Liveries = 2;

    private static HeavySpec? _city, _articulated;
    private static HeavySpec City => _city ??= HeavyCatalog.All.First(s => s.Class == HeavyClass.CityBus);
    private static HeavySpec Articulated => _articulated ??= HeavyCatalog.All.First(s => s.Class == HeavyClass.ArticulatedBus);

    private static HeavySpec Source(TransitVehicleKind kind) => kind == TransitVehicleKind.Bus12 ? City : Articulated;

    private static readonly Dictionary<TransitVehicleKind, TransitVehicleSpec> _specs = new();
    private static readonly Dictionary<(bool Articulated, int Livery), HeavySpec> _liveried = new();
    private static readonly Dictionary<(bool Articulated, int Livery, int Section, CarDetail? Real), (HeavyParts Parts, float Cg)> _parts = new();
    private static readonly Dictionary<(TransitVehicleKind, int Livery, int Section, CarDetail? Real), (ArrayMesh Extras, ArrayMesh Far)> _meshes = new();

    private static StandardMaterial3D? _lamps, _glow;
    /// <summary>Head and tail lamps: lit, as a bus in service runs with its lights on (one material for every bus).</summary>
    private static StandardMaterial3D Lamps => _lamps ??= TrafficMeshBuilder.LampMaterial();
    private static StandardMaterial3D Glow => _glow ??= new StandardMaterial3D
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, VertexColorUseAsAlbedo = true, AlbedoColor = new Color(0.8f, 0.8f, 0.78f),
    };
    private static Material? _glass;
    private static Material GlassMaterial => _glass ??= CarRig.GlassMaterial();

    /// <summary>What the applied style draws them with: null the Cartoon model, else how fine the realistic one is (#2967).</summary>
    private static CarDetail? Detail => CarMeshBuilder.RealBodies ? RealFineness.Near.Detail : null;
    /// <summary>The realistic lamps, lit, and panes: one set for every bus.</summary>
    private static CarRig.RealLook? _look;
    private static CarRig.RealLook Look
    {
        get
        {
            if (_look != null) return _look;
            _look = new CarRig.RealLook();
            _look.Lit(false, true, false);
            return _look;
        }
    }
    /// <summary>Past this the realistic bus is its shut model, metres: 70 seats and their poles are not drawn across a whole square.</summary>
    private const float RealNear = 60f;

    /// <summary>The LED signs' amber, the rig's.</summary>
    private static readonly Color Amber = new(1f, 0.62f, 0.1f);

    /// <summary>The layout, from the catalog bus it is built from: its sections end to end (the bellows are the rear's first 0.9 m).</summary>
    public static TransitVehicleSpec Spec(TransitVehicleKind kind)
    {
        if (_specs.TryGetValue(kind, out var known)) return known;
        var src = Source(kind);
        int n = src.Sections.Length;
        var lengths = new float[n];
        var doorsAt = new float[n][];
        var count = new int[n];
        for (int i = 0; i < n; i++)
        {
            var s = src.Sections[i];
            lengths[i] = s.Length;
            float offset = HeavyMesh.SectionFront(src.Sections, i);
            // as BusMeshBuilder places them: a door is in the section whose stations hold its middle
            doorsAt[i] = src.Look.Doors.Select(d => d.At - offset).Where(at => at > 0f && at < s.Length).Select(at => s.Length * 0.5f - at).ToArray();
            count[i] = doorsAt[i].Length;
        }
        // the sections meet: the front's end is the rear's front (its bellows), no gap between them
        return _specs[kind] = new TransitVehicleSpec(kind, lengths, 0f, src.Sections[0].Width, src.Sections[0].Height, count, doorsAt);
    }

    /// <summary>The catalog bus a timetabled bus is walked as (#2105 B1b): its seats, decks and buttons (a <c>Truck</c> of its kind).</summary>
    public static HeavySpec Walked(TransitVehicleKind kind) => Source(kind);

    /// <summary>
    /// Where the deck frame of section <paramref name="section"/> stands in that section's node (#2105 B1b): the walked bus's rig
    /// space (its origin under the section's centre of mass at half load, as <c>Truck</c> reads its decks and seats).
    /// </summary>
    public static Vector3 DeckOffset(TransitVehicleKind kind, int section)
    {
        var s = Source(kind).Sections[section];
        return new Vector3(0f, 0f, HeavyMesh.Cg(s, 0.5f) - s.Length * 0.5f);
    }

    public static TransitVehicle Create(TransitVehicleKind kind, int livery)
    {
        livery = Mathf.PosMod(livery, Liveries);
        var spec = Spec(kind);
        var v = new TransitVehicle(spec);
        var body = HumanMeshBuilder.VehicleMaterial();
        var real = CarMeshBuilder.RealBodies ? Look : null;
        Material glass = real?.Glass ?? GlassMaterial;
        if (real != null) v.NearEnd = RealNear;
        for (int i = 0; i < v.Sections.Length; i++)
        {
            var (parts, cg) = Parts(kind, livery, i);
            var (extras, far) = Meshes(kind, livery, i);
            float half = spec.SectionLengths[i] * 0.5f;
            // the parts are in the rig's space (origin under the centre of mass): moved to the section's middle
            var near = new Node3D { Name = "Near", Position = new Vector3(0f, 0f, cg - half) };
            var shell = new MeshInstance3D { Name = "Shell", Mesh = parts.Body };
            MeshScratch.Paint(shell, body, glass);
            near.AddChild(shell);
            near.AddChild(new MeshInstance3D { Name = "Extras", Mesh = extras, MaterialOverride = body });
            if (parts.Glow is { } glow && glow.GetSurfaceCount() > 0)
                near.AddChild(new MeshInstance3D { Name = "SaloonLights", Mesh = glow, MaterialOverride = Glow });
            if (parts.Head.GetSurfaceCount() > 0) near.AddChild(new MeshInstance3D { Name = "Headlamps", Mesh = parts.Head, MaterialOverride = real?.Head ?? (Material)Lamps });
            if (parts.Tail.GetSurfaceCount() > 0) near.AddChild(new MeshInstance3D { Name = "Taillamps", Mesh = parts.Tail, MaterialOverride = real?.Tail ?? (Material)Lamps });
            // the reversing lamps unlit: white glass, shaded with the body
            if (parts.Reverse.GetSurfaceCount() > 0) near.AddChild(new MeshInstance3D { Name = "Reversing", Mesh = parts.Reverse, MaterialOverride = real?.Reverse ?? (Material)body });
            foreach (var w in parts.Wheels)
                near.AddChild(new MeshInstance3D { Name = "Wheel", Mesh = w.Mesh, Position = w.Hub, MaterialOverride = body });
            if (parts.Cockpit is { } c)
            {
                near.AddChild(new MeshInstance3D { Name = "Instruments", Mesh = c.Instruments, MaterialOverride = Lamps });
                near.AddChild(new MeshInstance3D { Name = "SteeringWheel", Mesh = c.SteeringWheel.Mesh, Position = c.SteeringWheel.Pivot, MaterialOverride = body });
            }
            var leaves = new List<(Node3D, Transform3D)>();
            foreach (var leaf in parts.Doors)
            {
                // as HeavyRig opens them: each leaf turned about its hinge by its open yaw
                var pivot = new Node3D { Name = $"Door{leaf.Door}", Position = leaf.Hinge };
                var panel = new MeshInstance3D { Mesh = leaf.Mesh };
                MeshScratch.Paint(panel, body, glass);
                pivot.AddChild(panel);
                near.AddChild(pivot);
                leaves.Add((pivot, new Transform3D(new Basis(Vector3.Up, leaf.OpenYaw), leaf.Hinge)));
            }
            var signs = Signs(near, spec, parts, cg, i);
            v.AddNear(i, near);
            foreach (var (leaf, open) in leaves) v.AddDoor(leaf, open);
            foreach (var sign in signs) v.AddSign(sign);
            v.AddFar(i, new MeshInstance3D { Name = "Far", Mesh = far, MaterialOverride = body });

            if (kind == TransitVehicleKind.Trolleybus18 && i == 0) TransitBusPoles.Mount(v, v.Sections[0], half);
        }

        // the next-stops screen under the ceiling behind the driver, over the aisle, facing the saloon
        float roof = spec.Height - 0.17f;
        var display = new World.Stops.NextStopsDisplay { Position = new Vector3(0f, roof - 0.27f, -spec.SectionLengths[0] * 0.5f + DisplayAt) };
        v.AddDisplay(display, 0);
        return v;
    }

    /// <summary>The next-stops screen, metres behind the front: just behind the driver's partition, over the first rows.</summary>
    private const float DisplayAt = 2.35f;

    /// <summary>The section's parts, built once per bus, livery and section.</summary>
    private static (HeavyParts Parts, float Cg) Parts(TransitVehicleKind kind, int livery, int section)
    {
        bool articulated = kind != TransitVehicleKind.Bus12;
        if (_parts.TryGetValue((articulated, livery, section, Detail), out var known)) return known;
        var spec = Liveried(articulated, livery);
        return _parts[(articulated, livery, section, Detail)] = (BusMeshBuilder.Build(spec, section, 0f), HeavyMesh.Cg(spec.Sections[section], 0f));
    }

    private static HeavySpec Liveried(bool articulated, int livery)
    {
        if (_liveried.TryGetValue((articulated, livery), out var known)) return known;
        var src = articulated ? Articulated : City;
        return _liveried[(articulated, livery)] = livery == 0 ? src with { Look = src.Look.InTpg() } : src;
    }

    private static (ArrayMesh, ArrayMesh) Meshes(TransitVehicleKind kind, int livery, int section)
    {
        if (_meshes.TryGetValue((kind, livery, section, Detail), out var known)) return known;
        var spec = Spec(kind);
        var look = Liveried(kind != TransitVehicleKind.Bus12, livery).Look;
        var (_, cg) = Parts(kind, livery, section);
        return _meshes[(kind, livery, section, Detail)] = (TransitBusMeshes.Extras(kind, spec, look, section, cg), TransitBusMeshes.Far(kind, spec, look, section, Source(kind).Sections[section]));
    }

    /// <summary>
    /// The destination signs of a section, in the near node's (rig) space: the front display where the bus has it, a side sign
    /// on the right behind the front door, a rear sign; amber on the black plates of <see cref="TransitBusMeshes.Extras"/>.
    /// </summary>
    private static List<Label3D> Signs(Node3D near, TransitVehicleSpec spec, HeavyParts parts, float cg, int section)
    {
        var signs = new List<Label3D>();
        Label3D Sign(string name, Vector3 at, float yaw, float pixel, float width)
        {
            var l = new Label3D
            {
                Name = name, Position = at, Rotation = new Vector3(0f, yaw, 0f), PixelSize = pixel, FontSize = 48, OutlineSize = 0,
                Modulate = Amber, Width = width / pixel, AutowrapMode = TextServer.AutowrapMode.Off, Shaded = false, DoubleSided = false,
            };
            near.AddChild(l);
            signs.Add(l);
            return l;
        }
        float length = spec.SectionLengths[section];
        if (section == 0)
        {
            if (parts.Display is { } d) Sign("Front", d.At, Mathf.Pi, 0.0045f, d.Width);
            var (at, y, x) = TransitBusMeshes.SidePlate(spec);
            Sign("Side", new Vector3(x + 0.012f, y, -cg + at), Mathf.Pi * 0.5f, 0.0028f, TransitBusMeshes.SideWidth);
        }
        if (section == spec.SectionLengths.Length - 1)
            Sign("Rear", new Vector3(0f, TransitBusMeshes.RearY, length - cg + TransitBusMeshes.PlateDepth + 0.012f), 0f, 0.0035f, TransitBusMeshes.RearWidth);
        return signs;
    }

    /// <summary>The far models alone, as seen past <see cref="TransitVehicle.NearRange"/> (the viewer's camera is too close to switch them).</summary>
    [Showcase("Vehicles", "Transit far")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> ShowcaseFar()
    {
        foreach (var kind in new[] { TransitVehicleKind.Bus12, TransitVehicleKind.Bus18, TransitVehicleKind.Trolleybus18 })
            for (int livery = 0; livery < Liveries; livery++)
            {
                var k = kind;
                int l = livery;
                yield return ($"{kind} far, livery {livery}", () =>
                {
                    var v = TransitVehicleModels.Create(k, l);
                    foreach (var section in v.Sections)
                        foreach (var child in section.GetChildren())
                        {
                            if (child is GeometryInstance3D { Name: var name } far && name == "Far") { if (far is MeshInstance3D { Mesh: ArrayMesh shape }) GD.Print($"[trafficcars] {k} far section: {CarLevels.TrianglesOf(shape)} triangles"); far.VisibilityRangeBegin = 0f; Styles.ZoomRanges.Track(far); }
                            else if (child is Node3D n && !n.Name.ToString().StartsWith("PoleMount")) n.Visible = false;
                        }
                    if (v.Display != null) v.Display.Visible = false;
                    return v;
                });
            }
    }
}
