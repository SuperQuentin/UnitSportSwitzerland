using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A page of the Ledger (#3121): a floating sheet 0.9 x 1.2 m, origin at its centre, read from its −Z side.
/// It unfolds along two creases from <c>opensAt</c>; its last line writes itself from <see cref="WritesAt"/>.
/// </summary>
public sealed partial class LedgerPage : Node3D, IFilmPiece
{
    private const float Width = 0.9f, Third = 0.4f, LettersPerSecond = 14f, TextWidth = 0.72f;
    private const int FontPixels = 96;
    private static readonly StringName TimeParam = "t", StrengthParam = "strength", DrawnParam = "drawn";

    private readonly double _opensAt;
    private readonly Node3D _sheet = new(), _top = new(), _bottom = new();
    private readonly ShaderMaterial _paper, _glow;
    private readonly Label3D? _written;
    private readonly string[] _prefixes = [""];
    private int _shown = -1;
    private readonly List<(Label3D Label, float Y, Node3D Panel)> _printed = [];
    private string? _marginText;
    private ShaderMaterial? _ink;
    private float _travel;
    private int _letters;
    private ShaderMaterial? _devilInk;
    private float _devilTravel;
    private int _devilLetters;
    private List<(Label3D Label, Vector3 At)>? _flying;

    /// <summary>When the last line starts writing itself (seconds of the shot).</summary>
    public double WritesAt { get; init; }

    /// <summary>
    /// Lines a child wrote by hand under the printed ones, which then stand higher ("\n" between them), fitted to the
    /// page. Only the letters of <see cref="ChildHand"/>.
    /// </summary>
    public string? Margin
    {
        get => _marginText;
        init
        {
            _marginText = value;
            if (value == null) return;
            // the printed lines close up into the upper part, a shade smaller
            for (int i = 0; i < _printed.Count; i++)
            {
                var (label, _, panel) = _printed[i];
                label.PixelSize *= 0.9f;
                Place(label, Uncreased(0.445f - i * 0.42f / Math.Max(_printed.Count - 1, 1)), panel);
            }
            var mesh = ChildHand.Write(value.Split('\n'), 0.052f, 0.70f, 0.145f, out float travel);
            _ink = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_ink.gdshader"), RenderPriority = 2 };
            _travel = travel;
            _letters = value.Length;
            // on the bottom third, wholly under its crease
            _bottom.AddChild(new MeshInstance3D
            {
                Mesh = mesh, MaterialOverride = _ink, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, -0.385f - _bottom.Position.Y, -0.011f),
            });
        }
    }

    /// <summary>When the margin's writing starts (seconds of the shot).</summary>
    public double MarginAt { get; init; }

    public float MarginLettersPerSecond { get; init; } = 11f;

    /// <summary>One large line in red ink, a grown slanted hand, across the middle of a page without printed lines.</summary>
    public string? DevilWrites
    {
        init
        {
            if (value == null) return;
            var mesh = ChildHand.Write([value], 0.12f, 0.66f, 0.2f, out _devilTravel, ink: 0.07f, fair: true);
            _devilInk = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_ink.gdshader"), RenderPriority = 2 };
            _devilInk.SetShaderParameter("ink", new Color("8f060c"));
            _devilLetters = value.Length;
            _sheet.AddChild(new MeshInstance3D
            {
                Mesh = mesh, MaterialOverride = _devilInk, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                Position = new Vector3(0f, -0.05f, -0.011f),
            });
        }
    }

    /// <summary>When <see cref="DevilWrites"/> starts (seconds of the shot).</summary>
    public double DevilAt { get; init; }

    public float DevilLettersPerSecond { get; init; } = 6f;

    /// <summary>When the letters of the last printed line lift off the page and fly away.</summary>
    public double? LettersFly { get; init; }

    public Func<Vector3, float>? Floor { set { } }

    public LedgerPage(string[] lines, double opensAt)
    {
        _opensAt = opensAt;
        WritesAt = opensAt + 1.0;
        AddChild(_sheet);
        _paper = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_page.gdshader") };
        _glow = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_glow.gdshader"), RenderPriority = -1 };
        _sheet.AddChild(new MeshInstance3D { Mesh = new QuadMesh { Size = new Vector2(1.8f, 2.2f) }, MaterialOverride = _glow, Position = new Vector3(0f, 0f, 0.03f) });

        _top.Position = new Vector3(0f, Third / 2f, 0f);
        _bottom.Position = new Vector3(0f, -Third / 2f, 0f);
        _sheet.AddChild(_top);
        _sheet.AddChild(_bottom);
        _sheet.AddChild(Panel(Third / 2f, -Third / 2f, 0f));
        _top.AddChild(Panel(Third, 0f, Third / 2f));
        _bottom.AddChild(Panel(0f, -Third, -Third / 2f));

        var font = ResourceLoader.Load<FontFile>("res://assets/fonts/SairaCondensed-ExtraBold.ttf");
        float step = Mathf.Min(0.17f, 0.96f / Mathf.Max(lines.Length, 1));
        for (int i = 0; i < lines.Length; i++)
        {
            float y = Uncreased(((lines.Length - 1) / 2f - i) * step);
            float pixel = Mathf.Min(0.11f, step * 0.75f) / FontPixels;
            float wide = font.GetStringSize(lines[i], HorizontalAlignment.Left, -1, FontPixels).X * pixel;
            if (wide > TextWidth) { pixel *= TextWidth / wide; wide = TextWidth; }

            bool last = i == lines.Length - 1;
            var label = new Label3D
            {
                Text = lines[i], Font = font, FontSize = FontPixels, PixelSize = pixel, Shaded = false, DoubleSided = false,
                OutlineSize = 0, Modulate = new Color(last ? "a80d14" : "16090b"), RenderPriority = 1,
                HorizontalAlignment = last ? HorizontalAlignment.Left : HorizontalAlignment.Center,
                Position = new Vector3(last ? wide / 2f : 0f, 0f, -0.003f),
                Rotation = new Vector3(0f, Mathf.Pi, 0f),
            };
            var panel = PanelAt(y);
            panel.AddChild(label);
            Place(label, y, panel);
            _printed.Add((label, y, panel));
            if (!last) continue;
            _written = label;
            _prefixes = new string[lines[i].Length + 1];
            for (int c = 0; c <= lines[i].Length; c++) _prefixes[c] = lines[i][..c];
        }
    }

    public void Show(double t)
    {
        float since = (float)(t - _opensAt);
        _sheet.Visible = since >= 0f;
        if (since < 0f) return;
        float grow = 1f - Mathf.Pow(1f - Mathf.Clamp(since / 0.2f, 0f, 1f), 3f);
        _sheet.Scale = Vector3.One * Mathf.Max(grow, 0.01f);
        _sheet.Position = new Vector3(0f, Mathf.Sin((float)t * 1.7f) * 0.025f, 0f);
        _sheet.Rotation = new Vector3(Mathf.Sin((float)t * 1.1f) * 0.035f, Mathf.Sin((float)t * 0.8f) * 0.07f, Mathf.Sin((float)t * 0.6f) * 0.02f);
        // the top third falls open first, the bottom one after it
        float top = Fold((since - 0.12f) / 0.45f), bottom = Fold((since - 0.30f) / 0.45f);
        _top.Rotation = new Vector3(-top, 0f, 0f);
        _bottom.Rotation = new Vector3(bottom, 0f, 0f);
        // a folded third lies just in front of the middle's writing
        _top.Position = new Vector3(0f, Third / 2f, -0.012f * Mathf.Clamp(top, 0f, 1f));
        _bottom.Position = new Vector3(0f, -Third / 2f, -0.018f * Mathf.Clamp(bottom, 0f, 1f));
        _paper.SetShaderParameter(TimeParam, (float)t);
        _glow.SetShaderParameter(StrengthParam, grow * Mathf.Clamp((since - 0.2f) / 0.5f, 0f, 1f) * (0.55f + 0.12f * Mathf.Sin((float)t * 3f)));

        _ink?.SetShaderParameter(DrawnParam, _travel * Mathf.Clamp((float)(t - MarginAt) * MarginLettersPerSecond / _letters, 0f, 1f));

        _devilInk?.SetShaderParameter(DrawnParam, _devilTravel * Mathf.Clamp((float)(t - DevilAt) * DevilLettersPerSecond / _devilLetters, 0f, 1f));

        if (_written == null) return;
        if (LettersFly is { } fly) Fly((float)(t - fly));
        int letters = Mathf.Clamp((int)((t - WritesAt) * LettersPerSecond), 0, _prefixes.Length - 1);
        if (letters == _shown) return;
        _shown = letters;
        _written.Text = _prefixes[letters];
    }

    // the line becomes its letters, each leaving on its own way
    private void Fly(float since)
    {
        if (_flying == null)
        {
            // one label a letter, where the whole line has it
            var text = _prefixes[^1];
            var line = _written!;
            var panel = (Node3D)line.GetParent();
            var start = line.Position + (panel == _sheet ? Vector3.Zero : panel.Position with { Z = 0f });
            _flying = [];
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == ' ') continue;
                float before = line.Font.GetStringSize(text[..i], HorizontalAlignment.Left, -1, FontPixels).X * line.PixelSize;
                var letter = (Label3D)line.Duplicate();
                letter.Text = text[i].ToString();
                var at = start + new Vector3(-before, 0f, -0.004f);
                // turned about its own middle, not its left edge
                float half = line.Font.GetStringSize(letter.Text, HorizontalAlignment.Left, -1, FontPixels).X * line.PixelSize / 2f;
                letter.HorizontalAlignment = HorizontalAlignment.Center;
                _sheet.AddChild(letter);
                _flying.Add((letter, at with { X = at.X - half }));
            }
        }
        _written!.Visible = since < 0f;
        for (int i = 0; i < _flying.Count; i++)
        {
            var (letter, at) = _flying[i];
            letter.Visible = since >= 0f;
            if (since < 0f) continue;
            float k = Mathf.Max(since - 0.09f * i * FilmMesh.Noise(i * 3 + 1) - 0.03f * i, 0f);
            float drift = FilmMesh.Noise(i * 3 + 2) - 0.5f;
            // lifts off the paper, then is taken up and away
            letter.Position = at + new Vector3(drift * 0.35f * k * k + Mathf.Sin(k * 5f + i) * 0.02f * k, 0.12f * k + 0.45f * k * k,
                -Mathf.Min(k, 0.25f) * 0.3f);
            letter.Rotation = new Vector3(Mathf.Sin(k * 4f + i) * 0.5f * Mathf.Min(k * 3f, 1f), Mathf.Pi, drift * 5f * k);
        }
    }

    // no line across a crease
    private static float Uncreased(float y)
    {
        float crease = Mathf.Sign(y) * Third / 2f;
        if (Mathf.Abs(y - crease) < 0.04f) y = crease + (Mathf.Abs(y) < Third / 2f ? -0.04f : 0.04f) * Mathf.Sign(y);
        return y;
    }

    private Node3D PanelAt(float y) => y > Third / 2f ? _top : y < -Third / 2f ? _bottom : _sheet;

    // on the third of the sheet it falls on, moving it there if need be
    private void Place(Label3D label, float y, Node3D from)
    {
        var panel = PanelAt(y);
        if (panel != from) label.Reparent(panel, false);
        label.Position = label.Position with { Y = y - (panel == _sheet ? 0f : panel.Position.Y) };
    }

    // folded flat against the middle at 0, open at 1, a little past it on the way
    private static float Fold(float k)
    {
        k = Mathf.Clamp(k, 0f, 1f);
        float back = 1f + 2.7f * Mathf.Pow(k - 1f, 3f) + 1.7f * Mathf.Pow(k - 1f, 2f);
        return (1f - back) * Mathf.DegToRad(177f);
    }

    // one third of the sheet, its y from 'high' to 'low' round its hinge; UVs are of the whole page
    private MeshInstance3D Panel(float high, float low, float hinge)
    {
        float x = Width / 2f;
        float V(float y) => (0.6f - (y + hinge)) / 1.2f;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        // wound to face −Z, where screen left is +X
        arrays[(int)Mesh.ArrayType.Vertex] = new[]
        {
            new Vector3(x, high, 0f), new Vector3(-x, high, 0f), new Vector3(-x, low, 0f),
            new Vector3(x, high, 0f), new Vector3(-x, low, 0f), new Vector3(x, low, 0f),
        };
        arrays[(int)Mesh.ArrayType.TexUV] = new[]
        {
            new Vector2(0f, V(high)), new Vector2(1f, V(high)), new Vector2(1f, V(low)),
            new Vector2(0f, V(high)), new Vector2(1f, V(low)), new Vector2(0f, V(low)),
        };
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return new MeshInstance3D { Mesh = mesh, MaterialOverride = _paper, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }
}
