using Godot;
using UnitSport.Core;

namespace UnitSport.Terrain.Rail;

/// <summary>
/// One solid of a rail model (#2087): a box, or an n-sided prism (a lamp, a clock face, a post), in the model's frame,
/// turned by <see cref="Turn"/> about its centre. A prism's axis is the turn's z, its diameter <see cref="Size"/>.x,
/// its depth <see cref="Size"/>.z. Built once into a mesh, never per frame.
/// </summary>
public readonly record struct RailPart(Vector3 Centre, Vector3 Size, Color Colour, Basis Turn, int Sides = 0)
{
    public RailPart(Vector3 centre, Vector3 size, Color colour) : this(centre, size, colour, Basis.Identity) { }
}

/// <summary>
/// The rail models' shared parts list and mesh emitter (#2087): boxes, beams between two points, prisms; emitted into an
/// <see cref="ArrayMesh"/> with flat normals and vertex colours, under <see cref="StopFurniture.BodyMaterial"/>, or
/// straight into a road tile's mesh lists (<see cref="AppendTo"/>). Notes: <c>docs/notes/terrain/rail-furniture.md</c>.
/// </summary>
public sealed class RailParts
{
    public readonly List<RailPart> Items = new();

    public int Count => Items.Count;

    public void Add(RailPart part) => Items.Add(part);

    public void AddRange(RailParts other) => Items.AddRange(other.Items);

    /// <summary>An axis-aligned box.</summary>
    public void Box(Vector3 centre, Vector3 size, Color colour) => Items.Add(new(centre, size, colour));

    /// <summary>A box turned by <paramref name="yaw"/> radians about y.</summary>
    public void Box(Vector3 centre, Vector3 size, Color colour, float yaw) =>
        Items.Add(new(centre, size, colour, new Basis(Vector3.Up, yaw)));

    /// <summary>
    /// A beam from <paramref name="a"/> to <paramref name="b"/> (its centre line), <paramref name="width"/> across and
    /// <paramref name="height"/> high, its sides upright (a rail, a rod, a bar of a mast).
    /// </summary>
    public void Beam(Vector3 a, Vector3 b, float width, float height, Color colour)
    {
        var d = b - a;
        float length = d.Length();
        if (length < 1e-4f) return;
        var z = d / length;
        var up = Mathf.Abs(z.Y) > 0.98f ? Vector3.Back : Vector3.Up;
        var x = up.Cross(z).Normalized();
        var y = z.Cross(x);
        Items.Add(new((a + b) * 0.5f, new Vector3(width, height, length), colour, new Basis(x, y, z)));
    }

    /// <summary>
    /// A rail along a polyline: one beam per piece, its head at <paramref name="top"/> over each point's height, the
    /// beams overlapping by a centimetre so a curve shows no gaps.
    /// </summary>
    public void Rail(IReadOnlyList<Vector3> line, Color colour, float width = RailGeometry.HeadWidth, float height = RailGeometry.RailHeight)
    {
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var a = line[i];
            var b = line[i + 1];
            var d = (b - a).Normalized() * 0.005f;
            Beam(a - d + Vector3.Up * (-height * 0.5f), b + d + Vector3.Up * (-height * 0.5f), width, height, colour);
        }
    }

    /// <summary>An n-sided prism along <paramref name="axis"/> (a lamp lens, a clock face, a round post).</summary>
    public void Prism(Vector3 centre, Vector3 axis, float diameter, float depth, Color colour, int sides = 12)
    {
        var z = axis.Normalized();
        var up = Mathf.Abs(z.Y) > 0.98f ? Vector3.Back : Vector3.Up;
        var x = up.Cross(z).Normalized();
        var y = z.Cross(x);
        Items.Add(new(centre, new Vector3(diameter, diameter, depth), colour, new Basis(x, y, z), sides));
    }

    /// <summary>An upright round post from <paramref name="foot"/> up <paramref name="height"/>.</summary>
    public void Post(Vector3 foot, float height, float diameter, Color colour, int sides = 8) =>
        Prism(foot + Vector3.Up * (height * 0.5f), Vector3.Up, diameter, height, colour, sides);

    /// <summary>The whole list moved by <paramref name="t"/> (a sub-model placed in a bigger one).</summary>
    public RailParts Moved(Transform3D t)
    {
        var r = new RailParts();
        foreach (var p in Items) r.Items.Add(p with { Centre = t * p.Centre, Turn = t.Basis * p.Turn });
        return r;
    }

    // ---- emitting -------------------------------------------------------------------------------

    /// <summary>The parts as a mesh with one surface, flat normals, colours linear. Build it once, never per frame.</summary>
    public ArrayMesh Build()
    {
        ShowcaseTrace.Mark();
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var c = new List<Color>();
        var idx = new List<int>();
        Emit(Transform3D.Identity, (p, nn, col) => { v.Add(p); n.Add(nn); c.Add(col); }, idx, () => v.Count);
        var mesh = new ArrayMesh();
        if (v.Count == 0) return mesh;
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = v.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = n.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = c.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetName(0, "body");
        return mesh;
    }

    /// <summary>
    /// Appends the parts, placed by <paramref name="place"/>, to a road tile's mesh lists (its UVs zero, no normals: the
    /// road shader shades by its own). The tile's mesh is built once per tile.
    /// </summary>
    public void AppendTo(Transform3D place, List<Vector3> vertices, List<Color> colors, List<Vector2> uvs, List<Vector2> uv2s, List<int> indices)
    {
        Emit(place, (p, _, col) => { vertices.Add(p); colors.Add(col); uvs.Add(Vector2.Zero); uv2s.Add(Vector2.Zero); }, indices, () => vertices.Count);
    }

    /// <summary>The parts as a node under the shared solid material.</summary>
    public MeshInstance3D Node(string name) =>
        new() { Name = name, Mesh = Build(), MaterialOverride = StopFurniture.BodyMaterial };

    /// <summary>A box over every part (the viewer's framing, collision).</summary>
    public Aabb Bounds()
    {
        if (Items.Count == 0) return new Aabb();
        Aabb? box = null;
        foreach (var p in Items)
        {
            var h = p.Size * 0.5f;
            var e = new Vector3(
                Mathf.Abs(p.Turn.Column0.X) * h.X + Mathf.Abs(p.Turn.Column1.X) * h.Y + Mathf.Abs(p.Turn.Column2.X) * h.Z,
                Mathf.Abs(p.Turn.Column0.Y) * h.X + Mathf.Abs(p.Turn.Column1.Y) * h.Y + Mathf.Abs(p.Turn.Column2.Y) * h.Z,
                Mathf.Abs(p.Turn.Column0.Z) * h.X + Mathf.Abs(p.Turn.Column1.Z) * h.Y + Mathf.Abs(p.Turn.Column2.Z) * h.Z);
            var b = new Aabb(p.Centre - e, e * 2f);
            box = box is { } bb ? bb.Merge(b) : b;
        }
        return box!.Value;
    }

    private delegate void Vert(Vector3 p, Vector3 normal, Color colour);

    private void Emit(Transform3D place, Vert add, List<int> indices, Func<int> count)
    {
        foreach (var part in Items)
        {
            var colour = part.Colour.SrgbToLinear();
            var b = place.Basis * part.Turn;
            var o = place * part.Centre;
            var h = part.Size * 0.5f;
            if (part.Sides >= 3) EmitPrism(o, b, h, part.Sides, colour, add, indices, count);
            else EmitBox(o, b, h, colour, add, indices, count);
        }
    }

    private static readonly (Vector3 N, Vector3 U, Vector3 V)[] Faces =
    [
        (Vector3.Right, Vector3.Back, Vector3.Up), (Vector3.Left, Vector3.Forward, Vector3.Up),
        (Vector3.Up, Vector3.Right, Vector3.Forward), (Vector3.Down, Vector3.Right, Vector3.Back),
        (Vector3.Back, Vector3.Left, Vector3.Up), (Vector3.Forward, Vector3.Right, Vector3.Up),
    ];

    private static void EmitBox(Vector3 o, Basis b, Vector3 h, Color colour, Vert add, List<int> indices, Func<int> count)
    {
        foreach (var (n, u, v) in Faces)
        {
            float hn = Mathf.Abs(n.Dot(h)), hu = Mathf.Abs(u.Dot(h)), hv = Mathf.Abs(v.Dot(h));
            Vector3 P(float s, float t) => o + b * (n * hn + u * (s * hu) + v * (t * hv));
            Quad(P(-1, -1), P(1, -1), P(1, 1), P(-1, 1), (b * n).Normalized(), colour, add, indices, count);
        }
    }

    private static void EmitPrism(Vector3 o, Basis b, Vector3 h, int sides, Color colour, Vert add, List<int> indices, Func<int> count)
    {
        float r = h.X;
        var front = new Vector3[sides];
        var back = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * i / sides;
            var local = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0);
            front[i] = o + b * (local + Vector3.Back * h.Z);
            back[i] = o + b * (local + Vector3.Forward * h.Z);
        }
        var nf = (b * Vector3.Back).Normalized();
        var cf = o + b * (Vector3.Back * h.Z);
        var cb = o + b * (Vector3.Forward * h.Z);
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Tri(cf, front[i], front[j], nf, colour, add, indices, count);
            Tri(cb, back[j], back[i], -nf, colour, add, indices, count);
            var side = ((front[i] + front[j]) * 0.5f - cf).Normalized();
            Quad(front[i], back[i], back[j], front[j], side, colour, add, indices, count);
        }
    }

    /// <summary>A quad, wound so its face looks along <paramref name="outward"/> (Godot's front faces are clockwise).</summary>
    private static void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, Color colour, Vert add, List<int> indices, Func<int> count)
    {
        Tri(a, b, c, outward, colour, add, indices, count);
        Tri(a, c, d, outward, colour, add, indices, count);
    }

    private static void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, Color colour, Vert add, List<int> indices, Func<int> count)
    {
        // clockwise seen from outside: the right-hand normal points in
        if ((b - a).Cross(c - a).Dot(outward) > 0f) (b, c) = (c, b);
        int s = count();
        add(a, outward, colour); add(b, outward, colour); add(c, outward, colour);
        indices.Add(s); indices.Add(s + 1); indices.Add(s + 2);
    }
}

/// <summary>Shared rail dimensions (m) and colours of the rail models (#2087), matching <c>RoadMeshBuilder.AppendRails</c>.</summary>
public static class RailGeometry
{
    /// <summary>The rail head's top over the track's line (ballast), as <c>AppendRails</c> draws it.</summary>
    public const float RailTop = 0.18f;
    /// <summary>A rail drawn as a beam: its head's width and its height (a 54E2 rail is 6.7 cm wide, 16 cm high).</summary>
    public const float HeadWidth = 0.075f, RailHeight = 0.16f;
    /// <summary>The flangeway: the gap a wheel flange runs in beside a check or wing rail.</summary>
    public const float Flangeway = 0.045f;

    public static float Gauge(bool metre) => metre ? 1.0f : 1.435f;

    public static readonly Color Steel = new(0.55f, 0.55f, 0.58f), SteelDark = new(0.32f, 0.31f, 0.30f),
        Rust = new(0.40f, 0.29f, 0.21f), Casting = new(0.36f, 0.34f, 0.33f),
        Sleeper = new(0.58f, 0.57f, 0.54f), Ballast = new(0.47f, 0.45f, 0.42f),
        MachineGrey = new(0.45f, 0.48f, 0.46f), Yellow = new(0.98f, 0.78f, 0.05f), Red = new(0.80f, 0.08f, 0.07f),
        White = new(0.95f, 0.95f, 0.93f), Black = new(0.06f, 0.06f, 0.07f), Mast = new(0.48f, 0.50f, 0.50f),
        Concrete = new(0.66f, 0.65f, 0.62f), ConcreteDark = new(0.50f, 0.49f, 0.47f), SbbBlue = new(0.10f, 0.15f, 0.42f),
        SbbRed = new(0.92f, 0.0f, 0.0f), Asphalt = new(0.30f, 0.30f, 0.31f), Orange = new(0.97f, 0.52f, 0.05f),
        CatenaryBlue = new(0.10f, 0.30f, 0.62f);

    /// <summary>
    /// A ballast bed and concrete sleepers under a line of track, for the model viewer's context only: in a tile the
    /// ballast is the track's ribbon and the sleepers a shader stripe (<c>tools/railways</c>).
    /// </summary>
    public static void Bed(RailParts p, IReadOnlyList<Vector3> centre, float gauge, float spacing = 0.6f, float halfWidth = 1.6f)
    {
        float along = 0f, next = 0.3f;
        for (int i = 0; i + 1 < centre.Count; i++)
        {
            var a = centre[i];
            var b = centre[i + 1];
            float len = a.DistanceTo(b);
            var dir = (b - a) / len;
            float yaw = Mathf.Atan2(dir.X, dir.Z);
            p.Box((a + b) * 0.5f + Vector3.Down * 0.09f, new Vector3(halfWidth * 2f, 0.18f, len + 0.02f), Ballast, yaw);
            while (next <= along + len)
            {
                var s = a + dir * (next - along);
                p.Box(s + Vector3.Up * 0.0f, new Vector3(gauge + 1.1f, 0.06f, 0.26f), Sleeper, yaw);
                next += spacing;
            }
            along += len;
        }
    }

    /// <summary>A straight line from <paramref name="a"/> to <paramref name="b"/> in pieces of at most <paramref name="step"/>.</summary>
    public static List<Vector3> Line(Vector3 a, Vector3 b, float step = 2f)
    {
        int n = Math.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / step));
        var r = new List<Vector3>(n + 1);
        for (int i = 0; i <= n; i++) r.Add(a.Lerp(b, i / (float)n));
        return r;
    }

    /// <summary>The points of <paramref name="line"/> moved <paramref name="offset"/> sideways in plan: towards +x for a line running +z.</summary>
    public static List<Vector3> Offset(IReadOnlyList<Vector3> line, float offset)
    {
        var r = new List<Vector3>(line.Count);
        for (int i = 0; i < line.Count; i++)
        {
            var f = (i == 0 ? line[1] - line[0] : i == line.Count - 1 ? line[i] - line[i - 1] : line[i + 1] - line[i - 1]);
            f.Y = 0;
            f = f.Normalized();
            // the side that is +x for a line running +z
            var right = new Vector3(f.Z, 0, -f.X);
            r.Add(line[i] + right * offset);
        }
        return r;
    }
}
