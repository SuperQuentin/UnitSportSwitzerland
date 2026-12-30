using Godot;
using UnitSport.Avatar;
using UnitSport.Core;
using UnitSport.Occasions;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.World.Rules;

namespace UnitSport.Interiors;

/// <summary>
/// What a shop's glazed front wears (#2261, street life S7, <see cref="StreetShops"/>): its word on the fascia
/// (<see cref="VenueFront"/> paints the fascia in the kind's colour), a pharmacy's green cross out from the wall, a striped
/// awning over the glass, crates of fruit, buckets of flowers or a newspaper stand on the sidewalk. Built per tile into two
/// meshes, never one node per shop (<c>perf-static-city</c>): every prop of the tile's fronts in one vertex-coloured mesh with the
/// prop material (the cross lit at night through its lamp alpha), every word in one mesh of quads cut from a shared glyph atlas
/// (<see cref="ShopSignAtlas"/>), lit from behind at night. Drawn to <see cref="DrawnM"/> like the shop signs.
/// </summary>
public static class ShopDress
{
    /// <summary>How far the words and the props are drawn, m: the shop signs' range (#553).</summary>
    public const float DrawnM = 200f;

    /// <summary>
    /// A tile's dress is batched by square cells of this side, m: a draw range is measured to a mesh's middle, so one mesh
    /// for a whole tile hid every front more than <see cref="DrawnM"/> from the tile's middle. A cell's meshes are drawn to
    /// <see cref="DrawnM"/> plus its half diagonal, so each front shows to at least <see cref="DrawnM"/>.
    /// </summary>
    public const float CellM = 128f;

    /// <summary>A cell's draw range, m.</summary>
    public static readonly float CellRangeM = DrawnM + CellM * 0.7072f;

    /// <summary>The word's line height on the fascia (ascent to descent: capitals are about 0.6 of it), m, and the margin it keeps from the fascia's ends.</summary>
    public const float LetterH = 0.42f, LetterMargin = 0.25f;

    /// <summary>How far out an awning reaches, m, how far it falls over that, its valance, and how far off the wall it starts.</summary>
    public const float AwningOut = 1.2f, AwningDrop = 0.4f, Valance = 0.15f, AwningFrom = 0.10f;

    /// <summary>Whether a door wears a shop's dress: a glazed front with a kind and no venue.</summary>
    public static bool Has(DoorSpot d) => VenueFront.Has(d) && d.Front != ShopFrontKind.None && d.Venue <= 0;

    private static readonly Color Cream = PropColors.Matte(0.95f, 0.92f, 0.84f), Iron = PropColors.Matte(0.12f, 0.12f, 0.13f),
        Wood = PropColors.Matte(0.52f, 0.36f, 0.20f), Cross = PropColors.Lamp(0.10f, 0.85f, 0.30f), Leaf = PropColors.Matte(0.16f, 0.42f, 0.14f);

    private static readonly Color[] Fruit =
    {
        PropColors.Matte(0.80f, 0.10f, 0.08f), PropColors.Matte(0.95f, 0.55f, 0.08f), PropColors.Matte(0.55f, 0.75f, 0.15f),
        PropColors.Matte(0.95f, 0.85f, 0.20f), PropColors.Matte(0.45f, 0.12f, 0.35f),
    };

    private static readonly Color[] Blooms =
    {
        PropColors.Matte(0.90f, 0.20f, 0.35f), PropColors.Matte(0.98f, 0.85f, 0.25f), PropColors.Matte(0.70f, 0.40f, 0.85f),
        PropColors.Matte(0.98f, 0.98f, 0.96f), PropColors.Matte(0.98f, 0.50f, 0.15f),
    };

    /// <summary>
    /// The dress of a tile's shop fronts, in the tile's frame: the props mesh (prop material) and the words mesh (the atlas's
    /// material). Null when no door has a shop front. <paramref name="region"/> picks the words' language.
    /// </summary>
    /// <param name="posts">What stands on the street: the awnings give way to it (<see cref="AwningRoom"/>, #3372).</param>
    public static Node3D? Build(IEnumerable<DoorSpot> doors, StreetLanguage region, Material prop, Material letters, IReadOnlyList<StreetPost>? posts = null)
    {
        // the fronts by cell, in door order (the meshes' bytes follow the doors)
        var cells = new Dictionary<(int, int), List<(DoorSpot D, Transform3D Frame, string Word)>>();
        var shown = doors.Where(Has).ToList();
        var variants = StreetShops.SignVariants(shown.Select(d => (new Vector2(d.Position.X, d.Position.Z), d.Index, d.Front)).ToList());
        for (int i = 0; i < shown.Count; i++)
        {
            var d = shown[i];
            if (VenueSigns.Frame(d) is not { } frame) continue;
            var key = ((int)MathF.Floor(d.Position.X / CellM), (int)MathF.Floor(d.Position.Z / CellM));
            if (!cells.TryGetValue(key, out var list)) cells[key] = list = new();
            list.Add((d, frame, StreetShops.Word(d.Front, region, variants[i])));
        }
        if (cells.Count == 0) return null;
        var root = new Node3D { Name = "ShopDress" };
        foreach (var ((cx, cz), list) in cells)
        {
            var props = new MeshScratch();
            var words = new SurfaceTool();
            words.Begin(Mesh.PrimitiveType.Triangles);
            foreach (var (d, frame, word) in list) Add(d, frame, word, props, words, posts);
            if (props.Build() is { } propMesh && propMesh.GetSurfaceCount() > 0)
                root.AddChild(new MeshInstance3D
                {
                    Name = $"Props_{cx}_{cz}",
                    Mesh = propMesh,
                    MaterialOverride = prop,
                    Rotation = new Vector3(0, Mathf.Pi, 0),   // MeshScratch hands its meshes back turned half round
                    VisibilityRangeEnd = CellRangeM,
                });
            if (words.Commit() is { } wordMesh && wordMesh.GetSurfaceCount() > 0)
                root.AddChild(new MeshInstance3D
                {
                    Name = $"Words_{cx}_{cz}",
                    Mesh = wordMesh,
                    MaterialOverride = letters,
                    VisibilityRangeEnd = CellRangeM,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
        }
        return root.GetChildCount() == 0 ? null : Styles.ZoomRanges.TrackTree(root);
    }

    /// <summary>A front's striped awnings, none for most kinds: one over all its glass, less where a post stands (#3372).</summary>
    public static List<AwningRoom.Piece> AwningsOf(DoorSpot d, IReadOnlyList<StreetPost>? posts) =>
        StreetShops.HasAwning(d.Front, Seed(d)) ? AwningRoom.Around(d.Position, d.Outward, d.Span, AwningFrom + AwningOut, posts) : [];

    /// <summary>One front's word, cross, awning and goods into the tile's meshes.</summary>
    private static void Add(DoorSpot d, Transform3D frame, string word, MeshScratch props, SurfaceTool words, IReadOnlyList<StreetPost>? posts)
    {
        var basis = frame.Basis;
        void Box(float x, float y, float z, float w, float h, float dz, Color c, Basis? turn = null) =>
            props.Box(frame * new Vector3(x, y, z), new Vector3(w, h, dz), c, turn is { } t ? basis * t : basis);
        string seed = Seed(d);
        float half = d.Span / 2, top = d.FrontTop, edge = VenueFront.DoorEdge(d);
        var (fascia, ink) = StreetShops.Colors(d.Front);

        // the word, centred on the fascia's face
        Word(word, frame, d.Span, top + VenueFront.FasciaH / 2, 0.08f + WordProud, ink, words);

        // a pharmacy's green cross, out from the wall at the front's end, lit at night
        if (d.Front == ShopFrontKind.Pharmacy)
        {
            float x = half - 0.15f, y = top + VenueFront.FasciaH + 0.45f;
            Box(x, y, 0.30f, 0.06f, 0.06f, 0.60f, Iron);
            Box(x, y, 0.62f, 0.10f, 0.56f, 0.18f, Cross);
            Box(x, y, 0.62f, 0.10f, 0.18f, 0.56f, Cross);
        }

        // a sign sticking out at the first floor (#2278): an old town's iron bracket and board, a centre's lit box
        var sign = SignOf(d, seed);
        if (sign != Projecting.None)
        {
            float x = -half + 0.35f, y = top + VenueFront.FasciaH + SignOver;
            var board = PropColors.Matte(fascia.R, fascia.G, fascia.B);
            if (sign == Projecting.Board)
            {
                // the bracket out from a wall plate, a strut under it, a scroll at its end; the board hung from two rings
                Box(x, y, 0.06f, 0.10f, 0.30f, 0.04f, Iron);
                Box(x, y, 0.55f, 0.04f, 0.04f, 1.0f, Iron);
                var strut = new Basis(Vector3.Right, -0.55f);
                Box(x, y - 0.22f, 0.30f, 0.03f, 0.03f, 0.55f, Iron, strut);
                Box(x, y + 0.05f, 1.02f, 0.03f, 0.10f, 0.10f, Iron);
                Box(x, y - 0.06f, 0.35f, 0.02f, 0.10f, 0.02f, Iron);
                Box(x, y - 0.06f, 0.85f, 0.02f, 0.10f, 0.02f, Iron);
                Box(x, y - 0.11f - SignH / 2, 0.60f, 0.05f, SignH, SignW, board);
                SideWords(word, frame, x, y - 0.11f - SignH / 2, 0.60f, 0.031f, SignW, ink, words);
            }
            else
            {
                // a lit box on a short arm: a light panel in a fascia-coloured rim, lettered in the fascia's colour
                Box(x, y - 0.25f, 0.08f, 0.12f, 0.30f, 0.12f, Iron);
                Box(x, y - 0.25f, 0.62f, 0.15f, BoxH + 0.06f, BoxW + 0.06f, board);
                Box(x, y - 0.25f, 0.62f, 0.17f, BoxH - 0.06f, BoxW - 0.06f, PropColors.Lamp(0.96f, 0.94f, 0.86f));
                SideWords(word, frame, x, y - 0.25f, 0.62f, 0.09f, BoxW, fascia with { A = ink.A }, words);
            }
        }

        // a striped awning from the fascia's foot over the glass, its valance hanging at the front
        foreach (var piece in AwningsOf(d, posts))
        {
            // a shorter one falls less: the same slope
            float wide = piece.Span / 2, reach = piece.Out - AwningFrom, drop = AwningDrop * reach / AwningOut;
            int n = Math.Max(2, (int)MathF.Round(piece.Span / 0.45f));
            float sw = piece.Span / n, len = MathF.Sqrt(reach * reach + drop * drop);
            var tilt = new Basis(Vector3.Right, MathF.Atan2(AwningDrop, AwningOut));
            var stripe = Fnv.Unit(seed + "|stripe") < 0.5 ? Cream : PropColors.Matte(fascia.R, fascia.G, fascia.B);
            var other = PropColors.Matte(fascia.R, fascia.G, fascia.B);
            if (stripe == other) stripe = Cream;
            for (int k = 0; k < n; k++)
            {
                float x = piece.Along - wide + sw * (k + 0.5f);
                var c = k % 2 == 0 ? stripe : other;
                Box(x, top - drop / 2, AwningFrom + reach / 2, sw, 0.025f, len, c, tilt);
                Box(x, top - drop - Valance / 2, AwningFrom + reach, sw, Valance, 0.02f, c);
            }
            // the box it rolls into and two arms, under the canvas: centred in it, their faces lay 2.5 mm off the canvas's (#2310)
            // the box 1.5 cm past the canvas at each end: flush, their end faces fought
            Box(piece.Along, top + 0.02f, 0.14f, piece.Span + 0.03f, 0.10f, 0.10f, Iron);
            var under = tilt * new Vector3(0, -(0.025f + 0.03f) / 2 - 0.01f, 0);
            foreach (int side in new[] { -1, 1 })
                Box(piece.Along + side * (wide - 0.05f), top - drop / 2 + under.Y, AwningFrom + reach / 2 + under.Z, 0.03f, 0.03f, len, Iron, tilt);
        }

        // what stands outside, either side of the door, never on a stoop
        var goods = StreetShops.GoodsOf(d.Front, seed);
        if (goods == StreetShops.Goods.None || d.Steps > 0) return;
        float room = half - edge - 0.2f;
        if (room < 0.8f) return;
        float gx = edge + 0.2f + Math.Min(room, 1.4f) / 2;
        int sides = room >= 1.4f ? 2 : 1;
        for (int s = 0; s < sides; s++)
        {
            float x = (s == 0 ? -1 : 1) * gx;
            switch (goods)
            {
                case StreetShops.Goods.FruitCrates:
                    // a sloping stand with three crates
                    Box(x, 0.35f, 0.45f, 1.2f, 0.70f, 0.55f, Wood);
                    for (int k = 0; k < 3; k++)
                        Box(x - 0.4f + 0.4f * k, 0.74f, 0.45f, 0.36f, 0.08f, 0.48f, Fruit[(int)(Fnv.Unit($"{seed}|fruit{s}{k}") * Fruit.Length) % Fruit.Length]);
                    break;
                case StreetShops.Goods.Flowers:
                    for (int k = 0; k < 3; k++)
                    {
                        float bx = x - 0.35f + 0.35f * k;
                        Box(bx, 0.18f, 0.40f, 0.26f, 0.36f, 0.26f, PropColors.Matte(0.30f, 0.32f, 0.36f));
                        Box(bx, 0.46f, 0.40f, 0.30f, 0.22f, 0.30f, Leaf);
                        Box(bx, 0.60f, 0.40f, 0.24f, 0.10f, 0.24f, Blooms[(int)(Fnv.Unit($"{seed}|bloom{s}{k}") * Blooms.Length) % Blooms.Length]);
                    }
                    break;
                case StreetShops.Goods.Newspapers:
                    if (s > 0) break;
                    // a stand with the day's front pages
                    Box(x, 0.55f, 0.30f, 0.60f, 1.10f, 0.25f, Iron);
                    for (int k = 0; k < 3; k++)
                        Box(x, 0.35f + 0.32f * k, 0.43f, 0.48f, 0.26f, 0.02f, k == 1 ? PropColors.Matte(0.85f, 0.15f, 0.12f) : Cream);
                    break;
                case StreetShops.Goods.Postcards:
                    if (s > 0) break;
                    Box(x, 0.80f, 0.40f, 0.40f, 1.60f, 0.40f, Iron);
                    for (int k = 0; k < 4; k++)
                        Box(x, 0.45f + 0.32f * k, 0.40f, 0.44f, 0.22f, 0.44f, Blooms[(k + (int)(Fnv.Unit(seed + "|cards") * 5)) % Blooms.Length]);
                    break;
                case StreetShops.Goods.Rack:
                    if (s > 0) break;
                    // a rail with things hung on it: skis and bikes for hire, clothes on sale
                    Box(x - 0.55f, 0.65f, 0.40f, 0.04f, 1.30f, 0.04f, Iron);
                    Box(x + 0.55f, 0.65f, 0.40f, 0.04f, 1.30f, 0.04f, Iron);
                    Box(x, 1.28f, 0.40f, 1.14f, 0.04f, 0.04f, Iron);
                    for (int k = 0; k < 5; k++)
                        Box(x - 0.44f + 0.22f * k, 0.85f, 0.40f, 0.12f, 0.80f, 0.10f, Fruit[(k + (int)(Fnv.Unit(seed + "|rack") * 5)) % Fruit.Length]);
                    break;
            }
        }
    }

    /// <summary>A front's dice: its awning, its goods and its sign.</summary>
    public static string Seed(DoorSpot d) => $"{d.Index}|{d.Slot}|{d.Position.X:F1}";

    /// <summary>A projecting sign: none, an iron bracket with a hanging board, or a lit box.</summary>
    public enum Projecting : byte { None, Board, LitBox }

    /// <summary>
    /// How far a word stands proud of the face it is painted on, m: past the z-fight check's 8 mm (#2310), where 4-5 mm flickered
    /// against the fascia (its front at 0.08 m) and the signs' boards.
    /// </summary>
    public const float WordProud = 0.012f;

    /// <summary>The sign's bracket over the fascia's top, m: the first floor's sill. The board's and the box's sizes, m.</summary>
    public const float SignOver = 1.6f, SignH = 0.55f, SignW = 0.75f, BoxH = 0.6f, BoxW = 0.85f;

    /// <summary>Shares of an old town's and a centre's shop fronts with a projecting sign, and the centre's share of those that are lit boxes.</summary>
    public const float OldTownSignShare = 0.65f, CentreSignShare = 0.35f, CentreBoxShare = 0.7f;

    /// <summary>
    /// A shop front's projecting sign (#2278): old towns and city centres only, not a vacant unit or an office, nor a pharmacy (its cross is its
    /// sign), and only under its building's top.
    /// </summary>
    public static Projecting SignOf(DoorSpot d, string seed)
    {
        if (!Terrain.Village.VillageBuilder.Overhead || d.Front is ShopFrontKind.None or ShopFrontKind.Vacant or ShopFrontKind.Office or ShopFrontKind.Pharmacy || d.Level > 0)
            return Projecting.None;
        if (d.BuildingTop > 0 && d.BuildingTop - d.Position.Y < d.FrontTop + VenueFront.FasciaH + SignOver + 0.6f) return Projecting.None;
        float u = (float)Fnv.Unit(seed + "|projecting");
        return d.Place switch
        {
            SettlementClass.OldTown when u < OldTownSignShare => Projecting.Board,
            SettlementClass.CityCentre when u < CentreSignShare => u < CentreSignShare * CentreBoxShare ? Projecting.LitBox : Projecting.Board,
            _ => Projecting.None,
        };
    }

    /// <summary>A sign's word on both its faces, the sign standing out of the wall at <paramref name="x"/>, its middle <paramref name="z"/> out.</summary>
    private static void SideWords(string word, Transform3D frame, float x, float y, float z, float half, float span, Color ink, SurfaceTool words)
    {
        foreach (int side in new[] { 1, -1 })
        {
            // a frame whose +Z is the face's normal (+X or -X of the front's), its X running along the sign so the word reads
            var face = new Transform3D(frame.Basis * new Basis(Vector3.Up, side * Mathf.Pi / 2), frame * new Vector3(x, 0, z));
            Word(word, face, span, y, half + WordProud, ink, words, 0.24f, 0.06f);
        }
    }

    /// <summary>A word's quad on a fascia <paramref name="span"/> wide, its middle <paramref name="y"/> up and <paramref name="z"/> out of the wall.</summary>
    private static void Word(string word, Transform3D frame, float span, float y, float z, Color ink, SurfaceTool words,
        float letterH = LetterH, float margin = LetterMargin)
    {
        if (word.Length == 0 || ShopSignAtlas.Rect(word) is not { } r) return;
        float h = letterH, w = h * r.Aspect, most = span - 2 * margin;
        if (w > most) { h *= most / w; w = most; }
        if (h < 0.08f) return;
        var n = frame.Basis * Vector3.Back;
        // clockwise seen from the street: Godot's front face
        foreach (var (x, yy) in new[] { (-1, -1), (1, 1), (1, -1), (-1, -1), (-1, 1), (1, 1) })
        {
            words.SetNormal(n);
            words.SetColor(ink);
            words.SetUV(new Vector2(x < 0 ? r.U0 : r.U1, yy < 0 ? r.V1 : r.V0));
            words.AddVertex(frame * new Vector3(x * w / 2, y + yy * h / 2, z));
        }
    }

    /// <summary>A shop of each kind in the model viewer, on a wall, in German.</summary>
    [Showcase("Interiors", "Shop front")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> ShowcaseFronts()
    {
        foreach (var k in Enum.GetValues<ShopFrontKind>())
        {
            if (k == ShopFrontKind.None) continue;
            yield return (k.ToString(), () => Showcase(k, StreetLanguage.German));
        }
        yield return ("Vacant (French)", () => Showcase(ShopFrontKind.Vacant, StreetLanguage.French));
        yield return ("Pharmacy (Italian)", () => Showcase(ShopFrontKind.Pharmacy, StreetLanguage.Italian));
        yield return ("Variety (English, Ontario)", () => Showcase(ShopFrontKind.Kiosk, StreetLanguage.English));
        // the projecting signs (#2278)
        yield return ("Bakery, old town: hanging sign", () => Showcase(ShopFrontKind.Bakery, StreetLanguage.German, SettlementClass.OldTown));
        yield return ("Boutique, centre: lit box (French)", () => Showcase(ShopFrontKind.Boutique, StreetLanguage.French, SettlementClass.CityCentre, Projecting.LitBox));
    }

    /// <summary>One front of a kind on a 7.6 m unit, its glass, frame, dress and a wall behind.</summary>
    /// <param name="place">The place the front stands in: an old town or a centre shows a projecting sign (<paramref name="sign"/>'s kind, a board by default).</param>
    public static Node3D Showcase(ShopFrontKind k, StreetLanguage region, SettlementClass place = SettlementClass.Village,
        Projecting sign = Projecting.Board)
    {
        var root = new Node3D();
        // the door key (its slot) that shows the most of the dress: an awning and goods where the kind has them
        DoorSpot d = default;
        int best = -1;
        for (int slot = 1; slot < 120; slot++)
        {
            var c = new DoorSpot(0, Vector3.Zero, Vector3.Back, BuildingFootprint.UnitDoorWidth, DoorBudget.ServiceHeight)
            {
                Unit = true, Span = 7.6f, FrontTop = VenueFront.Top, Front = k, Slot = slot, Place = place, BuildingTop = 9f,
            };
            string seed = $"{c.Index}|{c.Slot}|{c.Position.X:F1}";
            int score = (StreetShops.HasAwning(k, seed) ? 1 : 0) + (StreetShops.GoodsOf(k, seed) != StreetShops.Goods.None ? 1 : 0)
                + (place is SettlementClass.OldTown or SettlementClass.CityCentre && SignOf(c, seed) == sign ? 4 : 0);
            if (score > best) { best = score; d = c; }
        }
        var prop = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        if (VenueFront.Build([d], prop, VenueFront.GlassMaterial()) is { } front) root.AddChild(front);
        if (Build([d], region, prop, ShopSignAtlas.Material(root)) is { } dress) root.AddChild(dress);
        root.AddChild(new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(d.Span + 4f, 8f, 0.2f) },
            Position = new Vector3(0, 4f, -0.13f),
        });
        return root;
    }
}

/// <summary>
/// Every word a shop front can show (<see cref="StreetShops.AllWords"/>) drawn once in Saira into one texture, white on clear:
/// the words' mesh takes its quads from it, so a tile's words are one draw (#2261). Drawn by a 2D viewport on first use, then
/// copied into a mipmapped texture and the viewport freed. The layout (each word's rectangle) needs no rendering: it is
/// measured from the font, so meshes can be built before the texture exists.
/// </summary>
public static partial class ShopSignAtlas
{
    public const int Width = 2048, CellH = 64, FontSize = 46;

    public readonly record struct Cell(float U0, float V0, float U1, float V1, float Aspect);

    /// <summary>
    /// One character's cell (#2462: street names and house numbers are set glyph by glyph, so any name can be written):
    /// <see cref="Advance"/> and <see cref="Pad"/> in heights of the cell's band, the pen moving by the advance, the glyph's
    /// origin <see cref="Pad"/> in from the cell's left.
    /// </summary>
    public readonly record struct GlyphCell(Cell Cell, float Advance, float Pad);

    /// <summary>The characters set glyph by glyph: printable ASCII, the Latin-1 letters and the typographer's apostrophe.</summary>
    public static readonly string Glyphs = new string(Enumerable.Range(33, 94).Concat(Enumerable.Range(0xC0, 0x40))
        .Where(c => c != 0xD7 && c != 0xF7).Select(c => (char)c).ToArray()) + "\u2019\u0152\u0153";

    /// <summary>A glyph's key in the layout: never a word's (no word starts with a control character).</summary>
    private const char GlyphKey = '\u0001';

    private static readonly Dictionary<char, float> Advances = new();

    private static Dictionary<string, (Rect2I Px, float Aspect)>? _layout;
    private static int _height;
    private static ShaderMaterial? _material;
    private static bool _drawn;
    private static readonly object Gate = new();

    /// <summary>A word's place in the atlas, or null for a word not in it.</summary>
    public static Cell? Rect(string word)
    {
        var layout = Layout();
        if (!layout.TryGetValue(word, out var e)) return null;
        return new Cell(e.Px.Position.X / (float)Width, e.Px.Position.Y / (float)_height, e.Px.End.X / (float)Width,
            e.Px.End.Y / (float)_height, e.Aspect);
    }

    /// <summary>A character's cell, or null for one not in <see cref="Glyphs"/> (a space has none: the pen just moves).</summary>
    public static GlyphCell? Glyph(char c)
    {
        var layout = Layout();
        if (!layout.TryGetValue(string.Concat(GlyphKey, c), out var e)) return null;
        float band = e.Px.Size.Y;
        return new GlyphCell(new Cell(e.Px.Position.X / (float)Width, e.Px.Position.Y / (float)_height, e.Px.End.X / (float)Width,
            e.Px.End.Y / (float)_height, e.Aspect), Advances[c] / band, 4f / band);
    }

    /// <summary>A space's advance in band heights.</summary>
    public static float SpaceAdvance
    {
        get
        {
            Layout();
            return Advances.TryGetValue(' ', out var a) ? a / BandH : 0.25f;
        }
    }

    private static int BandH = CellH;

    private static Dictionary<string, (Rect2I Px, float Aspect)> Layout()
    {
        lock (Gate)
        {
            if (_layout != null) return _layout;
            var font = NeonSign.SignFont();
            var layout = new Dictionary<string, (Rect2I, float)>();
            int x = 0, y = 0;
            // Saira's line is about 1.2 em (ascent 0.95, descent 0.25): the band when no font is at hand (a headless test)
            float ascent = font?.GetAscent(FontSize) ?? FontSize * 0.95f, descent = font?.GetDescent(FontSize) ?? FontSize * 0.25f;
            int bandH = Math.Min(CellH, (int)MathF.Ceiling(ascent + descent) + 2), bandTop = (CellH - bandH) / 2;
            foreach (var w in StreetShops.AllWords())
            {
                // Saira's average glyph is about 0.55 of the em: the measure when no font is at hand (a headless test)
                float px = font != null ? font.GetStringSize(w, HorizontalAlignment.Left, -1, FontSize).X : w.Length * FontSize * 0.55f;
                int pw = (int)MathF.Ceiling(px) + 8;
                if (x + pw > Width) { x = 0; y += CellH; }
                // the line's own band of the cell (ascent over descent, centred as the canvas draws it), not the cell's margins
                layout[w] = (new Rect2I(x, y + bandTop, pw, bandH), pw / (float)bandH);
                x += pw;
            }
            // the glyphs (#2462), each in its own cell like a word of one letter, with the advance the pen moves by
            foreach (char c in Glyphs)
            {
                float adv = font != null ? font.GetStringSize(c.ToString(), HorizontalAlignment.Left, -1, FontSize).X : FontSize * 0.55f;
                int pw = (int)MathF.Ceiling(adv) + 8;
                if (x + pw > Width) { x = 0; y += CellH; }
                layout[string.Concat(GlyphKey, c)] = (new Rect2I(x, y + bandTop, pw, bandH), pw / (float)bandH);
                Advances[c] = adv;
                x += pw;
            }
            Advances[' '] = font != null ? font.GetStringSize(" ", HorizontalAlignment.Left, -1, FontSize).X : FontSize * 0.25f;
            BandH = bandH;
            _height = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)(y + CellH));
            return _layout = layout;
        }
    }

    /// <summary>
    /// The words' material: <c>shop_sign.gdshader</c> with the atlas. The first call on a client parents the viewport that
    /// draws the atlas to <paramref name="host"/> (it frees itself once copied).
    /// </summary>
    public static ShaderMaterial Material(Node host)
    {
        Layout();
        _material ??= new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/shop_sign.gdshader") };
        if (!_drawn && DisplayServer.GetName() != "headless")
        {
            _drawn = true;
            var vp = new AtlasViewport(_layout!, _height);
            host.CallDeferred(Node.MethodName.AddChild, vp);
            _material.SetShaderParameter("atlas", vp.GetTexture());
        }
        return _material;
    }

    /// <summary>Draws the atlas once, hands the material a mipmapped copy and frees itself.</summary>
    private sealed partial class AtlasViewport : SubViewport
    {
        private readonly Dictionary<string, (Rect2I Px, float Aspect)> _layout;

        public AtlasViewport(Dictionary<string, (Rect2I, float)> layout, int height)
        {
            _layout = layout;
            Size = new Vector2I(Width, height);
            TransparentBg = true;
            Disable3D = true;
            RenderTargetUpdateMode = UpdateMode.Once;
            AddChild(new Canvas(layout));
        }

        public AtlasViewport() : this(new(), 64) { }

        public override async void _Ready()
        {
            // a busy start (the world loading) can hand back the target before the words are on it: a blank copy would
            // leave every sign without letters for the session, so copy only once something is drawn, asking again if not
            for (int tries = 1; tries <= 30; tries++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                var image = GetTexture()?.GetImage();
                if (image != null && !image.IsEmpty() && image.GetUsedRect().Size.X > 0)
                {
                    image.GenerateMipmaps();
                    _material?.SetShaderParameter("atlas", ImageTexture.CreateFromImage(image));
                    GD.Print($"[shops] sign atlas drawn ({_layout.Count} words, {image.GetWidth()}x{image.GetHeight()}, try {tries})");
                    QueueFree();
                    return;
                }
                RenderTargetUpdateMode = UpdateMode.Once;
                GetChild<Control>(0).QueueRedraw();
            }
            // still blank: keep the live target on the material rather than nothing
            GD.PushWarning("[shops] the sign atlas stayed blank: words drawn from the live viewport");
        }

        private sealed partial class Canvas : Control
        {
            private readonly Dictionary<string, (Rect2I Px, float Aspect)> _layout;

            public Canvas(Dictionary<string, (Rect2I, float)> layout) => _layout = layout;

            public Canvas() : this(new()) { }

            public override void _Draw()
            {
                if (NeonSign.SignFont() is not { } font) return;
                float ascent = font.GetAscent(FontSize), descent = font.GetDescent(FontSize);
                foreach (var (word, (px, _)) in _layout)
                {
                    // the line centred in its cell
                    float baseline = px.Position.Y + (px.Size.Y - (ascent + descent)) / 2 + ascent;
                    var text = word.Length == 2 && word[0] == GlyphKey ? word[1..] : word;
                    DrawString(font, new Vector2(px.Position.X + 4, baseline), text, HorizontalAlignment.Left, -1, FontSize, Colors.White);
                }
            }
        }
    }
}

/// <summary>
/// Client only: the dress of a tile's shop fronts (#2261, <see cref="ShopDress"/>), one node per tile on
/// <see cref="IWorldGround.TileFurnished"/> like <see cref="VenueFronts"/>, parented to the tile's node.
/// </summary>
public partial class ShopFronts : Node
{
    private const string NodeName = "ShopDress";

    private readonly IWorldGround _ground;
    private ShaderMaterial _prop = null!;
    private ShaderMaterial _letters = null!;

    public ShopFronts(IWorldGround ground)
    {
        Name = "ShopFronts";
        _ground = ground;
    }

    public ShopFronts() : this(null!) { }

    public override void _Ready()
    {
        _prop = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        _prop.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(_prop);
        _letters = ShopSignAtlas.Material(this);
        GameSettings.Changed += ApplyFog;
        _ground.TileFurnished += OnFurnished;
        _ground.TileUnfurnished += OnUnfurnished;
    }

    private void ApplyFog() => FogUniforms.Apply(_prop);

    public override void _ExitTree()
    {
        GameSettings.Changed -= ApplyFog;
        if (_ground == null) return;
        _ground.TileFurnished -= OnFurnished;
        _ground.TileUnfurnished -= OnUnfurnished;
    }

    private static void OnUnfurnished(GroundTile tile, ChunkNode node) => node.GetNodeOrNull(NodeName)?.QueueFree();

    private static int _told;

    private void OnFurnished(GroundTile tile, ChunkNode node, DoorSpot[] doors)
    {
        node.GetNodeOrNull(NodeName)?.QueueFree();
        int fronts = doors.Count(ShopDress.Has);
        if (fronts == 0) return;
        try
        {
            var id = _ground.ContentName(tile);
            // the language of the tile's place, read at its middle on the Earth (an LV95 tile and a leaf's stand-in alike):
            // its rules profile says how (#2367: Switzerland by region, Ontario English, never a Swiss region off Switzerland)
            var language = PlaceRules.LanguageAt(GlobalPos.OfTile(id, 500, 0, 500));
            var dress = ShopDress.Build(doors, language, _prop, _letters, node.StreetLife?.Posts);
            if (dress != null) node.AddChild(dress);
            // the first few tiles dressed, so a log says the dress is there (a handful of lines a session)
            if (_told < 5)
            {
                _told++;
                GD.Print($"[shops] {id}: {fronts} fronts dressed in {language}, {(dress == null ? "no dress" : dress.GetChildCount() + " meshes")}");
            }
        }
        catch (Exception ex)
        {
            GD.PushError($"[shops] dressing a tile's fronts failed: {ex}");
        }
    }
}
