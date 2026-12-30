using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Turns building triangle soups into a single mesh per tile, colouring each triangle by
/// building kind and whether the face is roof or wall. Worker-thread safe: produces plain
/// arrays only.
///
/// <para>
/// Detected <see cref="BuildingTypes"/> override the per-solid kind: every solid of a church is
/// dressed as one, its nave with a single row of tall windows and its tower bare stone under a
/// slate spire, whatever the cadastre match made each of them.
/// </para>
/// </summary>
public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// <see cref="Frames"/> is CUSTOM0, four floats a vertex: the wall's horizontal tangent (x, z),
    /// the storey height in metres, and 0. The facade shader needs the wall's own axes to cast
    /// the fake rooms behind the windows, and the screen-space normal is too jittery for that.
    /// </summary>
    public sealed record MeshData(Vector3[] Vertices, Color[] Colors, Vector2[] Uvs, Vector2[] Uv2s, float[] Frames)
    {
        /// <summary>
        /// Each vertex's building's use and seed for its night windows (#3284, <see cref="NightWindows.Code"/>), CUSTOM3; null: the
        /// shader's old rule throughout.
        /// </summary>
        public float[]? Uses { get; init; }

        /// <summary>Each solid's first triangle in <see cref="TriangleStarts"/> (-1: not drawn in the solids' pass).</summary>
        public int[]? SolidAt { get; init; }

        /// <summary>
        /// The vertex each solid's triangle starts at in the solids' pass (#2777): a row of houses (#2711) cuts its walls at the
        /// houses' joints and writes more vertices than its triangles, so a solid's triangle is not at its count's offset.
        /// </summary>
        public int[]? TriangleStarts { get; init; }

        /// <summary>Where the solids' pass ends: the vertices after it are the roofs' overhangs.</summary>
        public int WallEnd { get; init; }

        /// <summary>
        /// The vertex after the last one triangle <paramref name="triangle"/> of solid <paramref name="building"/> wrote: one
        /// cut into pieces (a row's houses, a ground line's knots, #3382) wrote more than three.
        /// </summary>
        public int TriangleEnd(int building, int triangle)
        {
            if (SolidAt == null || TriangleStarts == null || building < 0 || building >= SolidAt.Length || SolidAt[building] < 0) return -1;
            int at = SolidAt[building] + triangle + 1;
            return at < TriangleStarts.Length ? TriangleStarts[at] : WallEnd;
        }

        /// <summary>The first vertex of triangle <paramref name="triangle"/> of solid <paramref name="building"/>, or -1.</summary>
        public int TriangleAt(int building, int triangle)
        {
            if (SolidAt == null || TriangleStarts == null || building < 0 || building >= SolidAt.Length || SolidAt[building] < 0) return -1;
            int at = SolidAt[building] + triangle;
            return triangle < 0 || at >= TriangleStarts.Length ? -1 : TriangleStarts[at];
        }
    }

    /// <summary>
    /// UV2.y flags read by <c>ps1_building.gdshader</c>: 0 plain, <see cref="SignFlag"/> a garage
    /// sign's light face (lit at night; no mesh sets it since #2422, the shader still reads it), <see cref="GarageWallFlag"/> a garage wall, whose UV is
    /// (metres along, metres above the base) and UV2.x the eave height the painted stripe runs under,
    /// <see cref="BlankWallFlag"/> a wall run too short for a window (bands and plinth only, #742).
    /// </summary>
    public const float SignFlag = 1f, GarageWallFlag = 2f, BlankWallFlag = 3f;

    /// <summary>An estate stairwell's glass (#3145): its own colour by day, lit at night as the windows are.</summary>
    public const float StairGlassFlag = 1.3f;

    /// <summary>
    /// UV2.y of a building whose ground storey is a hall venue's (#1250: a cinema or bowling centre in a
    /// mall or under offices): plain everywhere, but no windows in its first storey.
    /// </summary>
    public const float BlindGroundFlag = 0.25f;

    /// <summary>
    /// UV2.y of a wall run with a semi-basement (#2423): in a town (<see cref="TownBlocks.Town"/>: an old town, a centre or a city's residential streets), where the street falls at least
    /// <see cref="SemiBasementDrop"/> under the lifted ground floor along the run's foot, the plinth under the floor
    /// (facade v &lt; 0) gets a storey of windows of its own over its stone base, as a sloped old town's houses have.
    /// Every other test in the shader reads it as plain (0).
    /// </summary>
    public const float SemiBasementFlag = 0.05f;

    /// <summary>Metres the street falls under the ground floor along a wall run before it gets a semi-basement (#2423).</summary>
    public const float SemiBasementDrop = 1.5f;

    /// <summary>
    /// A castle's wall (#859): UV is (metres along, metres above the wall run's foot), UV2.x the
    /// run's height and CUSTOM0.z its length; UV2.y is <see cref="CastleWallFlag"/>, +1 when its head is
    /// level (not a gable: it gets the corbel table), +2 when its foot is on the ground (within
    /// <see cref="CastleFootReach"/> of the solid's base: it gets the damp foot), + 4 x its dress's
    /// variant (<see cref="CastleRubble"/> to <see cref="CastleTimbered"/>), so 4 to 23.
    /// </summary>
    public const float CastleWallFlag = 4f, CastleFootReach = 1.5f;

    /// <summary>
    /// The building mesh plus a front door on each building. The doors are a few boxes appended
    /// after the facades, with no windows (uv.y &lt; 0), so a tile's buildings and all their doors
    /// stay one surface and one draw call.
    /// </summary>
    /// <param name="detail">The visual style's mesh detail: <see cref="Styles.MeshDetail.High"/> adds the roof overhangs (#1067).</param>
    /// <param name="ground">The tile's terrain: given, a base standing above it gets a footing or a plinth wall down to it.</param>
    /// <param name="ringStride">The stride the tile's ring draws the ground at: the footings follow that ground, not the finer grid <paramref name="ground"/> may be.</param>
    /// <param name="rows">The tile's rows of houses (#2711, <see cref="HouseRows.For"/>): each house of one its own stretch of street wall.</param>
    /// <param name="roads">The tile's roads: the walls' ground line stands on the walked surface where a road or pavement is
    /// blended over the terrain (#3238). Null: the terrain alone.</param>
    public static MeshData? Build(BuildingTile tile, Interiors.DoorSpot[]? doors,
        Styles.MeshDetail detail = Styles.MeshDetail.Low, ChunkGrid? ground = null, int ringStride = 1, HouseRowRule.House[]?[]? rows = null,
        RoadTile? roads = null)
    {
        Core.ShowcaseTrace.Mark();
        var data = Build(tile, detail, doors, ground == null ? null : RingGround(ground, ringStride), rows, roads);
        if (data == null) return null;
        var types = BuildingTypes.For(tile);
        bool castles = types.HasCastles;
        if ((doors == null || doors.Length == 0) && !castles && ground == null) return data;
        // Ontario's porches, dormers and garage doors at the main doors (#2226)
        var ontario = doors is { Length: > 0 } ? OntarioStyles(tile) : null;

        int capacity = (doors?.Length ?? 0) * 120;
        var v = new List<Vector3>(capacity);
        var c = new List<Color>(capacity);
        var f = new List<float>(capacity); // UV2.y flag per vertex
        foreach (var d in doors ?? Array.Empty<Interiors.DoorSpot>())
            // a building site's doors are its office's (#822), drawn with the containers
            if (d.Width > 0 && Drawn(tile.Buildings[d.Index])) AppendDoor(v, c, f, d, KindOf(tile.Buildings[d.Index], types.TypeOf(d.Index)));
        if (ontario != null) AppendOntarioParts(tile, ontario, doors!, v, c, f);
        // a castle's crenellations, oriels, flags and finials, and its ruins' broken walls (#859)
        var ruins = new FacadeSink();
        if (castles) AppendCastles(tile, types, v, c, f, ruins);
        // a base a little above the ground carried down to it; under a lifted wall, its facade's plinth (#2423)
        var faced = new FacadeSink();
        long benchFoot = System.Diagnostics.Stopwatch.GetTimestamp();
        // a faced footing piece takes its wall triangle's dress channel and colour from the main mesh (#2777, #3091), where the
        // solids' pass says that triangle starts
        AppendFootings(tile, types, FootingsForRing(tile, ground, ringStride), v, c, f,
            ontario == null && OntarioStyles(tile) == null ? RingGround(ground, ringStride) : null, faced, new WallFrames(data), roads);

        FootingTicks += System.Diagnostics.Stopwatch.GetTimestamp() - benchFoot;
        // the faced footings join the ruins: both carry facade frames of their own
        ruins.V.AddRange(faced.V); ruins.C.AddRange(faced.C); ruins.Uv.AddRange(faced.Uv);
        ruins.Uv2.AddRange(faced.Uv2); ruins.Frames.AddRange(faced.Frames);
        int n = data.Vertices.Length, r = ruins.V.Count;
        var vertices = new Vector3[n + v.Count + r];
        var colors = new Color[n + v.Count + r];
        var uvs = new Vector2[n + v.Count + r];
        var uv2s = new Vector2[n + v.Count + r];
        var frames = new float[(n + v.Count + r) * 4];
        Array.Copy(data.Vertices, vertices, n);
        Array.Copy(data.Colors, colors, n);
        Array.Copy(data.Uvs, uvs, n);
        Array.Copy(data.Uv2s, uv2s, n);
        Array.Copy(data.Frames, frames, n * 4);
        for (int i = 0; i < v.Count; i++)
        {
            vertices[n + i] = v[i];
            colors[n + i] = c[i];
            uvs[n + i] = new Vector2(0f, -1f);
            uv2s[n + i] = new Vector2(0f, f[i]);
        }
        // the ruins' walls last, with their own facade frames
        int at = n + v.Count;
        ruins.V.CopyTo(vertices, at);
        ruins.C.CopyTo(colors, at);
        ruins.Uv.CopyTo(uvs, at);
        ruins.Uv2.CopyTo(uv2s, at);
        ruins.Frames.CopyTo(frames, at * 4);
        // the buildings' night-window codes carried over (#3284; the leaves' meshes all come through here): the footings, door
        // frames and ruins added keep 0, the old rule
        float[]? uses = null;
        if (data.Uses is { } was)
        {
            uses = new float[vertices.Length];
            Array.Copy(was, uses, Math.Min(n, was.Length));
        }
        return new MeshData(vertices, colors, uvs, uv2s, frames) { Uses = uses };
    }

    /// <summary>
    /// Frame, leaf and a doorstep, in the door's own frame (along the wall, out, up). A garage's
    /// leaf is its shut roll-up door (the live one is <see cref="Interiors.DoorLeaf.CreateRollUp"/>),
    /// its step is flush with the ground a car drives over, and a sign hangs over the opening: a
    /// coloured board with a light face.
    /// </summary>
    private static void AppendDoor(List<Vector3> v, List<Color> c, List<float> f, Interiors.DoorSpot d, BuildingKind kind)
    {
        // the leaf follows the door's own hang (#498): a plain leaf even on a barn or a garage
        var hang = d.Hang;
        var o = d.Outward;
        var t = new Vector3(-o.Z, 0, o.X);
        var at = d.Position;
        float hw = d.Width / 2, h = d.Height;

        Vector3 P(float along, float up, float out_) => at + t * along + Vector3.Up * up + o * out_;
        void Quad(Vector3 a, Vector3 b, Vector3 cc, Vector3 dd, Color col, float flag = 0f)
        {
            // both windings: the building shader culls back faces and a door is seen from outside
            v.Add(a); v.Add(b); v.Add(cc); v.Add(a); v.Add(cc); v.Add(dd);
            v.Add(a); v.Add(cc); v.Add(b); v.Add(a); v.Add(dd); v.Add(cc);
            for (int i = 0; i < 12; i++) c.Add(col);
            for (int i = 0; i < 12; i++) f.Add(flag);
        }
        void Box(float a0, float a1, float u0, float u1, float o0, float o1, Color col)
        {
            var side = col * 0.85f;
            Quad(P(a0, u0, o1), P(a1, u0, o1), P(a1, u1, o1), P(a0, u1, o1), col);   // face
            Quad(P(a0, u1, o0), P(a1, u1, o0), P(a1, u1, o1), P(a0, u1, o1), col);   // top
            Quad(P(a0, u0, o0), P(a0, u1, o0), P(a0, u1, o1), P(a0, u0, o1), side);  // ends
            Quad(P(a1, u0, o0), P(a1, u0, o1), P(a1, u1, o1), P(a1, u1, o0), side);
            Quad(P(a0, u0, o0), P(a1, u0, o0), P(a1, u0, o1), P(a0, u0, o1), side * 0.8f);
        }

        bool glazed = d.Entrance != null;   // an estate's stairwell (#3145)
        var frame = glazed ? EstateEntrance.FrameLinear : BuildingFootprint.DoorFrameColor;
        var leaf = glazed ? EstateEntrance.PaneOnBuilding : BuildingFootprint.DoorLeafColorFor(kind);
        var step = new Color(0.62f, 0.61f, 0.58f).SrgbToLinear();

        Box(-hw - 0.12f, -hw, 0, h + 0.12f, 0, 0.08f, frame);
        Box(hw, hw + 0.12f, 0, h + 0.12f, 0, 0.08f, frame);
        Box(-hw - 0.12f, hw + 0.12f, h, h + 0.12f, 0, 0.08f, frame);
        if (Interiors.DoorLeaf.RollsUp(hang))
        {
            // The shut roll-up door: slats in the leaf's own plane (6 cm out of the facade), the
            // one the building shader drops at every height while the door's portal shows.
            var metal = new Color(0.80f, 0.82f, 0.85f).SrgbToLinear();
            int slats = Mathf.Max(4, Mathf.RoundToInt(h / 0.22f));
            for (int i = 0; i < slats; i++)
            {
                float y1 = h - i * h / slats, y0 = y1 - h / slats, mid = y1 - h / slats * 0.35f;
                Quad(P(-hw, mid, 0.03f), P(hw, mid, 0.03f), P(hw, y1, 0.03f), P(-hw, y1, 0.03f), metal);
                Quad(P(-hw, y0, 0.03f), P(hw, y0, 0.03f), P(hw, mid, 0.03f), P(-hw, mid, 0.03f), metal * 0.8f);
            }
            // A painted lintel band, over the main door as over every bay: what numbers them in a real yard.
            // No board: a board with no word on it read as a shop's blank sign (#2422). A shop's or a bank's
            // name goes up on its own plate (Interiors.BankSigns), a venue's on its signs.
            Box(-hw - 0.2f, hw + 0.2f, h + 0.12f, h + 0.42f, 0, 0.1f, new Color(0.80f, 0.68f, 0.16f).SrgbToLinear());
            // flush with the ground, or a car would hit a kerb
            Box(-hw - 0.2f, hw + 0.2f, -0.3f, 0.01f, 0, 0.45f, step);
            // a garage door of a block of flats reaches the road in front of it (#558)
            if (d.Link.Any) AppendLink(v, c, f, d);
            return;
        }
        Quad(P(-hw, 0, 0.03f), P(hw, 0, 0.03f), P(hw, h, 0.03f), P(-hw, h, 0.03f), leaf, glazed ? StairGlassFlag : 0f);
        if (Interiors.DoorLeaf.SwingsOut(hang))
        {
            // a pair (DoorLeaf.CreateOutward): the seam where they meet, a handle each beside it
            Quad(P(-0.015f, 0, 0.04f), P(0.015f, 0, 0.04f), P(0.015f, h, 0.04f), P(-0.015f, h, 0.04f), leaf * 0.6f);   // 1 cm over the leaf: nearer would z-fight it (#2548)
            foreach (float px in new[] { -hw * 0.15f, hw * 0.15f })
                Box(px - 0.04f, px + 0.04f, 1.0f, 1.08f, 0.03f, 0.08f, BuildingFootprint.DoorHandleColor);
        }
        else if (glazed)
        {
            // the glass's metal frame, 1 cm over it and clear of the step, and a bar to pull (InteriorMeshBuilder.GlazedLeaf)
            foreach (var (a0, a1, u0, u1) in EstateEntrance.LeafFrame(d.Width, h, 0.13f))
                Quad(P(a0, u0, 0.04f), P(a1, u0, 0.04f), P(a1, u1, 0.04f), P(a0, u1, 0.04f), frame);
            float bx = -hw * 0.7f;
            Box(bx - 0.015f, bx + 0.015f, EstateEntrance.HandleLow, EstateEntrance.HandleHigh, 0.045f, 0.08f, EstateEntrance.HandleLinear);
        }
        else
        {
            // handle, on the free edge: the doorway frame's X is -t, and DoorLeaf hinges on its -X jamb
            float hx = -hw * 0.7f;
            Box(hx - 0.04f, hx + 0.04f, 1.0f, 1.08f, 0.03f, 0.08f, BuildingFootprint.DoorHandleColor);
        }
        // a barn's wagon door (#2531): a timber lintel over it, and a stone ramp down from its sill in place of a step
        if (kind == BuildingKind.Agricultural && d.Vehicle && Interiors.DoorLeaf.SwingsOut(hang))
        {
            Box(-hw - 0.35f, hw + 0.35f, h + 0.12f, h + 0.4f, 0, 0.16f, new Color(0.30f, 0.21f, 0.13f).SrgbToLinear());
            foreach (var (a0, a1, u0, u1, o0, o1) in BarnRamp(hw)) Box(a0, a1, u0, u1, o0, o1, step);
            return;
        }
        // a stoop down to the ground in front (#1417), or the doorstep: the cue that says "this is a way in" from across the street
        if (d.Steps > 0)
            foreach (var (a0, a1, u0, u1, o0, o1) in StoopBoxes(d)) Box(a0, a1, u0, u1, o0, o1, step);
        else Box(-hw - 0.2f, hw + 0.2f, -0.3f, 0.12f, 0, 0.45f, step);
    }

    /// <summary>The ramp's run out from a barn door, m, and how far its far end sinks under the sill (into the ground).</summary>
    public const float BarnRampRun = 2.8f, BarnRampDrop = 0.45f;

    /// <summary>
    /// A barn's ramp (#2531, S27) in the door's frame (along, up, out): the cobbled apron a wagon climbs to the threshing
    /// floor, a door and a half wide, in five courses that step down from the sill until the last is under the ground.
    /// Boxes, not a slope: the flat-shaded courses read as laid stone, and a car's wheels ride steps this low.
    /// </summary>
    internal static IEnumerable<(float A0, float A1, float U0, float U1, float O0, float O1)> BarnRamp(float hw)
    {
        const int courses = 5;
        float w = hw + 0.5f, run = BarnRampRun / courses;
        for (int k = 0; k < courses; k++)
        {
            float top = 0.08f - BarnRampDrop * k / (courses - 1);
            yield return (-w, w, -0.6f, top, k * run, (k + 1) * run);
        }
    }

    /// <summary>
    /// Whether a solid is drawn and collided as itself. A building site's (#608) is not: its
    /// surveyed volume is replaced by the half-built shell <c>Construction.SiteShellBuilder</c> draws.
    /// </summary>
    public static bool Drawn(Building b) => b.Kind != BuildingKind.UnderConstruction;

    /// <summary>
    /// Each building as its roof on walls (#1112): its surveyed roof triangles where they are, in its roof colour, and a
    /// wall in its wall colour from its floor up to every outer edge of that roof, no window grid (UV.y &lt; 0). The far
    /// stand-in drawn past <see cref="LodPolicy.BuildingBoxFromM"/>: the building's own outline and
    /// roofline, courtyards and all (a plan box reached across the street of an L or a ring), with a few dozen triangles
    /// where the drawn building has hundreds. Its windows have faded out by then (building.gdshaderinc), so it takes
    /// over unseen. An Ontario tower's (<see cref="OntarioHouses.Tower"/>, #2328) have not: a high-rise reads from
    /// across the city, so its stand-in's walls carry the same facade coordinates and style, and the shader goes on
    /// drawing them.
    /// </summary>
    public static MeshData? BuildProxies(BuildingTile tile)
    {
        var types = BuildingTypes.For(tile);
        var ontario = OntarioStyles(tile);
        // canton, Engadin and altitude per building, from its own place (#2697: a leaf's stand-in tile says nothing of it)
        bool regional = ontario == null && !StreetDressOff, townDress = ontario == null;
        var verts = new List<Vector3>();
        var colors = new List<Color>();
        // an Ontario tower's walls keep their facade (#2328): u metres along, v storeys, its storey count and frame
        var uvs = new List<Vector2>();
        var uv2s = new List<Vector2>();
        var frames = new List<float>();
        var edges = new Dictionary<(long, long), (Vector3 A, Vector3 B, Vector2 Inside, int Count)>();
        // each building's night windows (#3284): its use and seed for the vertices from its first on
        var uses = new List<float>();
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            var b = tile.Buildings[bi];
            if (!Drawn(b) || b.MaxY <= b.MinY + 0.5f) continue;
            string canton = regional ? BuildingPlace.Canton(tile, bi) : "";
            bool engadin = canton.Length > 0 && BuildingPlace.Engadin(tile, bi);
            string townCanton = townDress ? (regional ? canton : BuildingPlace.Canton(tile, bi)) : "";
            float altitude = BuildingPlace.Of(tile, bi).Altitude;
            var (storey, storeyCount) = (0f, 0);
            var type = types.TypeOf(bi);
            var kind = KindOf(b, type);
            var wall = (TownWall(tile, b, kind, type, townCanton) ?? WallColor(kind, b.YearBuilt, type)).SrgbToLinear();
            var roof = RoofColor(kind, type).SrgbToLinear();
            if (ontario?[bi] is { } os && os != OntarioStyle.None)
            {
                wall = OntarioHouses.Wall(os, OntarioSeed(b, bi)).SrgbToLinear();
                roof = OntarioHouses.Roof(os, b.MaxY - b.MinY > 0f && StyleRoofPitched(b), OntarioSeed(b, bi)).SrgbToLinear();
                if (OntarioHouses.Tower(os) && types.PartOf(bi) == BuildingPart.None && types.CastleOf(bi) < 0)
                {
                    (storey, storeyCount) = Storeys(b);
                    if (storeyCount > 0) wall.A = OntarioHouses.Alpha(os);
                }
            }
            // a mountain village's chalet or stone house (#2255), a lowland village's farmhouse or old house (#2529): its
            // timber, stone or render, its roof
            else if (canton.Length > 0 && type == BuildingType.None && types.PartOf(bi) == BuildingPart.None && types.CastleOf(bi) < 0
                && RegionalLooks.Pick(canton, altitude, RegionalLooks.PlaceOf(tile, b), b, StyleRoofPitched(b), BuildingPlace.Seed(tile, bi), out _, engadin, tile, bi) is var look
                and not RegionalLook.None)
            {
                wall = ApplyAge(RegionalLooks.Wall(look, BuildingPlace.Seed(tile, bi)), b.YearBuilt).SrgbToLinear();
                roof = RegionalLooks.Roof(look, b.YearBuilt).SrgbToLinear();
            }
            // a lowland barn (#2531): its region's boards under old red tiles
            else if (canton.Length > 0 && type == BuildingType.None && types.PartOf(bi) == BuildingPart.None && types.CastleOf(bi) < 0
                && RegionalLooks.LowlandBarn(RegionalLooks.PlaceOf(tile, b), b, StyleRoofPitched(b)))
            {
                wall = ApplyAge(RegionalLooks.LowlandWall(canton, BuildingPlace.Seed(tile, bi)), b.YearBuilt).SrgbToLinear();
                roof = RegionalLooks.LowlandRoof(BuildingPlace.Seed(tile, bi)).SrgbToLinear();
            }
            // a large office block or hall, and a large flat roof (#2970), as the near mesh has them
            bool swissPlain = ontario == null && type == BuildingType.None && types.PartOf(bi) == BuildingPart.None && types.CastleOf(bi) < 0;
            var (farPlan, farFlat) = swissPlain ? RoofAreas(b) : default;
            bool gravel = swissPlain && LargeBuildings.Gravel(kind, farFlat);
            var farLarge = swissPlain ? LargeBuildings.Of(LargeKind(tile, b, kind), b.YearBuilt, b.Floors, b.MaxY - b.MinY, farPlan, farFlat) : LargeLook.None;
            if (swissPlain && StyleOf(farLarge) is var office and not OntarioStyle.None)
            {
                (storey, storeyCount) = Storeys(b);
                if (storeyCount > 0) wall.A = OntarioHouses.Alpha(office);
            }
            float farUse = types.PartOf(bi) == BuildingPart.None && types.CastleOf(bi) < 0 && type == BuildingType.None
                ? NightWindows.Code(NightWindows.Of(kind, farLarge), NightWindows.Seed(b)) : 0f;
            float bottom = b.MinY;
            // the roof: every triangle with an area seen from above that is not the floor
            edges.Clear();
            var t = b.Triangles;
            for (int i = 0; i < b.ShellCount * 9; i += 9)
            {
                var p0 = new Vector3(t[i], t[i + 1], t[i + 2]);
                var p1 = new Vector3(t[i + 3], t[i + 4], t[i + 5]);
                var p2 = new Vector3(t[i + 6], t[i + 7], t[i + 8]);
                if (MathF.Abs((p1.X - p0.X) * (p2.Z - p0.Z) - (p1.Z - p0.Z) * (p2.X - p0.X)) < 0.01f) continue;   // a wall, edge-on from above
                if ((p0.Y + p1.Y + p2.Y) / 3f < bottom + 1f) continue;   // the floor
                ProxyTriangle(verts, colors, p0, p1, p2, gravel && FlatRoof(p0, p1, p2, b.MinY) ? GravelRoof.SrgbToLinear() : roof);
                ProxyPlain(uvs, uv2s, frames, 3);
                var inside = new Vector2((p0.X + p1.X + p2.X) / 3f, (p0.Z + p1.Z + p2.Z) / 3f);
                Edge(edges, p0, p1, inside);
                Edge(edges, p1, p2, inside);
                Edge(edges, p2, p0, inside);
            }
            // the walls: under each roof edge no other roof triangle shares, the outline of the plan
            foreach (var (a, c, inside, count) in edges.Values)
            {
                if (count != 1) continue;
                var outward = new Vector3((a.X + c.X) / 2f - inside.X, 0f, (a.Z + c.Z) / 2f - inside.Y);
                ProxyQuad(verts, colors, a with { Y = bottom }, c with { Y = bottom }, c, a, outward, wall);
                if (storeyCount == 0) { ProxyPlain(uvs, uv2s, frames, 6); continue; }
                // a tower's wall: the facade the near mesh draws, measured along this edge from its end a
                var along = new Vector3(c.X - a.X, 0f, c.Z - a.Z).Normalized();
                for (int k = verts.Count - 6; k < verts.Count; k++)
                {
                    var p = verts[k];
                    uvs.Add(new Vector2((p - a).Dot(along), (p.Y - b.FloorY) / storey));
                    uv2s.Add(new Vector2(storeyCount, 0f));
                    frames.Add(along.X);
                    frames.Add(along.Z);
                    frames.Add(storey);
                    frames.Add(0f);
                }
            }
            while (uses.Count < verts.Count) uses.Add(farUse);
        }
        if (verts.Count == 0) return null;
        return new MeshData(verts.ToArray(), colors.ToArray(), uvs.ToArray(), uv2s.ToArray(), frames.ToArray()) { Uses = uses.ToArray() };
    }

    /// <summary>A far stand-in's vertices with no window grid (UV.y &lt; 0, no storeys, no frame).</summary>
    private static void ProxyPlain(List<Vector2> uvs, List<Vector2> uv2s, List<float> frames, int count)
    {
        for (int k = 0; k < count; k++)
        {
            uvs.Add(new Vector2(0f, -1f));
            uv2s.Add(Vector2.Zero);
            for (int i = 0; i < 4; i++) frames.Add(0f);
        }
    }

    /// <summary>A roof edge, counted under its two ends welded to 5 cm in plan, whichever way round it runs.</summary>
    private static void Edge(Dictionary<(long, long), (Vector3 A, Vector3 B, Vector2 Inside, int Count)> edges,
        Vector3 a, Vector3 b, Vector2 inside)
    {
        long ka = (long)MathF.Round(a.X * 20f) * 1_000_000 + (long)MathF.Round(a.Z * 20f);
        long kb = (long)MathF.Round(b.X * 20f) * 1_000_000 + (long)MathF.Round(b.Z * 20f);
        if (ka == kb) return;
        var key = ka < kb ? (ka, kb) : (kb, ka);
        edges[key] = edges.TryGetValue(key, out var e) ? e with { Count = e.Count + 1 } : (a, b, inside, 1);
    }

    /// <summary>A triangle wound to face up (Godot culls the back).</summary>
    private static void ProxyTriangle(List<Vector3> verts, List<Color> colors, Vector3 a, Vector3 b, Vector3 c, Color color)
    {
        if ((b - a).Cross(c - a).Y > 0f) { verts.Add(a); verts.Add(c); verts.Add(b); }
        else { verts.Add(a); verts.Add(b); verts.Add(c); }
        for (int i = 0; i < 3; i++) colors.Add(color);
    }

    /// <summary>A quad as two triangles wound so their front faces <paramref name="outward"/> (Godot culls the back).</summary>
    private static void ProxyQuad(List<Vector3> verts, List<Color> colors, Vector3 a, Vector3 b, Vector3 c, Vector3 d,
        Vector3 outward, Color color)
    {
        // Godot's front face is clockwise seen from in front: the right-hand normal then points away from the viewer
        bool flip = (b - a).Cross(c - a).Dot(outward) > 0f;
        if (flip) { verts.Add(a); verts.Add(c); verts.Add(b); verts.Add(a); verts.Add(d); verts.Add(c); }
        else { verts.Add(a); verts.Add(b); verts.Add(c); verts.Add(a); verts.Add(c); verts.Add(d); }
        for (int i = 0; i < 6; i++) colors.Add(color);
    }

    /// <summary>
    /// The tile's solids as one mesh. <see cref="Styles.MeshDetail.High"/> (Cartoon and the styles
    /// above it) carries every pitched roof past its walls (<see cref="RoofOverhangs"/>, #1067);
    /// Low (PS1) draws the surveyed solid alone. Collision is the solid either way. High also hangs balconies on the
    /// facades (#2255, <c>PlanBalconies</c>),
    /// clear of <paramref name="doors"/>' signs.
    /// </summary>
    /// <param name="ground">The ground the ring draws: given, a sloped town street's wall runs get their semi-basements (#2423).</param>
    public static MeshData? Build(BuildingTile tile, Styles.MeshDetail detail = Styles.MeshDetail.Low, DoorSpot[]? doors = null,
        ChunkGrid? ground = null, HouseRowRule.House[]?[]? rows = null, RoadTile? roads = null)
    {
        var types = BuildingTypes.For(tile);
        // Ontario's catalogue (#2226): each building's style, null outside it (Switzerland: nothing changes)
        var ontario = OntarioStyles(tile);
        // a ruin is drawn as its broken walls (AppendRuin), not as its surveyed solid
        var rebuilt = new bool[tile.Buildings.Count];
        bool anyRuin = false;
        for (int bi = 0; types.HasCastles && bi < tile.Buildings.Count; bi++)
            anyRuin |= rebuilt[bi] = RebuiltRuin(tile, types, bi);
        int triangles = 0;
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
            if (Drawn(tile.Buildings[bi]) && !rebuilt[bi]) triangles += tile.Buildings[bi].TriangleCount;
        if (triangles == 0 && !anyRuin) return null;

        var vertices = new Vector3[triangles * 3];
        var colors = new Color[triangles * 3];
        // uv.x = metres along the facade, uv.y = storey coordinate (<0 disables windows)
        var uvs = new Vector2[triangles * 3];
        // uv2.x = number of whole storeys in the wall, so the shader can stop the window
        // grid at the wall plate instead of letting the roof slice the top row
        var uv2s = new Vector2[triangles * 3];
        var frames = new float[triangles * 3 * 4];
        // the vertices the triangles still to come take (a row's split walls write more than their own, #2711)
        int left = triangles * 3;
        // each pitched roof plane's lowest and highest point up its slope (eave and ridge, metres)
        var roofSpans = new Dictionary<(int, int, int, int), (float Min, float Max)>();
        // each solid's roof faces, read once for its tiles, its overhangs and its neighbours' (#3484)
        var planesOf = new RoofPlanes?[tile.Buildings.Count];
        // a spire's faces are steep enough to count as wall; above the eave they are roof
        float SpireFrom(int i) => types.PartOf(i) == BuildingPart.Tower ? (types.Boxes[i]?.Eave ?? tile.Buildings[i].MaxY) + 0.3f : float.MaxValue;
        RoofPlanes PlanesOf(int i)
        {
            if (planesOf[i] is { } read) return read;
            planesOf[i] = read = new RoofPlanes();
            read.Read(tile.Buildings[i], SpireFrom(i));
            return read;
        }
        var runs = new List<WallRun>();
        // the ground under each dressed wall's corners (#2777), the walked surface where it is higher (#3238), a solid's at a time
        var line = ground != null ? new GroundLine(ground, roads) : null;
        int v = 0;
        // where each solid's triangles start (#2777: a row's cut walls write more vertices than their triangles)
        var solidAt = new int[tile.Buildings.Count];
        Array.Fill(solidAt, -1);
        var triangleStarts = new int[triangles];
        int triangleAt = 0;
        // High: the overhangs, appended after the solids; the tile's roofs from above, built on first need
        var overhangs = detail == Styles.MeshDetail.High ? new FacadeSink() : null;
        RoofCover? cover = null;
        // the mountain villages' chalets and stone houses (#2255): canton, Engadin (#2533) and altitude per building, from its
        // own place (#2697: a leaf's stand-in tile says nothing of it)
        bool regional = ontario == null && !StreetDressOff, townDress = ontario == null;

        int benchBi = -1; long benchAt = 0;
        // each building's night windows (#3284): its first vertex in the solids and in the overhangs, its use and seed
        var useMarks = new List<(int V, int Sink, float Code)>();
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            if (BenchTicks != null)
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (benchBi >= 0) BenchTicks[benchBi] += now - benchAt;
                benchBi = bi; benchAt = now;
            }
            var b = tile.Buildings[bi];
            if (!Drawn(b) || rebuilt[bi]) continue;
            line?.Cache.Clear();
            solidAt[bi] = triangleAt;
            triangleAt += b.TriangleCount;
            useMarks.Add((v, overhangs?.V.Count ?? 0, 0f));
            string canton = regional ? BuildingPlace.Canton(tile, bi) : "";
            bool engadin = canton.Length > 0 && BuildingPlace.Engadin(tile, bi);
            string townCanton = townDress ? (regional ? canton : BuildingPlace.Canton(tile, bi)) : "";
            float altitude = BuildingPlace.Of(tile, bi).Altitude;
            var part = types.PartOf(bi);
            var type = types.TypeOf(bi);
            var kind = KindOf(b, type);
            // a housing-estate block (#2675) is flats, whatever record named its solid (the Lignon snake's a shopping centre)
            bool estate = b.Estate != EstateRule.Form.None && !StreetDressOff && part == BuildingPart.None && type == BuildingType.None;
            if (estate) kind = BuildingKind.Apartment;
            // a castle's solid (#859), unless it is a church's nave or tower: dressed stone, no flats
            int castleOf = part == BuildingPart.None ? types.CastleOf(bi) : -1;
            bool castle = castleOf >= 0;
            var dress = castle ? DressOf(castleOf, b, types.Boxes[bi]) : default;
            var wall = (castle ? dress.Wall : WallColor(kind, b.YearBuilt, type)).SrgbToLinear();
            // a castle's shutter paint rides in the wall colour's alpha, which nothing else reads
            if (castle) wall.A = dress.Paint;
            var roof = (castle ? dress.Roof : RoofColor(kind, type)).SrgbToLinear();
            // an Ontario building's dress: its colours, and its facade code in the wall's alpha for the shader
            var style = !castle && part == BuildingPart.None && ontario != null ? ontario[bi] : OntarioStyle.None;
            if (style != OntarioStyle.None)
            {
                uint oseed = OntarioSeed(b, bi);
                wall = OntarioHouses.Wall(style, oseed).SrgbToLinear();
                wall.A = OntarioHouses.Alpha(style);
                roof = OntarioHouses.Roof(style, StyleRoofPitched(b), oseed).SrgbToLinear();
            }
            // a large office block or hall by its use and size (#2970): the shader's ribbons or curtain wall, or no windows
            var large = LargeLook.None;
            bool gravel = false;
            if (ontario == null && !castle && part == BuildingPart.None && type == BuildingType.None)
            {
                var (planArea, level) = RoofAreas(b);
                large = LargeBuildings.Of(LargeKind(tile, b, kind), b.YearBuilt, b.Floors, b.MaxY - b.MinY, planArea, level);
                gravel = LargeBuildings.Gravel(kind, level);
                style = StyleOf(large);
                if (style != OntarioStyle.None) wall.A = OntarioHouses.Alpha(style);
            }
            // a church, a castle and a typed building keep their own windows' rule
            if (!castle && part == BuildingPart.None && type == BuildingType.None)
                useMarks[^1] = useMarks[^1] with { Code = NightWindows.Code(NightWindows.Of(kind, large), NightWindows.Seed(b)) };
            // a town building's render by its region and era (#2460, S22)
            if (!castle && style == OntarioStyle.None && part == BuildingPart.None && TownWall(tile, b, kind, type, townCanton) is { } town)
                wall = town.SrgbToLinear();
            var (storey, storeyCount) = part switch
            {
                // facade v in metres; the slits, windows and corbels are the shader's, per wall run
                _ when castle => (1f, 0),
                // one tall storey: the shader's window row becomes a church window
                BuildingPart.Nave => (Math.Max(3f, (types.Boxes[bi]?.Eave ?? b.MaxY) - b.MinY), 1),
                // a tower's few openings are not a grid of flats
                BuildingPart.Tower => (0f, 0),
                // a big-box store has no windows at all, whatever kind the cadastre calls it: a
                // grid of flats painted across 200 m of blue sheet is the one thing that would
                // stop it reading as an IKEA (#501)
                _ when type == BuildingType.Ikea => (0f, 0),
                _ when large == LargeLook.Hall => (0f, 0),
                // a bowling centre or a cinema that is its whole building (#1235, #1238) is a blind box:
                // lanes and auditoriums have no windows
                _ when Venues.Planned(Venues.HallOf(types, bi)) && Venues.WholeBuilding(b) => (0f, 0),
                _ => Storeys(b),
            };
            float spireFrom = SpireFrom(bi);
            var uv2 = new Vector2(storeyCount, 0f);
            if (storeyCount > 0 && part == BuildingPart.None && Venues.Planned(Venues.HallOf(types, bi))) uv2.Y = BlindGroundFlag;
            if (b.Kind == BuildingKind.Garage && !castle && !estate)
            {
                // the painted stripe runs under the eave; a flat-roofed garage has its eave near
                // the top, a pitched one lower down (same 0.78 split Storeys uses)
                float wallHeight = b.MaxY - b.MinY;
                uv2 = new Vector2(Mathf.Max(wallHeight * 0.78f, Mathf.Min(wallHeight - 0.1f, 4f)), GarageWallFlag);
                storey = 1f; // facade v in metres
            }
            // the window grid's frame on each wall triangle: its wall run's outward axis, and
            // the column grid fitted to the run's ends
            if (storey > 0f) WallRuns(b, spireFrom, runs);
            // a sloped town street's semi-basements (#2423): the wall runs whose foot falls far under the lifted floor
            var semi = storey > 0f && !castle && uv2.Y == 0f && ground != null && b.FloorLift > 0f && part == BuildingPart.None
                && TownBlocks.Town(RegionalLooks.PlaceOf(tile, b))
                ? SemiBasements(tile, b, spireFrom, runs, ground, b.FloorY, SemiBasementDrop) : null;
            // a dressed base (#2777): outside a town where the ground falls 3 m under the floor, the wall's own material; never
            // under a solid's own semi-basement windows, which stay as they are
            bool plainFacade = !castle && part == BuildingPart.None && type == BuildingType.None && ontario == null && uv2.Y == 0f;
            bool dressedFoot = storey > 0f && ground != null && plainFacade && DressFoot(tile, b, spireFrom, runs, ground, semi != null);
            // a town block's dress by its era (#2459): the shader's string course, surrounds and quoins, the cornice
            var relief = !ReliefOff && storey > 0f && !castle && uv2.Y == 0f && part == BuildingPart.None && type == BuildingType.None
                && style == OntarioStyle.None && storeyCount >= 2 && b.Kind != BuildingKind.Garage
                ? TownBlocks.DressOf(b.YearBuilt, kind, RegionalLooks.PlaceOf(tile, b)) : FacadeDress.None;
            // a housing-estate block's balcony bands or loggias (#2675): drawn by the shader on its walls, no triangle of their own
            if (estate && !ReliefOff && storey > 0f && storeyCount >= 2) relief = EstateDress(b);

            // first pass: where each pitched roof plane starts and ends up its slope, so every
            // triangle of it measures from the same eave
            roofSpans.Clear();
            var roofPlanes = PlanesOf(bi);
            // and the building's long axis (its longest level wall edge) and how much flat roof
            // it has: a large one carries solar panels in rows along that axis
            var axis = Vector3.Right;
            float axisLen = 0f, flatArea = 0f;
            for (int t = 0; t < b.ShellCount; t++)
            {
                var (a, c, d) = b.Tri(t);
                if (!IsRoof(a, c, d, spireFrom))
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var e = (k == 0 ? c - a : k == 1 ? d - c : a - d);
                        float l = new Vector2(e.X, e.Z).Length();
                        if (l > axisLen && Mathf.Abs(e.Y) < 0.2f * l)
                        {
                            axisLen = l;
                            axis = new Vector3(e.X, 0f, e.Z) / l;
                        }
                    }
                    continue;
                }
                if (FlatRoof(a, c, d, b.MinY)) flatArea += 0.5f * (c - a).Cross(d - a).Length();
                if (!roofPlanes.Of(t, out var face)) continue;
                var (up, key) = (face.UpSlope, face.Key);
                float s0 = Mathf.Min(a.Dot(up), Mathf.Min(c.Dot(up), d.Dot(up)));
                float s1 = Mathf.Max(a.Dot(up), Mathf.Max(c.Dot(up), d.Dot(up)));
                roofSpans[key] = roofSpans.TryGetValue(key, out var span)
                    ? (Mathf.Min(span.Min, s0), Mathf.Max(span.Max, s1)) : (s0, s1);
            }
            // a mountain village's chalet or Ticino stone house (#2255): its colours, and its look in the wall's alpha
            var look = RegionalLook.None;
            var balconyLook = RegionalLook.None;
            bool lowland = false;
            // a Swiss building's regional choices from its Earth id, the same in the flat world and on any leaf (#2697)
            uint seed = canton.Length > 0 ? BuildingPlace.Seed(tile, bi) : OntarioSeed(b, bi);
            if (canton.Length > 0 && !castle && part == BuildingPart.None && type == BuildingType.None && style == OntarioStyle.None)
            {
                var settlement = RegionalLooks.PlaceOf(tile, b);
                look = RegionalLooks.Pick(canton, altitude, settlement, b, roofSpans.Count > 0, seed, out var place, engadin, tile, bi);
                balconyLook = RegionalLooks.BalconyLook(place, look, b, roofSpans.Count > 0);
                // below the mountains a farm building is a lowland barn (#2531): the mountain barn's boards and stone
                // stable in the shader, its own region's timber and a tiled roof here
                lowland = place == RegionalLook.None && look == RegionalLook.None && RegionalLooks.LowlandBarn(settlement, b, roofSpans.Count > 0);
                if (lowland) look = RegionalLook.Barn;
                // an Engadin house (#2533) wears its own render and sgraffito, not a town block's dress: S1 reads Guarda's
                // dense core as a town, and the dress would take the wall frame
                // so does every look of the dress channel: a Valais valley core's stone (#2572), read as a town's too
                if (RegionalLooks.Dressed(look)) relief = FacadeDress.None;
            }
            // a farm building's look (#2283) is drawn on a facade in metres, like a garage's: Storeys gives a barn none
            if (look is RegionalLook.Granary or RegionalLook.Barn or RegionalLook.Rustico && storey <= 0f)
            {
                storey = 1f;
                storeyCount = Math.Max(1, (int)(b.MaxY - b.MinY));
                uv2 = new Vector2(storeyCount, 0f);
                WallRuns(b, spireFrom, runs);
            }
            // a lowland farmhouse's dwelling and barn under one roof (#2529): where along its axis the one ends
            VillageHouses.FarmSplit? farm = null;
            if (VillageHouses.Farmhouse(look))
            {
                // along the footprint's longer side (the roof's ridge), as the farmhouse rule measured it
                var (ridge, _, _) = VillageHouses.Extent(b);
                float a0 = float.MaxValue, a1 = float.MinValue;
                for (int i = 0; i + 2 < b.Triangles.Length; i += 3)
                {
                    float at = b.Triangles[i] * ridge.X + b.Triangles[i + 2] * ridge.Z;
                    a0 = Mathf.Min(a0, at); a1 = Mathf.Max(a1, at);
                }
                float? door = null;
                foreach (var d in doors ?? Array.Empty<DoorSpot>())
                    if (d.Index == bi) { door = d.Position.X * ridge.X + d.Position.Z * ridge.Z; break; }
                farm = VillageHouses.Split(ridge, a0, a1, door);
            }
            if (look != RegionalLook.None)
            {
                wall = ApplyAge(lowland ? RegionalLooks.LowlandWall(canton, seed) : RegionalLooks.Wall(look, seed), b.YearBuilt).SrgbToLinear();
                wall.A = RegionalLooks.Alpha(look);
                roof = (lowland ? RegionalLooks.LowlandRoof(seed) : RegionalLooks.Roof(look, b.YearBuilt)).SrgbToLinear();
                roof.A = !lowland && RegionalLooks.StoneRoof(look, b.YearBuilt) ? RegionalLooks.StoneRoofAlpha : 1f;
            }
            // a Swiss block's or house's blinds since 1930 (#3253): a plain wall's, in its dress channel; the shader draws them
            var blinds = ontario == null && storey > 0f && storeyCount > 0 && !castle && part == BuildingPart.None && type == BuildingType.None
                && style == OntarioStyle.None && look == RegionalLook.None && uv2.Y == 0f && b.Kind != BuildingKind.Garage
                ? WindowBlinds.Of(b.YearBuilt, kind, RegionalLooks.PlaceOf(tile, b), estate) : WindowBlinds.From.None;
            // a house with windows carries its own number in its colour (#3089); an Ontario one's colour is its own already
            if (storey > 0f && storeyCount > 0 && !castle && style == OntarioStyle.None && type != BuildingType.Ikea)
                wall = FacadeColours.Own(wall, BuildingPlace.Seed(tile, bi));
            // a row of houses drawn as one solid (#2711): its street walls a stretch per house; a plain town or village wall only
            var row = rows != null && bi < rows.Length && rows[bi] is { } houses && storey > 0f && !castle && part == BuildingPart.None
                && type == BuildingType.None && style == OntarioStyle.None && look == RegionalLook.None && uv2.Y == 0f
                && b.Kind != BuildingKind.Garage && !estate   // an estate block is one design, never cut into houses (#2675)
                ? PlanRow(tile, bi, b, houses, runs, spireFrom, kind, townCanton, wall) : null;
            var bluntEnds = relief == FacadeDress.Historic ? BluntEnds(b, runs) : null;
            Func<float, float>? rowDress = row == null ? null : len => TownBlocks.DressFrame(relief, len, blinds);
            if (overhangs != null && row != null) AppendRowJoints(row, b, runs, spireFrom, types.Boxes[bi]?.Eave ?? b.MaxY, overhangs);
            // High: the pitched roofs carried past the walls; each plane's tile courses (and its
            // gutter) then measure from the overhang's edge. A castle, a tower's spire and a
            // brand's box keep their own outline.
            if (overhangs != null && roofSpans.Count > 0 && !castle && part != BuildingPart.Tower && type != BuildingType.Ikea)
            {
                long p0 = Prof.Now;
                cover ??= new RoofCover(tile, i => Drawn(tile.Buildings[i]) && !rebuilt[i], PlanesOf);
                long p1 = Prof.Now;
                var strips = RoofOverhangs.Plan(b, bi, (lowland ? RegionalLooks.LowlandReach : RegionalLooks.Reach(look)) ?? RoofOverhangs.For(kind), cover, roofPlanes);
                long p2 = Prof.Now;
                AppendOverhangs(strips, roofSpans, roof, wall, kind, overhangs);
                Prof.Add(ref Prof.Cover, p0, p1); Prof.Add(ref Prof.Overhangs, p1, p2); Prof.Add(ref Prof.OverhangAppend, p2, Prof.Now);
            }
            // High: balconies, French rails and flower boxes by the building's era and look (#2255)
            if (overhangs != null && !StreetDressOff && storey > 0f && storeyCount >= 2 && !castle && part == BuildingPart.None
                && type == BuildingType.None && style == OntarioStyle.None && uv2.Y == 0f
                && !VillageHouses.Farmhouse(look)   // no flower boxes on a barn's boards (#2529)
                && !estate)                         // an estate block's bands and loggias are its dress, in the shader (#2675)
            {
                var balconies = Balconies.StyleOf(b, balconyLook, roofSpans.Count > 0, seed, storeyCount, look);
                if (balconies.Kind != Balconies.BalconyKind.None)
                {
                    long p0 = Prof.Now;
                    cover ??= new RoofCover(tile, i => Drawn(tile.Buildings[i]) && !rebuilt[i], PlanesOf);
                    long p1 = Prof.Now;
                    // a row's split walls have each house's own columns: no balcony planned on the solid's grid there
                    var planned = PlanBalconies(b, bi, balconies, storey, storeyCount, row == null ? runs : RowFree(runs, row), cover, doors);
                    long p2 = Prof.Now;
                    AppendBalconies(planned, balconies, seed, overhangs);
                    Prof.Add(ref Prof.Cover, p0, p1); Prof.Add(ref Prof.BalconyPlan, p1, p2); Prof.Add(ref Prof.BalconyAppend, p2, Prof.Now);
                }
            }
            // High: a town block's cornice along its flat roofs' open edges (#2459)
            if (overhangs != null && !StreetDressOff && relief != FacadeDress.None)
            {
                cover ??= new RoofCover(tile, i => Drawn(tile.Buildings[i]) && !rebuilt[i], PlanesOf);
                AppendCornices(b, bi, relief, wall, cover, overhangs);
            }
            // High: a Valais granary's posts and stone slabs under its log box (#2283)
            if (overhangs != null && look == RegionalLook.Granary) AppendGranary(b, overhangs);
            // High: an Engadin house's oriel over its door, on about half of them (#2544)
            if (overhangs != null && OrielOf(look, b.YearBuilt, bi, seed, doors) is var (orielAt, orielOut))
                AppendOriel(orielAt, orielOut, storey > 1.5f ? storey : 2.9f, wall, roof, overhangs);
            // High: a housing-estate block's canopies over its doors and its plinth (#2675)
            if (overhangs != null && estate && storey > 0f) AppendEstate(tile, b, bi, doors, runs, semi, ground, storey, storeyCount, overhangs);
            // the flat roof's extent in the axis frame (along, across); the profile's share of large flat
            // roofs have panels (most in Switzerland, few in Ontario: #2778), a church never
            var across = new Vector3(-axis.Z, 0f, axis.X);
            bool solar = flatArea >= SolarRoofArea && part == BuildingPart.None && !castle
                && RulesProfile.Of(tile.Profile).SolarRoofs.Carries(bi, tile.Buildings.Count);
            Vector2 flatMin = new(float.MaxValue, float.MaxValue), flatMax = new(float.MinValue, float.MinValue);
            for (int t = 0; solar && t < b.ShellCount; t++)
            {
                var (a, c, d) = b.Tri(t);
                if (!IsRoof(a, c, d, spireFrom) || !FlatRoof(a, c, d, b.MinY)) continue;
                for (int k = 0; k < 3; k++)
                {
                    var p = k == 0 ? a : k == 1 ? c : d;
                    var q = new Vector2(p.Dot(axis), p.Dot(across));
                    flatMin = flatMin.Min(q);
                    flatMax = flatMax.Max(q);
                }
            }

            for (int t = 0; t < b.TriangleCount; t++)
            {
                triangleStarts[solidAt[bi] + t] = v;
                var (a, c, d) = b.Tri(t);
                left -= 3;

                // a street's passage through it (#3056): plain masonry in its own wall's colour, the ceiling darker
                if (t >= b.ShellCount)
                {
                    var plain = Mathf.Abs((c - a).Cross(d - a).Normalized().Y) > 0.5f ? new Color(wall.R * 0.6f, wall.G * 0.6f, wall.B * 0.6f) : wall;
                    foreach (var p in new[] { a, c, d }) { vertices[v] = p; colors[v] = plain; uvs[v] = new Vector2(0f, -1f); uv2s[v++] = new Vector2(0f, FootingFlag); }
                    continue;
                }

                var normal = (c - a).Cross(d - a);
                bool isRoof = IsRoof(a, c, d, spireFrom);
                var color = !isRoof ? wall : gravel && FlatRoof(a, c, d, b.MinY) ? GravelRoof.SrgbToLinear() : roof;

                // A pitched roof's own frame (#683): CUSTOM0 = the unit up-slope vector and 1,
                // UV = (metres along the eave, -1: still no windows), UV2 = (metres up the slope
                // from the eave, the eave-to-ridge length), for the shader's tile courses.
                if (isRoof && roofPlanes.Of(t, out var face))
                {
                    var upSlope = face.UpSlope;
                    var (eave, ridge) = roofSpans[face.Key];
                    var alongEave = new Vector3(-upSlope.Z, 0f, upSlope.X).Normalized();
                    for (int k = 0; k < 3; k++)
                    {
                        var p = k == 0 ? a : k == 1 ? c : d;
                        int f = v * 4;
                        frames[f] = upSlope.X;
                        frames[f + 1] = upSlope.Y;
                        frames[f + 2] = upSlope.Z;
                        frames[f + 3] = 1f;
                        vertices[v] = p; colors[v] = color;
                        uvs[v] = new Vector2(p.Dot(alongEave), -1f);
                        uv2s[v++] = new Vector2(p.Dot(upSlope) - eave, ridge - eave);
                    }
                    continue;
                }

                // A large flat roof's solar field: CUSTOM0 = (its extent along the axis, across
                // it, the across direction's angle atan2(z, x), 2), UV = (metres along from its edge,
                // -1), UV2 = (metres across from its edge, 0). The panels are the shader's.
                if (solar && isRoof && FlatRoof(a, c, d, b.MinY))
                {
                    var extent = flatMax - flatMin;
                    for (int k = 0; k < 3; k++)
                    {
                        var p = k == 0 ? a : k == 1 ? c : d;
                        int f = v * 4;
                        frames[f] = extent.X;
                        frames[f + 1] = extent.Y;
                        frames[f + 2] = Mathf.Atan2(across.Z, across.X);
                        frames[f + 3] = 2f;
                        vertices[v] = p; colors[v] = color;
                        uvs[v] = new Vector2(p.Dot(axis) - flatMin.X, -1f);
                        uv2s[v++] = new Vector2(p.Dot(across) - flatMin.Y, 0f);
                    }
                    continue;
                }

                // Facade coordinates are baked here rather than derived in the shader:
                // the fragment normal comes from screen-space derivatives and jitters,
                // which turned the window grid into speckle. Every triangle of a wall run
                // shares the run's axis and grid, so u stays continuous across the wall and
                // whatever way the TIN wound each triangle (#742).
                Vector2 uvA, uvB, uvC;
                var tangent = Vector3.Zero;
                var triUv2 = uv2;
                if (isRoof || storey <= 0f)
                {
                    uvA = uvB = uvC = new Vector2(0f, -1f);
                }
                else
                {
                    var run = runs[t];
                    tangent = run.Tangent;
                    // a castle wall measures from its own run: v metres above the run's foot, UV2 =
                    // (the run's height, the flag saying whether its head is level)
                    float baseY = castle ? run.Bottom : b.FloorY;   // under the lifted floor v < 0: a plain plinth (#2271)
                    uvA = FacadeUv(a, run, baseY, storey);
                    uvB = FacadeUv(c, run, baseY, storey);
                    uvC = FacadeUv(d, run, baseY, storey);
                    if (castle) triUv2 = new Vector2(run.Top - run.Bottom, CastleWallFlag + 4f * dress.Variant
                        + (run.Level ? 1f : 0f) + (run.Bottom < b.MinY + CastleFootReach ? 2f : 0f));
                    // too short for one window: the wall's bands and plinth, no glass
                    else if (run.Scale == 0f && uv2.Y == 0f) triUv2 = new Vector2(uv2.X, BlankWallFlag);
                    else if (semi != null && semi.Contains((run.Tangent.X, run.Tangent.Z, run.Start))) triUv2 = new Vector2(uv2.X, SemiBasementFlag);
                    else if (dressedFoot && uv2.Y == 0f) triUv2 = new Vector2(uv2.X, DressedFootFlag);
                }
                // a row house's stretch of it (#2711): the triangle cut at the houses' joints, each piece its house's look
                if (row != null && !isRoof && storey > 0f && AppendRowPieces(row, runs[t], a, c, d, b.FloorY, storey, triUv2, wall,
                        rowDress!, left, ref vertices, ref colors, ref uvs, ref uv2s, ref frames, ref v))
                    continue;
                // a castle wall's third frame float is its run's length in facade u (the corners the
                // shader dresses with quoins), not a storey height: its v is metres already
                float third = castle && !isRoof && storey > 0f
                    ? runs[t].Length * (runs[t].Scale > 0f ? runs[t].Scale : 1f) : storey;
                // a dressed town block's wall: its dress and its run's length (the quoins' far corner), #2459
                float dressed = (relief != FacadeDress.None || blinds != WindowBlinds.From.None) && !isRoof && storey > 0f
                    ? TownBlocks.DressFrame(relief, runs[t].Length * (runs[t].Scale > 0f ? runs[t].Scale : 1f), blinds)
                    // a lowland village's look (#2529) and, on a farmhouse, where its barn is along this wall run
                    : RegionalLooks.Dressed(look) && !isRoof && storey > 0f
                    ? VillageHouses.Frame(look, farm, runs[t].Tangent, runs[t].Start, runs[t].Scale, (a + c + d) / 3f, runs[t].Length) : 0f;
                for (int k = 0; k < 3; k++)
                {
                    int f = (v + k) * 4;
                    frames[f] = tangent.X;
                    frames[f + 1] = tangent.Z;
                    frames[f + 2] = third;
                    frames[f + 3] = dressed;
                }
                if (bluntEnds != null && dressed != 0f && triUv2.Y is 0f or SemiBasementFlag && bluntEnds.TryGetValue((runs[t].Tangent.X, runs[t].Tangent.Z, runs[t].Start), out int blunt))
                    triUv2.Y += BluntEndStep * blunt;

                // a plain wall, a dressed base and a semi-basement wall (#2777): each corner's UV2.x carries the ground's depth
                // under the floor there, so the shader leaves out a window or an opening the ground covers and carries the
                // storeys down through a dressed or semi-basement base column by column
                Vector2 u2A = triUv2, u2B = triUv2, u2C = triUv2;
                if ((triUv2.Y == 0f || triUv2.Y == DressedFootFlag || Semi(triUv2.Y)) && storey > 0f && !isRoof && line != null && !CarryOff && !StoreyFootOff)
                {
                    var along = runs[t].Tangent;
                    int count = (int)triUv2.X;
                    var span = SpanOf(tile, line, b, a, c, d, runs[t], storey);
                    // a line in pieces (#3382): the triangle cut at its knots, each piece's corners on it
                    if (span.Pieced)
                    {
                        AppendSpanPieces(span, runs[t], a, c, d, b.FloorY, storey, triUv2, color, third, dressed, left,
                            ref vertices, ref colors, ref uvs, ref uv2s, ref frames, ref v);
                        continue;
                    }
                    u2A.X = StoreyFoot.Carry(count, span.At(a, along));
                    u2B.X = StoreyFoot.Carry(count, span.At(c, along));
                    u2C.X = StoreyFoot.Carry(count, span.At(d, along));
                }
                vertices[v] = a; colors[v] = color; uvs[v] = uvA; uv2s[v++] = u2A;
                vertices[v] = c; colors[v] = color; uvs[v] = uvB; uv2s[v++] = u2B;
                vertices[v] = d; colors[v] = color; uvs[v] = uvC; uv2s[v++] = u2C;
            }
        }

        if (BenchTicks != null && benchBi >= 0) BenchTicks[benchBi] += System.Diagnostics.Stopwatch.GetTimestamp() - benchAt;
        if (v != vertices.Length)
        {
            Array.Resize(ref vertices, v); Array.Resize(ref colors, v); Array.Resize(ref uvs, v);
            Array.Resize(ref uv2s, v); Array.Resize(ref frames, v * 4);
        }
        if (overhangs == null || overhangs.V.Count == 0)
            return new MeshData(vertices, colors, uvs, uv2s, frames) { SolidAt = solidAt, TriangleStarts = triangleStarts, WallEnd = v, Uses = UsesOf(useMarks, v, 0, 0) };
        int n = vertices.Length, extra = overhangs.V.Count;
        Array.Resize(ref vertices, n + extra);
        Array.Resize(ref colors, n + extra);
        Array.Resize(ref uvs, n + extra);
        Array.Resize(ref uv2s, n + extra);
        Array.Resize(ref frames, (n + extra) * 4);
        overhangs.V.CopyTo(vertices, n);
        overhangs.C.CopyTo(colors, n);
        overhangs.Uv.CopyTo(uvs, n);
        overhangs.Uv2.CopyTo(uv2s, n);
        overhangs.Frames.CopyTo(frames, n * 4);
        return new MeshData(vertices, colors, uvs, uv2s, frames) { SolidAt = solidAt, TriangleStarts = triangleStarts, WallEnd = n, Uses = UsesOf(useMarks, n, n, extra) };
    }

    /// <summary>
    /// Each vertex's night-window code (#3284) from the buildings' marks: the solids' <paramref name="solids"/> vertices, then
    /// <paramref name="extra"/> overhang vertices from <paramref name="at"/>.
    /// </summary>
    private static float[] UsesOf(List<(int V, int Sink, float Code)> marks, int solids, int at, int extra)
    {
        var uses = new float[at + extra > solids ? at + extra : solids];
        for (int m = 0; m < marks.Count; m++)
        {
            int end = m + 1 < marks.Count ? marks[m + 1].V : solids;
            Array.Fill(uses, marks[m].Code, marks[m].V, end - marks[m].V);
            int sinkEnd = m + 1 < marks.Count ? marks[m + 1].Sink : extra;
            if (extra > 0) Array.Fill(uses, marks[m].Code, at + marks[m].Sink, sinkEnd - marks[m].Sink);
        }
        return uses;
    }

    // roof or wall by the triangle's slope; a spire's faces above the eave are roof however steep
    private static bool IsRoof(Vector3 a, Vector3 c, Vector3 d, float spireFrom)
    {
        var normal = (c - a).Cross(d - a);
        float len = normal.Length();
        return len > 1e-6f && Mathf.Abs(normal.Y / len) >= BuildingTriangles.RoofNormalY
            || (a.Y + c.Y + d.Y) / 3f > spireFrom;
    }

    /// <summary>
    /// A roof triangle that slopes (flat roofs, |normal.y| above 0.97, have no eave to measure
    /// from): its unit up-slope vector and its plane's key, the upward normal and the plane's
    /// offset rounded, so the triangles of one roof face group together. The source TINs wind
    /// faces either way, so the normal is turned to face up.
    /// </summary>
    private static bool PitchedRoof(Vector3 a, Vector3 c, Vector3 d, out Vector3 upSlope, out (int, int, int, int) key) =>
        RoofOverhangs.PitchedRoof(a, c, d, out _, out upSlope, out key);

    /// <summary>Flat roof area (square metres) from which a building carries solar panels.</summary>
    public const float SolarRoofArea = 250f;

    // a level roof face; the solid's own floor (also level, and wound either way) is not one
    private static bool FlatRoof(Vector3 a, Vector3 c, Vector3 d, float baseY)
    {
        var n = (c - a).Cross(d - a);
        float len = n.Length();
        return len > 1e-6f && Mathf.Abs(n.Y / len) > 0.97f && (a.Y + c.Y + d.Y) / 3f > baseY + 2f;
    }

    // u: the run's grid, whole columns from end to end; v: the storey coordinate
    private static Vector2 FacadeUv(Vector3 p, WallRun run, float baseY, float storey) =>
        new((p.X * run.Tangent.X + p.Z * run.Tangent.Z - run.Start) * (run.Scale > 0f ? run.Scale : 1f),
            (p.Y - baseY) / storey);

    /// <summary>
    /// The window grid's column pitch in metres: <c>window_spacing</c> in the building shader.
    /// A wall run stretches it a little so whole columns fit it end to end.
    /// </summary>
    public const float WindowSpacing = 3.2f;

    /// <summary>
    /// A wall triangle's window frame: its run's outward-facing horizontal axis (u grows that
    /// way), where the run starts along it, and how much u is stretched so whole columns fit
    /// the run (0: too short for a window, u in plain metres).
    /// </summary>
    /// <remarks>
    /// <see cref="Bottom"/>/<see cref="Top"/> are the run's lowest and highest point, and
    /// <see cref="Level"/> whether it is a rectangle (its top a level wall head, not a gable): a
    /// castle's wall measures its slits and its corbel band from them (#859).
    /// </remarks>
    /// <summary>
    /// The wall runs of a lifted building with a semi-basement (#2423), by their frame (tangent, start): those along
    /// whose foot the ground, a metre out from the wall, lies <paramref name="drop"/> or more under <paramref name="floor"/>
    /// (the lifted ground floor and <see cref="SemiBasementDrop"/>) somewhere. The whole run gets it: up the slope its windows
    /// go into the ground, as a semi-basement's do.
    /// </summary>
    private static HashSet<(float, float, float)>? SemiBasements(BuildingTile tile, Building b, float spireFrom,
        List<WallRun> runs, ChunkGrid ground, float floor, float drop)
    {
        HashSet<(float, float, float)>? semi = null;
        if (RunDrops(tile, b, spireFrom, runs, ground, floor) is { } drops)
            foreach (var (key, d) in drops)
                if (d.Max >= drop) (semi ??= new()).Add(key);
        return semi;
    }

    /// <summary>
    /// How far the ground falls under <paramref name="floor"/> along each wall run's foot, least and most, a metre out from the
    /// wall, by the run's frame (tangent, start); null when no run has a window grid. #2423's semi-basements and #2777's footings.
    /// </summary>
    private static Dictionary<(float, float, float), (float Min, float Max)>? RunDrops(BuildingTile tile, Building b, float spireFrom,
        List<WallRun> runs, ChunkGrid ground, float floor)
    {
        Dictionary<(float, float, float), (float Min, float Max)>? drops = null;
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var run = runs[t];
            if (run.Scale == 0f) continue;
            var key = (run.Tangent.X, run.Tangent.Z, run.Start);
            var (a, c, d) = b.Tri(t);
            if (IsRoof(a, c, d, spireFrom)) continue;
            // out of the wall: the run's tangent turned a quarter (WallRuns turns it away from the plan's centre)
            var o = new Vector3(run.Tangent.Z, 0f, -run.Tangent.X);
            for (int k = 0; k < 4; k++)
            {
                // the triangle's corners on its foot, and its centre (a point along a long wall between them)
                var p = k == 0 ? a : k == 1 ? c : k == 2 ? d : (a + c + d) / 3f;
                if (k < 3 && p.Y > b.MinY + 0.3f) continue;
                if (k == 3 && Mathf.Min(a.Y, Mathf.Min(c.Y, d.Y)) > b.MinY + 0.3f) continue;
                var q = p + o * 1f;
                float drop = floor - GroundAt(tile, ground, q.X, q.Z);
                drops ??= new();
                drops[key] = drops.TryGetValue(key, out var was) ? (Mathf.Min(was.Min, drop), Mathf.Max(was.Max, drop)) : (drop, drop);
            }
        }
        return drops;
    }

    /// <summary>
    /// What a historic wall's UV2.y gains for each end where the wall only bends: 1 its start, 2 its far end, 3 both. Small
    /// enough to stay under every flag the shader tests (the first is at 0.025, <see cref="SemiBasementFlag"/>'s): only the
    /// realistic styles read it, to leave the corner stones out there (#2733).
    /// </summary>
    public const float BluntEndStep = 0.005f;

    /// <summary>The wall runs that only bend into another (<see cref="WallBends"/>): by run, 1 at its start + 2 at its far end. Null when none does.</summary>
    private static Dictionary<(float, float, float), int>? BluntEnds(Building b, List<WallRun> runs)
    {
        var index = new Dictionary<(float, float, float), int>();
        var along = new List<(float, float)>();
        var ends = new List<(int, int, float, float)>();
        for (int t = 0; t < b.TriangleCount && t < runs.Count; t++)
        {
            var run = runs[t];
            if (run.Length <= 0f) continue;
            var key = (run.Tangent.X, run.Tangent.Z, run.Start);
            if (!index.TryGetValue(key, out int at))
            {
                index[key] = at = along.Count;
                along.Add((run.Tangent.X, run.Tangent.Z));
            }
            var (a, c, d) = b.Tri(t);
            for (int k = 0; k < 3; k++)
            {
                var p = k == 0 ? a : k == 1 ? c : d;
                float u = p.X * run.Tangent.X + p.Z * run.Tangent.Z - run.Start;
                if (u < 0.05f) ends.Add((at, 1, p.X, p.Z));
                else if (u > run.Length - 0.05f) ends.Add((at, 2, p.X, p.Z));
            }
        }
        var bends = WallBends.Of(along, ends);
        Dictionary<(float, float, float), int>? blunt = null;
        foreach (var (key, at) in index)
            if (bends[at] != 0) (blunt ??= new())[key] = bends[at];
        return blunt;
    }

    private readonly record struct WallRun(Vector3 Tangent, float Start, float Scale, float Bottom = 0f, float Top = 0f, bool Level = false, float Length = 0f);

    /// <summary>
    /// Groups a building's wall triangles into wall runs and gives each triangle its run's frame
    /// in <paramref name="runs"/> (indexed by triangle). A run is the triangles that touch and
    /// face the same way within 3 degrees: the surveyed walls are not quite flat, so their
    /// facets differ by up to a degree or two, and comparing plane offsets would split a wall
    /// hundreds of metres from the tile's origin.
    ///
    /// The window grid used to be <c>dot(xz, tangent)</c> with the tangent from each triangle's
    /// own winding (#742): the columns were not anchored to the wall, so a window straddled its
    /// end or corner and was cut in half; each facet of a curved wall had its own axis and
    /// sliced the windows at every seam; and the two triangles of one wall wound either way
    /// mirrored u, so a window was lit or furnished differently on each side of the diagonal.
    /// </summary>
    private static void WallRuns(Building b, float spireFrom, List<WallRun> runs)
    {
        runs.Clear();
        int count = b.TriangleCount;
        var flats = new Vector2[count]; // horizontal unit normal, either way; zero off the walls
        var parent = new int[count];
        var touching = new Dictionary<(int, int, int), List<int>>();
        int Find(int t)
        {
            while (parent[t] != t) t = parent[t] = parent[parent[t]];
            return t;
        }

        float cx = 0f, cz = 0f; // the plan's centre
        for (int t = 0; t < count; t++)
        {
            runs.Add(new WallRun(Vector3.Right, 0f, 0f));
            parent[t] = t;
            if (t >= b.ShellCount) continue;   // a passage's lining is no facade (#3056)
            var (a, c, d) = b.Tri(t);
            cx += a.X + c.X + d.X;
            cz += a.Z + c.Z + d.Z;
            if (IsRoof(a, c, d, spireFrom)) continue;
            var n = (c - a).Cross(d - a);
            var flat = new Vector2(n.X, n.Z);
            if (flat.LengthSquared() < 1e-10f) continue;
            flats[t] = flat = flat.Normalized();
            // the same wall: a corner it shares with a triangle facing the same way (a vertex,
            // not an edge, so a T-junction in the TIN still joins)
            for (int k = 0; k < 3; k++)
            {
                var p = k == 0 ? a : k == 1 ? c : d;
                var key = ((int)MathF.Round(p.X * 100f), (int)MathF.Round(p.Y * 100f), (int)MathF.Round(p.Z * 100f));
                if (!touching.TryGetValue(key, out var others)) touching[key] = others = new List<int>(4);
                foreach (int s in others)
                    if (Mathf.Abs(flats[s].Dot(flat)) > 0.9986f) parent[Find(s)] = Find(t);
                others.Add(t);
            }
        }
        cx /= b.ShellCount * 3;
        cz /= b.ShellCount * 3;

        // each run's facing (area-weighted, every facet turned the root's way) and centre
        var facing = new Dictionary<int, (Vector2 Normal, Vector2 Centre, float Area)>();
        for (int t = 0; t < count; t++)
        {
            if (flats[t] == Vector2.Zero) continue;
            var (a, c, d) = b.Tri(t);
            int r = Find(t);
            float area = (c - a).Cross(d - a).Length() + 1e-6f;
            var normal = flats[t].Dot(flats[r]) < 0f ? -flats[t] : flats[t];
            var centre = new Vector2(a.X + c.X + d.X, a.Z + c.Z + d.Z) / 3f;
            facing.TryGetValue(r, out var sum);
            facing[r] = (sum.Normal + normal * area, sum.Centre + centre * area, sum.Area + area);
        }
        // turned away from the plan's centre, so u runs the same way whatever the winding
        var axes = new Dictionary<int, (Vector3 Tangent, float U0, float U1)>(facing.Count);
        var heights = new Dictionary<int, (float Y0, float Y1)>(facing.Count);
        foreach (var (r, (sum, weighted, area)) in facing)
        {
            var o = sum.LengthSquared() > 1e-12f ? sum.Normalized() : flats[r];
            var centre = weighted / area;
            float side = o.X * (centre.X - cx) + o.Y * (centre.Y - cz);
            if (side < -0.05f || (Mathf.Abs(side) <= 0.05f && (o.X < 0f || (o.X == 0f && o.Y < 0f)))) o = -o;
            axes[r] = (new Vector3(-o.Y, 0f, o.X), float.MaxValue, float.MinValue);
        }
        // each run's span along its axis
        for (int t = 0; t < count; t++)
        {
            if (flats[t] == Vector2.Zero) continue;
            var (a, c, d) = b.Tri(t);
            int r = Find(t);
            var (tangent, u0, u1) = axes[r];
            var (y0, y1) = heights.TryGetValue(r, out var h) ? h : (float.MaxValue, float.MinValue);
            for (int k = 0; k < 3; k++)
            {
                var p = k == 0 ? a : k == 1 ? c : d;
                float u = p.X * tangent.X + p.Z * tangent.Z;
                u0 = Mathf.Min(u0, u);
                u1 = Mathf.Max(u1, u);
                y0 = Mathf.Min(y0, p.Y);
                y1 = Mathf.Max(y1, p.Y);
            }
            axes[r] = (tangent, u0, u1);
            heights[r] = (y0, y1);
        }
        // whole columns from end to end: the pitch stretched to fit, or none on a sliver
        for (int t = 0; t < count; t++)
        {
            if (flats[t] == Vector2.Zero) continue;
            int r = Find(t);
            var (tangent, u0, u1) = axes[r];
            var (y0, y1) = heights[r];
            float len = u1 - u0;
            int columns = Mathf.RoundToInt(len / WindowSpacing);
            // a rectangle fills its span: area (the sum is twice it) against width times height
            bool level = facing[r].Area * 0.5f >= 0.85f * len * (y1 - y0);
            runs[t] = new WallRun(tangent, u0, columns > 0 ? columns * WindowSpacing / len : 0f, y0, y1, level, len);
        }
    }

    /// <summary>
    /// A plain building's window grids as the shader draws them (#2525): one a wall run that has windows, its tangent and
    /// plane, its columns' start and stretch, and the storeys from the (lifted) ground floor. The street signs keep their
    /// plates off these openings. Only the plain storey grid: a castle's, a church's, a hall's or an Ontario front's
    /// openings are not in it (their signs are rare; a plate may sit on one).
    /// </summary>
    public static List<StreetSignPlan.FacadeGrid> WindowGrids(Building b)
    {
        var grids = new List<StreetSignPlan.FacadeGrid>();
        var (storey, count) = Storeys(b);
        if (storey <= 0f || count <= 0) return grids;
        var runs = new List<WallRun>(b.TriangleCount);
        WallRuns(b, float.MaxValue, runs);
        var seen = new HashSet<(float, float, float)>();
        for (int t = 0; t < runs.Count; t++)
        {
            var r = runs[t];
            if (r.Scale == 0f || !seen.Add((r.Tangent.X, r.Tangent.Z, r.Start))) continue;
            var (a, _, _) = b.Tri(t);
            var tangent = new Vector2(r.Tangent.X, r.Tangent.Z);
            var outward = new Vector2(tangent.Y, -tangent.X);
            grids.Add(new StreetSignPlan.FacadeGrid(tangent, outward.Dot(new Vector2(a.X, a.Z)), r.Start, r.Scale, r.Length,
                b.FloorY, storey, count));
        }
        return grids;
    }

    /// <summary>Flat triangle list for ConcavePolygonShape3D.</summary>
    public static Vector3[] BuildCollisionFaces(BuildingTile tile, ChunkGrid? ground = null)
    {
        // a ruin collides as its broken walls, open to the sky, as it is drawn (#859)
        var types = BuildingTypes.For(tile);
        var ruins = new List<Vector3>();
        // and a footing like the wall above it
        FootingCollision(tile, ground, ruins);
        var rebuilt = new bool[tile.Buildings.Count];
        for (int bi = 0; types.HasCastles && bi < tile.Buildings.Count; bi++)
            if (rebuilt[bi] = RebuiltRuin(tile, types, bi))
                RuinCollision(tile.Buildings[bi], bi, types.Boxes[bi], ruins);
        int triangles = 0;
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
            if (Drawn(tile.Buildings[bi]) && !rebuilt[bi]) triangles += tile.Buildings[bi].TriangleCount;
        var faces = new Vector3[triangles * 3 + ruins.Count];
        int v = 0;
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            var b = tile.Buildings[bi];
            for (int t = 0; Drawn(b) && !rebuilt[bi] && t < b.TriangleCount; t++)
            {
                var (a, c, d) = b.Tri(t);
                faces[v++] = a; faces[v++] = c; faces[v++] = d;
            }
        }
        ruins.CopyTo(faces, v);
        return faces;
    }

    /// <summary>
    /// Storey height and whole-storey count for the window grid.
    ///
    /// The height is chosen so the storeys divide the usable wall *exactly*: with an
    /// arbitrary height the top row lands part-way into the eave and the roof slices it,
    /// which is what made windows look cropped. GWR supplies the floor count for about
    /// 69% of buildings; otherwise it is inferred from a typical 2.9 m storey.
    /// Kinds that genuinely have few windows (barns, garages, tanks) opt out with 0.
    /// </summary>
    /// <summary>The share of a lifted ground floor's wall (#2271) its storeys may fill: the rest is the roof's band.</summary>
    public const float RoofFree = 0.9f;

    /// <summary>The lowest storey drawn, m: a player walks under it, and facade and inside read one height (#3128).</summary>
    public const float MinStorey = 2.7f;

    /// <summary>The share of a flat roof's wall the storeys raised to <see cref="MinStorey"/> may fill: it has no roof's band.</summary>
    private const float FlatRoofFree = 0.99f;

    /// <summary>A building that loses a floor to <see cref="MinStorey"/> gets storeys no taller than this, where it fits, m.</summary>
    private const float MaxRaisedStorey = 3.6f;

    public static (float Height, int Count) Storeys(Building b)
    {
        var (height, count) = SquatStoreys(b);
        return count > 0 && height < MinStorey ? Raised(b, height, count) : (height, count);
    }

    /// <summary>
    /// Storeys under <see cref="MinStorey"/> raised to it: all of them where they fit above the ground floor, else as many as
    /// do. A solid too low even for one keeps its squat storey (the inside raises its own).
    /// </summary>
    private static (float Height, int Count) Raised(Building b, float height, int count)
    {
        var (plan, flat) = RoofAreas(b);
        float room = (b.MaxY - b.FloorY) * (flat > plan / 2 ? FlatRoofFree : RoofFree);
        if (count * MinStorey <= room) return (MinStorey, count);
        int fit = (int)(room / MinStorey);
        if (fit < 1) return (height, count);
        return (Math.Clamp(Math.Min(height * count, room) / fit, MinStorey, MaxRaisedStorey), fit);
    }

    private static (float Height, int Count) SquatStoreys(Building b)
    {
        // a housing-estate block (#2675): flats under a flat roof, whatever kind its record says; a merged solid's register
        // storeys are its naming record's (the Lignon snake's 1), so its height counts them
        if (b.Estate != EstateRule.Form.None && !StreetDressOff && b.MaxY - b.MinY >= 3f)
        {
            float usableE = (b.MaxY - b.MinY) * 0.94f;
            int countE = b.Floors >= EstateRule.UnreliableStoreys ? b.Floors : Mathf.Max(1, Mathf.RoundToInt(usableE / 2.8f));
            return (usableE / countE, countE);
        }
        if (b.Kind is BuildingKind.Annex or BuildingKind.Garage or BuildingKind.Agricultural
            or BuildingKind.Industrial or BuildingKind.UnderConstruction)
            return (0f, 0);

        // a storey's height comes from the whole solid, as the preprocessor seated it; the storeys then stand on the
        // ground floor lifted to the street (#2271) and keep that height, unless the top one would reach the roof's band.
        // The lifted wall alone gave every storey a little less: 7 of 2.96 m became 2.87 m on a Geneva block, under the
        // 2.9 m its shop units need for glass (#2281's review)
        float wallHeight = b.MaxY - b.MinY;
        if (wallHeight < 3f) return (0f, 0); // too small to read as a facade

        // the pitched roof occupies the upper part of the solid
        float usable = wallHeight * 0.78f;

        int count = b.Floors > 0
            ? b.Floors
            : Mathf.Max(1, Mathf.RoundToInt(usable / 2.9f));

        float height = usable / count;
        // an implausible floor count (GWR counts basements on some records) would give
        // absurd bands, so fall back to a sane storey and recompute the count
        if (height < 2.2f || height > 4.5f)
        {
            count = Mathf.Max(1, Mathf.RoundToInt(usable / 2.9f));
            height = usable / count;
        }
        float lifted = (b.MaxY - b.FloorY) * RoofFree;
        if (b.FloorLift > 0f && height * count > lifted) height = lifted / count;
        return (height, count);
    }

    /// <summary>The kind a building is dressed as: a church's every solid as a church.</summary>
    private static BuildingKind KindOf(Building b, BuildingType type) =>
        type == BuildingType.Church ? BuildingKind.Sacral : b.Kind;

    private static Color WallColor(BuildingKind kind, ushort year, BuildingType type = BuildingType.None)
    {
        // a brand paints its own box, and does not weather: ApplyAge on IKEA blue would make a
        // 1973 store a different colour from a 2006 one, and they are the same blue (#501)
        if (type == BuildingType.Ikea) return IkeaBlue;

        var baseColor = kind switch
        {
            BuildingKind.House => new Color(0.82f, 0.76f, 0.65f),        // rendered cream
            BuildingKind.Apartment => new Color(0.75f, 0.72f, 0.67f),
            BuildingKind.Commercial => new Color(0.78f, 0.78f, 0.76f),
            BuildingKind.Industrial => new Color(0.66f, 0.67f, 0.68f),   // sheet metal
            BuildingKind.Agricultural => new Color(0.52f, 0.42f, 0.31f), // dark timber
            BuildingKind.Sacral => new Color(0.88f, 0.86f, 0.80f),       // pale stone
            BuildingKind.Civic => new Color(0.80f, 0.79f, 0.75f),
            BuildingKind.Annex => new Color(0.62f, 0.59f, 0.54f),
            BuildingKind.Garage => new Color(0.66f, 0.66f, 0.64f),        // sheet-metal workshop
            BuildingKind.UnderConstruction => new Color(0.70f, 0.69f, 0.66f),
            _ => new Color(0.72f, 0.70f, 0.66f),
        };
        return ApplyAge(baseColor, year);
    }

    /// <summary>
    /// The kind <see cref="LargeBuildings"/> and the town render dress a building by (<see cref="LargeBuildings.DressedAs"/>): an
    /// estate is flats, also in the far mesh, which reads the record's kind; a works in a town row or among homes (#3036,
    /// <see cref="TownWorks"/>) is the shop it stands in for; a real works keeps its own kind.
    /// </summary>
    internal static BuildingKind LargeKind(BuildingTile tile, Building b, BuildingKind kind) =>
        LargeBuildings.DressedAs(b, kind, estates: !StreetDressOff, rendered: kind is BuildingKind.Industrial or BuildingKind.Other && TownWorks.Renders(tile, b));

    /// <summary>
    /// A town building's render colour (sRGB) by its canton, era and own seed (#2460, S22, <see cref="FacadeColours"/>), or null
    /// where it keeps <see cref="WallColor"/>: a typed building (a church, a venue hall, a brand), or not a town's.
    /// </summary>
    internal static Color? TownWall(BuildingTile tile, Building b, BuildingKind kind, BuildingType type, string canton) =>
        TownWallOf(tile, b, LargeKind(tile, b, kind), type, canton);

    // a works or a town block of unknown use in a town row is rendered as a shop's building would be (#3036)
    private static Color? TownWallOf(BuildingTile tile, Building b, BuildingKind kind, BuildingType type, string canton) =>
        type != BuildingType.None || canton.Length == 0 || b.Triangles.Length < 3 || !FacadeColours.Applies(SettlementClass.OldTown, kind)
            ? null
            : FacadeColours.Of(canton, RegionalLooks.PlaceOf(tile, b), kind, b.YearBuilt, BuildingPlace.Of(tile, b).Seed);

    /// <summary>IKEA blue, Pantone 294 C (#0051BA): what makes the box recognisable (#501).</summary>
    public static readonly Color IkeaBlue = new(0.00f, 0.32f, 0.73f);

    private static Color RoofColor(BuildingKind kind, BuildingType type = BuildingType.None) => type == BuildingType.Ikea
        // plant and ducts on a grey membrane, the way it looks from the motorway bridge
        ? new Color(0.44f, 0.45f, 0.46f)
        : kind switch
    {
        BuildingKind.Agricultural => new Color(0.42f, 0.36f, 0.30f),
        BuildingKind.Industrial => new Color(0.46f, 0.48f, 0.49f),
        BuildingKind.Sacral or BuildingKind.Civic => new Color(0.35f, 0.33f, 0.34f), // slate
        BuildingKind.Annex => new Color(0.44f, 0.40f, 0.36f),
        BuildingKind.Garage => new Color(0.46f, 0.47f, 0.48f),
        BuildingKind.UnderConstruction => new Color(0.60f, 0.59f, 0.57f),
        _ => new Color(0.50f, 0.30f, 0.23f), // the usual Swiss reddish-brown tile
    };

    /// <summary>
    /// Nudges older buildings warmer and darker so a village reads as varied rather than
    /// uniform. Year is only known for about a third of buildings, so an unknown year
    /// must leave the colour untouched rather than defaulting to "old".
    /// </summary>
    private static Color ApplyAge(Color c, ushort year)
    {
        if (year == 0) return c;
        // 1900 and earlier = fully weathered, 2000+ = as-built
        float t = Mathf.Clamp((year - 1900) / 100f, 0f, 1f);
        float darken = Mathf.Lerp(0.82f, 1.0f, t);
        float warm = Mathf.Lerp(1.06f, 1.0f, t);
        return new Color(
            Mathf.Min(c.R * darken * warm, 1f),
            c.G * darken,
            Mathf.Min(c.B * darken / warm, 1f));
    }
}
