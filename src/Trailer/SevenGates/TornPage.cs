using System;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The Devil's blank page of the Ledger (#3150): 0.9 x 1.2 m, origin at its centre, read from its -Z side. From
/// <c>tearsAt</c> it rips from top to bottom, and the halves swing apart, fall and burn away.
/// </summary>
public sealed partial class TornPage : Node3D, IFilmPiece
{
    private const float Width = 0.9f, Height = 1.2f, RipFor = 0.35f, Gone = 1.6f;
    private const int Rows = 30, Sparks = 40;
    private static readonly StringName TimeParam = "t", StrengthParam = "strength", BurnParam = "burn", RipParam = "rip";

    private readonly double _tearsAt;
    private readonly Node3D _sheet = new();
    private readonly Node3D[] _halves = new Node3D[2];
    private readonly ShaderMaterial _paper, _glow, _edge;
    private readonly MultiMeshInstance3D _sparks;

    public Func<Vector3, float>? Floor { set { } }

    public TornPage(double tearsAt)
    {
        _tearsAt = tearsAt;
        AddChild(_sheet);
        // the Ledger page's own look, with fire eating it
        var page = GD.Load<Shader>("res://shaders/film_page.gdshader").Code
            .Replace("void fragment() {", "uniform float burn = 0.0;\nvoid fragment() {")
            .Replace("ALBEDO = c;", """
                if (burn > 0.0) {
                        float ash = vnoise(m * 7.0) * 0.7 + vnoise(m * 29.0) * 0.3;
                        if (ash < burn) discard;
                        if (ash < burn + 0.09) c = mix(vec3(1.0, 0.82, 0.25), vec3(0.75, 0.09, 0.02), (ash - burn) / 0.09);
                        else if (ash < burn + 0.17) c *= 0.3;
                    }
                    ALBEDO = c;
                """);
        _paper = new ShaderMaterial { Shader = new Shader { Code = page } };
        _glow = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_glow.gdshader"), RenderPriority = -1 };
        _sheet.AddChild(new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(1.8f, 2.2f) }, MaterialOverride = _glow, Position = new Vector3(0f, 0f, 0.03f),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        });
        // the rip's white-hot edge, drawn down the page as far as it has gone
        _edge = new ShaderMaterial { Shader = new Shader { Code = EdgeCode } };
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? 1f : -1f;
            var half = new Node3D();
            half.AddChild(new MeshInstance3D { Mesh = Half(side), MaterialOverride = _paper, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            half.AddChild(new MeshInstance3D { Mesh = Edge(side), MaterialOverride = _edge, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            _halves[i] = half;
            _sheet.AddChild(half);
        }
        var spark = new FilmMesh();
        spark.Box(Vector3.Zero, new Vector3(0.016f, 0.03f, 0.008f), new Color("ffb028"));
        var multi = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = spark.Build(), InstanceCount = Sparks };
        for (int i = 0; i < Sparks; i++) multi.SetInstanceTransform(i, Transform3D.Identity);
        multi.CustomAabb = new Aabb(new Vector3(-2f, -2f, -1f), new Vector3(4f, 4f, 2f));
        _sparks = new MultiMeshInstance3D { Multimesh = multi, MaterialOverride = FilmMesh.Glow(), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        _sheet.AddChild(_sparks);
    }

    private const string EdgeCode = """
        shader_type spatial;
        render_mode unshaded, cull_disabled, shadows_disabled;
        uniform float rip = 0.0;
        uniform float burn = 0.0;
        void fragment() {
            // UV.y runs from the top of the page to its foot
            if (UV.y > rip || burn > 0.45) discard;
            ALBEDO = mix(vec3(1.0, 0.93, 0.6), vec3(0.9, 0.2, 0.02), clamp(UV.x + burn, 0.0, 1.0));
        }
        """;

    public void Show(double t)
    {
        float s = (float)(t - _tearsAt);
        _sheet.Visible = s < Gone;
        if (!_sheet.Visible) return;
        _sheet.Position = new Vector3(0f, Mathf.Sin((float)t * 1.7f) * 0.025f, 0f);
        _sheet.Rotation = new Vector3(Mathf.Sin((float)t * 1.1f) * 0.035f, Mathf.Sin((float)t * 0.8f) * 0.07f, Mathf.Sin((float)t * 0.6f) * 0.02f);
        float rip = Mathf.Clamp(s / RipFor, 0f, 1f), after = Mathf.Max(s - RipFor, 0f);
        float burn = Mathf.Clamp((s - 0.55f) / (Gone - 0.6f), 0f, 1f) * 1.02f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? 1f : -1f;
            // while it rips each half turns about the page's foot, where they still hold
            float lean = -side * (0.13f * rip + 0.5f * after);
            var pivot = new Vector3(0f, -Height / 2f, 0f);
            var basis = Basis.FromEuler(new Vector3(-0.25f * after, side * 0.9f * after, lean));
            var moved = new Vector3(side * 0.28f * after, -0.55f * after * after, 0f);
            _halves[i].Transform = new Transform3D(basis, pivot - basis * pivot + moved);
        }
        _paper.SetShaderParameter(TimeParam, (float)t);
        _paper.SetShaderParameter(BurnParam, burn);
        _edge.SetShaderParameter(RipParam, s < 0f ? 0f : rip);
        _edge.SetShaderParameter(BurnParam, burn);
        float flash = s < 0f ? 0f : Mathf.Exp(-s * 4f);
        _glow.SetShaderParameter(StrengthParam, (0.55f + 0.12f * Mathf.Sin((float)t * 3f) + 0.4f * flash) * Mathf.Clamp(1f - (s - 0.6f), 0f, 1f));

        _sparks.Visible = s >= 0f;
        if (s < 0f) return;
        for (int i = 0; i < Sparks; i++)
        {
            float N(int k) => FilmMesh.Noise(i * 7 + k + 70);
            float down = i / (float)Sparks, born = down * RipFor, u = s - born, life = 0.35f + 0.6f * N(0);
            bool alive = u >= 0f && u < life;
            var at = new Vector3(Split(down), Height / 2f - down * Height, -0.03f)
                + new Vector3((N(1) - 0.5f) * 1.4f, N(2) * 0.8f, -0.25f * N(3)) * u + Vector3.Down * (1.2f * u * u);
            var turn = new Basis(Vector3.Back, N(4) * 6f + u * 8f);
            float size = alive ? 1f - u / life : 0f;
            _sparks.Multimesh.SetInstanceTransform(i, new Transform3D(turn.Scaled(Vector3.One * Mathf.Max(size, 0.001f)), alive ? at : new Vector3(0f, 0f, 0.02f)));
        }
    }

    // where the rip runs, x over the way down (0 the head, 1 the foot)
    private static float Split(float down)
    {
        int j = Mathf.Clamp((int)(down * Rows), 0, Rows - 1);
        float At(int k) => (k % 2 == 0 ? 0.022f : -0.022f) + 0.05f * Mathf.Sin(k * 0.45f) + FilmMesh.Noise(k + 9, -0.022f, 0.022f);
        return Mathf.Lerp(At(j), At(j + 1), down * Rows - j);
    }

    // the half on the side of 'side' (+X, screen left), its UVs the whole page's
    private static ArrayMesh Half(float side)
    {
        var vertices = new Vector3[Rows * 6];
        var uvs = new Vector2[Rows * 6];
        for (int j = 0; j < Rows; j++)
        {
            float y0 = Height / 2f - Height * j / Rows, y1 = Height / 2f - Height * (j + 1) / Rows;
            float s0 = Split(j / (float)Rows), s1 = Split((j + 1f) / Rows);
            float left0 = side > 0f ? Width / 2f : s0, left1 = side > 0f ? Width / 2f : s1;
            float right0 = side > 0f ? s0 : -Width / 2f, right1 = side > 0f ? s1 : -Width / 2f;
            Vector3[] quad = [new(left0, y0, 0f), new(right0, y0, 0f), new(right1, y1, 0f), new(left0, y0, 0f), new(right1, y1, 0f), new(left1, y1, 0f)];
            for (int k = 0; k < 6; k++)
            {
                vertices[j * 6 + k] = quad[k];
                uvs[j * 6 + k] = new Vector2((Width / 2f - quad[k].X) / Width, (Height / 2f - quad[k].Y) / Height);
            }
        }
        return Mesh(vertices, uvs);
    }

    // a thin ribbon along the half's torn side, just before the page
    private static ArrayMesh Edge(float side)
    {
        const float wide = 0.016f;
        var vertices = new Vector3[Rows * 6];
        var uvs = new Vector2[Rows * 6];
        for (int j = 0; j < Rows; j++)
        {
            float v0 = j / (float)Rows, v1 = (j + 1f) / Rows;
            Vector3 a = new(Split(v0), Height / 2f - Height * v0, -0.012f), b = new(Split(v1), Height / 2f - Height * v1, -0.012f);
            var out_ = new Vector3(side * wide, 0f, 0f);
            Vector3[] quad = [a, a + out_, b + out_, a, b + out_, b];
            Vector2[] uv = [new(0f, v0), new(1f, v0), new(1f, v1), new(0f, v0), new(1f, v1), new(0f, v1)];
            for (int k = 0; k < 6; k++)
            {
                vertices[j * 6 + k] = quad[k];
                uvs[j * 6 + k] = uv[k];
            }
        }
        return Mesh(vertices, uvs);
    }

    private static ArrayMesh Mesh(Vector3[] vertices, Vector2[] uvs)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = uvs;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
