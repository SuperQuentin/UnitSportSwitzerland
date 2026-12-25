using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Balconies (#2255, S3 of #2250; docs/notes/terrain/balconies.md): which a building gets by its era (GWR year) and kind, and
/// where they go on its facades. Pure: <c>BuildingMeshBuilder.Balconies.cs</c> hands in the wall runs and doors and draws
/// the result once with the tile's mesh at MeshDetail.High; nothing moves or is rebuilt per frame.
/// </summary>
public static class Balconies
{
    /// <summary>The window grid's column pitch, m (<c>BuildingMeshBuilder.WindowSpacing</c>, the shader's <c>window_spacing</c>).</summary>
    public const float WindowSpacing = 3.2f;

    /// <summary>A wall triangle's window run (<c>BuildingMeshBuilder.WallRuns</c>): its axis, where it starts along it, its length; length 0 for none.</summary>
    public readonly record struct RunFrame(Vector3 Tangent, float Start, float Length);

    /// <summary>A door a first-storey balcony keeps clear of: its sill's middle, its outward normal, size, and whether a sign or shop front hangs there.</summary>
    public readonly record struct DoorGap(Vector3 Position, Vector3 Outward, float Width, float Height, bool Signed);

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

    /// <summary>
    /// The most pieces one building gets (#2255's budget): a whole old-town block planned window by window reached 1 600,
    /// tripling its tile's triangles. Facades are taken whole, sunniest first, until the next would pass this.
    /// </summary>
    public const int MaxPieces = 48;

    /// <summary>
    /// The most pieces a housing-estate block gets (#2675): its bands go on every long facade and storey, a piece a wall run
    /// and storey; the Lignon snake's 1.1 km at 15 storeys is a few hundred. Its loggias come only on short facades.
    /// </summary>
    public const int EstateMaxPieces = 720;

    /// <summary>An estate block's facade at most this long, m, gets loggias (a piece every two columns); a longer one bands.</summary>
    public const float EstateLoggiaRunM = 40f;

    /// <summary>A building's balcony dress: the kind, its railing, how deep it reaches, flowers, colours (linear).</summary>
    public readonly record struct BalconyStyle(BalconyKind Kind, RailingKind Railing, float Depth, bool Flowers, Color Slab, Color Rail, int Bloom,
        Rect2 Window = default)
    {
        public static readonly BalconyStyle None = new(BalconyKind.None, RailingKind.Bars, 0f, false, default, default, 0);

        /// <summary>The wall's window in its cell (<see cref="WindowFrame"/>), the town facade's when none was given.</summary>
        public Rect2 Frame => Window.Size == Vector2.Zero ? TownWindow : Window;
    }

    /// <summary>The town facade's window in its cell, fractions of the column and the storey (the shader's reg 0 wlo, whi).</summary>
    public static readonly Rect2 TownWindow = new(0.30f, 0.32f, 0.40f, 0.44f);

    /// <summary>
    /// The window a wall's look draws in each cell, as fractions of its column (x) and storey (y), the shader's <c>wlo</c>
    /// and <c>whi</c> (building.gdshaderinc, "the opening in this window cell"): French rails and flower boxes go on it, so
    /// they sit on the look's own windows (#2572). Null for a look whose windows wander off the grid or that has none: a
    /// Valais valley house's small openings, each a little off its column, and a barn's, granary's or rustico's; old Valais
    /// stone houses seldom have either.
    /// </summary>
    public static Rect2? WindowFrame(RegionalLook wall) => wall switch
    {
        RegionalLook.None => TownWindow,
        RegionalLook.ValaisStone or RegionalLook.ValaisTimber or RegionalLook.Granary or RegionalLook.Barn or RegionalLook.Rustico => null,
        RegionalLook.Engadin or RegionalLook.EngadinFarm => new Rect2(0.33f, 0.30f, 0.34f, 0.44f),
        _ => new Rect2(0.36f, 0.36f, 0.28f, 0.36f),
    };

    /// <summary>
    /// One balcony, French rail or flower box on a wall: its wall point at the floor (along the wall's axis from
    /// <see cref="Start"/> to <see cref="End"/>, metres), the floor's height, the wall's outward normal and axis, and for a
    /// loggia the fins at its ends.
    /// </summary>
    public readonly record struct Balcony(Vector3 Origin, Vector3 Along, Vector3 Out, float Start, float End, float Floor,
        float Storey, BalconyKind Kind, bool FinStart, bool FinEnd, bool Top);

    internal static readonly Color Concrete = new Color(0.80f, 0.79f, 0.76f).SrgbToLinear();
    internal static readonly Color[] Metals =
    [
        new Color(0.20f, 0.21f, 0.22f).SrgbToLinear(), // anthracite
        new Color(0.88f, 0.88f, 0.86f).SrgbToLinear(), // white
        new Color(0.24f, 0.33f, 0.27f).SrgbToLinear(), // fir green
        new Color(0.50f, 0.52f, 0.54f).SrgbToLinear(), // galvanised
    ];
    internal static readonly Color[] Parapets =
    [
        new Color(0.62f, 0.63f, 0.62f).SrgbToLinear(), // Eternit grey
        new Color(0.80f, 0.62f, 0.32f).SrgbToLinear(), // ochre
        new Color(0.66f, 0.38f, 0.22f).SrgbToLinear(), // burnt orange
        new Color(0.52f, 0.53f, 0.38f).SrgbToLinear(), // olive
        new Color(0.88f, 0.87f, 0.84f).SrgbToLinear(), // white
        new Color(0.45f, 0.33f, 0.25f).SrgbToLinear(), // brown
    ];
    internal static readonly Color Glazing = new Color(0.46f, 0.58f, 0.60f).SrgbToLinear();
    internal static readonly Color WroughtIron = new Color(0.16f, 0.16f, 0.17f).SrgbToLinear();
    internal static readonly Color Honey = new Color(0.50f, 0.32f, 0.17f).SrgbToLinear();
    internal static readonly Color Burnt = new Color(0.29f, 0.18f, 0.10f).SrgbToLinear();
    internal static readonly Color Terracotta = new Color(0.62f, 0.31f, 0.20f).SrgbToLinear();

    internal static float Odds(uint seed, int salt) => ((seed ^ (uint)salt * 0x9E3779B9u) * 2654435761u >> 8) / 16777216f;

    /// <summary>
    /// A building's balcony style from its kind, era (GWR year; none known on most old ones), roof and regional look. The
    /// eras follow Swiss housing: old town houses with French balconies and flower boxes; small slabs with bar railings
    /// between the wars and after; the 1960s-80s blocks' continuous bands and loggias with Eternit or painted parapets;
    /// bar railings again from the late 80s; deep glass-railed slabs since 2005.
    /// </summary>
    public static BalconyStyle StyleOf(Building b, RegionalLook look, bool pitched, uint seed, int storeys, RegionalLook wall = RegionalLook.None,
        bool estate = false)
    {
        if (storeys < 2) return BalconyStyle.None;
        // the parts sit on the wall's own windows (#2572): a wall whose look has none on the grid gets none
        if (WindowFrame(wall) is not { } frame) return BalconyStyle.None;
        return (estate ? EstateStyle(seed) : StyleOf(b, look, pitched, seed)) with { Window = frame };
    }

    /// <summary>
    /// A housing-estate block's dress (#2675): always its continuous bands or loggias, the 1950s-80s blocks' parapets in
    /// Eternit grey, white or a colour; never none (Le Lignon, Onex, Meyrin, the Avanchets all have them).
    /// </summary>
    public static BalconyStyle EstateStyle(uint seed)
    {
        var parapet = Parapets[(int)(Odds(seed, 5) * Parapets.Length) % Parapets.Length];
        int bloom = (int)(Odds(seed, 3) * 4f) % 4;
        return Odds(seed, 1) < 0.55f
            ? new BalconyStyle(BalconyKind.Band, RailingKind.Parapet, 1.5f, false, Concrete, parapet, bloom)
            : new BalconyStyle(BalconyKind.Loggia, RailingKind.Parapet, 1.6f, false, Concrete, parapet, bloom);
    }

    private static BalconyStyle StyleOf(Building b, RegionalLook look, bool pitched, uint seed)
    {
        float r = Odds(seed, 1);
        var metal = Metals[(int)(Odds(seed, 2) * Metals.Length) % Metals.Length];
        int bloom = (int)(Odds(seed, 3) * 4f) % 4;
        if (look is RegionalLook.Chalet or RegionalLook.DarkChalet)
        {
            var wood = look == RegionalLook.DarkChalet ? Burnt : Honey;
            // a chalet's geraniums: mostly red, some red and white, a few pink; never petunias
            float g = Odds(seed, 3);
            int geraniums = g < 0.65f ? 0 : g < 0.85f ? 2 : 1;
            return new BalconyStyle(BalconyKind.Chalet, RailingKind.Boards, 1.25f, true, wood, wood, geraniums);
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

    /// <summary>How much a wall faces the sun: south 1, west 0.4, north -1 (z is south, x east).</summary>
    private static float Sunny(Vector3 out_) => out_.Z - 0.4f * out_.X;

    /// <summary>One wall run of a building, for the balcony planner: its frame, its outermost plane and its shape (u, y).</summary>
    internal sealed class RunShape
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

    /// <summary>
    /// Where a building's balconies go. From the first storey up (a ground floor's doors and shop fronts are never under
    /// one), on wall runs with whole window columns: slabs, bands and chalet balconies on the walls that face the sun
    /// (south to west; on a block with none, its sunniest wall if it is not north), French rails and flower boxes on any.
    /// A balcony is dropped where the wall does not stand behind its whole width and its floor's windows, where a roof
    /// (a neighbour's, or a lower wing's) is under or around it, and on the first storey over a door with a sign or a
    /// shop front (its sign hangs there) or a door too tall for it.
    /// </summary>
    public static List<Balcony> Plan(Building b, int index, BalconyStyle style, float storey, int count, IReadOnlyList<RunFrame> runs, RoofCover cover,
        IReadOnlyList<DoorGap>? doors = null, bool estate = false)
    {
        int maxPieces = estate ? EstateMaxPieces : MaxPieces;
        var plan = new List<Balcony>();
        if (style.Kind == BalconyKind.None) return plan;
        if (count < 2 || storey < 2.2f) return plan;

        // the runs with window columns, each with its outermost plane and its shape in (u, y)
        var shapes = new Dictionary<(float, float, float), RunShape>();
        for (int t = 0; t < b.TriangleCount && t < runs.Count; t++)
        {
            var run = runs[t];
            if (run.Length < WindowSpacing * 0.9f) continue;
            var (a, c, d) = b.Tri(t);
            var n = (c - a).Cross(d - a);
            if (n.LengthSquared() < 1e-12f || Mathf.Abs(n.Y) >= BuildingTriangles.RoofNormalY * n.Length()) continue;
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

        // an estate block's bands run on both long sides, as the blocks were built (flats through from front to back)
        bool sunOnly = !estate && style.Kind is BalconyKind.Slab or BalconyKind.Band or BalconyKind.Loggia or BalconyKind.Chalet;
        float sunniest = float.MinValue;
        foreach (var s in shapes.Values)
            if (s.Columns >= 2) sunniest = Mathf.Max(sunniest, Sunny(s.Out));
        bool house = b.Kind == BuildingKind.House;
        int housePlaced = 0;

        // the sunniest, then the longest facades first: a building's pieces stop at MaxPieces, whole facades at a time
        var order = new List<RunShape>(shapes.Values);
        order.Sort((x, y) => Sunny(y.Out) != Sunny(x.Out) ? Sunny(y.Out).CompareTo(Sunny(x.Out)) : y.Length.CompareTo(x.Length));
        var facade = new List<Balcony>();
        foreach (var s in order)
        {
            if (plan.Count >= maxPieces) break;
            facade.Clear();
            float sun = Sunny(s.Out);
            if (sunOnly && !(sun > 0.2f || sun == sunniest && sun > -0.3f && s.Columns >= 2)) continue;
            float colW = s.Length / Mathf.Max(1, s.Columns);
            // the spans along the run, in metres from its start
            var spans = new List<(float A0, float A1, bool FinA, bool FinB)>();
            // an estate block's long facade bands: a loggia every two columns would be a piece per flat
            var runKind = estate && style.Kind == BalconyKind.Loggia && s.Length > EstateLoggiaRunM ? BalconyKind.Band : style.Kind;
            switch (runKind)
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
                    var win = style.Frame;   // on the wall's own window (#2572)
                    for (int c = 0; c < s.Columns; c++)
                        spans.Add(((c + win.Position.X) * colW - 0.06f, (c + win.End.X) * colW + 0.06f, false, false));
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
                    var kind = runKind;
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
                    facade.Add(new Balcony(s.At(0f, 0f) with { Y = 0f }, s.Tangent, s.Out, a0, a1, floor, storey, kind, finA, finB, top));
                    if (house && sunOnly) housePlaced++;
                }
            }
            if (plan.Count + facade.Count <= maxPieces) plan.AddRange(facade);
        }
        return plan;
    }

    /// <summary>Whether a first-storey balcony would sit over a door it must keep clear: a shop's, a venue's or a bank's (its sign), or one whose head reaches the floor.</summary>
    private static bool OverDoor(RunShape s, float a0, float a1, float floor, IReadOnlyList<DoorGap>? doors)
    {
        if (doors == null) return false;
        foreach (var d in doors)
        {
            if (d.Width <= 0f || d.Outward.Dot(s.Out) < 0.9f || MathF.Abs(d.Position.Dot(s.Out) - s.Offset) > 0.8f) continue;
            float u = d.Position.Dot(s.Tangent) - s.Start;
            if (u + d.Width / 2 + 1.2f < a0 || u - d.Width / 2 - 1.2f > a1) continue;
            if (d.Signed || d.Position.Y + d.Height + 0.4f > floor - 0.2f) return true;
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

}
