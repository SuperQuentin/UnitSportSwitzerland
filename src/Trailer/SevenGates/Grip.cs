using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Trailer;

/// <summary>What the close-ups need to make a <see cref="FilmHand"/> hold a thing: the fingers meet on it, then the hand is placed by them.</summary>
internal static class Grip
{
    /// <summary>
    /// Curls the index and closes the thumb until their tips are <paramref name="apart"/> from each other (the thing plus
    /// two finger radii); the other fingers follow with <paramref name="others"/> more curl. Returns thumb and index tips.
    /// </summary>
    public static (Vector3 Thumb, Vector3 Index) Pinch(FilmHand hand, float apart, float others = 0.15f)
    {
        float best = float.MaxValue, curl = 0.4f, thumb = 0.5f;
        for (float c = 0.1f; c <= 0.9f; c += 0.025f)
            for (float k = 0f; k <= 1f; k += 0.05f)
            {
                hand.Pose(c, c + others, c + others * 1.6f, c + others * 2f, k);
                float cost = Mathf.Abs(hand.Tip(4).DistanceTo(hand.Tip(0)) - apart) + 0.006f * Mathf.Abs(c - 0.45f);
                if (cost < best) (best, curl, thumb) = (cost, c, k);
            }
        hand.Pose(curl, curl + others, curl + others * 1.6f, curl + others * 2f, thumb);
        return (hand.Tip(4), hand.Tip(0));
    }

    /// <summary>
    /// Puts <paramref name="hand"/> so that its point <paramref name="local"/> is at <paramref name="at"/>, the direction
    /// <paramref name="localA"/> exactly along <paramref name="a"/> and <paramref name="localB"/> as near <paramref name="b"/> as it goes.
    /// </summary>
    public static void Place(Node3D hand, Vector3 local, Vector3 localA, Vector3 localB, Vector3 at, Vector3 a, Vector3 b, float scale = 1f)
    {
        var turn = Frame(a, b) * Frame(localA, localB).Transposed();
        hand.Transform = new Transform3D(turn.Scaled(Vector3.One * scale), at - turn * local * scale);
    }

    private static Basis Frame(Vector3 a, Vector3 b)
    {
        var x = a.Normalized();
        var y = (b - x * b.Dot(x)).Normalized();
        return new Basis(x, y, x.Cross(y));
    }

    /// <summary>The outline (XY, any winding) as a solid from <paramref name="z0"/> to <paramref name="z1"/>.</summary>
    public static ArrayMesh Slab(Vector2[] outline, float z0, float z1)
    {
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 outward)
        {
            // Godot's front face is clockwise seen from outside
            if ((b - a).Cross(c - a).Dot(outward) > 0f) (b, c) = (c, b);
            verts.Add(a); verts.Add(b); verts.Add(c);
            normals.Add(outward); normals.Add(outward); normals.Add(outward);
        }
        var tris = Geometry2D.TriangulatePolygon(outline);
        for (int i = 0; i + 2 < tris.Length; i += 3)
            foreach (var (z, n) in new[] { (z1, Vector3.Back), (z0, Vector3.Forward) })
                Tri(At(tris[i], z), At(tris[i + 1], z), At(tris[i + 2], z), n);
        float area = 0f;
        for (int i = 0; i < outline.Length; i++) area += outline[i].Cross(outline[(i + 1) % outline.Length]);
        for (int i = 0; i < outline.Length; i++)
        {
            int j = (i + 1) % outline.Length;
            var edge = outline[j] - outline[i];
            var n = (new Vector2(edge.Y, -edge.X) * Mathf.Sign(area)).Normalized();
            var outward = new Vector3(n.X, n.Y, 0f);
            Tri(At(i, z0), At(j, z0), At(j, z1), outward);
            Tri(At(i, z0), At(j, z1), At(i, z1), outward);
        }
        Vector3 At(int i, float z) => new(outline[i].X, outline[i].Y, z);
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        Core.ShowcaseTrace.Mark();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public static Vector2[] Box(float x0, float y0, float x1, float y1) => [new(x0, y0), new(x1, y0), new(x1, y1), new(x0, y1)];

    /// <summary>A pencil, its lead at the origin and the rest along +Y, 13 cm long.</summary>
    public static Node3D Pencil(Color color)
    {
        var pencil = new Node3D();
        var shaft = new Node3D { Basis = new Basis(Vector3.Right, Mathf.Pi / 2f) };
        pencil.AddChild(shaft);
        void Tube(float z0, float z1, float r0, float r1, Color c) => shaft.AddChild(FilmHand.Part(
            FilmHand.Loft([(new Vector3(0f, 0f, -z1), r1, r1), (new Vector3(0f, 0f, -z0), r0, r0)], 8, 2f), c, 0.0009f));
        Tube(0f, 0.005f, 0.0003f, 0.0016f, FilmHand.Ink);
        Tube(0.005f, 0.016f, 0.0016f, 0.0042f, new Color("e8c293"));
        Tube(0.016f, 0.118f, 0.0042f, 0.0042f, color);
        Tube(0.118f, 0.124f, 0.0046f, 0.0046f, new Color("c9c6cf"));
        Tube(0.124f, 0.134f, 0.0044f, 0.0044f, new Color("ec8e9c"));
        return pencil;
    }

    /// <summary>
    /// A hand (<paramref name="side"/> as <see cref="FilmHand"/>'s thumb) holding a pencil in three fingers. The result's
    /// origin is the lead; the pencil leans toward <paramref name="up"/>, the wrist lies toward <paramref name="wrist"/>.
    /// </summary>
    public static (Node3D Rig, FilmHand Hand) Writing(int side, float scale, Color color, Vector3 up, Vector3 wrist, float held = 0.032f)
    {
        var rig = new Node3D();
        var hand = new FilmHand(side, 1.1f, armTo: 0.05f);
        rig.AddChild(hand);
        var (thumb, index) = Pinch(hand, 0.025f, others: 0.22f);
        var between = (thumb + index) / 2f;
        // out of the fingertips, back over the web beside the thumb
        var axis = (new Vector3(side * 0.036f, 0.006f, -0.020f) - between).Normalized();
        var along = up.Normalized();
        // the arm goes exactly toward the wrist; the fingers' line follows the pencil as near as a wrist allows
        Place(hand, between, Vector3.Back, axis, along * held, wrist, along, scale);
        var pencil = Pencil(color);
        pencil.Basis = new Basis(new Quaternion(Vector3.Up, along));
        rig.AddChild(pencil);
        return (rig, hand);
    }
}
