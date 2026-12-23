using Godot;
using Glyph = UnitSport.Avatar.Face.HeadGlyph;

namespace UnitSport.Avatar.Face;

/// <summary>
/// The pixel effects over a face's head (#2168, phase B; docs/notes/avatar/head-fx.md): a "!", a "?",
/// zzz, hearts, steam, sparkles, notes, snow, dizzy stars, shock lines. A pool of quads under one
/// node placed at the head centre; <see cref="Show"/> hands each quad its glyph and motion (an instance
/// uniform) only when the effect changes, and <c>shaders/body/head_fx.gdshader</c> billboards and
/// animates them off TIME. Nothing is built or allocated per frame; the atlas, mesh and material are
/// made once and shared by every head. Past <see cref="Player.FootPlayer.FaceDrawDistance"/> the quads
/// are not drawn (their visibility range).
/// </summary>
public partial class HeadFxNode : Node3D
{
    private const int Pool = 8;
    private const int Cell = 16;
    private static readonly StringName USlot = "fx_slot", ULife = "fx_life";
    /// <summary>How long a let-go effect takes to fade out, s: about the face's own ease back.</summary>
    public const float FadeSeconds = 0.5f;
    private float _fade;
    private static readonly StringName UGlyphs = "glyphs", UCount = "glyph_count";

    private static QuadMesh? _quad;
    private static ShaderMaterial? _material;
    private readonly MeshInstance3D[] _slots = new MeshInstance3D[Pool];

    /// <summary>What it shows now.</summary>
    public HeadFx Shown { get; private set; }

    /// <summary>The visual layers the quads were last put on (<c>FootPlayer.ShowHeadFx</c>): the own-body layer in the owner's eye view (#2495).</summary>
    public uint DrawLayers { get; set; } = 1u;

    // the glyphs, 16 px cells, centred: k outline, w white, r red, p pink, y yellow, g grey, B blue, b pale blue, G green
    private static readonly string[][] Art =
    {
        new[] { "kkkkkk", "krrrrk", "krrrrk", "krrrrk", ".krrk.", ".krrk.", ".krrk.", ".kkkk.", "......", ".kkkk.", ".krrk.", ".kkkk." },
        new[] { "..kkkkkk..", ".kyyyyyyk.", "kyykkkkyyk", "kkk...kyyk", ".....kyyk.", "....kyyk..", "...kyyk...", "...kyyk...", "...kkkk...", "..........", "...kkkk...", "...kyyk...", "...kkkk..." },
        new[] { "kkkkkkkkkk", "kwwwwwwwwk", "kkkkkkwwwk", ".....kwwk.", "....kwwk..", "...kwwk...", "..kwwk....", ".kwwkkkkkk", "kwwwwwwwwk", "kkkkkkkkkk" },
        new[] { ".kkk..kkk.", "krrrkkrrrk", "krprrrrrrk", "krrrrrrrrk", "krrrrrrrrk", ".krrrrrrk.", "..krrrrk..", "...krrk...", "....kk...." },
        new[] { "...kkkk.....", "..kwwwwk.kk.", ".kwwwwwwkwwk", "kwwwwwwwwwwk", "kwwwwwwwwwgk", "kgwwwwwwwggk", ".kggwwwgggk.", "..kkkkkkkk.." },
        new[] { ".....k.....", "....kyk....", "....kyk....", "...kywyk...", ".kkywwwykk.", "kyywwwwwyyk", ".kkywwwykk.", "...kywyk...", "....kyk....", "....kyk....", ".....k....." },
        new[] { "...kkk..", "...kBBk.", "...kBkBk", "...kBk.k", "...kBk..", "...kBk..", "kkkkBk..", "kBBBBk..", "kBBBBk..", ".kkkk..." },
        new[] { "...kkkkkkkk", "...kBBBBBBk", "...kBkkkkBk", "...kBk..kBk", "...kBk..kBk", ".kkkBk.kkBk", "kBBBBkkBBBk", "kBBBBkkBBBk", ".kkkk..kkk." },
        new[] { "....B....", ".B..B..B.", "..B.b.B..", "...bbb...", "BBbbwbbBB", "...bbb...", "..B.b.B..", ".B..B..B.", "....B...." },
        new[] { ".....k.....", "....kyk....", "....kyk....", "kkkkyyykkkk", "kyyyyyyyyyk", ".kyyyyyyyk.", "..kyyyyyk..", "..kyykyyk..", ".kyyk.kyyk.", ".kkk...kkk." },
        new[] { "kkk", "kwk", "kwk", "kwk", "kwk", "kwk", "kwk", "kwk", "kwk", "kkk" },
        // the concert crowd's faces (#2552): joy, sad (a tear), angry, calm
        new[] { "...kkkkkk...", "..kyyyyyyk..", ".kyyyyyyyyk.", "kyykkyykkyyk", "kykyykkyykyk", "kyyyyyyyyyyk", "kykkkkkkkkyk", "kykwwwwwwkyk", "kyykwwwwkyyk", ".kyykkkkyyk.", "..kyyyyyyk..", "...kkkkkk..." },
        new[] { "...kkkkkk...", "..kbbbbbbk..", ".kbbbbbbbbk.", "kbbkkbbkkbbk", "kbbbkbbkbbbk", "kbbBbbbbbbbk", "kbBBBbbbbbbk", "kbBBBkkkkbbk", "kbbBkbbbbkbk", ".kbkbbbbbbk.", "..kbbbbbbk..", "...kkkkkk..." },
        new[] { "...kkkkkk...", "..krrrrrrk..", ".krrrrrrrrk.", "krkkrrrrkkrk", "krrrkkrkkrrk", "krrrkkrkkrrk", "krrrrrrrrrrk", "krrkkkkkkrrk", "krkwkwkwwkrk", ".rkkkkkkkkr.", "..krrrrrrk..", "...kkkkkk..." },
        new[] { "...kkkkkk...", "..kGGGGGGk..", ".kGGGGGGGGk.", "kGGGGGGGGGGk", "kGkGGkkGGkGk", "kGGkkGGkkGGk", "kGGGGGGGGGGk", "kGGGGGGGGGGk", "kGGkGGGGkGGk", ".kGGkkkkGGk.", "..kGGGGGGk..", "...kkkkkk..." },
    };

    private static Color Ink(char c) => c switch
    {
        'k' => new Color(0.10f, 0.07f, 0.10f),
        'w' => new Color(0.97f, 0.96f, 0.94f),
        'r' => new Color(0.92f, 0.16f, 0.22f),
        'p' => new Color(1.00f, 0.62f, 0.72f),
        'y' => new Color(1.00f, 0.84f, 0.20f),
        'g' => new Color(0.74f, 0.75f, 0.80f),
        'B' => new Color(0.25f, 0.45f, 0.95f),
        'b' => new Color(0.68f, 0.86f, 1.00f),
        'G' => new Color(0.55f, 0.90f, 0.55f),
        _ => new Color(0f, 0f, 0f, 0f),
    };

    /// <summary>The glyphs side by side, made once: a 16 px cell each.</summary>
    public static ImageTexture Atlas => _atlas ??= MakeAtlas();
    private static ImageTexture? _atlas;

    private static ImageTexture MakeAtlas()
    {
        var img = Image.CreateEmpty(Cell * Art.Length, Cell, false, Image.Format.Rgba8);
        for (int g = 0; g < Art.Length; g++)
        {
            var rows = Art[g];
            int h = rows.Length, top = (Cell - h) / 2;
            for (int y = 0; y < h; y++)
            {
                string row = rows[y];
                int left = g * Cell + (Cell - row.Length) / 2;
                for (int x = 0; x < row.Length; x++)
                    if (row[x] != '.') img.SetPixel(left + x, top + y, Ink(row[x]));
            }
        }
        return ImageTexture.CreateFromImage(img);
    }

    /// <summary>The atlas's cells across.</summary>
    public static int GlyphCount => Art.Length;

    private static ShaderMaterial Material()
    {
        if (_material != null) return _material;
        _material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/body/head_fx.gdshader") };
        _material.SetShaderParameter(UGlyphs, Atlas);
        _material.SetShaderParameter(UCount, (float)Art.Length);
        return _material;
    }

    // per effect: (glyph, motion, phase, the motion's own number) for each of its quads
    private static readonly (HeadFx Fx, Vector4[] Quads)[] Recipes =
    {
        (HeadFx.ShockLines, new[] { Q(Glyph.Line, 6, 0f, -0.75f), Q(Glyph.Line, 6, 0.3f, 0f), Q(Glyph.Line, 6, 0.6f, 0.75f) }),
        (HeadFx.Exclaim, new[] { Q(Glyph.Exclaim, 0, 0f, 0f) }),
        (HeadFx.Question, new[] { Q(Glyph.Question, 0, 0f, 1f) }),
        (HeadFx.Zzz, new[] { Q(Glyph.Z, 1, 0f, 0f), Q(Glyph.Z, 1, 1f / 3f, 0f), Q(Glyph.Z, 1, 2f / 3f, 0f) }),
        (HeadFx.Hearts, new[] { Q(Glyph.Heart, 1, 0f, -1f), Q(Glyph.Heart, 1, 1f / 3f, 1f), Q(Glyph.Heart, 1, 2f / 3f, -2.5f) }),
        (HeadFx.Steam, new[] { Q(Glyph.Puff, 2, 0f, -1f), Q(Glyph.Puff, 2, 0.25f, 1f), Q(Glyph.Puff, 2, 0.5f, -1f), Q(Glyph.Puff, 2, 0.75f, 1f) }),
        (HeadFx.Sparkles, new[] { Q(Glyph.Sparkle, 3, 0f, 0f), Q(Glyph.Sparkle, 3, 1f / 3f, 0f), Q(Glyph.Sparkle, 3, 2f / 3f, 0f) }),
        (HeadFx.Notes, new[] { Q(Glyph.Note, 1, 0f, 0f), Q(Glyph.Notes, 1, 0.5f, -1.5f) }),
        (HeadFx.Snow, new[] { Q(Glyph.Flake, 5, 0f, -1f), Q(Glyph.Flake, 5, 0.37f, 0.2f), Q(Glyph.Flake, 5, 0.7f, 1.1f) }),
        (HeadFx.DizzyStars, new[] { Q(Glyph.Star, 4, 0f, 0f), Q(Glyph.Star, 4, 1f / 3f, 0f), Q(Glyph.Star, 4, 2f / 3f, 0f) }),
    };

    private static Vector4 Q(Glyph g, int motion, float phase, float w) => new((float)g, motion, phase, w);

    public HeadFxNode()
    {
        Name = "HeadFx";
        _quad ??= new QuadMesh { Size = Vector2.One };
        var material = Material();
        for (int i = 0; i < Pool; i++)
        {
            _slots[i] = new MeshInstance3D
            {
                Name = $"Fx{i}",
                Mesh = _quad,
                MaterialOverride = material,
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                // the shader moves the quad up to ~0.7 m off the node: keep it from being culled at the screen's edge
                ExtraCullMargin = 1f,
                VisibilityRangeEnd = Player.FootPlayer.FaceDrawDistance,
                Visible = false,
            };
            // a zoomed lens draws them further out, as every other range (styles/zoom-lod)
            Styles.ZoomRanges.Track(_slots[i]);
            AddChild(_slots[i]);
        }
    }

    /// <summary>
    /// Shows <paramref name="fx"/> (several bits at once is fine); <see cref="HeadFx.None"/> fades what shows
    /// out over <see cref="FadeSeconds"/> (<see cref="Step"/>). A no-op when unchanged.
    /// </summary>
    public void Show(HeadFx fx)
    {
        if (fx == Shown) return;
        Shown = fx;
        if (fx == HeadFx.None)
        {
            _fade = FadeSeconds;
            return;
        }
        if (_fade > 0f)
        {
            _fade = 0f;
            foreach (var s in _slots) s.SetInstanceShaderParameter(ULife, 1f);
        }
        int n = 0;
        foreach (var (kind, quads) in Recipes)
        {
            if ((fx & kind) == 0) continue;
            foreach (var q in quads)
            {
                if (n == Pool) break;
                _slots[n].SetInstanceShaderParameter(USlot, q);
                _slots[n].Visible = true;
                n++;
            }
        }
        for (; n < Pool; n++) _slots[n].Visible = false;
    }

    /// <summary>One frame of a fade out: one float per quad while it lasts, then the quads hidden.</summary>
    public void Step(float dt)
    {
        if (_fade <= 0f) return;
        _fade -= dt;
        float life = Mathf.Max(0f, _fade) / FadeSeconds;
        foreach (var s in _slots)
        {
            if (!s.Visible) continue;
            if (_fade > 0f) s.SetInstanceShaderParameter(ULife, life);
            else
            {
                s.Visible = false;
                s.SetInstanceShaderParameter(ULife, 1f);
            }
        }
    }

    /// <summary>The quads showing now, for probes.</summary>
    public int QuadsShown
    {
        get
        {
            int n = 0;
            foreach (var s in _slots) if (s.Visible) n++;
            return n;
        }
    }
}
