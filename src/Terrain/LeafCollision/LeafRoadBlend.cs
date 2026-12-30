using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// The ground under and beside a leaf's at-grade roads (#1511, G2 C2): <see cref="TerrainMeshBuilder.ComputeRoadBlend"/>'s
/// embankments (cut and fill slopes, walls, junction caps, pavements, tunnel crowns) on a leaf, shared by its collision
/// patches (clearance 0) and the mesh C1 draws (<see cref="TerrainMeshBuilder.VisualBlendClearance"/>), so what a body
/// stands on is what is drawn.
///
/// <para>
/// The blend runs unchanged on a 1001² grid at 1 m in the leaf's anchor frame, centred on the leaf (a leaf is ~610 m:
/// the box holds it): its records are shifted by <see cref="Offset"/>. The leaf's own roads and its eight neighbours'
/// (moved into its frame) are blended each and merged, the tightest band a cell gets kept, as one tile's roads give it,
/// so the vertices of an edge two leaves share are clamped alike from either side. A lattice vertex (~1.2 m) takes the
/// band interpolated from the four cells round it where all four have one, else the nearest cell's.
/// </para>
/// </summary>
public static class LeafRoadBlend
{
    /// <summary>Where the leaf's centre sits in the blend's grid (the grid's x east and z south, metres).</summary>
    public const double Offset = 500;

    private const int N = ChunkFormat.GridSize;

    /// <summary>A leaf's merged band per grid cell: dense, NaN where no road constrains it.</summary>
    public sealed class Bands(float[] lo, float[] hi, float[] clear)
    {
        /// <summary>The same without the ground raised over tunnels; null: no tunnel reaches the leaf.</summary>
        public Bands? Open { get; init; }

        public float[] Lo { get; } = lo;
        public float[] Hi { get; } = hi;
        public float[] Clear { get; } = clear;
    }

    /// <summary>
    /// The most the ground is raised to close over a tunnel, metres: a bore's height, its cover and about 3 m of a cutting's
    /// slope. Where it would take more, the tube runs over the ground, through a building: the survey's "tunnel" in Zurich
    /// airport's car parks is their road 7 m up, and the ground stood before the street in cliffs 13 m high (#2970).
    /// </summary>
    public const float MostRoof = 10;

    /// <summary>
    /// The bands of a leaf from its roads and its neighbours' (each in its own anchor frame; null: none); null when no road
    /// reaches the leaf.
    /// </summary>
    /// <param name="ground">The leaf's bare ground (<see cref="Ground"/>), so an end's hold is decided on it (#3355); null: kept everywhere.</param>
    public static Bands? For(CubeKey leaf, RoadTile? own, Func<CubeKey, RoadTile?>? neighbours, Func<TerrainMeshBuilder.BareGround>? ground = null)
    {
        var tiles = new List<RoadTile>();
        if (own is { Segments.Count: > 0 }) tiles.Add(Shifted(own, null, leaf.Anchor));
        if (neighbours != null)
            foreach (var k in leaf.Neighbours())
                if (neighbours(k) is { Segments.Count: > 0 } theirs) tiles.Add(Shifted(theirs, k.Anchor, leaf.Anchor));
        bool bores = tiles.Exists(t => t.Segments.Exists(RoadTunnels.IsBore));
        var bare = ground != null && tiles.Exists(t => t.Segments.Exists(SidewalkEnds.Walks)) ? ground() : null;
        return Merged(tiles, roofs: true, bores ? Merged(tiles, roofs: false, null, bare: bare) : null, bores, bare);
    }

    private static Bands? Merged(List<RoadTile> tiles, bool roofs, Bands? open, bool bores = false, TerrainMeshBuilder.BareGround? bare = null)
    {
        float[]? lo = null, hi = null, clear = null;
        void Merge(RoadTile tile)
        {
            var blend = TerrainMeshBuilder.ComputeRoadBlend(tile, roofs, bare);
            if (blend.Cells.Length == 0) return;
            if (lo is null)
            {
                lo = new float[N * N];
                hi = new float[N * N];
                clear = new float[N * N];
                Array.Fill(lo, float.NaN);
                Array.Fill(hi, float.NaN);
            }
            for (int k = 0; k < blend.Cells.Length; k++)
            {
                int c = blend.Cells[k];
                if (float.IsNaN(lo[c]))
                {
                    (lo[c], hi[c], clear![c]) = (blend.Lo[k], blend.Hi[k], blend.Clear[k]);
                    continue;
                }
                // the tightest bound any road gives (an envelope): stacked slopes meet half way, as one tile's do
                float l = Math.Max(lo[c], blend.Lo[k]), h = Math.Min(hi[c], blend.Hi[k]);
                if (l > h) l = h = (l + h) * 0.5f;
                (lo[c], hi[c], clear![c]) = (l, h, Math.Max(clear![c], blend.Clear[k]));
            }
        }

        foreach (var tile in tiles) Merge(tile);
        return lo is null ? null : new Bands(lo, hi!, clear!) { Open = !bores ? null : open ?? None };
    }

    /// <summary>How far past its edge a leaf's bare ground reaches, into its neighbours' lattices (#3355): past any end's reach and
    /// the margin round it, so an end near the edge is decided on the same ground from both leaves.</summary>
    public const float GroundMarginM = 12f;

    /// <summary>
    /// A leaf's bare ground for the blend (#3355): its lattice (<paramref name="vertices"/>, anchor frame) and
    /// <see cref="GroundMarginM"/> of its neighbours' on the same face, as the same lattice carried on (no neighbour: no margin).
    /// </summary>
    public static TerrainMeshBuilder.BareGround Ground(CubeLeafContent leaf, float[] vertices, Func<CubeKey, CubeLeafContent?>? neighbours)
    {
        var key = leaf.Key;
        int bits = leaf.Heights!.Bits, n = (1 << bits) + 1;
        if (neighbours == null) return new TerrainMeshBuilder.BareGround(vertices, n, Offset);
        var (ax, _, az) = CubeGeometry.Exact(key, bits, 0, 0, 0);
        var (bx, _, bz) = CubeGeometry.Exact(key, bits, 1, 0, 0);
        int m = (int)Math.Ceiling(GroundMarginM / Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az))), w = n + 2 * m;
        var near = new CubeLeafContent?[9];
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dy != 0) && key.Neighbour(dx, dy) is { } k && k.Face == key.Face
                    && neighbours(k) is { Heights: { } nh } c && nh.Heights.Length == ((1 << nh.Bits) + 1) * ((1 << nh.Bits) + 1))
                    near[(dy + 1) * 3 + dx + 1] = c;
        var xyz = new float[w * w * 3];
        Array.Fill(xyz, float.NaN);
        for (int gj = 0; gj < w; gj++)
            for (int gi = 0; gi < w; gi++)
            {
                int g = (gj * w + gi) * 3, li = gi - m, lj = gj - m;
                int dx = li < 0 ? -1 : li > n - 1 ? 1 : 0, dy = lj < 0 ? -1 : lj > n - 1 ? 1 : 0;
                if (dx == 0 && dy == 0)
                {
                    int k = (lj * n + li) * 3;
                    (xyz[g], xyz[g + 1], xyz[g + 2]) = (vertices[k], vertices[k + 1], vertices[k + 2]);
                    continue;
                }
                if (near[(dy + 1) * 3 + dx + 1] is not { } c)
                {
                    xyz[g] = float.PositiveInfinity;   // no neighbour: left out, so not covered
                    continue;
                }
                float h = Sample(c.Heights!, (li - dx * (n - 1)) / (double)(n - 1), (lj - dy * (n - 1)) / (double)(n - 1));
                var (x, y, z) = CubeGeometry.Exact(key, bits, li, lj, float.IsNaN(h) ? 0 : h);
                (xyz[g], xyz[g + 1], xyz[g + 2]) = ((float)x, float.IsNaN(h) ? float.NaN : (float)y, (float)z);
            }
        return new TerrainMeshBuilder.BareGround(xyz, w, Offset, m);
    }

    /// <summary>A leaf's height at (u, v) of its lattice (0..1 across), bilinear; the nearest point's where a corner has none.</summary>
    private static float Sample(CubeTile heights, double u, double v)
    {
        int n = (1 << heights.Bits) + 1;
        double fi = Math.Clamp(u, 0, 1) * (n - 1), fj = Math.Clamp(v, 0, 1) * (n - 1);
        int i0 = Math.Min((int)fi, n - 2), j0 = Math.Min((int)fj, n - 2);
        double a = fi - i0, b = fj - j0;
        var h = heights.Heights;
        float h00 = h[j0 * n + i0], h10 = h[j0 * n + i0 + 1], h01 = h[(j0 + 1) * n + i0], h11 = h[(j0 + 1) * n + i0 + 1];
        if (float.IsNaN(h00) || float.IsNaN(h10) || float.IsNaN(h01) || float.IsNaN(h11))
            return h[(int)Math.Round(fj) * n + (int)Math.Round(fi)];
        return (float)((h00 * (1 - a) + h10 * a) * (1 - b) + (h01 * (1 - a) + h11 * a) * b);
    }

    /// <summary>Bands that hold nothing: a leaf whose only roads are tunnels, without their roofs.</summary>
    private static readonly Bands None = Nothing();

    private static Bands Nothing()
    {
        var nan = new float[N * N];
        Array.Fill(nan, float.NaN);
        return new Bands(nan, nan, nan);
    }

    /// <summary>
    /// Clamps the leaf's lattice vertices (anchor frame, x y z a vertex) into the bands, in place. Those of <paramref name="floored"/>
    /// lie under a floor (<see cref="CubeLeafContent.Floored"/>) and are never lifted: a footbridge's landing in Zurich's Terminal 1
    /// raised the ground to the hall's ceiling.
    /// </summary>
    public static void Apply(float[] vertices, Bands bands, double clearance, bool[]? floored = null)
    {
        for (int v = 0; v + 2 < vertices.Length; v += 3)
        {
            float y = vertices[v + 1];
            if (float.IsNaN(y)) continue;
            double gx = vertices[v] + Offset, gz = vertices[v + 2] + Offset;
            if (gx < 0 || gz < 0 || gx > N - 1 || gz > N - 1) continue;
            if (Band(bands, gx, gz, clearance) is not var (lo, hi)) continue;
            if (bands.Open is { } open && Top(bands, gx, gz) - y > MostRoof)
            {
                // that far up for a tunnel's roof: as if there were none (a road's own embankment stays)
                if (Band(open, gx, gz, clearance) is not var (low, high)) continue;
                (lo, hi) = (low, high);
            }
            if (y < lo && floored?[v / 3] == true) continue;
            vertices[v + 1] = y < lo ? lo : y > hi ? hi : y;
        }
    }

    /// <summary>
    /// The highest the four cells round a point raise it. Between a roof's cell and one beside it the band is a mean of both, and
    /// one point in a few stood up under <see cref="MostRoof"/> as a spike along the tube's edge.
    /// </summary>
    private static float Top(Bands b, double gx, double gz)
    {
        int k = Math.Min((int)gz, N - 2) * N + Math.Min((int)gx, N - 2);
        float top = float.NegativeInfinity;
        foreach (int c in (ReadOnlySpan<int>)[k, k + 1, k + N, k + N + 1])
            if (b.Lo[c] > top) top = b.Lo[c];
        return top;
    }

    private static (float Lo, float Hi)? Band(Bands b, double gx, double gz, double clearance)
    {
        int c0 = Math.Min((int)gx, N - 2), r0 = Math.Min((int)gz, N - 2);
        double u = gx - c0, v = gz - r0;
        int k00 = r0 * N + c0, k10 = k00 + 1, k01 = k00 + N, k11 = k01 + 1;
        bool all = !float.IsNaN(b.Lo[k00]) && !float.IsNaN(b.Lo[k10]) && !float.IsNaN(b.Lo[k01]) && !float.IsNaN(b.Lo[k11]);
        if (all)
        {
            double Bi(float[] a) => (a[k00] * (1 - u) + a[k10] * u) * (1 - v) + (a[k01] * (1 - u) + a[k11] * u) * v;
            double c = clearance * Bi(b.Clear);
            return ((float)(Bi(b.Lo) - c), (float)(Bi(b.Hi) - c));
        }
        int k = (v < 0.5 ? r0 : r0 + 1) * N + (u < 0.5 ? c0 : c0 + 1);
        if (float.IsNaN(b.Lo[k])) return null;
        double cl = clearance * b.Clear[k];
        return ((float)(b.Lo[k] - cl), (float)(b.Hi[k] - cl));
    }

    /// <summary>
    /// Whether an anchor-frame point lies under a road's level band (its nearest grid cell's band is a single height), as the
    /// paving grade asks (#2673).
    /// </summary>
    public static bool UnderRoad(Bands b, double x, double z)
    {
        double gx = x + Offset, gz = z + Offset;
        if (gx < 0 || gz < 0 || gx > N - 1 || gz > N - 1) return false;
        int k = (int)Math.Round(gz) * N + (int)Math.Round(gx);
        return !float.IsNaN(b.Lo[k]) && b.Hi[k] - b.Lo[k] < 1e-3f;
    }

    /// <summary>A copy of a leaf's roads in <paramref name="to"/>'s anchor frame (from <paramref name="from"/>'s; null: the same), shifted onto the grid.</summary>
    private static RoadTile Shifted(RoadTile tile, EnuFrame? from, EnuFrame to)
    {
        var copy = LeafRoads.Copy(tile);
        var move = new Move(from, to);
        LeafRecords.Map(copy, move);
        // the sidewalk ends' plan made once per tile, moved with it, not made again for each copy (#3355)
        if (copy.Segments.Exists(SidewalkEnds.Walks)) SidewalkEnds.Adopt(copy, SidewalkEnds.Of(tile), move.Point);
        return copy;
    }

    /// <summary>A rigid move between two anchor frames (x east, y up, z south) and the shift onto the grid.</summary>
    private sealed class Move(EnuFrame? from, EnuFrame to) : LeafRecords.IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            if (from is not { } f) return ((float)(x + Offset), y, (float)(z + Offset));
            var (lx, ly, lz) = to.ToLocal(f.ToEcef(x, y, z));
            return ((float)(lx + Offset), (float)ly, (float)(lz + Offset));
        }

        public float Godot(float heading, float x, float y, float z)
        {
            var (dx, dz) = Direction(-System.Math.Sin(heading), -System.Math.Cos(heading));
            return (float)System.Math.Atan2(-dx, -dz);
        }

        public float Math(float angle, float x, float y, float z)
        {
            var (dx, dz) = Direction(System.Math.Cos(angle), -System.Math.Sin(angle));
            return (float)System.Math.Atan2(-dz, dx);
        }

        /// <summary>A horizontal direction (x east, z south) from the one frame to the other, laid flat.</summary>
        private (double Dx, double Dz) Direction(double dx, double dz)
        {
            if (from is not { } f) return (dx, dz);
            var d = new EcefPos(f.East.X * dx - f.North.X * dz, f.East.Y * dx - f.North.Y * dz, f.East.Z * dx - f.North.Z * dz);
            var (lx, _, lz) = to.DirectionToLocal(d);
            return (lx, lz);
        }
    }
}
