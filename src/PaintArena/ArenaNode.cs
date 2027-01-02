using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;

namespace UnitSport.PaintArena;

/// <summary>
/// An arena in the scene (#2408): the grey boxes drawn once as one mesh surface, the same boxes as static collision, and the
/// paint as one R8 texture of <see cref="PaintGrid.Cells"/>, uploaded only when <see cref="PaintGrid.Version"/> changed and at
/// most once a frame. Nothing is rebuilt after <see cref="Create"/>. Local coordinates are the layout's;
/// <see cref="ToWorld"/> and the node's own <c>ToLocal</c> go through its transform.
/// </summary>
public partial class ArenaNode : Node3D
{
    private static readonly Shader PaintShader = GD.Load<Shader>("res://shaders/paint_arena.gdshader");

    private static Shader? _worldShader;
    /// <summary>The same shader with <c>IN_WORLD</c> defined: it lights itself as the sandbox's sun does, whatever lights the world around it has.</summary>
    private static Shader WorldShader => _worldShader ??= new Shader { Code = PaintShader.Code.Replace("shader_type spatial;", "shader_type spatial;\n#define IN_WORLD") };

    public ArenaLayout Layout { get; private set; } = null!;
    public PaintGrid Grid { get; private set; } = null!;

    /// <summary>Texture uploads so far and the wall time they took (ms), for the sandbox's report.</summary>
    public int Uploads { get; private set; }
    public double UploadMs { get; private set; }

    /// <summary>How much of the lights' shadows the arena takes (1: all, the sandbox; 0: none): the world's own lights are not tuned for its thin boxes and striped it black.</summary>
    public void SetShadowShare(float share) => _material?.SetShaderParameter("shadow_share", share);

    private ShaderMaterial? _material;
    private bool _inWorld;
    private Image _image = null!;
    private ImageTexture _texture = null!;
    private int _uploaded = -1;

    private static Godot.Environment? _sky;

    /// <summary>
    /// The arena's own sky for the cameras in a match: a plain light blue like the sandbox's, whatever the valley's sky is at 6000 m (near black), with an even ambient
    /// for the figures. One shared resource.
    /// </summary>
    public static Godot.Environment Sky() => _sky ??= new Godot.Environment
    {
        BackgroundMode = Godot.Environment.BGMode.Color,
        BackgroundColor = new Color(0.71f, 0.78f, 0.88f),
        AmbientLightSource = Godot.Environment.AmbientSource.Color,
        AmbientLightColor = new Color(0.85f, 0.88f, 0.95f),
        AmbientLightEnergy = 0.7f,
        TonemapMode = Godot.Environment.ToneMapper.Linear,
    };

    /// <param name="solid">Collision only, nothing drawn: the server's arena under its bots (#2590).</param>
    public static ArenaNode Create(ArenaLayout layout, bool inWorld = false, bool solid = false)
    {
        var node = new ArenaNode { Name = "PaintArena", Layout = layout, Grid = new PaintGrid(layout), _inWorld = inWorld };
        if (solid)
        {
            node.AddChild(node.BuildCollision());
            node.SetProcess(false);
            return node;
        }
        node.Build();
        return node;
    }

    /// <summary>Draws and reads another grid of the same layout (a match's shown grid: the server's paint and the player's own predictions); the texture follows on the next frame.</summary>
    public void UseGrid(PaintGrid grid)
    {
        Grid = grid;
        _uploaded = -1;
    }

    /// <summary>Paints a splat (arena-local); the texture follows on the next frame.</summary>
    public void Paint(in Splat s) => Grid.Apply(s);

    public Vector3 ToWorld(Vector3 local) => GlobalTransform * local;

    private void Build()
    {
        var grid = Grid;
        _image = Image.CreateFromData(grid.Width, grid.Height, false, Image.Format.R8, grid.Cells);
        _texture = ImageTexture.CreateFromImage(_image);
        _uploaded = grid.Version;
        var material = _material = new ShaderMaterial { Shader = _inWorld ? WorldShader : PaintShader };
        if (_inWorld)
        {
            // the sandbox's sun (rotation -52, -35 degrees) as a direction towards it, in the arena's own frame
            var toSun = -(Basis.FromEuler(new Vector3(Mathf.DegToRad(-52f), Mathf.DegToRad(-35f), 0f)) * Vector3.Forward);
            material.SetShaderParameter("sun_dir", toSun);
        }
        material.SetShaderParameter("paint_atlas", _texture);
        AddChild(new MeshInstance3D { Name = "Boxes", Mesh = BuildMesh(material), CastShadow = GeometryInstance3D.ShadowCastingSetting.On });
        AddChild(BuildCollision());
    }

    public override void _Process(double delta)
    {
        if (_texture == null || _uploaded == Grid.Version) return;   // collision only (a server's bots): nothing to upload
        long t0 = Stopwatch.GetTimestamp();
        _image.SetData(Grid.Width, Grid.Height, false, Image.Format.R8, Grid.Cells);
        _texture.Update(_image);
        _uploaded = Grid.Version;
        Uploads++;
        UploadMs += Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
    }

    // ---- the mesh ------------------------------------------------------------------------------------------------

    private sealed class Surface
    {
        public readonly List<Vector3> Pos = new(), Nor = new();
        public readonly List<Color> Col = new();
        public readonly List<Vector2> Uv2 = new();
        public readonly List<float> Tan = new(), Rect = new();
        public readonly List<int> Idx = new();

        public void Vertex(Vector3 p, Vector3 n, Vector3 tangent, Color c, Vector2 uv2, float x, float y, float w, float h)
        {
            Pos.Add(p); Nor.Add(n); Col.Add(c); Uv2.Add(uv2);
            Tan.Add(tangent.X); Tan.Add(tangent.Y); Tan.Add(tangent.Z); Tan.Add(1f);
            Rect.Add(x); Rect.Add(y); Rect.Add(w); Rect.Add(h);
        }
    }

    private Color GreyOf(int panel)
    {
        var p = Grid.Panels[panel];
        var box = Layout.Boxes[Layout.PanelBox[panel]];
        var n = p.Normal.Normalized();
        float g = n.Y > 0.5f ? 0.50f : n.Y < -0.5f ? 0.26f : 0.40f;
        g += 0.03f * ((Layout.PanelBox[panel] * 37 % 5) - 2) / 2f;   // neighbouring boxes read apart
        var c = new Color(g, g, g * 0.97f, p.Paintable ? 1f : 0f);
        return box.Tint switch
        {
            PaintTeam.A => c.Lerp(new Color(1f, 0.55f, 0.2f, c.A), 0.4f),
            PaintTeam.B => c.Lerp(new Color(0.25f, 0.5f, 1f, c.A), 0.4f),
            _ => c,
        };
    }

    private ArrayMesh BuildMesh(Material material)
    {
        var s = new Surface();
        for (int p = 0; p < Grid.Panels.Count; p++)
        {
            var panel = Grid.Panels[p];
            var n = panel.Normal.Normalized();
            var color = GreyOf(p);
            float su = panel.SizeU, sv = panel.SizeV, cu = panel.CellsU, cv = panel.CellsV;
            int baseIndex = s.Pos.Count;
            // corners: (0,0) (U,0) (U,V) (0,V); Godot's front face is clockwise, so the winding is 0-2-1, 0-3-2
            foreach (var (u, v, au, av) in new[] { (0f, 0f, 0f, 0f), (su, 0f, cu, 0f), (su, sv, cu, cv), (0f, sv, 0f, cv) })
                s.Vertex(panel.Point(u, v), n, panel.U, color, new Vector2(panel.CellX + au, panel.CellY + av), panel.CellX, panel.CellY, cu, cv);
            s.Idx.AddRange([baseIndex, baseIndex + 2, baseIndex + 1, baseIndex, baseIndex + 3, baseIndex + 2]);
        }
        // a ramp's two side triangles: plain, never painted
        foreach (var box in Layout.Boxes)
            if (box.Ramp != ArenaRamp.None) AddWedgeSides(s, box);

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = s.Pos.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = s.Nor.ToArray();
        arrays[(int)Mesh.ArrayType.Tangent] = s.Tan.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = s.Col.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = s.Uv2.ToArray();
        arrays[(int)Mesh.ArrayType.Custom0] = s.Rect.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = s.Idx.ToArray();
        var flags = (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RgbaFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, flags);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    private static void AddWedgeSides(Surface s, ArenaBox box)
    {
        var mn = box.Min; var mx = box.Max;
        bool alongX = box.Ramp is ArenaRamp.PosX or ArenaRamp.NegX;
        bool rises = box.Ramp is ArenaRamp.PosX or ArenaRamp.PosZ;
        float low = alongX ? (rises ? mn.X : mx.X) : (rises ? mn.Z : mx.Z);
        float high = alongX ? (rises ? mx.X : mn.X) : (rises ? mx.Z : mn.Z);
        foreach (bool maxSide in new[] { false, true })
        {
            float w = alongX ? (maxSide ? mx.Z : mn.Z) : (maxSide ? mx.X : mn.X);
            Vector3 P(float along, float y) => alongX ? new Vector3(along, y, w) : new Vector3(w, y, along);
            var a = P(low, mn.Y); var b = P(high, mn.Y); var c = P(high, mx.Y);
            var outward = alongX ? new Vector3(0, 0, maxSide ? 1 : -1) : new Vector3(maxSide ? 1 : -1, 0, 0);
            if ((b - a).Cross(c - a).Dot(outward) > 0) (b, c) = (c, b);   // clockwise seen from outside
            var grey = new Color(0.56f, 0.56f, 0.54f, 0f);
            int i = s.Pos.Count;
            foreach (var v in new[] { a, b, c }) s.Vertex(v, outward, Vector3.Up, grey, Vector2.Zero, 0, 0, 1, 1);
            s.Idx.AddRange([i, i + 1, i + 2]);
        }
    }

    // ---- collision -----------------------------------------------------------------------------------------------

    private StaticBody3D BuildCollision()
    {
        var body = new StaticBody3D { Name = "Collision" };
        foreach (var box in Layout.Boxes)
        {
            Shape3D shape;
            if (box.Ramp == ArenaRamp.None) shape = new BoxShape3D { Size = box.Size };
            else
            {
                bool alongX = box.Ramp is ArenaRamp.PosX or ArenaRamp.NegX;
                bool rises = box.Ramp is ArenaRamp.PosX or ArenaRamp.PosZ;
                var pts = new List<Vector3>();
                foreach (float sx in new[] { -0.5f, 0.5f })
                    foreach (float sy in new[] { -0.5f, 0.5f })
                        foreach (float sz in new[] { -0.5f, 0.5f })
                        {
                            bool atLow = alongX ? (rises ? sx < 0 : sx > 0) : (rises ? sz < 0 : sz > 0);
                            if (sy > 0 && atLow) continue;   // the low end is flat on the floor
                            pts.Add(new Vector3(sx * box.Size.X, sy * box.Size.Y, sz * box.Size.Z));
                        }
                shape = new ConvexPolygonShape3D { Points = pts.ToArray() };
            }
            body.AddChild(new CollisionShape3D { Shape = shape, Position = box.Center });
        }
        // an invisible lid over the outer walls: a marmot that climbs a painted wall cannot hop over the arena's edge
        var b = Layout.Bounds;
        float top = b.Position.Y + b.Size.Y, lidH = 16f;
        foreach (var (c, size) in new[]
        {
            (new Vector3(0, top + lidH / 2, b.Position.Z - 0.5f), new Vector3(b.Size.X + 4f, lidH, 1.2f)),
            (new Vector3(0, top + lidH / 2, b.End.Z + 0.5f), new Vector3(b.Size.X + 4f, lidH, 1.2f)),
            (new Vector3(b.Position.X - 0.5f, top + lidH / 2, 0), new Vector3(1.2f, lidH, b.Size.Z + 4f)),
            (new Vector3(b.End.X + 0.5f, top + lidH / 2, 0), new Vector3(1.2f, lidH, b.Size.Z + 4f)),
        })
            body.AddChild(new CollisionShape3D { Name = "Lid", Shape = new BoxShape3D { Size = size }, Position = c });
        return body;
    }
}
