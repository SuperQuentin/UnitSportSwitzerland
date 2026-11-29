using Godot;

namespace UnitSport.Avatar;

/// <summary>
/// The traffic's town buses (#2064), in the traffic cars' blocky style (#1147, <see cref="TrafficMeshBuilder"/>,
/// <see cref="TrafficModeMeshBuilder"/>): a 12 m two-axle low-floor bus, 2.55 m wide, 3.0 m high with its roof gear to 3.2 m,
/// a few vertex-coloured boxes (the player's drivable bus is <see cref="BusMeshBuilder"/>, a heavy). Origin at the middle of its
/// bottom, authored +Z forward (built facing -Z, the node's forward, like the cars); its doors on its right (-X looking along +Z).
/// Built once per livery and shared (#221): nothing changes it.
/// </summary>
public static class TrafficBusMeshBuilder
{
    public const float Length = 12f, Width = 2.55f, Height = 3.2f;

    private static readonly Color Glass = new(0.22f, 0.28f, 0.34f);
    private static readonly Color Dark = new(0.08f, 0.08f, 0.09f);
    private static readonly Color Metal = new(0.42f, 0.43f, 0.45f);
    private static readonly Color Head = new(1f, 0.96f, 0.8f);
    private static readonly Color Tail = new(0.95f, 0.1f, 0.08f);
    private static readonly Color Board = new(1f, 0.75f, 0.2f);

    /// <summary>Generic town liveries: body, lower band, doors.</summary>
    public static readonly (string Name, Color Body, Color Band, Color Door)[] Liveries =
    {
        ("Red and white", new(0.93f, 0.93f, 0.92f), new(0.82f, 0.14f, 0.12f), new(0.82f, 0.14f, 0.12f)),
        ("Blue", new(0.16f, 0.36f, 0.7f), new(0.93f, 0.93f, 0.92f), new(0.93f, 0.93f, 0.92f)),
        ("Yellow", new(0.95f, 0.78f, 0.15f), new(0.2f, 0.2f, 0.22f), new(0.2f, 0.2f, 0.22f)),
        ("Green", new(0.2f, 0.55f, 0.32f), new(0.93f, 0.93f, 0.92f), new(0.93f, 0.93f, 0.92f)),
    };

    private static readonly Dictionary<int, (ArrayMesh, ArrayMesh)> Built = new();

    /// <summary>The bus in livery <paramref name="livery"/>: its body and its lamps (unshaded, the cars' lamp material). Shared.</summary>
    public static (ArrayMesh Body, ArrayMesh Lamps) Bus(int livery)
    {
        livery = (int)((uint)livery % (uint)Liveries.Length);
        if (!Built.TryGetValue(livery, out var built)) Built[livery] = built = BuildBus(livery);
        return built;
    }

    private static (ArrayMesh, ArrayMesh) BuildBus(int livery)
    {
        var (_, body, band, door) = Liveries[livery];
        const float wid = Width, half = Length * 0.5f, floor = 0.35f, roof = 3.0f, winLow = 1.1f, winHigh = 2.55f;
        var s = new MeshScratch();
        var l = new MeshScratch();
        // body, skirt, window band, lower band, roof
        s.Box(new Vector3(0f, (floor + roof) * 0.5f, 0f), new Vector3(wid, roof - floor, Length - 0.1f), body);
        s.Box(new Vector3(0f, 0.22f, 0f), new Vector3(wid - 0.2f, 0.3f, Length - 0.6f), Dark);
        s.Box(new Vector3(0f, (winLow + winHigh) * 0.5f, -0.3f), new Vector3(wid + 0.02f, winHigh - winLow, Length - 2.2f), Glass);
        s.Box(new Vector3(0f, 0.6f, 0f), new Vector3(wid + 0.02f, 0.3f, Length - 0.05f), band);
        s.Box(new Vector3(0f, roof + 0.05f, 0f), new Vector3(wid - 0.3f, 0.1f, Length - 0.5f), Metal);
        // the wheels: two axles, behind the front overhang and 6 m back
        foreach (float z in new[] { half - 2.7f, half - 8.7f })
            foreach (float side in new[] { -1f, 1f })
                s.Box(new Vector3(side * (wid * 0.5f - 0.15f), 0.5f, z), new Vector3(0.34f, 1.0f, 1.0f), Dark);
        // doors on its right (-X): one at the front, one in the middle, their windows; window pillars both sides
        float right = -(wid * 0.5f + 0.025f);
        foreach (float z in new[] { half - 1.1f, -0.4f })
        {
            s.Box(new Vector3(right, (floor + winHigh) * 0.5f + 0.05f, z), new Vector3(0.05f, winHigh - floor, 1.25f), door);
            s.Box(new Vector3(right - 0.035f, (winLow + winHigh) * 0.5f + 0.05f, z), new Vector3(0.03f, winHigh - winLow - 0.2f, 1.05f), Glass);
        }
        foreach (float side in new[] { -1f, 1f })
            for (float z = -half + 1.4f; z < half - 1.9f; z += 1.7f)
            {
                bool atDoor = side < 0f && (Mathf.Abs(z - (half - 1.1f)) < 0.9f || Mathf.Abs(z + 0.4f) < 0.9f);
                if (!atDoor)
                    s.Box(new Vector3(side * (wid * 0.5f + 0.02f), (winLow + winHigh) * 0.5f, z), new Vector3(0.04f, winHigh - winLow + 0.04f, 0.12f), body);
            }
        // the front: a tall windscreen, a destination board over it, the bumper; the back: a small window, the engine grille
        s.Box(new Vector3(0f, (0.95f + roof - 0.4f) * 0.5f, half - 0.02f), new Vector3(wid - 0.15f, roof - 0.4f - 0.95f, 0.06f), Glass);
        s.Box(new Vector3(0f, 0.45f, half - 0.02f), new Vector3(wid - 0.05f, 0.35f, 0.1f), Dark);
        l.Box(new Vector3(0f, roof - 0.2f, half + 0.01f), new Vector3(1.6f, 0.22f, 0.04f), Board);
        s.Box(new Vector3(0f, (winLow + winHigh) * 0.5f + 0.2f, -half + 0.02f), new Vector3(wid - 0.6f, 0.9f, 0.06f), Glass);
        s.Box(new Vector3(0f, 0.85f, -half + 0.02f), new Vector3(wid - 0.5f, 0.45f, 0.06f), Dark);
        foreach (float x in new[] { -0.95f, 0.95f })
        {
            l.Box(new Vector3(x, 0.8f, half + 0.01f), new Vector3(0.3f, 0.16f, 0.04f), Head);
            l.Box(new Vector3(x, 0.9f, -half - 0.01f), new Vector3(0.22f, 0.3f, 0.04f), Tail);
        }
        // roof gear: the air conditioning over the front half, a box over the engine at the back
        s.Box(new Vector3(0f, roof + 0.13f, half - 3.5f), new Vector3(1.6f, 0.2f, 2.6f), Metal);
        s.Box(new Vector3(0f, roof + 0.1f, -half + 1.2f), new Vector3(1.8f, 0.15f, 1.6f), Metal);
        return (s.Build(), l.Build());
    }

    /// <summary>The traffic's buses in the model viewer (--models): each livery.</summary>
    [Core.Showcase("Traffic")]
    private static IEnumerable<(string, Func<Node3D>)> ShowcaseBuses()
    {
        for (int i = 0; i < Liveries.Length; i++)
        {
            int livery = i;
            yield return ($"Bus, {Liveries[i].Name}", () =>
            {
                var (b, lamps) = Bus(livery);
                var node = ModelViewer.Shaded(b);
                node.AddChild(new MeshInstance3D { Mesh = lamps, MaterialOverride = TrafficMeshBuilder.LampMaterial() });
                return node;
            });
        }
    }
}
