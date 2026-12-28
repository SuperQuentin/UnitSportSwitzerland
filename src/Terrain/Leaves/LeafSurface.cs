using Godot;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// The height of a leaf's ground on its own mesh triangles, at a place in its stand-in tile (#2676): what lies on the drawn
/// ground (a village's paths and forecourts, #2570) is laid on this. The stand-in's 1 m grid will not do for them: it is the
/// walked ground, resampled and quantised, and its roads are blended in already.
/// </summary>
public sealed class LeafSurface
{
    private readonly float[] _v;
    private readonly int _side;

    /// <param name="vertices">The lattice's vertices, anchor frame, x y z a vertex, row-major; a NaN height where it has none.</param>
    public LeafSurface(float[] vertices, int side) => (_v, _side) = (vertices, side);

    private Vector3 V(int i, int j)
    {
        int k = (j * _side + i) * 3;
        return new Vector3(_v[k] + (float)LeafStandIn.Offset, _v[k + 1], _v[k + 2] + (float)LeafStandIn.Offset);
    }

    /// <summary>The height at (x, z) of the stand-in tile, split as the drawn mesh is; NaN off the leaf or over a hole.</summary>
    public float At(float x, float z)
    {
        int last = _side - 2;
        // the lattice is nearly a parallelogram: a guess from its first corner, then from each cell it leads to
        int i = last / 2, j = last / 2;
        for (int k = 0; k < 8; k++)
        {
            Vector3 a = V(i, j), b = V(i + 1, j), c = V(i, j + 1);
            float bx = b.X - a.X, bz = b.Z - a.Z, cx = c.X - a.X, cz = c.Z - a.Z, det = bx * cz - cx * bz;
            if (!(Math.Abs(det) > 1e-9f)) return float.NaN;
            float px = x - a.X, pz = z - a.Z, u = (px * cz - cx * pz) / det, v = (bx * pz - px * bz) / det;
            const float slack = 1e-3f;
            if (u >= -slack && v >= -slack && u <= 1 + slack && v <= 1 + slack)
            {
                float d = V(i + 1, j + 1).Y;
                return u >= v ? a.Y + u * (b.Y - a.Y) + v * (d - b.Y) : a.Y + v * (c.Y - a.Y) + u * (d - c.Y);
            }
            int ni = Math.Clamp(i + (int)MathF.Floor(u), 0, last), nj = Math.Clamp(j + (int)MathF.Floor(v), 0, last);
            if (ni == i && nj == j) return float.NaN;   // past the leaf's edge
            (i, j) = (ni, nj);
        }
        return float.NaN;
    }
}
