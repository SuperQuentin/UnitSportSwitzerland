using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// A leaf's lattice in fewer triangles, on the same vertices (#2732): cells of up to a given size where one says what its fine
/// quads say, the fine quads everywhere else. A cell is split while a vertex under it is further than the tolerance from it,
/// is lit another way, or is of another ground; and wherever a quad under it is a hole.
/// <para>No crack: a cell is drawn as a fan through every vertex a smaller neighbour has on its edge, and all of a leaf's outer
/// edge is kept, so two leaves meet whatever each is drawn at.</para>
/// </summary>
public static class LeafSimplify
{
    private const float LitAnotherWay = 0.98f;    // the cosine of 11 degrees between a vertex's normal and the cell's there
    private const float AnotherColour = 0.05f;    // linear, over the palette's own scatter

    /// <summary>What the ground is made of, for the cells that must not blur it; null where only the heights count (a shadow).</summary>
    public sealed record Look(Vector3[] Normals, Color[] Colours, byte[]? Cover);

    /// <summary>The quads of an <paramref name="n"/> x <paramref name="n"/> lattice that a full index buffer draws (two triangles each, the quad's first vertex first).</summary>
    public static bool[] Open(int[] full, int n)
    {
        var open = new bool[n * n];
        for (int t = 0; t < full.Length; t += 6) open[full[t]] = true;
        return open;
    }

    /// <param name="open">By a quad's first vertex, whether it is drawn (<see cref="Open"/>).</param>
    /// <param name="maxCell">The largest cell, lattice steps: a power of two.</param>
    /// <param name="tolerance">Metres of height.</param>
    public static int[] Index(Vector3[] pos, bool[] open, int n, int maxCell, float tolerance, Look? look)
    {
        int cells = n - 1;
        while (cells % maxCell != 0) maxCell /= 2;
        var kept = new List<(int I, int J, int Size)>();
        for (int j = 0; j < cells; j += maxCell)
            for (int i = 0; i < cells; i += maxCell) Split(i, j, maxCell);

        // the vertices some cell has a corner on, and the outer edge
        var corner = new bool[n * n];
        for (int k = 0; k < n; k++) corner[k] = corner[cells * n + k] = corner[k * n] = corner[k * n + cells] = true;
        foreach (var (i, j, s) in kept)
        {
            int a = j * n + i;
            corner[a] = corner[a + s] = corner[a + s * n] = corner[a + s * n + s] = true;
        }

        var index = new List<int>(kept.Count * 8);
        var rim = new List<int>(4 * maxCell);
        foreach (var (i, j, s) in kept)
        {
            int a = j * n + i, b = a + s, c = a + s * n, d = c + s;
            rim.Clear();
            for (int k = 0; k < s; k++) if (corner[a + k]) rim.Add(a + k);
            for (int k = 0; k < s; k++) if (corner[b + k * n]) rim.Add(b + k * n);
            for (int k = 0; k < s; k++) if (corner[d - k]) rim.Add(d - k);
            for (int k = 0; k < s; k++) if (corner[c - k * n]) rim.Add(c - k * n);
            if (rim.Count == 4)
            {
                // split and wound as the leaf's own quads
                index.Add(a); index.Add(d); index.Add(b);
                index.Add(a); index.Add(c); index.Add(d);
                continue;
            }
            int middle = a + s / 2 * n + s / 2;
            for (int k = 0; k < rim.Count; k++)
            {
                index.Add(middle); index.Add(rim[(k + 1) % rim.Count]); index.Add(rim[k]);
            }
        }
        return index.ToArray();

        void Split(int i, int j, int s)
        {
            if (s == 1)
            {
                if (open[j * n + i]) kept.Add((i, j, 1));
                return;
            }
            if (Whole(i, j, s)) { kept.Add((i, j, s)); return; }
            int h = s / 2;
            Split(i, j, h); Split(i + h, j, h); Split(i, j + h, h); Split(i + h, j + h, h);
        }

        bool Whole(int i, int j, int s)
        {
            int a = j * n + i, b = a + s, c = a + s * n, d = c + s;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    if (!open[a + y * n + x]) return false;
            for (int y = 0; y <= s; y++)
                for (int x = 0; x <= s; x++)
                {
                    int k = a + y * n + x;
                    float u = x / (float)s, v = y / (float)s;
                    // the two triangles a-d-b and a-c-d
                    float wa, wb, wc, wd;
                    if (u >= v) (wa, wb, wc, wd) = (1 - u, u - v, 0, v);
                    else (wa, wb, wc, wd) = (1 - v, 0, v - u, u);
                    if (MathF.Abs(pos[a].Y * wa + pos[b].Y * wb + pos[c].Y * wc + pos[d].Y * wd - pos[k].Y) > tolerance) return false;
                    if (look == null) continue;
                    if (look.Cover is { } cover && cover[k] != cover[a]) return false;
                    var there = look.Colours;
                    var col = there[a] * wa + there[b] * wb + there[c] * wc + there[d] * wd;
                    if (MathF.Abs(col.R - there[k].R) > AnotherColour || MathF.Abs(col.G - there[k].G) > AnotherColour
                        || MathF.Abs(col.B - there[k].B) > AnotherColour || MathF.Abs(there[a].A - there[k].A) > 0.001f) return false;
                    var up = look.Normals[a] * wa + look.Normals[b] * wb + look.Normals[c] * wc + look.Normals[d] * wd;
                    if (up.Dot(look.Normals[k]) < LitAnotherWay * up.Length()) return false;
                }
            return true;
        }
    }

    /// <summary>
    /// The leaf as it casts: only the vertices the cells use, <paramref name="lower"/> metres down, so that where a cell passes
    /// over a dip it does not shade the ground drawn there.
    /// </summary>
    public static (Vector3[] Vertices, int[] Index) Caster(Vector3[] pos, bool[] open, int n, int maxCell, float tolerance, float lower)
    {
        var index = Index(pos, open, n, maxCell, tolerance, null);
        var at = new int[pos.Length];
        var used = new List<Vector3>(index.Length / 4);
        for (int k = 0; k < index.Length; k++)
        {
            int v = index[k];
            if (at[v] == 0)
            {
                used.Add(pos[v] + Vector3.Down * lower);
                at[v] = used.Count;
            }
            index[k] = at[v] - 1;
        }
        return (used.ToArray(), index);
    }
}
