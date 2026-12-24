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
    internal static Vector3[] GroundNormals(Vector3[] verts, int[] indices, Func<float, float, double> height)
    {
        var normals = new Vector3[verts.Length];
        var upright = new bool[verts.Length];
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int a = indices[t], b = indices[t + 1], c = indices[t + 2];
            var n = (verts[b] - verts[a]).Cross(verts[c] - verts[a]);
            float len = n.Length();
            if (len > 1e-6f && Math.Abs(n.Y) / len >= 0.85f) continue;
            upright[a] = upright[b] = upright[c] = true;
        }
        for (int i = 0; i < verts.Length; i++)
        {
            normals[i] = FacetLit;
            if (upright[i]) continue;
            var v = verts[i];
            double here = height(v.X, v.Z);
            if (double.IsNaN(here) || v.Y - here > OnGround) continue;
            double east = height(v.X + SlopeSpan, v.Z), west = height(v.X - SlopeSpan, v.Z);
            double south = height(v.X, v.Z + SlopeSpan), north = height(v.X, v.Z - SlopeSpan);
            if (double.IsNaN(east) || double.IsNaN(west) || double.IsNaN(south) || double.IsNaN(north)) continue;
            // tile-local x is east, z is south
            normals[i] = new Vector3((float)(west - east) / (2 * SlopeSpan), 1f, (float)(north - south) / (2 * SlopeSpan)).Normalized();
        }
        return normals;
    }
}
