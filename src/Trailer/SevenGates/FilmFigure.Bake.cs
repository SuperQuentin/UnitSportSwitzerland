using System;
using System.Collections.Generic;
using Godot;
using UnitSport.Avatar;

namespace UnitSport.Trailer;

// The Collector's pose frozen into one plain mesh, for a crowd drawn by instances (Horde.cs).
public sealed partial class FilmFigure
{
    /// <summary><see cref="BakeStill"/> with the run's travel taken out: feet at the origin.</summary>
    internal ArrayMesh BakeStillAtOrigin(float grid)
    {
        var keep = _body.Position;
        _body.Position = Vector3.Zero;
        var mesh = BakeStill(grid);
        _body.Position = keep;
        return mesh;
    }

    /// <summary>
    /// The figure as last shown, skinned here into the piece's frame (heading 0: facing -Z, feet on y 0), its rigid parts
    /// with it; vertices are welded on a <paramref name="grid"/> so that a crowd can afford it. Linear vertex colours.
    /// </summary>
    internal ArrayMesh BakeStill(float grid)
    {
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var colours = new List<Color>();
        var index = new List<int>();
        var welded = new Dictionary<(Vector3I, int), int>();
        var bones = _figure.CopyBones();

        void Add(Vector3[] at, Vector3[] n, Color[] c, int[] tris)
        {
            var map = new int[at.Length];
            for (int i = 0; i < at.Length; i++)
            {
                var cell = new Vector3I(Mathf.RoundToInt(at[i].X / grid), Mathf.RoundToInt(at[i].Y / grid), Mathf.RoundToInt(at[i].Z / grid));
                var key = (cell, (int)c[i].ToRgba32());
                if (!welded.TryGetValue(key, out int v))
                {
                    welded[key] = v = verts.Count;
                    verts.Add(at[i]);
                    normals.Add(n[i]);
                    colours.Add(c[i]);
                }
                map[i] = v;
            }
            int corners = tris.Length > 0 ? tris.Length : at.Length;
            for (int t = 0; t + 2 < corners; t += 3)
            {
                int a = map[tris.Length > 0 ? tris[t] : t], b = map[tris.Length > 0 ? tris[t + 1] : t + 1], d = map[tris.Length > 0 ? tris[t + 2] : t + 2];
                if (a != b && b != d && a != d) index.AddRange([a, b, d]);
            }
        }

        var scale = new Transform3D(Basis.FromScale(Vector3.One * _scale), Vector3.Zero);
        var mesh = _figure.Skin!.Mesh;
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var arrays = mesh.SurfaceGetArrays(surface);
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var c = arrays[(int)Mesh.ArrayType.Color].AsColorArray();
            var b = arrays[(int)Mesh.ArrayType.Bones].AsInt32Array();
            var w = arrays[(int)Mesh.ArrayType.Weights].AsFloat32Array();
            int per = b.Length / Math.Max(1, at.Length);
            var posed = new Vector3[at.Length];
            var turned = new Vector3[at.Length];
            for (int i = 0; i < at.Length; i++)
            {
                Vector3 p = Vector3.Zero, q = Vector3.Zero;
                for (int k = i * per; k < (i + 1) * per; k++)
                    if (w[k] > 0f && b[k] < bones.Length)
                    {
                        p += (bones[b[k]] * at[i]) * w[k];
                        q += (bones[b[k]].Basis * n[i]) * w[k];
                    }
                posed[i] = scale * p;
                turned[i] = q.Normalized();
            }
            Add(posed, turned, c, arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
        }
        for (int i = 0; i < _parts.Length; i++)
        {
            if (_parts[i] == null) continue;
            var arrays = ((ArrayMesh)_parts[i].Mesh).SurfaceGetArrays(0);
            var move = scale * _parts[i].Transform;
            var at = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var n = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            for (int v = 0; v < at.Length; v++)
            {
                at[v] = move * at[v];
                n[v] = (move.Basis * n[v]).Normalized();
            }
            Add(at, n, arrays[(int)Mesh.ArrayType.Color].AsColorArray(), arrays[(int)Mesh.ArrayType.Index].AsInt32Array());
        }

        var result = new Godot.Collections.Array();
        result.Resize((int)Mesh.ArrayType.Max);
        result[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        result[(int)Mesh.ArrayType.Normal] = normals.ToArray();
        result[(int)Mesh.ArrayType.Color] = colours.ToArray();
        result[(int)Mesh.ArrayType.Index] = index.ToArray();
        Core.ShowcaseTrace.Mark();
        var baked = new ArrayMesh();
        baked.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, result);
        return baked;
    }
}
