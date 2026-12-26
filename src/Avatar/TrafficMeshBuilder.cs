using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// Train carriages for the traffic, from the same tubes and boxes as everything else (its cars are <see cref="TrafficCar"/>, #2746)
/// (<see cref="MeshScratch"/>). Each carriage is two meshes: the body, lit like the world, and
/// its lamps, drawn unshaded so headlights and tail lights still shine when night has darkened
/// everything around them.
/// </summary>
public static class TrafficMeshBuilder
{
    private static readonly Color Glass = new(0.22f, 0.28f, 0.34f);
    private static readonly Color Tyre = new(0.08f, 0.08f, 0.09f);
    private static readonly Color Head = new(1f, 0.96f, 0.8f);
    private static readonly Color Tail = new(0.95f, 0.1f, 0.08f);

    // Built once per look and shared by every carriage that wears it: a new pair of meshes per spawn was garbage (#221).
    // Nothing draws on or changes a traffic mesh after it is built.
    private static readonly Dictionary<(Color, Color, float, bool, bool, bool), (ArrayMesh, ArrayMesh)> Carriages = new();

    /// <summary>A railcar or carriage: length along +Z, the cab ends shaped when it leads. Shared: do not change it.</summary>
    public static (ArrayMesh Body, ArrayMesh Lamps) Carriage(Color paint, Color band, float length,
        bool narrow, bool cabFront, bool cabBack)
    {
        var key = (paint, band, length, narrow, cabFront, cabBack);
        if (!Carriages.TryGetValue(key, out var built)) Carriages[key] = built = BuildCarriage(paint, band, length, narrow, cabFront, cabBack);
        return built;
    }

    private static (ArrayMesh Body, ArrayMesh Lamps) BuildCarriage(Color paint, Color band, float length,
        bool narrow, bool cabFront, bool cabBack)
    {
        var s = new MeshScratch();
        float wid = narrow ? 2.65f : 2.95f, roof = narrow ? 3.5f : 4.0f, floor = 1.05f;
        s.Box(new Vector3(0, (floor + roof) * 0.5f, 0), new Vector3(wid, roof - floor, length - 0.6f), paint);
        s.Box(new Vector3(0, floor + 1.05f, 0), new Vector3(wid + 0.02f, 0.75f, length - 2.2f), Glass);   // window band
        s.Box(new Vector3(0, floor + 0.35f, 0), new Vector3(wid + 0.03f, 0.18f, length - 0.8f), band);
        s.Box(new Vector3(0, roof + 0.1f, 0), new Vector3(wid - 0.5f, 0.2f, length - 1.5f), new Color(0.35f, 0.35f, 0.37f));
        // bogies
        foreach (float z in new[] { -length * 0.33f, length * 0.33f })
            s.Box(new Vector3(0, 0.5f, z), new Vector3(wid - 0.5f, 0.6f, 2.6f), Tyre);

        var l = new MeshScratch();
        if (cabFront)
        {
            s.Box(new Vector3(0, floor + 1.4f, length * 0.5f - 0.28f), new Vector3(wid - 0.3f, 0.9f, 0.1f), Glass);
            foreach (float x in new[] { -0.9f, 0f, 0.9f })
                l.Box(new Vector3(x, x == 0 ? roof - 0.35f : floor + 0.25f, length * 0.5f - 0.28f), new Vector3(0.28f, 0.2f, 0.06f), Head);
        }
        if (cabBack)
            foreach (float x in new[] { -0.9f, 0.9f })
                l.Box(new Vector3(x, floor + 0.25f, -length * 0.5f + 0.28f), new Vector3(0.24f, 0.18f, 0.06f), Tail);
        return (s.Build(), l.Build());
    }

    /// <summary>The AI traffic's train carriages, as World/Traffic builds them, in the model viewer (--models).</summary>
    [Core.Showcase("Traffic")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseTraffic()
    {
        static Node3D WithLamps((ArrayMesh Body, ArrayMesh Lamps) m)
        {
            var node = ModelViewer.Shaded(m.Body);
            node.AddChild(new MeshInstance3D { Mesh = m.Lamps, MaterialOverride = LampMaterial() });
            return node;
        }
        var white = new Color(0.9f, 0.9f, 0.9f);
        var red = new Color(0.78f, 0.1f, 0.1f);
        yield return ("SBB carriage", () => WithLamps(Carriage(white, red, 24f, false, false, false)));
        yield return ("SBB end car, rear cab", () => WithLamps(Carriage(white, red, 24f, false, false, true)));
        yield return ("Narrow-gauge carriage", () => WithLamps(Carriage(new Color(0.72f, 0.12f, 0.12f), new Color(0.95f, 0.95f, 0.95f), 17f, true, false, false)));
    }

    /// <summary>Unshaded, vertex-coloured: lamps stay bright whatever the light.</summary>
    public static StandardMaterial3D LampMaterial() => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        VertexColorUseAsAlbedo = true,
    };
}
