using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A close-up of a left forearm (#3121), inner side up, "ELLE S'APPELLE MILA" inked on it. Origin at the middle of the
/// forearm, fingers toward -Z, the writing facing +Y and upright for who looks down with -Z up.
/// </summary>
public sealed partial class InkedArm : Node3D, IFilmPiece
{
    private const float Wrist = -0.13f, Lift = 0.0012f;
    private const int FontPixels = 96;
    private static readonly Color Jacket = new("3a3846");

    private readonly FilmHand _hand = new(-1) { Position = new Vector3(0f, 0f, Wrist) };
    private readonly List<(Label3D Label, Transform3D At)> _letters = [];
    private readonly Node3D _pen = new();

    /// <summary>When the writing starts (seconds of the shot); null: all of it is there.</summary>
    public double? WritesAt { get; init; }

    public float LettersPerSecond { get; init; } = 10f;

    /// <summary>When the fingers close to a fist, over 0.4 s.</summary>
    public double? ClenchAt { get; init; }

    public Func<Vector3, float>? Floor { set { } }

    private readonly int _lengthwise;
    private Node3D? _rolled, _pulled, _drips, _smudge;
    private readonly List<(Node3D Drop, double After)> _drops = [];
    private ShaderMaterial? _run;
    private bool _prepared;

    /// <summary>From then on the rain takes the ink off: it runs down the arm and is gone 2 s later.</summary>
    public double? WashedFrom { get; init; }

    /// <summary>0..1: how far the ink has been rubbed, paler letters with smears under them.</summary>
    public float Rubbed { get; init; }

    /// <summary>When the sleeve is pulled down over the writing, over 0.6 s.</summary>
    public double? SleeveAt { get; init; }

    /// <summary>Rain drops on the skin; with <see cref="WashedFrom"/> they gather from just before it.</summary>
    public bool Wet { get; init; }

    /// <summary>The end of a finger (as <see cref="FilmHand.Tip"/>) in the arm's own space.</summary>
    public Vector3 Tip(int finger) => _hand.Transform * _hand.Tip(finger);

    /// <param name="lengthwise">0: the words across the forearm. 1: along it, upright for who sees the fingers on the
    /// right; -1: along it, upright for who sees the fingers on the left.</param>
    public InkedArm(int lengthwise = 0)
    {
        _lengthwise = lengthwise;
        AddChild(_hand);
        _hand.AddChild(_rolled = FilmHand.Sleeve(Jacket, 0.26f, 0.40f, 0.052f, 0.039f, rolled: true));
        var font = ResourceLoader.Load<FontFile>("res://assets/fonts/SairaCondensed-SemiBold.ttf");
        Write(font, "ELLE S'APPELLE", lengthwise != 0 ? -0.018f : -0.022f, lengthwise != 0 ? 0.16f : 0.072f, 0.018f, 1);
        Write(font, "MILA", lengthwise != 0 ? 0.012f : 0.022f, lengthwise != 0 ? 0.13f : 0.064f, lengthwise != 0 ? 0.036f : 0.040f, 2);
        BuildPen();
    }

    public void Show(double t)
    {
        if (!_prepared) Prepare();
        Weather(t);
        float clench = ClenchAt is { } c ? Mathf.SmoothStep(0f, 1f, (float)((t - c) / 0.4)) : 0f;
        _hand.Pose(Mathf.Lerp(0.22f, 1f, clench), Mathf.Lerp(0.15f, 1f, clench));

        int written = _letters.Count;
        if (WritesAt is { } at) written = t < at ? 0 : Math.Min(_letters.Count, (int)((t - at) * LettersPerSecond) + 1);
        for (int i = 0; i < _letters.Count; i++) _letters[i].Label.Visible = i < written;

        double since = t - (WritesAt ?? 0);
        _pen.Visible = WritesAt != null && since > -0.3 && since < _letters.Count / LettersPerSecond + 0.15;
        if (!_pen.Visible) return;
        var tip = _letters[Math.Max(written - 1, 0)].At;
        // the nib scribbles over the letter it is making
        float wig = (float)t * 38f;
        _pen.Position = tip.Origin + tip.Basis.X * (Mathf.Sin(wig) * 0.0025f) + tip.Basis.Y * (Mathf.Cos(wig * 1.4f) * 0.004f)
            + Vector3.Up * (since < 0 ? (float)-since * 0.15f : 0f);
    }

    // a letter at a time, each a little off, lying on the skin
    private void Write(FontFile font, string text, float z, float width, float height, int seed)
    {
        float pixel = height / FontPixels * 1.35f;
        var advances = new float[text.Length];
        float total = 0f;
        for (int i = 0; i < text.Length; i++)
            total += advances[i] = font.GetStringSize(text[i].ToString(), HorizontalAlignment.Left, -1, FontPixels).X + (text[i] == ' ' ? 4f : 7f);
        float squeeze = Mathf.Min(pixel, width / total);
        float x = -total * squeeze / 2f;
        for (int i = 0; i < text.Length; i++)
        {
            float cx = x + advances[i] * squeeze / 2f;
            x += advances[i] * squeeze;
            if (text[i] == ' ') continue;
            float Jitter(int k) => Mathf.PosMod(Mathf.Sin((i * 12.9898f + seed * 78.233f + k * 37.719f)) * 43758.545f, 2f) - 1f;
            float px = cx + Jitter(0) * height * 0.03f, pz = z + Jitter(1) * height * 0.14f + Mathf.Sin(i * 0.9f + seed) * height * 0.09f;
            // lengthwise at 1 the word goes toward the fingers (-Z), its top toward -X; at -1 the other way round
            if (_lengthwise != 0) (px, pz) = (pz * _lengthwise, -px * _lengthwise + 0.016f);
            var (y, normal) = FilmHand.Top(px, pz - Wrist);
            var top = _lengthwise == 0 ? Vector3.Forward : Vector3.Left * _lengthwise;
            var up = (top - normal * top.Dot(normal)).Normalized();
            var right = up.Cross(normal);
            var basis = new Basis(right, up, normal).Rotated(normal, Jitter(2) * 0.24f);
            var at = new Transform3D(basis, new Vector3(px, y, pz) + normal * Lift);
            // a slant of the hand that wrote it
            var slanted = new Basis(basis.X, (basis.Y + basis.X * (0.18f + Jitter(3) * 0.14f)) * (1f + Jitter(4) * 0.16f), basis.Z);
            var label = new Label3D
            {
                Text = text[i].ToString(), Font = font, FontSize = FontPixels, PixelSize = squeeze, Modulate = FilmHand.Ink,
                Shaded = false, DoubleSided = false, OutlineSize = 3, OutlineModulate = FilmHand.Ink, RenderPriority = 1, OutlineRenderPriority = 0,
                Transform = new Transform3D(slanted, at.Origin),
            };
            AddChild(label);
            _letters.Add((label, at));
        }
    }

    // what the shot asks for beyond the bare arm: built once, at the first Show
    private void Prepare()
    {
        _prepared = true;
        if (SleeveAt != null)
        {
            _pulled = FilmHand.Sleeve(Jacket, -0.075f - Wrist, 0.56f, 0.055f, 0.044f, rolled: false);
            _hand.AddChild(_pulled);
        }
        if (Rubbed > 0f) AddChild(_smudge = Streaks(new Color("d9b5a6"), 14, 0.0042f, 0.026f * Rubbed, 0.008f, out _, 3));
        if (WashedFrom != null)
        {
            _drips = Streaks(new Color("8a6e74"), 12, 0.0017f, 0.065f, 0f, out _run, 11, down: true);
            AddChild(_drips);
        }
        if (Wet || WashedFrom != null) Drops();
        if (Rubbed > 0f)
            for (int i = 0; i < _letters.Count; i++) Fade(_letters[i].Label, 1f - Rubbed * (0.35f + 0.6f * FilmMesh.Noise(i * 7)));
    }

    private static void Fade(Label3D label, float alpha)
    {
        label.Modulate = FilmHand.Ink with { A = alpha };
        label.OutlineModulate = FilmHand.Ink with { A = alpha * alpha };
    }

    private void Weather(double t)
    {
        if (_pulled != null)
        {
            float k = Mathf.SmoothStep(0f, 1f, (float)((t - SleeveAt!.Value) / 0.6));
            _pulled.Visible = t >= SleeveAt.Value;
            _pulled.Position = new Vector3(0f, 0f, (1f - k) * 0.33f);
            _rolled!.Visible = k < 0.2f;
        }
        foreach (var (drop, after) in _drops) drop.Visible = WashedFrom == null || t >= WashedFrom.Value + after;
        if (WashedFrom is not { } from) return;
        float since = (float)(t - from);
        float left = 1f - Rubbed * 0.6f;
        for (int i = 0; i < _letters.Count; i++)
        {
            var (label, at) = _letters[i];
            float k = Mathf.Clamp((since - 0.4f * FilmMesh.Noise(i * 13 + 5)) / 1.4f, 0f, 1f);
            Fade(label, left * (1f - k));
            // the letter slides down the arm with its water
            var down = Vector3.Back;
            float slid = at.Origin.Z + down.Z * k * k * 0.016f;
            var (y, _) = FilmHand.Top(at.Origin.X, slid - Wrist);
            label.Position = new Vector3(at.Origin.X, y + Lift, slid);
        }
        _drips!.Visible = since > 0f && since < 2f;
        _run!.SetShaderParameter("drawn", since * 0.06f);
        _run.SetShaderParameter("ink", new Color("8a6e74").Lerp(FilmHand.Skin, Mathf.Clamp((since - 1f) / 1f, 0f, 1f)));
    }

    // short runs of thinned ink lying on the skin from the writing; UV.x is the way they have run
    private MeshInstance3D Streaks(Color color, int count, float half, float length, float spread, out ShaderMaterial material, int seed, bool down = false)
    {
        var verts = new List<Vector3>();
        var uv = new List<Vector2>();
        for (int i = 0; i < count; i++)
        {
            var at = _letters[(i * 7 + seed) % _letters.Count].At.Origin;
            float side = at.X + (FilmMesh.Noise(seed + i) - 0.5f) * 0.01f < 0f ? -1f : 1f;
            float run = length * (0.45f + 0.55f * FilmMesh.Noise(seed * 3 + i)), z0 = at.Z + (FilmMesh.Noise(seed * 5 + i) - 0.5f) * (0.006f + spread);
            Vector3 On(float k, float w)
            {
                // a smear goes across the arm; water runs toward the elbow, the hand being held up
                float x = down ? at.X + side * run * 0.22f * k * k + w + Mathf.Sin(k * 6f + i) * 0.0012f : at.X + side * run * k;
                float z = down ? z0 + run * k : z0 + w + run * k * 0.12f;
                x = Mathf.Clamp(x, -0.042f, 0.042f);
                var (y, normal) = FilmHand.Top(x, z - Wrist);
                return new Vector3(x, y, z) + normal * 0.0008f;
            }
            const int Steps = 8;
            for (int j = 0; j < Steps; j++)
            {
                float a = j / (float)Steps, b = (j + 1) / (float)Steps;
                float wa = half * (0.35f + a), wb = half * (0.35f + b);
                Vector3 p = On(a, -wa), q = On(a, wa), r = On(b, wb), s = On(b, -wb);
                foreach (var (v, u) in new[] { (p, a), (q, a), (r, b), (p, a), (r, b), (s, b) })
                {
                    verts.Add(v);
                    uv.Add(new Vector2(u * run, 0f));
                }
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        material = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_ink.gdshader") };
        material.SetShaderParameter("ink", color);
        material.SetShaderParameter("drawn", 1e3f);
        return new MeshInstance3D { Mesh = mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    // beads of water: a clear dome with an ink rim and a white glint
    private void Drops()
    {
        var bead = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 10, Rings = 5 };
        var glint = new StandardMaterial3D { AlbedoColor = new Color("ffffff"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
        var water = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.72f, 0.82f, 0.9f, 0.55f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        };
        for (int i = 0; i < 34; i++)
        {
            float x = (FilmMesh.Noise(i * 3 + 1) - 0.5f) * 0.074f, z = FilmMesh.Noise(i * 3 + 2) * 0.28f - 0.11f;
            float r = 0.0018f + 0.0026f * Mathf.Pow(FilmMesh.Noise(i * 3 + 3), 2f);
            var (y, normal) = FilmHand.Top(x, z - Wrist);
            var up = Vector3.Forward.Slide(normal).Normalized();
            var drop = new Node3D { Transform = new Transform3D(new Basis(up.Cross(normal), normal, -up), new Vector3(x, y, z)) };
            drop.AddChild(new MeshInstance3D
            {
                Mesh = bead, MaterialOverride = water, Scale = new Vector3(r, r * 0.55f, r * 1.3f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            drop.AddChild(new MeshInstance3D
            {
                Mesh = bead, MaterialOverride = glint, Scale = Vector3.One * r * 0.28f, Position = new Vector3(-r * 0.3f, r * 0.55f, -r * 0.3f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            AddChild(drop);
            _drops.Add((drop, -0.6 + 1.4 * FilmMesh.Noise(i * 11)));
        }
    }

    // a felt pen, its nib at the node's origin, held by nobody in frame
    private void BuildPen()
    {
        var shaft = new Node3D { Basis = new Basis(new Quaternion(Vector3.Back, new Vector3(0.55f, 0.65f, 0.45f).Normalized())) };
        _pen.AddChild(shaft);
        void Tube(float z0, float z1, float r0, float r1, Color color) => shaft.AddChild(FilmHand.Part(
            FilmHand.Loft([(new Vector3(0f, 0f, z0), r0, r0), (new Vector3(0f, 0f, z1), r1, r1)], 12, 2f), color, 0.001f));
        Tube(0f, 0.007f, 0.0004f, 0.002f, FilmHand.Ink);
        Tube(0.007f, 0.020f, 0.002f, 0.0048f, new Color("c9c6cf"));
        Tube(0.020f, 0.110f, 0.0052f, 0.0052f, new Color("d2161d"));
        Tube(0.110f, 0.122f, 0.0056f, 0.0045f, FilmHand.Ink);
        _pen.Visible = false;
        AddChild(_pen);
    }
}
