using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// Noé's school notebook in close-up (#3150): a squared page 0.22 x 0.30 m, origin at its centre, read from -Z, held by a
/// child's two hands, one with a pencil that writes <c>lines</c> in blue from <c>writesAt</c>.
/// </summary>
public sealed partial class NotebookPage : Node3D, IFilmPiece
{
    private const float Width = 0.22f, Height = 0.30f, Cell = 0.012f, MarginX = -0.086f;
    private static readonly Color Paper = new("f8f5ea"), Grid = new("9cc9dc"), Red = new("d2161d"), Cover = new("c4131a"), Coat = new("2b4a7a");
    private static readonly StringName DrawnParam = "drawn";

    private readonly double _writesAt;
    private readonly ShaderMaterial _ink;
    private readonly List<(float Run, Vector2 At)> _path = [];
    private readonly float _travel, _textY = 0.035f;
    private readonly int _letters;
    private readonly Node3D _writer;

    public float LettersPerSecond { get; init; } = 11f;

    public Func<Vector3, float>? Floor { set { } }

    public NotebookPage(string[] lines, double writesAt)
    {
        _writesAt = writesAt;
        var all = string.Join('\n', lines).Split('\n');
        foreach (var line in all) _letters += line.Length;

        // drawn as seen: x to the reader's right, z toward the reader
        var page = new Node3D { Rotation = new Vector3(0f, Mathf.Pi, 0f) };
        AddChild(page);
        page.AddChild(Sheet());
        const float TextWidth = Width / 2f - 0.008f - (MarginX + 0.008f);
        var mesh = ChildHand.Write(all, 0.012f, TextWidth, Cell * 3f, out _travel, left: true, ink: 0.095f, path: _path);
        _ink = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_ink.gdshader") };
        _ink.SetShaderParameter("ink", new Color("172f9a"));
        // the mesh is already mirrored for a reader on -Z: turn it back
        page.AddChild(new MeshInstance3D
        {
            Mesh = mesh, MaterialOverride = _ink, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Position = new Vector3(MarginX + 0.008f + TextWidth / 2f, _textY, 0.018f), Rotation = new Vector3(0f, Mathf.Pi, 0f),
        });

        page.AddChild(Holder());
        (_writer, var hand) = Grip.Writing(1, 0.78f, new Color("f2b632"), new Vector3(0.55f, -0.45f, 0.70f), new Vector3(0.50f, -0.86f, 0.10f), held: 0.046f);
        hand.AddChild(FilmHand.Sleeve(Coat, 0.035f, 0.36f, 0.036f, 0.027f, rolled: false));
        page.AddChild(_writer);
    }

    public void Show(double t)
    {
        float run = _travel * Mathf.Clamp((float)(t - _writesAt) * LettersPerSecond / Math.Max(_letters, 1), 0f, 1f);
        _ink.SetShaderParameter(DrawnParam, run);
        var pen = ChildHand.Pen(_path, run);
        float shift = MarginX + 0.008f + (Width / 2f - 0.008f - MarginX - 0.008f) / 2f;
        double since = t - _writesAt;
        // lifted before the first word and after the last
        float lift = since < 0 ? Mathf.Min((float)-since, 0.3f) * 0.05f : run >= _travel ? Mathf.Min((float)since - _letters / LettersPerSecond, 0.4f) * 0.04f : 0f;
        _writer.Position = new Vector3(pen.X + shift, pen.Y + _textY - Mathf.Max(lift, 0f) * 0.6f, 0.0195f + Mathf.Max(lift, 0f));
    }

    // the squares are paper and lines side by side in one plane, so nothing lies on anything
    private static Node3D Sheet()
    {
        var page = new Node3D();
        var mesh = new FilmMesh();
        void Flat(float x0, float x1, float y0, float y1, float z, Color c) =>
            mesh.Quad(new(x0, y0, z), new(x1, y0, z), new(x1, y1, z), new(x0, y1, z), c, Vector3.Back);
        mesh.Block(-Width / 2f, Width / 2f, -Height / 2f, Height / 2f, -0.004f, 0f, Paper);
        mesh.Block(-Width / 2f - 0.006f, Width / 2f + 0.006f, -Height / 2f - 0.006f, Height / 2f + 0.006f, -0.014f, -0.011f, Cover);
        const float Line = 0.0008f, Z = 0.009f;
        var xs = new List<float> { MarginX };
        for (float x = MarginX + Cell; x < Width / 2f - 0.003f; x += Cell) xs.Add(x);
        for (float x = MarginX - Cell; x > -Width / 2f + 0.003f; x -= Cell) xs.Add(x);
        xs.Sort();
        foreach (float x in xs)
        {
            float half = x == MarginX ? Line * 1.2f : Line / 2f;
            Flat(x - half, x + half, -Height / 2f + 0.004f, Height / 2f - 0.004f, Z, x == MarginX ? Red : Grid);
        }
        for (float y = -Height / 2f + 0.012f; y < Height / 2f - 0.004f; y += Cell)
        {
            float from = -Width / 2f;
            foreach (float x in xs)
            {
                float half = x == MarginX ? Line * 1.2f : Line / 2f;
                Flat(from, x - half, y - Line / 2f, y + Line / 2f, Z, Grid);
                from = x + half;
            }
            Flat(from, Width / 2f, y - Line / 2f, y + Line / 2f, Z, Grid);
        }
        page.AddChild(mesh.Node(FilmMesh.Glow()));
        return page;
    }

    // the other hand, at the page's lower left corner: the thumb on the paper, the fingers behind it
    private static FilmHand Holder()
    {
        var hand = new FilmHand(-1, 1.1f, armTo: 0.05f);
        var (thumb, index) = Grip.Pinch(hand, 0.038f, others: 0.1f);
        Grip.Place(hand, (thumb + index) / 2f, index - thumb, Vector3.Back,
            new Vector3(-Width / 2f + 0.012f, -0.095f, -0.002f), Vector3.Forward, new Vector3(-0.72f, -0.69f, 0f), 0.78f);
        hand.AddChild(FilmHand.Sleeve(Coat, 0.035f, 0.36f, 0.036f, 0.027f, rolled: false));
        return hand;
    }
}
