using System.Runtime.CompilerServices;
using Godot;

namespace UnitSport.Terrain;

// The road mesh's ground normals (#2674), apart so the plain .NET tests compile them.
public static partial class RoadMeshBuilder
{
    /// <summary>The normal that tells the road shader to light a vertex by its own facet: nothing on the ground faces down.</summary>
    public static readonly Vector3 FacetLit = Vector3.Down;

    /// <summary>How far either side the ground's slope is measured (m): wider than the grid's cell, so it turns smoothly.</summary>
    private const float SlopeSpan = 2f;
    /// <summary>A vertex this far over the ground (m) is a deck or a roof, lit by its own facet.</summary>
    private const float OnGround = 1.5f;

    /// <summary>
    /// The ground's normal under every vertex that lies on it, facing up (#2674): a town junction stacks a main
    /// road, its side streets, a bus lane, links, two caps and the flush pavement beside them, each triangulated
    /// its own way and a degree or two apart, and lit by their facets they showed as lobes of different greys.
    /// Lit by the ground under them, whatever lies at one spot takes one light, and a hairpin still shades as the
    /// slope it climbs. A vertex of a triangle that stands up (a kerb's face, a wall, a pole) or that lies over
    /// the ground (a deck) keeps <see cref="FacetLit"/>.
    /// </summary>
    /// <param name="lying">The vertex ranges [start, end) of what lies on the ground (carriageways, caps, pavements, sidewalks):
    /// only they are looked at, the rest (signs, poles, wires, railings, shelters, bridges) keeps <see cref="FacetLit"/>. Null: all.</param>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static Vector3[] GroundNormals(Vector3[] verts, int[] indices, Func<float, float, double> height,
        List<(int Start, int End)>? lying = null)
    {
        var normals = new Vector3[verts.Length];
        // upright: lit by its own facet, whether it stands up or is not one of the lying layers
        var upright = new bool[verts.Length];
        if (lying is not null)
        {
            Array.Fill(upright, true);
            foreach (var (start, end) in lying) Array.Fill(upright, false, start, end - start);
        }
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            if (upright[a] && upright[b] && upright[c]) continue;
            var n = (verts[b] - verts[a]).Cross(verts[c] - verts[a]);
            float len = n.Length();
            if (len > 1e-6f && Math.Abs(n.Y) / len >= 0.85f) continue;
            upright[a] = upright[b] = upright[c] = true;
        }
        // the ground sampled once per corner of a lattice SlopeSpan apart, on demand, over the vertices' box and two corners round
        // it; a vertex takes its height and normal from the four corners round it, a corner's normal from its neighbours' heights.
        // Five samples a vertex were half the road mesh's build (#2674: 3.4 of 6.8 s on 8 Geneva and Lausanne tiles)
        float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < verts.Length; i++)
        {
            if (upright[i]) continue;
            var v = verts[i];
            minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
            minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
        }
        for (int i = 0; i < normals.Length; i++) normals[i] = FacetLit;
        if (minX > maxX) return normals;
        // fixed to the ground, not to the mesh: corners on multiples of SlopeSpan of the tile's frame (whose corner is on a whole
        // kilometre), so two tiles or leaves sharing an edge sample the same corners there and no seam of light shows
        float ox = MathF.Floor(minX / SlopeSpan) * SlopeSpan - 2 * SlopeSpan, oz = MathF.Floor(minZ / SlopeSpan) * SlopeSpan - 2 * SlopeSpan;
        int nx = (int)Math.Ceiling((maxX - ox) / SlopeSpan) + 3, nz = (int)Math.Ceiling((maxZ - oz) / SlopeSpan) + 3;
        if ((long)nx * nz > MaxCorners) return GroundNormalsSampled(verts, upright, normals, height);
        // per corner, filled on demand: its height (+inf: not sampled yet, NaN: no ground) and its slope (Y 0: not worked out yet).
        // A plain loop over flat arrays, no closures: at a million vertices a tile, each nanosecond a vertex is a millisecond a tile
        var h = new float[nx * nz];
        Array.Fill(h, float.PositiveInfinity);
        var slope = new Vector3[nx * nz];
        const float inv2s = 1f / (2 * SlopeSpan);
        Vector3 last = new(float.NaN, 0, 0), lastN = FacetLit;
        for (int i = 0; i < verts.Length; i++)
        {
            if (upright[i]) continue;
            var v = verts[i];
            if (v == last) { normals[i] = lastN; continue; }   // a strip's seams repeat their vertices
            last = v; lastN = FacetLit;
            float fx = (v.X - ox) / SlopeSpan, fz = (v.Z - oz) / SlopeSpan;
            int ci = Math.Clamp((int)fx, 1, nx - 3), cj = Math.Clamp((int)fz, 1, nz - 3);
            float tx = fx - ci, tz = fz - cj;
            int k = cj * nx + ci;
            float h00 = Corner(h, k, nx, ox, oz, height), h10 = Corner(h, k + 1, nx, ox, oz, height);
            float h01 = Corner(h, k + nx, nx, ox, oz, height), h11 = Corner(h, k + nx + 1, nx, ox, oz, height);
            float here = (h00 * (1 - tx) + h10 * tx) * (1 - tz) + (h01 * (1 - tx) + h11 * tx) * tz;
            if (float.IsNaN(here) || v.Y - here > OnGround) continue;
            var n = Slope(h, slope, k, nx, ox, oz, height, inv2s) * ((1 - tx) * (1 - tz))
                  + Slope(h, slope, k + 1, nx, ox, oz, height, inv2s) * (tx * (1 - tz))
                  + Slope(h, slope, k + nx, nx, ox, oz, height, inv2s) * ((1 - tx) * tz)
                  + Slope(h, slope, k + nx + 1, nx, ox, oz, height, inv2s) * (tx * tz);
            if (!float.IsFinite(n.X) || !float.IsFinite(n.Z)) continue;
            normals[i] = lastN = n.Normalized();
        }
        return normals;
    }

    /// <summary>The most lattice corners one mesh samples (a 4 km box at 2 m); past it each vertex samples its own.</summary>
    private const long MaxCorners = 4_000_000;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float Corner(float[] h, int k, int nx, float ox, float oz, Func<float, float, double> height)
    {
        float y = h[k];
        if (float.IsPositiveInfinity(y)) h[k] = y = (float)height(ox + k % nx * SlopeSpan, oz + k / nx * SlopeSpan);
        return y;
    }

    /// <summary>A corner's slope (unnormalised, Y 1) from its four neighbours' heights; tile-local x is east, z is south.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector3 Slope(float[] h, Vector3[] slope, int k, int nx, float ox, float oz, Func<float, float, double> height, float inv2s)
    {
        var s = slope[k];
        if (s.Y != 0) return s;
        s = new Vector3((Corner(h, k - 1, nx, ox, oz, height) - Corner(h, k + 1, nx, ox, oz, height)) * inv2s, 1f,
                        (Corner(h, k - nx, nx, ox, oz, height) - Corner(h, k + nx, nx, ox, oz, height)) * inv2s);
        slope[k] = s;
        return s;
    }

    /// <summary>Five samples a vertex: a box too large for the lattice.</summary>
    private static Vector3[] GroundNormalsSampled(Vector3[] verts, bool[] upright, Vector3[] normals, Func<float, float, double> height)
    {
        for (int i = 0; i < verts.Length; i++)
        {
            if (upright[i]) continue;
            var v = verts[i];
            double here = height(v.X, v.Z);
            if (double.IsNaN(here) || v.Y - here > OnGround) continue;
            double east = height(v.X + SlopeSpan, v.Z), west = height(v.X - SlopeSpan, v.Z);
            double south = height(v.X, v.Z + SlopeSpan), north = height(v.X, v.Z - SlopeSpan);
            if (double.IsNaN(east) || double.IsNaN(west) || double.IsNaN(south) || double.IsNaN(north)) continue;
            normals[i] = new Vector3((float)(west - east) / (2 * SlopeSpan), 1f, (float)(north - south) / (2 * SlopeSpan)).Normalized();
        }
        return normals;
    }
}
