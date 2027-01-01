using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;
using static UnitSport.Terrain.StopFurniture;

namespace UnitSport.Terrain;

/// <summary>An Ontario street-furniture piece (#2223).</summary>
public enum OntarioPiece : byte
{
    /// <summary>A wooden distribution pole: crossarm, insulators, a secondary rack and a pole-top transformer.</summary>
    WoodPole,
    /// <summary>A wooden pole carrying a cobra-head LED light on a davit bracket.</summary>
    WoodPoleLight,
    /// <summary>A galvanised steel pole with one cobra-head arm.</summary>
    LightSingle,
    /// <summary>A galvanised steel pole with two arms, back to back (a median's).</summary>
    LightTwin,
    /// <summary>A fire hydrant.</summary>
    Hydrant,
    /// <summary>A crosswalk bollard at a kerb or refuge.</summary>
    Bollard,
    /// <summary>A generic bus-stop pole.</summary>
    BusStopPole,
}

/// <summary>
/// Ontario's street furniture (#2223, P6a of #2183): wooden utility poles with overhead lines, cobra-head LED street lights
/// (on a wooden pole's davit, and on galvanised single and twin arms), hydrants, crosswalk bollards and a generic bus-stop
/// pole. Each piece is a <see cref="StopFurniture.Part"/> list built once (origin at its foot, +Z towards the road) and
/// meshed by <see cref="StopFurniture.Build"/>, cached: nothing here runs per frame. Dimensions: utility practice
/// (CSA C22.3 No. 1 clearances, a 40 ft class-4 pole) and London's own streets (P0 survey of #2183); what no source
/// confirms is listed in <c>docs/notes/tools/ontario-street-sources.md</c>. Placement in the world is not done yet: these
/// are the models (the model viewer, World / Ontario furniture).
/// </summary>
public static class OntarioFurniture
{
    // ---- colours (sRGB) -------------------------------------------------------------------------

    private static readonly Color Wood = new(0.40f, 0.33f, 0.25f), WoodDark = new(0.30f, 0.24f, 0.18f),
        Porcelain = new(0.86f, 0.87f, 0.84f), Grey = new(0.55f, 0.58f, 0.56f), Galvanised = new(0.66f, 0.68f, 0.68f),
        Lens = new(0.92f, 0.92f, 0.86f), Wire = new(0.12f, 0.12f, 0.13f), HydrantYellow = new(0.96f, 0.78f, 0.08f),
        Cap = new(0.20f, 0.42f, 0.25f), Charcoal = new(0.22f, 0.23f, 0.24f), Reflective = new(0.95f, 0.95f, 0.92f),
        White = new(0.95f, 0.95f, 0.93f), TransitBlue = new(0.10f, 0.30f, 0.62f), Concrete = new(0.62f, 0.61f, 0.58f);

    // ---- dimensions (m) -------------------------------------------------------------------------

    /// <summary>A 40 ft class-4 wooden pole set 1.8 m deep (10 % + 0.6 m): 10.4 m above ground, 28 cm at the ground, 20 cm at the top.</summary>
    public const float PoleHeight = 10.4f, PoleFoot = 0.28f, PoleTop = 0.20f;

    /// <summary>An 8 ft (2.44 m) crossarm 0.3 m under the top, three pin insulators on it.</summary>
    public const float CrossarmLength = 2.44f, CrossarmDrop = 0.3f;

    /// <summary>The secondary (house) rack, 2.5 m under the crossarm (CSA C22.3 No. 1 separations).</summary>
    public const float RackDrop = 2.5f;

    /// <summary>
    /// A cobra head's mounting height on a wooden pole's davit (about 8 m, unverified) and on an arterial's steel pole (9.1 m with a
    /// 2.4 m arm, the GTA lighting tables London's are assumed to match).
    /// </summary>
    public const float DavitHeight = 8.0f, SteelHeight = 9.1f;

    /// <summary>An 8 ft (2.44 m) bracket arm reaching over the road.</summary>
    public const float ArmReach = 2.44f;

    /// <summary>A hydrant's barrel: 0.80 m tall.</summary>
    public const float HydrantHeight = 0.80f;

    /// <summary>The three primaries' insulators across the crossarm (z) and the secondary rack's side of the pole, m.</summary>
    private static readonly float[] ConductorAt = [-1.05f, 0f, 1.05f];
    private const float SecondaryAt = -0.17f;

    /// <summary>A span's sag at its middle, of its length (distribution practice about 1 %, unverified).</summary>
    private const float Sag = 0.012f;

    /// <summary>The longest span drawn between two wired poles (a longer gap is a run broken by a refused spot), m.</summary>
    private const float MaxSpan = 60f;

    /// <summary>Parts standing on the ground run on this far below their stored foot (as a stop's furniture).</summary>
    public const float Sink = 0.3f;

    // ---- placed in the world (#2242) -------------------------------------------------------------

    /// <summary>A placed piece's frame: its foot, its front (towards the road) and its right as a viewer facing it sees it.</summary>
    private static (Vector3 Foot, Vector3 Front, Vector3 Right) Frame(RoadPointProp p)
    {
        var front = new Vector3(-Mathf.Sin(p.Heading), 0f, -Mathf.Cos(p.Heading));
        return (new Vector3(p.X, p.Y, p.Z), front, new Vector3(front.Z, 0f, -front.X));
    }

    private static OntarioPiece? PieceOf(RoadPointProp p) =>
        p.Type == PointPropType.StreetFurniture && StreetPieces.Piece(p.Variant) <= (byte)OntarioPiece.BusStopPole ? (OntarioPiece)StreetPieces.Piece(p.Variant) : null;

    /// <summary>
    /// Appends the tile's placed street furniture (<see cref="PointPropType.StreetFurniture"/>, RoadGen's <c>TileRewriter.StreetLook</c>)
    /// to its road mesh under construction, and the lines between each wired wooden pole and the wooden pole before it: three
    /// primaries over the crossarm's insulators, the secondary on the rack, each sagging. Built with the tile, never again.
    /// </summary>
    public static void Append(RoadTile tile, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        RoadPointProp? last = null;
        List<Part>? wires = null;
        foreach (var p in DeckIslands.Props(tile))   // on a lifted deck island too (#3309)
        {
            if (PieceOf(p) is not { } piece) continue;
            var (foot, front, right) = Frame(p);
            StopFurniture.AppendParts(Placed[(int)piece], foot, front, right, Sink, vertices, colors, uvs, uv2s, indices);
            if (!StreetPieces.IsWoodPole(p.Variant)) continue;
            if (StreetPieces.IsWired(p.Variant) && last is { } a && SameLine(a, p))
            {
                wires ??= new();
                wires.Clear();
                WiresBetween(a, p, wires);
                // the parts are in the world's frame: foot at the origin, axes the world's
                StopFurniture.AppendParts(wires, Vector3.Zero, Vector3.Back, Vector3.Right, 0f, vertices, colors, uvs, uv2s, indices);
            }
            last = p;
        }
    }

    /// <summary>
    /// Whether two wooden poles stand on one line: both facing the same way (one side of one street) and the second along the
    /// street from the first, not across it. A wired pole whose predecessor in the tile is another street's (a tile's first pole
    /// of a line, after the tile cut) gets no span rather than one through the block.
    /// </summary>
    private static bool SameLine(RoadPointProp a, RoadPointProp b)
    {
        var (fa, na, _) = Frame(a);
        var (fb, nb, _) = Frame(b);
        if (na.Dot(nb) < 0.94f) return false;   // within about 20 degrees
        var d = new Vector3(fb.X - fa.X, 0, fb.Z - fa.Z);
        float len = d.Length();
        return len <= MaxSpan && Mathf.Abs(d.Dot(na)) <= 0.25f * len;
    }

    /// <summary>The lines from wooden pole <paramref name="a"/> to <paramref name="b"/>, in the world's frame (x right, z back).</summary>
    public static void WiresBetween(RoadPointProp a, RoadPointProp b, List<Part> into)
    {
        var (fa, na, ra) = Frame(a);
        var (fb, nb, rb) = Frame(b);
        float arm = PoleHeight - CrossarmDrop;
        foreach (float z in ConductorAt) Span(into, Map(fa, na, ra, new Vector3(0, arm + 0.23f, z)), Map(fb, nb, rb, new Vector3(0, arm + 0.23f, z)));
        var rack = new Vector3(0, arm - RackDrop, SecondaryAt - 0.05f);
        Span(into, Map(fa, na, ra, rack), Map(fb, nb, rb, rack));
    }

    private static Vector3 Map(Vector3 foot, Vector3 front, Vector3 right, Vector3 v) => foot + right * v.X + Vector3.Up * v.Y + front * v.Z;

    /// <summary>A sagging wire from <paramref name="a"/> to <paramref name="b"/> as four straight lengths (nothing when the poles are too far apart).</summary>
    private static void Span(List<Part> into, Vector3 a, Vector3 b)
    {
        float length = a.DistanceTo(b);
        if (length > MaxSpan || length < 1f) return;
        const int Pieces = 4;
        Vector3 At(float t) => a.Lerp(b, t) + Vector3.Down * (4f * Sag * length * t * (1 - t));
        for (int k = 0; k < Pieces; k++)
        {
            var p0 = At((float)k / Pieces);
            var p1 = At((float)(k + 1) / Pieces);
            var d = p1 - p0;
            float flat = new Vector2(d.X, d.Z).Length();
            // a part's frame here is the world's (x right, z back): the length along z, turned to the wire's heading and pitch
            var mid = (p0 + p1) * 0.5f;
            float yaw = Mathf.Atan2(d.X, d.Z), pitch = -Mathf.Atan2(d.Y, flat);
            into.Add(new Part(mid, new Vector3(0.025f, 0.025f, d.Length()), Wire, Pitch: pitch, Yaw: yaw));
        }
    }

    /// <summary>The tile's placed furniture's collision: a column per piece (no wires).</summary>
    public static void CollisionFaces(RoadTile tile, List<Vector3> faces)
    {
        foreach (var p in DeckIslands.Props(tile))   // on a lifted deck island too (#3309)
        {
            if (PieceOf(p) is not { } piece || (p.Flags & PropFlags.Solid) == 0) continue;
            var (foot, front, right) = Frame(p);
            var (w, h) = piece switch
            {
                OntarioPiece.WoodPole or OntarioPiece.WoodPoleLight => (PoleFoot, PoleHeight),
                OntarioPiece.LightSingle or OntarioPiece.LightTwin => (0.3f, SteelHeight),
                OntarioPiece.Hydrant => (0.34f, HydrantHeight),
                OntarioPiece.Bollard => (0.22f, 1.0f),
                _ => (0.12f, 2.8f),
            };
            StopFurniture.CollisionBox(new Part(new Vector3(0, h * 0.5f, 0), new Vector3(w, h, w), Colors.White), foot, front, right, Sink, faces);
        }
    }

    private static readonly Part[][] All = Enum.GetValues<OntarioPiece>().Select(Build).ToArray();

    /// <summary>The pieces as placed in the world: the cobra heads' lenses left out, lit by <see cref="Lights"/> instead (#2470).</summary>
    private static readonly Part[][] Placed = All.Select(parts => parts.Where(q => q.Colour != Lens).ToArray()).ToArray();
    private static readonly ArrayMesh?[] Meshes = new ArrayMesh?[All.Length];

    /// <summary>The parts of a piece (shared, never changed).</summary>
    public static IReadOnlyList<Part> Parts(OntarioPiece piece) => All[(int)piece];

    /// <summary>A piece's mesh, built once.</summary>
    public static ArrayMesh Mesh(OntarioPiece piece)
    {
        lock (Meshes) return Meshes[(int)piece] ??= StopFurniture.Build(All[(int)piece]);
    }

    /// <summary>A piece as a node with the shared materials.</summary>
    public static MeshInstance3D Node(OntarioPiece piece)
    {
        var node = new MeshInstance3D { Name = piece.ToString(), Mesh = Mesh(piece) };
        StopFurniture.Paint(node);
        return node;
    }

    /// <summary>A piece as placed in the world, its cobra lens left out (the viewer's lit cobra lights, #2470); not cached.</summary>
    public static MeshInstance3D PlacedNode(OntarioPiece piece)
    {
        var node = new MeshInstance3D { Name = piece.ToString(), Mesh = StopFurniture.Build(Placed[(int)piece]) };
        StopFurniture.Paint(node);
        return node;
    }

    private static Part[] Build(OntarioPiece piece)
    {
        var p = new List<Part>();
        switch (piece)
        {
            case OntarioPiece.WoodPole: WoodenPole(p, transformer: true, light: false); break;
            case OntarioPiece.WoodPoleLight: WoodenPole(p, transformer: false, light: true); break;
            case OntarioPiece.LightSingle: SteelPole(p, twin: false); break;
            case OntarioPiece.LightTwin: SteelPole(p, twin: true); break;
            case OntarioPiece.Hydrant: Hydrant(p); break;
            case OntarioPiece.Bollard: Bollard(p); break;
            case OntarioPiece.BusStopPole: BusStop(p); break;
        }
        return p.ToArray();
    }

    /// <summary>A pole as stacked boxes narrowing from <paramref name="foot"/> to <paramref name="top"/> wide.</summary>
    private static void Tapered(List<Part> p, float height, float foot, float top, Color colour, int pieces = 4)
    {
        for (int k = 0; k < pieces; k++)
        {
            float y0 = height * k / pieces, y1 = height * (k + 1) / pieces;
            float w = foot + (top - foot) * (k + 0.5f) / pieces;
            p.Add(new Part(new Vector3(0, (y0 + y1) * 0.5f, 0), new Vector3(w, y1 - y0, w), colour));
        }
    }

    private static void WoodenPole(List<Part> p, bool transformer, bool light)
    {
        Tapered(p, PoleHeight, PoleFoot, PoleTop, Wood);
        // the crossarm across the line (#2242: the line runs along the street, x; the arm across it, z), its braces, three pin insulators
        float arm = PoleHeight - CrossarmDrop;
        p.Add(new Part(new Vector3(0, arm, 0), new Vector3(0.09f, 0.11f, CrossarmLength), WoodDark));
        p.Add(new Part(new Vector3(0, arm - 0.25f, -0.35f), new Vector3(0.03f, 0.04f, 0.6f), Grey));
        p.Add(new Part(new Vector3(0, arm - 0.25f, 0.35f), new Vector3(0.03f, 0.04f, 0.6f), Grey));
        foreach (float z in ConductorAt)
            p.Add(new Part(new Vector3(0, arm + 0.14f, z), new Vector3(0.10f, 0.18f, 0.10f), Porcelain));
        // the secondary rack: three spool insulators down the pole's field side
        for (int k = 0; k < 3; k++)
            p.Add(new Part(new Vector3(0, arm - RackDrop - k * 0.25f, SecondaryAt), new Vector3(0.10f, 0.07f, 0.07f), Porcelain));
        if (transformer)
        {
            // a pole-top transformer can beside the pole along the line, its bushing up to the line
            p.Add(new Part(new Vector3(-0.42f, arm - 1.3f, -0.1f), new Vector3(0.48f, 0.85f, 0.48f), Grey));
            p.Add(new Part(new Vector3(-0.42f, arm - 0.80f, -0.1f), new Vector3(0.08f, 0.16f, 0.08f), Porcelain));
        }
        if (light) Cobra(p, DavitHeight, 1f, davit: true);
        // the ground line: a scuffed collar
        p.Add(new Part(new Vector3(0, 0.15f, 0), new Vector3(PoleFoot + 0.02f, 0.3f, PoleFoot + 0.02f), WoodDark));
    }

    private static void SteelPole(List<Part> p, bool twin)
    {
        // a round tapered galvanised pole on a concrete base
        p.Add(new Part(new Vector3(0, 0.15f, 0), new Vector3(0.45f, 0.3f, 0.45f), Concrete));
        p.Add(new Part(new Vector3(0, 0.35f, 0), new Vector3(0.34f, 0.1f, 0.34f), Galvanised));
        Tapered(p, SteelHeight, 0.21f, 0.11f, Galvanised);
        Cobra(p, SteelHeight, 1f, davit: false);
        if (twin) Cobra(p, SteelHeight, -1f, davit: false);
    }

    /// <summary>
    /// A cobra-head LED light at <paramref name="height"/> on an arm reaching <see cref="ArmReach"/> towards +Z
    /// (<paramref name="side"/> 1) or -Z: a wooden pole's davit bracket rises from a clamp, a steel pole's arm leaves its top.
    /// </summary>
    private static void Cobra(List<Part> p, float height, float side, bool davit)
    {
        float rise = 0.6f, reach = ArmReach;
        float baseY = davit ? height - rise : height - 0.25f;
        if (davit) p.Add(new Part(new Vector3(0, baseY, side * 0.14f), new Vector3(0.16f, 0.22f, 0.08f), Grey));   // the clamp
        // the arm: rising from the pole and levelling to the head
        float len = MathF.Sqrt(reach * reach * 0.36f + rise * rise);
        float pitch = -side * MathF.Atan2(rise, reach * 0.6f);   // a turn about x tips +Z down: the arm rises away from the pole
        p.Add(new Part(new Vector3(0, baseY + rise * 0.5f, side * reach * 0.3f), new Vector3(0.06f, 0.06f, len), Galvanised, Pitch: pitch));
        p.Add(new Part(new Vector3(0, baseY + rise, side * reach * 0.8f), new Vector3(0.06f, 0.06f, reach * 0.4f), Galvanised));
        // the head: a flat grey shell, its lens underneath (#2470: lit in the world as a street light's, LensCentre)
        float z = side * (reach + 0.25f);
        p.Add(new Part(new Vector3(0, baseY + rise, z), new Vector3(0.32f, 0.11f, 0.70f), Grey));
        var lens = LensCentre(davit);
        p.Add(new Part(lens with { Z = side * lens.Z }, LensSize, Lens));
    }

    // ---- lit at night (#2470) --------------------------------------------------------------------

    /// <summary>A cobra head's lens: its size, and its middle in its pole's frame (towards +Z) on a wooden pole's davit or a steel arm.</summary>
    public static readonly Vector3 LensSize = new(0.26f, 0.02f, 0.46f);

    /// <inheritdoc cref="LensSize"/>
    public static Vector3 LensCentre(bool davit)
    {
        const float rise = 0.6f;
        float baseY = davit ? DavitHeight - rise : SteelHeight - 0.25f;
        return new Vector3(0, baseY + rise - 0.065f, ArmReach + 0.30f);
    }

    /// <summary>
    /// The tile's placed cobra heads as street lights (#2470): a lit lens and its pool each (<see cref="StreetLightPiece.CobraDavit"/>,
    /// <see cref="StreetLightPiece.CobraSteel"/>), a twin's two back to back. Their poles stay this furniture's (mesh and
    /// collision); <see cref="Append"/> leaves their unlit lenses out. Empty with none.
    /// </summary>
    public static List<StreetLight> Lights(RoadTile? tile)
    {
        var lights = new List<StreetLight>();
        if (tile == null) return lights;
        foreach (var p in DeckIslands.Props(tile))   // on a lifted deck island too (#3309)
        {
            if (PieceOf(p) is not { } piece || piece is not (OntarioPiece.WoodPoleLight or OntarioPiece.LightSingle or OntarioPiece.LightTwin)) continue;
            var (foot, front, right) = Frame(p);
            var kind = piece == OntarioPiece.WoodPoleLight ? StreetLightPiece.CobraDavit : StreetLightPiece.CobraSteel;
            // a local street's lamps light their stretch only, with dark gaps between them; an arterial's light it all
            bool local = !Arterial(tile, foot);
            Add(front);
            if (piece == OntarioPiece.LightTwin) Add(-front);

            void Add(Vector3 way) =>
                lights.Add(new StreetLight(kind, foot, way, 0, StreetLights.PoolCentre(kind, foot, way), right, 0f, Narrow: local));
        }
        return lights;
    }

    /// <summary>
    /// Whether the car road nearest a pole's foot (within 20 m) is an arterial, by the rule RoadGen placed the poles by
    /// (<c>TileRewriter.IsArterial</c>: a major road or wider than 11 m). No road near: not one.
    /// </summary>
    private static bool Arterial(RoadTile tile, Vector3 foot)
    {
        RoadSegment? best = null;
        float bestD = 20f * 20f;
        foreach (var seg in tile.Segments)
        {
            if (seg.Class > RoadClass.Square || seg.Class is RoadClass.Track or RoadClass.Path) continue;
            var pts = seg.Points;
            for (int i = 0; i + 5 < pts.Length; i += 3)
            {
                float ax = pts[i], az = pts[i + 2], dx = pts[i + 3] - ax, dz = pts[i + 5] - az;
                float len = dx * dx + dz * dz;
                float t = len > 1e-6f ? Math.Clamp(((foot.X - ax) * dx + (foot.Z - az) * dz) / len, 0f, 1f) : 0f;
                float ex = ax + dx * t - foot.X, ez = az + dz * t - foot.Z, d = ex * ex + ez * ez;
                if (d < bestD) { bestD = d; best = seg; }
            }
        }
        return best != null && (best.Class <= RoadClass.Major || best.Width >= 11f);
    }

    private static void Hydrant(List<Part> p)
    {
        // the barrel on its ground flange, the bonnet and its nut, two hose nozzles and the pumper nozzle towards the road
        p.Add(new Part(new Vector3(0, 0.04f, 0), new Vector3(0.34f, 0.08f, 0.34f), HydrantYellow));
        p.Add(new Part(new Vector3(0, 0.38f, 0), new Vector3(0.24f, 0.62f, 0.24f), HydrantYellow));
        p.Add(new Part(new Vector3(0, 0.38f, 0), new Vector3(0.20f, 0.62f, 0.27f), HydrantYellow));
        p.Add(new Part(new Vector3(0, 0.72f, 0), new Vector3(0.28f, 0.06f, 0.28f), HydrantYellow));
        p.Add(new Part(new Vector3(0, 0.77f, 0), new Vector3(0.18f, 0.06f, 0.18f), Cap));
        p.Add(new Part(new Vector3(0, 0.82f, 0), new Vector3(0.05f, 0.05f, 0.05f), Cap));
        foreach (float x in (float[])[-1f, 1f])
            p.Add(new Part(new Vector3(x * 0.16f, 0.52f, 0), new Vector3(0.10f, 0.09f, 0.09f), Cap));
        p.Add(new Part(new Vector3(0, 0.46f, 0.17f), new Vector3(0.14f, 0.14f, 0.10f), Cap));
    }

    private static void Bollard(List<Part> p)
    {
        // a charcoal steel post with a reflective band near its top
        p.Add(new Part(new Vector3(0, 0.5f, 0), new Vector3(0.15f, 1.0f, 0.15f), Charcoal));
        p.Add(new Part(new Vector3(0, 0.85f, 0), new Vector3(0.17f, 0.08f, 0.17f), Reflective));
        p.Add(new Part(new Vector3(0, 1.02f, 0), new Vector3(0.12f, 0.04f, 0.12f), Charcoal));
    }

    private static void BusStop(List<Part> p)
    {
        // a square post, a white plate with a blue band and a bus drawn in blue, on both faces
        p.Add(new Part(new Vector3(0, 1.4f, 0), new Vector3(0.06f, 2.8f, 0.06f), Galvanised));
        p.Add(new Part(new Vector3(0, 2.45f, 0.04f), new Vector3(0.45f, 0.60f, 0.02f), White));
        foreach (float face in (float[])[1f, -1f])
        {
            float z = 0.04f + face * (0.01f + StopFurniture.Layer * 0.5f), over = z + face * StopFurniture.Layer;
            p.Add(new Part(new Vector3(0, 2.68f, z), new Vector3(0.45f, 0.14f, StopFurniture.Layer), TransitBlue));
            // the bus: body, windows strip, wheels
            p.Add(new Part(new Vector3(0, 2.38f, z), new Vector3(0.30f, 0.20f, StopFurniture.Layer), TransitBlue));
            p.Add(new Part(new Vector3(0, 2.42f, over), new Vector3(0.26f, 0.06f, StopFurniture.Layer), White));
            foreach (float x in (float[])[-0.09f, 0.09f])
                p.Add(new Part(new Vector3(x, 2.27f, over), new Vector3(0.05f, 0.05f, StopFurniture.Layer), Charcoal));
        }
    }

    [Showcase("World", "Ontario furniture")]
    public static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        foreach (var piece in Enum.GetValues<OntarioPiece>())
            yield return (piece.ToString(), () => Node(piece));
        // a residential street's line as RoadGen places one (#2242): three poles 35 m apart along x facing the road (+z), wired in turn,
        // a light on the middle one, the crossarms across the line
        yield return ("Pole line", () =>
        {
            const float span = 35f;
            var root = new Node3D { Name = "PoleLine" };
            var props = new List<RoadPointProp>();
            for (int k = 0; k < 3; k++)
            {
                byte v = (byte)((k == 1 ? StreetPieces.WoodPoleLight : StreetPieces.WoodPole) | (k > 0 ? StreetPieces.Wired : 0));
                props.Add(new RoadPointProp(PointPropType.StreetFurniture, v, PropFlags.Solid, k * span, 0, 0, Mathf.Pi, PoleHeight));
                var pole = Node(k == 1 ? OntarioPiece.WoodPoleLight : OntarioPiece.WoodPole);
                pole.Position = new Vector3(k * span, 0, 0);   // heading pi: front +z, right +x (the piece's own frame)
                root.AddChild(pole);
            }
            var wires = new List<Part>();
            WiresBetween(props[0], props[1], wires);
            WiresBetween(props[1], props[2], wires);
            var lines = new MeshInstance3D { Name = "Lines", Mesh = StopFurniture.Build(wires) };
            StopFurniture.Paint(lines);
            root.AddChild(lines);
            return root;
        });
    }
}
