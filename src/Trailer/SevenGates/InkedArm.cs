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

    public InkedArm()
    {
        AddChild(_hand);
        _hand.AddChild(FilmHand.Sleeve(Jacket, 0.26f, 0.40f, 0.052f, 0.039f, rolled: true));
        var font = ResourceLoader.Load<FontFile>("res://assets/fonts/SairaCondensed-SemiBold.ttf");
        Write(font, "ELLE S'APPELLE", -0.022f, 0.072f, 0.018f, 1);
        Write(font, "MILA", 0.022f, 0.064f, 0.040f, 2);
        BuildPen();
    }

    public void Show(double t)
    {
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
            var (y, normal) = FilmHand.Top(px, pz - Wrist);
            var up = (Vector3.Forward - normal * Vector3.Forward.Dot(normal)).Normalized();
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
