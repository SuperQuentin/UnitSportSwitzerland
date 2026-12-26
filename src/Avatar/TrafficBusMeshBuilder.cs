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
    /// <summary>The destination boards' faces: a dark LED panel the signs' amber text stands on (<see cref="Signs"/>).</summary>
    private static readonly Color Board = new(0.04f, 0.04f, 0.05f);

    /// <summary>The signs' LED amber (TPG, TL, ZVV: amber or white dots on black; amber reads best in the Cartoon light).</summary>
    public static readonly Color Led = new(1f, 0.68f, 0.12f);

    /// <summary>Where the signs' panels are, in the node's space (facing -Z): the front board, the side board over the windows on its right, the rear one.</summary>
    private const float FrontBoardY = 2.8f, SideBoardY = 2.72f, SideBoardZ = -3.2f, RearBoardY = 2.72f;
    private const float FrontBoardW = 2.1f, SideBoardW = 2.4f, RearBoardW = 0.7f, BoardH = 0.3f;

    /// <summary>Generic town liveries: body, lower band, doors.</summary>
    public static readonly (string Name, Color Body, Color Band, Color Door)[] Liveries =
    {
        ("Red and white", new(0.93f, 0.93f, 0.92f), new(0.82f, 0.14f, 0.12f), new(0.82f, 0.14f, 0.12f)),
        ("Blue", new(0.16f, 0.36f, 0.7f), new(0.93f, 0.93f, 0.92f), new(0.93f, 0.93f, 0.92f)),
        ("Yellow", new(0.95f, 0.78f, 0.15f), new(0.2f, 0.2f, 0.22f), new(0.2f, 0.2f, 0.22f)),
        ("Green", new(0.2f, 0.55f, 0.32f), new(0.93f, 0.93f, 0.92f), new(0.93f, 0.93f, 0.92f)),
    };

    private static readonly Dictionary<(int, CarDetail?), (ArrayMesh, ArrayMesh)> Built = new();

    /// <summary>The bus in livery <paramref name="livery"/>: its body and its lamps (unshaded, the cars' lamp material). Shared.</summary>
    public static (ArrayMesh Body, ArrayMesh Lamps) Bus(int livery)
    {
        livery = (int)((uint)livery % (uint)Liveries.Length);
        CarDetail? real = CarMeshBuilder.RealBodies ? RealFineness.Far.Detail : null;
        if (!Built.TryGetValue((livery, real), out var built)) Built[(livery, real)] = built = real != null ? RealBuild(livery) : BuildBus(livery);
        return built;
    }

    /// <summary>What one hits: the Cartoon bus's bounds in every style, the same on every client; with or without its lamps and signs.</summary>
    public static Aabb Solid(bool lamps = true)
    {
        if (_solid is not { } s)
        {
            var (body, lit) = BuildBus(0);
            _solid = s = (body.GetAabb(), body.GetAabb().Merge(lit.GetAabb()));
        }
        return lamps ? s.All : s.Body;
    }
    private static (Aabb Body, Aabb All)? _solid;

    /// <summary>The realistic styles' (#2967): the city bus's skin, shut, at this bus's length, doors and axles.</summary>
    private static (ArrayMesh, ArrayMesh) RealBuild(int livery)
    {
        var (_, body, band, _) = Liveries[livery];
        const float half = Length * 0.5f;
        var (m, lamps) = RealBus.Closed(new BusShape
        {
            Length = Length, Width = Width, Height = 3.02f, Cg = half, Paint = body, Accent = body, Lower = band,
            Doors = new[] { (0, 1.1f, 1.25f), (1, half + 0.4f, 1.25f) }, PodFrom = 2.2f, PodHeight = 0.18f,
            Pane = new Color(0.12f, 0.15f, 0.18f),   // the traffic's plain paint reflects nothing: the running buses' own went black
            Axles = new[] { new Player.AxleSpec(2.7f, 0, Steer: 1f, Tyre: "275/70R22.5"), new Player.AxleSpec(8.7f, 1, Driven: true, Twin: true, Tyre: "275/70R22.5") },
        }, RealFineness.Far);
        // the signs' panels, where the Cartoon bus has them
        lamps.Box(new Vector3(0f, FrontBoardY, half + 0.005f), new Vector3(FrontBoardW, BoardH, 0.05f), Board);
        lamps.Box(new Vector3(-(Width * 0.5f + 0.02f), SideBoardY, -SideBoardZ), new Vector3(0.06f, BoardH, SideBoardW), Board);
        lamps.Box(new Vector3(0f, RearBoardY, -half - 0.005f), new Vector3(RearBoardW, BoardH, 0.05f), Board);
        return (m.Build(), lamps.Build());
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
        // the signs' panels (authored space: +Z forward, its right at -X): front over the windscreen, right side over the windows
        // behind the front door, rear over the back window
        l.Box(new Vector3(0f, FrontBoardY, half + 0.01f), new Vector3(FrontBoardW, BoardH, 0.04f), Board);
        l.Box(new Vector3(-(wid * 0.5f + 0.03f), SideBoardY, -SideBoardZ), new Vector3(0.04f, BoardH, SideBoardW), Board);
        l.Box(new Vector3(0f, RearBoardY, -half - 0.01f), new Vector3(RearBoardW, BoardH, 0.04f), Board);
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

    /// <summary>
    /// A timetabled bus's signs (#2064), as children of its node (facing -Z): the line number and destination on the front and the
    /// right side, the number at the rear, amber on the dark panels. Set once per trip, never per frame: <see cref="Label3D"/>s
    /// drawn to <paramref name="range"/> m.
    /// </summary>
    public static void Signs(Node3D bus, string number, string destination, float range = 160f)
    {
        float half = Length * 0.5f, side = Width * 0.5f + 0.055f;
        string full = destination.Length > 0 ? $"{number}   {destination}" : number;
        bus.AddChild(Sign(full, new Vector3(0f, FrontBoardY, -half - 0.035f), Mathf.Pi, FrontBoardW, range));
        bus.AddChild(Sign(full, new Vector3(side, SideBoardY, SideBoardZ), Mathf.Pi * 0.5f, SideBoardW, range));
        bus.AddChild(Sign(number, new Vector3(0f, RearBoardY, half + 0.035f), 0f, RearBoardW, range));
    }

    /// <summary>
    /// A timetabled tram's signs (#2070), as a bus's: the line number and destination on the head section's cab board and on a board
    /// over its right side's windows, the number on the last section's rear cab. Each on a dark panel of its own over the cab's
    /// lit board (<see cref="TrafficModeMeshBuilder.TramSection"/>'s amber band: a random tram's blank sign). Made once per trip,
    /// the meshes shared.
    /// </summary>
    public static void TramSigns(Node3D head, float headLength, Node3D tail, float tailLength, string number, string destination, float range = 160f)
    {
        string full = destination.Length > 0 ? $"{number}   {destination}" : number;
        // the cab's board: its lit band 2.8 m up, its face 0.51 m in from the section's end (TramSection's cab)
        const float cabY = 2.8f, cabIn = 0.505f, sideY = 2.7f, side = 1.2f + 0.04f;
        float front = headLength * 0.5f - cabIn, rear = tailLength * 0.5f - cabIn;
        head.AddChild(Panel(new Vector3(0f, cabY, -front - 0.01f), 1.9f, range));
        head.AddChild(Sign(full, new Vector3(0f, cabY, -front - 0.025f), Mathf.Pi, 1.8f, range));
        head.AddChild(Panel(new Vector3(side, sideY, -headLength * 0.12f), 2.4f, range, Mathf.Pi * 0.5f));
        head.AddChild(Sign(full, new Vector3(side + 0.015f, sideY, -headLength * 0.12f), Mathf.Pi * 0.5f, 2.3f, range));
        tail.AddChild(Panel(new Vector3(0f, cabY, rear + 0.01f), 1.2f, range));
        tail.AddChild(Sign(number, new Vector3(0f, cabY, rear + 0.025f), 0f, RearBoardW, range));
    }

    private static BoxMesh? _panelMesh;
    private static StandardMaterial3D? _panelMaterial;

    /// <summary>A sign's dark panel, <paramref name="width"/> m wide, its face square to the way <paramref name="yaw"/> turns Z.</summary>
    private static MeshInstance3D Panel(Vector3 at, float width, float range, float yaw = 0f)
    {
        _panelMesh ??= new BoxMesh { Size = new Vector3(1f, BoardH, 0.01f) };
        _panelMaterial ??= new StandardMaterial3D { AlbedoColor = Board, Roughness = 0.6f };
        return Styles.ZoomRanges.Track(new MeshInstance3D
        {
            Mesh = _panelMesh, MaterialOverride = _panelMaterial, Position = at, Rotation = new Vector3(0f, yaw, 0f),
            Scale = new Vector3(width, 1f, 1f), VisibilityRangeEnd = range, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
    }

    /// <summary>One sign's text, facing the way <paramref name="yaw"/> turns +Z, its letters 0.2 m high, squeezed to <paramref name="width"/> m.</summary>
    private static Label3D Sign(string text, Vector3 at, float yaw, float width, float range)
    {
        const int size = 64;
        float height = 0.2f;
        // a long destination is narrowed to its board (as an LED sign's condensed font), never cut
        float wide = text.Length * height * 0.55f;
        float squeeze = wide > width * 0.94f ? width * 0.94f / wide : 1f;
        return Styles.ZoomRanges.Track(new Label3D
        {
            Text = text, FontSize = size, PixelSize = height / size, Modulate = Led, OutlineSize = 0, Font = Ui.UiTheme.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, DoubleSided = false,
            Shaded = false, Position = at, Rotation = new Vector3(0f, yaw, 0f), Scale = new Vector3(squeeze, 1f, 1f),
            VisibilityRangeEnd = range,
        });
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
                GD.Print($"[trafficcars] bus {livery}: {CarLevels.TrianglesOf(b) + CarLevels.TrianglesOf(lamps)} triangles");
                var node = ModelViewer.Shaded(b);
                node.AddChild(new MeshInstance3D { Mesh = lamps, MaterialOverride = TrafficMeshBuilder.LampMaterial() });
                return node;
            });
        }
        // the signs of a real trip (TPG 8), and a long destination
        foreach (var (number, destination) in new[] { ("8", "Veyrier, douane"), ("8", "Grand-Saconnex, Palexpo") })
            yield return ($"Bus, signs: {number} {destination}", () =>
            {
                var (b, lamps) = Bus(0);
                var node = ModelViewer.Shaded(b);
                node.AddChild(new MeshInstance3D { Mesh = lamps, MaterialOverride = TrafficMeshBuilder.LampMaterial() });
                Signs(node, number, destination);
                return node;
            });
    }
}
