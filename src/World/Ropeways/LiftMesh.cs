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
        public void Face(ReadOnlySpan<Vector3> p, Vector3 n, in LiftPart part, Transform3D at, ReadOnlySpan<Vector3> normals = default)
        {
            var u = (Math.Abs(n.Y) > 0.7f ? Vector3.Right : Vector3.Up.Cross(n)).Normalized();
            var v = n.Cross(u);
            var turn = (p[1] - p[0]).Cross(p[2] - p[0]).Dot(n) > 0;   // anticlockwise seen from outside: Godot's back
            for (int i = 1; i + 1 < p.Length; i++)
                foreach (int k in turn ? new[] { 0, i + 1, i } : [0, i, i + 1])
                {
                    V.Add(at * p[k]);
                    Normals.Add((at.Basis * (normals.Length > 0 ? normals[k] : n)).Normalized());
                    C.Add(part.Colour with { A = part.Surface == LiftSurface.Lamp ? 1 : 0 });
                    Uv.Add(new Vector2(p[k].Dot(u), p[k].Dot(v)));
                    Custom.Add((float)part.Surface);
                }
        }
    }

    /// <summary>The parts one can see (a part of <see cref="LiftSurface.None"/> is there for bodies alone); null when there are none.</summary>
    public static ArrayMesh? Build(IEnumerable<LiftPart> parts)
    {
        var o = new Out();
        foreach (var part in parts)
        {
            if (part.Surface == LiftSurface.None) continue;
            switch (part.Shape)
            {
                case LiftShape.Tube: Tube(o, part); break;
                default:
                    foreach (var (corners, normal) in Faces(part)) o.Face(corners, normal, part, part.At);
                    break;
            }
        }
        if (o.V.Count == 0) return null;
        ShowcaseTrace.Mark();
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = o.V.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = o.Normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = o.C.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = o.Uv.ToArray();
        arrays[(int)Mesh.ArrayType.Custom0] = o.Custom.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays,
            flags: (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        return mesh;
    }

    /// <summary>The bodies' shapes: one per solid part, on <paramref name="body"/>.</summary>
    public static void Solids(IEnumerable<LiftPart> parts, CollisionObject3D body)
    {
        foreach (var part in parts)
        {
            if (!part.Solid) continue;
            var s = part.Size;
            Shape3D shape = part.Shape switch
            {
                LiftShape.Tube => new CylinderShape3D { Radius = Math.Max(s.X, s.Z), Height = s.Y },
                LiftShape.Ramp => new ConvexPolygonShape3D { Points = RampCorners(s) },
                LiftShape.Frustum => new ConvexPolygonShape3D { Points = FrustumCorners(part) },
                _ => new BoxShape3D { Size = s },
            };
            body.AddChild(new CollisionShape3D { Shape = shape, Transform = part.At });
        }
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
        for (int i = 0; i < sides; i++)
        {
            int k = (i + 1) % sides;
            Vector3 na = new Vector3(foot[i].X, 0, foot[i].Z).Normalized(), nb = new Vector3(foot[k].X, 0, foot[k].Z).Normalized();
            o.Face([foot[i], foot[k], head[k], head[i]], (na + nb).Normalized(), part, part.At, [na, nb, nb, na]);
        }
        if (Math.Max(r0, r1) < 0.04f) return;
        o.Face(head, Vector3.Up, part, part.At);
        o.Face(foot, Vector3.Down, part, part.At);
    }
}
