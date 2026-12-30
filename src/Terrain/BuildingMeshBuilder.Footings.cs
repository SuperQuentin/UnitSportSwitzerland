using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Footings: a building's base carried down to the ground where the ground falls away under it.
///
/// <para>
/// The preprocessor seats every solid on the median ground of its footprint, its base
/// <see cref="FoundationDepth"/> under it (BuildingExtractor). On a slope that buries the uphill side
/// and leaves the downhill side standing on air: a dark slot under a house, daylight under a castle's
/// wall. Each wall's bottom edge, cut into lengths of at most <see cref="FootingStep"/>, is given a
/// footing down to the ground the tile's terrain mesh draws there, and
/// <see cref="FootingBelow"/> into it. Only a couple of metres are filled: a base more than
/// <see cref="FootingMax"/> above the ground is not a building on a slope but one the data leaves in
/// the air (on a bridge, over an underpass, or simply wrong), and is left as it is.
/// </para>
///
/// <para>
/// A pure function of the tile and its terrain, so server and clients build the same footings, and
/// they collide like the wall above them.
/// </para>
/// </summary>
public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// Metres: the most of a base a footing fills, its longest piece, and how far it goes into the
    /// ground (past the 0.35 m the drawn terrain sinks under a road blend, TerrainMeshBuilder.VisualBlendClearance).
    /// </summary>
    public const float FootingMax = 3f, FootingStep = 4f, FootingBelow = 0.5f;

    /// <summary>
    /// UV2.y of a footing's vertices: plain foundation masonry, no facade (its UV.y is -1 like a
    /// door's), and in the realistic style not the roof texture that UV.y &lt; 0 otherwise means.
    /// </summary>
    public const float FootingFlag = -1f;

    /// <summary>In UV2.x beside <see cref="FootingFlag"/>: a floor under a roof, which the sun never lights (Cartoon).</summary>
    public const float ShadedFlag = 2f;
    /// <summary>As <see cref="ShadedFlag"/>, of what lies under a deck in the light of its lamps and has its own shadows, and of such a lamp.</summary>
    public const float LampLitFlag = 3f, LampFlag = 4f;

    /// <summary>Metres: the most an upper wall bottom (not on the base) standing over the ground is footed, under a walk-through clearance.</summary>
    public const float OffBaseMax = 1.5f;

    /// <summary>
    /// Metres: the tallest plinth wall under a base (a basement storey, a terrace wall). Past it the data
    /// is wrong (a base 123 m up) and that piece is left as it is.
    /// </summary>
    public const float PlinthMax = 12f;

    private static readonly float[] Dips = [0.25f, 0.5f, 0.75f];

    /// <summary>One piece of footing: the base edge's two ends, the ground under each, its building, how deep it goes, and whether it is a plinth wall.</summary>
    internal readonly record struct Footing(Vector3 A, Vector3 B, float GroundA, float GroundB, int Building, float Below = FootingBelow, bool Plinth = false,
        int Triangle = -1);

    /// <summary>
    /// The ground a tile drawn at <paramref name="ringStride"/> shows, from its full grid: the footings are
    /// sized on what the ring draws, not on the stride-1 grid the chunk build loads for the fine rings.
    /// </summary>
    internal static ChunkGrid? RingGround(ChunkGrid? full, int ringStride) =>
        full != null && ringStride > full.Stride && ringStride % full.Stride == 0 && (ChunkFormat.GridSize - 1) % ringStride == 0
            ? full.Decimate(ringStride) : full;

    /// <summary>The footings of a tile drawn at <paramref name="ringStride"/> (what the chunk build makes).</summary>
    internal static List<Footing> FootingsForRing(BuildingTile tile, ChunkGrid? full, int ringStride) =>
        Footings(tile, RingGround(full, ringStride));

    /// <summary>
    /// A solid's wall bottoms: the horizontal edges of its wall triangles that stand on its base (both
    /// ends within 5 cm of <see cref="Building.MinY"/>), and those that do not (a wall that starts above
    /// its base: an annex on a ledge, an upper storey, a wall on a terrace), up to a storey above it. An
    /// off-base edge is a bottom only if the wall is above it and no wall triangle is below it. <paramref name="triangles"/>,
    /// when given, gets each edge's wall triangle, in step with the edges.
    /// </summary>
    internal static List<(Vector3 P, Vector3 Q, bool OnBase)> BottomEdges(Building b, float upTo = 4f, List<int>? triangles = null)
    {
        var edges = new List<(Vector3, Vector3, bool)>();
        var seen = new Dictionary<(int, int, int, int, int, int), int>();
        static (int, int, int) K(Vector3 v) => (Mathf.RoundToInt(v.X * 100f), Mathf.RoundToInt(v.Y * 100f), Mathf.RoundToInt(v.Z * 100f));
        static (int, int, int, int, int, int) Key(Vector3 p, Vector3 q)
        {
            var (a, c) = (K(p), K(q));
            return a.CompareTo(c) <= 0 ? (a.Item1, a.Item2, a.Item3, c.Item1, c.Item2, c.Item3) : (c.Item1, c.Item2, c.Item3, a.Item1, a.Item2, a.Item3);
        }
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            if (IsRoof(a, c, d, float.MaxValue)) continue;
            for (int k = 0; k < 3; k++)
            {
                var p = k == 0 ? a : k == 1 ? c : d;
                var q = k == 0 ? c : k == 1 ? d : a;
                var key = Key(p, q);
                seen[key] = seen.GetValueOrDefault(key) + 1;
            }
        }
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (a, c, d) = b.Tri(t);
            if (IsRoof(a, c, d, float.MaxValue)) continue;
            for (int k = 0; k < 3; k++)
            {
                var p = k == 0 ? a : k == 1 ? c : d;
                var q = k == 0 ? c : k == 1 ? d : a;
                var r = k == 0 ? d : k == 1 ? a : c;
                float len = new Vector2(q.X - p.X, q.Z - p.Z).Length();
                if (len < 0.05f) continue;
                if (p.Y <= b.MinY + 0.05f && q.Y <= b.MinY + 0.05f) { edges.Add((p, q, true)); triangles?.Add(t); continue; }
                if (Mathf.Abs(p.Y - q.Y) < 0.05f && p.Y < b.MinY + upTo && r.Y > p.Y + 0.1f && seen[Key(p, q)] == 1)
                {
                    edges.Add((p, q, false));
                    triangles?.Add(t);
                }
            }
        }
        return edges;
    }

    /// <summary>
    /// The footings of a tile's buildings over <paramref name="ground"/> (the ground the tile draws): every
    /// bottom edge of a wall (<see cref="BottomEdges"/>), in pieces, where it stands above the ground by more
    /// than 5 cm, each piece on its own. Up to <see cref="FootingMax"/> a plain footing; up to
    /// <see cref="PlinthMax"/> a plinth wall (a basement storey, a darker masonry); a piece higher than that is
    /// a data error and stays as it is. An edge not on the base is footed only up to <see cref="OffBaseMax"/>,
    /// under a walk-through clearance: an upper storey over a passage stays open. Measured over the local
    /// world's 308,759 buildings (Oct 2026): 57% sit in the ground, 28% stand up to 1 m above it somewhere,
    /// 14% 1-3 m, 1% 3-10 m and 65 more than 10 m (up to 123 m: data errors).
    /// </summary>
    internal static List<Footing> Footings(BuildingTile tile, ChunkGrid? ground, float below = FootingBelow)
    {
        var footings = new List<Footing>();
        if (ground == null) return footings;
        var tris = new List<int>();
        float Ground(Vector3 p) { var (e, n) = tile.Id.Global(p.X, p.Z); return (float)ground.SampleMeshHeight(e, n); }
        for (int bi = 0; bi < tile.Buildings.Count; bi++)
        {
            var b = tile.Buildings[bi];
            if (!Drawn(b)) continue;
            bool large = b.MaxY - b.MinY > SteppedFrom && RoofAreas(b).Plan >= LargeBuildings.Area;
            tris.Clear();
            var bottoms = BottomEdges(b, large ? float.MaxValue : 4f, tris);
            var seated = large ? SeatedSteps(bottoms, Ground) : null;
            for (int ei = 0; ei < bottoms.Count; ei++)
            {
                var (p, q, onLowest) = bottoms[ei];
                bool onBase = onLowest || seated?.Contains(StepOf(p)) == true;
                // (higher than a storey over the base only a step of the building is a bottom)
                if (!onBase && p.Y >= b.MinY + 4f) continue;
                float len = new Vector2(q.X - p.X, q.Z - p.Z).Length();
                int pieces = Mathf.Max(1, Mathf.CeilToInt(len / FootingStep));
                for (int i = 0; i < pieces; i++)
                {
                    var e0 = p.Lerp(q, (float)i / pieces);
                    var e1 = p.Lerp(q, (float)(i + 1) / pieces);
                    float g0 = Ground(e0), g1 = Ground(e1);
                    float gap = Mathf.Max(e0.Y - g0, e1.Y - g1);
                    if (gap <= 0.05f) continue;                          // standing in the ground
                    if (gap > (onBase ? PlinthMax : OffBaseMax)) continue; // data error / a passage: as it is
                    float a0 = Mathf.Min(g0, e0.Y), a1 = Mathf.Min(g1, e1.Y);
                    // the foot is a straight line between the two ends; the ground between them (a stride-1 quad
                    // mesh, or a coarse ring's plane) can dip under it, so the piece goes as deep as the deepest dip
                    float dip = 0;
                    foreach (float u in Dips)
                        dip = Mathf.Max(dip, Mathf.Lerp(a0, a1, u) - Ground(e0.Lerp(e1, u)));
                    footings.Add(new Footing(e0, e1, a0, a1, bi, below + dip, onBase && gap > FootingMax, tris[ei]));
                }
            }
        }
        return footings;
    }

    /// <summary>A large building at least this high can be stepped down a slope, metres; the share of a step's edge that is in the ground.</summary>
    private const float SteppedFrom = 6f, SeatedShare = 0.25f, InGround = 0.3f;

    /// <summary>
    /// The levels of a large building's wall bottoms that stand on the slope (#2970): a survey ends each part of a building stepped down
    /// a slope at its own ground, so a step's floor lies in the ground on one side and in the air on the other, where it needs its wall
    /// as the lowest base does. An upper storey over a passage or a road lies in the ground nowhere.
    /// </summary>
    internal static HashSet<int> SeatedSteps(List<(Vector3 P, Vector3 Q, bool OnBase)> bottoms, Func<Vector3, float> ground)
    {
        var steps = new Dictionary<int, (float All, float In)>();
        foreach (var (p, q, onBase) in bottoms)
        {
            if (onBase) continue;
            float len = p.DistanceTo(q);
            int pieces = Mathf.Max(1, Mathf.CeilToInt(len / FootingStep));
            for (int i = 0; i < pieces; i++)
            {
                var at = p.Lerp(q, (i + 0.5f) / pieces);
                var (all, sunk) = steps.GetValueOrDefault(StepOf(p));
                steps[StepOf(p)] = (all + len / pieces, sunk + (at.Y - ground(at) <= InGround ? len / pieces : 0));
            }
        }
        return steps.Where(s => s.Value.In >= SeatedShare * s.Value.All).Select(s => s.Key).ToHashSet();
    }

    private static int StepOf(Vector3 p) => Mathf.RoundToInt(p.Y * 5f);

    /// <summary>
    /// The footings into the extra geometry: foundation masonry, the building's own wall colour
    /// darkened (a castle's stone, a house's render gone to its plinth), flagged <see cref="FootingFlag"/>.
    /// </summary>
    private static void AppendFootings(BuildingTile tile, BuildingTypeMap types, List<Footing> footings,
        List<Vector3> v, List<Color> c, List<float> f, ChunkGrid? ground = null, FacadeSink? faced = null, WallFrames? walls = null)
    {
        var colours = new Dictionary<int, Color>();
        var fronts = new Dictionary<int, PlinthFront?>();
        // how far each building's footings reach down: outside a town only a deep one is dressed (#2777)
        var depths = new Dictionary<int, float>();
        var carry = new Dictionary<(int, int), float>();   // a dressed base's ground under its walls' corners (#2777)
        if (faced != null && ground != null)
            foreach (var ft in footings)
            {
                float d = Mathf.Max(ft.A.Y - ft.GroundA, ft.B.Y - ft.GroundB);
                depths[ft.Building] = depths.TryGetValue(ft.Building, out float was) ? Mathf.Max(was, d) : d;
            }
        foreach (var ft in footings)
        {
            // under a lifted building's wall, the footing is the wall's plinth carried down to the ground (#2423)
            if (faced != null && ground != null)
            {
                if (!fronts.TryGetValue(ft.Building, out var front)) fronts[ft.Building] = front = PlinthFrontOf(tile, types, ft.Building, ground, depths[ft.Building]);
                if (front != null && AppendFacedFooting(tile, ground, tile.Buildings[ft.Building], front, ft, faced, carry, walls)) continue;
            }
            if (!colours.TryGetValue(ft.Building, out var colour))
            {
                var b = tile.Buildings[ft.Building];
                var type = types.TypeOf(ft.Building);
                int castle = types.PartOf(ft.Building) == BuildingPart.None ? types.CastleOf(ft.Building) : -1;
                var wall = castle >= 0 ? DressOf(castle, b, types.Boxes[ft.Building]).Wall : WallColor(KindOf(b, type), b.YearBuilt, type);
                colours[ft.Building] = colour = (wall * 0.7f).SrgbToLinear();
                colour.A = 1f;
            }
            int start = f.Count;
            Quad(v, c, f, new Vector3(ft.A.X, ft.GroundA - ft.Below, ft.A.Z), new Vector3(ft.B.X, ft.GroundB - ft.Below, ft.B.Z),
                ft.B, ft.A, ft.Plinth ? PlinthShade(colour) : colour);
            for (int i = start; i < f.Count; i++) f[i] = FootingFlag;
        }
    }

    /// <summary>
    /// The main mesh, so a faced footing piece takes its wall triangle's dress channel (frame w, #2777) and its colour, byte for
    /// byte: the house's own number rides in those bytes (<see cref="FacadeColours.Own"/>, #3091), and the storeys a footing
    /// carries down get the wall's shutters. The triangle is found where the solids' pass says it starts
    /// (<see cref="MeshData.TriangleAt"/>): a row of houses writes more vertices than its triangles.
    /// </summary>
    internal sealed record WallFrames(MeshData Main)
    {
        public float Dress(int building, int triangle)
        {
            int at = Main.TriangleAt(building, triangle);
            return at < 0 || at * 4 + 3 >= Main.Frames.Length ? 0f : Main.Frames[at * 4 + 3];
        }

        /// <summary>The wall triangle's colour in the main mesh, or null where the solid is not drawn there.</summary>
        public Color? Colour(int building, int triangle) => StoreyFoot.WallColour(Main.Colors, Main.TriangleAt(building, triangle));
    }

    /// <summary>A lifted building's walls as its footings continue them (#2423): its runs, storey, colour and semi-basement runs.</summary>
    private sealed record PlinthFront(List<WallRun> Runs, float Storey, int Count, Color Wall, HashSet<(float, float, float)>? Semi,
        float Base, bool Dressed, bool Stone);

    /// <summary>
    /// The facade a building's footings continue (#2423), or null where they stay plain footings: a building with a window
    /// grid of its own storeys (not a castle, a church's part, a garage, a big box or a hall venue), in a town, or anywhere
    /// with a dressed base (#2777: outside a town, the ground 3 m under its floor). Lifted or not:
    /// a base standing over a street that falls away (Lausanne's Madeleine) showed the same blank band as a lifted floor's.
    /// In a town (<see cref="TownBlocks.Town"/>) no regional look recolours the walls, so <see cref="WallColor"/> is theirs.
    /// </summary>
    private static PlinthFront? PlinthFrontOf(BuildingTile tile, BuildingTypeMap types, int bi, ChunkGrid ground, float depth)
    {
        var b = tile.Buildings[bi];
        if (b.Kind == BuildingKind.Garage || types.PartOf(bi) != BuildingPart.None || types.CastleOf(bi) >= 0
            || RebuiltRuin(tile, types, bi)) return null;
        var type = types.TypeOf(bi);
        if (type == BuildingType.Ikea || Venues.Planned(Venues.HallOf(types, bi))) return null;
        var (storey, count) = Storeys(b);
        if (count <= 0 || storey <= 0f) return null;
        bool town = TownBlocks.Town(RegionalLooks.PlaceOf(tile, b));
        // outside a town, footings under 3 m stay plain footings (#2777): most of them, and no wall walk for them
        if (!town && (StoreyFootOff || depth < StoreyFoot.DressFrom)) return null;
        // the wall's dressed base (#2777): every run outside a town, the deep ones in a town
        bool plain = type == BuildingType.None;
        var runs = new List<WallRun>();
        WallRuns(b, float.MaxValue, runs);
        // a town's semi-basement windows first (#2423): a solid that has them keeps them, never dressed
        var semi = town ? SemiBasements(tile, b, float.MaxValue, runs, ground, b.FloorY, SemiBasementDrop) : null;
        bool dressed = plain && DressFoot(tile, b, float.MaxValue, runs, ground, semi != null);
        if (!town && !dressed) return null;
        var wall = WallColor(KindOf(b, type), b.YearBuilt, type).SrgbToLinear();
        bool stone = false;
        // the wall's own colour where its storeys carry down: a dressed base's, a semi-basement wall's (#2777)
        if (dressed || semi != null) (wall, stone) = FootingLook(tile, b, bi, KindOf(b, type), type);
        // no regional look or Ontario code: under the floor the shader draws the plinth; a dressed one in stone under a look,
        // and in a town under a dressed block (#2459), whose own wall's footing band the shader draws in stone by its dress
        bool townStone = town && !ReliefOff && count >= 2 && plain
            && TownBlocks.DressOf(b.YearBuilt, KindOf(b, type), RegionalLooks.PlaceOf(tile, b)) != FacadeDress.None;
        return new PlinthFront(runs, storey, count, wall, semi, b.FloorY, dressed, dressed && (stone || townStone));
    }

    /// <summary>
    /// A footing under one of <paramref name="front"/>'s wall runs, drawn with that run's facade frame (u along it, v storeys
    /// from the floor, so far under 0) and flag, in the wall's colour: the shader's stone plinth, cellar vents and
    /// semi-basement windows go on down to the ground (#2423). False when no wall triangle stands on the footing's edge: a
    /// footing is a piece of a wall's bottom edge (<see cref="Footings"/> cuts long ones every <see cref="FootingStep"/>), so its
    /// ends lie on one of that triangle's edges, not only at its corners (#2777: long walls' footings stayed plain). The
    /// footing names its triangle; one without (-1) is looked for.
    /// </summary>
    private static bool AppendFacedFooting(BuildingTile tile, ChunkGrid ground, Building b, PlinthFront front, Footing ft, FacadeSink sink,
        Dictionary<(int, int), float> carry, WallFrames? walls = null)
    {
        static bool On(Vector3 p, Vector3 u, Vector3 w)
        {
            var e = w - u;
            float len2 = e.LengthSquared();
            float s = len2 > 1e-8f ? Mathf.Clamp((p - u).Dot(e) / len2, 0f, 1f) : 0f;
            return (u + e * s - p).LengthSquared() < 1e-4f;
        }
        static bool Both(Vector3 p, Vector3 q, Vector3 u, Vector3 w) => On(p, u, w) && On(q, u, w);
        int from = ft.Triangle >= 0 ? ft.Triangle : 0, to = ft.Triangle >= 0 ? ft.Triangle + 1 : b.TriangleCount;
        for (int t = from; t < to; t++)
        {
            var run = front.Runs[t];
            if (run.Length <= 0f) continue;
            var (a, c, d) = b.Tri(t);
            if (ft.Triangle < 0 && !Both(ft.A, ft.B, a, c) && !Both(ft.A, ft.B, c, d) && !Both(ft.A, ft.B, d, a)) continue;
            float flag = run.Scale == 0f ? BlankWallFlag
                : front.Semi != null && front.Semi.Contains((run.Tangent.X, run.Tangent.Z, run.Start)) ? SemiBasementFlag
                : front.Dressed ? (front.Stone ? DressedStoneFlag : DressedFootFlag) : 0f;
            var p0 = new Vector3(ft.A.X, ft.GroundA - ft.Below, ft.A.Z);
            var p1 = new Vector3(ft.B.X, ft.GroundB - ft.Below, ft.B.Z);
            // a dressed base (#2777): the ground's depth under the floor at each end, along the wall edge as the wall's own
            // triangle has it between its corners, so the storeys it carries down meet the wall's
            float xA = front.Count, xB = front.Count;
            if ((flag == 0f || flag == DressedFootFlag || flag == DressedStoneFlag || Semi(flag)) && !CarryOff && !StoreyFootOff)
            {
                var (u, w) = Both(ft.A, ft.B, a, c) ? (a, c) : Both(ft.A, ft.B, c, d) ? (c, d) : (d, a);
                float du = DropOut(tile, ground, b, u, run.Tangent, carry), dw = DropOut(tile, ground, b, w, run.Tangent, carry);
                float Along(Vector3 p) { var e = w - u; float l2 = e.LengthSquared(); return l2 > 1e-8f ? Mathf.Clamp((p - u).Dot(e) / l2, 0f, 1f) : 0f; }
                xA = StoreyFoot.Carry(front.Count, Mathf.Lerp(du, dw, Along(ft.A)));
                xB = StoreyFoot.Carry(front.Count, Mathf.Lerp(du, dw, Along(ft.B)));
            }
            // the wall triangle's own colour, its house number in its bytes (#3091); worked out again only without the main mesh
            var wallColour = walls?.Colour(ft.Building, t) ?? front.Wall;
            // as Quad: both windings, a footing seen from either side
            ReadOnlySpan<Vector3> quad = [p0, p1, ft.B, p0, ft.B, ft.A, p0, ft.B, p1, p0, ft.A, ft.B];
            for (int i = 0; i < quad.Length; i++)
            {
                var p = quad[i];
                sink.V.Add(p);
                sink.C.Add(wallColour);
                sink.Uv.Add(FacadeUv(p, run, front.Base, front.Storey));
                // p0 and ft.A stand at the footing's A end, p1 and ft.B at its B end
                bool atA = p == p0 || p == ft.A;
                sink.Uv2.Add(new Vector2(atA ? xA : xB, flag));
                // the wall triangle's dress channel (a town block's dress, a village look, an estate's bands, #2777): the storeys
                // it carries down are drawn as the wall's
                sink.Frames.Add(run.Tangent.X); sink.Frames.Add(run.Tangent.Z); sink.Frames.Add(front.Storey); sink.Frames.Add(walls?.Dress(ft.Building, t) ?? 0f);
            }
            return true;
        }
        return false;
    }

    /// <summary>A plinth wall's masonry: a basement storey darker than the footing and the wall above it.</summary>
    private static Color PlinthShade(Color footing) => new(footing.R * 0.75f, footing.G * 0.75f, footing.B * 0.75f, 1f);

    /// <summary>The footings' collision, both windings (the shape is one-sided).</summary>
    private static void FootingCollision(BuildingTile tile, ChunkGrid? ground, List<Vector3> faces)
    {
        foreach (var ft in Footings(tile, ground))
        {
            Vector3 a = new(ft.A.X, ft.GroundA - ft.Below, ft.A.Z), b = new(ft.B.X, ft.GroundB - ft.Below, ft.B.Z);
            faces.Add(a); faces.Add(b); faces.Add(ft.B); faces.Add(a); faces.Add(ft.B); faces.Add(ft.A);
            faces.Add(a); faces.Add(ft.B); faces.Add(b); faces.Add(a); faces.Add(ft.A); faces.Add(ft.B);
        }
    }
}
