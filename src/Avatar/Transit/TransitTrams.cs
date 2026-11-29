using Godot;

namespace UnitSport.Avatar.Transit;

/// <summary>
/// Geneva's two trams for the timetabled traffic (#2071): the Stadler Tango (TPG Be 6/8, 44 m, three long sections on bogies,
/// a pointed raked front) and the Bombardier Cityrunner / Flexity Outlook (TPG Be 6/8, 42 m, five sections: long ones on bogies
/// and short suspended ones between, a rounder front, all low floor). Each section's near model is a hollow body (walls, glass
/// panes in the mesh's second surface, real door holes on the right with double-leaf plug doors as nodes, the bellows over the
/// gangway ahead, destination signs, a folded pantograph node), its interior (seats in pairs, some facing, poles, ceiling
/// handrails, a driver's cab at each end, the next-stops display) and a far box as cheap as the traffic's trams.
/// Authored facing +Z (<see cref="MeshScratch.Build()"/> turns it to -Z), the right (boarding) side at authored -X, each origin
/// on the ground under its section's middle. Every mesh is built once per kind, section and livery and shared.
/// Notes: <c>docs/notes/avatar/transit-vehicles.md</c> ("Trams").
/// </summary>
public static class TransitTrams
{
    /// <summary>A tram kind's body: its layout and the shape of its noses.</summary>
    /// <param name="Floor">Floor height (m).</param>
    /// <param name="Roof">The roof's top (m); the roof gear and the folded pantograph reach the spec's height.</param>
    /// <param name="Nose">How long the nose is, from where the body's walls stop to the front face (m).</param>
    /// <param name="Point">How much the nose narrows in plan, a fraction of the half width at the front face.</param>
    /// <param name="ScreenTop">Where the windscreen's top sits, a fraction of the nose's length (1: straight up).</param>
    /// <param name="RakeTop">Where the roof's front edge sits, a fraction of the nose's length.</param>
    /// <param name="Cab">The driver's cab, from the front face to its partition (m).</param>
    /// <param name="Bogies">Per section, its bogies' places as fractions of its length from its middle.</param>
    /// <param name="Pantograph">The section the pantograph rides on.</param>
    private sealed record Shape(float[] Lengths, float Gangway, float Width, float Height, int[] Doors, float Floor, float Roof,
        float Nose, float Point, float ScreenTop, float RakeTop, float Cab, float[][] Bogies, int Pantograph, float[] Stations);

    private static readonly Shape Tango = new(
        [14.6f, 13.8f, 14.6f], 0.5f, 2.3f, 3.6f, [2, 2, 2], 0.36f, 3.25f,
        Nose: 1.7f, Point: 0.34f, ScreenTop: 0.55f, RakeTop: 0.34f, Cab: 3.0f,
        Bogies: [[-0.3f, 0.3f], [-0.3f, 0.3f], [-0.3f, 0.3f]], Pantograph: 1, Stations: [0f, 0.35f, 0.65f, 0.88f, 1f]);

    private static readonly Shape Flexity = new(
        [11.2f, 4.6f, 9.4f, 4.6f, 11.2f], 0.25f, 2.3f, 3.5f, [2, 1, 1, 1, 2], 0.33f, 3.15f,
        Nose: 1.3f, Point: 0.17f, ScreenTop: 0.8f, RakeTop: 0.6f, Cab: 2.6f,
        Bogies: [[0f], [], [0f], [], [0f]], Pantograph: 2, Stations: [0f, 0.3f, 0.55f, 0.75f, 0.9f, 1f]);

    private static Shape ShapeOf(TransitVehicleKind kind) => kind == TransitVehicleKind.TramTango ? Tango : Flexity;

    public static TransitVehicleSpec Spec(TransitVehicleKind kind)
    {
        var sh = ShapeOf(kind);
        var at = new float[sh.Lengths.Length][];
        for (int i = 0; i < at.Length; i++) at[i] = DoorPositions(sh, i);
        return new(kind, sh.Lengths, sh.Gangway, sh.Width, sh.Height, sh.Doors, at);
    }

    /// <summary>A section's doors' middles (authored z: metres forward of its middle), spread evenly between its cabs and ends.</summary>
    private static float[] DoorPositions(Shape sh, int i)
    {
        float h = sh.Lengths[i] * 0.5f;
        int n = sh.Doors[i];
        float back = -h + (i == sh.Lengths.Length - 1 ? sh.Cab : 0f) + 0.9f;
        float front = h - (i == 0 ? sh.Cab : 0f) - 0.9f;
        var z = new float[n];
        for (int k = 0; k < n; k++) z[k] = n == 1 && i != 0 && i != sh.Lengths.Length - 1 ? 0f : back + (k + 0.5f) * (front - back) / n;
        return z;
    }

    // ---- liveries and colours -----------------------------------------------------------------

    private readonly record struct Livery(Color Body, Color Band, Color Door);

    /// <summary>TPG's (white, the orange-red band, white doors), then the traffic trams' other liveries for variety.</summary>
    private static Livery LiveryOf(int livery)
    {
        var all = TrafficModeMeshBuilder.Liveries;
        livery = (int)((uint)livery % (uint)all.Length);
        if (livery == 0) return new(new Color(0.94f, 0.94f, 0.93f), new Color(0.9f, 0.28f, 0.13f), new Color(0.94f, 0.94f, 0.93f));
        var (_, body, band, door) = all[livery];
        return new(body, band, door);
    }

    private static int LiveryCount => TrafficModeMeshBuilder.Liveries.Length;

    private static readonly Color Skirt = new(0.07f, 0.07f, 0.08f);
    private static readonly Color Dark = new(0.1f, 0.1f, 0.11f);
    private static readonly Color Glass = new(0.3f, 0.38f, 0.45f, 0.4f);
    private static readonly Color FloorGrey = new(0.34f, 0.35f, 0.37f);
    private static readonly Color Bellows = new(0.13f, 0.13f, 0.14f);
    private static readonly Color RoofGear = new(0.8f, 0.81f, 0.82f);
    private static readonly Color Metal = new(0.45f, 0.46f, 0.48f);
    private static readonly Color Seat = new(0.2f, 0.27f, 0.45f);
    private static readonly Color SeatFrame = new(0.55f, 0.56f, 0.58f);
    private static readonly Color Pole = new(0.95f, 0.78f, 0.15f);
    private static readonly Color Ceiling = new(0.9f, 0.9f, 0.88f);
    private static readonly Color LightStrip = new(1f, 1f, 0.93f);
    private static readonly Color Partition = new(0.72f, 0.73f, 0.75f);
    private static readonly Color Console = new(0.2f, 0.2f, 0.22f);
    private static readonly Color HeadLamp = new(1f, 0.96f, 0.8f);
    private static readonly Color TailLamp = new(0.95f, 0.1f, 0.08f);
    private static readonly Color SignAmber = new(1f, 0.62f, 0.1f);

    /// <summary>Window band heights (m): sill and lintel; the door openings' top.</summary>
    private const float Sill = 1.0f, Lintel = 2.45f, DoorTop = 2.25f, Wall = 0.07f;
    /// <summary>A door opening's half width, a leaf's width, how far a plug door's leaf moves out and aside.</summary>
    private const float DoorHalf = 0.65f, Leaf = 0.64f, PlugOut = 0.1f, PlugAside = 0.65f;

    // ---- the cache ----------------------------------------------------------------------------

    private sealed record Parts(ArrayMesh Body, ArrayMesh Interior, ArrayMesh Far);

    private static readonly Dictionary<(TransitVehicleKind, int, int), Parts> Built = new();
    private static readonly Dictionary<(TransitVehicleKind, int), ArrayMesh> Leaves = new();
    private static ArrayMesh? _pantograph;
    private static StandardMaterial3D? _body, _glass;

    private static StandardMaterial3D BodyMaterial => _body ??= Styles.StyleKit.Solid(new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f });
    private static StandardMaterial3D GlassMaterial => _glass ??= CarRig.GlassMaterial();

    private static Parts PartsOf(TransitVehicleKind kind, int section, int livery)
    {
        livery = (int)((uint)livery % (uint)LiveryCount);
        lock (Built)
        {
            var key = (kind, section, livery);
            if (!Built.TryGetValue(key, out var p))
            {
                var sh = ShapeOf(kind);
                var lv = LiveryOf(livery);
                Built[key] = p = new Parts(BuildBody(sh, section, lv), BuildInterior(sh, section), BuildFar(sh, section, lv));
            }
            return p;
        }
    }

    private static ArrayMesh LeafOf(TransitVehicleKind kind, int livery)
    {
        livery = (int)((uint)livery % (uint)LiveryCount);
        lock (Leaves)
        {
            if (!Leaves.TryGetValue((kind, livery), out var m)) Leaves[(kind, livery)] = m = BuildLeaf(ShapeOf(kind), LiveryOf(livery));
            return m;
        }
    }

    private static ArrayMesh PantographMesh()
    {
        lock (Leaves) return _pantograph ??= BuildPantograph();
    }

    // ---- the vehicle --------------------------------------------------------------------------

    public static TransitVehicle Create(TransitVehicleKind kind, int livery)
    {
        var sh = ShapeOf(kind);
        var v = new TransitVehicle(Spec(kind));
        var leafMesh = LeafOf(kind, livery);
        float hw = sh.Width * 0.5f;
        int last = sh.Lengths.Length - 1;
        var leaves = new List<(MeshInstance3D Leaf, Transform3D Open)>();
        var signs = new List<Label3D>();
        for (int i = 0; i <= last; i++)
        {
            var parts = PartsOf(kind, i, livery);
            float h = sh.Lengths[i] * 0.5f;
            var near = new Node3D { Name = "Near" };
            var body = new MeshInstance3D { Name = "Body", Mesh = parts.Body };
            MeshScratch.Paint(body, BodyMaterial, GlassMaterial);
            near.AddChild(body);

            // the plug doors: two leaves an opening, flush with the right wall, out and aside when open (node space: right is +X, -Z forward)
            foreach (float zc in v.Spec.DoorsAt![i])
                foreach (float e in new[] { -1f, 1f })
                {
                    var leaf = new MeshInstance3D { Name = "DoorLeaf", Mesh = leafMesh, Position = new Vector3(hw - 0.03f, sh.Floor, -zc + e * Leaf * 0.5f) };
                    MeshScratch.Paint(leaf, BodyMaterial, GlassMaterial);
                    near.AddChild(leaf);
                    leaves.Add((leaf, new Transform3D(Basis.Identity, leaf.Position + new Vector3(PlugOut, 0f, e * PlugAside))));
                }

            if (i == sh.Pantograph)
            {
                var panto = new MeshInstance3D { Name = "Pantograph", Mesh = PantographMesh(), MaterialOverride = BodyMaterial };
                panto.Position = new Vector3(0f, sh.Roof, -PantographAt(sh));
                near.AddChild(panto);
            }

            // destination signs: front and rear on the header above the windscreens, the right side near the head
            float ys = (Lintel + sh.Roof) * 0.5f;
            float tilt = Mathf.Atan2(sh.Nose * (sh.ScreenTop - sh.RakeTop), sh.Roof - Lintel);
            float face = h - sh.Nose + sh.Nose * Rake(sh, ys) + 0.025f;
            float tip = 2f * hw * (1f - sh.Point) - 0.3f;
            if (i == 0)
            {
                signs.Add(Sign(near, new Vector3(0f, ys, -face), new Basis(Vector3.Right, tilt) * new Basis(Vector3.Up, Mathf.Pi), tip));
                signs.Add(Sign(near, new Vector3(hw + 0.02f, SideSignY, -(h - sh.Nose - 1.3f)), new Basis(Vector3.Up, Mathf.Pi * 0.5f), 1.7f));
            }
            if (i == last) signs.Add(Sign(near, new Vector3(0f, ys, face), new Basis(Vector3.Right, -tilt), tip));

            v.AddNear(i, near);
            v.AddInterior(i, new MeshInstance3D { Name = "Interior", Mesh = parts.Interior, MaterialOverride = BodyMaterial });
            v.AddFar(i, new MeshInstance3D { Name = "Far", Mesh = parts.Far, MaterialOverride = BodyMaterial });

            if (i == 0)
            {
                // hung from the ceiling behind the cab's partition, facing the passengers (+Z: towards the rear)
                var display = new World.Stops.NextStopsDisplay { Position = new Vector3(0f, Ceil(sh) - 0.24f, -(h - sh.Cab - 0.12f)) };
                v.AddDisplay(display, 0);
            }
        }
        foreach (var (leaf, open) in leaves) v.AddDoor(leaf, open);
        foreach (var sign in signs) v.AddSign(sign);
        return v;
    }

    private const float SideSignY = 2.74f;

    private static Label3D Sign(Node3D parent, Vector3 at, Basis basis, float width)
    {
        const float pixel = 0.0028f;
        var sign = new Label3D
        {
            Name = "Destination",
            Transform = new Transform3D(basis, at),
            PixelSize = pixel,
            FontSize = 44,
            OutlineSize = 0,
            Modulate = SignAmber,
            Width = width / pixel,
            AutowrapMode = TextServer.AutowrapMode.Off,
            HorizontalAlignment = HorizontalAlignment.Center,
            Shaded = false,
            DoubleSided = false,
        };
        parent.AddChild(sign);
        return sign;
    }

    private static float Ceil(Shape sh) => sh.Floor + 2.3f;
    private static float PantographAt(Shape sh) => sh.Lengths[sh.Pantograph] * 0.18f;

    // ---- the nose -----------------------------------------------------------------------------

    /// <summary>How far forward a point of the nose at height <paramref name="y"/> reaches, a fraction of its length.</summary>
    private static float Rake(Shape sh, float y) =>
        y <= Sill ? 1f
        : y <= Lintel ? Mathf.Lerp(1f, sh.ScreenTop, (y - Sill) / (Lintel - Sill))
        : Mathf.Lerp(sh.ScreenTop, sh.RakeTop, (y - Lintel) / (sh.Roof - Lintel));

    /// <summary>A point of the nose: station <paramref name="s"/> (0 where the walls stop, 1 the front), across factor, height, side.</summary>
    private static Vector3 NosePoint(Shape sh, float h, float d, float s, float across, float y, float side)
    {
        float hw = sh.Width * 0.5f * (1f - sh.Point * s * s);
        return new Vector3(side * across * hw, y, d * (h - sh.Nose + sh.Nose * s * Rake(sh, y)));
    }

    /// <summary>
    /// A cab end facing <paramref name="d"/> (+1 the front, -1 the rear): a solid lower nose to the sill, a solid header over the
    /// windscreen, glass between (the windscreen and the cab's side windows), the lamps and the band across the front face.
    /// </summary>
    private static void Nose(MeshScratch m, Shape sh, Livery lv, float h, float d)
    {
        float r = sh.Roof;
        var st = sh.Stations;
        var lower = new List<Vector3[]>();
        var upper = new List<Vector3[]>();
        foreach (float s in st)
        {
            lower.Add([
                NosePoint(sh, h, d, s, 0.95f, 0.15f, 1), NosePoint(sh, h, d, s, 1f, 0.5f, 1), NosePoint(sh, h, d, s, 1f, 0.85f, 1), NosePoint(sh, h, d, s, 1f, Sill, 1),
                NosePoint(sh, h, d, s, 1f, Sill, -1), NosePoint(sh, h, d, s, 1f, 0.85f, -1), NosePoint(sh, h, d, s, 1f, 0.5f, -1), NosePoint(sh, h, d, s, 0.95f, 0.15f, -1)]);
            upper.Add([
                NosePoint(sh, h, d, s, 1f, Lintel, 1), NosePoint(sh, h, d, s, 0.97f, r - 0.15f, 1), NosePoint(sh, h, d, s, 0.82f, r, 1),
                NosePoint(sh, h, d, s, 0.82f, r, -1), NosePoint(sh, h, d, s, 0.97f, r - 0.15f, -1), NosePoint(sh, h, d, s, 1f, Lintel, -1)]);
        }
        m.Loft(lower, [Skirt, lv.Band, lv.Body, Dark, lv.Body, lv.Band, Skirt, Skirt], lv.Body);
        m.Loft(upper, [lv.Body, lv.Body, lv.Body, lv.Body, lv.Body, Dark], Dark);

        // the windscreen and the cab's side windows, the pillars between
        m.Pane([NosePoint(sh, h, d, 1, 1, Sill, 1), NosePoint(sh, h, d, 1, 1, Sill, -1), NosePoint(sh, h, d, 1, 1, Lintel, -1), NosePoint(sh, h, d, 1, 1, Lintel, 1)], Glass);
        foreach (float side in new[] { -1f, 1f })
        {
            for (int k = 0; k + 1 < st.Length; k++)
                m.Pane([NosePoint(sh, h, d, st[k], 1, Sill, side), NosePoint(sh, h, d, st[k + 1], 1, Sill, side),
                    NosePoint(sh, h, d, st[k + 1], 1, Lintel, side), NosePoint(sh, h, d, st[k], 1, Lintel, side)], Glass);
            m.Tube(NosePoint(sh, h, d, 1, 1, Sill, side), NosePoint(sh, h, d, 1, 1, Lintel, side), 0.05f, Dark, 4);
            m.Tube(NosePoint(sh, h, d, 0.55f, 1, Sill, side), NosePoint(sh, h, d, 0.55f, 1, Lintel, side), 0.035f, Dark, 4);
        }
        // the front face: the band and the black bumper across it, the lamps above
        float tipHalf = sh.Width * 0.5f * (1f - sh.Point) * 0.97f, zf = d * (h + 0.012f);
        m.Box(new Vector3(0f, 0.675f, zf), new Vector3(2f * tipHalf, 0.35f, 0.03f), lv.Band);
        m.Box(new Vector3(0f, 0.32f, zf), new Vector3(2f * tipHalf * 0.95f, 0.34f, 0.03f), Skirt);
        foreach (float x in new[] { -1f, 1f })
        {
            m.Box(new Vector3(x * tipHalf * 0.7f, 0.93f, zf), new Vector3(0.56f, 0.16f, 0.03f), Dark);
            m.Box(new Vector3(x * tipHalf * 0.62f, 0.93f, zf + d * 0.01f), new Vector3(0.3f, 0.1f, 0.03f), HeadLamp);
            m.Box(new Vector3(x * tipHalf * 0.86f, 0.93f, zf + d * 0.01f), new Vector3(0.1f, 0.1f, 0.03f), TailLamp);
        }
    }

    // ---- the body -----------------------------------------------------------------------------

    private static ArrayMesh BuildBody(Shape sh, int i, Livery lv)
    {
        float l = sh.Lengths[i], h = l * 0.5f, hw = sh.Width * 0.5f, fl = sh.Floor, r = sh.Roof;
        bool cabF = i == 0, cabB = i == sh.Lengths.Length - 1;
        float zf = cabF ? h - sh.Nose : h, zb = cabB ? -h + sh.Nose : -h, mid = (zf + zb) * 0.5f;
        var doors = DoorPositions(sh, i);
        var m = new MeshScratch();

        // the floor slab (its top the saloon's floor), the roof
        m.Box(new Vector3(0f, (0.2f + fl) * 0.5f, mid), new Vector3(2f * hw - 0.1f, fl - 0.2f, zf - zb), FloorGrey);
        m.Box(new Vector3(0f, r - 0.06f, mid), new Vector3(2f * hw - 0.02f, 0.12f, zf - zb), lv.Body);

        // the side walls: holes for the doors on the right (authored -X), the same doors drawn shut on the left
        SideWall(m, sh, lv, -1f, zb, zf, doors, cut: true);
        SideWall(m, sh, lv, 1f, zb, zf, doors, cut: false);

        // the ends: a cab's nose, or a gangway's end wall with its passage
        if (cabF) Nose(m, sh, lv, h, 1f); else EndWall(m, sh, lv, h - Wall * 0.5f);
        if (cabB) Nose(m, sh, lv, h, -1f); else EndWall(m, sh, lv, -h + Wall * 0.5f);

        // the bellows: every section but the head's reaches forward over the gangway to the one ahead
        if (i > 0)
        {
            float g = sh.Gangway + 0.04f, gz = h + sh.Gangway * 0.5f, bh = r - 0.15f - fl;
            foreach (float x in new[] { -1f, 1f })
                m.Box(new Vector3(x * (hw - 0.16f), fl + bh * 0.5f, gz), new Vector3(0.08f, bh, g), Bellows);
            m.Box(new Vector3(0f, r - 0.2f, gz), new Vector3(2f * hw - 0.32f, 0.1f, g), Bellows);
            m.Box(new Vector3(0f, fl - 0.03f, gz), new Vector3(2f * hw - 0.32f, 0.06f, g), Bellows);
        }

        // roof gear: equipment boxes under fairings; the pantograph's base and insulators (the pantograph is its own node)
        if (l > 8f)
        {
            float bz = i == sh.Pantograph ? -l * 0.2f : 0f, bl = Mathf.Min(4.2f, l * 0.32f);
            m.Box(new Vector3(0f, r + 0.13f, bz), new Vector3(1.6f, 0.26f, bl), RoofGear);
            m.Box(new Vector3(0f, r + 0.28f, bz), new Vector3(1.3f, 0.04f, bl - 0.3f), RoofGear);
        }
        else m.Box(new Vector3(0f, r + 0.1f, 0f), new Vector3(1.4f, 0.2f, l * 0.5f), RoofGear);
        if (i == sh.Pantograph)
        {
            float pz = PantographAt(sh);
            foreach (float x in new[] { -0.45f, 0.45f })
                foreach (float z in new[] { -0.45f, 0.45f })
                    m.Box(new Vector3(x, r + 0.03f, pz + z), new Vector3(0.1f, 0.06f, 0.1f), Dark);
        }

        // bogies under the skirts
        foreach (float f in sh.Bogies[i])
        {
            float z = f * l;
            m.Box(new Vector3(0f, 0.25f, z), new Vector3(1.8f, 0.2f, 2.0f), Dark);
            foreach (float x in new[] { -0.72f, 0.72f })
                foreach (float a in new[] { -0.6f, 0.6f })
                    m.Box(new Vector3(x, 0.16f, z + a), new Vector3(0.1f, 0.32f, 0.6f), Metal);
        }

        // the side destination sign's dark board, right side near the head
        if (cabF) m.Box(new Vector3(-(hw + 0.006f), SideSignY, zf - 1.3f), new Vector3(0.012f, 0.24f, 1.8f), Dark);
        return m.Build();
    }

    /// <summary>A wall slab on side <paramref name="x"/> from <paramref name="z0"/> to <paramref name="z1"/>, heights y0 to y1.</summary>
    private static void Slab(MeshScratch m, float x, float z0, float z1, float y0, float y1, Color colour, float thick = Wall)
    {
        if (z1 - z0 < 0.005f || y1 - y0 < 0.005f) return;
        m.Box(new Vector3(x, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(thick, y1 - y0, z1 - z0), colour);
    }

    private static void SideWall(MeshScratch m, Shape sh, Livery lv, float side, float zb, float zf, float[] doors, bool cut)
    {
        float hw = sh.Width * 0.5f, x = side * (hw - Wall * 0.5f), fl = sh.Floor, r = sh.Roof;
        // what runs the whole length: the skirt under the floor, the white band over the windows
        Slab(m, x, zb, zf, 0.15f, fl, Skirt);
        Slab(m, x, zb, zf, Lintel, r - 0.12f, lv.Body);
        var spans = new List<(float, float)>();
        float at = zb;
        foreach (float d in doors)
        {
            if (cut) { spans.Add((at, d - DoorHalf)); at = d + DoorHalf; }
            // above the opening (both sides): the door's dark header
            Slab(m, x, d - DoorHalf, d + DoorHalf, DoorTop, Lintel, Dark);
        }
        spans.Add((at, zf));
        if (!cut) spans = [(zb, zf)];
        foreach (var (a, b) in spans)
        {
            Slab(m, x, a, b, fl, 0.5f, Skirt);
            Slab(m, x, a, b, 0.5f, 0.85f, lv.Band);
            Slab(m, x, a, b, 0.85f, Sill, lv.Body);
            int n = Mathf.Max(1, Mathf.RoundToInt((b - a) / 1.5f));
            float step = (b - a) / n;
            for (int k = 0; k <= n; k++)
            {
                float pz = a + k * step;
                Slab(m, x, Mathf.Max(a, pz - 0.06f), Mathf.Min(b, pz + 0.06f), Sill, Lintel, Dark);
                if (k < n)
                    m.Pane([new Vector3(x, Sill, pz + 0.06f), new Vector3(x, Lintel, pz + 0.06f),
                        new Vector3(x, Lintel, pz + step - 0.06f), new Vector3(x, Sill, pz + step - 0.06f)], Glass);
            }
        }
        if (cut) return;
        // the left's doors, drawn shut over the wall: the leaves (the tram runs both ways; these open on the other side's stops)
        float px = side * (hw + 0.012f);
        foreach (float d in doors)
        {
            Slab(m, px, d - DoorHalf + 0.01f, d + DoorHalf - 0.01f, fl, DoorTop, lv.Door, 0.024f);
            Slab(m, side * (hw + 0.026f), d - 0.015f, d + 0.015f, fl, DoorTop, Dark, 0.01f);
            foreach (float e in new[] { -1f, 1f })
                Slab(m, side * (hw + 0.026f), d + e * 0.1f - (e > 0 ? 0f : 0.44f), d + e * 0.1f + (e > 0 ? 0.44f : 0f), fl + 0.85f, DoorTop - 0.12f, Dark, 0.008f);
        }
    }

    private static void EndWall(MeshScratch m, Shape sh, Livery lv, float z)
    {
        float hw = sh.Width * 0.5f, fl = sh.Floor, r = sh.Roof, pass = 0.6f;
        foreach (float x in new[] { -1f, 1f })
            m.Box(new Vector3(x * (pass + hw) * 0.5f, (fl + r) * 0.5f, z), new Vector3(hw - pass, r - fl, Wall), lv.Body);
        m.Box(new Vector3(0f, (fl + 2.05f + r) * 0.5f, z), new Vector3(2f * pass, r - fl - 2.05f, Wall), lv.Body);
    }

    // ---- the interior -------------------------------------------------------------------------

    private static ArrayMesh BuildInterior(Shape sh, int i)
    {
        float l = sh.Lengths[i], h = l * 0.5f, hw = sh.Width * 0.5f, fl = sh.Floor, c = Ceil(sh);
        bool cabF = i == 0, cabB = i == sh.Lengths.Length - 1;
        float zf = cabF ? h - sh.Nose : h, zb = cabB ? -h + sh.Nose : -h;
        // the saloon runs between the cabs' partitions and the gangways' end walls
        float s1 = cabF ? h - sh.Cab : h - Wall, s0 = cabB ? -h + sh.Cab : -h + Wall;
        var doors = DoorPositions(sh, i);
        var m = new MeshScratch();

        // the ceiling and its light strips, the ceiling handrails and their hangers
        m.Box(new Vector3(0f, c + 0.02f, (zf + zb) * 0.5f), new Vector3(2f * hw - 0.14f, 0.04f, zf - zb), Ceiling);
        foreach (float x in new[] { -0.5f, 0.5f })
            m.Box(new Vector3(x, c - 0.015f, (s0 + s1) * 0.5f), new Vector3(0.12f, 0.03f, s1 - s0 - 0.4f), LightStrip);
        foreach (float x in new[] { -0.42f, 0.42f })
        {
            m.Tube(new Vector3(x, fl + 1.9f, s0 + 0.3f), new Vector3(x, fl + 1.9f, s1 - 0.3f), 0.018f, Pole, 4);
            for (float z = s0 + 0.5f; z < s1 - 0.3f; z += 2.0f)
                m.Tube(new Vector3(x, fl + 1.9f, z), new Vector3(x, c, z), 0.015f, Pole, 4);
        }

        // standing room at each door: poles beside the opening and one in the middle
        foreach (float d in doors)
        {
            foreach (float e in new[] { -1f, 1f })
                m.Tube(new Vector3(-(hw - 0.3f), fl, d + e * 0.8f), new Vector3(-(hw - 0.3f), c, d + e * 0.8f), 0.025f, Pole, 6);
            m.Tube(new Vector3(0f, fl, d), new Vector3(0f, c, d), 0.025f, Pole, 6);
        }

        // seats between the door zones: pairs on the left, singles on the right (2+1, the aisle between), in facing bays
        var spans = new List<(float, float)>();
        float at = s0 + 0.15f;
        foreach (float d in doors) { spans.Add((at, d - 1.1f)); at = d + 1.1f; }
        spans.Add((at, s1 - 0.15f));
        const float pitch = 0.8f;
        foreach (var (a, b) in spans)
        {
            int n = Mathf.FloorToInt((b - a) / pitch);
            if (n < 1) continue;
            float start = a + (b - a - n * pitch) * 0.5f;
            for (int j = 0; j < n; j++)
            {
                float z = start + (j + 0.5f) * pitch;
                // in pairs of rows facing each other; a lone row faces forward
                float facing = n == 1 || (n % 2 == 1 && j == n - 1) ? 1f : j % 2 == 0 ? 1f : -1f;
                SeatRow(m, fl, hw - 0.1f - 0.45f, 2, z, facing);
                SeatRow(m, fl, -(hw - 0.1f - 0.225f), 1, z, facing);
            }
            // a pole at the bay's aisle edge, every other bay
            for (int j = 1; j < n; j += 2)
                m.Tube(new Vector3(0.12f, fl, start + j * pitch), new Vector3(0.12f, c, start + j * pitch), 0.022f, Pole, 6);
        }

        // the walls' inner lining under the windows (the livery's band is the outside's only)
        foreach (float side in new[] { -1f, 1f })
        {
            float lx = side * (hw - Wall - 0.012f), from = zb;
            if (side < 0)
                foreach (float d in doors) { Slab(m, lx, from, d - DoorHalf, fl, Sill, Partition, 0.02f); from = d + DoorHalf; }
            Slab(m, lx, from, zf, fl, Sill, Partition, 0.02f);
        }

        // the driver's cab at each end: the partition with its door, the desk under the windscreen, the driver's seat
        foreach (var (cab, d) in new[] { (cabF, 1f), (cabB, -1f) })
        {
            if (!cab) continue;
            float pz = d * (h - sh.Cab);
            foreach (float x in new[] { -1f, 1f })
                m.Box(new Vector3(x * (0.4f + hw - Wall) * 0.5f, (fl + c) * 0.5f, pz), new Vector3(hw - Wall - 0.4f, c - fl, 0.05f), Partition);
            m.Box(new Vector3(0f, (fl + 2.0f + c) * 0.5f, pz), new Vector3(0.8f, c - fl - 2.0f, 0.05f), Partition);
            m.Box(new Vector3(0f, fl + 1.0f, pz), new Vector3(0.78f, 2.0f, 0.03f), Partition.Darkened(0.25f));
            m.Box(new Vector3(0f, fl + 1.3f, pz - d * 0.02f), new Vector3(0.4f, 0.5f, 0.01f), Dark);
            float desk = d * (h - sh.Nose - 0.2f);
            m.Box(new Vector3(0f, (fl + 1.05f) * 0.5f, desk), new Vector3(2f * hw - 0.3f, 1.05f - fl, 0.45f), Console);
            m.Box(new Vector3(0f, 1.1f, desk - d * 0.05f), new Vector3(1.0f, 0.06f, 0.4f), Console.Lightened(0.2f), new Basis(Vector3.Right, d * 0.35f));
            float seat = d * (h - sh.Nose - 0.95f);
            m.Box(new Vector3(0f, fl + 0.25f, seat), new Vector3(0.3f, 0.5f, 0.3f), SeatFrame);
            m.Box(new Vector3(0f, fl + 0.52f, seat), new Vector3(0.52f, 0.1f, 0.5f), Dark);
            m.Box(new Vector3(0f, fl + 0.95f, seat - d * 0.26f), new Vector3(0.52f, 0.8f, 0.08f), Dark);
        }
        return m.Build();
    }

    /// <summary>A row of <paramref name="count"/> seats centred at x, its sitters facing <paramref name="facing"/> along Z.</summary>
    private static void SeatRow(MeshScratch m, float fl, float x, int count, float z, float facing)
    {
        const float w = 0.45f;
        m.Box(new Vector3(x, fl + 0.2f, z), new Vector3(0.3f * count, 0.4f, 0.3f), SeatFrame);
        for (int k = 0; k < count; k++)
        {
            float sx = x + (k - (count - 1) * 0.5f) * w;
            m.Box(new Vector3(sx, fl + 0.45f, z), new Vector3(w - 0.04f, 0.09f, 0.44f), Seat);
            m.Box(new Vector3(sx, fl + 0.82f, z - facing * 0.21f), new Vector3(w - 0.04f, 0.66f, 0.07f), Seat);
        }
    }

    // ---- the doors and the pantograph -----------------------------------------------------------

    /// <summary>A plug door's leaf, its origin at its foot's middle: a frame round a tall pane.</summary>
    private static ArrayMesh BuildLeaf(Shape sh, Livery lv)
    {
        float hgt = DoorTop - sh.Floor, half = Leaf * 0.5f, y0 = 0.85f, y1 = hgt - 0.12f;
        var m = new MeshScratch();
        m.Box(new Vector3(0f, y0 * 0.5f, 0f), new Vector3(0.05f, y0, Leaf - 0.02f), lv.Door);
        m.Box(new Vector3(0f, (y1 + hgt) * 0.5f, 0f), new Vector3(0.05f, hgt - y1, Leaf - 0.02f), lv.Door);
        foreach (float e in new[] { -1f, 1f })
            m.Box(new Vector3(0f, (y0 + y1) * 0.5f, e * (half - 0.045f)), new Vector3(0.05f, y1 - y0, 0.07f), lv.Door);
        m.Box(new Vector3(0f, 0.6f, 0f), new Vector3(0.056f, 0.06f, Leaf - 0.1f), Dark);
        m.Pane([new Vector3(0f, y0, -half + 0.08f), new Vector3(0f, y1, -half + 0.08f), new Vector3(0f, y1, half - 0.08f), new Vector3(0f, y0, half - 0.08f)], Glass);
        return m.Build();
    }

    /// <summary>A single-arm pantograph folded down on its frame, its origin on the roof under the frame's middle.</summary>
    private static ArrayMesh BuildPantograph()
    {
        var m = new MeshScratch();
        m.Box(new Vector3(0f, 0.1f, 0f), new Vector3(1.1f, 0.06f, 1.1f), Dark);
        foreach (float x in new[] { -0.25f, 0.25f })
        {
            m.Tube(new Vector3(x, 0.13f, -0.45f), new Vector3(x * 0.4f, 0.24f, 0.75f), 0.03f, Dark, 4);
            m.Tube(new Vector3(x * 0.4f, 0.24f, 0.75f), new Vector3(x * 0.8f, 0.3f, -0.35f), 0.025f, Dark, 4);
        }
        m.Box(new Vector3(0f, 0.31f, -0.35f), new Vector3(1.55f, 0.04f, 0.1f), Metal);
        foreach (float x in new[] { -1f, 1f })
            m.Box(new Vector3(x * 0.85f, 0.29f, -0.35f), new Vector3(0.2f, 0.03f, 0.08f), Metal, new Basis(Vector3.Back, x * 0.4f));
        return m.Build();
    }

    // ---- the far box --------------------------------------------------------------------------

    /// <summary>A section past <see cref="TransitVehicle.NearRange"/>: a few boxes in one surface, sized like the near body.</summary>
    private static ArrayMesh BuildFar(Shape sh, int i, Livery lv)
    {
        float l = sh.Lengths[i], h = l * 0.5f, w = sh.Width, r = sh.Roof;
        bool cabF = i == 0, cabB = i == sh.Lengths.Length - 1;
        float zf = cabF ? h - sh.Nose : h, zb = cabB ? -h + sh.Nose : -h, mid = (zf + zb) * 0.5f, len = zf - zb;
        var m = new MeshScratch();
        m.Box(new Vector3(0f, (0.15f + r) * 0.5f, mid), new Vector3(w, r - 0.15f, len), lv.Body);
        m.Box(new Vector3(0f, (Sill + Lintel) * 0.5f, mid), new Vector3(w + 0.02f, Lintel - Sill, len - 0.1f), Dark);
        m.Box(new Vector3(0f, 0.675f, mid), new Vector3(w + 0.02f, 0.35f, len), lv.Band);
        m.Box(new Vector3(0f, 0.32f, mid), new Vector3(w + 0.02f, 0.34f, len), Skirt);
        m.Box(new Vector3(0f, r + 0.13f, 0f), new Vector3(1.6f, 0.26f, Mathf.Min(4.2f, l * 0.4f)), RoofGear);
        foreach (var (cab, d) in new[] { (cabF, 1f), (cabB, -1f) })
        {
            if (!cab) continue;
            float nw = w * (1f - sh.Point * 0.5f), z0 = d * (h - sh.Nose);
            m.Box(new Vector3(0f, (0.15f + Sill) * 0.5f, z0 + d * sh.Nose * 0.5f), new Vector3(nw, Sill - 0.15f, sh.Nose), lv.Band);
            m.Box(new Vector3(0f, (Sill + Lintel) * 0.5f, z0 + d * sh.Nose * sh.ScreenTop * 0.5f), new Vector3(nw, Lintel - Sill, sh.Nose * sh.ScreenTop), Dark);
            m.Box(new Vector3(0f, (Lintel + r) * 0.5f, z0 + d * sh.Nose * sh.RakeTop * 0.5f), new Vector3(nw, r - Lintel, sh.Nose * sh.RakeTop), lv.Body);
        }
        if (i > 0) m.Box(new Vector3(0f, (sh.Floor + r - 0.15f) * 0.5f, h + sh.Gangway * 0.5f), new Vector3(w - 0.3f, r - 0.15f - sh.Floor, sh.Gangway + 0.04f), Bellows);
        return m.Build();
    }
}
