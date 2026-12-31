using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A lift station's pass gates and boards (#3383), the origin on the ground, facing -Z the way one walks through. Every
/// vertex carries its <see cref="LiftSurface"/> in CUSTOM0.x and UVs in metres, for <see cref="MaterialRole.Ropeway"/>.
/// Cached: every station shares them.
/// </summary>
public static class LiftBoardMeshes
{
    /// <summary>How wide a gate's post is, m, and how high its leaves hang.</summary>
    public const float PostWidth = 0.14f, LeafY = 0.95f;
    /// <summary>A board's size, the depth of its panel, and how high its middle is, m.</summary>
    public const float BoardWidth = 2.6f, BoardHeight = 0.9f, BoardDepth = 0.12f, BoardMiddle = 2.7f;

    private static readonly Color Steel = new(0.46f, 0.48f, 0.50f), Dark = new(0.20f, 0.21f, 0.23f), Panel = new(0.02f, 0.03f, 0.05f),
        Accent = new(0.93f, 0.72f, 0.10f), Rubber = new(0.10f, 0.10f, 0.11f);
    private static readonly Dictionary<(string, float), ArrayMesh> Cache = new();

    private delegate void Box(Vector3 centre, Vector3 size, LiftSurface surface, Color colour);

    /// <summary>A post between two gates, or at a row's end, with the reader on its near side.</summary>
    public static ArrayMesh Post => Kept("post", 0, box =>
    {
        box(new Vector3(0, 0.55f, 0), new Vector3(PostWidth, 1.1f, 0.5f), LiftSurface.Galvanised, Steel);
        box(new Vector3(0, 1.13f, 0), new Vector3(PostWidth + 0.04f, 0.06f, 0.54f), LiftSurface.Moulded, Dark);
        box(new Vector3(0, 1.02f, 0.27f), new Vector3(PostWidth - 0.01f, 0.16f, 0.05f), LiftSurface.Moulded, Panel);
        box(new Vector3(0, 0.02f, 0), new Vector3(0.2f, 0.04f, 0.6f), LiftSurface.Rubber, Rubber);
    });

    /// <summary>A leaf of a gate <paramref name="way"/> m wide, hinged at its origin, reaching half the way across along -X.</summary>
    public static ArrayMesh Leaf(float way) => Kept("leaf", way, box =>
    {
        float w = way / 2 - 0.02f;
        box(new Vector3(-w / 2, 0, 0), new Vector3(w, 0.05f, 0.04f), LiftSurface.Painted, Accent);
        box(new Vector3(-w / 2, -0.32f, 0), new Vector3(w, 0.05f, 0.04f), LiftSurface.Painted, Accent);
        box(new Vector3(-w + 0.025f, -0.16f, 0), new Vector3(0.05f, 0.27f, 0.03f), LiftSurface.Painted, Accent);
    });

    /// <summary>A board over a way <paramref name="width"/> m wide, its middle <paramref name="middle"/> m up, on two posts; 0: on a wall, its middle at the origin.</summary>
    public static ArrayMesh Board(float width, float middle)
    {
        if (middle == 0)
            return Build(box =>
            {
                box(new Vector3(0, 0, -0.03f), new Vector3(BoardWidth + 0.1f, BoardHeight + 0.1f, BoardDepth), LiftSurface.Galvanised, Steel);
                box(Vector3.Zero, new Vector3(BoardWidth, BoardHeight, BoardDepth), LiftSurface.Printed, Panel);
            });
        float half = Mathf.Max(width, BoardWidth) / 2 + 0.15f, top = middle + BoardHeight / 2;
        return Build(box =>
        {
            foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            {
                box(new Vector3(side * half, top / 2, 0), new Vector3(0.12f, top, 0.12f), LiftSurface.Galvanised, Steel);
                box(new Vector3(side * half, 0.05f, 0), new Vector3(0.3f, 0.1f, 0.3f), LiftSurface.Concrete, new Color(0.60f, 0.59f, 0.57f));
            }
            box(new Vector3(0, top + 0.05f, 0), new Vector3(2 * half + 0.12f, 0.1f, 0.14f), LiftSurface.Galvanised, Steel);
            box(new Vector3(0, middle, 0), new Vector3(BoardWidth, BoardHeight, BoardDepth), LiftSurface.Printed, Panel);
        });
    }

    private static ArrayMesh Kept(string key, float size, Action<Box> make)
    {
        if (!Cache.TryGetValue((key, size), out var mesh)) Cache[(key, size)] = mesh = Build(make);
        return mesh;
    }

    private static ArrayMesh Build(Action<Box> make)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        st.SetCustomFormat(0, SurfaceTool.CustomFormat.RFloat);
        make((centre, size, surface, colour) =>
        {
            foreach (var n in (ReadOnlySpan<Vector3>)[Vector3.Right, Vector3.Left, Vector3.Up, Vector3.Down, Vector3.Back, Vector3.Forward])
            {
                var u = Mathf.Abs(n.Y) > 0.5f ? Vector3.Right : Vector3.Up.Cross(n);
                // U along the length, from the panel's own corner
                if (Mathf.Abs(u.Dot(size)) < Mathf.Abs(n.Cross(u).Dot(size))) u = n.Cross(u);
                var v = n.Cross(u);
                float w = Mathf.Abs(u.Dot(size)) / 2, h = Mathf.Abs(v.Dot(size)) / 2;
                var middle = centre + n * Mathf.Abs(n.Dot(size)) / 2;
                // clockwise seen from outside: Godot's front
                foreach (var (a, b) in (ReadOnlySpan<(int, int)>)[(-1, -1), (1, 1), (1, -1), (-1, -1), (-1, 1), (1, 1)])
                {
                    st.SetNormal(n);
                    st.SetColor(colour with { A = 0 });
                    st.SetUV(new Vector2((a + 1) * w, (b + 1) * h));
                    st.SetCustom(0, new Color((float)surface, 0, 0, 0));
                    st.AddVertex(middle + u * (a * w) + v * (b * h));
                }
            }
        });
        ShowcaseTrace.Mark();
        return st.Commit();
    }

    [Showcase("World", "Ropeways")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        yield return ("Pass gates", () => new LiftGates(3, 1f) { Shown = 0.4f });
        yield return ("Station board", () => new LiftBoard(2.6f, 2.7f, "Médran", "Gondola", "Open", "Next cabin in 12 s", true));
        yield return ("Station board, a long name", () => new LiftBoard(2.6f, 2.7f, "Trockener Steg - Matterhorn glacier paradise", "Cable car", "Open", "Leaves in 45 s", true));
        yield return ("Station board, the longest", () => new LiftBoard(2.6f, 2.7f, "Barzettes - Marolires (Violettes Express) - Marolires - Violettes (Violettes Express)", "Gondola", "Open", "One every 12 s, 9 min to the top", true));
        yield return ("Station board, closed", () => new LiftBoard(2.6f, 2.7f, "Bettmeralp", "Cable car", "Closed for strong wind", "", false));
    }
}

/// <summary>A row of pass gates side by side (#3383), one post between two: two leaves each, a light that says whether the lift is open.</summary>
public partial class LiftGates : Node3D
{
    private readonly Node3D[] _left, _right;
    private readonly float[] _open;
    private readonly MeshInstance3D[] _lights;
    private readonly float _pitch;

    /// <summary>For the viewer: every gate this far open.</summary>
    public float Shown { init { for (int i = 0; i < _open.Length; i++) Set(i, value); } }

    public LiftGates(int count, float pitch)
    {
        _pitch = pitch;
        (_left, _right, _open, _lights) = (new Node3D[count], new Node3D[count], new float[count], new MeshInstance3D[count]);
        var material = StyleKit.Material(MaterialRole.Ropeway);
        float way = pitch - LiftBoardMeshes.PostWidth, half = way / 2;
        var leaf = LiftBoardMeshes.Leaf(way);
        Add(LiftBoardMeshes.Post, new Vector3(X(0) - pitch / 2, 0, 0), material);
        for (int i = 0; i < count; i++)
        {
            float x = X(i);
            Add(LiftBoardMeshes.Post, new Vector3(x + pitch / 2, 0, 0), material);
            _right[i] = Add(leaf, new Vector3(x + half, LiftBoardMeshes.LeafY, 0), material);
            _left[i] = Add(leaf, new Vector3(x - half, LiftBoardMeshes.LeafY, 0), material);
            _left[i].Rotation = new Vector3(0, Mathf.Pi, 0);
            _lights[i] = Add(Lamp, new Vector3(x + pitch / 2, 1.18f, 0.1f), Lit(true));
        }
    }

    public LiftGates() : this(1, 1) { }

    private float X(int i) => (i - (_open.Length - 1) / 2f) * _pitch;

    /// <summary>Where gate <paramref name="i"/>'s middle is, in the row's frame.</summary>
    public Vector3 Middle(int i) => new(X(i), 0, 0);
    public int Count => _open.Length;
    public float Opening(int i) => _open[i];

    private MeshInstance3D Add(Mesh mesh, Vector3 at, Material material)
    {
        var node = new MeshInstance3D { Mesh = mesh, Position = at, MaterialOverride = material, VisibilityRangeEnd = 90 };
        AddChild(node);
        return ZoomRanges.Track(node);
    }

    /// <summary>Turns gate <paramref name="i"/>'s leaves out of the way, 0 shut to 1 open; they swing the way one walks.</summary>
    public void Set(int i, float open)
    {
        if (_open[i] == open) return;
        _open[i] = open;
        float turn = Mathf.SmoothStep(0, 1, open) * Mathf.Pi * 0.48f;
        _right[i].Rotation = new Vector3(0, -turn, 0);
        _left[i].Rotation = new Vector3(0, Mathf.Pi + turn, 0);
    }

    public void SetLift(bool open)
    {
        foreach (var l in _lights) l.MaterialOverride = Lit(open);
    }

    private static readonly SphereMesh Lamp = new() { Radius = 0.04f, Height = 0.08f, RadialSegments = 8, Rings = 4 };
    private static StandardMaterial3D? _green, _red;

    private static StandardMaterial3D Lit(bool open) => open
        ? _green ??= new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.25f, 0.95f, 0.35f) }
        : _red ??= new() { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(0.95f, 0.2f, 0.15f) };
}

/// <summary>A board on its posts (#3383): the lift's name, what it is, whether it is open, and the wait. Read from +Z.</summary>
public partial class LiftBoard : Node3D
{
    private readonly Label3D _state, _wait;
    private static readonly Color Good = new(0.35f, 0.95f, 0.45f), Bad = new(1f, 0.42f, 0.32f), White = new(0.96f, 0.97f, 1f), Dim = new(0.82f, 0.86f, 0.92f);

    public LiftBoard(float width, float middle, string name, string kind, string state, string wait, bool open)
    {
        var board = new MeshInstance3D { Mesh = LiftBoardMeshes.Board(width, middle), MaterialOverride = StyleKit.Material(MaterialRole.Ropeway), VisibilityRangeEnd = 160 };
        AddChild(board);
        ZoomRanges.Track(board);
        float z = LiftBoardMeshes.BoardDepth / 2 + 0.012f;
        bool named = name.Length > 0;
        var (first, second) = LiftNames.Lines(named ? name : kind);
        bool two = second.Length > 0;
        Line(first, new Vector3(0, middle + (two ? 0.33f : 0.25f), z), two ? 0.18f : 0.27f, White);
        if (two) Line(second, new Vector3(0, middle + 0.17f, z), 0.18f, White);
        if (named) Line(kind, new Vector3(0, middle + (two ? 0.02f : 0.05f), z), 0.13f, Dim);
        _state = Line("", new Vector3(0, middle - 0.14f, z), 0.18f, White);
        _wait = Line("", new Vector3(0, middle - 0.33f, z), 0.14f, White);
        Show(state, wait, open);
    }

    public LiftBoard() : this(2.6f, 2.7f, "", "", "", "", true) { }

    /// <summary>New words; the caller hands them over only when they changed.</summary>
    public void Show(string state, string wait, bool open)
    {
        _state.Text = state;
        _state.Modulate = open ? Good : Bad;
        _wait.Text = wait;
    }

    /// <summary>One line, <paramref name="height"/> m tall letters' box, narrowed until it fits the board.</summary>
    private Label3D Line(string text, Vector3 at, float height, Color color)
    {
        var label = new Label3D
        {
            Text = text, FontSize = 48, PixelSize = height / 60f, Modulate = color, OutlineSize = 0, Font = Ui.UiTheme.Bold, DoubleSided = false, Position = at,
            Width = (LiftBoardMeshes.BoardWidth - 0.15f) / (height / 60f), AutowrapMode = TextServer.AutowrapMode.Off, VisibilityRangeEnd = 70,
        };
        // a long name: smaller letters, never past the edge
        float wide = Ui.UiTheme.Bold.GetStringSize(text, fontSize: 48).X * label.PixelSize, room = LiftBoardMeshes.BoardWidth - 0.15f;
        if (wide > room) label.PixelSize *= room / wide;
        AddChild(label);
        return ZoomRanges.Track(label);
    }
}
