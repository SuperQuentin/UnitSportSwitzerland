using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

// Balconies (#2255, S3 of #2250; docs/notes/terrain/balconies.md): real geometry on the facades of blocks of flats and houses,
// by their era (GWR year) and kind, built once with the tile's building mesh at MeshDetail.High (Cartoon), like the roof
// overhangs. Nothing here moves or is rebuilt per frame; the railings' bars, boards and wrought iron and the geraniums are
// the building shader's (UV2.y RailingFlag / FlowerFlag), so a balcony costs a few dozen triangles.
public static partial class BuildingMeshBuilder
{
    /// <summary>What a building's balconies are.</summary>
    public enum BalconyKind : byte
    {
        None,
        /// <summary>A rail across a window at its sill, on a stone ledge (old town houses).</summary>
        French,
        /// <summary>A flower box on a window's sill, and nothing else.</summary>
        Sill,
        /// <summary>A cantilevered slab over two window columns, stacked storey over storey.</summary>
        Slab,
        /// <summary>One slab along the whole facade at every storey (1960s-80s blocks).</summary>
        Band,
        /// <summary>A band with fins between the flats: the loggia look of 1960s-80s blocks.</summary>
        Loggia,
        /// <summary>A chalet's wide timber balcony along its sunny front, cut-board railing and geraniums.</summary>
        Chalet,
    }

    /// <summary>A railing's look, the shader's pattern (UV2.x of its panels).</summary>
    public enum RailingKind : byte { Glass = 0, Bars = 1, Parapet = 2, Boards = 3, Wrought = 4 }

    /// <summary>UV2.y of a railing panel (UV = metres along, -1 - metres up) and of a flower box's blooms (UV2.x their colours).</summary>
    public const float RailingFlag = -2f, FlowerFlag = -3f;

    /// <summary>A building's balcony dress: the kind, its railing, how deep it reaches, flowers, colours (linear).</summary>
    public readonly record struct BalconyStyle(BalconyKind Kind, RailingKind Railing, float Depth, bool Flowers, Color Slab, Color Rail, int Bloom)
    {
        public static readonly BalconyStyle None = new(BalconyKind.None, RailingKind.Bars, 0f, false, default, default, 0);
    }

    /// <summary>
    /// One balcony, French rail or flower box on a wall: its wall point at the floor (along the wall's axis from
    /// <see cref="Start"/> to <see cref="End"/>, metres), the floor's height, the wall's outward normal and axis, and for a
    /// loggia the fins at its ends.
    /// </summary>
    public readonly record struct Balcony(Vector3 Origin, Vector3 Along, Vector3 Out, float Start, float End, float Floor,
        float Storey, BalconyKind Kind, bool FinStart, bool FinEnd, bool Top);

    private static readonly Color Concrete = new Color(0.80f, 0.79f, 0.76f).SrgbToLinear();
    private static readonly Color[] Metals =
    [
        new Color(0.20f, 0.21f, 0.22f).SrgbToLinear(), // anthracite
        new Color(0.88f, 0.88f, 0.86f).SrgbToLinear(), // white
        new Color(0.24f, 0.33f, 0.27f).SrgbToLinear(), // fir green
        new Color(0.50f, 0.52f, 0.54f).SrgbToLinear(), // galvanised
    ];
    private static readonly Color[] Parapets =
    [
        new Color(0.62f, 0.63f, 0.62f).SrgbToLinear(), // Eternit grey
        new Color(0.80f, 0.62f, 0.32f).SrgbToLinear(), // ochre
        new Color(0.66f, 0.38f, 0.22f).SrgbToLinear(), // burnt orange
        new Color(0.52f, 0.53f, 0.38f).SrgbToLinear(), // olive
        new Color(0.88f, 0.87f, 0.84f).SrgbToLinear(), // white
        new Color(0.45f, 0.33f, 0.25f).SrgbToLinear(), // brown
    ];
    private static readonly Color Glazing = new Color(0.46f, 0.58f, 0.60f).SrgbToLinear();
    private static readonly Color WroughtIron = new Color(0.08f, 0.08f, 0.09f).SrgbToLinear();
    private static readonly Color Honey = new Color(0.50f, 0.32f, 0.17f).SrgbToLinear();
    private static readonly Color Burnt = new Color(0.29f, 0.18f, 0.10f).SrgbToLinear();
    private static readonly Color Terracotta = new Color(0.62f, 0.31f, 0.20f).SrgbToLinear();

    private static float Odds(uint seed, int salt) => ((seed ^ (uint)salt * 0x9E3779B9u) * 2654435761u >> 8) / 16777216f;

    /// <summary>
    /// A building's balcony style from its kind, era (GWR year; none known on most old ones), roof and regional look. The
    /// eras follow Swiss housing: old town houses with French balconies and flower boxes; small slabs with bar railings
    /// between the wars and after; the 1960s-80s blocks' continuous bands and loggias with Eternit or painted parapets;
    /// bar railings again from the late 80s; deep glass-railed slabs since 2005.
    /// </summary>
    public static BalconyStyle StyleOf(Building b, RegionalLook look, bool pitched, uint seed, int storeys)
    {
        if (storeys < 2) return BalconyStyle.None;
        float r = Odds(seed, 1);
        var metal = Metals[(int)(Odds(seed, 2) * Metals.Length) % Metals.Length];
        int bloom = (int)(Odds(seed, 3) * 4f) % 4;
        if (look is RegionalLook.Chalet or RegionalLook.DarkChalet)
        {
            var wood = look == RegionalLook.DarkChalet ? Burnt : Honey;
            return new BalconyStyle(BalconyKind.Chalet, RailingKind.Boards, 1.25f, true, wood, wood, bloom);
        }
        if (look == RegionalLook.TicinoStone)
            return r < 0.45f ? new BalconyStyle(BalconyKind.French, RailingKind.Wrought, 0.25f, r < 0.25f, Concrete, WroughtIron, bloom)
                : r < 0.75f ? new BalconyStyle(BalconyKind.Sill, RailingKind.Wrought, 0f, true, Concrete, Terracotta, bloom)
                : BalconyStyle.None;

        int year = b.YearBuilt;
        bool old = year is > 0 and < 1920 || year == 0 && pitched;
        if (b.Kind == BuildingKind.Commercial)
            return old && r < 0.4f ? new BalconyStyle(BalconyKind.French, RailingKind.Wrought, 0.25f, false, Concrete, WroughtIron, bloom)
                : BalconyStyle.None;
        if (b.Kind is not (BuildingKind.House or BuildingKind.Apartment)) return BalconyStyle.None;
        bool house = b.Kind == BuildingKind.House;

        if (old)
            return r < (house ? 0.40f : 0.55f) ? new BalconyStyle(BalconyKind.French, RailingKind.Wrought, 0.25f, Odds(seed, 4) < 0.35f, Concrete, WroughtIron, bloom)
                : r < 0.80f ? new BalconyStyle(BalconyKind.Sill, RailingKind.Wrought, 0f, true, Concrete, Terracotta, bloom)
                : BalconyStyle.None;
        if (year is > 0 and < 1946)
            return r < 0.7f ? new BalconyStyle(BalconyKind.Slab, RailingKind.Bars, 1.1f, Odds(seed, 4) < 0.25f, Concrete, metal, bloom) : BalconyStyle.None;
        if (year is > 0 and < 1960)
            return r < 0.85f ? new BalconyStyle(BalconyKind.Slab, RailingKind.Bars, 1.3f, Odds(seed, 4) < 0.2f, Concrete, metal, bloom) : BalconyStyle.None;
        // the 1960s-80s blocks; a flat roof of no known year is most likely one of them
        if (year is >= 1960 and < 1986 || year == 0)
        {
            var parapet = Parapets[(int)(Odds(seed, 5) * Parapets.Length) % Parapets.Length];
            if (house) return r < 0.75f ? new BalconyStyle(BalconyKind.Slab, RailingKind.Parapet, 1.4f, false, Concrete, parapet, bloom) : BalconyStyle.None;
            return r < 0.45f ? new BalconyStyle(BalconyKind.Band, RailingKind.Parapet, 1.5f, false, Concrete, parapet, bloom)
                : r < 0.75f ? new BalconyStyle(BalconyKind.Loggia, RailingKind.Parapet, 1.6f, false, Concrete, parapet, bloom)
                : r < 0.92f ? new BalconyStyle(BalconyKind.Slab, RailingKind.Bars, 1.5f, false, Concrete, metal, bloom)
                : BalconyStyle.None;
        }
        if (year < 2006)
            return r < 0.85f ? new BalconyStyle(BalconyKind.Slab, r < 0.3f ? RailingKind.Glass : RailingKind.Bars, 1.7f, false, Concrete,
                r < 0.3f ? Glazing : metal, bloom) : BalconyStyle.None;
        return r < 0.4f && !house ? new BalconyStyle(BalconyKind.Band, RailingKind.Glass, 2.0f, false, Concrete, Glazing, bloom)
            : r < 0.9f ? new BalconyStyle(BalconyKind.Slab, RailingKind.Glass, 2.0f, false, Concrete, Glazing, bloom)
            : BalconyStyle.None;
    }

    /// <summary>
    /// A building's regional look and balcony style as <see cref="Build(BuildingTile, Styles.MeshDetail, DoorSpot[])"/> dresses
    /// it, for a building that is neither a castle, a church's part nor a typed one (tests, the showcase).
    /// </summary>
    public static (RegionalLook Look, BalconyStyle Style) DressOf(BuildingTile tile, int index)
    {
        var b = tile.Buildings[index];
        bool pitched = StyleRoofPitched(b);
        string canton = RegionalLooks.CantonOf(tile);
        var look = canton.Length > 0 ? RegionalLooks.Of(RegionalLooks.MountainVillage(canton, b.MinY), b, pitched) : RegionalLook.None;
        return (look, StyleOf(b, look, pitched, OntarioSeed(b, index), Storeys(b).Count));
    }

    /// <summary>How much a wall faces the sun: south 1, west 0.4, north -1 (z is south, x east).</summary>
    private static float Sunny(Vector3 out_) => out_.Z - 0.4f * out_.X;

    /// <summary>One wall run of a building, for the balcony planner: its frame, its outermost plane and its shape (u, y).</summary>
    private sealed class RunShape
    {
        public Vector3 Tangent, Out;
        public float Start, Length, Offset = float.MinValue;
        public int Columns;
        public readonly List<(Vector2 A, Vector2 B, Vector2 C)> Tris = new();

        public bool Has(float u, float y)
        {
            foreach (var (a, b, c) in Tris)
            {
                float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (MathF.Abs(area) < 1e-6f) continue;
                float w1 = ((u - a.X) * (c.Y - a.Y) - (y - a.Y) * (c.X - a.X)) / area;
                float w2 = ((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (u - a.X)) / area;
                if (w1 >= -0.01f && w2 >= -0.01f && w1 + w2 <= 1.01f) return true;
            }
            return false;
        }

        public Vector3 At(float u, float y) => Tangent * (Start + u) + Out * Offset + Vector3.Up * y;
    }

    /// <summary>The planner's input, for tests and the showcase: a solid's runs computed here.</summary>
    public static List<Balcony> PlanBalconies(BuildingTile tile, int index, BalconyStyle style, RoofCover cover, DoorSpot[]? doors = null)
    {
        var b = tile.Buildings[index];
        var runs = new List<WallRun>();
        WallRuns(b, float.MaxValue, runs);
        return PlanBalconies(b, index, style, runs, cover, doors);
    }

    /// <summary>
    /// Where a building's balconies go. From the first storey up (a ground floor's doors and shop fronts are never under
    /// one), on wall runs with whole window columns: slabs, bands and chalet balconies on the walls that face the sun
    /// (south to west; on a block with none, its sunniest wall if it is not north), French rails and flower boxes on any.
    /// A balcony is dropped where the wall does not stand behind its whole width and its floor's windows, where a roof
    /// (a neighbour's, or a lower wing's) is under or around it, and on the first storey over a door with a sign or a
    /// shop front (its sign hangs there) or a door too tall for it.
    /// </summary>
    private static List<Balcony> PlanBalconies(Building b, int index, BalconyStyle style, List<WallRun> runs, RoofCover cover, DoorSpot[]? doors)
    {
        var plan = new List<Balcony>();
        if (style.Kind == BalconyKind.None) return plan;
        var (storey, count) = Storeys(b);
        if (count < 2 || storey < 2.2f) return plan;

        // the runs with window columns, each with its outermost plane and its shape in (u, y)
        var shapes = new Dictionary<(float, float, float), RunShape>();
        for (int t = 0; t < b.TriangleCount && t < runs.Count; t++)
        {
            var run = runs[t];
            if (run.Scale <= 0f || run.Length < WindowSpacing * 0.9f) continue;
            var (a, c, d) = b.Tri(t);
            if (IsRoof(a, c, d, float.MaxValue)) continue;
            var key = (run.Tangent.X, run.Tangent.Z, run.Start);
            if (!shapes.TryGetValue(key, out var s))
            {
                shapes[key] = s = new RunShape
                {
                    Tangent = run.Tangent, Out = new Vector3(run.Tangent.Z, 0f, -run.Tangent.X), Start = run.Start,
                    Length = run.Length, Columns = Mathf.RoundToInt(run.Length / WindowSpacing),
                };
            }
            foreach (var p in new[] { a, c, d }) s.Offset = Mathf.Max(s.Offset, p.Dot(s.Out));
            Vector2 Uy(Vector3 p) => new(p.Dot(s.Tangent) - s.Start, p.Y);
            s.Tris.Add((Uy(a), Uy(c), Uy(d)));
        }
        if (shapes.Count == 0) return plan;

        bool sunOnly = style.Kind is BalconyKind.Slab or BalconyKind.Band or BalconyKind.Loggia or BalconyKind.Chalet;
        float sunniest = float.MinValue;
        foreach (var s in shapes.Values)
            if (s.Columns >= 2) sunniest = Mathf.Max(sunniest, Sunny(s.Out));
        bool house = b.Kind == BuildingKind.House;
        int housePlaced = 0;

        foreach (var s in shapes.Values)
        {
            float sun = Sunny(s.Out);
            if (sunOnly && !(sun > 0.2f || sun == sunniest && sun > -0.3f && s.Columns >= 2)) continue;
            float colW = s.Length / Mathf.Max(1, s.Columns);
            // the spans along the run, in metres from its start
            var spans = new List<(float A0, float A1, bool FinA, bool FinB)>();
            switch (style.Kind)
            {
                case BalconyKind.Slab:
                {
                    if (s.Columns < 2) break;
                    int groups = house ? 1 : Math.Max(1, (s.Columns + 1) / 3);
                    int used = Math.Min(s.Columns, 3 * groups - 1);
                    int start = (s.Columns - used) / 2;
                    for (int g = 0; g < groups; g++)
                    {
                        int c0 = start + 3 * g, c1 = Math.Min(c0 + 1, s.Columns - 1);
                        spans.Add((c0 * colW + 0.15f, (c1 + 1) * colW - 0.15f, false, false));
                    }
                    break;
                }
                case BalconyKind.Band:
                case BalconyKind.Chalet:
                    if (s.Columns >= 2) spans.Add((0.3f, s.Length - 0.3f, false, false));
                    break;
                case BalconyKind.Loggia:
                    // one loggia every two columns, fins between them
                    for (int c0 = 0; c0 + 1 < s.Columns; c0 += 2)
                        spans.Add((c0 * colW + (c0 == 0 ? 0.3f : 0.09f), (c0 + 2) * colW - (c0 + 2 >= s.Columns ? 0.3f : 0.09f), true, true));
                    break;
                case BalconyKind.French:
                case BalconyKind.Sill:
                    for (int c = 0; c < s.Columns; c++)
                        spans.Add(((c + 0.3f) * colW - 0.06f, (c + 0.7f) * colW + 0.06f, false, false));
                    break;
            }
            if (spans.Count == 0) continue;

            for (int k = 1; k < count; k++)
            {
                if (house && sunOnly && housePlaced >= 2) break;
                float floor = b.MinY + k * storey;
                bool top = k == count - 1;
                // French rails on a whole storey at once (the piano nobile always), flower boxes on some windows
                bool frenchRow = style.Kind == BalconyKind.French && (k == 1 || Odds((uint)index * 31u + (uint)k, 7) < 0.4f);
                for (int i = 0; i < spans.Count; i++)
                {
                    var (a0, a1, finA, finB) = spans[i];
                    var kind = style.Kind;
                    if (kind is BalconyKind.French or BalconyKind.Sill)
                    {
                        if (kind == BalconyKind.French && !frenchRow) kind = BalconyKind.Sill;
                        if (kind == BalconyKind.Sill && (!style.Flowers && style.Kind == BalconyKind.French
                            || Odds((uint)index * 131u + (uint)(k * 64 + i), 9) > 0.4f)) continue;
                    }
                    // the wall behind its whole width, from the floor up past the window's head
                    float lo = kind is BalconyKind.French or BalconyKind.Sill ? floor + 0.25f * storey : floor + 0.05f;
                    float hi = floor + 0.82f * storey;
                    if (!s.Has(a0, lo) || !s.Has(a1, lo) || !s.Has(a0, hi) || !s.Has(a1, hi) || !s.Has((a0 + a1) / 2, hi)) continue;
                    if (k == 1 && OverDoor(s, a0, a1, floor, doors)) continue;
                    float depth = kind == BalconyKind.Sill ? 0.25f : style.Depth;
                    if (kind is not (BalconyKind.French or BalconyKind.Sill) && RoofAround(s, a0, a1, depth, b.MinY, cover)) continue;
                    plan.Add(new Balcony(s.At(0f, 0f) with { Y = 0f }, s.Tangent, s.Out, a0, a1, floor, storey, kind, finA, finB, top));
                    if (house && sunOnly) housePlaced++;
                }
            }
        }
        return plan;
    }

    /// <summary>Whether a first-storey balcony would sit over a door it must keep clear: a shop's, a venue's or a bank's (its sign), or one whose head reaches the floor.</summary>
    private static bool OverDoor(RunShape s, float a0, float a1, float floor, DoorSpot[]? doors)
    {
        if (doors == null) return false;
        foreach (var d in doors)
        {
            if (d.Width <= 0f || d.Outward.Dot(s.Out) < 0.9f || MathF.Abs(d.Position.Dot(s.Out) - s.Offset) > 0.8f) continue;
            float u = d.Position.Dot(s.Tangent) - s.Start;
            if (u + d.Width / 2 + 1.2f < a0 || u - d.Width / 2 - 1.2f > a1) continue;
            bool signed = d.Shop != Loot.ShopType.None || d.Bank || d.Venue != 0 || d.Unit || d.Span > 0f;
            if (signed || d.Position.Y + d.Height + 0.4f > floor - 0.2f) return true;
        }
        return false;
    }

    /// <summary>Whether any roof (the building's own lower wing, a neighbour's) is under or round a balcony's reach: then it is not built.</summary>
    private static bool RoofAround(RunShape s, float a0, float a1, float depth, float baseY, RoofCover cover)
    {
        for (int i = 0; i <= 2; i++)
        {
            float u = Mathf.Lerp(a0, a1, i / 2f);
            foreach (float o in new[] { 0.3f, depth + 0.3f })
            {
                var p = s.At(u, 0f) + s.Out * o;
                if (cover.HeightAt(p.X, p.Z, -1, default) > baseY + 1f) return true;
            }
        }
        return false;
    }

    /// <summary>Draws a building's planned balconies into <paramref name="sink"/>: slabs, railings, fins, ledges, flower boxes.</summary>
    private static void AppendBalconies(List<Balcony> plan, BalconyStyle style, uint seed, FacadeSink sink)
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
                    float sill = 0.32f * bc.Storey;
                    Block(sink, P, a0 - 0.08f, a1 + 0.08f, sill - 0.14f, sill - 0.02f, 0f, 0.28f, Concrete, false);
                    Panel(sink, P, a0, a1, sill - 0.02f, sill + 0.55f, 0.24f, style.Railing, style.Rail);
                    Panel(sink, P, a0, a0, sill - 0.02f, sill + 0.55f, 0.24f, style.Railing, style.Rail, 0f);
                    Panel(sink, P, a1, a1, sill - 0.02f, sill + 0.55f, 0.24f, style.Railing, style.Rail, 0f);
                    if (style.Flowers) FlowerBox(sink, P, a0 + 0.04f, a1 - 0.04f, sill - 0.02f, 0.02f, 0.2f, style.Bloom, Terracotta);
                    break;
                }
                case BalconyKind.Sill:
                {
                    float sill = 0.32f * bc.Storey;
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
                    if (!bc.FinStart) Panel(sink, P, r0, r0, 0f, rail, ro, style.Railing, style.Rail, 0f);
                    if (!bc.FinEnd) Panel(sink, P, r1, r1, 0f, rail, ro, style.Railing, style.Rail, 0f);
                    var cap = style.Railing == RailingKind.Glass ? Metals[3] : style.Railing == RailingKind.Parapet ? Concrete : style.Rail;
                    Block(sink, P, a0, a1, rail, rail + 0.05f, ro - 0.03f, ro + 0.03f, cap, false);
                    // fins between loggias, up to the next slab (or under the eave on the top storey)
                    float finTop = bc.Top ? bc.Storey * 0.85f : bc.Storey - slab;
                    if (bc.FinStart) Block(sink, P, a0 - 0.18f, a0, -slab, finTop, 0f, depth, style.Slab, false);
                    if (bc.FinEnd) Block(sink, P, a1, a1 + 0.18f, -slab, finTop, 0f, depth, style.Slab, false);
                    // a chalet's geraniums along its railing, outside, on brackets
                    if (style.Flowers && chalet)
                        FlowerBox(sink, P, a0 + 0.3f, a1 - 0.3f, rail - 0.32f, depth + 0.02f, 0.22f, style.Bloom, style.Rail);
                    else if (style.Flowers && Odds(seed, (int)(a0 * 10f) + (int)bc.Floor) < 0.5f)
                        FlowerBox(sink, P, a0 + 0.2f, Mathf.Min(a1 - 0.2f, a0 + 1.4f), rail - 0.3f, depth + 0.02f, 0.2f, style.Bloom, Terracotta);
                    break;
                }
            }
        }
    }

    /// <summary>
    /// A box from the wall (along a0..a1, up u0..u1 over the floor, out o0..o1), its faces wound outward and none against
    /// the wall; <paramref name="under"/> draws its underside (a slab's soffit), shaded.
    /// </summary>
    private static void Block(FacadeSink sink, Func<float, float, float, Vector3> P, float a0, float a1, float u0, float u1,
        float o0, float o1, Color color, bool under)
    {
        var along = (P(1f, 0f, 0f) - P(0f, 0f, 0f)).Normalized();
        var out_ = (P(0f, 0f, 1f) - P(0f, 0f, 0f)).Normalized();
        color.A = 1f;
        var side = color * 0.88f;
        side.A = 1f;
        Face(sink, P(a0, u1, o0), P(a1, u1, o0), P(a1, u1, o1), P(a0, u1, o1), Vector3.Up, color, Plain);
        Face(sink, P(a0, u0, o1), P(a1, u0, o1), P(a1, u1, o1), P(a0, u1, o1), out_, color, Plain);
        Face(sink, P(a0, u0, o0), P(a0, u1, o0), P(a0, u1, o1), P(a0, u0, o1), -along, side, Plain);
        Face(sink, P(a1, u0, o0), P(a1, u1, o0), P(a1, u1, o1), P(a1, u0, o1), along, side, Plain);
        if (o0 > 0.001f) Face(sink, P(a0, u0, o0), P(a1, u0, o0), P(a1, u1, o0), P(a0, u1, o0), -out_, side, Plain);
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
        RailingKind kind, Color color, float o0 = float.NaN)
    {
        bool across = !float.IsNaN(o0);
        var p0 = across ? P(a0, u0, o0) : P(a0, u0, o);
        var p1 = across ? P(a0, u0, o) : P(a1, u0, o);
        var p2 = across ? P(a0, u1, o) : P(a1, u1, o);
        var p3 = across ? P(a0, u1, o0) : P(a0, u1, o);
        var dir = (p1 - p0).Normalized();
        var normal = dir.Cross(Vector3.Up);
        float baseY = p0.Y;
        color.A = 1f;
        (Vector2, Vector2, Vector4) Attr(Vector3 p) =>
            (new Vector2((p - p0).Dot(dir), -1f - (p.Y - baseY)), new Vector2((float)kind, RailingFlag), Vector4.Zero);
        Face(sink, p0, p1, p2, p3, normal, color, Attr);
        Face(sink, p0, p1, p2, p3, -normal, color, Attr);
    }

    /// <summary>
    /// A flower box on a sill or a railing (along a0..a1, its top at <paramref name="u"/>, from <paramref name="o0"/> out
    /// <paramref name="depth"/>) and the geraniums standing out of it, whose blooms are the shader's (FlowerFlag).
    /// </summary>
    private static void FlowerBox(FacadeSink sink, Func<float, float, float, Vector3> P, float a0, float a1, float u, float o0,
        float depth, int bloom, Color box)
    {
        if (a1 - a0 < 0.3f) return;
        Block(sink, P, a0, a1, u - 0.18f, u, o0, o0 + depth, box, true);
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
        Face(sink, P(a0 - 0.03f, u, f0), P(a0 - 0.03f, u, f1), P(a0, u + h, f1 - 0.06f), P(a0, u + h, f0), -along, leaf, Attr);
        Face(sink, P(a1 + 0.03f, u, f0), P(a1 + 0.03f, u, f1), P(a1, u + h, f1 - 0.06f), P(a1, u + h, f0), along, leaf, Attr);
    }
}
