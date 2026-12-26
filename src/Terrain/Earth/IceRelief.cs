using System;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// A glacier's moraines and crevasses, read from its own heights (#2732), for the realistic styles. The stones a glacier carries
/// keep the ice under them from melting, so a medial moraine stands up as a ridge along the flow; crevasses lie across it. The
/// height over a plane laid through ~50 m of ice, averaged along the way the ice goes down, keeps the first; what is left is the
/// second. In metres, in the mesh's UV, which nothing else on a leaf reads (<c>shaders/body/terrain_real</c>). A leaf sees its own
/// heights only, so a band may step a little at its edge.
/// </summary>
internal static class IceRelief
{
    /// <summary>Every second lattice vertex (~2.4 m) is worked out, the others lie between.</summary>
    private const int Stride = 2;

    /// <summary>Half the squares, in cells of the coarser grid: the plane the relief is over, and the one the flow falls along.</summary>
    private const int Over = 20, Fall = 42;

    /// <summary>The way along the flow, each side: this many steps of this many cells.</summary>
    private const int Steps = 6, Step = 4;

    /// <summary>Per vertex: x the ridge along the flow, y the rest; zero off the ice. Null with no ice on the leaf.</summary>
    internal static Vector2[]? Of(Vector3[] pos, byte[]? cover, int n)
    {
        if (cover == null || Array.IndexOf(cover, (byte)CoverClass.Glacier, 0, n * n) < 0) return null;
        int w = (n - 1) / Stride + 1;
        var ice = new bool[w * w];
        var at = new Vector3[w * w];
        Vector3 origin = Vector3.Zero;
        int count = 0;
        for (int j = 0; j < w; j++)
            for (int i = 0; i < w; i++)
            {
                int from = j * Stride * n + i * Stride, k = j * w + i;
                if (cover[from] != (byte)CoverClass.Glacier || !pos[from].IsFinite()) continue;
                if (count++ == 0) origin = pos[from];
                ice[k] = true;
                at[k] = pos[from] - origin;
            }
        if (count == 0) return null;

        var sums = new Sums(at, ice, w);
        var over = new float[w * w];
        for (int j = 0; j < w; j++)
            for (int i = 0; i < w; i++)
                if (ice[j * w + i])
                {
                    var p = sums.Plane(i, j, Over);
                    var v = at[j * w + i];
                    over[j * w + i] = (float)(v.Y - (p.H + p.X * v.X + p.Z * v.Z));
                }
        over = Smooth(over, ice, w);

        // a metre down the slope in cells: the lattice is neither square nor turned as the frame is
        Vector3 across = pos[(n / 2) * n + n - 1] - pos[(n / 2) * n], along = pos[(n - 1) * n + n / 2] - pos[n / 2];
        double cells = w - 1, ax = across.X / cells, az = across.Z / cells, bx = along.X / cells, bz = along.Z / cells, det = ax * bz - az * bx;
        if (!double.IsFinite(det) || Math.Abs(det) < 1e-6) return null;
        double size = Math.Sqrt(Math.Abs(det));

        var coarse = new Vector2[w * w];
        for (int j = 0; j < w; j++)
            for (int i = 0; i < w; i++)
            {
                int k = j * w + i;
                if (!ice[k]) continue;
                var p = sums.Plane(i, j, Fall);
                double fall = Math.Sqrt(p.X * p.X + p.Z * p.Z);
                double ux = 0, uz = 0;
                if (fall > 1e-4) (ux, uz) = (p.X / fall * size, p.Z / fall * size);
                double di = (ux * bz - uz * bx) / det, dj = (uz * ax - ux * az) / det, sum = 0;
                int seen = 0;
                for (int s = -Steps; s <= Steps; s++)
                {
                    int ii = (int)Math.Round(i + di * s * Step), jj = (int)Math.Round(j + dj * s * Step);
                    if ((uint)ii >= w || (uint)jj >= w || !ice[jj * w + ii]) continue;
                    sum += over[jj * w + ii];
                    seen++;
                }
                float ridge = (float)(sum / Math.Max(seen, 1));
                coarse[k] = new Vector2(ridge, over[k] - ridge);
            }

        var all = new Vector2[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int i0 = i / Stride, j0 = j / Stride, i1 = Math.Min(i0 + i % Stride, w - 1), j1 = Math.Min(j0 + j % Stride, w - 1);
                all[j * n + i] = (coarse[j0 * w + i0] + coarse[j0 * w + i1] + coarse[j1 * w + i0] + coarse[j1 * w + i1]) * 0.25f;
            }
        return all;
    }

    private static float[] Smooth(float[] v, bool[] ice, int w)
    {
        var o = new float[v.Length];
        for (int j = 0; j < w; j++)
            for (int i = 0; i < w; i++)
            {
                if (!ice[j * w + i]) continue;
                float sum = 0;
                int seen = 0;
                for (int jj = Math.Max(j - 1, 0); jj <= Math.Min(j + 1, w - 1); jj++)
                    for (int ii = Math.Max(i - 1, 0); ii <= Math.Min(i + 1, w - 1); ii++)
                        if (ice[jj * w + ii]) { sum += v[jj * w + ii]; seen++; }
                o[j * w + i] = sum / seen;
            }
        return o;
    }

    /// <summary>Running sums over the ice, so that a plane through any square of it costs the same.</summary>
    private sealed class Sums
    {
        private const int Kinds = 9;
        private readonly double[] _s;
        private readonly int _w;

        public Sums(Vector3[] at, bool[] ice, int w)
        {
            _w = w;
            _s = new double[(w + 1) * (w + 1) * Kinds];
            Span<double> row = stackalloc double[Kinds];
            for (int j = 0; j < w; j++)
            {
                row.Clear();
                for (int i = 0; i < w; i++)
                {
                    if (ice[j * w + i])
                    {
                        double x = at[j * w + i].X, y = at[j * w + i].Y, z = at[j * w + i].Z;
                        row[0] += 1; row[1] += x; row[2] += z; row[3] += y;
                        row[4] += x * x; row[5] += x * z; row[6] += z * z; row[7] += x * y; row[8] += z * y;
                    }
                    int o = ((j + 1) * (w + 1) + i + 1) * Kinds, up = (j * (w + 1) + i + 1) * Kinds;
                    for (int q = 0; q < Kinds; q++) _s[o + q] = _s[up + q] + row[q];
                }
            }
        }

        /// <summary>The plane through the ice within <paramref name="r"/> cells: height = H + X·x + Z·z. Level where there is too little.</summary>
        public (double H, double X, double Z) Plane(int i, int j, int r)
        {
            int i0 = Math.Max(i - r, 0), j0 = Math.Max(j - r, 0), i1 = Math.Min(i + r + 1, _w), j1 = Math.Min(j + r + 1, _w), row = _w + 1;
            int a = (j0 * row + i0) * Kinds, b = (j0 * row + i1) * Kinds, c = (j1 * row + i0) * Kinds, d = (j1 * row + i1) * Kinds;
            Span<double> t = stackalloc double[Kinds];
            for (int q = 0; q < Kinds; q++) t[q] = _s[d + q] - _s[b + q] - _s[c + q] + _s[a + q];
            double n = t[0], mx = t[1] / n, mz = t[2] / n, my = t[3] / n;
            double xx = t[4] - n * mx * mx, xz = t[5] - n * mx * mz, zz = t[6] - n * mz * mz, xy = t[7] - n * mx * my, zy = t[8] - n * mz * my;
            double det = xx * zz - xz * xz;
            if (n < 9 || det < 1e-3 * xx * zz) return (my, 0, 0);
            double gx = (xy * zz - zy * xz) / det, gz = (zy * xx - xy * xz) / det;
            return (my - gx * mx - gz * mz, gx, gz);
        }
    }
}
