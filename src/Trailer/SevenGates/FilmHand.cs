using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>
/// A close-up forearm and jointed hand for the film's inserts: wrist at the origin, fingers toward -Z, palm toward +Y,
/// thumb on the side of <c>thumb</c> (±1 along X; -1 is a left hand seen palm up). Meshes are built once; <see cref="Pose"/>
/// only turns the finger joints.
/// </summary>
internal sealed partial class FilmHand : Node3D
{
    internal static readonly Color Skin = new("f5dbc7"), Ink = new("16090b"), Nail = new("efc4b4");

    /// <summary>The forearm and palm: cross-section half-width and half-thickness along z.</summary>
    private static readonly (float Z, float Rx, float Ry)[] Arm =
    [
        (0.30f, 0.052f, 0.039f), (0.24f, 0.052f, 0.038f), (0.17f, 0.050f, 0.035f), (0.10f, 0.047f, 0.031f),
        (0.04f, 0.032f, 0.022f), (0.0f, 0.030f, 0.019f), (-0.022f, 0.036f, 0.019f), (-0.052f, 0.043f, 0.017f),
        (-0.080f, 0.0445f, 0.0140f), (-0.093f, 0.042f, 0.0115f), (-0.101f, 0.034f, 0.006f),
    ];
    private const float Squareness = 2.4f;

    private readonly Node3D[][] _fingers = new Node3D[4][];
    private readonly Node3D[] _thumb = new Node3D[3];
    private readonly int _side;
    private readonly float _girth;
    private readonly float[] _tips = new float[5];

    /// <param name="armTo">How far back the bare arm goes (z); a sleeve takes over before that.</param>
    public FilmHand(int thumb, float girth = 1f, float armTo = 0.30f)
    {
        _side = thumb;
        _girth = girth;
        var palm = new List<(Vector3, float, float)>();
        foreach (var (z, rx, ry) in Arm)
            if (z <= armTo) palm.Add((new Vector3(0f, 0f, z), rx, ry * girth));
        AddChild(Part(Loft(palm, 28, Squareness), Skin));
        // the folds of the palm and wrist, mirrored with the thumb
        Crease(0.0009f, new(0.040f, -0.066f), new(0.018f, -0.069f), new(-0.004f, -0.076f), new(-0.018f, -0.087f));
        Crease(0.0009f, new(0.040f, -0.064f), new(0.016f, -0.058f), new(-0.010f, -0.058f), new(-0.030f, -0.052f));
        Crease(0.0011f, new(0.038f, -0.062f), new(0.016f, -0.048f), new(0.006f, -0.030f), new(0.003f, -0.008f));
        Crease(0.0007f, new(0.022f, 0.002f), new(0.006f, 0.005f), new(-0.012f, 0.004f), new(-0.024f, 0.001f));

        // index to pinky: x, knuckle z, three lengths, radius
        (float X, float Z, float A, float B, float C, float R)[] f =
        [
            (0.0305f, -0.089f, 0.040f, 0.026f, 0.022f, 0.0101f), (0.0103f, -0.094f, 0.044f, 0.030f, 0.023f, 0.0104f),
            (-0.0102f, -0.091f, 0.041f, 0.028f, 0.022f, 0.0100f), (-0.0296f, -0.083f, 0.033f, 0.022f, 0.020f, 0.0090f),
        ];
        for (int i = 0; i < 4; i++)
        {
            float r = f[i].R * girth;
            var root = new Node3D { Position = new Vector3(thumb * f[i].X, 0f, f[i].Z) };
            AddChild(root);
            var a = Segment(root, Vector3.Zero, f[i].A, r * 1.04f, r * 0.91f);
            var b = Segment(a, new Vector3(0f, 0f, -f[i].A), f[i].B, r * 0.91f, r * 0.82f);
            var c = Segment(b, new Vector3(0f, 0f, -f[i].B), f[i].C, r * 0.82f, r * 0.72f);
            AddNail(c, f[i].C, r * 0.72f);
            _fingers[i] = [a, b, c];
            _tips[i] = f[i].C;
        }
        _thumb[0] = Segment(this, new Vector3(thumb * 0.022f, -0.001f, -0.012f), 0.050f, 0.0185f * girth, 0.0128f * girth);
        _thumb[1] = Segment(_thumb[0], new Vector3(0f, 0f, -0.050f), 0.031f, 0.0128f * girth, 0.0108f * girth);
        _thumb[2] = Segment(_thumb[1], new Vector3(0f, 0f, -0.031f), 0.026f, 0.0108f * girth, 0.0086f * girth);
        AddNail(_thumb[2], 0.026f, 0.0086f * girth);
        _tips[4] = 0.026f;
        Pose(0.2f, 0.2f);
    }

    // a thin fold lying on the skin, thinning to its ends; x toward the thumb
    private void Crease(float width, params Vector2[] line)
    {
        var verts = new List<Vector3>();
        for (int i = 0; i + 1 < line.Length; i++)
        {
            Vector2 a = line[i] with { X = line[i].X * _side }, b = line[i + 1] with { X = line[i + 1].X * _side };
            var side = (b - a).Normalized().Orthogonal() * width * 0.5f;
            float Taper(int j) => j == 0 || j == line.Length - 1 ? 0.15f : 1f;
            Vector3 On(Vector2 v) => new(v.X, Top(v.X, v.Y).Y + 0.0006f, v.Y);
            Vector3 p0 = On(a + side * Taper(i)), p1 = On(a - side * Taper(i)), p2 = On(b - side * Taper(i + 1)), p3 = On(b + side * Taper(i + 1));
            verts.AddRange([p0, p1, p2, p0, p2, p3]);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        AddChild(new MeshInstance3D
        {
            Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                AlbedoColor = new Color("b9786a"), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            },
        });
    }

    /// <summary>0 the fingers flat, 1 a fist; <paramref name="thumb"/> the thumb from open to wrapped over.</summary>
    public void Pose(float curl, float thumb)
    {
        for (int i = 0; i < 4; i++)
            Finger(i, Mathf.Clamp(curl + (i - 1.3f) * 0.07f * (1f - curl), 0f, 1.1f), _side * (i - 1.5f) * 0.055f * (1f - curl));
        Thumb(thumb);
    }

    /// <summary>Each finger its own curl, for a grip.</summary>
    public void Pose(float index, float middle, float ring, float pinky, float thumb)
    {
        Finger(0, index, 0f);
        Finger(1, middle, 0f);
        Finger(2, ring, 0f);
        Finger(3, pinky, 0f);
        Thumb(thumb);
    }

    /// <summary>Every joint its own angle, for <see cref="HandClasp"/>: per finger (x its spread, y z w the three joints toward the
    /// palm), per thumb joint (x toward the palm, y out from the hand), in radians.</summary>
    internal void PoseJoints(ReadOnlySpan<Vector4> fingers, ReadOnlySpan<Vector2> thumb)
    {
        for (int i = 0; i < 4; i++)
        {
            var f = fingers[i];
            _fingers[i][0].Rotation = new Vector3(f.Y, _side * f.X, 0f);
            _fingers[i][1].Rotation = new Vector3(f.Z, 0f, 0f);
            _fingers[i][2].Rotation = new Vector3(f.W, 0f, 0f);
        }
        for (int i = 0; i < 3; i++) _thumb[i].Rotation = new Vector3(thumb[i].X, -_side * thumb[i].Y, 0f);
    }

    private void Finger(int i, float c, float splay)
    {
        _fingers[i][0].Rotation = new Vector3(c * 1.40f, splay, 0f);
        _fingers[i][1].Rotation = new Vector3(c * 1.65f, 0f, 0f);
        _fingers[i][2].Rotation = new Vector3(c * 1.05f, 0f, 0f);
    }

    private void Thumb(float thumb)
    {
        float k = Mathf.Clamp(thumb, 0f, 1f);
        _thumb[0].Rotation = new Vector3(Mathf.Lerp(0.05f, 0.75f, k), -_side * Mathf.Lerp(0.72f, 0.18f, k), 0f);
        _thumb[1].Rotation = new Vector3(k * 0.20f, -_side * Mathf.Lerp(-0.20f, -0.75f, k), 0f);
        _thumb[2].Rotation = new Vector3(k * 0.20f, -_side * Mathf.Lerp(-0.10f, -0.85f, k), 0f);
    }

    /// <summary>The end of a finger (0 the index .. 3 the pinky, 4 the thumb) as posed, in the hand's own space.</summary>
    public Vector3 Tip(int finger)
    {
        var at = new Vector3(0f, 0f, -_tips[finger]);
        for (Node3D joint = finger == 4 ? _thumb[2] : _fingers[finger][2]; joint != this; joint = joint.GetParent<Node3D>())
            at = joint.Transform * at;
        return at;
    }

    /// <summary>A fingerless glove over the palm and the first joints.</summary>
    public FilmHand Glove(Color color)
    {
        var palm = new List<(Vector3, float, float)>();
        foreach (var (z, rx, ry) in Arm)
            if (z <= 0.04f && z >= -0.094f) palm.Add((new Vector3(0f, 0f, z), rx + 0.0022f, ry * _girth + 0.0022f));
        AddChild(Part(Loft(palm, 28, Squareness), color));
        foreach (var finger in _fingers)
        {
            float length = -finger[1].Position.Z, r = finger[0].GetChild<MeshInstance3D>(0).Mesh.GetAabb().Size.X / 2f + 0.0014f;
            finger[0].AddChild(Part(Loft([(new Vector3(0f, 0f, 0.006f), r, r), (new Vector3(0f, 0f, -length * 0.55f), r * 0.97f, r * 0.97f)], 14, 2f), color));
        }
        float t = _thumb[0].GetChild<MeshInstance3D>(0).Mesh.GetAabb().Size.X / 2f + 0.0014f;
        _thumb[0].AddChild(Part(Loft([(new Vector3(0f, 0f, 0.008f), t, t), (new Vector3(0f, 0f, -0.040f), t * 0.82f, t * 0.82f)], 14, 2f), color));
        return this;
    }

    /// <summary>The height of the forearm's +Y skin at (x, z), and its normal there.</summary>
    public static (float Y, Vector3 Normal) Top(float x, float z)
    {
        static float Height(float x, float z)
        {
            int i = 0;
            while (i + 2 < Arm.Length && Arm[i + 1].Z > z) i++;
            float u = Mathf.Clamp((Arm[i].Z - z) / (Arm[i].Z - Arm[i + 1].Z), 0f, 1f);
            float rx = Mathf.Lerp(Arm[i].Rx, Arm[i + 1].Rx, u), ry = Mathf.Lerp(Arm[i].Ry, Arm[i + 1].Ry, u);
            return ry * Mathf.Pow(1f - Mathf.Pow(Mathf.Min(Mathf.Abs(x) / rx, 0.999f), Squareness), 1f / Squareness);
        }
        const float D = 0.002f;
        float dx = (Height(x + D, z) - Height(x - D, z)) / (2f * D), dz = (Height(x, z + D) - Height(x, z - D)) / (2f * D);
        return (Height(x, z), new Vector3(-dx, 1f, -dz).Normalized());
    }

    private static Node3D Segment(Node3D parent, Vector3 at, float length, float r0, float r1)
    {
        var joint = new Node3D { Position = at };
        parent.AddChild(joint);
        var rings = new List<(Vector3, float, float)>();
        foreach (float a in new[] { 1.45f, 1.0f, 0.5f })
            rings.Add((new Vector3(0f, 0f, r0 * Mathf.Sin(a)), r0 * Mathf.Cos(a), r0 * Mathf.Cos(a) * 0.94f));
        rings.Add((Vector3.Zero, r0, r0 * 0.94f));
        rings.Add((new Vector3(0f, 0f, -length * 0.5f), (r0 + r1) * 0.48f, (r0 + r1) * 0.45f));
        rings.Add((new Vector3(0f, 0f, -length), r1, r1 * 0.94f));
        foreach (float a in new[] { 0.5f, 1.0f, 1.45f })
            rings.Add((new Vector3(0f, 0f, -length - r1 * Mathf.Sin(a)), r1 * Mathf.Cos(a), r1 * Mathf.Cos(a) * 0.94f));
        joint.AddChild(Part(Loft(rings, 14, 2f), Skin));
        return joint;
    }

    private static void AddNail(Node3D tip, float length, float r)
    {
        var rings = new List<(Vector3, float, float)>
        {
            (new Vector3(0f, -r * 0.62f, -length * 0.35f), r * 0.20f, r * 0.20f), (new Vector3(0f, -r * 0.68f, -length * 0.55f), r * 0.68f, r * 0.40f),
            (new Vector3(0f, -r * 0.68f, -length * 0.90f), r * 0.62f, r * 0.40f), (new Vector3(0f, -r * 0.55f, -length * 1.10f), r * 0.20f, r * 0.20f),
        };
        tip.AddChild(Part(Loft(rings, 10, 2f), Nail, outline: 0f));
    }

    // ---- meshes and materials, shared with the other close-ups ----

    private static readonly Dictionary<(Color, float), Material> Materials = [];

    /// <summary>A flat toon colour with an ink outline <paramref name="outline"/> thick (0 none).</summary>
    public static Material Toon(Color color, float outline = 0.0013f)
    {
        if (Materials.TryGetValue((color, outline), out var material)) return material;
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/film_hand.gdshader") };
        m.SetShaderParameter("color", color);
        if (outline > 0f)
            m.NextPass = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Ink,
                CullMode = BaseMaterial3D.CullModeEnum.Front, Grow = true, GrowAmount = outline,
            };
        return Materials[(color, outline)] = m;
    }

    public static MeshInstance3D Part(Mesh mesh, Color color, float outline = 0.0013f) =>
        new() { Mesh = mesh, MaterialOverride = Toon(color, outline), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };

    /// <summary>A smooth closed tube through superellipse cross-sections in XY, its ends capped flat.</summary>
    public static ArrayMesh Loft(IReadOnlyList<(Vector3 C, float Rx, float Ry)> rings, int sides, float n)
    {
        var verts = new List<Vector3>();
        var indices = new List<int>();
        var normals = new List<Vector3>();

        void Ring((Vector3 C, float Rx, float Ry) r)
        {
            for (int k = 0; k < sides; k++)
            {
                float a = Mathf.Tau * k / sides, c = Mathf.Cos(a), s = Mathf.Sin(a);
                verts.Add(r.C + new Vector3(r.Rx * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / n), r.Ry * Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2f / n), 0f));
                normals.Add(Vector3.Zero);
            }
        }

        // wound clockwise seen from where 'out' points (Godot's front face)
        void Tri(int a, int b, int c, Vector3 outward)
        {
            var face = (verts[c] - verts[a]).Cross(verts[b] - verts[a]);
            if (face.Dot(outward) < 0f) { (b, c) = (c, b); face = -face; }
            indices.Add(a); indices.Add(b); indices.Add(c);
            normals[a] += face; normals[b] += face; normals[c] += face;
        }

        foreach (var r in rings) Ring(r);
        for (int j = 0; j + 1 < rings.Count; j++)
            for (int k = 0; k < sides; k++)
            {
                int a = j * sides + k, b = j * sides + (k + 1) % sides, c = a + sides, d = b + sides;
                var outward = verts[a] + verts[b] + verts[c] + verts[d] - (rings[j].C + rings[j + 1].C) * 2f;
                Tri(a, b, d, outward);
                Tri(a, d, c, outward);
            }
        foreach (var (end, next) in new[] { (0, 1), (rings.Count - 1, rings.Count - 2) })
        {
            var outward = (rings[end].C - rings[next].C).Normalized();
            int first = verts.Count;
            Ring(rings[end]);
            verts.Add(rings[end].C);
            normals.Add(Vector3.Zero);
            for (int k = 0; k < sides; k++) Tri(first + k, first + (k + 1) % sides, first + sides, outward);
        }

        for (int i = 0; i < normals.Count; i++) normals[i] = normals[i].Normalized();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    /// <summary>A jacket sleeve with a rolled or plain cuff from <paramref name="from"/> (z, the hand's side) back to <paramref name="to"/>.</summary>
    public static Node3D Sleeve(Color color, float from, float to, float rx, float ry, bool rolled)
    {
        var sleeve = new Node3D();
        void Tube(float z0, float z1, float a, float b, float grow)
        {
            float e = Mathf.Min(0.008f, (z1 - z0) * 0.3f);
            sleeve.AddChild(Part(Loft(
            [
                (new Vector3(0f, 0f, z0), a - 0.006f, b - 0.006f), (new Vector3(0f, 0f, z0 + e), a, b),
                (new Vector3(0f, 0f, z1 - e), a * grow, b * grow), (new Vector3(0f, 0f, z1), a * grow - 0.006f, b * grow - 0.006f),
            ], 24, 2.3f), color, 0.0018f));
        }
        if (rolled)
        {
            Tube(from, from + 0.030f, rx + 0.006f, ry + 0.006f, 1.04f);
            Tube(from + 0.026f, from + 0.055f, rx + 0.010f, ry + 0.010f, 0.99f);
            Tube(from + 0.050f, to, rx + 0.003f, ry + 0.003f, 1.12f);
        }
        else
        {
            Tube(from, from + 0.028f, rx + 0.006f, ry + 0.006f, 1.0f);
            Tube(from + 0.022f, to, rx + 0.001f, ry + 0.001f, 1.3f);
        }
        return sleeve;
    }
}
