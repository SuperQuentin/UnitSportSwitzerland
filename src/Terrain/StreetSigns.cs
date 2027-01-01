using Godot;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Terrain.Format;
using UnitSport.World.Rules;

namespace UnitSport.Terrain;

/// <summary>
/// A canton's enamel plates (#2462): the field, the letters and the frame. Blue with white letters across Switzerland;
/// Geneva and Vaud frame theirs with a broad white band, the other cantons with a thin one.
/// </summary>
public readonly record struct PlateStyle(Color Field, Color Ink, Color Frame, float FrameW, bool French = false)
{
    private static Color Srgb(float r, float g, float b) => new Color(r, g, b).SrgbToLinear() with { A = 0f };

    public static readonly PlateStyle Swiss = new(Srgb(0.07f, 0.24f, 0.55f), Srgb(0.97f, 0.97f, 0.95f), Srgb(0.97f, 0.97f, 0.95f), 0.012f);

    /// <summary>The style of a canton by its code ("GE", "VD"...); the Swiss default for any other.</summary>
    public static PlateStyle Of(string canton) => canton switch
    {
        "GE" => Swiss with { Field = Srgb(0.05f, 0.20f, 0.50f), FrameW = 0.022f, French = true },
        "VD" => Swiss with { Field = Srgb(0.06f, 0.26f, 0.60f), FrameW = 0.022f, French = true },
        // the zone signs' words (#2523) in the canton's language: French in the French-speaking cantons
        "NE" or "JU" => Swiss with { French = true },
        _ => Swiss,
    };
}

/// <summary>
/// The street signs of a tile (#2462, S24 of the street life epic #2250, <c>docs/notes/terrain/street-signs.md</c>): house
/// numbers by the doors, the streets' names on the corner buildings, one-way and no-entry signs at the junctions, as
/// <see cref="StreetSignPlan"/> places them. Two meshes a 128 m cell: the plates and posts (the prop material) and every letter
/// (glyph quads cut from the shop signs' atlas, <see cref="ShopSignAtlas"/>, drawn once a session). Built once when the tile
/// is furnished, never per frame. <c>--no-street-signs</c> leaves them out (before/after shots from one build).
/// </summary>
public static class StreetSignBuilder
{
    public static bool Off { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-street-signs");

    /// <summary><c>--no-zone-signs</c> (#2523): every street sign but the zone signs, for before/after shots from one build.</summary>
    public static bool ZonesOff { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-zone-signs");

    /// <summary>The letters' band height on a name plate and a number plate, and the widest a name plate grows.</summary>
    public const float NameBand = 0.15f, NumberBand = 0.14f, NameMaxW = 1.5f;

    /// <summary>How far the plates and their letters are drawn (small things: no need for them across the valley).</summary>
    public const float PlatesRangeM = 160f, LettersRangeM = 90f;

    private static readonly Color Post = new Color(0.62f, 0.63f, 0.64f).SrgbToLinear() with { A = 0f };
    private static readonly Color Back = new Color(0.55f, 0.56f, 0.57f).SrgbToLinear() with { A = 0f };
    private static readonly Color SignBlue = new Color(0.0f, 0.33f, 0.65f).SrgbToLinear() with { A = 0f };
    private static readonly Color SignRed = new Color(0.80f, 0.10f, 0.12f).SrgbToLinear() with { A = 0f };
    private static readonly Color White = new Color(0.97f, 0.97f, 0.95f).SrgbToLinear() with { A = 0f };
    private static readonly Color Black = new Color(0.08f, 0.08f, 0.09f).SrgbToLinear() with { A = 0f };
    private static readonly Color Grey = new Color(0.55f, 0.56f, 0.57f).SrgbToLinear() with { A = 0f };

    /// <summary>A door as the signs' plan sees it; an estate entrance has its number over its bells (#3145).</summary>
    public static SignDoor DoorOf(Interiors.DoorSpot d) => new(d.Index, d.Position, d.Outward, d.Width, d.Height, d.Slot == 0, d.Vehicle)
    {
        NumberAt = d.Entrance is { } shape ? EstateEntrance.NumberAt(shape) : null,
    };

    /// <summary>
    /// The plates, numbers and signs of one tile as two meshes a <see cref="ShopDress.CellM"/> cell (the plates and posts,
    /// the letters), so each cell is culled by its own distance: a visibility range is measured to a mesh's middle, and one
    /// mesh across the tile would be out of range wherever the camera stands. Null when the tile has none.
    /// </summary>
    public static Node3D? Build(List<WallPlate> names, List<WallPlate> numbers, List<PostSign> posts, PlateStyle style,
        Material plates, Material letters)
    {
        if (names.Count + numbers.Count + posts.Count == 0) return null;
        var cells = new SortedDictionary<(int, int), (SignMesh Body, SignMesh Ink)>();
        (SignMesh Body, SignMesh Ink) Cell(Vector3 p)
        {
            var key = ((int)MathF.Floor(p.X / ShopDress.CellM), (int)MathF.Floor(p.Z / ShopDress.CellM));
            if (!cells.TryGetValue(key, out var c)) cells[key] = c = (new SignMesh(), new SignMesh());
            return c;
        }
        foreach (var n in names) { var c = Cell(n.Position); NamePlate(n, style, c.Body, c.Ink); }
        foreach (var n in numbers) { var c = Cell(n.Position); NumberPlate(n, style, c.Body, c.Ink); }
        foreach (var p in posts) { var c = Cell(p.Foot); PostPlate(p, c.Body, c.Ink, style); }
        var root = new Node3D { Name = "StreetSigns" };
        float half = ShopDress.CellM * 0.7072f;
        foreach (var ((cx, cz), (body, ink)) in cells)
        {
            if (body.Commit() is { } bodyMesh)
                root.AddChild(new MeshInstance3D { Name = $"Plates_{cx}_{cz}", Mesh = bodyMesh, MaterialOverride = plates, VisibilityRangeEnd = PlatesRangeM + half });
            if (ink.Commit(uvs: true) is { } inkMesh)
                root.AddChild(new MeshInstance3D
                {
                    Name = $"Letters_{cx}_{cz}", Mesh = inkMesh, MaterialOverride = letters, VisibilityRangeEnd = LettersRangeM + half,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                });
        }
        return root.GetChildCount() == 0 ? null : Styles.ZoomRanges.TrackTree(root);
    }

    /// <summary>The frame a wall plate is drawn in: x right seen from the street, y up, z out of the wall.</summary>
    private static Transform3D Frame(WallPlate p)
    {
        var z = p.Outward.Normalized();
        var x = StreetSignPlan.RightOf(z);
        return new Transform3D(new Basis(x, Vector3.Up, z), p.Position);
    }

    /// <summary>An enamel name plate: the frame, the field and the name, sized to the name.</summary>
    public static void NamePlate(WallPlate p, PlateStyle style, SignMesh body, SignMesh ink)
    {
        const float margin = 0.08f;
        var lines = StreetSignPlan.NameLines(p.Text);
        float band = NameBand, textW = lines.Max(l => TextWidth(l, NameBand));
        if (textW + 2 * margin > NameMaxW) { band *= (NameMaxW - 2 * margin) / textW; textW = NameMaxW - 2 * margin; }
        float step = band * (StreetSignPlan.NameLineStep / NameBand);
        float w = textW + 2 * margin, h = band + step * (lines.Length - 1) + 0.11f;
        Plate(Frame(p), w, h, style, body);
        for (int i = 0; i < lines.Length; i++)
            Text(Frame(p).TranslatedLocal(new Vector3(0, step * ((lines.Length - 1) / 2f - i), 0)), lines[i], band, 0.012f, style.Ink, ink);
    }

    /// <summary>A house number's small enamel plate.</summary>
    public static void NumberPlate(WallPlate p, PlateStyle style, SignMesh body, SignMesh ink)
    {
        float band = NumberBand, textW = TextWidth(p.Text, band);
        float w = MathF.Max(0.17f, textW + 0.07f), h = band + 0.05f;
        Plate(Frame(p), w, h, style with { FrameW = MathF.Min(style.FrameW, 0.012f) }, body);
        Text(Frame(p), p.Text, band, 0.012f, style.Ink, ink);
    }

    /// <summary>
    /// The buildings' window grids for the plan (#2525), each worked out once and kept: names and numbers both ask.
    /// One plan's own: not shared between threads.
    /// </summary>
    public static Func<int, IReadOnlyList<StreetSignPlan.FacadeGrid>> GridsOf(IReadOnlyList<Building> buildings)
    {
        var memo = new Dictionary<int, IReadOnlyList<StreetSignPlan.FacadeGrid>>();
        return i =>
        {
            if (!memo.TryGetValue(i, out var g)) memo[i] = g = i >= 0 && i < buildings.Count ? BuildingMeshBuilder.WindowGrids(buildings[i]) : [];
            return g;
        };
    }

    /// <summary>A plate's edge, frame and field in front of the wall, <paramref name="w"/> by <paramref name="h"/>.</summary>
    private static void Plate(Transform3D f, float w, float h, PlateStyle style, SignMesh body)
    {
        float hw = w / 2, hh = h / 2;
        // the edge without its front (the wall hides the back, the frame and field fill the front side by side): nothing
        // lies over anything within 8 mm, so no face of it z-fights (#2548)
        body.Box(f, new Vector3(0, 0, -0.008f), new Vector3(w, h, 0.016f), style.Frame, front: false, back: false);
        body.Frame(f, -hw, -hh, hw, hh, style.FrameW, 0f, style.Frame);
        body.Rect(f, -hw + style.FrameW, -hh + style.FrameW, hw - style.FrameW, hh - style.FrameW, 0f, style.Field);
    }

    /// <summary>A sign on its post (SSV 4.08 one-way, 2.02 no entry, the zone panels of #2523), the plate's lower edge 2.1 m up.</summary>
    public static void PostPlate(PostSign s, SignMesh body, SignMesh ink, PlateStyle style)
    {
        if (s.Kind >= StreetSignKind.Zone30) { ZonePlate(s, body, ink, style.French); return; }
        const float size = 0.6f, lower = 2.1f, postW = 0.06f;
        var z = s.Facing.Normalized();
        var x = StreetSignPlan.RightOf(z);
        var foot = s.Foot;
        float top = lower + size;
        // the post, from under the kerb to the plate's top, behind the plate
        body.Box(new Transform3D(new Basis(x, Vector3.Up, z), foot), new Vector3(0, (top - 0.4f) / 2 - 0.0f, -0.05f),
            new Vector3(postW, top + 0.4f, postW), Post);
        var f = new Transform3D(new Basis(x, Vector3.Up, z), foot + Vector3.Up * (lower + size / 2));
        // each layer lies a layer step over what it covers, or beside it (#2548): no two faces of different looks within 8 mm
        if (s.Kind == StreetSignKind.OneWay)
        {
            // a blue square with a thin white edge and a white arrow pointing up the street
            body.Box(f, new Vector3(0, 0, -0.012f), new Vector3(size, size, 0.012f), Back, front: false);
            body.Frame(f, -size / 2, -size / 2, size / 2, size / 2, 0.02f, Face, White);
            body.Rect(f, -size / 2 + 0.02f, -size / 2 + 0.02f, size / 2 - 0.02f, size / 2 - 0.02f, Face, SignBlue);
            body.Rect(f, -0.06f, -0.22f, 0.06f, 0.08f, Face + Layer, White);
            body.Poly(f, Face + Layer, White, new Vector2(-0.17f, 0.06f), new Vector2(0, 0.24f), new Vector2(0.17f, 0.06f));
        }
        else
        {
            // a red disc with a white rim and a white bar across it
            body.Disc(f, size / 2, -0.0108f, Back, 24);
            body.Disc(f, size / 2, 0.0f, White, 24);
            body.Disc(f, size / 2 - 0.015f, Layer, SignRed, 24);
            body.Rect(f, -0.21f, -0.05f, 0.21f, 0.05f, 2 * Layer, White);
        }
    }

    /// <summary>How far a mark lies over the face it is on: past the 8 mm within which two faces of different looks z-fight (#2548).</summary>
    private const float Layer = 0.01f;

    /// <summary>The plane of a post sign's face, in its frame: the front of its slab, which stands 6 mm behind the frame's origin.</summary>
    private const float Face = -0.006f;

    /// <summary>A zone panel's width and height (SSV annex 2: the zone signals are upright white panels), its lower edge's height.</summary>
    public const float ZoneW = 0.6f, ZoneH = 0.85f, ZoneLower = 1.9f;

    /// <summary>
    /// A zone's panel on its post (#2523, SSV 2.59.1-2.59.6, 2.30.1, 2.53.1): white with a black edge, its words in the
    /// canton's language and its symbol (the red-ringed limit, the Begegnungszone's walkers and car, the blue walker disc);
    /// an end sign in grey, struck through with black bands.
    /// </summary>
    public static void ZonePlate(PostSign s, SignMesh body, SignMesh ink, bool french)
    {
        const float postW = 0.06f;
        var z = s.Facing.Normalized();
        var x = StreetSignPlan.RightOf(z);
        var basis = new Basis(x, Vector3.Up, z);
        float top = ZoneLower + ZoneH;
        body.Box(new Transform3D(basis, s.Foot), new Vector3(0, (top - 0.4f) / 2, -0.05f), new Vector3(postW, top + 0.4f, postW), Post);
        var f = new Transform3D(basis, s.Foot + Vector3.Up * (ZoneLower + ZoneH / 2));
        bool end = s.Kind is StreetSignKind.Zone30End or StreetSignKind.EncounterEnd or StreetSignKind.PedestrianEnd or StreetSignKind.Urban50End;
        Color ring = end ? Grey : SignRed, mark = end ? Grey : Black, blue = end ? Grey : SignBlue;
        float hw = ZoneW / 2, hh = ZoneH / 2;
        // the slab, its black edge and white face side by side in its front plane; every mark over the face a layer step
        // over it, and a mark over a mark one more (#2548)
        body.Box(f, new Vector3(0, 0, -0.012f), new Vector3(ZoneW, ZoneH, 0.012f), Back, front: false);
        body.Frame(f, -hw, -hh, hw, hh, 0.015f, Face, mark);
        body.Rect(f, -hw + 0.015f, -hh + 0.015f, hw - 0.015f, hh - 0.015f, Face, White);
        switch (s.Kind)
        {
            case StreetSignKind.Zone30 or StreetSignKind.Zone30End:
                Words(f, "ZONE", 0.24f, 0.13f, mark, ink);
                Limit(f, body, ink, "30", -0.09f, 0.22f, ring, mark);
                break;
            case StreetSignKind.Encounter or StreetSignKind.EncounterEnd:
                Words(f, french ? "ZONE DE" : "BEGEGNUNGS-", 0.33f, 0.065f, mark, ink);
                Words(f, french ? "RENCONTRE" : "ZONE", 0.255f, 0.065f, mark, ink);
                Limit(f, body, ink, "20", 0.05f, 0.14f, ring, mark);
                // the walkers, a child and a grown-up, and a car behind them
                Walker(f, body, -0.16f, -0.25f, 0.2f, mark);
                Walker(f, body, -0.06f, -0.27f, 0.14f, mark);
                body.Rect(f, 0.04f, -0.31f, 0.24f, -0.22f, Face + Layer, mark);
                body.Poly(f, Face + Layer, mark, new Vector2(0.08f, -0.22f), new Vector2(0.11f, -0.16f), new Vector2(0.19f, -0.16f), new Vector2(0.22f, -0.22f));
                break;
            case StreetSignKind.Pedestrian or StreetSignKind.PedestrianEnd:
                Words(f, french ? "ZONE" : "FUSSGÄNGER-", 0.32f, 0.07f, mark, ink);
                Words(f, french ? "PIÉTONNE" : "ZONE", 0.24f, 0.07f, mark, ink);
                body.Disc(f.TranslatedLocal(new Vector3(0, -0.08f, 0)), 0.2f, Face + Layer, blue, 28);
                Walker(f, body, -0.02f, -0.23f, 0.3f, White, Face + 2 * Layer);
                break;
            default:   // Urban50, Urban50End
                Limit(f, body, ink, "50", 0.1f, 0.22f, ring, mark);
                Words(f, french ? "GÉNÉRAL" : "GENERELL", -0.26f, 0.09f, mark, ink);
                break;
        }
        if (end)   // struck through: three black bands from the lower left to the upper right, over every mark
            for (int i = -1; i <= 1; i++)
            {
                float o = i * 0.07f, d = 0.012f, bz = Face + 3 * Layer;
                body.Poly(f, bz, Black, new Vector2(-hw + 0.03f, -hh + 0.06f + o - d), new Vector2(hw - 0.03f, hh - 0.06f + o - d),
                    new Vector2(hw - 0.03f, hh - 0.06f + o + d), new Vector2(-hw + 0.03f, -hh + 0.06f + o + d));
            }
    }

    /// <summary>A limit's disc: a red ring, white inside, the number in black, its middle <paramref name="y"/> up the panel.</summary>
    private static void Limit(Transform3D f, SignMesh body, SignMesh ink, string kmh, float y, float r, Color ring, Color mark)
    {
        var at = f.TranslatedLocal(new Vector3(0, y, 0));
        // the white inside is the panel's own face: only the ring is drawn, over it
        body.Ring(at, r * 0.78f, r, Face + Layer, ring, 28);
        Text(at, kmh, r * 0.85f, Face + Layer, mark, ink);
    }

    /// <summary>A line of words across the panel at <paramref name="y"/>, shrunk to fit inside its edge.</summary>
    private static void Words(Transform3D f, string text, float y, float band, Color colour, SignMesh ink)
    {
        float w = TextWidth(text, band);
        if (w > ZoneW - 0.08f) band *= (ZoneW - 0.08f) / w;
        Text(f.TranslatedLocal(new Vector3(0, y, 0)), text, band, Face + Layer, colour, ink);
    }

    /// <summary>
    /// A walking figure <paramref name="h"/> tall, its feet at (<paramref name="x"/>, <paramref name="y"/>), as the signs draw
    /// a pedestrian (SSV 2.61's walker): the head, a torso leaning into the stride, an arm swung each way, the legs apart.
    /// </summary>
    private static void Walker(Transform3D f, SignMesh body, float x, float y, float h, Color col, float z = Face + Layer)
    {
        var at = f.TranslatedLocal(new Vector3(x, y, 0));
        Vector2 P(float u, float v) => new(u * h, v * h);
        body.Disc(at.TranslatedLocal(new Vector3(0.05f * h, 0.9f * h, 0)), 0.085f * h, z, col, 14);
        Limb(at, body, P(0.0f, 0.46f), P(0.05f, 0.76f), 0.15f * h, col, z);    // torso
        Limb(at, body, P(0.04f, 0.72f), P(0.2f, 0.5f), 0.07f * h, col, z);     // the arm swung forward
        Limb(at, body, P(0.02f, 0.72f), P(-0.14f, 0.52f), 0.07f * h, col, z);  // and back
        Limb(at, body, P(0.0f, 0.46f), P(0.17f, 0.02f), 0.09f * h, col, z);    // the leading leg
        Limb(at, body, P(0.0f, 0.46f), P(-0.15f, 0.03f), 0.09f * h, col, z);   // the trailing leg
    }

    /// <summary>A limb: a bar <paramref name="w"/> wide from <paramref name="a"/> to <paramref name="b"/> in the frame's plane.</summary>
    private static void Limb(Transform3D f, SignMesh body, Vector2 a, Vector2 b, float w, Color col, float z)
    {
        var n = (b - a).Normalized();
        var side = new Vector2(-n.Y, n.X) * (w / 2);
        body.Poly(f, z, col, a - side, b - side, b + side, a + side);
    }

    // ---- text ----------------------------------------------------------------------------------------------------

    /// <summary>The width of a text set in <paramref name="band"/>-high glyphs.</summary>
    public static float TextWidth(string text, float band)
    {
        float w = 0;
        foreach (char c in text) w += Advance(c) * band;
        return w;
    }

    private static float Advance(char c) => c == ' ' ? ShopSignAtlas.SpaceAdvance : ShopSignAtlas.Glyph(c)?.Advance ?? 0.5f;

    /// <summary>A text's glyph quads centred on the frame's origin, <paramref name="z"/> out from it, facing out.</summary>
    public static void Text(Transform3D f, string text, float band, float z, Color colour, SignMesh ink)
    {
        float pen = -TextWidth(text, band) / 2;
        foreach (char c in text)
        {
            if (c != ' ' && ShopSignAtlas.Glyph(c) is { } g)
            {
                float x0 = pen - g.Pad * band, x1 = x0 + g.Cell.Aspect * band;
                ink.Glyph(f, x0, -band / 2, x1, band / 2, z, g.Cell, colour);
            }
            pen += Advance(c) * band;
        }
    }
}

/// <summary>
/// A small mesh under construction for the signs: positions, normals, colours and (for the letters) UVs. Each face is
/// wound from its normal (Godot draws clockwise faces), so it reads from the front whatever material culls.
/// </summary>
public sealed class SignMesh
{
    private readonly List<Vector3> _v = new(), _n = new();
    private readonly List<Color> _c = new();
    private readonly List<Vector2> _uv = new();

    public int Triangles => _v.Count / 3;

    /// <summary>A triangle facing <paramref name="n"/>.</summary>
    public void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n, Color col, Vector2 ua = default, Vector2 ub = default, Vector2 uc = default)
    {
        // clockwise seen from the front: its winding's normal points away from the viewer
        if ((b - a).Cross(c - a).Dot(n) > 0) { (b, c) = (c, b); (ub, uc) = (uc, ub); }
        foreach (var (p, uv) in new[] { (a, ua), (b, ub), (c, uc) })
        {
            _v.Add(p); _n.Add(n); _c.Add(col); _uv.Add(uv);
        }
    }

    /// <summary>A rectangle in the frame's plane <paramref name="z"/> out, facing out.</summary>
    public void Rect(Transform3D f, float x0, float y0, float x1, float y1, float z, Color col)
    {
        var n = f.Basis.Z.Normalized();
        Vector3 P(float x, float y) => f * new Vector3(x, y, z);
        Tri(P(x0, y0), P(x1, y0), P(x1, y1), n, col);
        Tri(P(x0, y0), P(x1, y1), P(x0, y1), n, col);
    }

    /// <summary>A rectangular frame <paramref name="w"/> wide between the outer rectangle and the one inside it, in four pieces that overlap nowhere.</summary>
    public void Frame(Transform3D f, float x0, float y0, float x1, float y1, float w, float z, Color col)
    {
        Rect(f, x0, y0, x1, y0 + w, z, col);
        Rect(f, x0, y1 - w, x1, y1, z, col);
        Rect(f, x0, y0 + w, x0 + w, y1 - w, z, col);
        Rect(f, x1 - w, y0 + w, x1, y1 - w, z, col);
    }

    /// <summary>A ring of <paramref name="sides"/> between two radii in the frame's plane, facing out.</summary>
    public void Ring(Transform3D f, float r0, float r1, float z, Color col, int sides)
    {
        var n = f.Basis.Z.Normalized();
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * i / sides, b = Mathf.Tau * (i + 1) / sides;
            Vector3 P(float r, float t) => f * new Vector3(MathF.Cos(t) * r, MathF.Sin(t) * r, z);
            Tri(P(r0, a), P(r1, a), P(r1, b), n, col);
            Tri(P(r0, a), P(r1, b), P(r0, b), n, col);
        }
    }

    /// <summary>A glyph's quad, its UVs from the atlas cell (the atlas's V runs down).</summary>
    public void Glyph(Transform3D f, float x0, float y0, float x1, float y1, float z, ShopSignAtlas.Cell cell, Color col)
    {
        var n = f.Basis.Z.Normalized();
        Vector3 P(float x, float y) => f * new Vector3(x, y, z);
        Vector2 bl = new(cell.U0, cell.V1), br = new(cell.U1, cell.V1), tr = new(cell.U1, cell.V0), tl = new(cell.U0, cell.V0);
        Tri(P(x0, y0), P(x1, y0), P(x1, y1), n, col, bl, br, tr);
        Tri(P(x0, y0), P(x1, y1), P(x0, y1), n, col, bl, tr, tl);
    }

    /// <summary>A convex polygon in the frame's plane, facing out.</summary>
    public void Poly(Transform3D f, float z, Color col, params Vector2[] pts)
    {
        var n = f.Basis.Z.Normalized();
        for (int i = 1; i + 1 < pts.Length; i++)
            Tri(f * new Vector3(pts[0].X, pts[0].Y, z), f * new Vector3(pts[i].X, pts[i].Y, z), f * new Vector3(pts[i + 1].X, pts[i + 1].Y, z), n, col);
    }

    /// <summary>A disc of <paramref name="sides"/> in the frame's plane, facing out.</summary>
    public void Disc(Transform3D f, float r, float z, Color col, int sides)
    {
        var pts = new Vector2[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * i / sides;
            pts[i] = new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
        }
        Poly(f, z, col, pts);
    }

    /// <summary>A box in the frame, its middle <paramref name="centre"/> (frame coordinates), every face facing out.</summary>
    public void Box(Transform3D f, Vector3 centre, Vector3 size, Color col, bool front = true, bool back = true)
    {
        var h = size / 2;
        var axes = new[] { f.Basis.X.Normalized(), Vector3.Up, f.Basis.Z.Normalized() };
        Vector3 P(float x, float y, float z) => f * (centre + new Vector3(x, y, z));
        // each face: its normal axis and sign, the two others spanning it
        for (int axis = 0; axis < 3; axis++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                if (axis == 2 && (sign > 0 ? !front : !back)) continue;   // a face the caller covers or hides
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                Vector3 Corner(float su, float sv)
                {
                    var c = new float[3];
                    c[axis] = sign * h[axis]; c[u] = su * h[u]; c[v] = sv * h[v];
                    return P(c[0], c[1], c[2]);
                }
                var n = axes[axis] * sign;
                Tri(Corner(-1, -1), Corner(1, -1), Corner(1, 1), n, col);
                Tri(Corner(-1, -1), Corner(1, 1), Corner(-1, 1), n, col);
            }
    }

    /// <summary>The mesh, or null when nothing was added.</summary>
    public ArrayMesh? Commit(bool uvs = false)
    {
        if (_v.Count == 0) return null;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _n.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _c.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = _uv.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}

/// <summary>
/// Client only: a tile's street signs (#2462, <see cref="StreetSignBuilder"/>), one node per tile on
/// <see cref="IWorldGround.TileFurnished"/> like the shop fronts, parented to the tile's node. The plan runs off the main
/// thread on the tile's roads, buildings and addresses; the node is added back on it.
/// </summary>
public partial class StreetSigns : Node
{
    private const string NodeName = "StreetSigns";

    private readonly IWorldGround _ground;
    private ShaderMaterial _plates = null!;
    private ShaderMaterial _letters = null!;
    private static int _told;

    /// <summary>Each tile node's furnishing count: a plan that comes back after its tile was unfurnished or furnished again is dropped.</summary>
    private readonly Dictionary<ulong, int> _generation = new();

    /// <summary>A leaf's roads alone, in its anchor frame (<c>EarthLeaves.RoadsOf</c>); null on the flat world.</summary>
    public Func<CubeKey, RoadTile?>? LeafRoads { get; init; }

    public StreetSigns(IWorldGround ground)
    {
        Name = "StreetSigns";
        _ground = ground;
    }

    public StreetSigns() : this(null!) { }

    public override void _Ready()
    {
        if (_ground == null || StreetSignBuilder.Off) return;
        _plates = Styles.StyleKit.Material(Styles.MaterialRole.Prop);
        _plates.SetShaderParameter("flicker", 0f);
        FogUniforms.Apply(_plates);
        _letters = ShopSignAtlas.Material(this);
        GameSettings.Changed += ApplyFog;
        _ground.TileFurnished += OnFurnished;
        _ground.TileUnfurnished += OnUnfurnished;
    }

    private void ApplyFog() => FogUniforms.Apply(_plates);

    public override void _ExitTree()
    {
        if (_ground == null || StreetSignBuilder.Off) return;
        GameSettings.Changed -= ApplyFog;
        _ground.TileFurnished -= OnFurnished;
        _ground.TileUnfurnished -= OnUnfurnished;
    }

    private void OnUnfurnished(GroundTile tile, ChunkNode node)
    {
        _generation.Remove(node.GetInstanceId());
        node.GetNodeOrNull(NodeName)?.QueueFree();
    }

    private void OnFurnished(GroundTile tile, ChunkNode node, DoorSpot[] doors)
    {
        node.GetNodeOrNull(NodeName)?.QueueFree();
        int generation = _generation[node.GetInstanceId()] = _generation.GetValueOrDefault(node.GetInstanceId()) + 1;
        if (_ground.Content is not { } source) return;
        var id = _ground.ContentName(tile);
        var signDoors = doors.Select(StreetSignBuilder.DoorOf).ToArray();
        _ = PlanAsync(source, id, node, signDoors, generation);
    }

    private async Task PlanAsync(IChunkSource source, TileId id, ChunkNode node, SignDoor[] doors, int generation)
    {
        try
        {
            // the roads and buildings first: a leaf's are at hand right after its furnishing (#2707)
            var roads = await source.LoadRoadsAsync(id).ConfigureAwait(false);
            var buildings = await source.LoadBuildingsAsync(id).ConfigureAwait(false);
            // Swiss signs on Swiss tiles: Ontario's street blades are its own (#2223)
            if (buildings == null || buildings.Profile != RulesProfileId.Switzerland) return;
            var addresses = await source.LoadAddressesAsync(id).ConfigureAwait(false);
            // the streets that start past the tile's edge at its junctions (#2707)
            var beyond = roads != null ? await BeyondAsync(source, id, roads, LeafRoads).ConfigureAwait(false) : null;
            var plan = await Task.Run(() =>
            {
                var grids = StreetSignBuilder.GridsOf(buildings.Buildings);
                var names = roads != null ? StreetSignPlan.Names(roads, buildings.Buildings, addresses, doors, grids, beyond) : new();
                var numbers = StreetSignPlan.Numbers(buildings.Buildings, addresses, doors, grids);
                var posts = roads != null ? StreetSignPlan.OneWays(roads, beyond) : new();
                if (roads != null && !StreetSignBuilder.ZonesOff) posts.AddRange(StreetSignPlan.Zones(roads, beyond));   // #2523
                return (names, numbers, posts, style: PlateStyle.Of(BuildingMeshBuilder.CantonOf(buildings)));
            }).ConfigureAwait(false);
            Callable.From(() => Attach(id, node, generation, plan.names, plan.numbers, plan.posts, plan.style)).CallDeferred();
        }
        catch (Exception ex)
        {
            GD.PushError($"[signs] planning a tile's street signs failed: {ex}");
        }
    }

    /// <summary>The neighbouring tiles' streets at a tile's junctions near its edges, in its frame (<see cref="Leaves.RoadsBeyond"/>).</summary>
    public static async Task<List<StreetSignPlan.BeyondStreet>> BeyondAsync(IChunkSource source, TileId id, RoadTile roads, Func<CubeKey, RoadTile?>? leafRoads)
    {
        var beyond = new List<StreetSignPlan.BeyondStreet>();
        foreach (var t in Leaves.RoadsBeyond.Tiles(id, roads, StreetSignPlan.MouthReach))
        {
            var theirs = Leaves.LeafTileName.TryLeaf(t, out var leaf) ? await Task.Run(() => leafRoads?.Invoke(leaf)).ConfigureAwait(false)
                : await source.LoadRoadsAsync(t).ConfigureAwait(false);
            if (theirs != null) beyond.AddRange(Leaves.RoadsBeyond.Into(id, roads, t, theirs));
        }
        return beyond;
    }

    private void Attach(TileId id, ChunkNode node, int generation, List<WallPlate> names, List<WallPlate> numbers, List<PostSign> posts, PlateStyle style)
    {
        if (!IsInstanceValid(node) || !node.IsInsideTree() || _generation.GetValueOrDefault(node.GetInstanceId()) != generation) return;
        var signs = StreetSignBuilder.Build(names, numbers, posts, style, _plates, _letters);
        if (signs == null) return;
        signs.Name = NodeName;
        node.AddChild(signs);
        if (_told < 5)
        {
            _told++;
            GD.Print($"[signs] {Leaves.LeafTileName.FileStem(id)}: {names.Count} name plates, {numbers.Count} house numbers, {posts.Count(p => p.Kind == StreetSignKind.OneWay)} one-way, " +
                $"{posts.Count(p => p.Kind == StreetSignKind.NoEntry)} no-entry, {posts.Count(p => p.Kind >= StreetSignKind.Zone30)} zone signs");
        }
        // --signname <text>: where this tile's plates of that street went (as --signcheck prints them, tile-local)
        if (CmdArgs.Value("--signname") is { } only)
            foreach (var p in names.Where(n => n.Text.Contains(only, StringComparison.OrdinalIgnoreCase)))
                GD.Print($"[signs]   {id} name '{p.Text}' at {p.Position.X:F1},{p.Position.Y:F1},{p.Position.Z:F1} facing {p.Outward.X:F2},{p.Outward.Z:F2}");
    }
}
