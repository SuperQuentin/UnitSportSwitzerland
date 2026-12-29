using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Core;

namespace UnitSport.World.Ropeways;

/// <summary>
/// The mesh and the collision of a list of <see cref="LiftPart"/> (#3383). Each vertex carries its surface
/// (<see cref="LiftSurface"/>, CUSTOM0.x) and UVs in metres on its face, for the Realistic styles; its colour's alpha is
/// the props' "lamp" mark alone.
/// </summary>
public static class LiftMesh
{
    private sealed class Out
    {
        public readonly List<Vector3> V = new(), Normals = new();
        public readonly List<Color> C = new();
        public readonly List<Vector2> Uv = new();
        public readonly List<float> Custom = new();

        /// <summary>A flat polygon, its corners in order round <paramref name="n"/> either way: it is wound for Godot's front here.</summary>
        public void Face(ReadOnlySpan<Vector3> p, Vector3 n, in LiftPart part, Transform3D at, ReadOnlySpan<Vector3> normals = default, ReadOnlySpan<Vector2> uv = default)
        {
            var u = (Math.Abs(n.Y) > 0.7f ? Vector3.Right : Vector3.Up.Cross(n)).Normalized();
            if (Directed(part.Surface))
            {
                // U along the grain; on the ends across it, along the longer side
                var way = Grain(part);
                if (Math.Abs(way.Dot(n)) > 0.7f) way = Second(part, way);
                u = (way - n * way.Dot(n)).Normalized();
            }
            var v = n.Cross(u);
            // from the face's own corner
            float u0 = float.MaxValue, v0 = float.MaxValue;
            foreach (var q in p) (u0, v0) = (Math.Min(u0, q.Dot(u)), Math.Min(v0, q.Dot(v)));
            var turn = (p[1] - p[0]).Cross(p[2] - p[0]).Dot(n) > 0;   // anticlockwise seen from outside: Godot's back
            for (int i = 1; i + 1 < p.Length; i++)
                foreach (int k in turn ? new[] { 0, i + 1, i } : [0, i, i + 1])
                {
                    V.Add(at * p[k]);
                    Normals.Add((at.Basis * (normals.Length > 0 ? normals[k] : n)).Normalized());
                    C.Add(part.Colour with { A = part.Surface == LiftSurface.Lamp ? 1 : 0 });
                    Uv.Add(uv.Length > 0 ? uv[k] : new Vector2(p[k].Dot(u) - u0, p[k].Dot(v) - v0));
                    Custom.Add((float)part.Surface);
                }
        }
    }

    /// <summary>Whether a surface has a way it runs: its U goes along it.</summary>
    private static bool Directed(LiftSurface s) => s is LiftSurface.Timber or LiftSurface.Cladding or LiftSurface.Belt or LiftSurface.Grating or LiftSurface.WornSteel;

    private static Vector3 Axis(int i) => i switch { 0 => Vector3.Right, 1 => Vector3.Up, _ => Vector3.Back };

    private static Vector3 Grain(in LiftPart part) => Axis(part.Along ?? (int)part.Size.MaxAxisIndex());

    /// <summary>The longer of the two axes that are not this one.</summary>
    private static Vector3 Second(in LiftPart part, Vector3 not)
    {
        int best = -1;
        for (int i = 0; i < 3; i++)
            if (Axis(i).Dot(not) < 0.5f && (best < 0 || part.Size[i] > part.Size[best])) best = i;
        return Axis(best);
    }

    /// <summary>The parts one can see (a part of <see cref="LiftSurface.None"/> is there for bodies alone); null when there are none. Any thread.</summary>
    public static ArrayMesh? Build(IEnumerable<LiftPart> parts)
    {
        var o = Fill(parts);
        if (o.V.Count == 0) return null;
        ShowcaseTrace.Mark();
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = o.V.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = o.Normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = o.C.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = o.Uv.ToArray();
        arrays[(int)Mesh.ArrayType.Custom0] = o.Custom.ToArray();
        using var gate = RenderGate.Hold();   // the mesh store's calls alone (#2274)
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays,
            flags: (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        return mesh;
    }

    /// <summary>How many triangles these parts are drawn with.</summary>
    public static int Triangles(IEnumerable<LiftPart> parts) => Fill(parts).V.Count / 3;

    private static Out Fill(IEnumerable<LiftPart> parts)
    {
        var o = new Out();
        foreach (var part in parts)
        {
            if (part.Surface == LiftSurface.None) continue;
            switch (part.Shape)
            {
                case LiftShape.Tube: Tube(o, part); break;
                case LiftShape.Hood: Hood(o, part); break;
                default:
                    foreach (var (corners, normal) in Faces(part)) o.Face(corners, normal, part, part.At);
                    break;
            }
        }
        return o;
    }

    /// <summary>One solid part's shape on <paramref name="body"/>, without a node of its own; nothing for a part bodies go through.</summary>
    public static void Solid(in LiftPart part, CollisionObject3D body)
    {
        if (!part.Solid) return;
        uint owner = body.CreateShapeOwner(body);
        body.ShapeOwnerAddShape(owner, Shape(part));
        body.ShapeOwnerSetTransform(owner, part.At);
    }

    /// <summary>
    /// Makes one shape of each kind and has <see cref="Solid"/> compiled, on a worker: the game's first of each took 4 to 5 ms of a frame (#3383).
    /// </summary>
    public static void Warm()
    {
        foreach (var kind in new[] { LiftShape.Tube, LiftShape.Ramp, LiftShape.Frustum, LiftShape.Box })
            Shape(new LiftPart(kind, Transform3D.Identity, Vector3.One, LiftSurface.Concrete, Colors.White, true)).Dispose();
        foreach (var (type, name) in new[] { (typeof(LiftMesh), nameof(Solid)), (typeof(CollisionObject3D), nameof(CollisionObject3D.CreateShapeOwner)), (typeof(CollisionObject3D), nameof(CollisionObject3D.ShapeOwnerAddShape)), (typeof(CollisionObject3D), nameof(CollisionObject3D.ShapeOwnerSetTransform)) })
            if (type.GetMethod(name) is { } method) System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(method.MethodHandle);
    }

    private static Shape3D Shape(in LiftPart part)
    {
        var s = part.Size;
        return part.Shape switch
        {
            LiftShape.Tube => new CylinderShape3D { Radius = Math.Max(s.X, s.Z), Height = s.Y },
            LiftShape.Ramp => new ConvexPolygonShape3D { Points = RampCorners(s) },
            LiftShape.Frustum or LiftShape.Hood => new ConvexPolygonShape3D { Points = FrustumCorners(part) },
            _ => new BoxShape3D { Size = s },
        };
    }

    // top edge at -z, then the foot under it, then the end at +z
    private static Vector3[] RampCorners(Vector3 s)
    {
        float x = s.X / 2, y = s.Y / 2, z = s.Z / 2;
        return [new(-x, y, -z), new(x, y, -z), new(-x, -y, -z), new(x, -y, -z), new(-x, -y, z), new(x, -y, z)];
    }

    private static Vector3[] FrustumCorners(in LiftPart part)
    {
        float x = part.Size.X / 2, y = part.Size.Y / 2, z = part.Size.Z / 2, u = x - part.Inset.X, w = z - part.Inset.Y;
        return [new(-x, -y, -z), new(x, -y, -z), new(x, -y, z), new(-x, -y, z), new(-u, y, -w), new(u, y, -w), new(u, y, w), new(-u, y, w)];
    }

    private static IEnumerable<(Vector3[] Corners, Vector3 Normal)> Faces(LiftPart part)
    {
        var s = part.Size;
        float x = s.X / 2, y = s.Y / 2, z = s.Z / 2;
        switch (part.Shape)
        {
            case LiftShape.Ramp:
                yield return ([new(-x, y, -z), new(x, y, -z), new(x, -y, z), new(-x, -y, z)], new Vector3(0, s.Z, s.Y).Normalized());
                yield return ([new(-x, y, -z), new(x, y, -z), new(x, -y, -z), new(-x, -y, -z)], Vector3.Forward);
                yield return ([new(-x, y, -z), new(-x, -y, -z), new(-x, -y, z)], Vector3.Left);
                yield return ([new(x, y, -z), new(x, -y, -z), new(x, -y, z)], Vector3.Right);
                break;
            case LiftShape.Frustum:
            {
                var c = FrustumCorners(part);   // foot 0-3, top 4-7, round from (-x, -z)
                yield return ([c[4], c[5], c[6], c[7]], Vector3.Up);
                yield return ([c[0], c[1], c[2], c[3]], Vector3.Down);
                for (int i = 0; i < 4; i++)
                {
                    int k = (i + 1) % 4;
                    var n = (c[k] - c[i]).Cross(c[4 + i] - c[i]).Normalized();
                    var outward = (c[i] + c[k]) with { Y = 0 };
                    yield return ([c[i], c[k], c[4 + k], c[4 + i]], n.Dot(outward) < 0 ? -n : n);
                }
                break;
            }
            default:
                yield return ([new(-x, y, -z), new(x, y, -z), new(x, y, z), new(-x, y, z)], Vector3.Up);
                yield return ([new(-x, -y, -z), new(x, -y, -z), new(x, -y, z), new(-x, -y, z)], Vector3.Down);
                yield return ([new(x, -y, -z), new(x, y, -z), new(x, y, z), new(x, -y, z)], Vector3.Right);
                yield return ([new(-x, -y, -z), new(-x, y, -z), new(-x, y, z), new(-x, -y, z)], Vector3.Left);
                yield return ([new(-x, -y, z), new(x, -y, z), new(x, y, z), new(-x, y, z)], Vector3.Back);
                yield return ([new(-x, -y, -z), new(x, -y, -z), new(x, y, -z), new(-x, y, -z)], Vector3.Forward);
                break;
        }
    }

    /// <summary>Between two panels of a moulded cover, m, and how deep the joint lies.</summary>
    private const float Joint = 0.016f, Deep = 0.015f;

    private static void Hood(Out o, in LiftPart part)
    {
        var edge = part.Edge();
        float w = part.Size.X / 2, l = part.Size.Z / 2, foot = -part.Size.Y / 2;
        int panels = Math.Max(1, part.Panels), last = edge.Length - 1;
        // the way out at each step of the edge, as (out, up): upright at the foot, even along the slope
        (float Out, float Up)[] Ways(Func<(float X, float Z, float Y), float> inset)
        {
            var ways = new (float, float)[edge.Length];
            for (int i = 0; i <= last; i++)
            {
                Vector2 Step(int k) => new Vector2(edge[k + 1].Y - edge[k].Y, inset(edge[k + 1]) - inset(edge[k])).Normalized();
                var n = i == 0 ? Vector2.Right : i >= last - 1 ? Step(last - 1) : (Step(i - 1) + Step(i)).Normalized();
                ways[i] = (n.X, n.Y);
            }
            return ways;
        }
        var side = Ways(e => e.X);
        var end = Ways(e => e.Z);
        var arc = new float[edge.Length];
        for (int i = 1; i <= last; i++) arc[i] = arc[i - 1] + new Vector2(edge[i].X - edge[i - 1].X, edge[i].Y - edge[i - 1].Y).Length();
        var dark = part with { Surface = LiftSurface.Rubber, Colour = LiftParts.Dark };
        for (int p = 0; p < panels; p++)
        {
            float z0 = -l + 2 * l * p / panels + Joint / 2, z1 = -l + 2 * l * (p + 1) / panels - Joint / 2;
            float From(int k) => p == 0 ? -l + edge[k].Z : z0;
            float To(int k) => p == panels - 1 ? l - edge[k].Z : z1;
            foreach (float s in new[] { -1f, 1f })
                for (int k = 0; k < last; k++)
                {
                    Vector3 a = new(s * side[k].Out, side[k].Up, 0), b = new(s * side[k + 1].Out, side[k + 1].Up, 0);
                    float xa = s * (w - edge[k].X), xb = s * (w - edge[k + 1].X), ya = foot + edge[k].Y, yb = foot + edge[k + 1].Y;
                    o.Face([new(xa, ya, From(k)), new(xa, ya, To(k)), new(xb, yb, To(k + 1)), new(xb, yb, From(k + 1))], (a + b).Normalized(), part, part.At, [a, a, b, b],
                        [new(From(k) - From(0), arc[k]), new(To(k) - From(0), arc[k]), new(To(k + 1) - From(0), arc[k + 1]), new(From(k + 1) - From(0), arc[k + 1])]);
                    if (p == panels - 1) continue;
                    Vector3 ia = new Vector3(xa, ya, 0) - a * Deep, ib = new Vector3(xb, yb, 0) - b * Deep;
                    float j0 = z1 - 0.01f, j1 = z1 + Joint + 0.01f;
                    o.Face([ia with { Z = j0 }, ia with { Z = j1 }, ib with { Z = j1 }, ib with { Z = j0 }], (a + b).Normalized(), dark, part.At);
                }
            float x = w - edge[last].X, top = -foot;
            o.Face([new(-x, top, From(last)), new(x, top, From(last)), new(x, top, To(last)), new(-x, top, To(last))], Vector3.Up, part, part.At);
            if (p < panels - 1)
                o.Face([new(-x, top - Deep, z1 - 0.01f), new(x, top - Deep, z1 - 0.01f), new(x, top - Deep, z1 + Joint + 0.01f), new(-x, top - Deep, z1 + Joint + 0.01f)], Vector3.Up, dark, part.At);
        }
        foreach (float s in new[] { -1f, 1f })
            for (int k = 0; k < last; k++)
            {
                Vector3 a = new(0, end[k].Up, s * end[k].Out), b = new(0, end[k + 1].Up, s * end[k + 1].Out);
                float xa = w - edge[k].X, xb = w - edge[k + 1].X, za = s * (l - edge[k].Z), zb = s * (l - edge[k + 1].Z), ya = foot + edge[k].Y, yb = foot + edge[k + 1].Y;
                o.Face([new(-xa, ya, za), new(xa, ya, za), new(xb, yb, zb), new(-xb, yb, zb)], (a + b).Normalized(), part, part.At, [a, a, b, b],
                    [new(edge[k].X, arc[k]), new(2 * w - edge[k].X, arc[k]), new(2 * w - edge[k + 1].X, arc[k + 1]), new(edge[k + 1].X, arc[k + 1])]);
            }
    }

    private static void Tube(Out o, in LiftPart part)
    {
        float r0 = part.Size.X, r1 = part.Size.Z, h = part.Size.Y / 2;
        int sides = Math.Max(r0, r1) switch { < 0.05f => 5, < 0.2f => 8, < 1 => 14, _ => 28 };
        var foot = new Vector3[sides];
        var head = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float a = Mathf.Tau * i / sides;
            var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
            foot[i] = d * r0 - new Vector3(0, h, 0);
            head[i] = d * r1 + new Vector3(0, h, 0);
        }
        bool along = Directed(part.Surface);   // its U then runs the tube's length
        float round = Mathf.Tau * Math.Max(r0, r1) / sides;
        for (int i = 0; i < sides; i++)
        {
            int k = (i + 1) % sides;
            Vector2 At(int n, float y) => along ? new(y, round * n) : new(round * n, y);
            Vector3 na = new Vector3(foot[i].X, 0, foot[i].Z).Normalized(), nb = new Vector3(foot[k].X, 0, foot[k].Z).Normalized();
            o.Face([foot[i], foot[k], head[k], head[i]], (na + nb).Normalized(), part, part.At, [na, nb, nb, na], [At(i, 0), At(i + 1, 0), At(i + 1, 2 * h), At(i, 2 * h)]);
        }
        if (Math.Max(r0, r1) < 0.04f) return;
        o.Face(head, Vector3.Up, part, part.At);
        o.Face(foot, Vector3.Down, part, part.At);
    }
}
