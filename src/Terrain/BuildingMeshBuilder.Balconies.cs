using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using static UnitSport.Terrain.Balconies;

namespace UnitSport.Terrain;

// Balconies (#2255, S3 of #2250; docs/notes/terrain/balconies.md): real geometry on the facades of blocks of flats and houses,
// by their era (GWR year) and kind, built once with the tile's building mesh at MeshDetail.High (Cartoon), like the roof
// overhangs. Nothing here moves or is rebuilt per frame; the railings' bars, boards and wrought iron and the geraniums are
// the building shader's (UV2.y RailingFlag / FlowerFlag), so a balcony costs a few dozen triangles.
public static partial class BuildingMeshBuilder
{
    /// <summary>
    /// <c>--no-balconies</c> on the command line: no balconies and no regional looks, the buildings as before #2255 (the
    /// before half of a before/after pair, or a frame-time comparison from one build).
    /// </summary>
    public static bool StreetDressOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-balconies");

    /// <summary>
    /// The canton a tile lies in ("" off the Swiss lattice, with no country data or on another rules profile): a leaf's
    /// stand-in tile, the canton most of its buildings are in (<see cref="BuildingPlace.TileCanton"/>, #2697). A building's own is
    /// <see cref="BuildingPlace.Canton"/>.
    /// </summary>
    public static string CantonOf(BuildingTile tile) => BuildingPlace.TileCanton(tile);

    /// <summary>
    /// A building's regional look and balcony style as <see cref="Build(BuildingTile, Styles.MeshDetail, DoorSpot[])"/> dresses
    /// it, for a building that is neither a castle, a church's part nor a typed one (tests, the showcase).
    /// </summary>
    public static (RegionalLook Look, Balconies.BalconyStyle Style) DressOf(BuildingTile tile, int index)
    {
        var b = tile.Buildings[index];
        bool pitched = StyleRoofPitched(b);
        string canton = StreetDressOff ? "" : BuildingPlace.Canton(tile, index);
        uint seed = canton.Length > 0 ? BuildingPlace.Seed(tile, index) : OntarioSeed(b, index);
        var look = canton.Length > 0 ? RegionalLooks.Pick(canton, BuildingPlace.Of(tile, index).Altitude, RegionalLooks.PlaceOf(tile, b), b, pitched, seed, out var place, BuildingPlace.Engadin(tile, index), tile, index)
            : (place = RegionalLook.None);
        return (look, Balconies.StyleOf(b, RegionalLooks.BalconyLook(place, look, b, pitched), pitched, seed, Storeys(b).Count, look));
    }

    /// <summary>The planner on a tile's building, its runs and storeys computed here (the showcase, checks).</summary>
    public static List<Balconies.Balcony> PlanBalconies(BuildingTile tile, int index, Balconies.BalconyStyle style, RoofCover cover, DoorSpot[]? doors = null)
    {
        var b = tile.Buildings[index];
        var runs = new List<WallRun>();
        WallRuns(b, float.MaxValue, runs);
        var (storey, count) = Storeys(b);
        return PlanBalconies(b, index, style, storey, count, runs, cover, doors);
    }

    private static List<Balconies.Balcony> PlanBalconies(Building b, int index, Balconies.BalconyStyle style, float storey, int count,
        List<WallRun> runs, RoofCover cover, DoorSpot[]? doors)
    {
        var frames = new Balconies.RunFrame[Math.Min(runs.Count, b.TriangleCount)];
        for (int t = 0; t < frames.Length; t++)
            if (runs[t].Scale > 0f) frames[t] = new Balconies.RunFrame(runs[t].Tangent, runs[t].Start, runs[t].Length);
        List<Balconies.DoorGap>? gaps = null;
        if (doors != null)
        {
            gaps = new List<Balconies.DoorGap>(doors.Length);
            foreach (var d in doors)
                // a glazed front (Span, #1292; on main doors too since #2262) is kept clear across its whole width: its
                // fascia, awning and a pharmacy's cross stand there
                gaps.Add(new Balconies.DoorGap(d.Position, d.Outward, Math.Max(d.Width, d.Span), d.Height,
                    d.Shop != Loot.ShopType.None || d.Bank || d.Venue != 0 || d.Unit || d.Span > 0f));
        }
        return Balconies.Plan(b, index, style, storey, count, frames, cover, gaps);
    }

    /// <summary>Draws a building's planned balconies into <paramref name="sink"/>: slabs, railings, fins, ledges, flower boxes.</summary>
    private static void AppendBalconies(List<Balconies.Balcony> plan, Balconies.BalconyStyle style, uint seed, FacadeSink sink)
    {
        foreach (var bc in plan)
        {
            Vector3 P(float a, float up, float o) => bc.Origin + bc.Along * a + Vector3.Up * (bc.Floor + up) + bc.Out * o;
            float a0 = bc.Start, a1 = bc.End;
            switch (bc.Kind)
            {
                case BalconyKind.French:
                {
                    // a stone ledge under the window's sill and a wrought-iron rail across the window
                    float sill = style.Frame.Position.Y * bc.Storey;
                    // (seen from the street: no ledge ends, the rail's front only, no returns: 6 triangles)
                    Block(sink, P, a0 - 0.08f, a1 + 0.08f, sill - 0.14f, sill - 0.02f, 0f, 0.28f, Concrete, false, ends: false);
                    Panel(sink, P, a0, a1, sill - 0.02f, sill + 0.55f, 0.24f, style.Railing, style.Rail, twoSided: false);
                    if (style.Flowers) FlowerBox(sink, P, a0 + 0.04f, a1 - 0.04f, sill - 0.02f, 0.02f, 0.2f, style.Bloom, Terracotta);
                    break;
                }
                case BalconyKind.Sill:
                {
                    float sill = style.Frame.Position.Y * bc.Storey;
                    FlowerBox(sink, P, a0 + 0.02f, a1 - 0.02f, sill - 0.02f, 0.02f, 0.22f, style.Bloom, style.Rail);
                    break;
                }
                default:
                {
                    bool chalet = bc.Kind == BalconyKind.Chalet;
                    float depth = style.Depth, slab = chalet ? 0.2f : 0.16f, rail = chalet ? 1.05f : 1.0f;
                    // the slab, its top level with the storey's floor
                    Block(sink, P, a0, a1, -slab, 0f, 0f, depth, style.Slab, true);
                    // the railing round its three open sides, its top rail or coping
                    float r0 = a0 + 0.04f, r1 = a1 - 0.04f, ro = depth - 0.05f;
                    Panel(sink, P, r0, r1, 0f, rail, ro, style.Railing, style.Rail);
                    if (!bc.FinStart) Panel(sink, P, r0, r0, 0f, rail, ro, style.Railing, style.Rail, 0f, twoSided: false);
                    if (!bc.FinEnd) Panel(sink, P, r1, r1, 0f, rail, ro, style.Railing, style.Rail, 0f, twoSided: false, atEnd: true);
                    var cap = style.Railing == RailingKind.Glass ? Metals[3] : style.Railing == RailingKind.Parapet ? Concrete : style.Rail;
                    Block(sink, P, a0, a1, rail, rail + 0.05f, ro - 0.03f, ro + 0.03f, cap, false, ends: false, back: false);
                    // fins between loggias, up to the next slab (or under the eave on the top storey)
                    float finTop = bc.Top ? bc.Storey * 0.85f : bc.Storey - slab;
                    if (bc.FinStart) Block(sink, P, a0 - 0.18f, a0, -slab, finTop, 0f, depth, style.Slab, false);
                    if (bc.FinEnd) Block(sink, P, a1, a1 + 0.18f, -slab, finTop, 0f, depth, style.Slab, false);
                    // a chalet's geraniums along its railing, outside, on brackets; about one balcony in three bare
                    if (style.Flowers && chalet && Odds(seed, 40 + (int)(a0 * 10f) + 7 * (int)bc.Floor) >= 0.3f)
                        FlowerBox(sink, P, a0 + 0.3f, a1 - 0.3f, rail - 0.32f, depth + 0.02f, 0.22f, style.Bloom, style.Rail);
                    else if (style.Flowers && !chalet && Odds(seed, (int)(a0 * 10f) + (int)bc.Floor) < 0.5f)
                        FlowerBox(sink, P, a0 + 0.2f, Mathf.Min(a1 - 0.2f, a0 + 1.4f), rail - 0.3f, depth + 0.02f, 0.2f, style.Bloom, Terracotta);
                    // its awning (#3253), under the storey's ceiling, its canvas sloping out over the balcony
                    if (style.Awning >= 0 && bc.Kind is BalconyKind.Slab or BalconyKind.Band && Balconies.AwningOn(seed, a0, bc.Floor))
                        Awning(sink, P, a0 + 0.05f, a1 - 0.05f, bc.Storey, depth, style.Awning, Odds(seed, 61 + (int)(a0 * 10f) + 17 * (int)bc.Floor));
                    break;
                }
            }
        }
    }

    /// <summary>
    /// An awning's canvas (#3253), both sides: from the wall 0.3 m under the storey's ceiling down and out to just inside
    /// the balcony's front. UV = (metres along, -1 - its share of the way out), UV2 = (<paramref name="code"/> + the balcony's
    /// own fraction, AwningFlag); the shader leaves out what is rolled in and colours the rest.
    /// </summary>
    private static void Awning(FacadeSink sink, Func<float, float, float, Vector3> P, float a0, float a1, float storey, float depth,
        int code, float own)
    {
        if (a1 - a0 < 0.6f || storey < 2.4f) return;
        float top = storey - 0.3f, reach = depth - 0.08f, drop = MathF.Min(0.6f, 0.4f * reach);
        var along = (P(1f, 0f, 0f) - P(0f, 0f, 0f)).Normalized();
        var out_ = (P(0f, 0f, 1f) - P(0f, 0f, 0f)).Normalized();
        var p0 = P(a0, top, 0.02f);
        var up = (out_ * drop + Vector3.Up * reach).Normalized();
        float x = code + Mathf.Clamp(own, 0f, 0.99f);
        (Vector2, Vector2, Vector4) Attr(Vector3 p) =>
            (new Vector2((p - p0).Dot(along), -1f - Mathf.Clamp((p - p0).Dot(out_) / (reach - 0.02f), 0f, 1f)), new Vector2(x, Balconies.AwningFlag), Vector4.Zero);
        var canvas = new Color(1f, 1f, 1f);
        Vector3 a = p0, b = P(a1, top, 0.02f), c = P(a1, top - drop, reach), d = P(a0, top - drop, reach);
        Face(sink, a, b, c, d, up, canvas, Attr);
        Face(sink, a, b, c, d, -up, canvas, Attr);
    }

    /// <summary>
    /// A box from the wall (along a0..a1, up u0..u1 over the floor, out o0..o1), its faces wound outward and none against
    /// the wall; <paramref name="under"/> draws its underside (a slab's soffit), shaded.
    /// </summary>
    private static void Block(FacadeSink sink, Func<float, float, float, Vector3> P, float a0, float a1, float u0, float u1,
        float o0, float o1, Color color, bool under, bool ends = true, bool back = true)
    {
        var along = (P(1f, 0f, 0f) - P(0f, 0f, 0f)).Normalized();
        var out_ = (P(0f, 0f, 1f) - P(0f, 0f, 0f)).Normalized();
        color.A = 1f;
        var side = color * 0.88f;
        side.A = 1f;
        Face(sink, P(a0, u1, o0), P(a1, u1, o0), P(a1, u1, o1), P(a0, u1, o1), Vector3.Up, color, Plain);
        Face(sink, P(a0, u0, o1), P(a1, u0, o1), P(a1, u1, o1), P(a0, u1, o1), out_, color, Plain);
        if (ends)
        {
            Face(sink, P(a0, u0, o0), P(a0, u1, o0), P(a0, u1, o1), P(a0, u0, o1), -along, side, Plain);
            Face(sink, P(a1, u0, o0), P(a1, u1, o0), P(a1, u1, o1), P(a1, u0, o1), along, side, Plain);
        }
        if (back && o0 > 0.001f) Face(sink, P(a0, u0, o0), P(a1, u0, o0), P(a1, u1, o0), P(a0, u1, o0), -out_, side, Plain);
        if (under)
        {
            var soffit = color * 0.78f;
            soffit.A = 1f;
            Face(sink, P(a0, u0, o0), P(a1, u0, o0), P(a1, u0, o1), P(a0, u0, o1), Vector3.Down, soffit, Plain);
        }
    }

    /// <summary>
    /// A railing panel, both sides: along the wall at <paramref name="o"/> out (a0..a1), or, with <paramref name="o0"/>, across
    /// from the wall to <paramref name="o"/> at a0. UV = (metres along it, -1 - metres up), UV2 = (its kind, RailingFlag).
    /// </summary>
    private static void Panel(FacadeSink sink, Func<float, float, float, Vector3> P, float a0, float a1, float u0, float u1, float o,
        Balconies.RailingKind kind, Color color, float o0 = float.NaN, bool twoSided = true, bool atEnd = false)
    {
        bool across = !float.IsNaN(o0);
        var p0 = across ? P(a0, u0, o0) : P(a0, u0, o);
        var p1 = across ? P(a0, u0, o) : P(a1, u0, o);
        var p2 = across ? P(a0, u1, o) : P(a1, u1, o);
        var p3 = across ? P(a0, u1, o0) : P(a0, u1, o);
        var dir = (p1 - p0).Normalized();
        float baseY = p0.Y;
        color.A = 1f;
        (Vector2, Vector2, Vector4) Attr(Vector3 p) =>
            (new Vector2((p - p0).Dot(dir), -1f - (p.Y - baseY)), new Vector2((float)kind, RailingFlag), Vector4.Zero);
        // the outward side faces away from the wall, or, across, away from the balcony (-along at its start, +along at its end)
        var along = (P(1f, 0f, 0f) - P(0f, 0f, 0f)).Normalized();
        var outward = !across ? (P(0f, 0f, 1f) - P(0f, 0f, 0f)).Normalized() : atEnd ? along : -along;
        Face(sink, p0, p1, p2, p3, outward, color, Attr);
        if (twoSided) Face(sink, p0, p1, p2, p3, -outward, color, Attr);
    }

    /// <summary>
    /// A flower box on a sill or a railing (along a0..a1, its top at <paramref name="u"/>, from <paramref name="o0"/> out
    /// <paramref name="depth"/>) and the geraniums standing out of it, whose blooms are the shader's (FlowerFlag).
    /// </summary>
    private static void FlowerBox(FacadeSink sink, Func<float, float, float, Vector3> P, float a0, float a1, float u, float o0,
        float depth, int bloom, Color box)
    {
        if (a1 - a0 < 0.3f) return;
        Block(sink, P, a0, a1, u - 0.18f, u, o0, o0 + depth, box, false, ends: false, back: false);
        // the plants: a rounded mass over the box, front, top and ends
        var along = (P(1f, 0f, 0f) - P(0f, 0f, 0f)).Normalized();
        var out_ = (P(0f, 0f, 1f) - P(0f, 0f, 0f)).Normalized();
        float h = 0.24f, f0 = o0 + 0.02f, f1 = o0 + depth + 0.05f;
        var origin = P(a0, u, f0);
        (Vector2, Vector2, Vector4) Attr(Vector3 p) =>
            (new Vector2((p - origin).Dot(along) + (p - origin).Dot(out_) * 0.7f, -1f - (p.Y - origin.Y)), new Vector2(bloom, FlowerFlag), Vector4.Zero);
        var leaf = new Color(0.20f, 0.36f, 0.12f).SrgbToLinear();
        Face(sink, P(a0 - 0.03f, u, f1), P(a1 + 0.03f, u, f1), P(a1, u + h, f1 - 0.06f), P(a0, u + h, f1 - 0.06f), out_ + Vector3.Up * 0.2f, leaf, Attr);
        Face(sink, P(a0, u + h, f0), P(a1, u + h, f0), P(a1, u + h, f1 - 0.06f), P(a0, u + h, f1 - 0.06f), Vector3.Up, leaf, Attr);
    }
}
