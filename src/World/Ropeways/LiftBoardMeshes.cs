using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;
using UnitSport.Styles;

namespace UnitSport.World.Ropeways;

/// <summary>
/// A lift station's pass gates and boards (#3383), in vertex colour for the prop material, the origin on the ground, facing
/// -Z the way one walks through. Cached: every station shares them.
/// </summary>
public static class LiftBoardMeshes
{
    /// <summary>A gate's way through, m; where its two leaves hang.</summary>
    public const float GateWay = 0.66f, LeafY = 0.95f;
    /// <summary>A board's size, and the depth of its panel, m.</summary>
    public const float BoardWidth = 2.6f, BoardHeight = 0.9f, BoardDepth = 0.12f;

    private static readonly Color Steel = new(0.62f, 0.65f, 0.68f), Dark = new(0.10f, 0.12f, 0.15f), Grey = new(0.32f, 0.33f, 0.35f), Accent = new(0.95f, 0.62f, 0.10f);
    private static readonly Dictionary<string, ArrayMesh> Cache = new();

    /// <summary>One gate's right-hand post, with the reader on its near side. A row of gates needs one more on the left.</summary>
    public static ArrayMesh Post => Kept("post", box =>
    {
        box(new Vector3(0, 0.55f, 0), new Vector3(0.14f, 1.1f, 0.5f), Steel);
        box(new Vector3(0, 1.13f, 0), new Vector3(0.18f, 0.06f, 0.54f), Dark);
        box(new Vector3(-0.01f, 1.02f, 0.27f), new Vector3(0.13f, 0.16f, 0.05f), Dark);
        box(new Vector3(0, 0.02f, 0), new Vector3(0.24f, 0.04f, 0.6f), Grey);
    });

    /// <summary>A leaf, hinged at its origin, reaching half the way across along -X.</summary>
    public static ArrayMesh Leaf => Kept("leaf", box =>
    {
        float w = GateWay / 2 - 0.02f;
        box(new Vector3(-w / 2, 0, 0), new Vector3(w, 0.05f, 0.04f), Accent);
        box(new Vector3(-w / 2, -0.32f, 0), new Vector3(w, 0.05f, 0.04f), Accent);
        box(new Vector3(-w + 0.025f, -0.16f, 0), new Vector3(0.05f, 0.28f, 0.03f), Accent);
    });

    /// <summary>A board over a way <paramref name="width"/> m wide, its middle <paramref name="middle"/> m up, on two posts.</summary>
    public static ArrayMesh Board(float width, float middle)
    {
        float half = Mathf.Max(width, BoardWidth) / 2 + 0.15f, top = middle + BoardHeight / 2;
        return Build(box =>
        {
            foreach (int side in (ReadOnlySpan<int>)[-1, 1])
            {
                box(new Vector3(side * half, top / 2, 0), new Vector3(0.12f, top, 0.12f), Grey);
                box(new Vector3(side * half, 0.05f, 0), new Vector3(0.3f, 0.1f, 0.3f), Grey);
            }
            box(new Vector3(0, top + 0.05f, 0), new Vector3(2 * half + 0.12f, 0.1f, 0.14f), Grey);
            box(new Vector3(0, middle, 0), new Vector3(BoardWidth, BoardHeight, BoardDepth), Dark);
        });
    }

    private static ArrayMesh Kept(string key, Action<Action<Vector3, Vector3, Color>> make)
    {
        if (!Cache.TryGetValue(key, out var mesh)) Cache[key] = mesh = Build(make);
        return mesh;
    }

    private static ArrayMesh Build(Action<Action<Vector3, Vector3, Color>> make)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        make(RopewayMeshBuilder.BoxWriter(st));
        st.GenerateNormals();
        ShowcaseTrace.Mark();
        return st.Commit();
    }

    [Showcase("World", "Ropeways")]
    private static IEnumerable<(string Name, Func<Node3D> Make)> Showcase()
    {
        yield return ("Pass gates", () => new LiftGates(3, 1f) { Shown = 0.4f });
        yield return ("Station board", () => new LiftBoard(2.6f, 2.7f, "Médran", "Gondola", "Open", "Next cabin in 12 s", true));
        yield return ("Station board, closed", () => new LiftBoard(2.6f, 2.7f, "Bettmeralp", "Cable car", "Closed for strong wind", "", false));
    }
}

/// <summary>A row of pass gates side by side (#3383): two leaves each, a light that says whether the lift is open.</summary>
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
        var material = StyleKit.Material(MaterialRole.Prop);
        float half = LiftBoardMeshes.GateWay / 2;
        for (int i = 0; i < count; i++)
        {
            float x = X(i);
            Add(LiftBoardMeshes.Post, new Vector3(x + half + 0.07f, 0, 0), material);
            Add(LiftBoardMeshes.Post, new Vector3(x - half - 0.07f, 0, 0), material);
            _right[i] = Add(LiftBoardMeshes.Leaf, new Vector3(x + half, LiftBoardMeshes.LeafY, 0), material);
            _left[i] = Add(LiftBoardMeshes.Leaf, new Vector3(x - half, LiftBoardMeshes.LeafY, 0), material);
            _left[i].Rotation = new Vector3(0, Mathf.Pi, 0);
            _lights[i] = Add(Lamp, new Vector3(x + half + 0.07f, 1.18f, 0.1f), Lit(true));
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
        return node;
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
    private static readonly Color Good = new(0.35f, 0.95f, 0.45f), Bad = new(1f, 0.42f, 0.32f), White = new(0.96f, 0.97f, 1f), Dim = new(0.72f, 0.77f, 0.84f);

    public LiftBoard(float width, float middle, string name, string kind, string state, string wait, bool open)
    {
        AddChild(new MeshInstance3D { Mesh = LiftBoardMeshes.Board(width, middle), MaterialOverride = StyleKit.Material(MaterialRole.Prop), VisibilityRangeEnd = 160 });
        float z = LiftBoardMeshes.BoardDepth / 2 + 0.012f;
        bool named = name.Length > 0;
        Line(named ? name : kind, new Vector3(0, middle + 0.25f, z), 0.27f, White);
        if (named) Line(kind, new Vector3(0, middle + 0.05f, z), 0.13f, Dim);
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
        return label;
    }
}
