using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A taut hemp rope (#3150): three twisted strands laid at equal steps along <see cref="Path"/> (a polyline in the piece's
/// frame; give a curve enough points). The twist is carried from segment to segment, so it never jumps.
/// </summary>
public sealed partial class Rope : Node3D, IFilmPiece
{
    private const float StepInRadii = 5f;

    private readonly Func<double, IReadOnlyList<Vector3>> _path;
    private readonly float _radius;
    private readonly MultiMesh _segments;
    private static ArrayMesh? _strands;

    public Func<Vector3, float>? Floor { set { } }

    /// <param name="maxLength">The longest the path gets, metres: how many segments are made.</param>
    public Rope(Func<double, IReadOnlyList<Vector3>> path, float radius, float maxLength = 60f)
    {
        (_path, _radius) = (path, radius);
        int most = Mathf.CeilToInt(maxLength / (radius * StepInRadii)) + 1;
        _segments = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = _strands ??= Strands(), InstanceCount = most, VisibleInstanceCount = 0 };
        AddChild(new MultiMeshInstance3D { Multimesh = _segments, MaterialOverride = FilmMesh.Lit });
    }

    public void Show(double t)
    {
        var path = _path(t);
        int count = path.Count;
        float total = 0f;
        for (int i = 1; i < count; i++) total += path[i].DistanceTo(path[i - 1]);
        Visible = count > 1 && total > 0.01f;
        if (!Visible) return;
        int n = Math.Clamp(Mathf.CeilToInt(total / (_radius * StepInRadii)), 1, _segments.InstanceCount);
        float step = total / n;
        int at = 0;
        float run = 0f, span = path[1].DistanceTo(path[0]);
        var from = path[0];
        var normal = Vector3.Zero;
        Vector3 low = from, high = from;
        for (int i = 0; i < n; i++)
        {
            float want = step * (i + 1);
            while (at < count - 2 && run + span < want)
            {
                run += span;
                at++;
                span = path[at + 1].DistanceTo(path[at]);
            }
            var to = path[at].Lerp(path[at + 1], span > 1e-6f ? Mathf.Clamp((want - run) / span, 0f, 1f) : 1f);
            var along = to - from;
            float length = Mathf.Max(along.Length(), 1e-4f);
            along = along.LengthSquared() > 1e-10f ? along / length : Vector3.Down;
            var carried = normal - along * normal.Dot(along);
            normal = carried.LengthSquared() > 1e-4f ? carried.Normalized()
                : along.Cross(Mathf.Abs(along.Y) > 0.9f ? Vector3.Right : Vector3.Up).Normalized();
            var basis = new Basis(normal * _radius, along * length * 1.04f, normal.Cross(along) * _radius);
            _segments.SetInstanceTransform(i, new Transform3D(basis, (from + to) * 0.5f));
            low = low.Min(to);
            high = high.Max(to);
            from = to;
        }
        _segments.VisibleInstanceCount = n;
        GetChild<MultiMeshInstance3D>(0).CustomAabb = new Aabb(low, high - low).Grow(_radius * 2f);
    }

    // a length of 1 along Y, a third of a turn of three strands: the next one's start is this one's end
    private static ArrayMesh Strands()
    {
        const int sides = 7, rings = 6;
        var vertices = new List<Vector3>();
        var normals = new List<Vector3>();
        var colours = new List<Color>();
        var index = new List<int>();
        Color[] hemp = [new("d8b173"), new("b08a4f"), new("8f6c3a")];
        for (int strand = 0; strand < 3; strand++)
        {
            int first = vertices.Count;
            for (int r = 0; r <= rings; r++)
            {
                float k = r / (float)rings, a = Mathf.Tau * (strand + k) / 3f;
                var out_ = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var across = out_.Cross(Vector3.Up);
                var centre = out_ * 0.52f + Vector3.Up * (k - 0.5f);
                for (int s = 0; s < sides; s++)
                {
                    float b = Mathf.Tau * s / sides;
                    var n = out_ * Mathf.Cos(b) + across * Mathf.Sin(b);
                    vertices.Add(centre + n * 0.55f);
                    normals.Add(n);
                    // darker where the strands meet
                    colours.Add(((hemp[strand] * (Mathf.Cos(b) < -0.3f ? 0.6f : 1f)) with { A = 1f }).SrgbToLinear());
                }
            }
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < sides; s++)
                {
                    int a = first + r * sides + s, b = first + r * sides + (s + 1) % sides, c = b + sides, d = a + sides;
                    foreach (var (x, y, z) in new[] { (a, b, c), (a, c, d) })
                    {
                        // clockwise seen from outside
                        bool turned = (vertices[y] - vertices[x]).Cross(vertices[z] - vertices[x]).Dot(normals[x] + normals[y] + normals[z]) > 0f;
                        index.AddRange([x, turned ? z : y, turned ? y : z]);
                    }
                }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colours.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = index.ToArray();
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
