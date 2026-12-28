using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// The lights under each step on the air (#3150): at every point of the list a flat glowing white-red ring, born at its
/// time, popping open and gone <see cref="Life"/> s later. Points are the soles' places, in the piece's frame.
/// </summary>
public sealed partial class StepLights : Node3D, IFilmPiece
{
    private const float Life = 1.2f;
    private const int Most = 48;

    private readonly Func<double, IReadOnlyList<(Vector3 At, double Born)>> _steps;
    private readonly float _radius;
    private readonly MultiMesh _multi;

    public Func<Vector3, float>? Floor { set { } }

    public StepLights(Func<double, IReadOnlyList<(Vector3 At, double Born)>> steps, float radius = 0.55f)
    {
        (_steps, _radius) = (steps, radius);
        _multi = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = Ring(),
            InstanceCount = Most, VisibleInstanceCount = 0,
        };
        var material = new StandardMaterial3D
        {
            VertexColorUseAsAlbedo = true, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha, CullMode = BaseMaterial3D.CullModeEnum.Disabled, DisableFog = true,
        };
        AddChild(new MultiMeshInstance3D
        {
            Multimesh = _multi, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(Vector3.One * -500f, Vector3.One * 1000f),
        });
    }

    public void Show(double t)
    {
        var steps = _steps(t);
        int n = 0;
        for (int i = 0; i < steps.Count && n < Most; i++)
        {
            var (at, born) = steps[i];
            float age = (float)(t - born);
            if (age < 0f || age >= Life) continue;
            float pop = 1f - Mathf.Exp(-age * 18f);
            float size = _radius * pop * (1f + 0.6f * age / Life);
            _multi.SetInstanceTransform(n, new Transform3D(new Basis(Vector3.Up, born > 0 ? (float)born * 3f : 0f) * Basis.FromScale(new Vector3(size, 1f, size)), at));
            _multi.SetInstanceColor(n, new Color(1f, 1f, 1f, 1f - Mathf.SmoothStep(0.35f, Life, age)));
            n++;
        }
        _multi.VisibleInstanceCount = n;
    }

    // radius 1: a soft white heart, a hard white ring, a red one outside it, and sparks
    private static ArrayMesh Ring()
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        Color white = new Color(1f, 0.97f, 0.95f), red = new Color("e8141c"), glow = new Color("ff5048");
        void Band(float r0, float r1, Color c0, Color c1, float y)
        {
            const int sides = 32;
            for (int i = 0; i < sides; i++)
            {
                float a = Mathf.Tau * i / sides, b = Mathf.Tau * (i + 1) / sides;
                Vector3 P(float angle, float r) => new(Mathf.Cos(angle) * r, y, Mathf.Sin(angle) * r);
                vertices.AddRange([P(a, r0), P(a, r1), P(b, r1), P(a, r0), P(b, r1), P(b, r0)]);
                foreach (var c in new[] { c0, c1, c1, c0, c1, c0 }) colors.Add(c.SrgbToLinear());
            }
        }
        Band(0f, 0.55f, white with { A = 0.85f }, white with { A = 0.15f }, 0f);
        Band(0.62f, 0.8f, white, white, 0.004f);
        Band(0.8f, 0.98f, red, red, 0.008f);
        Band(0.98f, 1.35f, glow with { A = 0.75f }, glow with { A = 0f }, 0.012f);
        for (int i = 0; i < 8; i++)
        {
            float a = Mathf.Tau * i / 8f + 0.2f;
            var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var side = out_.Cross(Vector3.Up) * 0.06f;
            vertices.AddRange([out_ * 1.35f + side, out_ * (1.75f + 0.25f * (i % 2)), out_ * 1.35f - side]);
            for (int k = 0; k < 3; k++) colors.Add((k == 1 ? red : white).SrgbToLinear());
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
